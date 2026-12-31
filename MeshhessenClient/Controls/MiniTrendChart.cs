using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MeshhessenClient.Services;

namespace MeshhessenClient.Controls;

/// <summary>
/// A small chart of one metric over time, for the tabs of the telemetry window: title and newest value on
/// top, one line below, lowest and highest value on the left, first and last day underneath. One metric and
/// one scale per chart; several metrics stand next to each other as charts of their own. The line breaks
/// where the node was silent. Moving the mouse over it shows the reading under the pointer in the top line.
/// Colours come from the colour vocabulary at the moment of drawing and follow a change of the scheme.
/// </summary>
public sealed class MiniTrendChart : FrameworkElement
{
    private const double HeaderHeight = 20;
    private const double FooterHeight = 15;
    private const double PlotPadding = 5;       // room for the end marker inside the plot area

    private IReadOnlyList<TrendPoint> _points = Array.Empty<TrendPoint>();
    private List<List<TrendPoint>> _runs = new();
    private DateTime _from, _to;
    private double _min, _max;
    private int _hover = -1;

    /// <summary>Name of the metric, shown at the top left.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Turns a value into text with its unit.</summary>
    public Func<double, string> Format { get; set; } = v => v.ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>Raised on a click: the window opens the large plot for this metric.</summary>
    public event EventHandler? Activated;

    public MiniTrendChart()
    {
        Width = 340;
        Height = 112;
        Margin = new Thickness(0, 0, 14, 10);
        SnapsToDevicePixels = true;
        Cursor = Cursors.Hand;
        Loaded += (_, _) => Theme.Changed += InvalidateVisual;
        Unloaded += (_, _) => Theme.Changed -= InvalidateVisual;
    }

    /// <summary>The readings (sorted by time) and the period the chart spans. Readings outside it are not
    /// expected; an empty period is widened to the readings.</summary>
    public void SetData(IReadOnlyList<TrendPoint> points, DateTime from, DateTime to)
    {
        _points = points;
        if (points.Count > 0)
        {
            if (from > points[0].At) from = points[0].At;
            if (to < points[^1].At) to = points[^1].At;
        }
        if (to <= from) to = from.AddMinutes(1);
        _from = from;
        _to = to;
        (_min, _max) = TrendSeries.Range(points);
        _runs = TrendSeries.Split(points, TrendSeries.GapThreshold(points, to - from));
        _hover = -1;
        InvalidateVisual();
    }

    public IReadOnlyList<TrendPoint> Points => _points;

