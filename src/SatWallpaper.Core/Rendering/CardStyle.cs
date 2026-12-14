using SkiaSharp;

namespace SatWallpaper.Core.Rendering;

public sealed record GlobePalette(SKColor LandDay, SKColor SeaDay, SKColor LandNight, SKColor SeaNight);

/// <summary>A look for the caption card. All presets share one layout; they differ in material, colour and type.</summary>
public sealed record CardStyle
{
    public required string Key { get; init; }
    public required string En { get; init; }
    public required string Pl { get; init; }
    public string Label(string lang) => lang == "pl" ? Pl : En;

    public SKColor Accent { get; init; } = new(0xFF, 0xB8, 0x4D);
    /// <summary>Second accent for the status line extras (#serial, time).</summary>
    public SKColor? Accent2 { get; init; }
    public SKColor Text { get; init; } = SKColors.White;

    /// <summary>Only the place name and country: no status line, coordinates, numbers, fact or globe.</summary>
    public bool Simple { get; init; }
    /// <summary>No card at all, text with a drop shadow.</summary>
    public bool NoCard { get; init; }
    public bool Blur { get; init; } = true;
    public float BlurSigma { get; init; } = 28;
    /// <summary>Glass tint, top and bottom (a gradient when they differ).</summary>
    public SKColor TintTop { get; init; } = new(10, 13, 20);
    public SKColor TintBottom { get; init; } = new(10, 13, 20);
    /// <summary>Multiplies the user's opacity setting.</summary>
    public float TintStrength { get; init; } = 0.8f;
    public bool Sheen { get; init; } = true;

    public float Radius { get; init; } = 22;
    /// <summary>Chamfered corners (top-left and bottom-right), in px at 1080p. 0 = none.</summary>
    public float Chamfer { get; init; }
    public SKColor[] Border { get; init; } = [new(255, 255, 255, 36)];
    public float BorderWidth { get; init; } = 1;
    /// <summary>Blurred copy of the border, in px at 1080p. 0 = none.</summary>
    public float BorderGlow { get; init; }
    /// <summary>HUD corner brackets outside the card.</summary>
    public bool Brackets { get; init; }
    public bool Scanlines { get; init; }

    public bool MonoName { get; init; }
    public bool UpperName { get; init; }
    public string NamePrefix { get; init; } = "";
    /// <summary>Glow behind the place name. Null = none.</summary>
    public SKColor? NameGlow { get; init; }
    public SKColor Vignette { get; init; } = new(4, 6, 10);

    public GlobePalette Globe { get; init; } = new(new(232, 236, 242), new(30, 38, 54), new(96, 104, 120), new(13, 17, 26));
}

public static class CardStyles
{
    public static readonly CardStyle Orbital = new() { Key = "orbital", En = "Orbital", Pl = "Orbita" };

    public static readonly IReadOnlyList<CardStyle> All =
    [
        Orbital,
        new()
        {
            Key = "midnight", En = "Midnight", Pl = "Północ",
            Accent = new(0xC9, 0xD3, 0xE6), TintTop = new(4, 5, 8), TintBottom = new(2, 2, 4), TintStrength = 1.05f,
            BlurSigma = 36, Border = [new(255, 255, 255, 22)], Sheen = false, Radius = 14, Vignette = new(0, 0, 0),
            Globe = new(new(205, 210, 220), new(18, 20, 26), new(70, 74, 84), new(6, 7, 10)),
        },
        new()
        {
            Key = "neon", En = "Neon", Pl = "Neon",
            Accent = new(0x00, 0xF0, 0xFF), Accent2 = new(0xFF, 0x2B, 0xD6), TintTop = new(12, 4, 26), TintBottom = new(4, 2, 14), TintStrength = 0.95f,
            Border = [new(0xFF, 0x2B, 0xD6), new(0x00, 0xF0, 0xFF)], BorderWidth = 1.6f, BorderGlow = 10, Radius = 18,
            NameGlow = new(0xFF, 0x2B, 0xD6, 150), Vignette = new(10, 0, 20),
            Globe = new(new(0x7C, 0xF9, 0xFF), new(22, 10, 48), new(40, 80, 110), new(10, 4, 24)),
        },
        new()
        {
            Key = "cyber", En = "Cyber", Pl = "Cyber",
            Accent = new(0xFC, 0xEE, 0x0A), Accent2 = new(0x00, 0xE5, 0xFF), TintTop = new(14, 14, 10), TintBottom = new(6, 6, 4), TintStrength = 1.1f,
            Blur = true, BlurSigma = 20, Sheen = false, Radius = 0, Chamfer = 26,
            Border = [new(0xFC, 0xEE, 0x0A, 220)], BorderWidth = 1.5f, Brackets = true, Scanlines = true,
            MonoName = true, UpperName = true, Vignette = new(8, 8, 0),
            Globe = new(new(0xFC, 0xEE, 0x0A), new(24, 24, 18), new(90, 86, 20), new(10, 10, 6)),
        },
        new()
        {
            Key = "synthwave", En = "Synthwave", Pl = "Synthwave",
            Accent = new(0xFF, 0x6E, 0xC7), Accent2 = new(0x8B, 0xE9, 0xFF), TintTop = new(30, 8, 52), TintBottom = new(6, 2, 20), TintStrength = 0.95f,
            Border = [new(0xFF, 0x6E, 0xC7), new(0x7B, 0x2F, 0xFF)], BorderWidth = 1.6f, BorderGlow = 14, Radius = 20,
            NameGlow = new(0xFF, 0x6E, 0xC7, 170), Scanlines = true, Vignette = new(20, 0, 30),
            Globe = new(new(0xFF, 0x9E, 0xDB), new(36, 12, 70), new(110, 50, 120), new(14, 4, 30)),
        },
        new()
        {
            Key = "terminal", En = "Terminal", Pl = "Terminal",
            Accent = new(0x39, 0xFF, 0x14), Text = new(0xB8, 0xFF, 0xA8), TintTop = new(0, 6, 0), TintBottom = new(0, 2, 0), TintStrength = 1.2f,
            Blur = false, Sheen = false, Radius = 4, Border = [new(0x39, 0xFF, 0x14, 120)], Scanlines = true,
            MonoName = true, NamePrefix = "> ", NameGlow = new(0x39, 0xFF, 0x14, 110), Vignette = new(0, 6, 0),
            Globe = new(new(0x39, 0xFF, 0x14), new(0, 26, 6), new(20, 90, 20), new(0, 10, 2)),
        },
        new()
        {
            Key = "simple", En = "Simple", Pl = "Prosty",
            Simple = true, Accent = SKColors.White, BlurSigma = 24, TintTop = new(8, 10, 14), TintBottom = new(8, 10, 14), TintStrength = 0.75f,
            Radius = 14, Sheen = false, Border = [new(255, 255, 255, 26)], Vignette = new(0, 0, 0),
        },
        new()
        {
            Key = "minimal", En = "Minimal", Pl = "Minimalny",
            Accent = SKColors.White, NoCard = true, Vignette = new(0, 0, 0),
        },
    ];

    public static bool Contains(string key) => All.Any(s => s.Key == key);
    public static CardStyle Get(string? key) => All.FirstOrDefault(s => s.Key == key) ?? Orbital;
}
