using System.Text.RegularExpressions;
using SatWallpaper.Core.Config;
using SatWallpaper.Core.Data;

namespace SatWallpaper.Core.Places;

/// <summary>Settings after the weekly schedule and the hourly country have been applied.</summary>
public sealed record EffectiveFilter(IReadOnlyList<string> Themes, IReadOnlyList<string> Countries, string ScheduleNote);

/// <summary>
/// Chooses the next place. Port of Select-Target from v1 with one big change:
/// "random place" now samples the bundled land points (pool.txt) instead of rectangles
/// that are mostly ocean, so it needs one reverse-geocode call instead of up to eight.
/// </summary>
public sealed class PlacePicker(PlaceData data, IGeocoder geocoder, Random? rng = null, Func<DateTime>? clock = null, IDistrictSource? districts = null)
{
    readonly Random _rng = rng ?? Random.Shared;
    readonly Func<DateTime> _now = clock ?? (() => DateTime.Now);
    readonly Queue<string> _recent = new();
    readonly HashSet<string> _recentSet = [];
    string? _lastTheme;
    static readonly Regex ElevationSub = new(@"^\d+ m$");

    public EffectiveFilter Resolve(AppConfig cfg)
    {
        var themes = cfg.Themes.Where(ThemeCatalog.Contains).ToList();
        if (themes.Count == 0) themes = ["random"];
        var countries = FilterCountries(cfg);
        var note = "";
        if (cfg.Schedule.Enabled)
        {
            var now = _now();
            var dayKey = AppConfig.DayKeys[(int)now.DayOfWeek];
            var parts = new List<string>();
            if (cfg.Schedule.Days.TryGetValue(dayKey, out var t) && t.Length > 0 && ThemeCatalog.Contains(t))
            {
                themes = [t];
                parts.Add($"{Strings.Get(cfg.Lang, "today")}: {ThemeCatalog.Get(t).Label(cfg.Lang)}");
            }
            if (cfg.Schedule.HourlyCountry)
            {
                var cc = HourlyCountry(themes.Contains("random") ? "random" : themes[0], countries, now);
                if (cc.Length > 0)
                {
                    countries = [cc];
                    parts.Add($"{Strings.Get(cfg.Lang, "countryOfTheHour")}: {data.CountryName(cc, cfg.Lang)}");
                }
            }
            note = string.Join(", ", parts);
        }
        return new EffectiveFilter(themes, countries, note);
    }

    public List<string> FilterCountries(AppConfig cfg)
    {
        var list = new List<string>(cfg.Countries);
        foreach (var cont in cfg.Continents)
            foreach (var cc in data.CountriesOn(cont).Order())
                if (!list.Contains(cc)) list.Add(cc);
        return list;
    }

    public async Task<Target?> PickAsync(AppConfig cfg, CancellationToken ct = default)
    {
        var f = Resolve(cfg);
        var lang = cfg.Lang;
        var ccs = f.Countries;
        var note = "";

        var theme = f.Themes[_rng.Next(f.Themes.Count)];
        for (var k = 0; k < 4 && f.Themes.Count > 1 && theme == _lastTheme; k++) theme = f.Themes[_rng.Next(f.Themes.Count)];
        _lastTheme = theme;

        if (theme != "random")
        {
            var rows = ThemeRows(theme, ccs, cfg.MinPop, cfg.DistrictCities);
            if (rows.Count == 0)
            {
                // nothing of this kind in the chosen countries: try the other selected kinds first
                foreach (var alt in f.Themes.Where(t => t != theme && t != "random").OrderBy(_ => _rng.Next()))
                {
                    var ar = ThemeRows(alt, ccs, cfg.MinPop, cfg.DistrictCities);
                    if (ar.Count > 0) { theme = alt; rows = ar; break; }
                }
                if (rows.Count == 0)
                {
                    note = string.Format(Strings.Get(lang, "noThemeInCountries"), ThemeCatalog.Get(theme).Label(lang), CountryList(ccs, lang));
                    theme = "random";
                }
            }
            if (theme == "districts") return await DistrictAsync(PickRow(rows), lang, ct);
            if (theme != "random") return await FromRowAsync(PickRow(rows), theme, lang, ct);
        }

        if (ccs.Count > 0)
        {
            foreach (var cc in ccs.OrderBy(_ => _rng.Next()).Take(4))
            {
                var t = await CountryRandomAsync(cc, lang, note, ct);
                if (t != null) return t;
            }
            note = string.Format(Strings.Get(lang, "noDataForCountries"), CountryList(ccs, lang));
        }
        // whole world: a random land point decides the country, so the pick follows the land sample density
        for (var i = 0; i < 3; i++)
        {
            var p = data.Pool[_rng.Next(data.Pool.Length)];
            var t = await CountryRandomAsync(p.CC, lang, note, ct);
            if (t != null) return t;
        }
        return null;
    }