    /// <summary>Index of the reading under the pointer, or -1.</summary>
    public int HoverIndex => _hover;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_points.Count == 0) return;
        var plot = PlotArea();
        double x = Math.Clamp(e.GetPosition(this).X, plot.Left, plot.Right);
        var at = _from + TimeSpan.FromSeconds((x - plot.Left) / Math.Max(1, plot.Width) * (_to - _from).TotalSeconds);
        int index = TrendSeries.Nearest(_points, at);
        if (index == _hover) return;
        _hover = index;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Activated?.Invoke(this, EventArgs.Empty);
    }

    private double _gutter;   // width of the value labels on the left, set while drawing

    private Rect PlotArea() => new(
        _gutter, HeaderHeight,
        Math.Max(10, ActualWidth - _gutter - PlotPadding),
        Math.Max(10, ActualHeight - HeaderHeight - FooterHeight));

    private FormattedText Text(string text, double size, Brush brush, bool bold = false) => new(
        text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
        size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        // The whole area takes the mouse, not only the line
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        var ink = Theme.Brush(Theme.Text);
        var muted = Theme.Brush(Theme.TextMuted);
        var faint = Theme.Brush(Theme.TextFaint);
        var hairline = new Pen(Theme.Brush(Theme.Border), 1);
        hairline.Freeze();
        // The line wears the first series colour of the large plot, picked for the ground it lies on
        var accent = new SolidColorBrush(DataColors.ChartSeriesOn(Theme.Color(Theme.Bg), 0));
        accent.Freeze();
        var line = new Pen(accent, 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        line.Freeze();
        var surface = Theme.Brush(Theme.Bg);

        // Value labels on the left decide how wide the gutter is
        var maxText = Text(Format(_max), 10, faint);
        var minText = Text(Format(_min), 10, faint);
        _gutter = Math.Ceiling(Math.Max(maxText.Width, minText.Width)) + 6;
        var plot = PlotArea();

        // Top line: title on the left; on the right the newest reading, or the one under the pointer
        bool hovering = _hover >= 0 && _hover < _points.Count;
        string readout = _points.Count == 0 ? "–"
            : hovering ? $"{Format(_points[_hover].Value)}  ·  {_points[_hover].At:dd.MM. HH:mm}"
            : Format(_points[^1].Value);
        var readoutText = Text(readout, 12, ink, bold: true);
        var title = Text(Title, 11, muted);
        title.MaxTextWidth = Math.Max(20, ActualWidth - readoutText.Width - 10);
        title.MaxLineCount = 1;
        title.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(title, new Point(0, 2));
        dc.DrawText(readoutText, new Point(ActualWidth - readoutText.Width - PlotPadding, 1));

        // Frame: a hairline at the highest and at the lowest value, each with its label
        double top = plot.Top + PlotPadding, bottom = plot.Bottom - PlotPadding;
        dc.DrawLine(hairline, new Point(plot.Left, Math.Round(top) + 0.5), new Point(plot.Right, Math.Round(top) + 0.5));
        dc.DrawLine(hairline, new Point(plot.Left, Math.Round(bottom) + 0.5), new Point(plot.Right, Math.Round(bottom) + 0.5));
        dc.DrawText(maxText, new Point(_gutter - 6 - maxText.Width, top - maxText.Height / 2));
        dc.DrawText(minText, new Point(_gutter - 6 - minText.Width, bottom - minText.Height / 2));

        // First and last moment of the period
        bool days = (_to - _from).TotalHours > 36;
        var fromText = Text(_from.ToString(days ? "dd.MM." : "dd.MM. HH:mm"), 10, faint);
        var toText = Text(_to.ToString(days ? "dd.MM." : "dd.MM. HH:mm"), 10, faint);
        dc.DrawText(fromText, new Point(plot.Left, plot.Bottom + 1));
        dc.DrawText(toText, new Point(plot.Right - toText.Width, plot.Bottom + 1));

        if (_points.Count == 0) return;

        double span = (_to - _from).TotalSeconds;
        double range = _max - _min;
        Point At(TrendPoint p) => new(
            plot.Left + (p.At - _from).TotalSeconds / span * plot.Width,
            bottom - (p.Value - _min) / range * (bottom - top));

        int columns = Math.Max(1, (int)plot.Width);
        bool sparse = TrendSeries.IsSparse(_points.Count, columns);
        foreach (var run in _runs)
        {
            var thin = TrendSeries.Thin(run, _from, _to, columns);
            // Few readings: a dot on each. A reading with silence on both sides is a dot and nothing else.
            if (sparse || thin.Count == 1)
                foreach (var p in thin) dc.DrawEllipse(accent, null, At(p), 2.2, 2.2);
            if (thin.Count == 1) continue;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(At(thin[0]), false, false);
                for (int i = 1; i < thin.Count; i++) g.LineTo(At(thin[i]), true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, line, geometry);
        }

        // Marker on the newest reading, or on the one under the pointer with a line down to the time axis
        var marked = hovering ? _points[_hover] : _points[^1];
        var spot = At(marked);
        if (hovering)
            dc.DrawLine(hairline, new Point(Math.Round(spot.X) + 0.5, plot.Top), new Point(Math.Round(spot.X) + 0.5, plot.Bottom));
        dc.DrawEllipse(surface, null, spot, 5.5, 5.5);
        dc.DrawEllipse(accent, null, spot, 4, 4);
    }
}
