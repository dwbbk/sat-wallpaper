using SatWallpaper.Core.Data;
using SatWallpaper.Core.Engine;
using SatWallpaper.Core.Imagery;
using SatWallpaper.Core.Places;
using SkiaSharp;

namespace SatWallpaper.Core.Tests;

static class TestData
{
    public static readonly PlaceData Data = new(PlaceData.LocateDataDir());
}

/// <summary>Answers with the country of the nearest land sample point; counts calls.</summary>
sealed class FakeGeocoder(PlaceData data) : IGeocoder
{
    public int Calls;
    public Task<Address?> ReverseAsync(double lat, double lon, string lang, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        var p = data.Pool.MinBy(p => (p.Lat - lat) * (p.Lat - lat) + (p.Lon - lon) * (p.Lon - lon))!;
        return Task.FromResult<Address?>(new Address(p.CC, data.CountryName(p.CC, lang), "Testville", "Test State"));
    }
}

sealed class FakeImagery : IImagerySource
{
    public int Calls;
    public Task<ImageryResult?> GetAsync(double lat, double lon, double widthKm, int width, int height, bool blackMarble, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        using var bmp = new SKBitmap(width / 4, height / 4);
        bmp.Erase(new SKColor(60, 90, 50));
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 80);
        return Task.FromResult<ImageryResult?>(new ImageryResult(data.ToArray(), "Esri World Imagery", widthKm));
    }
}

/// <summary>Imagery that sometimes takes longer than the interval, like a slow server or a new district lookup.</summary>
sealed class SlowImagery(int seed) : IImagerySource
{
    readonly FakeImagery _inner = new();
    readonly Random _rng = new(seed);
    public async Task<ImageryResult?> GetAsync(double lat, double lon, double widthKm, int width, int height, bool blackMarble, CancellationToken ct)
    {
        int ms; lock (_rng) ms = _rng.Next(4) == 0 ? 2600 : 300;
        await Task.Delay(ms, ct);
        return await _inner.GetAsync(lat, lon, widthKm, width, height, blackMarble, ct);
    }
}

sealed class FakeSink : IWallpaperSink
{
    public readonly List<string> Set = [];
    public (int Width, int Height, SKRectI WorkArea) Screen => (960, 540, new SKRectI(0, 0, 960, 516));
    public void SetWallpaper(string path) { lock (Set) Set.Add(path); }
}
