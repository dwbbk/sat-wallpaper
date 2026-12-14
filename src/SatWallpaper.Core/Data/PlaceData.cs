using System.Collections.Concurrent;
using System.Globalization;

namespace SatWallpaper.Core.Data;

/// <summary>One row of a theme file: lat|lon|cc|zoom|name|sub[|namePl[|population]]</summary>
/// <param name="Key">the raw "lat|lon" text, which links a city to its row in cityinfo.txt</param>
public sealed record PlaceRow(double Lat, double Lon, string CC, double ZoomKm, string Name, string Sub, string NamePl, int? Population, string Key);

/// <summary>Land sample point used for random places: cc|lat|lon</summary>
public sealed record PoolPoint(string CC, double Lat, double Lon);

/// <summary>cityinfo.txt: lat|lon|pop|popYear|areaKm2|elevM|founded|mayor|iana</summary>
public sealed record CityInfo(double? Population, string PopulationYear, double? AreaKm2, double? ElevationM, string Founded, string Mayor, string Iana);

/// <summary>countryinfo.txt: cc|capital|gdp|gdpYear|hdi|hdiYear|homicide|homicideYear</summary>
public sealed record CountryInfo(string Capital, double? Gdp, string GdpYear, double? Hdi, string HdiYear, double? Homicide, string HomicideYear);

/// <summary>
/// The bundled data set (app/data). Everything is loaded once, lazily, and kept in memory
/// for the life of the process; rows are pre-indexed by country.
/// </summary>
public sealed class PlaceData
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly string _dir;
    readonly ConcurrentDictionary<string, PlaceRow[]> _themes = new();
    readonly ConcurrentDictionary<string, ILookup<string, PlaceRow>> _themesByCountry = new();
    readonly Lazy<PoolPoint[]> _pool;
    readonly Lazy<ILookup<string, PoolPoint>> _poolByCountry;
    readonly Lazy<Dictionary<string, (string En, string Pl)>> _countries;
    readonly Lazy<Dictionary<string, string>> _continents;
    readonly Lazy<Dictionary<string, CityInfo>> _cityInfo;
    readonly Lazy<Dictionary<string, CountryInfo>> _countryInfo;
    readonly Lazy<Dictionary<string, string>> _tzMap;

    public PlaceData(string dataDir)
    {
        _dir = dataDir;
        _pool = new(() => Lines("pool.txt").Select(p => p.Split('|')).Where(p => p.Length >= 3)
            .Select(p => new PoolPoint(p[0], D(p[1]), D(p[2]))).ToArray());
        _poolByCountry = new(() => _pool.Value.ToLookup(p => p.CC));
        _countries = new(() => Lines("countries.txt").Select(l => l.Split('|')).Where(p => p.Length >= 3)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => (g.First()[1], g.First()[2])));
        _continents = new(() => Lines("continents.txt").Select(l => l.Split('|')).Where(p => p.Length >= 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]));
        _cityInfo = new(LoadCityInfo);
        _countryInfo = new(() => Lines("countryinfo.txt").Select(l => l.Split('|')).Where(p => p.Length >= 8)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g =>
            {
                var p = g.First();
                return new CountryInfo(p[1], N(p[2]), p[3], N(p[4]), p[5], N(p[6]), p[7]);
            }));
        _tzMap = new(() => Lines("tzmap.txt").Select(l => l.Split('|')).Where(p => p.Length >= 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]));
    }

    /// <summary>Finds app/data next to the executable, or walking up from it (dev checkouts).</summary>
    public static string LocateDataDir(string? start = null)
    {
        var d = new DirectoryInfo(start ?? AppContext.BaseDirectory);
        for (var cur = d; cur != null; cur = cur.Parent)
        {
            foreach (var cand in new[] { Path.Combine(cur.FullName, "data"), Path.Combine(cur.FullName, "app", "data") })
                if (File.Exists(Path.Combine(cand, "pool.txt"))) return cand;
        }
        throw new DirectoryNotFoundException("data folder (pool.txt) not found near " + d.FullName);
    }

    public PoolPoint[] Pool => _pool.Value;
    public IEnumerable<PoolPoint> PoolIn(string cc) => _poolByCountry.Value[cc];

    public PlaceRow[] Rows(string theme) => _themes.GetOrAdd(theme, LoadTheme);
    public IEnumerable<PlaceRow> RowsIn(string theme, string cc) => _themesByCountry.GetOrAdd(theme, t => Rows(t).ToLookup(r => r.CC))[cc];

    public string CountryName(string cc, string lang) =>
        _countries.Value.TryGetValue(cc, out var n) ? (lang == "pl" ? n.Pl : n.En) : cc;
    public IReadOnlyDictionary<string, (string En, string Pl)> Countries => _countries.Value;
    public string ContinentOf(string cc) => _continents.Value.TryGetValue(cc, out var c) ? c : "";
    public IEnumerable<string> CountriesOn(string continent) => _continents.Value.Where(kv => kv.Value == continent).Select(kv => kv.Key);
    public CityInfo? City(string rowKey) => _cityInfo.Value.TryGetValue(rowKey, out var c) ? c : null;
    public CountryInfo? Country(string cc) => _countryInfo.Value.TryGetValue(cc, out var c) ? c : null;
    public string? WindowsTimeZone(string iana) => _tzMap.Value.TryGetValue(iana, out var w) ? w : null;

    /// <summary>Nearest city with a time zone (for places that are not cities). Max ~400 km.</summary>
    public string? NearestTimeZone(double lat, double lon)
    {
        string? best = null; var bd = 400.0;
        var cos = Math.Cos(lat * Math.PI / 180);
        foreach (var (k, c) in _cityInfo.Value)
        {
            if (c.Iana.Length == 0) continue;
            var bar = k.IndexOf('|');
            var clat = D(k[..bar]); var clon = D(k[(bar + 1)..]);
            var dy = (clat - lat) * 111.32; var dx = (clon - lon) * 111.32 * cos;
            var dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < bd) { bd = dist; best = c.Iana; }
        }
        return best;
    }

    PlaceRow[] LoadTheme(string theme)
    {
        var file = ThemeCatalog.Get(theme).File ?? throw new ArgumentException("theme has no data file: " + theme);
        var list = new List<PlaceRow>();
        foreach (var l in Lines(file))
        {
            var p = l.Split('|');
            if (p.Length < 6) continue;
            int? pop = p.Length >= 8 && int.TryParse(p[7], NumberStyles.Integer, Inv, out var pv) ? pv : null;
            list.Add(new PlaceRow(D(p[0]), D(p[1]), p[2], D(p[3]), p[4], p[5], p.Length >= 7 ? p[6] : "", pop, p[0] + "|" + p[1]));
        }
        return list.ToArray();
    }

    Dictionary<string, CityInfo> LoadCityInfo()
    {
        var d = new Dictionary<string, CityInfo>(40_000);
        foreach (var l in Lines("cityinfo.txt"))
        {
            var p = l.Split('|');
            if (p.Length < 9) continue;
            d[p[0] + "|" + p[1]] = new CityInfo(N(p[2]), p[3], N(p[4]), N(p[5]), p[6], p[7], p[8]);
        }
        return d;
    }

    IEnumerable<string> Lines(string file)
    {
        foreach (var l in File.ReadLines(Path.Combine(_dir, file), System.Text.Encoding.UTF8))
            if (l.Length > 0) yield return l.TrimStart('﻿');
    }

    static double D(string s) => double.Parse(s, NumberStyles.Float, Inv);
    static double? N(string s) => double.TryParse(s, NumberStyles.Float, Inv, out var v) ? v : null;
}