    List<PlaceRow> ThemeRows(string theme, IReadOnlyList<string> ccs, int minPop) => ThemeRows(theme, ccs, minPop, []);

    List<PlaceRow> ThemeRows(string theme, IReadOnlyList<string> ccs, int minPop, IReadOnlyList<string> districtCities)
    {
        if (theme == "districts") return DistrictCityRows(ccs, minPop, districtCities);
        IEnumerable<PlaceRow> rows = ccs.Count > 0 ? ccs.SelectMany(cc => data.RowsIn(theme, cc)) : data.Rows(theme);
        if (theme == "cities") rows = rows.Where(r => r.Population is null || r.Population >= minPop);
        return rows.ToList();
    }

    T PickRow<T>(IReadOnlyList<T> rows) where T : class
    {
        T r = rows[_rng.Next(rows.Count)];
        for (var t = 0; t < 8; t++)
        {
            if (!_recentSet.Contains(KeyOf(r))) break;
            r = rows[_rng.Next(rows.Count)];
        }
        var k = KeyOf(r);
        if (_recentSet.Add(k)) _recent.Enqueue(k);
        while (_recent.Count > 60) _recentSet.Remove(_recent.Dequeue());
        return r;
    }
    static string KeyOf(object r) => r switch { PlaceRow p => p.Key, PoolPoint p => $"{p.Lat}|{p.Lon}", _ => r.ToString()! };

    async Task<Target> FromRowAsync(PlaceRow r, string theme, string lang, CancellationToken ct)
    {
        var info = ThemeCatalog.Get(theme);
        var zoom = r.ZoomKm * (0.85 + 0.3 * _rng.NextDouble());
        double lat = r.Lat, lon = r.Lon;
        if (info.Jitter > 0)
        {
            lat += (_rng.NextDouble() - 0.5) * 2 * info.Jitter * zoom / 111.32 * 0.5625;
            lon += (_rng.NextDouble() - 0.5) * 2 * info.Jitter * zoom / (111.32 * Math.Max(0.2, Math.Cos(lat * Math.PI / 180)));
        }
        var country = data.CountryName(r.CC, lang);
        string name, region;
        if (r.Name.Length > 0)
        {
            name = lang == "pl" && r.NamePl.Length > 0 ? r.NamePl : r.Name;
            // sub is either a place (airports: the city) or an elevation (peaks), which is shown as a stat instead
            var sub = ElevationSub.IsMatch(r.Sub) || name.Contains(r.Sub) ? "" : r.Sub;
            region = sub.Length > 0 ? $"{sub}, {country}" : country;
        }
        else
        {
            var a = await geocoder.ReverseAsync(lat, lon, lang, ct);
            (name, region) = a is { Local: not null }
                ? (a.Local, a.State is null ? a.Country : $"{a.State}, {a.Country}")
                : (info.Label(lang), a?.Country ?? country);
        }
        return new Target
        {
            Lat = lat, Lon = lon, ZoomKm = zoom, Theme = theme, Name = name, Region = region,
            CountryCode = r.CC, Title = r.Name, Sub = r.Sub, RowKey = theme == "cities" ? r.Key : "",
        };
    }

    async Task<Target?> CountryRandomAsync(string cc, string lang, string note, CancellationToken ct)
    {
        var rows = data.PoolIn(cc).ToList();
        if (rows.Count == 0) return null;
        var jit = rows.Count >= 100 ? 0.25 : 0.05;
        var zoom = 10 + _rng.NextDouble() * 32;
        for (var i = 0; i < 2; i++)
        {
            var r = PickRow(rows);
            var lat = r.Lat + (_rng.NextDouble() - 0.5) * 2 * jit;
            var lon = r.Lon + (_rng.NextDouble() - 0.5) * 2 * jit / Math.Max(0.2, Math.Cos(lat * Math.PI / 180));
            var a = await geocoder.ReverseAsync(lat, lon, lang, ct);
            if (a != null && a.CountryCode == cc) return FromAddress(lat, lon, zoom, a, cc, note);
        }
        // the unjittered sample point is inside the country by construction
        var p = PickRow(rows);
        var a2 = await geocoder.ReverseAsync(p.Lat, p.Lon, lang, ct);
        if (a2 != null) return FromAddress(p.Lat, p.Lon, zoom, a2, cc, note);
        var cname = data.CountryName(cc, lang);
        return new Target { Lat = p.Lat, Lon = p.Lon, ZoomKm = zoom, Theme = "random", Name = cname, Region = "", CountryCode = cc, Note = note };
    }

    static Target FromAddress(double lat, double lon, double zoom, Address a, string cc, string note) => new()
    {
        Lat = lat, Lon = lon, ZoomKm = zoom, Theme = "random", CountryCode = cc, Note = note,
        Name = a.Local ?? a.State ?? a.Country,
        Region = a.Local is null ? (a.State is null ? "" : a.Country) : (a.State is null ? a.Country : $"{a.State}, {a.Country}"),
    };

