using System.Text.Json;
using SatWallpaper.Core.Config;
using SatWallpaper.Core.Engine;
using SatWallpaper.Core.Info;
using SatWallpaper.Core.Places;
using SatWallpaper.Core.Rendering;
using SkiaSharp;

namespace SatWallpaper.Core.Tests;

public class RenderTests
{
    static readonly Target Everest = new() { Lat = 27.98791, Lon = 86.92529, ZoomKm = 16, Theme = "mountains", Name = "Mount Everest", Region = "Nepal", CountryCode = "NP", Sub = "8848 m" };

    [Theory]
    [InlineData("bl")]
    [InlineData("tr")]
    public void Renders_at_screen_size_with_a_card_in_the_chosen_corner(string corner)
    {
        using var photo = new SKBitmap(400, 300);
        photo.Erase(new SKColor(200, 200, 200));
        var facts = new PlaceFacts([new("elev", "8,848 m", "Elevation"), new("time", "02:13", "Local time")], 8848, "02:13", "UTC+5:45", "A very long fact sentence that should be wrapped onto at most two lines and then cut with an ellipsis if it is still longer than that, which it certainly is here.");
        using var bmp = OverlayRenderer.Render(photo, Everest, facts, new RenderOptions { Width = 1920, Height = 1080, Corner = corner });
        Assert.Equal(1920, bmp.Width);
        Assert.Equal(1080, bmp.Height);
        // the dark glass card darkens its corner, the opposite corner keeps the photo
        var (cx, cy, ox, oy) = corner == "bl" ? (200, 980, 1700, 100) : (1700, 100, 200, 980);
        Assert.True(bmp.GetPixel(cx, cy).Red < 120, "card corner should be dark");
        Assert.True(bmp.GetPixel(ox, oy).Red > 180, "far corner should be the photo");
    }

    [Fact]
    public void Globe_marker_is_on_the_visible_side()
    {
        var (x, y) = Globe.Project(Everest.Lat, Everest.Lon, Globe.ViewLat(Everest.Lat), Everest.Lon);
        Assert.Equal(0, x, 3);
        Assert.InRange(y, -0.3, -0.1);                   // above centre, because the view is tilted south
        using var g = Globe.Render(120, Everest.Lat, Everest.Lon, DateTime.UtcNow);
        Assert.Equal(0, g.GetPixel(0, 0).Alpha);         // outside the disc is transparent
        Assert.True(g.GetPixel(60, 60).Alpha > 200);
    }

    [Fact]
    public void Sun_is_over_the_tropic_of_cancer_at_the_june_solstice()
    {
        var (lat, lon) = Globe.Subsolar(new DateTime(2026, 6, 21, 12, 0, 0, DateTimeKind.Utc));
        Assert.InRange(lat * 180 / Math.PI, 23.0, 23.5);
        Assert.InRange(lon * 180 / Math.PI, -1, 1);
    }

    [Fact]
    public void Wikipedia_text_is_cleaned_and_shortened()
    {
        var s = WikiFacts.Shorten("Pułtusk (Latin: Pultovia [pronunciation]) is a town in north-eastern Poland, on the Narew river, about sixty kilometres north of Warsaw, with one of the longest market squares in Europe.", 100);
        Assert.DoesNotContain("(", s);
        Assert.EndsWith("…", s);
        Assert.True(s.Length <= 101);
    }

    [Fact]
    public void Nominatim_address_is_parsed()
    {
        using var doc = JsonDocument.Parse("""{"address":{"town":"Pułtusk","state":"Masovian Voivodeship","country":"Poland","country_code":"pl"}}""");
        var a = NominatimGeocoder.Parse(doc.RootElement)!;
        Assert.Equal("PL", a.CountryCode);
        Assert.Equal("Pułtusk", a.Local);
        Assert.Equal("Masovian Voivodeship", a.State);
        using var sea = JsonDocument.Parse("""{"error":"Unable to geocode"}""");
        Assert.Null(NominatimGeocoder.Parse(sea.RootElement));
    }
}

