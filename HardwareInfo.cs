using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Microsoft.Win32;

namespace LauncherMotores;

sealed class HardwareReport
{
    public string Cpu { get; set; } = "No detectada";
    public string Gpu { get; set; } = "No detectada";
    public string? GpuSecondary { get; set; }
    public string Ram { get; set; } = "No detectada";
    public string Os { get; set; } = "No detectado";
    public string Uptime { get; set; } = "";
    public string Locale { get; set; } = "";
    public string PowerPlan { get; set; } = "No detectado";
    public List<(string Letter, string Detail)> Disks { get; set; } = [];
    public string Display { get; set; } = "No detectada";
    public string Defender { get; set; } = "No detectado";
    public string GpuVendor { get; set; } = "desconocida";

    public string Text()
    {
        var lines = new List<string>
        {
            "CPU      " + Cpu,
            "GPU      " + Gpu,
        };
        if (!string.IsNullOrWhiteSpace(GpuSecondary))
            lines.Add("GPU 2    " + GpuSecondary);
        lines.Add("RAM      " + Ram);
        lines.Add("SO       " + Os);
        // Discos arriba: si no, el box los cortaba al final.
        if (Disks.Count == 0)
            lines.Add("DISCO    No detectado");
        else
            foreach (var (letter, detail) in Disks)
                lines.Add(letter.PadRight(8) + " " + detail);
        lines.Add("PANTALLA " + Display);
        lines.Add("UPTIME   " + Uptime);
        lines.Add("IDIOMA   " + Locale);
        lines.Add("PLAN     " + PowerPlan);
        lines.Add("DEFENDER " + Defender);
        return string.Join(Environment.NewLine, lines);
    }
}

