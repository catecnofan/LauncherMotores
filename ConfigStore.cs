using System.Text.Json;

namespace LauncherMotores;

static class ConfigStore
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string ConfigPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LauncherMotores",
        "config.json");

    public static string EnginesRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LauncherMotores",
        "engines");

    public static LauncherConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
                return LauncherConfig.CreateDefault();

            var json = File.ReadAllText(ConfigPath);
            var config = JsonSerializer.Deserialize<LauncherConfig>(json) ?? LauncherConfig.CreateDefault();
            if (string.IsNullOrWhiteSpace(config.CachePath))
                config.CachePath = LauncherConfig.CreateDefault().CachePath;
            var saved = config.Engines;
            config.Engines = LauncherConfig.KnownEngines();
            config.UseKnownEngines(saved, keepOptions: true);
            config.UseKnownEngines(ReadBundledCatalog(), keepOptions: false);
            return config;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return LauncherConfig.CreateDefault();
        }
    }

    public static void Save(LauncherConfig config)
    {
        var folder = Path.GetDirectoryName(ConfigPath)!;
        Directory.CreateDirectory(folder);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(config, JsonOptions));
    }

    public static string InstallFolder(EngineEntry engine) =>
        Path.Combine(EnginesRoot, engine.Id);

    static IEnumerable<EngineEntry> ReadBundledCatalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "catalogo.json");
        if (!File.Exists(path))
            return [];

        try
        {
            return CatalogClient.ReadFile(path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
