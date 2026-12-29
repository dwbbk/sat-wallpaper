using System.Globalization;
using SatWallpaper.Core.Data;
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
    public CardStyle Style { get; init; } = CardStyles.Orbital;
}

/// <summary>
/// Draws the photo and the caption card: a status line, large place name, region, coordinates,
/// a strip of key numbers, an optional fact and a small globe with the day/night terminator.
/// The look (glass, neon, cyber, terminal…) comes from a <see cref="CardStyle"/>.
/// </summary>
public static class OverlayRenderer
{
    public static SKColor Accent => CardStyles.Orbital.Accent;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static SKBitmap Render(SKBitmap photo, Target t, PlaceFacts facts, RenderOptions o)
    {
        var st = o.Style;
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
        if (st.Simple) { RenderSimple(canvas, bmp, t, o, s, work, margin); return bmp; }

        // ---- fonts
        SKFont F(SKTypeface tf, float size) => new(tf, size * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fTag = F(Fonts.MonoMedium, 14);
        using var fName = st.MonoName ? F(Fonts.MonoMedium, 46) : F(Fonts.Display, 58);
        using var fRegion = F(st.MonoName ? Fonts.Mono : Fonts.Text, st.MonoName ? 18 : 21);
        using var fCoord = F(Fonts.Mono, 15);
        using var fNum = st.MonoName ? F(Fonts.MonoMedium, 26) : F(Fonts.DisplayMedium, 30);
        using var fLab = F(Fonts.Mono, 12);
        using var fFact = F(st.MonoName ? Fonts.Mono : Fonts.Italic, st.MonoName ? 15 : 17);

        // ---- content
        var pad = 36 * s;
        var maxText = 760 * s;
        var theme = t.Theme == "random"
            ? (o.Lang == "pl" ? "LOSOWE MIEJSCE" : "RANDOM PLACE")
            : ThemeCatalog.Contains(t.Theme) ? ThemeCatalog.Get(t.Theme).Label(o.Lang).ToUpperInvariant() : t.Theme.ToUpperInvariant();
        var live = Strings.Get(o.Lang, o.NightDim || o.Source.Contains("Black Marble") ? "night" : "live");
        var status = $"{live}  ·  {theme}  ·  ";
        var serial = $"#{o.Serial:0000}";
        var clock = facts.LocalTime.Length > 0 ? $"{facts.LocalTime} {facts.UtcOffset}" : "";

        var name = st.NamePrefix + (st.UpperName ? t.Name.ToUpperInvariant() : t.Name);
        while (fName.Size > 36 * s && fName.MeasureText(name) > maxText) fName.Size -= 2 * s;
        name = Ellipsize(name, fName, maxText);
        var region = Ellipsize(st.UpperName ? t.Region.ToUpperInvariant() : t.Region, fRegion, maxText);
        var coord = Coord(t.Lat, t.Lon) + (facts.ElevationM is { } e && !facts.Stats.Any(x => x.Key == "elev")
            ? "   ↑ " + e.ToString("#,0", PlaceInfoBuilder.NumberFormat(o.Lang)) + " m" : "");

        var colGap = 40 * s;
        var cols = facts.Stats.Select(x => (st: x, w: Math.Max(fNum.MeasureText(x.Value), fLab.MeasureText(x.Label.ToUpperInvariant())))).ToList();
        var statRows = new List<List<(Stat st, float w)>>();
        foreach (var c in cols)
        {
            if (statRows.Count == 0 || statRows[^1].Sum(x => x.w + colGap) + c.w > maxText) statRows.Add([]);
            statRows[^1].Add(c);
        }
        var factLines = facts.Fact.Length > 0 ? Wrap(facts.Fact, fFact, maxText, 2) : [];

        // ---- measure
        // district views always get the map of Poland (it was asked for); the globe setting covers the globe only
        var showMap = o.Globe || (t.Theme == "districts" && PolandMap.Covers(t.Lat, t.Lon));
        var globeD = showMap ? (int)(150 * s) : 0;
        var globeGap = showMap ? 40 * s : 0;
        float headW = new[] { fName.MeasureText(name), fRegion.MeasureText(region), fCoord.MeasureText(coord) }.Max();
        float tagW = fTag.MeasureText(status + serial) + 18 * s + (clock.Length > 0 ? 40 * s + fTag.MeasureText(clock) : 0);
        float statsW = statRows.Count == 0 ? 0 : statRows.Max(r => r.Sum(x => x.w) + colGap * (r.Count - 1));
        float factW = factLines.Count == 0 ? 0 : factLines.Max(l => fFact.MeasureText(l));
        var innerW = Math.Max(Math.Max(headW + globeGap + globeD, tagW), Math.Max(statsW, factW));
        var cardW = innerW + 2 * pad;

        float tagH = 30 * s, nameH = (st.MonoName ? 58 : 66) * s, regionH = 34 * s, coordH = 26 * s;
        var headH = tagH + nameH + regionH + coordH;
        var statsH = statRows.Count == 0 ? 0 : 22 * s + statRows.Count * 64 * s;
        var factH = factLines.Count == 0 ? 0 : 16 * s + factLines.Count * 26 * s;
        var globeBlock = showMap ? Math.Max(0, globeD + 8 * s - (headH - tagH)) : 0;
        var cardH = pad * 0.85f + headH + globeBlock + statsH + factH + pad * 0.9f;

        var right = o.Corner is "br" or "tr";
        var top = o.Corner is "tl" or "tr";
        var x0 = right ? work.Right - margin - cardW : work.Left + margin;
        var y0 = top ? work.Top + margin : work.Bottom - margin - cardH;
        var card = SKRect.Create(x0, y0, cardW, cardH);
        using var shape = CardPath(card, st.Radius * s, st.Chamfer * s);

        // ---- vignette towards the card's corner
        var vc = new SKPoint(right ? W : 0, top ? 0 : H);
        var vg = st.Vignette;
        using (var vig = new SKPaint
        {
            Shader = SKShader.CreateRadialGradient(vc, Math.Max(cardW, cardH) * (st.NoCard ? 2.2f : 1.9f),
                [vg.WithAlpha(st.NoCard ? (byte)170 : (byte)150), vg.WithAlpha(60), SKColors.Transparent], [0f, 0.55f, 1f], SKShaderTileMode.Clamp),
        })
            canvas.DrawRect(0, 0, W, H, vig);

        if (!st.NoCard) DrawCard(canvas, bmp, card, shape, st, o, s);

        // ---- text helpers
        void Text(string text, float x, float y, SKTextAlign align, SKFont font, SKColor color, SKColor? glow = null)
        {
            if (st.NoCard)
                using (var sh = new SKPaint { Color = new SKColor(0, 0, 0, 170), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3 * s) })
                    canvas.DrawText(text, x + 1.5f * s, y + 2 * s, align, font, sh);
            if (glow is { } g)
                using (var gp = new SKPaint { Color = g, IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 9 * s) })
                    canvas.DrawText(text, x, y, align, font, gp);
            using var p = new SKPaint { Color = color, IsAntialias = true };
            canvas.DrawText(text, x, y, align, font, p);
        }
        SKColor Txt(byte a) => st.Text.WithAlpha(a);
        var accent2 = st.Accent2 ?? st.Accent;

