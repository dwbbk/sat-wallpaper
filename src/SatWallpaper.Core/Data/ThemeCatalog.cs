namespace SatWallpaper.Core.Data;

/// <param name="Key">config key</param>
/// <param name="Pl">Polish label</param>
/// <param name="En">English label (used when a place has no name)</param>
/// <param name="File">data file in data/, null for random</param>
/// <param name="Jitter">random offset as a fraction of the view width</param>
public sealed record ThemeInfo(string Key, string Pl, string En, string? File, double Jitter)
{
    public string Label(string lang) => lang == "pl" ? Pl : En;
}

public static class ThemeCatalog
{
    public static readonly IReadOnlyList<ThemeInfo> All =
    [
        new("random", "Losowo", "Random place", null, 0),
        new("winter", "Zima, śnieg i lód", "Ice and snow", "winter.txt", 0.35),
        new("mountains", "Góry", "Mountain", "peaks.txt", 0.15),
        new("airports", "Lotniska", "Airport", "airports.txt", 0),
        new("coasts", "Wybrzeża", "Coastline", "coasts.txt", 0.25),
        new("islands", "Wyspy", "Island", "islands.txt", 0.1),
        new("deserts", "Pustynie", "Desert", "deserts.txt", 0.35),
        new("cities", "Miasta", "City", "cities.txt", 0.12),
        new("volcanoes", "Wulkany", "Volcano", "volcanoes.txt", 0.12),
        new("forests", "Lasy", "Forest", "forests.txt", 0.35),
        new("water", "Rzeki i jeziora", "River or lake", "water.txt", 0.2),
        // close-ups of named districts and housing estates, from OpenStreetMap; Polish cities for now
        new("districts", "Dzielnice i osiedla", "City district", null, 0),
    ];

    /// <summary>Countries that have district views.</summary>
    public static readonly IReadOnlySet<string> DistrictCountries = new HashSet<string> { "PL" };

    static readonly Dictionary<string, ThemeInfo> ByKey = All.ToDictionary(t => t.Key);
    public static IEnumerable<string> Keys => All.Select(t => t.Key);
    public static bool Contains(string key) => ByKey.ContainsKey(key);
    public static ThemeInfo Get(string key) => ByKey[key];
}
