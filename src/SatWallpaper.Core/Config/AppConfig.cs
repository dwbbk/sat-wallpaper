using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SatWallpaper.Core.Data;

namespace SatWallpaper.Core.Config;

/// <summary>
/// User settings. Reads and writes the same config.json as the PowerShell app (v1.x),
/// so existing settings carry over. Unknown or invalid values fall back to defaults.
/// </summary>
public sealed class AppConfig
{
    public List<string> Themes { get; set; } = ["random"];
    public List<string> Countries { get; set; } = [];
    public List<string> Continents { get; set; } = [];
    public int Interval { get; set; } = 20;
    public bool Minimap { get; set; }
    public bool History { get; set; }
    public bool Fact { get; set; }
    public bool Hotkeys { get; set; }
    public NightConfig Night { get; set; } = new();
    public ScheduleConfig Schedule { get; set; } = new();
    public CaptionConfig Caption { get; set; } = new();
    public int MinPop { get; set; } = 100_000;
    /// <summary>District views only in these cities (names, any spelling of diacritics). Empty = all big enough.</summary>
    public List<string> DistrictCities { get; set; } = [];
    /// <summary>Don't change the picture while a game or video runs full screen.</summary>
    public bool PauseFullscreen { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Also put the image on the Windows lock screen.</summary>
    public bool LockScreen { get; set; }
    public InfoConfig Info { get; set; } = new();

    public string Theme => Themes.Count > 0 ? Themes[0] : "random";
    public string Lang => Caption.Polish ? "pl" : "en";

    public sealed class NightConfig
    {
        public bool Enabled { get; set; }
        public string Mode { get; set; } = "dark"; // dark | blackmarble
        public string Start { get; set; } = "20:00";
        public string End { get; set; } = "06:00";
    }

    public sealed class ScheduleConfig
    {
        public bool Enabled { get; set; }
        public bool HourlyCountry { get; set; }
        public Dictionary<string, string> Days { get; set; } = DayKeys.ToDictionary(d => d, _ => "");
    }

    public sealed class CaptionConfig
    {
        public string Corner { get; set; } = "bl"; // bl | br | tl | tr
        public string Size { get; set; } = "m";    // s | m | l
        public int Opacity { get; set; } = 69;      // 0-100
        public bool Polish { get; set; }
        /// <summary>Card look: orbital, midnight, neon, cyber, synthwave, terminal, minimal.</summary>
        public string Style { get; set; } = "orbital";
    }

    public sealed class InfoConfig
    {
        public bool Enabled { get; set; }
        public Dictionary<string, bool> Fields { get; set; } = new()
        {
            ["pop"] = true, ["density"] = true, ["area"] = true, ["elev"] = true, ["time"] = true,
            ["founded"] = false, ["mayor"] = false, ["capital"] = false, ["gdp"] = false, ["hdi"] = false, ["homicide"] = false,
        };
        public bool Has(string key) => Fields.TryGetValue(key, out var v) && v;
    }

    public static readonly string[] DayKeys = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];
    public static readonly string[] ContinentOrder = ["EU", "AS", "AF", "NA", "SA", "OC", "AN"];
    static readonly Regex TimeRx = new(@"^\d{1,2}:\d{2}$");
    static readonly Regex CcRx = new(@"^[A-Z]{2}$");

    public static AppConfig Load(string path)
    {
        try
        {
            if (File.Exists(path)) return Parse(File.ReadAllText(path));
        }
        catch (IOException) { }
        return new AppConfig();
    }

