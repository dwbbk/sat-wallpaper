using SatWallpaper.Core.Config;

namespace SatWallpaper.Core.Tests;

public class ConfigTests
{
    static string RepoFile(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, rel))) d = d.Parent;
        return Path.Combine(d!.FullName, rel);
    }

    [Fact]
    public void Reads_the_v1_default_config()
    {
        var c = AppConfig.Parse(File.ReadAllText(RepoFile("app/config.default.json")));
        Assert.Equal(["random"], c.Themes);
        Assert.Equal(20, c.Interval);
        Assert.Equal(69, c.Caption.Opacity);
        Assert.True(c.AutoUpdate);
        Assert.True(c.Info.Has("pop"));
        Assert.False(c.Info.Has("mayor"));
    }

    [Fact]
    public void Migrates_old_single_theme_and_country()
    {
        var c = AppConfig.Parse("""{ "theme": "volcanoes", "country": "is" }""");
        Assert.Equal(["volcanoes"], c.Themes);
        Assert.Equal(["IS"], c.Countries);
    }

    [Fact]
    public void Invalid_values_fall_back_to_defaults()
    {
        var c = AppConfig.Parse("""
            { "themes": ["nope", "cities"], "interval": 2, "countries": ["PL", "xyz", 5],
              "continents": ["EU", "ZZ"], "caption": { "corner": "middle", "opacity": 300 },
              "night": { "start": "late", "mode": "neon" }, "minPop": 10 }
            """);
        Assert.Equal(["cities"], c.Themes);
        Assert.Equal(20, c.Interval);
        Assert.Equal(["PL"], c.Countries);
        Assert.Equal(["EU"], c.Continents);
        Assert.Equal("bl", c.Caption.Corner);
        Assert.Equal(69, c.Caption.Opacity);
        Assert.Equal("20:00", c.Night.Start);
        Assert.Equal("dark", c.Night.Mode);
        Assert.Equal(100_000, c.MinPop);
    }

    [Fact]
    public void Garbage_gives_defaults() => Assert.Equal(20, AppConfig.Parse("not json {").Interval);

    [Fact]
    public void Round_trips_through_json()
    {
        var c = new AppConfig { Themes = ["mountains", "islands"], Countries = ["NO"], Interval = 45 };
        c.Caption.Corner = "tr"; c.Caption.Polish = true; c.Info.Enabled = true; c.Schedule.Days["mon"] = "cities"; c.LockScreen = true;
        var back = AppConfig.Parse(c.ToJson());
        Assert.Equal(c.Themes, back.Themes);
        Assert.Equal(c.Countries, back.Countries);
        Assert.Equal(45, back.Interval);
        Assert.Equal("tr", back.Caption.Corner);
        Assert.Equal("pl", back.Lang);
        Assert.True(back.Info.Enabled);
        Assert.Equal("cities", back.Schedule.Days["mon"]);
        Assert.True(back.LockScreen);
    }

    [Theory]
    [InlineData("23:00", true)]
    [InlineData("03:00", true)]
    [InlineData("12:00", false)]
    [InlineData("06:00", false)]
    public void Night_window_crosses_midnight(string now, bool expected) =>
        Assert.Equal(expected, AppConfig.IsInWindow(TimeSpan.Parse(now), "20:00", "06:00"));
}

public class PresetTests
{
    static string TempFile() => Path.Combine(Path.GetTempPath(), "satwp-" + Guid.NewGuid().ToString("N"), "presets.json");

    [Fact]
    public void Saves_loads_and_applies_a_template()
    {
        var path = TempFile();
        var mine = new AppConfig { Themes = ["cities", "mountains"], Countries = ["PL", "CZ", "SK"], Continents = ["EU"], MinPop = 50_000 };
        var p = PlacePresets.Load(path);
        p.Put(PlacePreset.From(" Moje kraje ", mine));
        p.Put(PlacePreset.From("Tylko Bielsko", new AppConfig { Themes = ["districts"], DistrictCities = ["Bielsko-Biała"] }));
        p.Put(PlacePreset.From("moje kraje", mine));   // same name, any case: replaced, not duplicated

        var back = PlacePresets.Load(path);
        Assert.Equal(2, back.Items.Count);
        var target = new AppConfig { Themes = ["districts"], Countries = ["JP"], Interval = 42 };
        back.Get("MOJE KRAJE")!.ApplyTo(target);
        Assert.Equal(["cities", "mountains"], target.Themes.Order());
        Assert.Equal(["CZ", "PL", "SK"], target.Countries.Order());
        Assert.Equal(["EU"], target.Continents);
        Assert.Equal(50_000, target.MinPop);
        Assert.Equal(42, target.Interval);                                // other settings untouched
        Assert.True(back.Remove("Tylko Bielsko"));
        Assert.Single(PlacePresets.Load(path).Items);
    }

    [Fact]
    public void Seeds_the_current_selection_once_and_survives_a_broken_file()
    {
        var path = TempFile();
        var p = PlacePresets.Load(path);
        Assert.True(p.SeedFrom(new AppConfig { Countries = ["PL", "DE"] }, "Moja selekcja"));
        Assert.False(PlacePresets.Load(path).SeedFrom(new AppConfig { Countries = ["FR"] }, "x"));
        Assert.Equal(["PL", "DE"], PlacePresets.Load(path).Get("moja selekcja")!.Countries);

        File.WriteAllText(path, "{ not json");
        Assert.Empty(PlacePresets.Load(path).Items);
        Assert.True(File.Exists(path + ".broken"));
    }
}
