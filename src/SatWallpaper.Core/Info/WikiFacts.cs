using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SatWallpaper.Core.Places;

namespace SatWallpaper.Core.Info;

/// <summary>One short sentence from Wikipedia about the place (article by name, else the nearest article).</summary>
public sealed partial class WikiFacts(HttpClient http, Action<string>? log = null)
{
    [GeneratedRegex(@"\s*[\(\[][^\(\)\[\]]*[\)\]]")] private static partial Regex Brackets();
    [GeneratedRegex(@"may refer to|może oznaczać|może dotyczyć")] private static partial Regex Disambig();

    public async Task<string> GetAsync(Target t, string lang, CancellationToken ct)
    {
        var langs = lang == "pl" ? new[] { "pl", "en" } : ["en", "pl"];
        if (t.Title.Length > 0)
            foreach (var l in langs)
                if (await ExtractAsync(l, "titles=" + Uri.EscapeDataString(t.Title), ct) is { Length: > 0 } x) return Shorten(x);
        var geo = string.Format(CultureInfo.InvariantCulture,
            "generator=geosearch&ggscoord={0:F5}%7C{1:F5}&ggsradius=10000&ggslimit=6&exlimit=6", t.Lat, t.Lon);
        foreach (var l in langs)
            if (await ExtractAsync(l, geo, ct) is { Length: > 0 } x) return Shorten(x);
        return "";
    }

    async Task<string?> ExtractAsync(string lang, string query, CancellationToken ct)
    {
        try
        {
            var url = $"https://{lang}.wikipedia.org/w/api.php?action=query&format=json&redirects=1&prop=extracts&exintro=1&explaintext=1&exsentences=1&{query}";
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
            if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages)) return null;
            var best = pages.EnumerateObject().Select(p => p.Value)
                .Where(p => p.TryGetProperty("extract", out var e) && e.GetString() is { Length: > 20 } s && !Disambig().IsMatch(s))
                .OrderBy(p => p.TryGetProperty("index", out var i) ? i.GetInt32() : 0)
                .FirstOrDefault();
            return best.ValueKind == JsonValueKind.Undefined ? null : best.GetProperty("extract").GetString();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log?.Invoke("wikipedia error: " + e.Message);
            return null;
        }
    }

    public static string Shorten(string x, int max = 140)
    {
        for (var i = 0; i < 3; i++) x = Brackets().Replace(x, "");
        x = Regex.Replace(x, @"\s+", " ").Trim();
        if (x.Length <= max) return x;
        var cut = x[..max];
        var sp = cut.LastIndexOf(' ');
        if (sp > max / 2) cut = cut[..sp];
        return cut.TrimEnd(',', ';', ':', ' ') + "…";
    }
}
