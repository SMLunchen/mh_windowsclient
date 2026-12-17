namespace MeshhessenClient.Services;

/// <summary>
/// Trend estimation for the signal LEDs (weather, long-term SNR, neighbour).
///
/// LoRa SNR readings of one link scatter by several dB from packet to packet, and a node often sends
/// two or three packets within seconds (node info, position, telemetry). An ordinary least-squares line
/// through such raw points turns a 2 dB difference inside one burst into a slope of dozens of dB per hour.
/// So the series is first reduced to one median per time bucket, the slope is the Theil–Sen estimator
/// (median of all pairwise slopes, insensitive to single outliers), and a trend only counts when the
/// data covers a real part of the window.
/// </summary>
public static class SignalTrendMath
{
    /// <summary>One median per time bucket, placed at the mean time of the bucket's readings.</summary>
    public static List<(long ts, float val)> BucketMedians(IEnumerable<(long ts, float val)> points, long bucketSeconds)
    {
        if (bucketSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(bucketSeconds));
        var result = new List<(long ts, float val)>();
        foreach (var group in points.GroupBy(p => Math.DivRem(p.ts, bucketSeconds, out _)).OrderBy(g => g.Key))
        {
            var values = group.Select(p => p.val).OrderBy(v => v).ToArray();
            int mid = values.Length / 2;
            float median = values.Length % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2f;
            result.Add(((long)group.Average(p => (double)p.ts), median));
        }
        return result;
    }

    /// <summary>Theil–Sen slope in units per hour: the median of the slopes between all pairs of points.
    /// 0 with fewer than two points at different times.</summary>
    public static float TheilSenSlopePerHour(IReadOnlyList<(long ts, float val)> points)
    {
        var slopes = new List<double>(points.Count * (points.Count - 1) / 2);
        for (int i = 0; i < points.Count; i++)
            for (int j = i + 1; j < points.Count; j++)
            {
                long dt = points[j].ts - points[i].ts;
                if (dt == 0) continue;
                slopes.Add((points[j].val - points[i].val) / (double)dt);
            }
        if (slopes.Count == 0) return 0f;
        slopes.Sort();
        int mid = slopes.Count / 2;
        double median = slopes.Count % 2 == 1 ? slopes[mid] : (slopes[mid - 1] + slopes[mid]) / 2.0;
        return (float)(median * 3600.0);
    }

    /// <summary>Seconds between the first and the last reading.</summary>
    public static long Span(IReadOnlyList<(long ts, float val)> points) =>
        points.Count < 2 ? 0 : points.Max(p => p.ts) - points.Min(p => p.ts);

    /// <summary>
    /// Slope of a window in units per hour, or null when the data does not carry a trend: fewer than
    /// <paramref name="minPoints"/> readings, fewer than <paramref name="minBuckets"/> occupied buckets,
    /// or all readings within less than <paramref name="minSpanSeconds"/>.
    /// </summary>
    public static float? WindowSlopePerHour(IReadOnlyList<(long ts, float val)> points,
        long bucketSeconds, int minPoints, int minBuckets, long minSpanSeconds)
    {
        if (points.Count < minPoints) return null;
        if (Span(points) < minSpanSeconds) return null;
        var buckets = BucketMedians(points, bucketSeconds);
        if (buckets.Count < minBuckets) return null;
        return TheilSenSlopePerHour(buckets);
    }

    // Short window (hours): half-hour medians, at least five readings in three buckets, spread over a
    // quarter of the window (one hour at least).
    public const long ShortBucketSeconds = 1800;
    public const int  ShortMinPoints     = 5;
    public const int  ShortMinBuckets    = 3;
    public static long ShortMinSpanSeconds(int windowHours) => Math.Max(3600L, windowHours * 3600L / 4);

    // Long window (days): six-hour medians, at least eight readings in four buckets, spread over a
    // third of the window (one day at least).
    public const long LongBucketSeconds = 6 * 3600;
    public const int  LongMinPoints     = 8;
    public const int  LongMinBuckets    = 4;
    public static long LongMinSpanSeconds(int windowDays) => Math.Max(86400L, windowDays * 86400L / 3);

    /// <summary>Short-term slope in dB per hour, null without enough recent data.</summary>
    public static float? ShortSlope(IReadOnlyList<(long ts, float val)> recentPoints, int windowHours) =>
        WindowSlopePerHour(recentPoints, ShortBucketSeconds, ShortMinPoints, ShortMinBuckets, ShortMinSpanSeconds(windowHours));

    /// <summary>Long-term slope in dB per day, null without enough data.</summary>
    public static float? LongSlopePerDay(IReadOnlyList<(long ts, float val)> points, int windowDays)
    {
        var perHour = WindowSlopePerHour(points, LongBucketSeconds, LongMinPoints, LongMinBuckets, LongMinSpanSeconds(windowDays));
        return perHour * 24f;
    }

    /// <summary>Two hop lists describe the same route. An unknown hop (0xFFFFFFFF, a relay that did not
    /// enter itself) matches any node: it is missing knowledge, not a different path.</summary>
    public static bool SameRoute(IReadOnlyList<uint> a, IReadOnlyList<uint> b)
    {
        const uint unknown = 0xFFFFFFFF;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i] != b[i] && a[i] != unknown && b[i] != unknown) return false;
        return true;
    }
}
