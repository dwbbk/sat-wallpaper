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