        var px = card.Left + pad;
        var y = card.Top + pad * 0.85f;

        // status line
        using (var dot = new SKPaint { Color = st.Accent, IsAntialias = true })
        {
            if (st.Chamfer > 0 || st.MonoName) canvas.DrawRect(px, y + 3.5f * s, 9 * s, 9 * s, dot);
            else canvas.DrawCircle(px + 4.5f * s, y + 8 * s, 4.5f * s, dot);
        }
        Text(status, px + 18 * s, y + 13 * s, SKTextAlign.Left, fTag, st.Accent);
        Text(serial, px + 18 * s + fTag.MeasureText(status), y + 13 * s, SKTextAlign.Left, fTag, accent2);
        if (clock.Length > 0) Text(clock, card.Right - pad, y + 13 * s, SKTextAlign.Right, fTag, st.Accent2 is null ? Txt(140) : accent2.WithAlpha(200));
        y += tagH;

        Text(name, px, y + (st.MonoName ? 44 : 50) * s, SKTextAlign.Left, fName, Txt(255), st.NameGlow);
        y += nameH;
        Text(region, px, y + 22 * s, SKTextAlign.Left, fRegion, Txt(195));
        y += regionH;
        Text(coord, px, y + 16 * s, SKTextAlign.Left, fCoord, Txt(150));
        y += coordH;

