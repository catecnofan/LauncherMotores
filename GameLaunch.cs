using System.Diagnostics;

namespace LauncherMotores;

static class GameLaunch
{
    public static string FindGameExe(string gameFolder)
    {
        if (!Directory.Exists(gameFolder))
            throw new InvalidOperationException("La carpeta del juego no existe.");

        // Igual que jaxe.ps1 Get-GameExe: el Name de MicrosoftGame.Config.
        var config = Path.Combine(gameFolder, "MicrosoftGame.Config");
        if (File.Exists(config))
        {
            var match = System.Text.RegularExpressions.Regex.Match(
                File.ReadAllText(config),
                @"<Executable\s+Name=""([^""]+)""",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var named = Path.Combine(gameFolder, match.Groups[1].Value);
                if (File.Exists(named))
                    return named;
            }
        }

        var scarlett = Path.Combine(gameFolder, "game_scarlett_master.exe");
        if (File.Exists(scarlett))
            return scarlett;

        var exes = Directory.EnumerateFiles(gameFolder, "*.exe", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (exes.Count == 0)
            throw new InvalidOperationException("En la carpeta del juego no hay un .exe.");

        var preferred = exes.FirstOrDefault(path =>
            Path.GetFileName(path).Contains("game", StringComparison.OrdinalIgnoreCase));

        return preferred ?? exes[0];
    }

    public static string FindEngineExe(EngineEntry engine)
    {
        var root = ConfigStore.InstallFolder(engine);
        if (!Directory.Exists(root))
            throw new InvalidOperationException(engine.Name + " todavía no está descargado.");

        if (!string.IsNullOrWhiteSpace(engine.RelativeExe))
        {
            var configured = Path.GetFullPath(Path.Combine(root, engine.RelativeExe));
            var rootFull = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
            if (!configured.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(configured))
                throw new InvalidOperationException("El exe indicado no está dentro de " + engine.Name + ".");
            return configured;
        }

        var wanted = ExeFileName(engine);
        var found = FindOwnExe(root, wanted);
        if (found is null)
            throw new InvalidOperationException("El zip de " + engine.Name + " no trae " + wanted + ".");
        return found;
    }

    static string ExeFileName(EngineEntry engine)
    {
        var id = engine.Id + " " + engine.Name;
        if (id.Contains("jaxe", StringComparison.OrdinalIgnoreCase))
            return "jaxe.exe";
        if (id.Contains("darner", StringComparison.OrdinalIgnoreCase))
            return "darner.exe";
        if (id.Contains("victory", StringComparison.OrdinalIgnoreCase))
            return "victory.exe";
        throw new InvalidOperationException(engine.Name + " no tiene definido su propio ejecutable.");
    }

    static string? FindOwnExe(string root, string fileName)
    {
        if (fileName.Equals("jaxe.exe", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var relative in new[] { @"target\diag\jaxe.exe", @"target\release\jaxe.exe" })
            {
                var path = Path.Combine(root, relative);
                if (File.Exists(path))
                    return path;
            }
        }

        return Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories).FirstOrDefault();
    }

    public static string CacheFor(EngineEntry engine, string cacheRoot) =>
        Path.Combine(cacheRoot, engine.Id, engine.Console == "series-x" ? "series-x" : "series-s");

    public static bool HasPipelineBook(string cacheFolder)
    {
        var book = Path.Combine(cacheFolder, "pipelines", "known-pipelines.bin");
        try
        {
            return File.Exists(book) && new FileInfo(book).Length > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // CDN seed → caché del perfil. Solo Victory/JAXE. No pisa book existente. No toca host/warm-done.
    public static int SeedPipelineBook(
        EngineEntry engine,
        string cacheFolder,
        string? engineFolder = null,
        IProgress<string>? output = null)
    {
        var kind = EngineOptions.Kind(engine);
        if (kind is not (EngineKind.Victory or EngineKind.JaxeNvidia or EngineKind.JaxeAmd))
            return 0;
        if (HasPipelineBook(cacheFolder))
            return 0;

        var root = engineFolder;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            root = ConfigStore.InstallFolder(engine);
        if (!Directory.Exists(root))
            return 0;

        var sourceBook = Path.Combine(root, "known-pipelines.bin");
        if (!File.Exists(sourceBook) || new FileInfo(sourceBook).Length == 0)
        {
            sourceBook = Directory.EnumerateFiles(root, "known-pipelines.bin", SearchOption.AllDirectories)
                .FirstOrDefault() ?? "";
            if (sourceBook.Length == 0 || new FileInfo(sourceBook).Length == 0)
                return 0;
            root = Path.GetDirectoryName(sourceBook)!;
        }

        var dest = Path.Combine(cacheFolder, "pipelines");
        Directory.CreateDirectory(dest);
        var copied = 0;
        foreach (var name in new[]
                 {
                     "known-pipelines.bin",
                     "known-shaders.bin",
                     "early-pipelines.txt",
                     "static-samplers.txt",
                 })
        {
            var from = Path.Combine(root, name);
            if (!File.Exists(from) || new FileInfo(from).Length == 0)
                continue;
            File.Copy(from, Path.Combine(dest, name), overwrite: true);
            copied++;
            output?.Report("Seed pipelines: " + name);
        }

        if (copied > 0)
            output?.Report("Book de pipelines listo en " + dest);
        return copied;
    }

    public static string DarnerHome() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "darner");

    public static string NvidiaSdkRoot() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LauncherMotores",
            "nvidia-sdk");

    public static string StreamlineBin() =>
        Path.Combine(NvidiaSdkRoot(), "Streamline", "bin", "x64");

