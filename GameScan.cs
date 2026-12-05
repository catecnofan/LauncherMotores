using System.Security.Cryptography;

namespace LauncherMotores;

sealed record GameFile(string Name, bool Present, long Bytes);

sealed record GameReport(string Folder, string? Executable, IReadOnlyList<GameFile> Files);

static class GameScan
{
    static readonly string[] Expected =
    [
        "game_scarlett_master.exe",
        "shaders.rpf",
        "MicrosoftGame.Config",
        "appxmanifest.xml",
    ];

    public static GameReport Inspect(string folder)
    {
        if (!Directory.Exists(folder))
            return new GameReport(folder, null, []);

        string? exe = null;
        if (File.Exists(Path.Combine(folder, "game_scarlett_master.exe")))
            exe = Path.Combine(folder, "game_scarlett_master.exe");
        else
        {
            exe = Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(path => Path.GetFileName(path).Contains("game", StringComparison.OrdinalIgnoreCase));
        }

        var files = Expected.Select(name =>
        {
            var path = Path.Combine(folder, name);
            var present = File.Exists(path);
            return new GameFile(name, present, present ? new FileInfo(path).Length : 0);
        }).ToList();

        return new GameReport(folder, exe, files);
    }

    public static string? DetectFolder()
    {
        foreach (var root in new[] { @"D:\Games", @"C:\Games", @"D:\Downloads", @"E:\Games" })
        {
            if (!Directory.Exists(root))
                continue;
            if (File.Exists(Path.Combine(root, "game_scarlett_master.exe")))
                return root;
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                if (File.Exists(Path.Combine(dir, "game_scarlett_master.exe")))
                    return dir;
            }
        }

        return null;
    }

    public static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}
