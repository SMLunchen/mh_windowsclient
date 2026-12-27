using System.Windows;
using System.Windows.Controls;

namespace MeshhessenClient.Controls;

/// <summary>
/// A bar with a left and a right part. While everything fits on one row the last child sits at the right
/// edge and the others at the left, like a two-column grid. When it does not fit, every child gets a row
/// of its own, so nothing is cut off: a grid would clip the left part, which in the main window ends with
/// the connect button.
/// </summary>
public sealed class SplitWrapPanel : Panel
{
    private bool _oneRow = true;

    /// <summary>Space between the rows when the children are stacked.</summary>
    public double RowGap { get; set; } = 6;

    /// <summary>Do the children fit side by side? Kept apart from the layout so it can be tested.</summary>
    public static bool FitsOnOneRow(IEnumerable<double> widths, double available) =>
        double.IsInfinity(available) || widths.Sum() <= available + 0.5;

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));

        _oneRow = FitsOnOneRow(visible.Select(c => c.DesiredSize.Width), availableSize.Width);
        if (_oneRow)
            return new Size(visible.Sum(c => c.DesiredSize.Width), visible.Count == 0 ? 0 : visible.Max(c => c.DesiredSize.Height));

        foreach (var child in visible) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        double height = visible.Sum(c => c.DesiredSize.Height) + RowGap * Math.Max(0, visible.Count - 1);
        return new Size(Math.Min(availableSize.Width, visible.Max(c => c.DesiredSize.Width)), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
        if (_oneRow)
        {
            double x = 0;
            for (int i = 0; i < visible.Count; i++)
            {
                var child = visible[i];
                bool last = i == visible.Count - 1 && visible.Count > 1;
                double left = last ? Math.Max(x, finalSize.Width - child.DesiredSize.Width) : x;
                child.Arrange(new Rect(left, 0, child.DesiredSize.Width, finalSize.Height));
                x = left + child.DesiredSize.Width;
            }
        }
        else
        {
            double y = 0;
            foreach (var child in visible)
            {
                child.Arrange(new Rect(0, y, Math.Min(finalSize.Width, child.DesiredSize.Width), child.DesiredSize.Height));
                y += child.DesiredSize.Height + RowGap;
            }
        }
        return finalSize;
    }
}
