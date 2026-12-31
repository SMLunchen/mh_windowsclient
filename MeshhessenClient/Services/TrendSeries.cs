namespace MeshhessenClient.Services;

/// <summary>One reading of a small trend chart.</summary>
public readonly record struct TrendPoint(DateTime At, double Value);

/// <summary>
/// The arithmetic behind the small trend charts of the telemetry window (<see cref="Controls.MiniTrendChart"/>),
/// kept apart from the drawing so it can be tested: where a line has to break because the node was silent,
/// how thousands of readings are thinned to the width of the chart without losing their peaks, and which
/// reading the mouse points at.
/// </summary>
public static class TrendSeries
{
    /// <summary>The shortest silence that counts as a gap, however regular the readings are.</summary>
    public static readonly TimeSpan MinGap = TimeSpan.FromMinutes(45);

    /// <summary>Part of the chart's period a silence has to last before it shows as a break, whatever the
    /// rhythm of the readings: an eighth, about a day in a week. Mesh telemetry arrives irregularly, and a
    /// chart cut at every missed packet is a row of dots.</summary>
    public const double GapShareOfPeriod = 0.125;

    /// <summary>Silence after which the line is broken instead of drawn across: four times the usual distance
    /// between two readings, at least <see cref="MinGap"/> and at least <see cref="GapShareOfPeriod"/> of
    /// the period shown. A line across a longer gap would claim values nobody measured.</summary>
    public static TimeSpan GapThreshold(IReadOnlyList<TrendPoint> points, TimeSpan period)
    {
        if (points.Count < 3) return TimeSpan.MaxValue;
        var steps = new List<double>(points.Count - 1);
        for (int i = 1; i < points.Count; i++)
            steps.Add((points[i].At - points[i - 1].At).TotalSeconds);
        steps.Sort();
        double median = steps[steps.Count / 2];
        return TimeSpan.FromSeconds(Math.Max(Math.Max(MinGap.TotalSeconds, median * 4), period.TotalSeconds * GapShareOfPeriod));
    }

    /// <summary>Few enough readings for the width that each one gets a dot of its own on the line: the
    /// reader sees where something was measured and where the line only connects.</summary>
    public static bool IsSparse(int readings, int columns) => readings * 8 <= columns;

    /// <summary>Cuts a series (sorted by time) into the runs that are drawn as one line each.</summary>
    public static List<List<TrendPoint>> Split(IReadOnlyList<TrendPoint> points, TimeSpan gap)
    {
        var runs = new List<List<TrendPoint>>();
        List<TrendPoint>? run = null;
        for (int i = 0; i < points.Count; i++)
        {
            if (run == null || points[i].At - points[i - 1].At > gap)
            {
                run = new List<TrendPoint>();
                runs.Add(run);
            }
            run.Add(points[i]);
        }
        return runs;
    }

    /// <summary>Thins one run to at most four readings per pixel column between <paramref name="from"/> and
    /// <paramref name="to"/>: the first, the lowest, the highest and the last of each column, in the order
    /// they were measured. A peak that lasted one reading stays visible.</summary>
    public static List<TrendPoint> Thin(IReadOnlyList<TrendPoint> run, DateTime from, DateTime to, int columns)
    {
        if (columns < 1 || run.Count <= columns * 2) return run.ToList();
        double span = Math.Max(1, (to - from).TotalSeconds);
        var result = new List<TrendPoint>(columns * 4);
        int start = 0;
        while (start < run.Count)
        {
            int column = Column(run[start].At);
            int end = start;
            int lo = start, hi = start;
            while (end + 1 < run.Count && Column(run[end + 1].At) == column)
            {
                end++;
                if (run[end].Value < run[lo].Value) lo = end;
                if (run[end].Value > run[hi].Value) hi = end;
            }
            foreach (int i in new SortedSet<int> { start, lo, hi, end })
                result.Add(run[i]);
            start = end + 1;
        }
        return result;

        int Column(DateTime at) =>
            (int)Math.Clamp(Math.Floor((at - from).TotalSeconds / span * columns), 0, columns - 1);
    }

    /// <summary>Lowest and highest value. A flat series gets a little room above and below, so its line
    /// does not lie on the frame.</summary>
    public static (double Min, double Max) Range(IReadOnlyList<TrendPoint> points)
    {
        if (points.Count == 0) return (0, 1);
        double min = double.MaxValue, max = double.MinValue;
        foreach (var p in points)
        {
            if (p.Value < min) min = p.Value;
            if (p.Value > max) max = p.Value;
        }
        if (max - min < 1e-9)
        {
            double room = Math.Max(Math.Abs(min) * 0.05, 0.5);
            return (min - room, max + room);
        }
        return (min, max);
    }

    /// <summary>Index of the reading closest in time to <paramref name="at"/>, or -1 for an empty series.</summary>
    public static int Nearest(IReadOnlyList<TrendPoint> points, DateTime at)
    {
        if (points.Count == 0) return -1;
        int lo = 0, hi = points.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (points[mid].At < at) lo = mid + 1; else hi = mid;
        }
        if (lo > 0 && (at - points[lo - 1].At).Duration() <= (points[lo].At - at).Duration()) return lo - 1;
        return lo;
    }
}
