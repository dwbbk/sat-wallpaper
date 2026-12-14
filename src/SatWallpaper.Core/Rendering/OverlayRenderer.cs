using System.Globalization;
using SatWallpaper.Core.Info;
using SatWallpaper.Core.Places;
using SkiaSharp;

namespace SatWallpaper.Core.Rendering;

public sealed record RenderOptions
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>Area not covered by the taskbar, in wallpaper pixels.</summary>
    public SKRectI? WorkArea { get; init; }
    public string Corner { get; init; } = "bl";
    public string Size { get; init; } = "m";
    /// <summary>0-100; how dark the glass is.</summary>
    public int Opacity { get; init; } = 69;
    public bool Globe { get; init; } = true;
    public bool NightDim { get; init; }
    public string Lang { get; init; } = "en";
    public string Source { get; init; } = "Esri World Imagery";
    /// <summary>Running number of shown places, displayed as #0412.</summary>
    public int Serial { get; init; }
    public DateTime UtcNow { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Draws the photo and the "orbital telemetry" caption card: frosted glass over a soft
/// vignette, monospace status line, large place name, coordinates, a strip of key numbers,
/// an optional one-line fact, and a small globe with the day/night terminator.
/// </summary>
public static class OverlayRenderer
{
    public static readonly SKColor Accent = new(0xFF, 0xB8, 0x4D);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static SKBitmap Render(SKBitmap photo, Target t, PlaceFacts facts, RenderOptions o)
    {
        int W = o.Width, H = o.Height;
        var bmp = new SKBitmap(W, H, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);

        // ---- photo, cover-fit
        using (var img = SKImage.FromBitmap(photo))
        {
            var sc = Math.Max((float)W / photo.Width, (float)H / photo.Height);
            float pw = photo.Width * sc, ph = photo.Height * sc;
            canvas.DrawImage(img, SKRect.Create((W - pw) / 2, (H - ph) / 2, pw, ph), sampling);
        }
        if (o.NightDim)
            using (var p = new SKPaint { Color = new SKColor(0, 0, 12, 125) }) canvas.DrawRect(0, 0, W, H, p);

        var s = H / 1080f * o.Size switch { "s" => 0.82f, "l" => 1.3f, _ => 1f };
        var work = o.WorkArea ?? new SKRectI(0, 0, W, H);
        var margin = 64 * H / 1080f;

        // ---- fonts
        using var fTag = new SKFont(Fonts.MonoMedium, 14 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fName = new SKFont(Fonts.Display, 58 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fRegion = new SKFont(Fonts.Text, 21 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fCoord = new SKFont(Fonts.Mono, 15 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fNum = new SKFont(Fonts.DisplayMedium, 30 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fLab = new SKFont(Fonts.Mono, 12 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fFact = new SKFont(Fonts.Italic, 17 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };

        // ---- content
        var pad = 36 * s;
        var maxText = 760 * s;
        var theme = Data.ThemeCatalog.Contains(t.Theme) ? Data.ThemeCatalog.Get(t.Theme).En.ToUpperInvariant() : t.Theme.ToUpperInvariant();
        if (t.Theme == "random") theme = o.Lang == "pl" ? "LOSOWE MIEJSCE" : "RANDOM PLACE";
        else if (o.Lang == "pl") theme = Data.ThemeCatalog.Get(t.Theme).Pl.ToUpperInvariant();
        var status = string.Join("  ·  ", new[] { Strings.Get(o.Lang, o.NightDim || o.Source.Contains("Black Marble") ? "night" : "live"), theme, $"#{o.Serial:0000}" });
        var clock = facts.LocalTime.Length > 0 ? $"{facts.LocalTime} {facts.UtcOffset}" : "";

        var name = t.Name;
        while (fName.Size > 40 * s && fName.MeasureText(name) > maxText) fName.Size -= 2 * s;
        name = Ellipsize(name, fName, maxText);
        var region = Ellipsize(t.Region, fRegion, maxText);
        var coord = Coord(t.Lat, t.Lon) + (facts.ElevationM is { } e && !facts.Stats.Any(x => x.Key == "elev") ? "   ↑ " + e.ToString("#,0", PlaceInfoBuilder.NumberFormat(o.Lang)) + " m" : "");

        // stats strip, wrapped into rows
        var colGap = 40 * s;
        var cols = facts.Stats.Select(st => (st, w: Math.Max(fNum.MeasureText(st.Value), fLab.MeasureText(st.Label.ToUpperInvariant())))).ToList();
        var statRows = new List<List<(Stat st, float w)>>();
        foreach (var c in cols)
        {
            if (statRows.Count == 0 || statRows[^1].Sum(x => x.w + colGap) + c.w > maxText) statRows.Add([]);
            statRows[^1].Add(c);
        }
        var factLines = facts.Fact.Length > 0 ? Wrap(facts.Fact, fFact, maxText, 2) : [];

        // ---- measure
        var globeD = o.Globe ? (int)(150 * s) : 0;
        var globeGap = o.Globe ? 40 * s : 0;
        float headW = new[] { fName.MeasureText(name), fRegion.MeasureText(region), fCoord.MeasureText(coord) }.Max();
        float tagW = fTag.MeasureText(status) + 18 * s + (clock.Length > 0 ? 40 * s + fTag.MeasureText(clock) : 0);
        float statsW = statRows.Count == 0 ? 0 : statRows.Max(r => r.Sum(x => x.w) + colGap * (r.Count - 1));
        float factW = factLines.Count == 0 ? 0 : factLines.Max(l => fFact.MeasureText(l));
        var innerW = Math.Max(Math.Max(headW + globeGap + globeD, tagW), Math.Max(statsW, factW));
        var cardW = innerW + 2 * pad;

        float tagH = 30 * s, nameH = 66 * s, regionH = 34 * s, coordH = 26 * s;
        var headH = tagH + nameH + regionH + coordH;
        var statsH = statRows.Count == 0 ? 0 : 22 * s + statRows.Count * 64 * s;
        var factH = factLines.Count == 0 ? 0 : 16 * s + factLines.Count * 26 * s;
        var globeBlock = o.Globe ? Math.Max(0, globeD + 8 * s - (headH - tagH)) : 0; // globe may be taller than the text head
        var cardH = pad * 0.85f + headH + globeBlock + statsH + factH + pad * 0.9f;

        var right = o.Corner is "br" or "tr";
        var top = o.Corner is "tl" or "tr";
        var x0 = right ? work.Right - margin - cardW : work.Left + margin;
        var y0 = top ? work.Top + margin : work.Bottom - margin - cardH;
        var card = SKRect.Create(x0, y0, cardW, cardH);
        var radius = 22 * s;

        // ---- vignette towards the card's corner, so text stays readable on bright scenes
        var vc = new SKPoint(right ? W : 0, top ? 0 : H);
        using (var vig = new SKPaint
        {
            Shader = SKShader.CreateRadialGradient(vc, Math.Max(cardW, cardH) * 1.9f,
                [new SKColor(4, 6, 10, 150), new SKColor(4, 6, 10, 60), SKColors.Transparent], [0f, 0.55f, 1f], SKShaderTileMode.Clamp),
        })
            canvas.DrawRect(0, 0, W, H, vig);

        // ---- frosted glass: blur what is behind the card, then tint
        using (var snap = SKImage.FromBitmap(bmp))
        using (var rr = new SKRoundRect(card, radius))
        {
            canvas.Save();
            canvas.ClipRoundRect(rr, antialias: true);
            using (var blur = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(28 * s, 28 * s, SKShaderTileMode.Clamp) })
                canvas.DrawImage(snap, 0, 0, blur);
            var tint = (byte)Math.Clamp(o.Opacity / 100.0 * 0.8 * 255, 0, 255);
            using (var p = new SKPaint { Color = new SKColor(10, 13, 20, tint) }) canvas.DrawRect(card, p);
            // faint top sheen
            using (var sheen = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(card.Left, card.Top), new SKPoint(card.Left, card.Top + cardH * 0.5f),
                    [new SKColor(255, 255, 255, 14), SKColors.Transparent], SKShaderTileMode.Clamp),
            })
                canvas.DrawRect(card, sheen);
            canvas.Restore();
            using var border = new SKPaint { Color = new SKColor(255, 255, 255, 36), IsStroke = true, StrokeWidth = Math.Max(1, s), IsAntialias = true };
            canvas.DrawRoundRect(rr, border);
        }

        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        SKPaint Alpha(byte a) => new() { Color = new SKColor(255, 255, 255, a), IsAntialias = true };
        using var accent = new SKPaint { Color = Accent, IsAntialias = true };

        var px = card.Left + pad;
        var y = card.Top + pad * 0.85f;

        // status line
        canvas.DrawCircle(px + 4.5f * s, y + 8 * s, 4.5f * s, accent);
        canvas.DrawText(status, px + 18 * s, y + 13 * s, SKTextAlign.Left, fTag, accent);
        if (clock.Length > 0)
            using (var a = Alpha(140)) canvas.DrawText(clock, card.Right - pad, y + 13 * s, SKTextAlign.Right, fTag, a);
        y += tagH;

        // name / region / coordinates
        canvas.DrawText(name, px, y + 50 * s, SKTextAlign.Left, fName, white);
        y += nameH;
        using (var a = Alpha(195)) canvas.DrawText(region, px, y + 22 * s, SKTextAlign.Left, fRegion, a);
        y += regionH;
        using (var a = Alpha(150)) canvas.DrawText(coord, px, y + 16 * s, SKTextAlign.Left, fCoord, a);
        y += coordH;

        // globe, top-right of the card next to the head block
        if (o.Globe)
        {
            var gx = card.Right - pad - globeD;
            var gy = card.Top + pad * 0.85f + tagH + 4 * s;
            using var g = Globe.Render(globeD, t.Lat, t.Lon, o.UtcNow);
            canvas.DrawBitmap(g, gx, gy);
            var R = globeD / 2f;
            using (var ring = new SKPaint { Color = new SKColor(255, 255, 255, 60), IsStroke = true, StrokeWidth = Math.Max(1, s), IsAntialias = true })
                canvas.DrawCircle(gx + R, gy + R, R - 0.5f, ring);
            var (mx, my) = Globe.Project(t.Lat, t.Lon, Globe.ViewLat(t.Lat), t.Lon);
            float cx = gx + R + (float)mx * R, cy = gy + R + (float)my * R;
            foreach (var (rad, alpha) in new[] { (15f, (byte)55), (9.5f, (byte)110) })
                using (var ping = new SKPaint { Color = Accent.WithAlpha(alpha), IsStroke = true, StrokeWidth = Math.Max(1, 1.2f * s), IsAntialias = true })
                    canvas.DrawCircle(cx, cy, rad * s, ping);
            canvas.DrawCircle(cx, cy, 4.2f * s, accent);
            y += globeBlock;
        }

        // stats
        if (statRows.Count > 0)
        {
            y += 10 * s;
            using (var line = new SKPaint { Color = new SKColor(255, 255, 255, 38), StrokeWidth = Math.Max(1, s) })
                canvas.DrawLine(px, y, card.Right - pad, y, line);
            y += 12 * s;
            using var lab = Alpha(125);
            using var val = Alpha(242);
            foreach (var row in statRows)
            {
                var sx = px;
                foreach (var (st, w) in row)
                {
                    canvas.DrawText(st.Value, sx, y + 32 * s, SKTextAlign.Left, fNum, val);
                    canvas.DrawText(st.Label.ToUpperInvariant(), sx, y + 52 * s, SKTextAlign.Left, fLab, lab);
                    sx += w + colGap;
                }
                y += 64 * s;
            }
        }

        // fact
        if (factLines.Count > 0)
        {
            y += 16 * s;
            using var a = Alpha(175);
            foreach (var l in factLines) { canvas.DrawText(l, px, y + 18 * s, SKTextAlign.Left, fFact, a); y += 26 * s; }
        }

        // attribution, tiny, opposite bottom corner
        using (var fAttr = new SKFont(Fonts.Text, 11 * H / 1080f))
        using (var a = Alpha(110))
        {
            var attr = o.Source.Contains("Black Marble") ? "Imagery: NASA GIBS / Black Marble" : "Imagery © Esri, Maxar, Earthstar Geographics";
            canvas.DrawText(attr, right ? work.Left + 16 : work.Right - 16, work.Bottom - 12, right ? SKTextAlign.Left : SKTextAlign.Right, fAttr, a);
        }
        return bmp;
    }

    public static string Coord(double lat, double lon) =>
        string.Format(Inv, "{0:F4}° {1}   {2:F4}° {3}", Math.Abs(lat), lat >= 0 ? "N" : "S", Math.Abs(lon), lon >= 0 ? "E" : "W");

    static string Ellipsize(string text, SKFont f, float max)
    {
        if (f.MeasureText(text) <= max) return text;
        while (text.Length > 1 && f.MeasureText(text + "…") > max) text = text[..^1];
        return text.TrimEnd() + "…";
    }

    static List<string> Wrap(string text, SKFont f, float max, int maxLines)
    {
        var lines = new List<string>();
        var cur = "";
        foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var tryS = cur.Length > 0 ? cur + " " + w : w;
            if (cur.Length > 0 && f.MeasureText(tryS) > max) { lines.Add(cur); cur = w; } else cur = tryS;
        }
        if (cur.Length > 0) lines.Add(cur);
        if (lines.Count > maxLines)
        {
            var rest = string.Join(" ", lines.Skip(maxLines - 1));
            lines = lines.Take(maxLines - 1).Append(Ellipsize(rest, f, max)).ToList();
        }
        return lines;
    }

    public static byte[] EncodePng(SKBitmap bmp)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
