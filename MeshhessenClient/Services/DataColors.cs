// Colours that stand for data, not for the look of the client.
using System.Windows.Media;

namespace MeshhessenClient.Services;

/// <summary>
/// Colours that carry a meaning of their own and therefore do not change with the colour scheme: the
/// scale of a signal from bad to good, the colours a node can be given, the series of a chart, lines and
/// marks on a map (whose background is the map, not the client). They are named here once instead of
/// being repeated as numbers where they are used. Everything that belongs to the look of the client
/// (areas, lettering, states) is in <see cref="Theme"/>.
/// <para>
/// The other parts of this class sit next to the code they serve: <c>DataColors.*.cs</c>.
/// </para>
/// </summary>
public static partial class DataColors
{
    public static Color Rgb(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    public static Color Argb(uint v) => Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ── Scale of a quality, bad to good (SNR, RSSI, battery, reserve) ──
    public const string ScaleBad      = "#F44336";
    public const string ScaleMarginal = "#FF9800";
    public const string ScaleMiddle   = "#FFC107";
    public const string ScaleGood     = "#8BC34A";
    public const string ScaleVeryGood = "#4CAF50";
    /// <summary>No value: neutral grey, readable on light and on dark.</summary>
    public const string ScaleNone     = "#9E9E9E";

    // ── Colours a user can give a node (context menu), and the neutral one of a node without ──
    public static readonly (string LabelKey, string Hex)[] NodePalette =
    {
        ("StrColorGreen",  "#00FF00"),
        ("StrColorBlue",   "#0080FF"),
        ("StrColorYellow", "#FFFF00"),
        ("StrColorOrange", "#FF8000"),
        ("StrColorPurple", "#8000FF"),
        ("StrColorBrown",  "#804000"),
        ("StrColorPink",   "#FF00FF"),
        ("StrColorCyan",   "#00FFFF"),
    };
    public const string NodeNeutral = "#546E7A";

    /// <summary>Stand-in where a colour text cannot be read (converters).</summary>
    public const string Unreadable = "#BDBDBD";
}
