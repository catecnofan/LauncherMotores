using System.IO.Compression;

namespace LauncherMotores;

static class EngineInstaller
{
    public static bool IsInstalled(EngineEntry engine)
    {
        var folder = ConfigStore.InstallFolder(engine);
        return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
    }

    public static bool HasPending(EngineEntry engine) =>
        Directory.Exists(ConfigStore.InstallFolder(engine) + ".pendiente");

    public static void ApplyPending(EngineEntry engine)
    {
        var current = ConfigStore.InstallFolder(engine);
        var pending = current + ".pendiente";
        if (!Directory.Exists(pending))
            throw new InvalidOperationException("No hay una descarga nueva para aplicar.");

        var previous = current + ".anterior";
        if (Directory.Exists(previous))
            Directory.Delete(previous, recursive: true);
        if (Directory.Exists(current))
            Directory.Move(current, previous);
        Directory.Move(pending, current);
    }

    public static async Task<string> DownloadAsync(
        EngineEntry engine,
        IProgress<DownloadProgress> progress,
        CancellationToken cancellationToken)
    {
        var url = engine.DownloadUrl.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("El link del CDN está vacío o no es http/https.");
        }

        var installFolder = ConfigStore.InstallFolder(engine);
        var staging = installFolder + ".descarga";
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);

        var tempFile = Path.Combine(Path.GetTempPath(), "LauncherMotores-" + engine.Id + ".bin");
        try
        {
            using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LauncherMotores");
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength;
            var fileName = FileNameFrom(response, uri);
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var output = File.Create(tempFile))
            {
                var buffer = new byte[1024 * 128];
                long received = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;
                    progress.Report(new DownloadProgress(received, total));
                }
            }

            if (!string.IsNullOrWhiteSpace(engine.Sha256))
            {
                var actual = await GameScan.HashFileAsync(tempFile, cancellationToken);
                if (!actual.Equals(engine.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("SHA-256 distinto. Esperado " + engine.Sha256.Trim() + ". Bajó " + actual + ".");
            }

            if (fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                ExtractZip(tempFile, staging);
            else
                File.Move(tempFile, Path.Combine(staging, fileName), overwrite: true);

            var destination = IsInstalled(engine) ? installFolder + ".pendiente" : installFolder;
            if (Directory.Exists(destination))
                Directory.Delete(destination, recursive: true);
            Directory.Move(staging, destination);
            return destination;
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    static string FileNameFrom(HttpResponseMessage response, Uri uri)
    {
        var fromHeader = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName;
        if (!string.IsNullOrWhiteSpace(fromHeader))
            return fromHeader.Trim().Trim('"');

        var name = Path.GetFileName(uri.LocalPath);
        return string.IsNullOrWhiteSpace(name) ? "motor.bin" : name;
    }

    static void ExtractZip(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(destination, entry.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(target, root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("El zip intenta escribir fuera de la carpeta del motor.");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }
}

readonly record struct DownloadProgress(long Received, long? Total);
