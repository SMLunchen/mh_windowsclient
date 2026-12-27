// The client's colour vocabulary for code: the same keys as in App.xaml, read from the running theme.
using System.Windows;
using System.Windows.Media;
using ModernWpf;

namespace MeshhessenClient.Services;

/// <summary>
/// Colours of the current colour scheme for code. The values live in one place: the theme dictionaries
/// of App.xaml for light, dark and high contrast, and <see cref="ColorSchemes"/> for the designs.
/// <para>
/// For a property of a WPF element use the key, so the element follows a change of the scheme by itself:
/// <c>text.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextMuted)</c>. Read a value with
/// <see cref="Color"/> only where something is drawn by hand (OnRender, charts, map layers, HTML), and
/// draw again on <see cref="Changed"/>.
/// </para>
/// </summary>
public static class Theme
{
    // ── Keys (App.xaml) ──
    // areas
    public const string Bg = "MhBg";                       // page background
    public const string Surface = "MhSurface";             // bars, panels, cards on the background
    public const string SurfaceHigh = "MhSurfaceHigh";     // raised: hover, inputs, a card on a surface
    public const string Border = "MhBorder";               // hairlines, separators
    public const string BorderStrong = "MhBorderStrong";   // outlines that have to be seen
    public const string Overlay = "MhOverlay";             // see-through neutral tint (hover, stripes)
    public const string OverlayStrong = "MhOverlayStrong"; // the same, stronger (pressed, selected)
    public const string Glass = "MhGlass";                 // a panel lying on a map or picture
    public const string Scrim = "MhScrim";                 // darkens what lies under a dialog
    // lettering
    public const string Text = "MhText";                   // normal text
    public const string TextMuted = "MhTextMuted";         // secondary text, labels, units
    public const string TextFaint = "MhTextFaint";         // hints, placeholders, disabled
    // states: lettering, icons and lines
    public const string Ok = "MhOk";
    public const string Warn = "MhWarn";
    public const string Alert = "MhAlert";
    public const string Info = "MhInfo";
    // states: solid areas with OnFill lettering (badges, buttons)
    public const string OkFill = "MhOkFill";
    public const string WarnFill = "MhWarnFill";
    public const string AlertFill = "MhAlertFill";
    public const string InfoFill = "MhInfoFill";
    public const string OffFill = "MhOffFill";
    public const string OnFill = "MhOnFill";
    // states: dots and lamps
    public const string LedOk = "MhLedOk";
    public const string LedWarn = "MhLedWarn";
    public const string LedAlert = "MhLedAlert";
    public const string LedInfo = "MhLedInfo";
    public const string LedOff = "MhLedOff";
    // states: tinted boxes behind text
    public const string OkSoft = "MhOkSoft";
    public const string WarnSoft = "MhWarnSoft";
    public const string AlertSoft = "MhAlertSoft";
    public const string InfoSoft = "MhInfoSoft";
    // the green of the Meshhessen logo
    public const string Brand = "MhBrand";
    // the accent as an area that carries lettering (header band, active step), and that lettering
    public const string AccentFill = "MhAccentFill";
    public const string OnAccent = "MhOnAccent";

    /// <summary>Every key of the vocabulary (tests check that each look and design defines them).</summary>
    public static readonly IReadOnlyList<string> AllKeys = new[]
    {
        Bg, Surface, SurfaceHigh, Border, BorderStrong, Overlay, OverlayStrong, Glass, Scrim,
        Text, TextMuted, TextFaint, Ok, Warn, Alert, Info,
        OkFill, WarnFill, AlertFill, InfoFill, OffFill, OnFill,
        LedOk, LedWarn, LedAlert, LedInfo, LedOff, OkSoft, WarnSoft, AlertSoft, InfoSoft, Brand,
        AccentFill, OnAccent,
    };

    /// <summary>The colour scheme changed (another look or design, Windows switched, another accent):
    /// whatever was drawn with <see cref="Color"/> has to be drawn again. Raised on the UI thread.</summary>
    public static event Action? Changed;

    private static bool _hooked;

    /// <summary>Called by <see cref="ThemeService"/> after a scheme is applied; also hooks the UI library
    /// once, so a switch Windows makes ("follow Windows") is passed on.</summary>
    public static void RaiseChanged()
    {
        if (!_hooked)
        {
            _hooked = true;
            ThemeManager.Current.ActualApplicationThemeChanged += (_, _) => Changed?.Invoke();
            ThemeManager.Current.ActualAccentColorChanged += (_, _) => Changed?.Invoke();
        }
        Changed?.Invoke();
    }

    /// <summary>Is the look underneath a dark one? For the few decisions colours cannot make
    /// (which map style, which picture).</summary>
    public static bool IsDark => ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark;

    /// <summary>Accent colour: of the design, or the one set in Windows.</summary>
    public static Color Accent => ThemeManager.Current.ActualAccentColor;

    /// <summary>Current value of a key. A key that does not exist comes back magenta, so it is seen.</summary>
    public static Color Color(string key) =>
        Application.Current?.TryFindResource(key) switch
        {
            SolidColorBrush brush => brush.Color,
            Color color => color,
            _ => Colors.Magenta,   // colour-ok: marks a missing key
        };

    /// <summary>The current value with another opacity (0..1).</summary>
    public static Color Color(string key, double opacity)
    {
        var c = Color(key);
        return System.Windows.Media.Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * c.A), c.R, c.G, c.B);
    }

    /// <summary>A frozen brush of the current value. It does not follow a later change: prefer the key
    /// with SetResourceReference for element properties.</summary>
    public static SolidColorBrush Brush(string key)
    {
        var brush = new SolidColorBrush(Color(key));
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush Brush(string key, double opacity)
    {
        var brush = new SolidColorBrush(Color(key, opacity));
        brush.Freeze();
        return brush;
    }

    /// <summary>"#RRGGBB" of the current value, for HTML and for models that hand colours on as text.</summary>
    public static string Hex(string key)
    {
        var c = Color(key);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    /// <summary>The current value for an OxyPlot chart.</summary>
    public static OxyPlot.OxyColor Oxy(string key) => Oxy(Color(key));

    public static OxyPlot.OxyColor Oxy(string key, double opacity) => Oxy(Color(key, opacity));

    public static OxyPlot.OxyColor Oxy(Color c) => OxyPlot.OxyColor.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>The current value for a layer of the raster map.</summary>
    public static Mapsui.Styles.Color Map(Color c) => new(c.R, c.G, c.B, c.A);
}