    /// <summary>Cities that can show district views: in a supported country, big enough or named in the settings.</summary>
    List<PlaceRow> DistrictCityRows(IReadOnlyList<string> ccs, int minPop, IReadOnlyList<string> named)
    {
        var countries = ThemeCatalog.DistrictCountries.Where(c => ccs.Count == 0 || ccs.Contains(c));
        var rows = countries.SelectMany(cc => data.RowsIn("cities", cc));
        if (named.Count > 0)
        {
            var wanted = named.Select(Fold).ToHashSet();
            return rows.Where(r => wanted.Contains(Fold(r.Name)) || wanted.Contains(Fold(r.NamePl))).ToList();
        }
        return rows.Where(r => r.Population is null || r.Population >= minPop).ToList();
    }

    /// <summary>"Bielsko-Biała", "bielsko biala" and "BIELSKO-BIALA" all match.</summary>
    public static string Fold(string s)
    {
        var d = s.Replace('ł', 'l').Replace('Ł', 'L').Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var ch in d)
            if (char.IsLetterOrDigit(ch) && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    /// <summary>A close-up of one named district of the city; the city itself when none are known.</summary>
    async Task<Target> DistrictAsync(PlaceRow city, string lang, CancellationToken ct)
    {
        var cityName = city.NamePl.Length > 0 ? city.NamePl : city.Name;   // Polish names for Polish cities, in both languages
        var country = data.CountryName(city.CC, lang);
        IReadOnlyList<District> list = [];
        if (districts != null)
        {
            var area = data.City(city.Key)?.AreaKm2;
            var radius = area is > 0 ? Math.Clamp(Math.Sqrt(area.Value / Math.PI) * 1.1, 2.5, 20) : Math.Clamp(2 + Math.Sqrt(city.Population ?? 50_000) / 120, 2.5, 15);
            list = await districts.GetAsync(city.CC + "_" + city.Key, city.Lat, city.Lon, radius, ct);
            list = list.Where(d => Fold(d.Name) != Fold(cityName)).ToList();
        }
        if (list.Count == 0)
            return new Target
            {
                Lat = city.Lat, Lon = city.Lon, ZoomKm = 3 + _rng.NextDouble() * 2, Theme = "districts", Name = cityName, Region = country,
                CountryCode = city.CC, Title = city.Name, RowKey = city.Key,
            };
        var district = PickRow(list);
        var zoom = district.Kind switch
        {
            "neighbourhood" => 1.4 + _rng.NextDouble() * 0.8,
            "quarter" => 1.8 + _rng.NextDouble() * 1.0,
            _ => 2.4 + _rng.NextDouble() * 1.4,   // suburb, borough
        };
        return new Target
        {
            Lat = district.Lat, Lon = district.Lon, ZoomKm = zoom, Theme = "districts", Name = district.Name,
            Region = $"{cityName}, {country}", CountryCode = city.CC,
            // Polish Wikipedia names district articles "Kamienica (Bielsko-Biała)"; several titles may be asked at once
            Title = $"{district.Name} ({cityName})|{district.Name} ({city.Name})",
        };
    }

    /// <summary>Same country for a whole hour, among countries with enough places of the kind.</summary>
    public string HourlyCountry(string theme, IReadOnlyList<string> allowed, DateTime now)
    {
        IEnumerable<string> keys;
        int min;
        if (theme == "random") { keys = data.Pool.Select(p => p.CC); min = 15; }
        else if (theme == "districts") { keys = ThemeCatalog.DistrictCountries; min = 1; }
        else { keys = data.Rows(theme).Select(r => r.CC); min = 3; }
        var cands = keys.GroupBy(k => k).Where(g => g.Count() >= min && (theme == "winter" || g.Key != "AQ")).Select(g => g.Key).Order().ToList();
        if (allowed.Count > 0)
        {
            var fc = cands.Where(allowed.Contains).ToList();
            cands = fc.Count > 0 ? fc : allowed.Order().ToList();
        }
        if (cands.Count == 0) return "";
        var seed = int.Parse(now.ToString("yyMMddHH"));
        return cands[new Random(seed).Next(cands.Count)];
    }

    string CountryList(IReadOnlyList<string> ccs, string lang)
    {
        var n = ccs.Select(c => data.CountryName(c, lang)).ToList();
        var and = Strings.Get(lang, "and");
        if (n.Count > 6) return string.Join(", ", n.Take(5)) + $" {and} {n.Count - 5} {Strings.Get(lang, "others")}";
        if (n.Count <= 1) return string.Concat(n);
        return string.Join(", ", n.Take(n.Count - 1)) + $" {and} " + n[^1];
    }
}
