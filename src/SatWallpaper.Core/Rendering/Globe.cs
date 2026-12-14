using SkiaSharp;

namespace SatWallpaper.Core.Rendering;

/// <summary>
/// Small orthographic globe turned towards the place, with the current day/night
/// terminator. Drawn from the bundled equirectangular land mask (worldmap.png).
/// </summary>
public static class Globe
{
    static readonly Lazy<SKBitmap> Map = new(() =>
    {
        using var s = typeof(Globe).Assembly.GetManifestResourceStream("worldmap.png")
            ?? throw new InvalidOperationException("missing worldmap.png resource");
        return SKBitmap.Decode(s);
    });

    static readonly SKColor LandDay = new(232, 236, 242), SeaDay = new(30, 38, 54);
    static readonly SKColor LandNight = new(96, 104, 120), SeaNight = new(13, 17, 26);

    /// <summary>Centre latitude used for the view: tilted a little so the marker sits above centre.</summary>
    public static double ViewLat(double lat) => Math.Clamp(lat - 12, -75, 75);

    /// <summary>Renders the globe (transparent outside the disc).</summary>
    public static SKBitmap Render(int diameter, double lat, double lon, DateTime utcNow)
    {
        const int ss = 2; // supersampling
        var n = diameter * ss;
        var map = Map.Value;
        int mw = map.Width, mh = map.Height;
        var phi0 = ViewLat(lat) * Math.PI / 180;
        var lam0 = lon * Math.PI / 180;
        var (sunLat, sunLon) = Subsolar(utcNow);
        double sinD = Math.Sin(sunLat), cosD = Math.Cos(sunLat);

        var big = new SKBitmap(n, n, SKColorType.Rgba8888, SKAlphaType.Premul);
        var r = n / 2.0;
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                var X = (x + 0.5 - r) / r; var Y = (r - y - 0.5) / r;
                var rho = Math.Sqrt(X * X + Y * Y);
                if (rho > 1) { big.SetPixel(x, y, SKColors.Transparent); continue; }
                var c = Math.Asin(rho);
                double la, lo;
                if (rho < 1e-9) { la = phi0; lo = lam0; }
                else
                {
                    la = Math.Asin(Math.Cos(c) * Math.Sin(phi0) + Y * Math.Sin(c) * Math.Cos(phi0) / rho);
                    lo = lam0 + Math.Atan2(X * Math.Sin(c), rho * Math.Cos(phi0) * Math.Cos(c) - Y * Math.Sin(phi0) * Math.Sin(c));
                }
                lo = (lo + Math.PI) % (2 * Math.PI); if (lo < 0) lo += 2 * Math.PI; // 0..2π from -180°
                var u = Math.Clamp((int)(lo / (2 * Math.PI) * mw), 0, mw - 1);
                var v = Math.Clamp((int)((Math.PI / 2 - la) / Math.PI * mh), 0, mh - 1);
                var land = map.GetPixel(u, v).Green > 110;

                // sun elevation → smooth day/night blend over a ~12° twilight band
                var cosZ = Math.Sin(la) * sinD + Math.Cos(la) * cosD * Math.Cos(lo - Math.PI - sunLon);
                var day = Math.Clamp((cosZ + 0.1) / 0.2, 0, 1);
                var col = Mix(land ? LandNight : SeaNight, land ? LandDay : SeaDay, day);
                // limb shading
                var shade = 0.55 + 0.45 * Math.Sqrt(Math.Max(0, 1 - rho * rho));
                big.SetPixel(x, y, new SKColor((byte)(col.Red * shade), (byte)(col.Green * shade), (byte)(col.Blue * shade), 240));
            }
        }
        var outBmp = new SKBitmap(diameter, diameter, SKColorType.Rgba8888, SKAlphaType.Premul);
        big.ScalePixels(outBmp, new SKSamplingOptions(SKCubicResampler.Mitchell));
        big.Dispose();
        return outBmp;
    }

    /// <summary>Where the place appears on the globe, relative to its centre, in units of the radius (y down).</summary>
    public static (double X, double Y) Project(double lat, double lon, double viewLat, double viewLon)
    {
        double phi = lat * Math.PI / 180, lam = lon * Math.PI / 180, phi0 = viewLat * Math.PI / 180, lam0 = viewLon * Math.PI / 180;
        var x = Math.Cos(phi) * Math.Sin(lam - lam0);
        var y = Math.Cos(phi0) * Math.Sin(phi) - Math.Sin(phi0) * Math.Cos(phi) * Math.Cos(lam - lam0);
        return (x, -y);
    }

    /// <summary>Approximate sub-solar point (radians), good to well under a degree for this use.</summary>
    public static (double Lat, double Lon) Subsolar(DateTime utc)
    {
        var day = utc.DayOfYear + utc.TimeOfDay.TotalHours / 24.0;
        var decl = -23.44 * Math.Cos(2 * Math.PI / 365.0 * (day + 10));
        var lon = -15.0 * (utc.TimeOfDay.TotalHours - 12.0);
        return (decl * Math.PI / 180, lon * Math.PI / 180);
    }

    static SKColor Mix(SKColor a, SKColor b, double t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));
}
