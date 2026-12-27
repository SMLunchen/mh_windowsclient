// Data colours of what the client draws by hand: the map of the Mesh Observatory, the Funk-Echo window
// with its radar scope, and the marks the models hand on to the lists.
using System.Windows.Media;

namespace MeshhessenClient.Services;

public static partial class DataColors
{
    /// <summary>A frozen brush of a data colour, see-through where an alpha (0..255) is given.</summary>
    public static SolidColorBrush Paint(Color c, byte alpha = 255)
    {
        var brush = new SolidColorBrush(alpha == 255 ? c : ColorSchemes.WithAlpha(c, alpha));
        brush.Freeze();
        return brush;
    }

    /// <summary>The colour between two others: 0 = <paramref name="from"/>, 1 = <paramref name="to"/>.</summary>
    public static Color Between(Color from, Color to, double share)
    {
        share = Math.Clamp(share, 0, 1);
        return Color.FromRgb(
            (byte)(from.R + (to.R - from.R) * share),
            (byte)(from.G + (to.G - from.G) * share),
            (byte)(from.B + (to.B - from.B) * share));
    }

    // ── Mesh Observatory: what is drawn on the raster map ──
    // The map is pulled back with a veil, dark or light as the look underneath is (a map style, not a
    // colour of the client). Lettering, rings and crosses have to read on that veiled map.
    public static readonly Color ObsMapVeilDark  = Rgb(0x0D1117);
    public static readonly Color ObsMapVeilLight = Rgb(0xECEFF2);
    /// <summary>Labels with their halo in the veil colour, selection rings, the cross on a failed node.</summary>
    public static readonly Color ObsMapInkDark  = Rgb(0xE6EDF3);
    public static readonly Color ObsMapInkLight = Rgb(0x1F2328);
    /// <summary>A link without a measured SNR, a node only known from the online map.</summary>
    public static readonly Color ObsMapQuietDark  = Rgb(0x8B949E);
    public static readonly Color ObsMapQuietLight = Rgb(0x606973);

    public static Color ObsMapVeil(bool dark)  => dark ? ObsMapVeilDark  : ObsMapVeilLight;
    public static Color ObsMapInk(bool dark)   => dark ? ObsMapInkDark   : ObsMapInkLight;
    public static Color ObsMapQuiet(bool dark) => dark ? ObsMapQuietDark : ObsMapQuietLight;

    /// <summary>Our own node.</summary>
    public static readonly Color ObsNodeOwn  = Rgb(0x20C997);
    /// <summary>A node heard over the radio.</summary>
    public static readonly Color ObsNodeRf   = Rgb(0x58A6FF);
    /// <summary>A node heard only over MQTT.</summary>
    public static readonly Color ObsNodeMqtt = Rgb(0xDB9A44);
    /// <summary>A confirmed critical node and what hangs on it; the area and the links a failure cuts off.</summary>
    public static readonly Color ObsCritical = Rgb(0xF04C4C);
    /// <summary>A critical node that is not confirmed; nodes that stay on a path beyond the hop limit.</summary>
    public static readonly Color ObsOpen = Rgb(0xFFC107);
    /// <summary>A node that carries the mesh.</summary>
    public static readonly Color ObsLoadBearing = Rgb(0xB197FC);
    /// <summary>Computed: a link is plausible (coverage surface and its edge, planned links, a planned site).</summary>
    public static readonly Color ObsPlausible = Rgb(0x20C997);
    /// <summary>Computed: a link is only possible.</summary>
    public static readonly Color ObsPossible = Rgb(0xFFC107);
    /// <summary>A leg of a proposed connection that was measured, not computed.</summary>
    public static readonly Color ObsMeasured = Rgb(0x58A6FF);

    // ── Funk-Echo: the kinds of request (icon tint, count badge, bar of the statistics) ──
    public static readonly Color EchoNodeInfo   = Rgb(0x8B73D8);
    public static readonly Color EchoPosition   = Rgb(0xDB9A44);
    public static readonly Color EchoTelemetry  = Rgb(0x20C997);
    public static readonly Color EchoTraceroute = Rgb(0x428ECC);
    public static readonly Color EchoAdmin      = Rgb(0xF04C4C);
    /// <summary>A kind the client does not know.</summary>
    public static readonly Color EchoOther      = Rgb(0x8B949E);
    /// <summary>Requests per hour of one station (bars of the drill-down chart).</summary>
    public static readonly Color EchoRequestSeries = Rgb(0x20C997);

    // ── Funk-Echo: radar and situation scope. A green phosphor tube in every colour scheme. ──
    /// <summary>The dark glass of the tube.</summary>
    public static readonly Color ScopeGround = Rgb(0x010503);
    /// <summary>The disc of the radar: centre and rim of its glow.</summary>
    public static readonly Color ScopeDiscCentre = Rgb(0x071E13);
    public static readonly Color ScopeDiscRim    = Rgb(0x010704);
    /// <summary>Range rings and cross hair.</summary>
    public static readonly Color ScopeGrid = Rgb(0x14523C);
    /// <summary>The outer ring, spokes to the stations, lettering of the rings, a quiet station.</summary>
    public static readonly Color ScopeDim = Rgb(0x176B4E);
    /// <summary>Lettering, paths, the sweep, markers.</summary>
    public static readonly Color ScopeTrace = Rgb(0x20C997);
    /// <summary>What glows: our own mast, a fresh packet, a ping, a busy station.</summary>
    public static readonly Color ScopeGlow = Rgb(0x53FFB0);
    /// <summary>The ring around the station that is selected.</summary>
    public static readonly Color ScopeSelected = Rgb(0xFFFFFF);
    /// <summary>Where the base map has no tile, before it is turned into phosphor.</summary>
    public static readonly Color ScopeMapVoid = Rgb(0x000000);
    /// <summary>The base map in six steps of phosphor, dark to bright.</summary>
    public static readonly IReadOnlyList<Color> ScopeMapRamp = new[]
    {
        Rgb(0x010503), Rgb(0x062418), Rgb(0x0C442E), Rgb(0x146E4B), Rgb(0x20A672), Rgb(0x4AE8A8),
    };

    // ── Marks the models hand on as "#RRGGBB" ──
    /// <summary>A sent message: confirmed by the receiver.</summary>
    public const string DeliveryConfirmed = "#25D366";
    /// <summary>A sent message: failed, or its confirmation is forged.</summary>
    public const string DeliveryFailed = "#E53935";
    /// <summary>A sent message: under way, or only relayed.</summary>
    public const string DeliveryOpen = ScaleNone;
}
