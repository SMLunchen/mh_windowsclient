// Colour schemes of the client: the two stock looks of the UI library (light, dark), "follow Windows",
// and the designs, which put a palette of their own on top of one of the stock looks.
using System.Windows.Media;

namespace MeshhessenClient.Services;

/// <summary>One colour scheme. A design is a stock look (<see cref="Dark"/>) plus the colours it changes:
/// the page background, three surface steps for bars, lists and inputs, and the accent of buttons,
/// selections and links. Everything else is derived, so a new design is one line in
/// <see cref="ColorSchemes.All"/>.</summary>
public sealed record ColorScheme(
    string Key,
    string LabelKey,
    bool? Dark,                 // true/false = stock look underneath, null = as Windows has it
    Color? Background = null,   // page background; null = the stock look unchanged
    Color? Surface = null,      // bars and panels on the background
    Color? SurfaceHigh = null,  // raised surface: list rows, inputs, hover
    Color? Accent = null,       // null = the accent colour set in Windows
    Color? Text = null)         // null = black on a light look, white on a dark one
{
    /// <summary>A design with a palette of its own (not light, dark or "follow Windows").</summary>
    public bool HasPalette => Background.HasValue;

    /// <summary>Colour of the lettering on the background.</summary>
    public Color Lettering => Text ?? (Dark == true ? Colors.White : Colors.Black);
}

public static class ColorSchemes
{
    private static Color Rgb(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    /// <summary>Order = order in the settings.</summary>
    public static readonly IReadOnlyList<ColorScheme> All = new[]
    {
        new ColorScheme(ThemeModes.Light,  "StrThemeLight",  Dark: false),
        new ColorScheme(ThemeModes.Dark,   "StrThemeDark",   Dark: true),
        new ColorScheme(ThemeModes.System, "StrThemeSystem", Dark: null),
        // Dark grey: one step up from the black of the dark mode
        new ColorScheme("gray",   "StrThemeGray",   Dark: true,  Rgb(0x2B2D30), Rgb(0x34373B), Rgb(0x3F4247), Rgb(0x8AB4F8)),
        // Navy
        new ColorScheme("navy",   "StrThemeNavy",   Dark: true,  Rgb(0x0E1A30), Rgb(0x162643), Rgb(0x1E3257), Rgb(0x5AA9FF)),
        // Light blue, after the look of Windows XP and 7
        new ColorScheme("sky",    "StrThemeSky",    Dark: false, Rgb(0xEAF2FB), Rgb(0xD5E5F6), Rgb(0xC3DAF2), Rgb(0x1F5FBF)),
        // Orange on a warm dark ground
        new ColorScheme("orange", "StrThemeOrange", Dark: true,  Rgb(0x1F1A16), Rgb(0x2B241E), Rgb(0x392F27), Rgb(0xFF8A1F)),
        // Phosphor: green lettering on a nearly black screen, like a monochrome monitor
        new ColorScheme("phosphor", "StrThemePhosphor", Dark: true, Rgb(0x040A06), Rgb(0x0A1A0F), Rgb(0x112A19), Rgb(0x39FF6A), Rgb(0x8CF7A4)),
    };

    public static ColorScheme? ByKey(string? key) =>
        All.FirstOrDefault(s => string.Equals(s.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase));

    // ── Colour arithmetic ─────────────────────────────────────────────────────

    /// <summary><paramref name="over"/> laid on <paramref name="ground"/> with the given share (0..1), opaque.</summary>
    public static Color Blend(Color ground, Color over, double share)
    {
        share = Math.Clamp(share, 0, 1);
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * share);
        return Color.FromRgb(Mix(ground.R, over.R), Mix(ground.G, over.G), Mix(ground.B, over.B));
    }

    public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    /// <summary>Relative luminance after WCAG 2 (0 = black, 1 = white).</summary>
    public static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>Contrast ratio after WCAG 2 (1 to 21).</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Text colour for a filled area: black or white, whichever reads better on it. A node colour
    /// a user chose stays as it is and the lettering follows it (yellow and cyan get black, blue and
    /// purple white).</summary>
    public static Color TextOn(Color fill) =>
        Contrast(fill, Colors.Black) >= Contrast(fill, Colors.White) ? Colors.Black : Colors.White;

    // ── What a design changes ─────────────────────────────────────────────────

    /// <summary>Values for the palette of the UI library (properties of ModernWpf.ColorPaletteResources by
    /// name). The "Alt" colours are the background and its see-through steps, the "Chrome" and "List"
    /// colours the surfaces, the "Base" colours the lettering (only set by a design with lettering of its
    /// own; otherwise the stock look's black or white stays).</summary>
    public static IReadOnlyDictionary<string, Color> Palette(ColorScheme s)
    {
        var map = new Dictionary<string, Color>();
        if (!s.HasPalette) return map;
        Color bg = s.Background!.Value, surface = s.Surface ?? bg, high = s.SurfaceHigh ?? surface;
        Color text = s.Lettering;

        // Lettering of its own (phosphor): the library's text colour and its see-through steps
        if (s.Text.HasValue)
        {
            map["BaseHigh"]       = text;
            map["BaseMediumHigh"] = WithAlpha(text, 0xCC);
            map["BaseMedium"]     = WithAlpha(text, 0x99);
            map["BaseMediumLow"]  = WithAlpha(text, 0x66);
            map["BaseLow"]        = WithAlpha(text, 0x33);
            map["ChromeAltLow"]   = text;
        }

        map["AltHigh"]       = bg;
        map["AltMediumHigh"] = WithAlpha(bg, 0xCC);
        map["AltMedium"]     = WithAlpha(bg, 0x99);
        map["AltMediumLow"]  = WithAlpha(bg, 0x66);
        map["AltLow"]        = WithAlpha(bg, 0x33);

        map["ChromeLow"]       = Blend(bg, surface, 0.6);
        map["ChromeMediumLow"] = surface;
        map["ChromeMedium"]    = Blend(surface, high, 0.5);
        map["ChromeHigh"]      = Blend(high, text, 0.35);
        map["ChromeGray"]      = Blend(high, text, 0.45);
        map["ChromeDisabledHigh"] = high;
        map["ChromeDisabledLow"]  = Blend(high, text, 0.5);
        map["ListLow"]    = surface;
        map["ListMedium"] = high;
        return map;
    }