    public static bool NvidiaSdkReady()
    {
        var bin = StreamlineBin();
        return File.Exists(Path.Combine(bin, "sl.interposer.dll")) &&
               File.Exists(Path.Combine(bin, "nvngx_dlss.dll"));
    }

    // Una sola carpeta compartida para JAXE / Victory / Darner (no tres copias en el CDN).
    public static void EnsureNvidiaSdk(IProgress<string>? output = null)
    {
        if (NvidiaSdkReady())
        {
            output?.Report("DLSS/Streamline listo en " + StreamlineBin());
            return;
        }

        var shared = NvidiaSdkRoot();
        var darnerSdk = Path.Combine(DarnerHome(), "nvidia-sdk");
        var darnerBin = Path.Combine(darnerSdk, "Streamline", "bin", "x64");
        if (File.Exists(Path.Combine(darnerBin, "sl.interposer.dll")))
        {
            output?.Report("Copiando Streamline desde la carpeta de Darner…");
            CopyDirectory(darnerSdk, shared);
            if (NvidiaSdkReady())
            {
                output?.Report("DLSS/Streamline listo en " + StreamlineBin());
                return;
            }
        }

        output?.Report("Descargando DLSS/Streamline desde NVIDIA (~70 MB)…");
        Directory.CreateDirectory(DarnerHome());
        var exe = FindEngineExe(new EngineEntry { Id = "darner", Name = "Darner" });
        var info = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        info.ArgumentList.Add("get-dlss");
        info.Environment["DARNER_HOME"] = DarnerHome();
        using (var process = Process.Start(info)
            ?? throw new InvalidOperationException("No pude iniciar darner get-dlss."))
        {
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (!string.IsNullOrWhiteSpace(stdout))
                output?.Report(stdout.Trim());
            if (!string.IsNullOrWhiteSpace(stderr))
                output?.Report(stderr.Trim());
            if (process.ExitCode != 0)
                throw new InvalidOperationException("darner get-dlss terminó con código " + process.ExitCode + ".");
        }

        if (!Directory.Exists(darnerSdk))
            throw new InvalidOperationException("get-dlss terminó pero no está " + darnerSdk + ".");
        CopyDirectory(darnerSdk, shared);
        if (!NvidiaSdkReady())
            throw new InvalidOperationException("Faltan sl.interposer.dll / nvngx_dlss.dll en " + StreamlineBin() + ".");
        output?.Report("DLSS/Streamline listo en " + StreamlineBin());
    }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, dir));
            Directory.CreateDirectory(target);
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    public static bool WantsNvidiaDlss(EngineEntry engine) =>
        EngineOptions.Kind(engine) switch
        {
            EngineKind.JaxeNvidia => true,
            EngineKind.Victory => engine.Image.Equals("dlss", StringComparison.OrdinalIgnoreCase),
            EngineKind.Darner => !engine.Image.Equals("off", StringComparison.OrdinalIgnoreCase) &&
                                 !engine.Image.Equals("native", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };

    static void ApplyNvidiaStreamline(EngineEntry engine, ProcessStartInfo info)
    {
        if (!NvidiaSdkReady())
            return;
        var bin = StreamlineBin();
        switch (EngineOptions.Kind(engine))
        {
            case EngineKind.JaxeNvidia:
                info.Environment["JAXE_STREAMLINE_DIR"] = bin;
                info.Environment["JAXE_DLSS_DIR"] = bin;
                break;
            case EngineKind.Victory:
                info.Environment["VICTORY_STREAMLINE_DIR"] = bin;
                break;
            case EngineKind.Darner:
                info.Environment["DARNER_STREAMLINE_DIR"] = bin;
                break;
        }
    }

    // Como `darner rig --write`: preset LOW/auto para esta PC, sin pregunta Y/n.
    // Si ya hay DARNER_MENU_AUTO, no toca nada.
    public static void EnsureDarnerBaseSettings(IProgress<string>? output = null)
    {
        var home = DarnerHome();
        Directory.CreateDirectory(home);
        var settings = Path.Combine(home, "darner-settings.txt");
        if (File.Exists(settings))
        {
            var text = File.ReadAllText(settings);
            if (text.Contains("DARNER_MENU_AUTO=", StringComparison.Ordinal) &&
                text.Contains("DARNER_MENU_PRESET=", StringComparison.Ordinal))
                return;
        }

        var exe = FindEngineExe(new EngineEntry { Id = "darner", Name = "Darner" });
        var info = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        info.ArgumentList.Add("rig");
        info.ArgumentList.Add("--home");
        info.ArgumentList.Add(home);
        info.ArgumentList.Add("--write");
        info.Environment["DARNER_HOME"] = home;
        output?.Report("darner rig --write (preset automático para esta PC)");
        using var process = Process.Start(info)
            ?? throw new InvalidOperationException("No pude iniciar darner rig.");
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (!string.IsNullOrWhiteSpace(stdout))
            output?.Report(stdout.Trim());
        if (!string.IsNullOrWhiteSpace(stderr))
            output?.Report(stderr.Trim());
        if (process.ExitCode != 0)
            throw new InvalidOperationException("darner rig terminó con código " + process.ExitCode + ".");
    }

    // Stamp tras compile OK (exe|perfil). Sin stamp no asumimos listo, salvo bootstrap de caché ya hecha.
    public static bool ShadersReady(EngineEntry engine, string cacheFolder)
    {
        var kind = EngineOptions.Kind(engine);
        if (kind is not (EngineKind.Victory or EngineKind.JaxeNvidia or EngineKind.JaxeAmd))
            return false;
        if (CountShaderCacheFiles(cacheFolder) <= 0)
            return false;

        var expected = ShaderStamp(engine);
        var stamp = Path.Combine(cacheFolder, "shaders-stamp.txt");
        try
        {
            if (File.Exists(stamp) &&
                string.Equals(File.ReadAllText(stamp).Trim(), expected, StringComparison.Ordinal))
                return true;

            // Caché ya poblada (PC que compiló antes del stamp): adoptar una vez, no forzar horas.
            if (CountShaderCacheFiles(cacheFolder) < 1000)
                return false;
            MarkShadersReady(engine, cacheFolder);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool VictoryShadersReady(EngineEntry engine, string cacheFolder) =>
        EngineOptions.Kind(engine) == EngineKind.Victory && ShadersReady(engine, cacheFolder);

    public static void MarkShadersReady(EngineEntry engine, string cacheFolder)
    {
        var kind = EngineOptions.Kind(engine);
        if (kind is not (EngineKind.Victory or EngineKind.JaxeNvidia or EngineKind.JaxeAmd))
            return;
        Directory.CreateDirectory(cacheFolder);
        File.WriteAllText(Path.Combine(cacheFolder, "shaders-stamp.txt"), ShaderStamp(engine));
    }

    public static void MarkVictoryShadersReady(EngineEntry engine, string cacheFolder) =>
        MarkShadersReady(engine, cacheFolder);

    // Darner preload = shaders+pipelines juntos. Un solo stamp.
    public static bool DarnerReady(EngineEntry engine, string cacheFolder)
    {
        if (EngineOptions.Kind(engine) != EngineKind.Darner)
            return false;
        if (CountShaderCacheFiles(cacheFolder) <= 0)
            return false;

        var expected = PipelineStamp(engine);
        var stamp = Path.Combine(cacheFolder, "darner-stamp.txt");
        try
        {
            if (File.Exists(stamp) &&
                string.Equals(File.ReadAllText(stamp).Trim(), expected, StringComparison.Ordinal))
                return true;

            var warmDone = Path.Combine(cacheFolder, "pipelines", "warm-done.txt");
            if (!File.Exists(warmDone) || new FileInfo(warmDone).Length == 0)
                return false;
            if (CountShaderCacheFiles(cacheFolder) < 1000)
                return false;
            MarkDarnerReady(engine, cacheFolder);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void MarkDarnerReady(EngineEntry engine, string cacheFolder)
    {
        if (EngineOptions.Kind(engine) != EngineKind.Darner)
            return;
        Directory.CreateDirectory(cacheFolder);
        File.WriteAllText(Path.Combine(cacheFolder, "darner-stamp.txt"), PipelineStamp(engine));
    }

    // warm ya hecho para este exe/perfil. No volver a warm en cada Lanzar.
    public static bool PipelinesReady(EngineEntry engine, string cacheFolder)
    {
        var kind = EngineOptions.Kind(engine);
        if (kind is not (EngineKind.Victory or EngineKind.JaxeNvidia or EngineKind.JaxeAmd))
            return false;
        if (!HasPipelineBook(cacheFolder))
            return false;

        var expected = PipelineStamp(engine);
        var stamp = Path.Combine(cacheFolder, "pipelines-stamp.txt");
        try
        {
            if (File.Exists(stamp) &&
                string.Equals(File.ReadAllText(stamp).Trim(), expected, StringComparison.Ordinal))
                return true;

            // Caché ya calentada (warm-done del motor) con el mismo exe/perfil → adoptar y no rehacer.
            var warmDone = Path.Combine(cacheFolder, "pipelines", "warm-done.txt");
            if (!File.Exists(warmDone) || new FileInfo(warmDone).Length == 0)
                return false;
            if (kind == EngineKind.Victory && !ShadersReady(engine, cacheFolder))
                return false;

            MarkPipelinesReady(engine, cacheFolder);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void MarkPipelinesReady(EngineEntry engine, string cacheFolder)
    {
        var kind = EngineOptions.Kind(engine);
        if (kind is not (EngineKind.Victory or EngineKind.JaxeNvidia or EngineKind.JaxeAmd))
            return;
        Directory.CreateDirectory(cacheFolder);
        File.WriteAllText(Path.Combine(cacheFolder, "pipelines-stamp.txt"), PipelineStamp(engine));
    }

    public static void StopVictoryToolProcesses() =>
        StopCompileProcesses(new EngineEntry { Id = "victory", Name = "Victory" });

    // Mata solo el compile del motor actual (shaders/warm/preload), no el juego en Lanzar.
    public static void StopCompileProcesses(EngineEntry engine)
    {
        var (exeName, markers) = EngineOptions.Kind(engine) switch
        {
            EngineKind.Victory => ("victory.exe", new[] { " shaders", " warm" }),
            EngineKind.JaxeNvidia or EngineKind.JaxeAmd => ("jaxe.exe", new[] { " shaders", " warm" }),
            EngineKind.Darner => ("darner.exe", new[] { " preload", " shaders", " warm" }),
            _ => (null, Array.Empty<string>()),
        };
        if (exeName is null)
            return;

        try
        {
            using var search = new System.Management.ManagementObjectSearcher(
                "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = '" + exeName + "'");
            foreach (var item in search.Get())
            {
                try
                {
                    var line = item["CommandLine"]?.ToString() ?? "";
                    if (!markers.Any(m => line.Contains(m, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (!int.TryParse(item["ProcessId"]?.ToString(), out var id))
                        continue;
                    using var kill = Process.Start(new ProcessStartInfo
                    {
                        FileName = Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                        Arguments = "/PID " + id + " /T /F",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    });
                    kill?.WaitForExit(5000);
                }
                catch (Exception)
                {
                }
                finally
                {
                    item.Dispose();
                }
            }
        }
        catch (Exception)
        {
        }
    }

    static string ShaderStamp(EngineEntry engine)
    {
        var exe = FindEngineExe(engine);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exe)));
        if (EngineOptions.Kind(engine) == EngineKind.Victory)
        {
            var rays = engine.Rays is "software" or "hardware" ? "rt" : "nort";
            return hash + "|" + engine.Console + "|" + rays;
        }

        return hash + "|" + engine.Console;
    }

    static string VictoryShaderStamp(EngineEntry engine) => ShaderStamp(engine);

    static string PipelineStamp(EngineEntry engine) => ShaderStamp(engine);

    public static async Task RunToolAsync(
        EngineEntry engine,
        string gameFolder,
        string cacheFolder,
        IReadOnlyList<string> arguments,
        IProgress<string> output,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(cacheFolder);

        // JAXE: botones separados como Victory (shaders | pipelines).
        if (EngineOptions.Kind(engine) is EngineKind.JaxeNvidia or EngineKind.JaxeAmd)
        {
            var mode = arguments.Count > 0 && arguments[0].Equals("pipelines", StringComparison.OrdinalIgnoreCase)
                ? "pipelines"
                : "shaders";
            await RunJaxeCompileAsync(engine, gameFolder, cacheFolder, mode, output, cancellationToken);
            return;
        }

        var exe = FindEngineExe(engine);
        var info = StartInfo(engine, exe, gameFolder, cacheFolder, capture: true);
        output.Report(Path.GetFileName(exe) + " en " + exe);
        var toolArguments = ToolArguments(engine, arguments, gameFolder);
        foreach (var argument in toolArguments)
            info.ArgumentList.Add(argument);
        if (toolArguments.Count > 0)
            output.Report(string.Join(" ", toolArguments));

        ApplyEnv(engine, info);
        info.Environment["NO_COLOR"] = "1";
        var code = await PtyRun.RunAsync(info, output, cancellationToken);
        if (code != 0)
            throw new InvalidOperationException(engine.Name + " terminó con código " + code + ".");
    }

    // play-nvidia.ps1 ~925–996. mode = shaders | pipelines.
    // Pipelines: warm del book completo + WARM_ALL (zonas nuevas). Sin --used: no evita tirones.
    // En 3000- la caché del driver puede no retener todo; igual es lo único que apunta a zonas nuevas.
    static async Task RunJaxeCompileAsync(
        EngineEntry engine,
        string gameFolder,
        string cacheFolder,
        string mode,
        IProgress<string> output,
        CancellationToken cancellationToken)
    {
        var exe = FindEngineExe(engine);
        var archive = Path.Combine(gameFolder, "shaders.rpf");
        var from = File.Exists(archive) ? archive : gameFolder;
        var hasBook = HasPipelineBook(cacheFolder);

        if (mode.Equals("shaders", StringComparison.OrdinalIgnoreCase))
        {
            output.Report("jaxe shaders (traduce shaders.rpf → caché del perfil)");
            await RunJaxeExeAsync(engine, exe, gameFolder, cacheFolder, output, cancellationToken, warmAll: false, "shaders", from);
            return;
        }

        if (!hasBook)
        {
            output.Report("Sin known-pipelines.bin: jaxe warm no tiene nada que calentar (0 known / 0 to make).");
            output.Report("Jugá una vez con este motor (JAXE_PIPELINE_BOOK=1) y después Compilar pipelines.");
            return;
        }

        output.Report("jaxe warm (todo el book, sin --used)");
        await RunJaxeExeAsync(engine, exe, gameFolder, cacheFolder, output, cancellationToken, warmAll: false, "warm");

        if (Rtx4000OrNewer() is null)
            output.Report("GPU mid-range: WARM_ALL igual; en 3000- la caché del driver puede no retener las ~83k.");
        else
            output.Report("GPU RTX 4000+: WARM_ALL completo");

        output.Report("jaxe warm JAXE_WARM_ALL=1 + JAXE_WARM_LIBRARY=0");
        await RunJaxeExeAsync(engine, exe, gameFolder, cacheFolder, output, cancellationToken, warmAll: true, "warm");
    }

    static async Task RunJaxeExeAsync(
        EngineEntry engine,
        string exe,
        string gameFolder,
        string cacheFolder,
        IProgress<string> output,
        CancellationToken cancellationToken,
        bool warmAll,
        params string[] args)
    {
        // StartInfo: WorkingDirectory = raíz del motor (como Push-Location $root), NO target\diag.
        // JAXE_CACHE_DIR = caché del launcher por perfil (series-s|x), misma ruta que Lanzar.
        var info = StartInfo(engine, exe, gameFolder, cacheFolder, capture: true);
        foreach (var argument in args)
            info.ArgumentList.Add(argument);
        output.Report(Path.GetFileName(exe) + " " + string.Join(" ", args));
        output.Report("cwd=" + info.WorkingDirectory);
        output.Report("JAXE_CACHE_DIR=" + cacheFolder);
        ApplyEnv(engine, info);
        info.Environment["NO_COLOR"] = "1";
        // No forzar JAXE_LOG=error: hace falta ver "N shaders in the cache" / progreso de warm.
        info.Environment.Remove("JAXE_LOG");
        info.Environment["JAXE_PIPELINE_BOOK"] = "1";
        if (warmAll)
        {
            // play-nvidia.ps1: segundo warm solo con estas dos.
            info.Environment["JAXE_WARM_ALL"] = "1";
            info.Environment["JAXE_WARM_LIBRARY"] = "0";
            output.Report("env JAXE_WARM_ALL=1 JAXE_WARM_LIBRARY=0");
        }
        else
            info.Environment.Remove("JAXE_WARM_LIBRARY");

        var code = await PtyRun.RunAsync(info, output, cancellationToken);
        if (code != 0)
            throw new InvalidOperationException(engine.Name + " terminó con código " + code + " (" + string.Join(' ', args) + ").");
    }

    public static int CountShaderCacheFiles(string cacheFolder)
    {
        var shaders = Path.Combine(cacheFolder, "shaders");
        if (!Directory.Exists(shaders))
            return 0;
        try
        {
            return Directory.EnumerateFiles(shaders, "*", SearchOption.AllDirectories).Count();
        }
        catch (Exception)
        {
            return 0;
        }
    }

    static IReadOnlyList<string> ToolArguments(EngineEntry engine, IReadOnlyList<string> arguments, string gameFolder)
    {
        if (EngineOptions.Kind(engine) == EngineKind.Darner)
        {
            // F1 PRELOAD SHADERS = `darner preload <folder> --all` (preload_ui.rs).
            // Sin --all: si hay lista used corta, warm hace 0 y el juego abre a ~0 FPS.
            return ["preload", gameFolder, "--all"];
        }

        if (arguments.Count > 0 && arguments[0].Equals("shaders", StringComparison.OrdinalIgnoreCase))
        {
            if (EngineOptions.Kind(engine) == EngineKind.Victory)
                return ["shaders", gameFolder, "--jobs", "16"];
            var archive = Path.Combine(gameFolder, "shaders.rpf");
            return ["shaders", File.Exists(archive) ? archive : gameFolder];
        }
        if (arguments.Count > 0 &&
            (arguments[0].Equals("pipelines", StringComparison.OrdinalIgnoreCase) ||
             arguments[0].Equals("prepare", StringComparison.OrdinalIgnoreCase)))
        {
            if (EngineOptions.Kind(engine) == EngineKind.Victory)
            {
                // Siempre warm completo. --used dejaba 2–3 y tirones en juego.
                // VI-BR original: --jobs 16 (shaders.log / warm.log).
                return ["warm", "--jobs", "16"];
            }
            return ["warm"];
        }
        return arguments;
    }

    static async Task PumpAsync(StreamReader reader, IProgress<string> output, CancellationToken cancellationToken)
    {
        var buffer = new char[4096];
        var pending = new System.Text.StringBuilder();
        var lastTick = 0L;
        while (true)
        {
            var read = await reader.ReadAsync(buffer, cancellationToken);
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

                var line = Clean(pending.ToString());
                pending.Clear();
                if (line.Length == 0)
                    continue;
                if (c == '\r')
                {
                    var now = Environment.TickCount64;
                    if (now - lastTick < 400)
                        continue;
                    lastTick = now;
                    output.Report("\r" + line);
                }
                else
                    output.Report(line);
            }
        }

        var tail = Clean(pending.ToString());
        if (tail.Length > 0)
            output.Report(tail);
    }

    static string Clean(string value)
    {
        var text = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\u001b' && i + 1 < value.Length && value[i + 1] == '[')
            {
                i += 2;
                while (i < value.Length && value[i] != 'm')
                    i++;
                continue;
            }

            text.Append(value[i]);
        }

        return text.ToString().Trim();
    }

    public static Process Start(EngineEntry engine, string gameFolder, string cacheFolder)
    {
        var gameExe = FindGameExe(gameFolder);
        var engineExe = FindEngineExe(engine);
        Directory.CreateDirectory(cacheFolder);

        var arguments = engine.Arguments.Trim();
        // Lanzar: sin redirect (el log al UI mataba el FPS). Compile sigue con capture.
        var jaxePlay = arguments.Length == 0 &&
            EngineOptions.Kind(engine) is EngineKind.JaxeNvidia or EngineKind.JaxeAmd;
        var info = StartInfo(engine, engineExe, gameFolder, cacheFolder, capture: false);
        info.CreateNoWindow = true;

        if (jaxePlay)
        {
            // Volver al play-nvidia/amd.ps1: aplica el perfil completo (antes ~20-25 FPS).
            // jaxe run pelado no trae PAIRED_FOR / BVH / etc. y el juego se va a ~5 FPS.
            var script = PlayScript(engine)
                ?? throw new InvalidOperationException("No está play-*.ps1 en " + ConfigStore.InstallFolder(engine) + "\\scripts.");
            EnsureJaxeMenuFile(engine);
            ApplyJaxePlayArgs(info, engine, script, gameExe, warmOnly: false);
            // Precompile va por la barra/logs del launcher (PlayAsync). Acá no repetir ni mostrar PS.
            info.ArgumentList.Add("-NoPrecompile");
            info.CreateNoWindow = true;
        }
        else if (arguments.Length == 0 && EngineOptions.Kind(engine) == EngineKind.Darner)
        {
            info.ArgumentList.Add("play");
            info.ArgumentList.Add(gameExe);
            if (engine.Console != "series-x")
                info.ArgumentList.Add("--series-s");
            var dlss = engine.Image.Trim().ToLowerInvariant();
            if (dlss is "off" or "native" or "")
                dlss = "off";
            else if (dlss is not ("dlaa" or "quality" or "balanced" or "performance" or "ultraperformance"))
                dlss = "performance";
            info.ArgumentList.Add("--dlss");
            info.ArgumentList.Add(dlss);
            if (engine.Fps is "30" or "60" or "120")
            {
                info.ArgumentList.Add("--fps");
                info.ArgumentList.Add(engine.Fps);
            }

            // RTX 30: sin DLSS frame gen nativo. F1 / MFG después.
            // Sin --preload acá: eso es Compilar todo / PlayAsync.
            info.RedirectStandardInput = true;
            info.CreateNoWindow = true;
        }
        else if (arguments.Length == 0)
        {
            // Victory de fábrica: run + PlayBase (no VIvidia `play`).
            info.ArgumentList.Add("run");
            info.ArgumentList.Add(gameExe);
            info.ArgumentList.Add("--execute");
            info.ArgumentList.Add("--console");
            info.ArgumentList.Add(engine.Console == "series-s" ? "series-s" : "series-x");
        }
        else
        {
            info.Arguments = arguments
                .Replace("{gameExe}", Quote(gameExe), StringComparison.OrdinalIgnoreCase)
                .Replace("{game}", Quote(gameFolder), StringComparison.OrdinalIgnoreCase)
                .Replace("{cache}", Quote(cacheFolder), StringComparison.OrdinalIgnoreCase);
        }

        ApplyEnv(engine, info);
        if (jaxePlay)
        {
            info.Environment["JAXE_PIPELINE_BOOK"] = "1";
            info.Environment["JAXE_MENU_FILE"] = Path.Combine(ConfigStore.InstallFolder(engine), "jaxe-settings.txt");
            info.Environment["JAXE_LOG"] = "error";
        }

        var process = Process.Start(info)
            ?? throw new InvalidOperationException("Windows no pudo iniciar " + engine.Name + ".");
        return process;
    }

    public static void Watch(Process process, IProgress<string> output)
    {
        _ = PumpAsync(process.StandardOutput, output, CancellationToken.None);
        _ = PumpAsync(process.StandardError, output, CancellationToken.None);
    }

    static ProcessStartInfo StartInfo(EngineEntry engine, string exe, string gameFolder, string cacheFolder, bool capture)
    {
        var jaxe = ExeFileName(engine).Equals("jaxe.exe", StringComparison.OrdinalIgnoreCase);
        var info = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = jaxe ? ConfigStore.InstallFolder(engine) : Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
            CreateNoWindow = capture,
            RedirectStandardOutput = capture,
            RedirectStandardError = capture,
        };

        var prefix = ExeFileName(engine) switch
        {
            "jaxe.exe" => "JAXE",
            "darner.exe" => "DARNER",
            _ => "VICTORY",
        };
        info.Environment[prefix + "_GAME_DIR"] = gameFolder;
        info.Environment[prefix + "_CACHE_DIR"] = cacheFolder;
        return info;
    }

    // Réplica de jaxe.ps1 líneas 111–140: powershell -File play-*.ps1 -Exe ... -Build diag -NoSmoothMotion ...
    static void ApplyJaxePlayArgs(
        ProcessStartInfo info,
        EngineEntry engine,
        string script,
        string gameExe,
        bool warmOnly)
    {
        info.FileName = "powershell.exe";
        info.WorkingDirectory = ConfigStore.InstallFolder(engine);
        info.ArgumentList.Clear();
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-ExecutionPolicy");
        info.ArgumentList.Add("Bypass");
        info.ArgumentList.Add("-File");
        info.ArgumentList.Add(script);
        info.ArgumentList.Add("-Exe");
        info.ArgumentList.Add(gameExe);
        info.ArgumentList.Add("-Build");
        info.ArgumentList.Add("diag");
        info.ArgumentList.Add("-NoSmoothMotion");
        if (warmOnly)
            info.ArgumentList.Add("-WarmOnly");

        if (engine.Console == "series-x")
        {
            info.ArgumentList.Add("-SeriesX");
            if (!engine.FrameGen)
            {
                info.ArgumentList.Add("-Lowest");
                info.ArgumentList.Add("1080");
            }
        }

        if (EngineOptions.Kind(engine) == EngineKind.JaxeNvidia)
        {
            if (engine.FrameGen)
            {
                info.ArgumentList.Add("-FrameGen");
                info.ArgumentList.Add("2");
            }
            else
                info.ArgumentList.Add("-NoFrameGen");
        }

        switch (engine.Rays)
        {
            case "software":
                info.ArgumentList.Add("-RayTracing");
                break;
            case "hardware":
                info.ArgumentList.Add("-HardwareRT");
                break;
        }

        if (engine.Borderless)
            info.ArgumentList.Add("-Fullscreen");
    }

    // jaxe.ps1 crea jaxe-settings.txt la primera vez con JAXE_FPS_CAP=40.
    static void EnsureJaxeMenuFile(EngineEntry engine)
    {
        var menu = Path.Combine(ConfigStore.InstallFolder(engine), "jaxe-settings.txt");
        if (File.Exists(menu))
            return;
        File.WriteAllText(
            menu,
            "# Saved by the F1 menu; play-nvidia.ps1 applies it over its own settings (an empty value: unset).\r\nJAXE_FPS_CAP=40\r\n");
    }

    static void ApplyEnv(EngineEntry engine, ProcessStartInfo info)
    {
        switch (EngineOptions.Kind(engine))
        {
            case EngineKind.JaxeNvidia:
                // Mismo entorno que jaxe.ps1 al apretar PLAY.
                info.Environment["JAXE_TITLE_FPS"] = engine.Fps is "30" or "60" or "120" ? engine.Fps : "40";
                // WARM_ALL solo RTX 4000+: en 3000/GTX la caché del driver no sostiene ~83k.
                if (Rtx4000OrNewer() is not null)
                    info.Environment["JAXE_WARM_ALL"] = "1";
                else
                    info.Environment.Remove("JAXE_WARM_ALL");
                info.Environment["JAXE_LOD_SCALE"] = "0.5"; // World detail Performance del launcher original
                info.Environment.Remove("JAXE_RENDER_SCALE");
                info.Environment.Remove("JAXE_DLSS_QUALITY");
                if (engine.Console != "series-x" && engine.Image == "dlss07")
                    info.Environment["JAXE_RENDER_SCALE"] = "0.7";
                else if (engine.Console != "series-x" && engine.Image == "dlaa")
                {
                    info.Environment["JAXE_RENDER_SCALE"] = "1";
                    info.Environment["JAXE_DLSS_QUALITY"] = "5";
                }
                if (!engine.Reflex)
                    info.Environment["JAXE_FG_REFLEX"] = "0";
                else
                    info.Environment.Remove("JAXE_FG_REFLEX");
                ApplyNvidiaStreamline(engine, info);
                break;
            case EngineKind.JaxeAmd:
                info.Environment["JAXE_TITLE_FPS"] = engine.Fps is "30" or "60" or "120" ? engine.Fps : "40";
                // AMD: sin WARM_ALL automático (equivalente a “3000 e inferior”).
                info.Environment.Remove("JAXE_WARM_ALL");
                info.Environment["JAXE_LOD_SCALE"] = "0.5";
                break;
            case EngineKind.Victory:
                ApplyVictory(engine, info);
                // Streamline solo si la UI pide DLSS; nativo = UPSCALER=6 (PlayBase).
                if (WantsNvidiaDlss(engine))
                    ApplyNvidiaStreamline(engine, info);
                break;
            case EngineKind.Darner:
                info.Environment["DARNER_PIPELINE_BOOK"] = "1";
                info.Environment["DARNER_HOME"] = DarnerHome();
                ApplyNvidiaStreamline(engine, info);
                break;
        }
    }

    static void ApplyVictory(EngineEntry engine, ProcessStartInfo info)
    {
        foreach (var (key, value) in PlayBase)
            info.Environment[key] = value;

        if (engine.Console == "series-x")
            ApplyOverlay(info, SeriesX);
        if (engine.Image == "dlss")
            ApplyOverlay(info, Dlss);

        switch (engine.Fps)
        {
            case "60":
                info.Environment["VICTORY_FRAME_INTERVAL_US"] = "16667";
                info.Environment["VICTORY_FRAME_TIMING"] = "1";
                break;
            case "120":
                info.Environment["VICTORY_FRAME_INTERVAL_US"] = "8333";
                info.Environment["VICTORY_FRAME_TIMING"] = "1";
                break;
            case "uncapped":
                info.Environment["VICTORY_FRAME_INTERVAL_US"] = "0";
                info.Environment["VICTORY_FRAME_TIMING"] = "1";
                break;
        }

        if (engine.Rays is "software" or "hardware")
        {
            info.Environment["VICTORY_BVH_BUILDER"] = "1";
            info.Environment.Remove("VICTORY_RT_MISS");
        }
        else
        {
            info.Environment["VICTORY_RT_MISS"] = "1";
            info.Environment.Remove("VICTORY_BVH_BUILDER");
        }

        info.Environment["VICTORY_PANEL"] = engine.Panel ? "1" : "0";
    }

    static void ApplyOverlay(ProcessStartInfo info, (string Key, string Value)[] pairs)
    {
        foreach (var (key, value) in pairs)
        {
            if (value.Length == 0)
                info.Environment.Remove(key);
            else
                info.Environment[key] = value;
        }
    }

    static readonly (string Key, string Value)[] PlayBase =
    [
        ("VICTORY_UPSCALER", "6"),
        ("VICTORY_MEMORY_CARD_MB", "1024"),
        ("VICTORY_DISPLAY_MODE", "1920x1080"),
        ("VICTORY_PIPELINE_BOOK", "1"),
        ("VICTORY_NO_WATCHDOG", "1"),
        ("VICTORY_D3D12_DRED", "light"),
        ("VICTORY_SKIP_PIPELINES", "none"),
        ("VICTORY_TEXTURE_NO_WAIT", "1"),
        ("VICTORY_RELAY", "2"),
        ("VICTORY_WIDE_BACK", "1"),
        ("VICTORY_CARD_REHASH_RUNS", "1"),
        ("VICTORY_JOIN_COPIES", "1"),
        ("VICTORY_INDIRECT_WINDOW", "1"),
        ("VICTORY_RELAY_COPY", "1"),
        ("VICTORY_CARD_STEPS", "2"),
        ("VICTORY_INDIRECT_BATCH", "2"),
        ("VICTORY_MAP_THREADS", "1"),
        ("VICTORY_TITLE_PRIORITIES", "0"),
        ("VICTORY_CARD_AWAKE", "0"),
        ("VICTORY_SHOW_AFTER", "1"),
        ("VICTORY_CARD_BUFFERS_MIN_KB", "64"),
        ("VICTORY_PORT_CONSTANTS", "0"),
        ("VICTORY_AMBIENT", "constant:0.1:0.5"),
        ("VICTORY_AMBIENT_OUTSIDE", "1:0.16"),
        ("VICTORY_AMBIENT_KEY", "0.2:8:room:air:geo"),
        ("VICTORY_AMBIENT_AIR", "0.8"),
        ("VICTORY_AMBIENT_DAY", "0.5:2"),
        ("VICTORY_AMBIENT_CONTRAST", "4:8"),
        ("VICTORY_AMBIENT_CUT", "3"),
        ("VICTORY_AMBIENT_AIR_SOFT", "1"),
        ("VICTORY_AMBIENT_EDGE", "4"),
        ("VICTORY_WAVE_PAIRED_FOR", "5dc3b25986622949,6f225b641c5b0708,1aa247ed3653b616,a1bf269d5b19f025"),
        ("VICTORY_EARLY_DEPTH_FOR", "d16aa6328e7f5025"),
        ("VICTORY_THIN", "1"),
        ("VICTORY_JOIN_PARTS", "8"),
        ("VICTORY_UPLOAD_AHEAD", "1"),
        ("VICTORY_PORT_GUARD", "1"),
        ("VICTORY_PORT_JOURNAL", "1"),
        ("VICTORY_CARD_TOUCHED", "1"),
        ("VICTORY_CARD_COMPARE_EVERY", "30"),
    ];

    static readonly (string Key, string Value)[] Dlss =
    [
        ("VICTORY_DLSS", "quality"),
        ("VICTORY_UPSCALER", ""),
        ("VICTORY_COMPOSE_SIZE", ""),
        ("VICTORY_RENDER_SCALE", ""),
    ];

    static readonly (string Key, string Value)[] SeriesX =
    [
        ("VICTORY_AMBIENT", "0.8"),
        ("VICTORY_AMBIENT_OUTSIDE", ""),
        ("VICTORY_AMBIENT_KEY", ""),
        ("VICTORY_AMBIENT_DAY", ""),
        ("VICTORY_AMBIENT_CONTRAST", ""),
        ("VICTORY_AMBIENT_AIR", ""),
        ("VICTORY_AMBIENT_AIR_SOFT", ""),
        ("VICTORY_AMBIENT_CUT", ""),
        ("VICTORY_AMBIENT_EDGE", ""),
        ("VICTORY_WAVE_WIDE_FALLBACK", "1"),
        ("VICTORY_SCALAR_MIN_MAX_SCC", "1"),
        ("VICTORY_QUAD_BROADCAST_GUARD", "1"),
        ("VICTORY_IMAGE_QUERY_EXTENT_ZERO", "1"),
        ("VICTORY_SWIZZLE_INACTIVE_ZERO", "1"),
        ("VICTORY_BPERMUTE_HALVES", "1"),
        ("VICTORY_CODE_TABLE_TRIM", "1"),
        ("VICTORY_WAVE_GROUP_COUNTER", "1"),
        ("VICTORY_TEXTURE_XOR", "1"),
        ("VICTORY_POOL_SMALL", "1"),
        ("VICTORY_SHRINK_FAR", "1"),
        ("VICTORY_TEXTURE_REFRESH_BUDGET", "1"),
        ("VICTORY_PARTIAL_WRITTEN", "1"),
        ("VICTORY_HOST_TEXTURE_SWEEP", "1"),
        ("VICTORY_HOLD_UNTIL_READY", "1"),
        ("VICTORY_POOL_GAPS_PERCENT", "25"),
        ("VICTORY_POOL_TRIM", "1"),
        ("VICTORY_COMPOSE_SIZE", "1920x1080"),
        ("VICTORY_RENDER_SCALE", "0.5"),
    ];

    static string? PlayScript(EngineEntry engine)
    {
        if (!ExeFileName(engine).Equals("jaxe.exe", StringComparison.OrdinalIgnoreCase))
            return null;
        var scripts = Path.Combine(ConfigStore.InstallFolder(engine), "scripts");
        if (!Directory.Exists(scripts))
            return null;
        var preferred = engine.Id.Contains("amd", StringComparison.OrdinalIgnoreCase) ? "play-amd.ps1" : "play-nvidia.ps1";
        var path = Path.Combine(scripts, preferred);
        if (File.Exists(path))
            return path;
        return Directory.EnumerateFiles(scripts, "play-*.ps1").FirstOrDefault();
    }

    public static string SuggestedConsole(out string reason)
    {
        var card = Rtx4000OrNewer();
        if (card is not null)
        {
            reason = card + " es RTX 4000 o superior. Queda en Series X.";
            return "series-x";
        }

        reason = "Queda en Series S. Series X solo en RTX 4000 o superior.";
        return "series-s";
    }

    static string? Rtx4000OrNewer()
    {
        try
        {
            using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (root == null)
                return null;
            foreach (var name in root.GetSubKeyNames())
            {
                if (name.Length == 0 || !name.All(char.IsDigit))
                    continue;
                using var sub = root.OpenSubKey(name);
                var desc = sub?.GetValue("DriverDesc")?.ToString();
                if (string.IsNullOrWhiteSpace(desc))
                    continue;
                var match = System.Text.RegularExpressions.Regex.Match(desc, @"RTX\s*(\d{4})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success && int.Parse(match.Groups[1].Value) >= 4000)
                    return desc.Trim();
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    public static string? LowMemoryWarning()
    {
        var status = new MemoryStatus { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status))
            return null;
        if (status.AvailPageFile >= 8L * 1024 * 1024 * 1024)
            return null;
        var free = status.AvailPageFile / 1024d / 1024 / 1024;
        return "Quedan " + free.ToString("0.0") + " GB para el juego. Si se cierra, cerrá el navegador y otras ventanas.";
    }

    static ulong VramBytes()
    {
        ulong best = 0;
        try
        {
            using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (root == null)
                return 0;
            foreach (var name in root.GetSubKeyNames())
            {
                if (name.Length == 0 || !name.All(char.IsDigit))
                    continue;
                using var sub = root.OpenSubKey(name);
                var value = sub?.GetValue("HardwareInformation.qwMemorySize");
                var size = value switch
                {
                    long number when number > 0 => (ulong)number,
                    int integer when integer > 0 => (ulong)integer,
                    byte[] bytes when bytes.Length >= 8 => BitConverter.ToUInt64(bytes, 0),
                    _ => 0ul,
                };
                if (size > best)
                    best = size;
            }
        }
        catch (Exception)
        {
        }

        return best;
    }

    static string Quote(string value)
    {
        if (value.Length == 0)
            return "\"\"";
        if (value.IndexOfAny([' ', '\t', '"']) < 0)
            return value;

        var text = new System.Text.StringBuilder(value.Length + 8);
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

    static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }
}
