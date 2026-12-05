using System.Text.Json;

namespace LauncherMotores;

static class CatalogClient
{
    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static async Task<List<EngineEntry>> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("Pegá el link del catálogo en tu CDN.");
        }

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("LauncherMotores");
        var json = await client.GetStringAsync(uri, cancellationToken);
        return Parse(json);
    }

    public static List<EngineEntry> ReadFile(string path) => Parse(File.ReadAllText(path));

    public static List<EngineEntry> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var list = root.ValueKind == JsonValueKind.Array
            ? root
            : root.TryGetProperty("engines", out var engines) ? engines : default;

        if (list.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("El catálogo tiene que ser una lista de motores.");

        var result = new List<EngineEntry>();
        foreach (var item in list.EnumerateArray())
        {
            var engine = item.Deserialize<EngineEntry>(JsonOptions);
            if (engine is null || string.IsNullOrWhiteSpace(engine.Id) || string.IsNullOrWhiteSpace(engine.Name))
                continue;
            engine.Id = engine.Id.Trim();
            engine.Name = engine.Name.Trim();
            engine.DownloadUrl = engine.DownloadUrl.Trim();
            engine.RelativeExe = engine.RelativeExe.Trim();
            engine.Arguments = engine.Arguments.Trim();
            result.Add(engine);
        }

        return result;
    }
}