    /// <summary>The client's own theme colours (App.xaml) as a design sets them. Chat bubbles stay close to
    /// neutral in every design: the tint of a node colour lies on top of them and has to show.</summary>
    public static IReadOnlyDictionary<string, Color> AppColors(ColorScheme s)
    {
        var map = new Dictionary<string, Color>();
        if (!s.HasPalette) return map;
        bool dark = s.Dark == true;
        Color bg = s.Background!.Value, surface = s.Surface ?? bg, high = s.SurfaceHigh ?? surface;
        Color text = s.Lettering;
        Color accent = s.Accent ?? Rgb(0x2A70C8);
        Color neutral = Color.FromRgb(0x80, 0x80, 0x80);

        // The colour vocabulary (App.xaml, Mh…): areas and lettering come from the design, the colours of
        // states stay those of the stock look underneath, which are chosen to read on dark or light.
        map["MhBg"]           = bg;
        map["MhSurface"]      = surface;
        map["MhSurfaceHigh"]  = high;
        map["MhBorder"]       = Blend(high, text, 0.16);
        map["MhBorderStrong"] = Blend(high, text, 0.42);
        map["MhText"]         = text;
        map["MhTextMuted"]    = Blend(high, text, 0.66);
        map["MhTextFaint"]    = Blend(high, text, 0.42);
        map["MhOverlay"]      = WithAlpha(text, 0x1A);
        map["MhOverlayStrong"] = WithAlpha(text, 0x30);
        map["MhGlass"]        = WithAlpha(surface, 0xE0);
        map["MhBrand"]        = dark ? Rgb(0x20C997) : Rgb(0x198754);

        // Bubbles: the surface, pulled a little towards grey so a blue or orange ground does not swallow a node tint
        Color bubble = dark ? Blend(Blend(surface, neutral, 0.12), Colors.White, 0.03) : Colors.White;
        map["MsgBubbleOtherBg"]     = bubble;
        map["MsgBubbleOtherBorder"] = Blend(bubble, text, dark ? 0.12 : 0.18);
        map["MsgBubbleSelfBg"]      = Blend(bubble, Rgb(0x20C997), dark ? 0.16 : 0.14);
        map["MsgBubbleSelfBorder"]  = Blend(bubble, Rgb(0x20C997), dark ? 0.28 : 0.40);
        map["MsgSenderNameFg"]      = dark ? Blend(accent, Colors.White, 0.25) : Blend(accent, Colors.Black, 0.25);
        map["PlotTrackerBg"]        = high;
        map["PlotTrackerBorder"]    = Blend(high, text, 0.25);
        map["NcReadonlyBg"]         = surface;
        return map;
    }

    /// <summary>Hover and selection of the list rows: top and bottom of a soft gradient in the accent colour.</summary>
    public static IReadOnlyDictionary<string, (Color Top, Color Bottom)> AppGradients(ColorScheme s)
    {
        var map = new Dictionary<string, (Color, Color)>();
        if (!s.HasPalette) return map;
        Color bg = s.Background!.Value;
        Color accent = s.Accent ?? Rgb(0x2A70C8);
        Color text = s.Lettering;
        map["NodeRowHoverBg"]    = (Blend(bg, accent, 0.22), Blend(bg, accent, 0.10));
        map["NodeRowSelectedBg"] = (Blend(bg, accent, 0.42), Blend(bg, accent, 0.24));
        map["NodeRowInactiveBg"] = (Blend(bg, text, 0.16), Blend(bg, text, 0.08));
        return map;
    }

    /// <summary>Borders that go with <see cref="AppGradients"/>.</summary>
    public static IReadOnlyDictionary<string, Color> AppBorders(ColorScheme s)
    {
        var map = new Dictionary<string, Color>();
        if (!s.HasPalette) return map;
        Color bg = s.Background!.Value;
        Color accent = s.Accent ?? Rgb(0x2A70C8);
        map["NodeRowHoverBorder"]    = Blend(bg, accent, 0.35);
        map["NodeRowSelectedBorder"] = Blend(bg, accent, 0.65);
        return map;
    }
}

/// <summary>Text size of the whole client as a zoom factor in percent.</summary>
public static class UiScales
{
    public const int Default = 100;

    /// <summary>The steps the settings offer.</summary>
    public static readonly IReadOnlyList<int> Steps = new[] { 85, 100, 115, 130, 150 };

    /// <summary>A stored value, brought to one of the offered steps (a damaged or foreign value is 100).</summary>
    public static int Normalize(int percent) => Steps.Contains(percent) ? percent : Default;
}
