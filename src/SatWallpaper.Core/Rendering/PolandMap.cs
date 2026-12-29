using System.Globalization;
using SkiaSharp;

namespace SatWallpaper.Core.Rendering;

/// <summary>Small map of Poland with voivodeship borders (bundled poland.txt), used instead of the globe for district views.</summary>
public static class PolandMap
{
    const double MinLon = 14.0, MaxLon = 24.3, MinLat = 48.9, MaxLat = 54.95, MidLat = 52.0;
    static readonly double Kx = Math.Cos(MidLat * Math.PI / 180);

    static readonly Lazy<List<(string Name, (double Lon, double Lat)[] Ring)>> Regions = new(() =>
    {
        using var s = typeof(PolandMap).Assembly.GetManifestResourceStream("poland.txt")
            ?? throw new InvalidOperationException("poland.txt resource missing");
        using var r = new StreamReader(s);
        var list = new List<(string, (double, double)[])>();
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var bar = line.IndexOf('|');
            var pts = line[(bar + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p =>
            {
                var c = p.Split(',');
                return (double.Parse(c[0], CultureInfo.InvariantCulture), double.Parse(c[1], CultureInfo.InvariantCulture));
            }).ToArray();
            list.Add((line[..bar], pts));
        }
        return list;
    });

    public static bool Covers(double lat, double lon) => lat is > MinLat and < MaxLat && lon is > MinLon and < MaxLon;

    /// <summary>Map position of a point inside a box of the given size, keeping Poland's proportions and centring it.</summary>
    public static SKPoint Project(double lat, double lon, SKRect box)
    {
        var w = (MaxLon - MinLon) * Kx; var h = MaxLat - MinLat;
        var k = Math.Min(box.Width / w, box.Height / h);
        var ox = box.MidX - w * k / 2; var oy = box.MidY - h * k / 2;
        return new SKPoint((float)(ox + (lon - MinLon) * Kx * k), (float)(oy + (MaxLat - lat) * k));
    }

    /// <summary>Draws the country (fill, voivodeship lines, outline) and a pin at the place.</summary>
    public static void Draw(SKCanvas c, SKRect box, double lat, double lon, SKColor land, SKColor line, SKColor pin, float scale)
    {
        using var country = new SKPath();
        using var borders = new SKPath();
        foreach (var (_, ring) in Regions.Value)
        {
            using var p = new SKPath();
            for (var i = 0; i < ring.Length; i++)
            {
                var pt = Project(ring[i].Lat, ring[i].Lon, box);
                if (i == 0) p.MoveTo(pt); else p.LineTo(pt);
            }
            p.Close();
            borders.AddPath(p);
            using var u = country.Op(p, SKPathOp.Union);
            if (u != null) { country.Reset(); country.AddPath(u); }
        }
        using (var fill = new SKPaint { Color = land, IsAntialias = true }) c.DrawPath(country, fill);
        using (var b = new SKPaint { Color = line.WithAlpha(55), IsStroke = true, StrokeWidth = Math.Max(0.8f, 0.8f * scale), IsAntialias = true })
            c.DrawPath(borders, b);
        using (var o = new SKPaint { Color = line.WithAlpha(170), IsStroke = true, StrokeWidth = Math.Max(1f, 1.3f * scale), IsAntialias = true, StrokeJoin = SKStrokeJoin.Round })
            c.DrawPath(country, o);

        // pin: soft halo on the spot, then a teardrop standing on it
        var at = Project(lat, lon, box);
        foreach (var (rad, alpha) in new[] { (11f, (byte)45), (6.5f, (byte)90) })
            using (var halo = new SKPaint { Color = pin.WithAlpha(alpha), IsStroke = true, StrokeWidth = Math.Max(1, 1.1f * scale), IsAntialias = true })
                c.DrawCircle(at, rad * scale, halo);
        float r = 6.2f * scale, hgt = 17f * scale;
        var head = new SKPoint(at.X, at.Y - hgt + r);
        using var drop = new SKPath();
        var a = (float)(Math.Asin(r / (hgt - r)) * 180 / Math.PI);
        drop.MoveTo(at);
        drop.ArcTo(new SKRect(head.X - r, head.Y - r, head.X + r, head.Y + r), 90 + a, 360 - 2 * a, false);
        drop.Close();
        using (var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(110), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.2f * scale) })
            c.DrawPath(drop, shadow);
        using (var pf = new SKPaint { Color = pin, IsAntialias = true }) c.DrawPath(drop, pf);
        using (var dot = new SKPaint { Color = new SKColor(16, 18, 24, 230), IsAntialias = true }) c.DrawCircle(head, r * 0.42f, dot);
    }
}
