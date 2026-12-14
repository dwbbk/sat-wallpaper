using System.Globalization;
using System.Text.Json;

namespace SatWallpaper.Core.Places;

/// <summary>
/// Reverse geocoding via Nominatim / OpenStreetMap. Honours the usage policy:
/// at most one request per second from this process, identifying User-Agent.
/// </summary>
public sealed class NominatimGeocoder(HttpClient http, Action<string>? log = null) : IGeocoder
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static DateTime _last = DateTime.MinValue;

    public async Task<Address?> ReverseAsync(double lat, double lon, string lang, CancellationToken ct)
    {
        var url = string.Format(CultureInfo.InvariantCulture,
            "https://nominatim.openstreetmap.org/reverse?format=jsonv2&zoom=10&accept-language={2}&lat={0:F5}&lon={1:F5}", lat, lon, lang);
        await Gate.WaitAsync(ct);
        try
        {
            var wait = _last.AddMilliseconds(1100) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            using var resp = await http.GetAsync(url, ct);
            _last = DateTime.UtcNow;
            if (!resp.IsSuccessStatusCode) { log?.Invoke($"geocode HTTP {(int)resp.StatusCode}"); return null; }
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStreamAsync(ct));
            return Parse(doc.RootElement);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _last = DateTime.UtcNow;
            log?.Invoke("geocode error: " + e.Message);
            return null;
        }
        finally { Gate.Release(); }
    }

    public static Address? Parse(JsonElement root)
    {
        if (!root.TryGetProperty("address", out var a)) return null;
        string? S(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var country = S("country");
        if (string.IsNullOrEmpty(country)) return null;
        string? local = null;
        foreach (var k in new[] { "city", "town", "village", "municipality", "hamlet", "suburb", "county", "state_district" })
            if (S(k) is { Length: > 0 } v) { local = v; break; }
        var state = S("state");
        if (state == local) state = null;
        return new Address((S("country_code") ?? "").ToUpperInvariant(), country, local, state);
    }
}