static class HardwareInfo
{
    public static HardwareReport Detect(int dpi)
    {
        var specs = new HardwareReport();
        const string nd = "No detectada";

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString()?.Trim() ?? nd;
                name = name.Replace(" with Radeon Graphics", "", StringComparison.OrdinalIgnoreCase).Trim();
                var cores = obj["NumberOfCores"]?.ToString() ?? "?";
                var threads = obj["NumberOfLogicalProcessors"]?.ToString() ?? "?";
                var simd = Avx2.IsSupported ? "AVX2" : Avx.IsSupported ? "AVX" : "—";
                specs.Cpu = name + " · " + cores + "C/" + threads + "T · " + simd;
                break;
            }
        }
        catch (ManagementException)
        {
            specs.Cpu = nd;
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, AdapterRAM, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController");
            var gpus = new List<(string Name, ulong? Vram, string Driver, string? Date, string Pnp)>();
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                var pnp = obj["PNPDeviceID"]?.ToString() ?? "";
                ulong? vram = ReadVram(name, pnp);
                if (vram == null && obj["AdapterRAM"] != null)
                {
                    try
                    {
                        var raw = Convert.ToUInt64(obj["AdapterRAM"]);
                        if (raw > 0 && raw < 0x800000000000 && raw > 4294967296UL)
                            vram = raw;
                    }
                    catch (Exception)
                    {
                    }
                }

                string? date = null;
                try
                {
                    if (obj["DriverDate"] != null)
                        date = ManagementDateTimeConverter.ToDateTime(obj["DriverDate"].ToString()!).ToString("MM/yyyy");
                }
                catch (Exception)
                {
                }

                gpus.Add((name, vram, FormatDriver(obj["DriverVersion"]), date, pnp));
            }

            if (gpus.Count == 0)
            {
                specs.Gpu = nd;
            }
            else
            {
                var primary = gpus.FindIndex(g =>
                    !g.Pnp.Contains("ROOT\\", StringComparison.OrdinalIgnoreCase) &&
                    (g.Pnp.Contains("PCI\\", StringComparison.OrdinalIgnoreCase) ||
                     g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
                     g.Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
                     g.Name.Contains("GeForce", StringComparison.OrdinalIgnoreCase)));
                if (primary < 0)
                    primary = 0;
                specs.Gpu = FormatGpu(gpus[primary], compact: false);
                specs.GpuVendor = VendorOf(gpus[primary].Name);
                specs.GpuSecondary = gpus
                    .Where((_, index) => index != primary)
                    .Select(g => FormatGpu(g, compact: true))
                    .FirstOrDefault();
            }
        }
        catch (ManagementException)
        {
            specs.Gpu = nd;
        }

        try
        {
            ulong totalKb = 0;
            using (var os = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize FROM Win32_OperatingSystem"))
            {
                foreach (ManagementObject obj in os.Get())
                    totalKb = Convert.ToUInt64(obj["TotalVisibleMemorySize"]);
            }

            var sticks = new List<(ulong Cap, uint Speed)>();
            using (var mem = new ManagementObjectSearcher("SELECT Capacity, Speed FROM Win32_PhysicalMemory"))
            {
                foreach (ManagementObject obj in mem.Get())
                {
                    var cap = obj["Capacity"] != null ? Convert.ToUInt64(obj["Capacity"]) : 0;
                    var speed = obj["Speed"] != null ? Convert.ToUInt32(obj["Speed"]) : 0;
                    if (cap > 0)
                        sticks.Add((cap, speed));
                }
            }

            var totalGb = (totalKb / 1024.0 / 1024.0).ToString("0");
            if (sticks.Count == 0)
            {
                specs.Ram = totalGb + " GB";
            }
            else
            {
                var speed = sticks.FirstOrDefault(s => s.Speed > 0).Speed;
                var speedTxt = speed > 0 ? "DDR4 " + speed : "vel. N/D";
                var stickGb = (sticks[0].Cap / 1024.0 / 1024.0 / 1024.0).ToString("0");
                var channel = sticks.Count >= 2 ? "dual channel" : "single stick";
                specs.Ram = sticks.Count > 1
                    ? totalGb + " GB · " + speedTxt + " · " + sticks.Count + "×" + stickGb + " GB " + channel
                    : totalGb + " GB · " + speedTxt + " · " + channel;
            }
        }
        catch (ManagementException)
        {
            specs.Ram = nd;
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                var caption = obj["Caption"]?.ToString()?.Trim().Replace("Microsoft ", "") ?? "";
                var build = obj["BuildNumber"]?.ToString() ?? "";
                var arch = obj["OSArchitecture"]?.ToString() ?? "";
                specs.Os = caption + " · build " + build + " · " + arch;
                break;
            }
        }
        catch (ManagementException)
        {
            specs.Os = nd;
        }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                var boot = ManagementDateTimeConverter.ToDateTime(obj["LastBootUpTime"].ToString()!);
                var up = DateTime.Now - boot;
                specs.Uptime = (int)up.TotalDays + " d " + up.Hours + " h · reinicio: " + boot.ToString("dd/MM/yyyy HH:mm");
                break;
            }
        }
        catch (Exception)
        {
            var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            specs.Uptime = (int)up.TotalDays + " d " + up.Hours + " h";
        }

        try
        {
            specs.Locale = CultureInfo.CurrentUICulture.Name + " · " + TimeZoneInfo.Local.Id + " · PC: " + Environment.MachineName;
        }
        catch (Exception)
        {
            specs.Locale = Environment.MachineName;
        }

        specs.PowerPlan = ReadPowerPlan();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).OrderBy(d => d.Name))
        {
            var letter = drive.Name.TrimEnd('\\');
            var free = (drive.AvailableFreeSpace / 1024.0 / 1024.0 / 1024.0).ToString("0");
            specs.Disks.Add((letter, free + " GB libre · " + DiskKind(letter)));
        }

        specs.Display = ReadDisplay(dpi);
        specs.Defender = ReadDefender();
        return specs;
    }

    static string VendorOf(string gpu)
    {
        if (gpu.Contains("nvidia", StringComparison.OrdinalIgnoreCase) || gpu.Contains("geforce", StringComparison.OrdinalIgnoreCase))
            return "nvidia";
        if (gpu.Contains("amd", StringComparison.OrdinalIgnoreCase) || gpu.Contains("radeon", StringComparison.OrdinalIgnoreCase))
            return "amd";
        if (gpu.Contains("intel", StringComparison.OrdinalIgnoreCase))
            return "intel";
        return "desconocida";
    }

    static string FormatDriver(object? raw)
    {
        var text = raw?.ToString()?.Trim();
        if (string.IsNullOrEmpty(text))
            return "—";
        if (text.Length >= 8 && text.All(char.IsDigit) && uint.TryParse(text, out var version))
        {
            var a = (version >> 22) & 0x3FF;
            var b = (version >> 14) & 0xFF;
            var c = (version >> 6) & 0xFF;
            var d = version & 0x3F;
            return a + "." + b + "." + c + "." + d;
        }

        return text;
    }

    static string FormatGpu((string Name, ulong? Vram, string Driver, string? Date, string Pnp) gpu, bool compact)
    {
        var parts = new List<string> { gpu.Name };
        if (gpu.Vram is > 0)
            parts.Add((gpu.Vram.Value / 1024.0 / 1024.0 / 1024.0).ToString("0.#") + " GB");
        if (!compact)
        {
            if (gpu.Driver != "—")
                parts.Add("drv " + gpu.Driver);
            if (!string.IsNullOrEmpty(gpu.Date))
                parts.Add(gpu.Date);
        }
        else if (gpu.Name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase) ||
                 gpu.Pnp.Contains("ROOT\\", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("iGPU · inactiva");
        }

        return string.Join(" · ", parts);
    }

    static ulong? ReadVram(string wmiName, string pnp)
    {
        const string classGuid = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e715-11ce-b31e-08002be10318}";
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(classGuid);
            if (root == null)
                return null;
            foreach (var subName in root.GetSubKeyNames())
            {
                if (subName.Length == 0 || !subName.All(char.IsDigit))
                    continue;
                using var sub = root.OpenSubKey(subName);
                var desc = sub?.GetValue("DriverDesc")?.ToString()?.Trim();
                if (string.IsNullOrEmpty(desc) || !SameGpu(wmiName, desc))
                    continue;
                var value = sub!.GetValue("HardwareInformation.qwMemorySize");
                if (value is long number && number > 0)
                    return (ulong)number;
                if (value is int integer && integer > 0)
                    return (ulong)integer;
                if (value is byte[] bytes && bytes.Length >= 8)
                    return BitConverter.ToUInt64(bytes, 0);
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    static bool SameGpu(string wmiName, string registryName)
    {
        var left = CleanGpu(wmiName);
        var right = CleanGpu(registryName);
        if (left.Equals(right, StringComparison.OrdinalIgnoreCase))
            return true;
        if (left.Contains(right, StringComparison.OrdinalIgnoreCase) || right.Contains(left, StringComparison.OrdinalIgnoreCase))
            return true;
        var modelLeft = ModelOf(left);
        var modelRight = ModelOf(right);
        if (modelLeft.Length > 0 && modelLeft.Equals(modelRight, StringComparison.OrdinalIgnoreCase))
            return true;
        var shared = Tokens(left).Count(token => Tokens(right).Contains(token));
        return shared >= 2;
    }

    static string CleanGpu(string name) =>
        name.Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("  ", " ")
            .Trim();

    static string ModelOf(string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(name, @"(GTX|RTX|RX|Arc)\s*[\w\s\-]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success ? CleanGpu(match.Value) : "";
    }

    static HashSet<string> Tokens(string name)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(name, @"\d{3,4}|GTX|RTX|RX|Ti|SUPER|GeForce|Radeon|Arc"))
            tokens.Add(match.Value);
        return tokens;
    }

    static string ReadPowerPlan()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powercfg.exe",
                Arguments = "/getactivescheme",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process == null)
                return "No detectado";
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            var line = output.Split('\n').Select(item => item.Trim()).FirstOrDefault(item => item.Contains('(') && item.Contains(')'));
            if (line == null)
                return "No detectado";
            var start = line.IndexOf('(');
            var end = line.LastIndexOf(')');
            return start >= 0 && end > start ? line[(start + 1)..end].Trim() : line;
        }
        catch (Exception)
        {
            return "No detectado";
        }
    }

    static string DiskKind(string deviceId) => OnSta(() => DiskKindCore(deviceId), "—");

    static string DiskKindCore(string deviceId)
    {
        deviceId = deviceId.Trim();
        if (!deviceId.EndsWith(':'))
            deviceId += ":";
        try
        {
            var scope = new ManagementScope(@"\\.\root\cimv2");
            scope.Connect();
            using var logical = new ManagementObject(scope, new ManagementPath("Win32_LogicalDisk.DeviceID=\"" + deviceId + "\""), null);
            logical.Get();
            foreach (ManagementObject partition in logical.GetRelated("Win32_DiskPartition"))
            {
                foreach (ManagementObject drive in partition.GetRelated("Win32_DiskDrive"))
                {
                    var model = drive["Model"]?.ToString()?.Trim() ?? "";
                    if (model.Contains("NVMe", StringComparison.OrdinalIgnoreCase))
                        return "NVMe";
                    var index = Convert.ToInt32(drive["Index"] ?? 0);
                    var stored = StoredDiskKind(index);
                    if (!string.IsNullOrEmpty(stored))
                        return stored;
                    var media = drive["MediaType"]?.ToString() ?? "";
                    if (media.Contains("SSD", StringComparison.OrdinalIgnoreCase) || model.Contains("SSD", StringComparison.OrdinalIgnoreCase))
                        return "SSD";
                    uint? rotation = drive["RotationRate"] != null ? Convert.ToUInt32(drive["RotationRate"]) : null;
                    if (rotation == 0)
                        return "SSD";
                    if (rotation > 0)
                        return "HDD";
                    var iface = drive["InterfaceType"]?.ToString() ?? "";
                    if (iface.Equals("IDE", StringComparison.OrdinalIgnoreCase))
                        return "HDD";
                    if (iface.Equals("SCSI", StringComparison.OrdinalIgnoreCase))
                        return "SSD";
                }
            }
        }
        catch (Exception)
        {
        }

        return "—";
    }

    static string? StoredDiskKind(int index)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT BusType, MediaType FROM MSFT_PhysicalDisk WHERE DeviceId='" + index + "'");
            foreach (ManagementObject disk in searcher.Get())
            {
                if (Convert.ToInt32(disk["BusType"] ?? 0) == 17)
                    return "NVMe";
                return Convert.ToInt32(disk["MediaType"] ?? 0) switch
                {
                    3 => "HDD",
                    4 => "SSD",
                    _ => null,
                };
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    static T OnSta<T>(Func<T> action, T fallback)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return action();
        T? result = default;
        using var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception) { }
            finally { done.Set(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        done.Wait(TimeSpan.FromSeconds(8));
        return result ?? fallback;
    }

    static string ReadDisplay(int dpi)
    {
        try
        {
            var screen = Screen.PrimaryScreen;
            if (screen == null)
                return "No detectada";
            var bounds = screen.Bounds;
            var scale = (int)Math.Round(dpi / 96.0 * 100);
            var hz = 0;
            var mode = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            if (EnumDisplaySettings(null, -1, ref mode))
                hz = mode.Frequency;
            return bounds.Width + "×" + bounds.Height + (hz > 0 ? " · " + hz + " Hz" : "") + " · escala " + scale + "%";
        }
        catch (Exception)
        {
            return "No detectada";
        }
    }

    static string ReadDefender()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Defender",
                "SELECT RealTimeProtectionEnabled FROM MSFT_MpComputerStatus");
            foreach (ManagementObject obj in searcher.Get())
                return obj["RealTimeProtectionEnabled"] is true ? "Realtime ON" : "Realtime OFF";
        }
        catch (Exception)
        {
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender\Real-Time Protection");
            if (key?.GetValue("DisableRealtimeMonitoring") is int disabled)
                return disabled == 0 ? "Realtime ON" : "Realtime OFF";
        }
        catch (Exception)
        {
        }

        return "No detectado";
    }

    [DllImport("user32.dll", CharSet = CharSet.Ansi)]
    static extern bool EnumDisplaySettings(string? device, int mode, ref DevMode devMode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public short SpecVersion;
        public short DriverVersion;
        public short Size;
        public short DriverExtra;
        public int Fields;
        public int PositionX;
        public int PositionY;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public short LogPixels;
        public int BitsPerPel;
        public int PelsWidth;
        public int PelsHeight;
        public int DisplayFlags;
        public int Frequency;
        public int IcmMethod;
        public int IcmIntent;
        public int MediaType;
        public int DitherType;
        public int Reserved1;
        public int Reserved2;
        public int PanningWidth;
        public int PanningHeight;
    }
}
