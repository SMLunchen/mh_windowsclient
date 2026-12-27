// Data colours of the charts: series, value scales, night bands and the marks of the link profile.
using System.Windows.Media;
using OxyPlot;

namespace MeshhessenClient.Services;

public static partial class DataColors
{
    // ── Series of a chart ──
    // One palette for every chart of the client (dashboard, telemetry plot, segment SNR). Lines, bars and
    // dots take the colours in this order; a ninth series starts again at the first.
    public static readonly IReadOnlyList<Color> ChartSeries = new[]
    {
        Rgb(0x1F6FEB),   // blue
        Rgb(0x3FB97E),   // green
        Rgb(0xFFAB4C),   // amber
        Rgb(0xF04C4C),   // red
        Rgb(0xA274FF),   // purple
        Rgb(0x00CDDA),   // cyan
        Rgb(0xFF7B54),   // orange
        Rgb(0x52AEFF),   // light blue
    };

    /// <summary>Contrast to the ground a line, bar or dot needs to stand out (WCAG 2, graphics).</summary>
    public const double MarkContrast = 3.0;
    /// <summary>Contrast to the ground small lettering needs to be read (WCAG 2, text).</summary>
    public const double LetteringContrast = 4.5;

    /// <summary>The colour of the series with this number, as the palette has it.</summary>
    public static Color ChartSeriesAt(int index)
    {
        int n = ChartSeries.Count;
        return ChartSeries[((index % n) + n) % n];
    }

    /// <summary>The colour of a series as a mark (line, bar, dot) on the given ground: the palette's colour,
    /// moved towards black or white only where it would not stand out otherwise, so the same palette reads
    /// on dark and on light grounds.</summary>
    public static Color ChartSeriesOn(Color ground, int index) =>
        ReadableOn(ground, ChartSeriesAt(index), MarkContrast);

    /// <summary>The colour of a series as lettering on the given ground (name of a node in its series colour).</summary>
    public static Color ChartSeriesLetteringOn(Color ground, int index) =>
        ReadableOn(ground, ChartSeriesAt(index), LetteringContrast);

    /// <summary>A data colour as it is shown on a ground: unchanged where it has the wanted contrast,
    /// otherwise moved towards black (light ground) or white (dark ground) just far enough. The hue stays,
    /// so the colour keeps its meaning.</summary>
    public static Color ReadableOn(Color ground, Color colour, double contrast)
    {
        if (ColorSchemes.Contrast(colour, ground) >= contrast) return colour;
        Color towards = ColorSchemes.TextOn(ground);
        for (int step = 1; step < 20; step++)
        {
            Color moved = ColorSchemes.Blend(colour, towards, step * 0.05);
            if (ColorSchemes.Contrast(moved, ground) >= contrast) return moved;
        }
        return towards;
    }

    // ── Value scales ──
    /// <summary>Scale of a heatmap from the lowest to the highest value (Viridis: dark violet over green
    /// to yellow). It keeps its order for colour-blind readers and on every ground.</summary>
    public static OxyPalette HeatmapScale(int steps) => OxyPalettes.Viridis(steps);

    /// <summary>Daily candle: the value closed above its opening / below it.</summary>
    public static readonly Color CandleRising  = Rgb(0x3FB97E);
    public static readonly Color CandleFalling = Rgb(0xF04C4C);

    /// <summary>State timeline: an hour in which the node was heard (an hour without is an empty cell).</summary>
    public static readonly Color StateActive = Rgb(0x3FB97E);

    /// <summary>Night between sunset and sunrise, laid behind the series of a time chart: see-through blue.</summary>
    public static readonly Color NightBand = Argb(0x1E0050B4);

    // ── Link profile (terrain cross-section between two nodes) ──
    public static readonly Color TerrainLine  = Rgb(0x608C48);
    public static readonly Color TerrainFill  = Argb(0x6E4C7D3C);
    /// <summary>Straight line between the two antennas.</summary>
    public static readonly Color LineOfSight  = Rgb(0xD3D3D3);
    /// <summary>Lower edge of the first Fresnel zone (60 %) under the line of sight.</summary>
    public static readonly Color FresnelZone  = Rgb(0xFFA03C);
}
