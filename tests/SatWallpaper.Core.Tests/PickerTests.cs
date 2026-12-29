using SatWallpaper.Core.Config;
using SatWallpaper.Core.Places;

namespace SatWallpaper.Core.Tests;

public class PickerTests
{
    static PlacePicker Picker(FakeGeocoder g, int seed = 1, DateTime? now = null) =>
        new(TestData.Data, g, new Random(seed), now is null ? null : () => now.Value);

    [Fact]
    public void Data_loads_and_is_indexed()
    {
        var d = TestData.Data;
        Assert.True(d.Rows("cities").Length > 30_000);
        Assert.Contains(d.RowsIn("mountains", "NP"), r => r.Name == "Mount Everest");
        Assert.NotNull(d.City(d.Rows("cities")[0].Key));
        Assert.Equal("Polska", d.CountryName("PL", "pl"));
        Assert.Equal("EU", d.ContinentOf("PL"));
    }

    [Fact]
    public async Task Picks_a_themed_place_in_the_chosen_country()
    {
        var g = new FakeGeocoder(TestData.Data);
        var cfg = new AppConfig { Themes = ["mountains"], Countries = ["NP"] };
        for (var i = 0; i < 10; i++)
        {
            var t = await Picker(g, i).PickAsync(cfg);
            Assert.NotNull(t);
            Assert.Equal("mountains", t.Theme);
            Assert.Equal("NP", t.CountryCode);
            Assert.Equal("Nepal", t.Region);              // the elevation sub is not repeated in the caption
            Assert.Matches(@"^\d+ m$", t.Sub);
        }
        Assert.Equal(0, g.Calls);                        // named dataset places need no geocoding
    }

    [Fact]
    public async Task Falls_back_to_random_places_with_a_note_when_the_country_has_none()
    {
        var g = new FakeGeocoder(TestData.Data);
        var cfg = new AppConfig { Themes = ["volcanoes"], Countries = ["LU"] };
        var t = await Picker(g).PickAsync(cfg);
        Assert.NotNull(t);
        Assert.Equal("random", t.Theme);
        Assert.Equal("LU", t.CountryCode);
        Assert.Contains("Luxembourg", t.Note);
    }

    [Fact]
    public async Task World_random_uses_land_points_and_few_geocoder_calls()
    {
        var g = new FakeGeocoder(TestData.Data);
        var p = Picker(g, 7);
        for (var i = 0; i < 20; i++) Assert.NotNull(await p.PickAsync(new AppConfig()));
        Assert.True(g.Calls <= 40, $"{g.Calls} geocoder calls for 20 places");
    }

    [Fact]
    public async Task Respects_minimum_city_population()
    {
        var g = new FakeGeocoder(TestData.Data);
        var p = Picker(g, 3);
        var cfg = new AppConfig { Themes = ["cities"], MinPop = 5_000_000 };
        for (var i = 0; i < 15; i++)
        {
            var t = (await p.PickAsync(cfg))!;
            var row = TestData.Data.Rows("cities").First(r => r.Key == t.RowKey);
            Assert.True(row.Population is null or >= 5_000_000);
        }
    }

    [Fact]
    public void Continents_expand_to_countries()
    {
        var f = Picker(new FakeGeocoder(TestData.Data)).FilterCountries(new AppConfig { Countries = ["JP"], Continents = ["OC"] });
        Assert.Equal("JP", f[0]);
        Assert.Contains("AU", f);
        Assert.Contains("NZ", f);
    }

    [Fact]
    public void Schedule_sets_theme_by_weekday_and_country_by_hour()
    {
        var monday = new DateTime(2026, 12, 14, 10, 15, 0);
        var cfg = new AppConfig();
        cfg.Schedule.Enabled = true; cfg.Schedule.HourlyCountry = true; cfg.Schedule.Days["mon"] = "islands";
        var a = Picker(new FakeGeocoder(TestData.Data), 1, monday).Resolve(cfg);
        var b = Picker(new FakeGeocoder(TestData.Data), 2, monday.AddMinutes(30)).Resolve(cfg);
        Assert.Equal(["islands"], a.Themes);
        Assert.Single(a.Countries);
        Assert.Equal(a.Countries, b.Countries);          // same hour, same country
        Assert.Contains("Island", a.ScheduleNote);
    }
}