        if (showMap)
        {
            var gx = card.Right - pad - globeD;
            var gy = card.Top + pad * 0.85f + tagH + 4 * s;
            var marker = st.Key switch
            {
                "cyber" => accent2,
                "neon" => accent2,
                "minimal" or "midnight" => new SKColor(0xFF, 0x5A, 0x4D),
                _ => st.Accent,
            };
            if (t.Theme == "districts" && PolandMap.Covers(t.Lat, t.Lon))
            {
                // district views: where in Poland this is, instead of the globe
                PolandMap.Draw(canvas, new SKRect(gx, gy, gx + globeD, gy + globeD), t.Lat, t.Lon, st.Globe.SeaDay.WithAlpha(200), st.Globe.LandDay, marker, s);
            }
            else
            {
                using var g = Globe.Render(globeD, t.Lat, t.Lon, o.UtcNow, st.Globe);
                canvas.DrawBitmap(g, gx, gy);
                var R = globeD / 2f;
                using (var ring = new SKPaint { Color = (st.Border.Length > 1 || st.Brackets ? st.Accent : SKColors.White).WithAlpha(70), IsStroke = true, StrokeWidth = Math.Max(1, s), IsAntialias = true })
                    canvas.DrawCircle(gx + R, gy + R, R - 0.5f, ring);
                var (mx, my) = Globe.Project(t.Lat, t.Lon, Globe.ViewLat(t.Lat), t.Lon);
                float cx = gx + R + (float)mx * R, cy = gy + R + (float)my * R;
                foreach (var (rad, alpha) in new[] { (15f, (byte)60), (9.5f, (byte)120) })
                    using (var ping = new SKPaint { Color = marker.WithAlpha(alpha), IsStroke = true, StrokeWidth = Math.Max(1, 1.2f * s), IsAntialias = true })
                        canvas.DrawCircle(cx, cy, rad * s, ping);
                using (var mp = new SKPaint { Color = marker, IsAntialias = true }) canvas.DrawCircle(cx, cy, 4.2f * s, mp);
            }
            y += globeBlock;
        }

        if (statRows.Count > 0)
        {
            y += 10 * s;
            using (var line = new SKPaint { Color = (st.Border.Length > 1 || st.Brackets ? st.Accent : st.Text).WithAlpha(st.Brackets ? (byte)90 : (byte)38), StrokeWidth = Math.Max(1, s) })
            {
                if (st.Brackets) line.PathEffect = SKPathEffect.CreateDash([6 * s, 4 * s], 0);
                canvas.DrawLine(px, y, card.Right - pad, y, line);
            }
            y += 12 * s;
            foreach (var row in statRows)
            {
                var sx = px;
                foreach (var (stat, w) in row)
                {
                    Text(stat.Value, sx, y + 32 * s, SKTextAlign.Left, fNum, Txt(242));
                    Text(stat.Label.ToUpperInvariant(), sx, y + 52 * s, SKTextAlign.Left, fLab, st.Accent2 is null ? Txt(125) : st.Accent.WithAlpha(170));
                    sx += w + colGap;
                }
                y += 64 * s;
            }
        }

