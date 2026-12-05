using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LauncherMotores;

static class PtyRun
{
    public static async Task<int> RunAsync(ProcessStartInfo info, IProgress<string> output, CancellationToken cancellationToken)
    {
        var command = CommandLine(info);
        var environment = EnvironmentBlock(info.Environment);
        var input = new Pipe();
        var outputPipe = new Pipe();
        var pty = IntPtr.Zero;
        var attributes = IntPtr.Zero;
        var process = IntPtr.Zero;
        var thread = IntPtr.Zero;
        try
        {
            var hr = CreatePseudoConsole(new Coord(120, 30), input.Read, outputPipe.Write, 0, out pty);
            if (hr != 0)
                throw new Win32Exception(hr, "No pude abrir la consola del motor.");
            input.CloseRead();
            outputPipe.CloseWrite();

            attributes = AttributeList(pty);
            var startup = new StartupInfoEx { Cb = Marshal.SizeOf<StartupInfoEx>(), AttributeList = attributes };
            if (!CreateProcess(null, command, IntPtr.Zero, IntPtr.Zero, false, ExtendedStartup | UnicodeEnvironment, environment, info.WorkingDirectory, ref startup, out var started))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows no pudo iniciar " + info.FileName + ".");
            process = started.Process;
            thread = started.Thread;
            var processId = started.ProcessId;
            CloseHandle(thread);
            thread = IntPtr.Zero;

            using var handle = new Microsoft.Win32.SafeHandles.SafeFileHandle(outputPipe.Read, ownsHandle: true);
            outputPipe.Read = IntPtr.Zero;
            using var stream = new FileStream(handle, FileAccess.Read, 4096, isAsync: false);
            var pump = Task.Run(() => Pump(stream, output, cancellationToken), cancellationToken);
            await using var stop = cancellationToken.Register(() => KillTree(processId));
            var exit = await Task.Run(() => Wait(process, cancellationToken), cancellationToken);
            KillTree(processId);
            ClosePseudoConsole(pty);
            pty = IntPtr.Zero;
            await pump;
            return exit;
        }
        finally
        {
            if (pty != IntPtr.Zero)
                ClosePseudoConsole(pty);
            if (attributes != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }
            if (environment != IntPtr.Zero)
                Marshal.FreeHGlobal(environment);
            if (thread != IntPtr.Zero)
                CloseHandle(thread);
            if (process != IntPtr.Zero)
                CloseHandle(process);
            input.Dispose();
            outputPipe.Dispose();
        }
    }

    static void Pump(Stream stream, IProgress<string> output, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream);
        var buffer = new char[4096];
        var pending = new StringBuilder();
        while (!cancellationToken.IsCancellationRequested)
        {
            var read = reader.Read(buffer, 0, buffer.Length);
            if (read == 0)
                break;
            for (var i = 0; i < read; i++)
            {
                var c = buffer[i];
                if (c is not ('\n' or '\r'))
                {
                    pending.Append(c);
                    continue;
                }

                var line = Strip(pending.ToString()).Trim();
                pending.Clear();
                if (line.Length > 0)
                    output.Report(line);
            }
        }

        var tail = Strip(pending.ToString()).Trim();
        if (tail.Length > 0)
            output.Report(tail);
    }

    static string Strip(string value)
    {
        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\u001b' || i + 1 >= value.Length)
            {
                if (value[i] != '\u0007')
                    text.Append(value[i]);
                continue;
            }

            if (value[i + 1] == '[')
            {
                i += 2;
                while (i < value.Length && value[i] < '@')
                    i++;
                continue;
            }

            if (value[i + 1] == ']')
            {
                i += 2;
                while (i < value.Length && value[i] != '\u0007')
                    i++;
            }
        }

        return text.ToString();
    }

    static int Wait(IntPtr process, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (WaitForSingleObject(process, 200) == 0)
            {
                if (!GetExitCodeProcess(process, out var code))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                return unchecked((int)code);
            }
        }

        throw new OperationCanceledException(cancellationToken);
    }

    static void KillTree(int processId)
    {
        if (processId <= 0)
            return;
        try
        {
            using var kill = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                Arguments = "/PID " + processId + " /T /F",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            kill?.WaitForExit(5000);
        }
        catch (Exception)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
            }
        }
    }

    static StringBuilder CommandLine(ProcessStartInfo info)
    {
        var line = new StringBuilder();
        line.Append(Quote(info.FileName));
        foreach (var argument in info.ArgumentList)
        {
            line.Append(' ');
            line.Append(Quote(argument));
        }
        return line;
    }

    static string Quote(string value)
    {
        if (value.Length == 0)
            return "\"\"";
        if (value.IndexOfAny([' ', '\t', '"']) < 0)
            return value;

        // CommandLineToArgvW: \ justo antes de " escapa la comilla (rompe rutas con \ final).
        var text = new StringBuilder(value.Length + 8);
        text.Append('"');
        var slashes = 0;
        foreach (var ch in value)
        {
            if (ch == '\\')
            {
                slashes++;
                continue;
            }

            if (ch == '"')
            {
                text.Append('\\', slashes * 2 + 1);
                text.Append('"');
            }
            else
            {
                text.Append('\\', slashes);
                text.Append(ch);
            }

            slashes = 0;
        }

        text.Append('\\', slashes * 2);
        text.Append('"');
        return text.ToString();
    }

    static IntPtr EnvironmentBlock(IDictionary<string, string?> environment)
    {
        var block = new StringBuilder();
        foreach (var pair in environment)
        {
            if (pair.Value is null)
                continue;
            block.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
        }
        block.Append('\0');
        return Marshal.StringToHGlobalUni(block.ToString());
    }

    static IntPtr AttributeList(IntPtr pty)
    {
        var size = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        var list = Marshal.AllocHGlobal(size);
        if (!InitializeProcThreadAttributeList(list, 1, 0, ref size))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!UpdateProcThreadAttribute(list, 0, (IntPtr)PseudoConsoleAttribute, pty, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return list;
    }

    const uint ExtendedStartup = 0x00080000;
    const uint UnicodeEnvironment = 0x00000400;
    const int PseudoConsoleAttribute = 0x00020016;

    [StructLayout(LayoutKind.Sequential)]
    struct Coord
    {
        public short X;
        public short Y;
        public Coord(short x, short y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int Inherit;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfoEx
    {
        public int Cb;
        public IntPtr Reserved;
        public IntPtr Desktop;
        public IntPtr Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2;
        public IntPtr Reserved2Ptr;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
        public IntPtr AttributeList;
    }

    sealed class Pipe : IDisposable
    {
        public IntPtr Read;
        public IntPtr Write;

        public Pipe()
        {
            var security = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Inherit = 1 };
            if (!CreatePipe(out Read, out Write, ref security, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public void CloseRead()
        {
            if (Read == IntPtr.Zero)
                return;
            CloseHandle(Read);
            Read = IntPtr.Zero;
        }

        public void CloseWrite()
        {
            if (Write == IntPtr.Zero)
                return;
            CloseHandle(Write);
            Write = IntPtr.Zero;
        }

        public void Dispose()
        {
            CloseRead();
            CloseWrite();
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CreatePipe(out IntPtr read, out IntPtr write, ref SecurityAttributes security, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern int CreatePseudoConsole(Coord size, IntPtr input, IntPtr output, uint flags, out IntPtr pty);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern int ClosePseudoConsole(IntPtr pty);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string? application, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string? directory, ref StartupInfoEx startup, out ProcessInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(IntPtr process, out uint code);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(IntPtr process, uint code);
}
