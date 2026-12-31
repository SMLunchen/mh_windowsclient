// Data colours of the precision circles on the map (opt-in layer).
using System.Windows.Media;

namespace MeshhessenClient.Services;

public static partial class DataColors
{
    // ── Map: the area a node with a blurred position may be in. Muted on purpose: the circles
    //    are background, the pins and their lettering are what the map is read by. ──

    /// <summary>Thin outline of a precision circle.</summary>
    public static readonly Color MapPrecisionLine = Argb(0x8C546E7A);
    /// <summary>Its very light fill. Circles of one precision are merged before they are drawn, so
    /// overlapping ones do not add up.</summary>
    public static readonly Color MapPrecisionFill = Argb(0x12546E7A);
}
