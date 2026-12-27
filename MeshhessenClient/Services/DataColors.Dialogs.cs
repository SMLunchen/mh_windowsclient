// Data colours of the dialogs: marks the map pickers and the tile wizard draw on the raster map.
using System.Windows.Media;

namespace MeshhessenClient.Services;

public static partial class DataColors
{
    // ── Area picker of the T-Deck wizard: rectangles drawn on the map (see-through, the map stays readable) ──
    /// <summary>A rectangle that is finished and counts for the download: inside and outline.</summary>
    public static readonly Color MapAreaPickedFill = Argb(0x461E90FF);
    public static readonly Color MapAreaPickedLine = Argb(0xDC1E90FF);
    /// <summary>The rectangle while it is being dragged: inside and outline.</summary>
    public static readonly Color MapAreaDraggingFill = Argb(0x46FFA500);
    public static readonly Color MapAreaDraggingLine = Argb(0xDCFFA500);

    // ── Point pickers: one pin on the map ──
    /// <summary>The position picked by a click (fixed position of a node).</summary>
    public static readonly Color MapPickedPin = Argb(0xC8DC3C3C);
    /// <summary>Where a node is known to be, as a reference next to the point to pick.</summary>
    public static readonly Color MapReferencePin = Argb(0xC8FF8C00);
    /// <summary>Rim of a pin, so it stands out on every map style.</summary>
    public static readonly Color MapPinRim = Rgb(0xFFFFFF);
}
