using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SatWallpaper.Core.Places;

/// <param name="Kind">OSM place value: suburb, quarter, neighbourhood or borough</param>
public sealed record District(string Name, double Lat, double Lon, string Kind);

public interface IDistrictSource
{
    /// <summary>Named districts and housing estates (osiedla) within <paramref name="radiusKm"/> of a city centre.</summary>
    Task<IReadOnlyList<District>> GetAsync(string cityKey, double lat, double lon, double radiusKm, CancellationToken ct);
}

/// <summary>
/// Districts from OpenStreetMap (place=suburb/quarter/neighbourhood/borough) via the Overpass API.
/// One query per city, cached on disk for 30 days, so normal use sends very few requests.
/// </summary>
public sealed partial class OverpassDistricts(HttpClient http, string cacheDir, Action<string>? log = null) : IDistrictSource
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] Endpoints = ["https://overpass-api.de/api/interpreter", "https://overpass.kumi.systems/api/interpreter"];
    static readonly TimeSpan Ttl = TimeSpan.FromDays(30), EmptyTtl = TimeSpan.FromDays(1);
    readonly SemaphoreSlim _gate = new(1, 1);
    DateTime _retryAfter = DateTime.MinValue;   // Overpass is often busy: after a failure, use the city view for a while

    [GeneratedRegex(@"[^A-Za-z0-9.,-]")] private static partial Regex Unsafe();

    public async Task<IReadOnlyList<District>> GetAsync(string cityKey, double lat, double lon, double radiusKm, CancellationToken ct)
    {
        Directory.CreateDirectory(cacheDir);
        var file = Path.Combine(cacheDir, Unsafe().Replace(cityKey, "_") + ".json");
        var cached = ReadCache(file, out var age);
        if (cached != null && age < (cached.Count == 0 ? EmptyTtl : Ttl)) return cached;

        if (DateTime.UtcNow < _retryAfter) return cached ?? [];
        await _gate.WaitAsync(ct);
        try
        {
            var query = string.Format(Inv,
                "[out:json][timeout:25];nwr[\"place\"~\"^(suburb|quarter|neighbourhood|borough)$\"][\"name\"](around:{0:F0},{1:F5},{2:F5});out center tags;",
                radiusKm * 1000, lat, lon);
            foreach (var ep in Endpoints)
            {
                try
                {
                    using var resp = await http.PostAsync(ep, new FormUrlEncodedContent([KeyValuePair.Create("data", query)]), ct);
                    if (!resp.IsSuccessStatusCode) { log?.Invoke($"overpass {(int)resp.StatusCode} from {ep}"); continue; }
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStreamAsync(ct));
                    var list = Parse(doc.RootElement);
                    File.WriteAllText(file, JsonSerializer.Serialize(list));
                    log?.Invoke($"districts for {cityKey}: {list.Count}");
                    return list;
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    log?.Invoke($"overpass error ({ep}): {e.Message}");
                }
            }
            _retryAfter = DateTime.UtcNow.AddMinutes(10);
            return cached ?? []; // offline: use a stale cache rather than nothing
        }
        finally { _gate.Release(); }
    }

    public static List<District> Parse(JsonElement root)
    {
        var res = new List<District>();
        if (!root.TryGetProperty("elements", out var els)) return res;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in els.EnumerateArray())
        {
            if (!e.TryGetProperty("tags", out var tags)) continue;
            var name = tags.TryGetProperty("name", out var n) ? n.GetString() : null;
            var kind = tags.TryGetProperty("place", out var k) ? k.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || kind is null) continue;
            JsonElement pos = e;
            if (!e.TryGetProperty("lat", out _) && e.TryGetProperty("center", out var c)) pos = c;
            if (!pos.TryGetProperty("lat", out var la) || !pos.TryGetProperty("lon", out var lo)) continue;
            if (seen.Add(name)) res.Add(new District(name.Trim(), la.GetDouble(), lo.GetDouble(), kind));
        }
        return res;
    }

    static List<District>? ReadCache(string file, out TimeSpan age)
    {
        age = TimeSpan.MaxValue;
        try
        {
            if (!File.Exists(file)) return null;
            age = DateTime.UtcNow - File.GetLastWriteTimeUtc(file);
            return JsonSerializer.Deserialize<List<District>>(File.ReadAllText(file));
        }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }
}