public class EngineTests
{
    [Fact]
    public async Task Shows_prefetches_and_reacts_to_next_without_polling()
    {
        var dir = Path.Combine(Path.GetTempPath(), "satwp-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var cfg = new AppConfig { Themes = ["volcanoes"], Interval = 3600 };
            var g = new FakeGeocoder(TestData.Data);
            var img = new FakeImagery();
            var sink = new FakeSink();
            using var http = new HttpClient();
            using var engine = new RotatorEngine(() => cfg, new PlacePicker(TestData.Data, g, new Random(5)),
                new PlaceInfoBuilder(TestData.Data, http), img, sink, dir);
            var shown = new List<Shown>();
            engine.WallpaperChanged += s => { lock (shown) shown.Add(s); };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var run = engine.RunAsync(cts.Token);

            await WaitFor(() => sink.Set.Count >= 1 && img.Calls >= 2, cts.Token); // first image shown, next one being prepared
            engine.Next();
            await WaitFor(() => sink.Set.Count >= 2 && engine.History.Count >= 2, cts.Token);
            Assert.All(sink.Set, f => Assert.EndsWith(".png", f));
            Assert.Equal(2, engine.History.Count);
            Assert.True(shown[1].Serial > shown[0].Serial);

            engine.SetEnabled(false);
            await Task.Delay(300);
            var count = sink.Set.Count;
            await Task.Delay(500);
            Assert.Equal(count, sink.Set.Count);       // nothing changes while off

            cts.Cancel();
            try { await run; } catch (OperationCanceledException) { }
            Assert.True(Directory.GetFiles(dir, "wp_*.png").Length <= 2);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task Each_picture_stays_up_for_the_interval_even_when_some_are_slow_to_prepare()
    {
        var dir = Path.Combine(Path.GetTempPath(), "satwp-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var cfg = new AppConfig { Themes = ["volcanoes"], Interval = 1, Fact = false };
            var sink = new FakeSink();
            using var http = new HttpClient();
            using var engine = new RotatorEngine(() => cfg, new PlacePicker(TestData.Data, new FakeGeocoder(TestData.Data), new Random(3)),
                new PlaceInfoBuilder(TestData.Data, http), new SlowImagery(7), sink, dir);
            var at = new List<DateTime>();
            engine.WallpaperChanged += _ => { lock (at) at.Add(DateTime.UtcNow); };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var run = engine.RunAsync(cts.Token);
            await WaitFor(() => { lock (at) return at.Count >= 12; }, cts.Token);
            cts.Cancel();
            try { await run; } catch (OperationCanceledException) { }

            // one in four pictures takes 2.6 s to prepare with a 1 s interval; prepared ahead, the gaps stay even
            var gaps = at.Zip(at.Skip(1), (a, b) => (b - a).TotalSeconds).Skip(2).ToList();   // the first ones fill the buffer
            Assert.All(gaps, g => Assert.InRange(g, 0.9, 1.6));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task Keeps_running_when_another_program_deletes_its_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), "satwp-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var cfg = new AppConfig { Themes = ["volcanoes"], Interval = 1, Fact = false };
            var sink = new FakeSink();
            using var http = new HttpClient();
            using var engine = new RotatorEngine(() => cfg, new PlacePicker(TestData.Data, new FakeGeocoder(TestData.Data), new Random(4)),
                new PlaceInfoBuilder(TestData.Data, http), new SlowImagery(2), sink, dir);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var run = engine.RunAsync(cts.Token);
            // like the old PowerShell version did: remove prepared pictures now and then
            var sweeps = 0;
            while (sink.Set.Count < 6 && !cts.IsCancellationRequested)
            {
                if (sweeps++ % 3 == 0) foreach (var f in Directory.GetFiles(dir, "pf_*")) try { File.Delete(f); } catch (IOException) { }
                await Task.Delay(300, cts.Token);
            }
            Assert.False(run.IsFaulted);
            Assert.True(sink.Set.Count >= 6);
            cts.Cancel();
            try { await run; } catch (OperationCanceledException) { }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task Look_changes_redraw_the_current_picture_and_place_changes_show_a_new_one_right_away()
    {
        var dir = Path.Combine(Path.GetTempPath(), "satwp-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var cfg = new AppConfig { Themes = ["volcanoes"], Interval = 3600, Fact = false };
            var sink = new FakeSink();
            var img = new FakeImagery();
            using var http = new HttpClient();
            using var engine = new RotatorEngine(() => cfg, new PlacePicker(TestData.Data, new FakeGeocoder(TestData.Data), new Random(6)),
                new PlaceInfoBuilder(TestData.Data, http), img, sink, dir);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var run = engine.RunAsync(cts.Token);
            await WaitFor(() => sink.Set.Count >= 1, cts.Token);
            var first = engine.Current!;

            cfg = AppConfig.Parse(cfg.ToJson()); cfg.Caption.Style = "cyber"; cfg.Caption.Corner = "tr";
            engine.ConfigChanged();
            await WaitFor(() => sink.Set.Count >= 2, cts.Token);
            Assert.Equal(first.Target.Name, engine.Current!.Target.Name);    // same place, new look
            Assert.Single(engine.History);

            cfg = AppConfig.Parse(cfg.ToJson()); cfg.Themes = ["mountains"];
            engine.ConfigChanged();
            await WaitFor(() => engine.Current?.Target.Theme == "mountains", cts.Token);   // no waiting for the hour-long interval
            cts.Cancel();
            try { await run; } catch (OperationCanceledException) { }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task Goes_back_holds_and_waits_while_busy()
    {
        var dir = Path.Combine(Path.GetTempPath(), "satwp-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var cfg = new AppConfig { Themes = ["volcanoes"], Interval = 1, Fact = false };
            var sink = new FakeSink();
            using var http = new HttpClient();
            using var engine = new RotatorEngine(() => cfg, new PlacePicker(TestData.Data, new FakeGeocoder(TestData.Data), new Random(8)),
                new PlaceInfoBuilder(TestData.Data, http), new FakeImagery(), sink, dir);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var run = engine.RunAsync(cts.Token);
            await WaitFor(() => engine.History.Count >= 3, cts.Token);

            engine.Held = true;
            var held = engine.Current!.Target.Name;
            await Task.Delay(2500, cts.Token);
            Assert.Equal(held, engine.Current!.Target.Name);              // kept past the 1 s interval

            var before = sink.Set.Count;
            engine.Previous();
            await WaitFor(() => sink.Set.Count > before, cts.Token);
            Assert.NotEqual(held, engine.Current!.Target.Name);           // the one before it

            engine.Held = false;
            var busy = true;
            engine.Busy = () => busy;
            await Task.Delay(300, cts.Token);
            var duringBusy = sink.Set.Count;
            await Task.Delay(2500, cts.Token);
            Assert.Equal(duringBusy, sink.Set.Count);                     // nothing changes while a game is full screen
            busy = false;
            await WaitFor(() => sink.Set.Count > duringBusy, cts.Token);
            cts.Cancel();
            try { await run; } catch (OperationCanceledException) { }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    static async Task WaitFor(Func<bool> cond, CancellationToken ct)
    {
        while (!cond()) await Task.Delay(50, ct);
    }
}

public class StyleTests
{
    public static IEnumerable<object[]> Styles => CardStyles.All.Select(s => new object[] { s.Key });

    [Theory]
    [MemberData(nameof(Styles))]
    public void Every_style_renders_and_changes_the_card_area(string key)
    {
        using var photo = new SKBitmap(320, 180);
        photo.Erase(new SKColor(200, 200, 200));
        var t = new Target { Lat = 64.1, Lon = -21.9, ZoomKm = 12, Theme = "cities", Name = "Reykjavík", Region = "Iceland", CountryCode = "IS" };
        var facts = new PlaceFacts([new("pop", "139,875", "Population")], 20, "21:58", "UTC+0", "");
        using var bmp = OverlayRenderer.Render(photo, t, facts, new RenderOptions { Width = 1280, Height = 720, Style = CardStyles.Get(key) });
        Assert.True(bmp.GetPixel(60, 650).Red < 190, "the corner under the card should not be the raw photo");
    }

    [Fact]
    public void Style_is_saved_and_unknown_styles_fall_back()
    {
        var c = new AppConfig(); c.Caption.Style = "cyber";
        Assert.Equal("cyber", AppConfig.Parse(c.ToJson()).Caption.Style);
        Assert.Equal("orbital", AppConfig.Parse("""{ "caption": { "style": "vaporware" } }""").Caption.Style);
        Assert.Equal("orbital", CardStyles.Get("nope").Key);
    }
}
