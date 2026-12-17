namespace MeshhessenClient.Controls;

/// <summary>
/// Outlines of areas, without WPF: the closed edges of the part of a grid that lies above (or below) a
/// level, and the rounded area around a set of points. The map draws its surfaces with them: the area a
/// failure cuts off, the areas that hang on single nodes, the edges of the computed coverage.
/// </summary>
public static class RegionOutline
{
    /// <summary>
    /// Closed outlines of the part of a grid that is inside: value at or above <paramref name="level"/>,
    /// or at or below it with <paramref name="below"/>. Value (i, j) sits at the point (i, j); the edge
    /// runs between the grid points, placed by the two values next to it, so it is smooth where the grid
    /// is. Everything outside the grid counts as outside: every outline closes. Holes come as outlines of
    /// their own (fill with the even-odd rule). Values that are not numbers count as far outside.
    /// </summary>
    public static List<(double X, double Y)[]> Trace(float[] field, int w, int h, float level, bool below = false, float cap = 0)
    {
        var loops = new List<(double X, double Y)[]>();
        if (w < 1 || h < 1 || field.Length < w * h) return loops;
        if (cap <= 0) cap = Math.Max(Math.Abs(level), 1e-3f);
        // one ring of "outside" around the grid; g >= 0 means inside
        int W = w + 2, H = h + 2;
        var g = new float[W * H];
        Array.Fill(g, -cap);
        bool any = false;
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                float v = field[j * w + i];
                float d = float.IsNaN(v) || float.IsInfinity(v) ? -cap : below ? level - v : v - level;
                if (d < -cap) d = -cap;
                if (d >= 0) any = true;
                g[(j + 1) * W + i + 1] = d;
            }
        if (!any) return loops;

        // A point of the outline lies on a grid edge. Horizontal edge right of (i, j): 2·index; vertical
        // edge below (i, j): 2·index + 1. Each such point joins exactly two pieces of outline.
        var next = new Dictionary<int, (int A, int B)>();
        void Join(int a, int b)
        {
            next[a] = next.TryGetValue(a, out var na) ? (na.A, b) : (b, -1);
            next[b] = next.TryGetValue(b, out var nb) ? (nb.A, a) : (a, -1);
        }
        for (int j = 0; j < H - 1; j++)
            for (int i = 0; i < W - 1; i++)
            {
                int tl = j * W + i, tr = tl + 1, bl = tl + W, br = bl + 1;
                int kind = (g[tl] >= 0 ? 8 : 0) | (g[tr] >= 0 ? 4 : 0) | (g[br] >= 0 ? 2 : 0) | (g[bl] >= 0 ? 1 : 0);
                if (kind == 0 || kind == 15) continue;
                int top = tl * 2, left = tl * 2 + 1, right = tr * 2 + 1, bottom = bl * 2;
                switch (kind)
                {
                    case 1: case 14: Join(left, bottom); break;
                    case 2: case 13: Join(bottom, right); break;
                    case 3: case 12: Join(left, right); break;
                    case 4: case 11: Join(top, right); break;
                    case 6: case 9:  Join(top, bottom); break;
                    case 7: case 8:  Join(top, left); break;
                    default:
                        // two opposite corners inside: joined through the middle, or two separate tips
                        bool middle = g[tl] + g[tr] + g[bl] + g[br] >= 0;
                        if (kind == 5 == middle) { Join(top, left); Join(bottom, right); }
                        else { Join(top, right); Join(left, bottom); }
                        break;
                }
            }

        (double X, double Y) At(int edge)
        {
            int index = edge >> 1, i = index % W, j = index / W;
            float a = g[index], b = (edge & 1) == 0 ? g[index + 1] : g[index + W];
            double t = a == b ? 0.5 : a / (double)(a - b);
            return (edge & 1) == 0 ? (i + t - 1, j - 1) : (i - 1, j + t - 1);
        }
        var seen = new HashSet<int>();
        foreach (int start in next.Keys)
        {
            if (!seen.Add(start)) continue;
            var loop = new List<(double, double)> { At(start) };
            int prev = start, cur = next[start].A;
            while (cur >= 0 && cur != start && seen.Add(cur))
            {
                loop.Add(At(cur));
                var (a, b) = next[cur];
                int to = a == prev ? b : a;
                prev = cur; cur = to;
            }
            if (loop.Count >= 3) loops.Add(loop.ToArray());
        }
        return loops;
    }

    /// <summary>How far, in radii, a point's pull reaches: points up to about 3.6 radii apart grow together.</summary>
    public const double Reach = 3.0;

    /// <summary>
    /// The rounded area around a set of points: a single point gives a disc of the given radius, points
    /// close to each other grow together into one area with one edge, points far apart stay discs of their
    /// own. Only what lies in or near the bounds is worked out; an area cut by them closes outside.
    /// </summary>
    public static List<(double X, double Y)[]> Blobs(IReadOnlyCollection<(double X, double Y)> points, double radius,
        double minX, double minY, double maxX, double maxY)
    {
        var loops = new List<(double X, double Y)[]>();
        if (points.Count == 0 || radius <= 0 || maxX <= minX || maxY <= minY) return loops;
        double reach = radius * Reach;
        var near = points.Where(p => p.X > minX - reach && p.X < maxX + reach && p.Y > minY - reach && p.Y < maxY + reach).ToList();
        if (near.Count == 0) return loops;
        double cell = Math.Clamp(radius / 4, 3, 12);
        double x0 = Math.Max(minX - reach, near.Min(p => p.X) - reach) - cell, y0 = Math.Max(minY - reach, near.Min(p => p.Y) - reach) - cell;
        double x1 = Math.Min(maxX + reach, near.Max(p => p.X) + reach) + cell, y1 = Math.Min(maxY + reach, near.Max(p => p.Y) + reach) + cell;
        int w = (int)Math.Ceiling((x1 - x0) / cell) + 1, h = (int)Math.Ceiling((y1 - y0) / cell) + 1;
        if (w < 2 || h < 2 || (long)w * h > 600_000) return loops;

        var field = new float[w * h];
        int span = (int)Math.Ceiling(reach / cell);
        foreach (var p in near)
        {
            int ci = (int)Math.Round((p.X - x0) / cell), cj = (int)Math.Round((p.Y - y0) / cell);
            for (int j = Math.Max(0, cj - span); j <= Math.Min(h - 1, cj + span); j++)
                for (int i = Math.Max(0, ci - span); i <= Math.Min(w - 1, ci + span); i++)
                {
                    double dx = x0 + i * cell - p.X, dy = y0 + j * cell - p.Y;
                    double q = (dx * dx + dy * dy) / (reach * reach);
                    if (q < 1) field[j * w + i] += (float)((1 - q) * (1 - q));
                }
        }
        // the level a lone point reaches at exactly one radius
        double one = 1 - 1 / (Reach * Reach);
        foreach (var loop in Trace(field, w, h, (float)(one * one)))
            loops.Add(loop.Select(p => (x0 + p.X * cell, y0 + p.Y * cell)).ToArray());
        return loops;
    }

    /// <summary>Area enclosed by an outline (positive whatever its direction).</summary>
    public static double Area((double X, double Y)[] loop)
    {
        double sum = 0;
        for (int i = 0; i < loop.Length; i++)
        {
            var a = loop[i]; var b = loop[(i + 1) % loop.Length];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }
}
