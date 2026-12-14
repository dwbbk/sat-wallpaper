using SkiaSharp;

namespace SatWallpaper.Core.Rendering;

/// <summary>Bundled typefaces (Inter and JetBrains Mono, both SIL Open Font License).</summary>
public static class Fonts
{
    static readonly Lazy<SKTypeface> _display = new(() => Load("InterDisplay-SemiBold.ttf"));
    static readonly Lazy<SKTypeface> _displayMedium = new(() => Load("InterDisplay-Medium.ttf"));
    static readonly Lazy<SKTypeface> _text = new(() => Load("Inter-Regular.ttf"));
    static readonly Lazy<SKTypeface> _textMedium = new(() => Load("Inter-Medium.ttf"));
    static readonly Lazy<SKTypeface> _italic = new(() => Load("Inter-Italic.ttf"));
    static readonly Lazy<SKTypeface> _mono = new(() => Load("JetBrainsMono-Regular.ttf"));
    static readonly Lazy<SKTypeface> _monoMedium = new(() => Load("JetBrainsMono-Medium.ttf"));

    public static SKTypeface Display => _display.Value;
    public static SKTypeface DisplayMedium => _displayMedium.Value;
    public static SKTypeface Text => _text.Value;
    public static SKTypeface TextMedium => _textMedium.Value;
    public static SKTypeface Italic => _italic.Value;
    public static SKTypeface Mono => _mono.Value;
    public static SKTypeface MonoMedium => _monoMedium.Value;

    static SKTypeface Load(string name)
    {
        var asm = typeof(Fonts).Assembly;
        using var s = asm.GetManifestResourceStream("Fonts." + name)
            ?? throw new InvalidOperationException("missing font resource " + name);
        return SKTypeface.FromStream(s) ?? SKTypeface.Default;
    }
}