    /// <summary>Tolerant parse: every field is validated on its own, like Get-Config in v1.</summary>
    public static AppConfig Parse(string json)
    {
        var c = new AppConfig();
        JsonNode? j;
        try { j = JsonNode.Parse(json.TrimStart('﻿')); } catch (JsonException) { return c; }
        if (j is not JsonObject o) return c;

        var themes = Strings(o["themes"]).Where(ThemeCatalog.Contains).Distinct().ToList();
        if (themes.Count == 0 && Str(o["theme"]) is { } t && ThemeCatalog.Contains(t)) themes.Add(t);
        if (themes.Count > 0) c.Themes = ThemeCatalog.Keys.Where(themes.Contains).ToList();

        if (o["countries"] is JsonArray)
            c.Countries = Strings(o["countries"]).Select(s => s.Trim().ToUpperInvariant()).Where(x => CcRx.IsMatch(x)).Distinct().ToList();
        else if (Str(o["country"]) is { } old && CcRx.IsMatch(old.Trim().ToUpperInvariant()))
            c.Countries = [old.Trim().ToUpperInvariant()];

        var conts = Strings(o["continents"]).Select(s => s.Trim().ToUpperInvariant()).ToHashSet();
        c.Continents = ContinentOrder.Where(conts.Contains).ToList();

        if (Int(o["interval"]) is { } iv && iv is >= 5 and <= 3600) c.Interval = iv;
        c.Minimap = Bool(o["minimap"]) ?? c.Minimap;
        c.History = Bool(o["history"]) ?? c.History;
        c.Fact = Bool(o["fact"]) ?? c.Fact;
        c.Hotkeys = Bool(o["hotkeys"]) ?? c.Hotkeys;
        c.AutoUpdate = Bool(o["autoUpdate"]) ?? c.AutoUpdate;
        c.LockScreen = Bool(o["lockScreen"]) ?? c.LockScreen;
        if (o["pauseFullscreen"] is JsonValue pf && pf.TryGetValue<bool>(out var pfb)) c.PauseFullscreen = pfb;
        c.DistrictCities = Strings(o["districtCities"]).Select(x => x.Trim()).Where(x => x.Length is > 0 and < 80).Distinct().Take(50).ToList();
        if (Int(o["minPop"]) is { } mp && mp is >= 1000 and <= 100_000_000) c.MinPop = mp;

        if (o["night"] is JsonObject n)
        {
            c.Night.Enabled = Bool(n["enabled"]) ?? false;
            if (Str(n["mode"]) is "dark" or "blackmarble") c.Night.Mode = Str(n["mode"])!;
            if (Str(n["start"]) is { } s && TimeRx.IsMatch(s)) c.Night.Start = s;
            if (Str(n["end"]) is { } e && TimeRx.IsMatch(e)) c.Night.End = e;
        }
        if (o["schedule"] is JsonObject sc)
        {
            c.Schedule.Enabled = Bool(sc["enabled"]) ?? false;
            c.Schedule.HourlyCountry = Bool(sc["hourlyCountry"]) ?? false;
            if (sc["days"] is JsonObject days)
                foreach (var d in DayKeys)
                    if (Str(days[d]) is { Length: > 0 } v && ThemeCatalog.Contains(v)) c.Schedule.Days[d] = v;
        }
        if (o["caption"] is JsonObject cap)
        {
            if (Str(cap["corner"]) is "bl" or "br" or "tl" or "tr") c.Caption.Corner = Str(cap["corner"])!;
            if (Str(cap["size"]) is "s" or "m" or "l") c.Caption.Size = Str(cap["size"])!;
            if (Int(cap["opacity"]) is { } op && op is >= 0 and <= 100) c.Caption.Opacity = op;
            c.Caption.Polish = Bool(cap["polish"]) ?? false;
            if (Str(cap["style"]) is { } sty && Rendering.CardStyles.Contains(sty)) c.Caption.Style = sty;
        }
        if (o["info"] is JsonObject info)
        {
            c.Info.Enabled = Bool(info["enabled"]) ?? false;
            if (info["fields"] is JsonObject f)
                foreach (var k in c.Info.Fields.Keys.ToList())
                    if (Bool(f[k]) is { } b) c.Info.Fields[k] = b;
        }
        return c;
    }

    /// <summary>Writes the v1-compatible schema (theme/country kept for older readers).</summary>
    public string ToJson()
    {
        var o = new JsonObject
        {
            ["theme"] = Theme,
            ["themes"] = new JsonArray(Themes.Select(x => (JsonNode)x!).ToArray()),
            ["country"] = Countries.FirstOrDefault() ?? "",
            ["countries"] = new JsonArray(Countries.Select(x => (JsonNode)x!).ToArray()),
            ["continents"] = new JsonArray(Continents.Select(x => (JsonNode)x!).ToArray()),
            ["interval"] = Interval,
            ["minimap"] = Minimap,
            ["history"] = History,
            ["fact"] = Fact,
            ["hotkeys"] = Hotkeys,
            ["night"] = new JsonObject { ["enabled"] = Night.Enabled, ["mode"] = Night.Mode, ["start"] = Night.Start, ["end"] = Night.End },
            ["schedule"] = new JsonObject
            {
                ["enabled"] = Schedule.Enabled,
                ["hourlyCountry"] = Schedule.HourlyCountry,
                ["days"] = new JsonObject(Schedule.Days.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
            },
            ["caption"] = new JsonObject { ["corner"] = Caption.Corner, ["size"] = Caption.Size, ["opacity"] = Caption.Opacity, ["polish"] = Caption.Polish, ["style"] = Caption.Style },
            ["minPop"] = MinPop,
            ["pauseFullscreen"] = PauseFullscreen,
            ["districtCities"] = new JsonArray(DistrictCities.Select(x => (JsonNode)x!).ToArray()),
            ["autoUpdate"] = AutoUpdate,
            ["lockScreen"] = LockScreen,
            ["info"] = new JsonObject
            {
                ["enabled"] = Info.Enabled,
                ["fields"] = new JsonObject(Info.Fields.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
            },
            ["saved"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
        };
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, ToJson());
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Night window check, handling windows that cross midnight.</summary>
    public static bool IsInWindow(TimeSpan now, string start, string end)
    {
        if (!TimeSpan.TryParse(start, out var s) || !TimeSpan.TryParse(end, out var e)) return false;
        return s <= e ? now >= s && now < e : now >= s || now < e;
    }

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    static int? Int(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d)) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, out i)) return i;
        return null;
    }
    static IEnumerable<string> Strings(JsonNode? n) => n switch
    {
        JsonArray a => a.Select(Str).OfType<string>(),
        JsonValue => Str(n) is { } s ? [s] : [],
        _ => [],
    };
}