        if (factLines.Count > 0)
        {
            y += 16 * s;
            foreach (var l in factLines) { Text(l, px, y + 18 * s, SKTextAlign.Left, fFact, Txt(175)); y += 26 * s; }
        }

        // attribution, tiny, opposite bottom corner
        using (var fAttr = new SKFont(Fonts.Text, 11 * H / 1080f))
        using (var a = new SKPaint { Color = new SKColor(255, 255, 255, 110), IsAntialias = true })
        {
            var attr = o.Source.Contains("Black Marble") ? "Imagery: NASA GIBS / Black Marble" : "Imagery © Esri, Maxar, Earthstar Geographics";
            canvas.DrawText(attr, right ? work.Left + 16 : work.Right - 16, work.Bottom - 12, right ? SKTextAlign.Left : SKTextAlign.Right, fAttr, a);
        }
        return bmp;
    }

    /// <summary>The "Simple" style: a small glass pill with the place name and, under it, the region.</summary>
    static void RenderSimple(SKCanvas canvas, SKBitmap bmp, Target t, RenderOptions o, float s, SKRectI work, float margin)
    {
        var st = o.Style;
        using var fName = new SKFont(Fonts.Display, 30 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        using var fSub = new SKFont(Fonts.Text, 15 * s) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
        var max = 620 * s;
        var name = Ellipsize(t.Name, fName, max);
        var sub = Ellipsize(t.Region, fSub, max);
        float padX = 22 * s, padY = 16 * s;
        var h = 2 * padY + 34 * s + (sub.Length > 0 ? 22 * s : 0);
        // district views: a small map of Poland with a pin, left of the name
        var map = t.Theme == "districts" && PolandMap.Covers(t.Lat, t.Lon);
        var mapD = map ? h - 16 * s : 0;
        var textX = map ? 12 * s + mapD + 14 * s : padX;
        var w = Math.Max(fName.MeasureText(name), sub.Length > 0 ? fSub.MeasureText(sub) : 0) + textX + padX;
        var right = o.Corner is "br" or "tr";
        var top = o.Corner is "tl" or "tr";
        var card = SKRect.Create(right ? work.Right - margin - w : work.Left + margin, top ? work.Top + margin : work.Bottom - margin - h, w, h);
        using var shape = CardPath(card, st.Radius * s, 0);
        DrawCard(canvas, bmp, card, shape, st, o, s);
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var dim = new SKPaint { Color = new SKColor(255, 255, 255, 180), IsAntialias = true };
        if (map)
            PolandMap.Draw(canvas, SKRect.Create(card.Left + 12 * s, card.Top + 8 * s, mapD, mapD), t.Lat, t.Lon,
                new SKColor(255, 255, 255, 34), SKColors.White, new SKColor(0xFF, 0x5A, 0x4D), s * 0.8f);
        canvas.DrawText(name, card.Left + textX, card.Top + padY + 27 * s, SKTextAlign.Left, fName, white);
        if (sub.Length > 0) canvas.DrawText(sub, card.Left + textX, card.Top + padY + 34 * s + 17 * s, SKTextAlign.Left, fSub, dim);
        using var fAttr = new SKFont(Fonts.Text, 11 * o.Height / 1080f);
        using var a = new SKPaint { Color = new SKColor(255, 255, 255, 100), IsAntialias = true };
        canvas.DrawText(o.Source.Contains("Black Marble") ? "NASA GIBS / Black Marble" : "© Esri, Maxar, Earthstar Geographics",
            right ? work.Left + 16 : work.Right - 16, work.Bottom - 12, right ? SKTextAlign.Left : SKTextAlign.Right, fAttr, a);
    }

    static void DrawCard(SKCanvas canvas, SKBitmap bmp, SKRect card, SKPath shape, CardStyle st, RenderOptions o, float s)
    {
        canvas.Save();
        canvas.ClipPath(shape, antialias: true);
        if (st.Blur)
            using (var snap = SKImage.FromBitmap(bmp))
            using (var blur = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(st.BlurSigma * s, st.BlurSigma * s, SKShaderTileMode.Clamp) })
                canvas.DrawImage(snap, 0, 0, blur);
        var tint = (byte)Math.Clamp(o.Opacity / 100.0 * st.TintStrength * 255, 0, 255);
        using (var p = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(card.Left, card.Top), new SKPoint(card.Left, card.Bottom),
                [st.TintTop.WithAlpha(tint), st.TintBottom.WithAlpha(tint)], SKShaderTileMode.Clamp),
        })
            canvas.DrawRect(card, p);
        if (st.Sheen)
            using (var sheen = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(new SKPoint(card.Left, card.Top), new SKPoint(card.Left, card.Top + card.Height * 0.5f),
                    [new SKColor(255, 255, 255, 14), SKColors.Transparent], SKShaderTileMode.Clamp),
            })
                canvas.DrawRect(card, sheen);
        if (st.Scanlines)
            using (var sl = new SKPaint { Color = new SKColor(0, 0, 0, 60), StrokeWidth = Math.Max(1, s) })
                for (var yy = card.Top; yy < card.Bottom; yy += 3 * Math.Max(1, s)) canvas.DrawLine(card.Left, yy, card.Right, yy, sl);
        canvas.Restore();

        SKPaint BorderPaint(float width)
        {
            var p = new SKPaint { IsStroke = true, StrokeWidth = Math.Max(1, width * s), IsAntialias = true };
            if (st.Border.Length > 1)
                p.Shader = SKShader.CreateLinearGradient(new SKPoint(card.Left, card.Top), new SKPoint(card.Right, card.Bottom), st.Border, SKShaderTileMode.Clamp);
            else p.Color = st.Border[0];
            return p;
        }
        if (st.BorderGlow > 0)
            using (var glow = BorderPaint(st.BorderWidth * 3))
            {
                glow.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, st.BorderGlow * s);
                canvas.DrawPath(shape, glow);
            }
        using (var border = BorderPaint(st.BorderWidth)) canvas.DrawPath(shape, border);

        if (st.Brackets)
        {
            using var b = new SKPaint { Color = st.Accent, IsStroke = true, StrokeWidth = 2.5f * s, IsAntialias = true, StrokeCap = SKStrokeCap.Square };
            float g = 8 * s, l = 22 * s;
            var r = SKRect.Inflate(card, g, g);
            canvas.DrawLine(r.Right - l, r.Top, r.Right, r.Top, b); canvas.DrawLine(r.Right, r.Top, r.Right, r.Top + l, b);
            canvas.DrawLine(r.Left, r.Bottom - l, r.Left, r.Bottom, b); canvas.DrawLine(r.Left, r.Bottom, r.Left + l, r.Bottom, b);
            // small accent bar on the top edge, next to the chamfer
            using var bar = new SKPaint { Color = st.Accent2 ?? st.Accent, IsAntialias = true };
            canvas.DrawRect(card.Left + st.Chamfer * s + 10 * s, card.Top - 1.5f * s, 60 * s, 3 * s, bar);
        }
    }

    static SKPath CardPath(SKRect r, float radius, float chamfer)
    {
        var p = new SKPath();
        if (chamfer > 0)
        {
            p.MoveTo(r.Left + chamfer, r.Top);
            p.LineTo(r.Right, r.Top);
            p.LineTo(r.Right, r.Bottom - chamfer);
            p.LineTo(r.Right - chamfer, r.Bottom);
            p.LineTo(r.Left, r.Bottom);
            p.LineTo(r.Left, r.Top + chamfer);
            p.Close();
        }
        else p.AddRoundRect(r, radius, radius);
        return p;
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
