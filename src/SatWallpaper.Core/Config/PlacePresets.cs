using System.Text.Json;

namespace SatWallpaper.Core.Config;

/// <summary>A saved "what to show" selection: place types, continents, countries, city size, district cities.</summary>
public sealed record PlacePreset(string Name, List<string> Themes, List<string> Continents, List<string> Countries, int MinPop, List<string> DistrictCities)
{
    public static PlacePreset From(string name, AppConfig c) =>
        new(name.Trim(), [.. c.Themes], [.. c.Continents], [.. c.Countries], c.MinPop, [.. c.DistrictCities]);

    /// <summary>Copies the selection into <paramref name="c"/>, dropping anything the app no longer knows.</summary>
    public void ApplyTo(AppConfig c)
    {
        // round-trip through the config parser so a hand-edited or old preset is validated like config.json
        var tmp = AppConfig.Parse(JsonSerializer.Serialize(new
        {
            themes = Themes, continents = Continents, countries = Countries, minPop = MinPop, districtCities = DistrictCities,
        }));
        c.Themes = tmp.Themes; c.Continents = tmp.Continents; c.Countries = tmp.Countries; c.MinPop = tmp.MinPop; c.DistrictCities = tmp.DistrictCities;
    }
}

/// <summary>Templates in presets.json next to config.json, so they survive updates and v1's own config writes.</summary>
public sealed class PlacePresets
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    readonly string _path;
    public List<PlacePreset> Items { get; private set; } = [];

    PlacePresets(string path) => _path = path;

    public static PlacePresets Load(string path)
    {
        var p = new PlacePresets(path);
        try
        {
            if (File.Exists(path))
                p.Items = (JsonSerializer.Deserialize<List<PlacePreset>>(File.ReadAllText(path), Json) ?? [])
                    .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                    .Select(x => x with { Themes = x.Themes ?? [], Continents = x.Continents ?? [], Countries = x.Countries ?? [], DistrictCities = x.DistrictCities ?? [] })
                    .ToList();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // keep a broken file for the user instead of overwriting it silently
            try { File.Copy(path, path + ".broken", overwrite: true); } catch (IOException) { }
        }
        return p;
    }

    public PlacePreset? Get(string name) => Items.FirstOrDefault(x => x.Name.Equals(name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Adds or replaces the template with this name.</summary>
    public void Put(PlacePreset preset)
    {
        var i = Items.FindIndex(x => x.Name.Equals(preset.Name, StringComparison.CurrentCultureIgnoreCase));
        if (i >= 0) Items[i] = preset; else Items.Add(preset);
        Save();
    }

    public bool Remove(string name)
    {
        var n = Items.RemoveAll(x => x.Name.Equals(name.Trim(), StringComparison.CurrentCultureIgnoreCase));
        if (n > 0) Save();
        return n > 0;
    }

    /// <summary>First run of this version: keep the selection the user already has as a template, so trying new place types is safe.</summary>
    public bool SeedFrom(AppConfig c, string name)
    {
        if (File.Exists(_path) || (c.Countries.Count == 0 && c.Continents.Count == 0)) return false;
        Put(PlacePreset.From(name, c));
        return true;
    }

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Items, Json));
        File.Move(tmp, _path, overwrite: true);
    }
}
