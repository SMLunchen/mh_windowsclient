// Data colours of the main window: what it draws on the map, and the request types of the header radar.
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MeshhessenClient.Services;

public static partial class DataColors
{
    // ── Conversions the main window needs ──

    /// <summary>A colour text ("#RRGGBB", "#AARRGGBB", a colour name) as a colour; the neutral grey of
    /// <see cref="Unreadable"/> when it cannot be read.</summary>
    public static Color FromText(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            try { return (Color)ColorConverter.ConvertFromString(text); }
            catch (FormatException) { }
            catch (NotSupportedException) { }
        }
        return (Color)ColorConverter.ConvertFromString(Unreadable);
    }

    /// <summary>A colour of the raster map as a WPF colour (legend dot for a line drawn there).</summary>
    public static Color FromMap(Mapsui.Styles.Color c) => Color.FromArgb((byte)c.A, (byte)c.R, (byte)c.G, (byte)c.B);

    /// <summary>"r,g,b" in decimal, as the bands of the environment heatmap carry their colour.</summary>
    public static Color FromRgbList(string rgb)
    {
        var p = rgb.Split(',');
        return Color.FromRgb(
            byte.Parse(p[0], CultureInfo.InvariantCulture),
            byte.Parse(p[1], CultureInfo.InvariantCulture),
            byte.Parse(p[2], CultureInfo.InvariantCulture));
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush FrozenScale(params (Color Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(color, offset));
        brush.Freeze();
        return brush;
    }

    // ── Raster map: pins and their lettering. The ground is the map, in every colour scheme. ──

    /// <summary>Pin of a node without a colour of its own, and its track (raster and vector map).</summary>
    public static readonly Color MapPinDefault = Rgb(0xE53935);
    /// <summary>Ring around a pin, an arrow, a marker.</summary>
    public static readonly Color MapPinOutline = Rgb(0xFFFFFF);
    /// <summary>Ring of a node that reports environment data.</summary>
    public static readonly Color MapPinEnvOutline = Rgb(0x2ECC40);
    /// <summary>Our own position: dot and name.</summary>
    public static readonly Color MapOwnPosition = Rgb(0x0000FF);
    /// <summary>A waypoint.</summary>
    public static readonly Color MapWaypointFill = Argb(0xDCFFA500);
    /// <summary>Lettering on the map.</summary>
    public static readonly Color MapLabelText = Rgb(0x000000);
    /// <summary>Lettering of a less certain mark (the second solution of a position estimate).</summary>
    public static readonly Color MapLabelTextSoft = Rgb(0x3C3C3C);
    /// <summary>Light ground behind lettering on the map.</summary>
    public static readonly Color MapLabelHalo = Argb(0xB4FFFFFF);
    /// <summary>The same, nearly opaque, for a label that has to stand out (the estimated position).</summary>
    public static readonly Color MapLabelHaloStrong = Argb(0xDCFFFFFF);
    /// <summary>Dark edge under a coloured line, so it reads on any ground.</summary>
    public static readonly Color MapLineCasing = Argb(0xC8141414);

    // ── Traceroutes on the map ──

    /// <summary>A hop that looks like a reception without radio (the lightning line).</summary>
    public static readonly Color TraceMqttHop = Rgb(0xFFDC00);
    /// <summary>Its click dot on the vector map.</summary>
    public static readonly Color TraceMqttHopDot = Argb(0xB3FFDC00);
    /// <summary>Edge under the lightning line.</summary>
    public static readonly Color TraceMqttCasing = Argb(0xD9000000);
    /// <summary>A hop without a reading.</summary>
    public static readonly Color TraceUnknownHop = Rgb(0x969696);
    /// <summary>The "?" mark of a hop whose place is not known: dot, box and lettering.</summary>
    public static readonly Color TraceUnknownMarkerFill = Argb(0xB4969696);
    public static readonly Color TraceUnknownLabelBack = Argb(0xC8646464);
    public static readonly Color TraceUnknownLabelText = Rgb(0xFFFFFF);
    /// <summary>A route that has no colour assigned.</summary>
    public static readonly Color TraceFallback = Rgb(0x00FFFF);

    /// <summary>The two line kinds above for the legend that lies on the map.</summary>
    public static readonly Brush TraceMqttHopBrush = Frozen(TraceMqttHop);
    public static readonly Brush TraceUnknownHopBrush = Frozen(TraceUnknownHop);

    // ── Neighbour lines: by signal (the scale bad → good) or by age (fresh → old) ──

    public static readonly Color NeighborSnrBad = FromText(ScaleBad);
    public static readonly Color NeighborSnrMiddle = FromText(ScaleMiddle);
    public static readonly Color NeighborSnrGood = FromText(ScaleVeryGood);
    /// <summary>A link without a reading.</summary>
    public static readonly Color NeighborSnrNone = Argb(0xA0808080);
    public static readonly Color NeighborAgeFresh = Rgb(0x00E5FF);
    /// <summary>Deep purple, distinct from the grey of a hop.</summary>
    public static readonly Color NeighborAgeOld = Rgb(0x5E35B1);
    /// <summary>A link whose time is not known.</summary>
    public static readonly Color NeighborAgeNone = Argb(0xA05E35B1);

    /// <summary>The two scales as bars for the legend (left = bad or fresh).</summary>
    public static readonly Brush NeighborSnrScaleBrush =
        FrozenScale((NeighborSnrBad, 0), (NeighborSnrMiddle, 0.5), (NeighborSnrGood, 1));
    public static readonly Brush NeighborAgeScaleBrush =
        FrozenScale((NeighborAgeFresh, 0), (NeighborAgeOld, 1));

    // ── Environment data on the raster map ──

    /// <summary>Value box under a pin: light yellow with dark lettering.</summary>
    public static readonly Color EnvBoxFill = Argb(0xEBFFFACD);
    public static readonly Color EnvBoxText = Rgb(0x000000);
    /// <summary>Lines of equal value in the heatmap, and the edge of the field.</summary>
    public static readonly Color EnvContourLine = Argb(0x80282828);
    public static readonly Color EnvBorderLine = Argb(0xD91E1E1E);
    /// <summary>Number on a line of equal value, as on a weather map: white on red.</summary>
    public static readonly Color EnvValueLabelFill = Argb(0xEBC62828);
    public static readonly Color EnvValueLabelText = Rgb(0xFFFFFF);

    // The header radar (Funk-Echo) takes its colours per kind of request from the Funk-Echo window's
    // set: DataColors.Echo… in DataColors.Drawn.cs.
}
