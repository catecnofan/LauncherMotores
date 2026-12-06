namespace LauncherMotores;

enum EngineKind
{
    JaxeNvidia,
    JaxeAmd,
    Victory,
    Darner,
}

static class EngineOptions
{
    public static EngineKind Kind(EngineEntry engine)
    {
        var id = engine.Id;
        if (id.Contains("jaxe", StringComparison.OrdinalIgnoreCase) && id.Contains("amd", StringComparison.OrdinalIgnoreCase))
            return EngineKind.JaxeAmd;
        if (id.Contains("jaxe", StringComparison.OrdinalIgnoreCase))
            return EngineKind.JaxeNvidia;
        if (id.Contains("victory", StringComparison.OrdinalIgnoreCase))
            return EngineKind.Victory;
        return EngineKind.Darner;
    }

    public static void ApplyFresh(EngineEntry engine, string console)
    {
        if (engine.OptionsSaved)
            return;
        engine.Console = console;
        engine.Rays = "off";
        engine.Borderless = true;
        switch (Kind(engine))
        {
            case EngineKind.JaxeNvidia:
                engine.Image = "dlss720";
                engine.FrameGen = true;
                engine.Fps = "40";
                engine.Reflex = true;
                break;
            case EngineKind.JaxeAmd:
                engine.Image = "native";
                engine.FrameGen = false;
                engine.Fps = "40";
                break;
            case EngineKind.Victory:
                engine.Image = "native";
                engine.FrameGen = false;
                engine.Fps = "30";
                engine.Panel = true;
                break;
            default:
                // Darner: mismo preset sensato que rig --write en RTX 3070.
                engine.Image = "performance";
                engine.FrameGen = false;
                engine.Fps = "uncapped";
                break;
        }
    }

    public static string Describe(EngineEntry engine)
    {
        var console = engine.Console == "series-x" ? "Series X" : "Series S";
        var rays = engine.Rays switch
        {
            "software" => "RT software",
            "hardware" => "RT hardware",
            _ => "sin ray tracing",
        };
        return Kind(engine) switch
        {
            EngineKind.JaxeNvidia => console + ", " + NvidiaImage(engine.Image) + ", " + (engine.FrameGen ? "frame gen" : "sin frame gen")
                + ", " + engine.Fps + " fps, " + rays + ", " + (engine.Reflex ? "Reflex" : "sin Reflex")
                + ", " + (engine.Borderless ? "pantalla completa" : "ventana"),
            EngineKind.JaxeAmd => console + ", " + engine.Fps + " fps, " + rays + ", " + (engine.Borderless ? "pantalla completa" : "ventana"),
            EngineKind.Victory => console + ", " + (engine.Image == "dlss" ? "DLSS" : "nativo") + ", " + FpsText(engine.Fps)
                + ", " + (engine.Rays == "off" ? "sin ray tracing" : "ray tracing") + ", " + (engine.Panel ? "panel F3" : "sin panel"),
            EngineKind.Darner => console + ", DLSS " + DarnerDlss(engine.Image) + ", " + FpsText(engine.Fps),
            _ => console,
        };
    }

    public static string DarnerDlss(string image) => image.Trim().ToLowerInvariant() switch
    {
        "off" or "native" => "off",
        "dlaa" => "dlaa",
        "quality" => "quality",
        "balanced" => "balanced",
        "ultraperformance" => "ultra perf",
        _ => "performance",
    };

    public static string NvidiaImage(string image) => image switch
    {
        "dlss07" => "DLSS 0.7",
        "dlaa" => "DLAA",
        _ => "DLSS 720",
    };

    public static string FpsText(string fps) => fps switch
    {
        "60" => "60 fps",
        "120" => "120 fps",
        "uncapped" => "sin tope",
        "40" => "40 fps",
        _ => "30 fps",
    };
}
