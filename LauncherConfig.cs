namespace LauncherMotores;

sealed class EngineEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
    public string RelativeExe { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Console { get; set; } = "series-s";
    public string Image { get; set; } = "";
    public bool FrameGen { get; set; }
    public string Rays { get; set; } = "off";
    public string Fps { get; set; } = "";
    public bool Panel { get; set; } = true;
    public bool Reflex { get; set; } = true;
    public bool Borderless { get; set; } = true;
    public bool OptionsSaved { get; set; }
    public string Sha256 { get; set; } = "";
}

sealed class LauncherConfig
{
    public string GamePath { get; set; } = "";
    public string CachePath { get; set; } = "";
    public string CatalogUrl { get; set; } = "";
    public string CatalogFile { get; set; } = "";
    public string SelectedEngineId { get; set; } = "";
    public List<EngineEntry> Engines { get; set; } = [];

    public static LauncherConfig CreateDefault()
    {
        var config = new LauncherConfig
        {
            CachePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LauncherMotores",
                "cache"),
        };

        config.Engines.AddRange(KnownEngines());
        return config;
    }

    public static List<EngineEntry> KnownEngines() =>
    [
        new EngineEntry { Id = "jaxe-nvidia", Name = "JAXE NVIDIA", DownloadUrl = "https://download.catecnofan.com/jaxe-nvidia-v2026.12.03.1.zip", Notes = "Compila shaders y después las pipelines." },
        new EngineEntry { Id = "darner", Name = "Darner", DownloadUrl = "https://download.catecnofan.com/darner.zip", Notes = "Runtime aparte. Su caché no se mezcla con la de los otros." },
        new EngineEntry { Id = "victory", Name = "Victory", DownloadUrl = "https://download.catecnofan.com/VIctory-0.1.1-windows-x64.zip", Notes = "Runtime de referencia. Compila shaders y pipelines en su propia caché." },
        new EngineEntry { Id = "jaxe-amd", Name = "JAXE AMD", DownloadUrl = "https://download.catecnofan.com/jaxe-amd-v2026.12.03.1.zip", Notes = "Compila shaders y después las pipelines." },
    ];

    public void UseKnownEngines(IEnumerable<EngineEntry> extras, bool keepOptions)
    {
        if (Engines.Count == 0)
            Engines = KnownEngines();

        foreach (var previous in extras)
        {
            var engine = Engines.FirstOrDefault(item =>
                item.Id.Equals(previous.Id, StringComparison.OrdinalIgnoreCase));
            if (engine is null)
                continue;
            if (!string.IsNullOrWhiteSpace(previous.Name))
                engine.Name = previous.Name.Trim();
            if (!string.IsNullOrWhiteSpace(previous.DownloadUrl))
                engine.DownloadUrl = previous.DownloadUrl.Trim();
            if (!string.IsNullOrWhiteSpace(previous.RelativeExe))
                engine.RelativeExe = previous.RelativeExe.Trim();
            if (!string.IsNullOrWhiteSpace(previous.Arguments))
                engine.Arguments = previous.Arguments.Trim();
            if (!string.IsNullOrWhiteSpace(previous.Notes))
                engine.Notes = previous.Notes.Trim();
            if (!string.IsNullOrWhiteSpace(previous.Sha256))
                engine.Sha256 = previous.Sha256.Trim();
            if (!keepOptions)
                continue;
            if (!string.IsNullOrWhiteSpace(previous.Console))
                engine.Console = previous.Console.Trim();
            engine.Image = previous.Image ?? "";
            engine.FrameGen = previous.FrameGen;
            engine.Rays = string.IsNullOrWhiteSpace(previous.Rays) ? "off" : previous.Rays.Trim();
            engine.Fps = previous.Fps ?? "";
            engine.Panel = previous.Panel;
            engine.Reflex = previous.Reflex;
            engine.Borderless = previous.Borderless;
            engine.OptionsSaved = previous.OptionsSaved;
        }
    }
}
