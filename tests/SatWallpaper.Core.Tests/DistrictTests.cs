using System.Text.Json;
using SatWallpaper.Core.Config;
using SatWallpaper.Core.Places;

namespace SatWallpaper.Core.Tests;

sealed class FakeDistricts(params District[] list) : IDistrictSource
{
    public readonly List<string> Cities = [];
    public double LastRadius;
    public Task<IReadOnlyList<District>> GetAsync(string cityKey, double lat, double lon, double radiusKm, CancellationToken ct)
    {
        Cities.Add(cityKey); LastRadius = radiusKm;
        return Task.FromResult<IReadOnlyList<District>>(list);
    }
}

public class DistrictTests
{
    static readonly District[] BielskoDistricts =
    [
        new("Osiedle Kopernika", 49.8130, 19.0230, "neighbourhood"),
        new("Osiedle Karpackie", 49.7920, 19.0430, "neighbourhood"),
        new("Kamienica", 49.7890, 19.0130, "suburb"),
        new("Bielsko-Biała", 49.8220, 19.0470, "suburb"),     // the city's own name is skipped
    ];

    [Fact]
    public async Task Shows_a_named_district_close_up_with_the_city_in_the_caption()
    {
        var src = new FakeDistricts(BielskoDistricts);
        var cfg = new AppConfig { Themes = ["districts"], DistrictCities = ["bielsko biala"], Caption = { Polish = true } };
        var names = new HashSet<string>();
        for (var i = 0; i < 12; i++)
        {
            var t = await new PlacePicker(TestData.Data, new FakeGeocoder(TestData.Data), new Random(i), districts: src).PickAsync(cfg);
            Assert.NotNull(t);
            Assert.Equal("districts", t.Theme);
            Assert.Equal("PL", t.CountryCode);
            Assert.Equal("Bielsko-Biała, Polska", t.Region);
            Assert.InRange(t.ZoomKm, 1.2, 4);
            Assert.NotEqual("Bielsko-Biała", t.Name);
            Assert.Contains($"{t.Name} (Bielsko-Biała)", t.Title);
            names.Add(t.Name);
        }
        Assert.True(names.Count >= 2);
        Assert.All(src.Cities, c => Assert.StartsWith("PL_", c));
        Assert.InRange(src.LastRadius, 2.5, 20);
    }

    [Fact]
    public async Task Without_a_city_list_any_big_enough_polish_city_is_used()
    {
        var src = new FakeDistricts(new District("Śródmieście", 52.23, 21.01, "quarter"));
        var cfg = new AppConfig { Themes = ["districts"], MinPop = 500_000 };
        for (var i = 0; i < 6; i++)
        {
            var t = await new PlacePicker(TestData.Data, new FakeGeocoder(TestData.Data), new Random(i), districts: src).PickAsync(cfg);
            Assert.Equal("PL", t!.CountryCode);
            Assert.Equal("Śródmieście", t.Name);
        }
    }

    [Fact]
    public async Task Falls_back_to_a_city_close_up_when_no_districts_are_known()
    {
        var cfg = new AppConfig { Themes = ["districts"], DistrictCities = ["Bielsko-Biała"] };
        var t = await new PlacePicker(TestData.Data, new FakeGeocoder(TestData.Data), new Random(1), districts: new FakeDistricts()).PickAsync(cfg);
        Assert.Equal("Bielsko-Biała", t!.Name);
        Assert.Equal("Poland", t.Region);
        Assert.InRange(t.ZoomKm, 2.5, 5.5);
    }

    [Fact]
    public void Folds_polish_letters_and_punctuation()
    {
        Assert.Equal(PlacePicker.Fold("Bielsko-Biała"), PlacePicker.Fold("bielsko biala"));
        Assert.Equal(PlacePicker.Fold("Łódź"), PlacePicker.Fold("LODZ"));
    }

    [Fact]
    public void Parses_overpass_nodes_and_ways_and_drops_duplicates()
    {
        const string json = """
        {"elements":[
          {"type":"node","lat":49.81,"lon":19.02,"tags":{"place":"neighbourhood","name":"Osiedle Kopernika"}},
          {"type":"way","center":{"lat":49.79,"lon":19.01},"tags":{"place":"suburb","name":"Kamienica"}},
          {"type":"node","lat":49.80,"lon":19.00,"tags":{"place":"suburb","name":"Kamienica"}},
          {"type":"node","lat":49.80,"lon":19.00,"tags":{"place":"suburb"}}
        ]}
        """;
        var list = OverpassDistricts.Parse(JsonDocument.Parse(json).RootElement);
        Assert.Equal(2, list.Count);
        Assert.Equal(new District("Kamienica", 49.79, 19.01, "suburb"), list[1]);
    }

    [Fact]
    public void District_cities_survive_a_config_round_trip()
    {
        var c = new AppConfig { Themes = ["districts"], DistrictCities = ["Bielsko-Biała", "Kraków"] };
        var back = AppConfig.Parse(c.ToJson());
        Assert.Equal(["districts"], back.Themes);
        Assert.Equal(["Bielsko-Biała", "Kraków"], back.DistrictCities);
    }
}

public class PolandMapTests
{
    [Fact]
    public void Projects_polish_places_inside_the_box_and_draws()
    {
        var box = new SkiaSharp.SKRect(0, 0, 100, 100);
        var bb = SatWallpaper.Core.Rendering.PolandMap.Project(49.82, 19.04, box);   // Bielsko-Biała: south
        var gd = SatWallpaper.Core.Rendering.PolandMap.Project(54.35, 18.65, box);   // Gdańsk: north
        Assert.True(gd.Y < bb.Y);
        Assert.InRange(bb.X, 0, 100); Assert.InRange(bb.Y, 0, 100);
        Assert.True(SatWallpaper.Core.Rendering.PolandMap.Covers(52.23, 21.01));
        Assert.False(SatWallpaper.Core.Rendering.PolandMap.Covers(48.85, 2.35));
        using var bmp = new SkiaSharp.SKBitmap(100, 100);
        using var c = new SkiaSharp.SKCanvas(bmp);
        SatWallpaper.Core.Rendering.PolandMap.Draw(c, box, 49.82, 19.04, SkiaSharp.SKColors.Navy, SkiaSharp.SKColors.White, SkiaSharp.SKColors.Orange, 1);
        Assert.NotEqual(0, bmp.GetPixel(50, 45).Alpha);   // the middle of Poland is filled
    }
}
