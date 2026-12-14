using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SatWallpaper.Core.Config;
using SatWallpaper.Core.Data;
using SatWallpaper.Core.Places;

namespace SatWallpaper.Core.Info;

/// <summary>A number shown on the card: big value, small label.</summary>
public sealed record Stat(string Key, string Value, string Label);

/// <summary>Facts about the place shown on the wallpaper card.</summary>
public sealed record PlaceFacts(IReadOnlyList<Stat> Stats, double? ElevationM, string LocalTime, string UtcOffset, string Fact);

/// <summary>
/// Builds the info card from the bundled data (cities and countries) plus two small
/// online lookups: elevation (Open-Meteo) and an optional one-line Wikipedia fact.
/// </summary>
public sealed class PlaceInfoBuilder(PlaceData data, HttpClient http, Action<string>? log = null)
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Regex ElevSub = new(@"^(\d+) m$");

    public async Task<PlaceFacts> BuildAsync(Target t, AppConfig cfg, CancellationToken ct)
    {
        var lang = cfg.Lang;
        var nf = NumberFormat(lang);
        var f = cfg.Info;
        var stats = new List<Stat>();
        var city = t.RowKey.Length > 0 ? data.City(t.RowKey) : null;

        double? elev = city?.ElevationM;
        if (elev is null && ElevSub.Match(t.Sub) is { Success: true } m) elev = double.Parse(m.Groups[1].Value, Inv);
        if (elev is null && f.Enabled && f.Has("elev")) elev = await ElevationAsync(t.Lat, t.Lon, ct);

        var (time, offset) = LocalTime(t, city);

        if (f.Enabled)
        {
            void Add(string key, string value) => stats.Add(new Stat(key, value, Strings.Get(lang, key)));
            if (city is not null)
            {
                if (f.Has("pop") && city.Population is { } p) Add("pop", p.ToString("#,0", nf));
                if (f.Has("density") && city.Population is { } p2 && city.AreaKm2 is > 0 and { } a) Add("density", (p2 / a).ToString("#,0", nf));
                if (f.Has("area") && city.AreaKm2 is { } a2) Add("area", a2.ToString(a2 < 10 ? "#,0.0" : "#,0", nf) + " km²");
                if (f.Has("founded") && int.TryParse(city.Founded, out var y)) Add("founded", y < 0 ? $"{-y} {Strings.Get(lang, "bc")}" : y.ToString(Inv));
                if (f.Has("mayor") && city.Mayor.Length > 0) Add("mayor", city.Mayor);
            }
            if (f.Has("elev") && elev is { } e) Add("elev", e.ToString("#,0", nf) + " m");
            if (f.Has("time")) Add("time", time);
            if (data.Country(t.CountryCode) is { } ci)
            {
                if (f.Has("capital") && ci.Capital.Length > 0) Add("capital", ci.Capital);
                if (f.Has("gdp") && ci.Gdp is { } g) Add("gdp", "$" + g.ToString("#,0", nf));
                if (f.Has("hdi") && ci.Hdi is { } h) Add("hdi", h.ToString("0.000", nf));
                if (f.Has("homicide") && ci.Homicide is { } hm) Add("homicide", hm.ToString("0.0", nf));
            }
        }
        var fact = cfg.Fact ? await new WikiFacts(http, log).GetAsync(t, lang, ct) : "";
        return new PlaceFacts(stats, elev, time, offset, fact);
    }

    public static NumberFormatInfo NumberFormat(string lang)
    {
        var nf = (NumberFormatInfo)Inv.NumberFormat.Clone();
        if (lang == "pl") { nf.NumberGroupSeparator = " "; nf.NumberDecimalSeparator = ","; }
        else { nf.NumberGroupSeparator = ","; nf.NumberDecimalSeparator = "."; }
        return nf;
    }

    (string Time, string Offset) LocalTime(Target t, CityInfo? city)
    {
        var iana = city?.Iana is { Length: > 0 } c ? c : data.NearestTimeZone(t.Lat, t.Lon);
        TimeZoneInfo? tz = null;
        if (iana is not null)
        {
            try { tz = TimeZoneInfo.FindSystemTimeZoneById(iana); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                if (data.WindowsTimeZone(iana) is { } win)
                    try { tz = TimeZoneInfo.FindSystemTimeZoneById(win); } catch (Exception) { }
            }
        }
        var utc = DateTime.UtcNow;
        TimeSpan off = tz?.GetUtcOffset(utc) ?? TimeSpan.FromHours(Math.Round(t.Lon / 15.0));
        var local = utc + off;
        var sign = off < TimeSpan.Zero ? "−" : "+";
        var a = off.Duration();
        var offText = "UTC" + sign + a.Hours + (a.Minutes != 0 ? ":" + a.Minutes.ToString("00") : "");
        return (local.ToString("HH:mm", Inv), offText);
    }

    async Task<double?> ElevationAsync(double lat, double lon, CancellationToken ct)
    {
        try
        {
            var url = string.Format(Inv, "https://api.open-meteo.com/v1/elevation?latitude={0:F4}&longitude={1:F4}", lat, lon);
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
            if (doc.RootElement.TryGetProperty("elevation", out var e) && e.ValueKind == JsonValueKind.Array && e.GetArrayLength() > 0)
                return e[0].GetDouble();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log?.Invoke("elevation error: " + ex.Message);
        }
        return null;
    }
}
