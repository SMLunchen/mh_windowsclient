using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BruTile;
using MeshhessenClient.Models;
using MeshhessenClient.Services.Observatory;

namespace MeshhessenClient.Controls;

/// <summary>
/// The map of the Mesh Observatory: the observed graph drawn over the configured raster map. Drawn by
/// hand in <see cref="OnRender"/> (a few hundred nodes and links), so it needs no WebView and works with
/// the offline map. Only nodes with a known position are drawn: a node without one has no place on a
/// map, and setting it next to a partner looked like a site (the window lists those nodes instead).
/// Wheel zooms, dragging pans, a click selects a node, Ctrl+click adds one to the selection.
/// On top of the graph it can show: the computed coverage of sites, the area a failure would cut off,
/// the areas that hang on single nodes, and a planned node with its computed links.
/// </summary>
public sealed class ObservatoryMapView : FrameworkElement
{
    private readonly MapViewport _vp = new();
    private MeshGraph? _graph;
    private GraphSummary? _summary;
    private readonly Dictionary<uint, Point> _screen = new();
    private readonly Dictionary<uint, CriticalNode> _critical = new();
    private IReadOnlyList<DependencyArea> _areas = Array.Empty<DependencyArea>();
    private readonly Dictionary<(int Z, int X, int Y), BitmapSource?> _tiles = new();
    private readonly HashSet<(int, int, int)> _pending = new();
    private Func<ITileSource?>? _tileSource;
    private bool _fitted;
    private Point? _dragFrom;
    private bool _dragged;
    private uint _hover;
    private readonly HashSet<uint> _selected = new();
    private readonly HashSet<uint> _failed = new();
    private readonly Dictionary<uint, NodeLoad> _loads = new();
    private bool _quietLinks, _showSpof;

    public bool IsDark { get; set; } = true;
    /// <summary>The node selected last (0 = none). With Ctrl+click several nodes can be selected.</summary>
    public uint SelectedNode { get; private set; }
    public IReadOnlyCollection<uint> SelectedNodes => _selected;
    public HashSet<uint> Highlighted { get; } = new();
    /// <summary>Failure simulation: the nodes taken out of service and the nodes that lose their path.</summary>
    public uint FailedNode => _failed.Count > 0 ? _failed.First() : 0;
    public IReadOnlyCollection<uint> FailedNodes => _failed;
    public HashSet<uint> Lost { get; } = new();
    /// <summary>Failure simulation: nodes that keep a path, but only beyond the hop limit.</summary>
    public HashSet<uint> OutOfReach { get; } = new();

    /// <summary>A node was clicked (0 = the bare map). The flag says that Ctrl was held: add to the selection.</summary>
    public event Action<uint, bool>? NodeClicked;
    /// <summary>A click on the bare map while <see cref="PlacingEnabled"/> is set (planning a node, setting a site).</summary>
    public event Action<double, double>? MapClicked;
    public bool PlacingEnabled { get; set; }

    /// <summary>Links that do not touch a selected node are drawn very faint, so a surface underneath stays readable.</summary>
    public bool QuietLinks { get => _quietLinks; set { _quietLinks = value; InvalidateVisual(); } }
    /// <summary>Single points of failure: the area that hangs on each critical node, with the number of nodes.</summary>
    public bool ShowSpof { get => _showSpof; set { _showSpof = value; InvalidateVisual(); } }
    /// <summary>The rings around critical nodes. Off where another surface is the subject.</summary>
    public bool ShowCriticalRings { get => _rings; set { _rings = value; InvalidateVisual(); } }
    private bool _rings = true;

    private CoverageRaster? _coverage;
    private BitmapSource? _coverageImage;
    private List<(double X, double Y)[]> _coveragePlausible = new(), _coveragePossible = new();
    private PlannedNode? _plan;
    private IReadOnlyList<PredictedLink> _planLinks = Array.Empty<PredictedLink>();
    /// <summary>How a new site of a proposed chain is labelled; {0} is its number.</summary>
    public string NewSiteFormat { get; set; } = "+{0}";
    private IReadOnlyList<RouteProposal> _routes = Array.Empty<RouteProposal>();
    private int _routeSelected;

    public ObservatoryMapView()
    {
        ClipToBounds = true;
        Focusable = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);     // the coverage surface is a coarse grid: smooth it
    }

    public void SetTileSource(Func<ITileSource?>? source) => _tileSource = source;

    public void SetGraph(MeshGraph graph, GraphSummary summary)
    {
        _graph = graph;
        _summary = summary;
        _critical.Clear();
        foreach (var c in summary.Critical) _critical[c.Id] = c;
        _areas = GraphAnalysis.DependencyAreas(graph, summary);
        _selected.RemoveWhere(id => !graph.Nodes.ContainsKey(id));
        if (!_selected.Contains(SelectedNode)) SelectedNode = _selected.FirstOrDefault();
        if (!_fitted && ActualWidth > 50) FitToGraph();
        InvalidateVisual();
    }

    /// <summary>Selects one node (0 = nothing) and drops any other selection.</summary>
    public void Select(uint nodeId, bool center = false)
    {
        _selected.Clear();
        if (nodeId != 0) _selected.Add(nodeId);
        SelectedNode = nodeId;
        if (center && _graph != null && _graph.Nodes.TryGetValue(nodeId, out var n) && n.HasPosition)
            _vp.SetCenter(n.Lat!.Value, n.Lon!.Value);
        InvalidateVisual();
        if (center) QueueTiles();
    }

    /// <summary>Adds a node to the selection, or takes it out again.</summary>
    public void ToggleSelect(uint nodeId)
    {
        if (nodeId == 0) return;
        if (!_selected.Remove(nodeId)) { _selected.Add(nodeId); SelectedNode = nodeId; }
        else if (SelectedNode == nodeId) SelectedNode = _selected.FirstOrDefault();
        InvalidateVisual();
    }

    public void Highlight(IEnumerable<uint> nodes)
    {
        Highlighted.Clear();
        foreach (uint id in nodes) Highlighted.Add(id);
        InvalidateVisual();
    }

    public void ShowFailure(uint failed, IEnumerable<uint> lost) => ShowFailure(failed == 0 ? Array.Empty<uint>() : new[] { failed }, lost);

    public void ShowFailure(IEnumerable<uint> failed, IEnumerable<uint> lost, IEnumerable<uint>? outOfReach = null)
    {
        _failed.Clear();
        foreach (uint id in failed) _failed.Add(id);
        Lost.Clear();
        foreach (uint id in lost) Lost.Add(id);
        OutOfReach.Clear();
        if (outOfReach != null) foreach (uint id in outOfReach) OutOfReach.Add(id);
        InvalidateVisual();
    }

    /// <summary>The nodes that carry the mesh and the nodes in a router role (see <see cref="NodeLoad"/>).
    /// The layer of the critical infrastructure marks them.</summary>
    public void SetLoads(IEnumerable<NodeLoad> loads)
    {
        _loads.Clear();
        foreach (var l in loads.Where(l => l.LoadBearing || l.RouterRole)) _loads[l.Id] = l;
        InvalidateVisual();
    }

    /// <summary>Computed coverage of one or several sites, drawn under the links. Null removes it.</summary>
    public void SetCoverage(CoverageRaster? raster)
    {
        _coverage = raster;
        _coverageImage = null;
        _coveragePlausible = new(); _coveragePossible = new();
        if (raster is { Size: > 2 })
        {
            // Finer than the cells, and coloured by the score between them rather than by mixing the
            // colours of the cells: the two classes keep a clean edge, where the outlines run as well.
            int n = raster.Size, u = CoverageUpsample, m = (n - 1) * u + 1;
            var field = Smoothed(raster.Scores, n);
            var px = new byte[m * m * 4];
            for (int y = 0; y < m; y++)
            {
                int j = Math.Min(y / u, n - 2);
                float fy = (y - j * u) / (float)u;
                for (int x = 0; x < m; x++)
                {
                    int i = Math.Min(x / u, n - 2);
                    float fx = (x - i * u) / (float)u;
                    int k = j * n + i;
                    float s = (field[k] * (1 - fx) + field[k + 1] * fx) * (1 - fy) + (field[k + n] * (1 - fx) + field[k + n + 1] * fx) * fy;
                    var (r, g, b, full) = CoverageColor(s);
                    if (full == 0) continue;
                    int a = (int)(full * RimFade(raster, x / (double)u, y / (double)u));
                    int o = (y * m + x) * 4;
                    // premultiplied, so the smoothing does not leave dark fringes
                    px[o] = (byte)(b * a / 255); px[o + 1] = (byte)(g * a / 255); px[o + 2] = (byte)(r * a / 255); px[o + 3] = (byte)a;
                }
            }
            var bmp = BitmapSource.Create(m, m, 96, 96, PixelFormats.Pbgra32, null, px, m * 4);
            bmp.Freeze();
            _coverageImage = bmp;
            _coveragePlausible = EdgeLines(RegionOutline.Trace(field, n, n, (float)LinkPredictor.PlausibleScore, below: true, cap: CoverageCap - (float)LinkPredictor.PlausibleScore), raster);
            _coveragePossible = EdgeLines(RegionOutline.Trace(field, n, n, (float)LinkPredictor.PossibleScore, below: true, cap: CoverageCap - (float)LinkPredictor.PossibleScore), raster);
        }
        InvalidateVisual();
    }

    /// <summary>The scores as a surface that can be drawn: capped (an unreachable cell must not drag the
    /// edge next to it) and lightly smoothed, so single cells do not speckle the picture.</summary>
    public static float[] Smoothed(float[] scores, int n)
    {
        var capped = new float[n * n];
        for (int i = 0; i < capped.Length; i++)
        {
            float v = scores[i];
            capped[i] = float.IsNaN(v) || float.IsInfinity(v) || v > CoverageCap ? CoverageCap : v;
        }
        var rows = new float[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                rows[j * n + i] = (capped[j * n + Math.Max(i - 1, 0)] + 2 * capped[j * n + i] + capped[j * n + Math.Min(i + 1, n - 1)]) / 4;
        var result = new float[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                result[j * n + i] = (rows[Math.Max(j - 1, 0) * n + i] + 2 * rows[j * n + i] + rows[Math.Min(j + 1, n - 1) * n + i]) / 4;
        return result;
    }

    /// <summary>Share of the computed radius over which the surface fades out. Where the computation
    /// ends is not where the signal ends: no hard edge there.</summary>
    public const double RimShare = 0.14;

    /// <summary>1 well inside the computed area, falling to 0 at its rim.</summary>
    public static double RimFade(CoverageRaster r, double gx, double gy)
    {
        if (r.RadiusCells <= 0 || r.SiteCells.Count == 0) return 1;
        double best = double.MaxValue;
        foreach (var s in r.SiteCells)
        {
            double dx = gx - s.X, dy = gy - s.Y;
            best = Math.Min(best, dx * dx + dy * dy);
        }
        return Math.Clamp((r.RadiusCells - Math.Sqrt(best)) / (r.RadiusCells * RimShare), 0, 1);
    }

    /// <summary>Outlines as lines to draw: specks are dropped, and an outline is opened where it would
    /// only trace the rim of the computed area.</summary>
    public static List<(double X, double Y)[]> EdgeLines(List<(double X, double Y)[]> loops, CoverageRaster r)
    {
        var lines = new List<(double X, double Y)[]>();
        foreach (var loop in loops)
        {
            if (RegionOutline.Area(loop) < 6) continue;
            var keep = loop.Select(p => RimFade(r, p.X, p.Y) > 0.25).ToArray();
            int gap = Array.FindIndex(keep, k => !k);
            if (gap < 0) { lines.Add(loop.Append(loop[0]).ToArray()); continue; }        // untouched: closed, back to its start
            var run = new List<(double X, double Y)>();
            for (int k = 1; k <= loop.Length; k++)
            {
                int i = (gap + k) % loop.Length;
                if (keep[i]) { run.Add(loop[i]); continue; }
                if (run.Count >= 2) lines.Add(run.ToArray());
                run = new List<(double X, double Y)>();
            }
        }
        return lines;
    }

    public const int CoverageUpsample = 3;
    /// <summary>Scores beyond this count as this: an unreachable cell must not drag the edge next to it.</summary>
    public const float CoverageCap = (float)LinkPredictor.PossibleScore + 30;

    /// <summary>Shows the whole computed surface, together with the partners the selected nodes are observed with.</summary>
    public void FitToCoverage()
    {
        if (_coverage is not { Size: > 0 } c) return;
        int n = c.Size, i0 = n, i1 = -1, j0 = n, j1 = -1;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                if (c.Cells[j * n + i] != 0) { i0 = Math.Min(i0, i); i1 = Math.Max(i1, i); j0 = Math.Min(j0, j); j1 = Math.Max(j1, j); }
        if (i1 < 0) return;
        double cell = c.WorldSpan / n;
        var pts = new List<(double Lat, double Lon)>
        {
            MapViewport.Geo(c.WorldX0 + i0 * cell, c.WorldY0 + j0 * cell, CoverageRaster.Zoom),
            MapViewport.Geo(c.WorldX0 + (i1 + 1) * cell, c.WorldY0 + (j1 + 1) * cell, CoverageRaster.Zoom),
        };
        if (_graph != null)
            foreach (uint id in _selected)
            {
                if (!_graph.Nodes.TryGetValue(id, out var s) || !s.HasPosition) continue;
                foreach (uint pid in s.Partners)
                    if (_graph.Nodes.TryGetValue(pid, out var p) && p.HasPosition
                        && Services.TriangulationService.HaversineKm(s.Lat!.Value, s.Lon!.Value, p.Lat!.Value, p.Lon!.Value) <= 150)
                        pts.Add((p.Lat.Value, p.Lon.Value));
            }
        _vp.Resize(ActualWidth, ActualHeight);
        _vp.Fit(pts, 45);
        if (_vp.Zoom > 12) _vp.SetCenter(_vp.CenterLat, _vp.CenterLon, 12);
        InvalidateVisual();
        QueueTiles();
    }

    /// <summary>Colour of a coverage cell by its score: a strong green where a link is plausible, fading
    /// with the score; yellow where it is only possible, fading out towards "unlikely".</summary>
    public static (byte R, byte G, byte B, byte A) CoverageColor(float score)
    {
        if (float.IsInfinity(score) || float.IsNaN(score) || score > LinkPredictor.PossibleScore) return (0, 0, 0, 0);
        if (score <= LinkPredictor.PlausibleScore)
        {
            double t = Math.Clamp((LinkPredictor.PlausibleScore - score) / 25.0, 0, 1);
            return (0x20, 0xC9, 0x97, (byte)(120 + 90 * t));
        }
        double u = (LinkPredictor.PossibleScore - score) / (LinkPredictor.PossibleScore - LinkPredictor.PlausibleScore);
        return (0xFF, 0xC1, 0x07, (byte)(62 + 58 * u));
    }

    /// <summary>The planned node and its computed links. Null removes them.</summary>
    public void SetPlan(PlannedNode? plan, IReadOnlyList<PredictedLink>? links = null)
    {
        _plan = plan;
        _planLinks = links ?? Array.Empty<PredictedLink>();
        InvalidateVisual();
    }

    /// <summary>Proposed chains of nodes between two ends (see <see cref="LinkRoutePlanner"/>). The chosen
    /// one is drawn in full, the others as thin lines. Null removes them.</summary>
    public void SetRoutes(IReadOnlyList<RouteProposal>? routes, int selected = 0, bool fit = false)
    {
        _routes = routes ?? Array.Empty<RouteProposal>();
        _routeSelected = selected;
        if (fit && _routes.Count > 0)
        {
            _vp.Resize(ActualWidth, ActualHeight);
            _vp.Fit(_routes.SelectMany(r => r.Stops).Select(s => (s.Lat, s.Lon)).ToList(), 70);
            if (_vp.Zoom > 13) _vp.SetCenter(_vp.CenterLat, _vp.CenterLon, 13);
            QueueTiles();
        }
        InvalidateVisual();
    }

    public void FitToGraph()
    {
        if (_graph == null) return;
        // Fit to the nodes that take part in a link; a lone far-away node must not shrink everything.
        var pts = _graph.Nodes.Values.Where(n => n.HasPosition && (n.Partners.Count > 0 || n.IsOwn)).Select(n => (n.Lat!.Value, n.Lon!.Value)).ToList();
        if (pts.Count == 0) pts = _graph.Nodes.Values.Where(n => n.HasPosition).Select(n => (n.Lat!.Value, n.Lon!.Value)).ToList();
        if (pts.Count == 0) return;
        pts = WithoutFarOutliers(pts);
        _vp.Resize(ActualWidth, ActualHeight);
        _vp.Fit(pts, 50);
        _fitted = true;
        InvalidateVisual();
        QueueTiles();
    }

    /// <summary>Leaves out the few points that lie far from all the others: nodes in another country must
    /// not shrink the mesh to a dot. Looked at from each of the four sides: if, among the outermost tenth
    /// of the points, an empty stretch takes more than a third of the whole extent, everything beyond it
    /// goes (one node or a handful standing together). A region at the edge of the mesh stays.</summary>
    public static List<(double Lat, double Lon)> WithoutFarOutliers(List<(double Lat, double Lon)> pts)
    {
        var list = pts.ToList();
        for (int round = 0; round < 4 && list.Count > 8; round++)
        {
            int budget = Math.Max(1, list.Count / 10);
            (double share, Func<(double Lat, double Lon), bool> keep) best = (0, _ => true);
            void Side(Func<(double Lat, double Lon), double> value)
            {
                var v = list.Select(value).OrderBy(x => x).ToList();
                double span = v[^1] - v[0];
                if (span <= 0) return;
                for (int k = 1; k <= budget; k++)
                {
                    double low = (v[k] - v[k - 1]) / span, high = (v[^k] - v[^(k + 1)]) / span;
                    double cutLow = v[k], cutHigh = v[^(k + 1)];
                    if (low > best.share) best = (low, p => value(p) >= cutLow);
                    if (high > best.share) best = (high, p => value(p) <= cutHigh);
                }
            }
            Side(p => p.Lat);
            Side(p => p.Lon);
            if (best.share <= 1.0 / 3) break;
            list = list.Where(best.keep).ToList();
        }
        return list;
    }

    /// <summary>Shows the given nodes: centres and zooms on those that have a position.</summary>
    public void FitTo(IEnumerable<uint> nodes)
    {
        if (_graph == null) return;
        var pts = nodes.Where(id => _graph.Nodes.TryGetValue(id, out var n) && n.HasPosition)
                       .Select(id => (_graph.Nodes[id].Lat!.Value, _graph.Nodes[id].Lon!.Value)).ToList();
        if (pts.Count == 0) return;
        _vp.Resize(ActualWidth, ActualHeight);
        _vp.Fit(pts, 90);
        if (_vp.Zoom > 12) _vp.SetCenter(_vp.CenterLat, _vp.CenterLon, 12);
        InvalidateVisual();
        QueueTiles();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        _vp.Resize(ActualWidth, ActualHeight);
        if (!_fitted && _graph != null && ActualWidth > 50) FitToGraph();
        else QueueTiles();
    }

    // ── interaction ──

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        _vp.ZoomAt(p.X, p.Y, _vp.Zoom + (e.Delta > 0 ? 0.5 : -0.5));
        InvalidateVisual();
        QueueTiles();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragFrom = e.GetPosition(this);
        _dragged = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_dragFrom is Point from && e.LeftButton == MouseButtonState.Pressed)
        {
            if (!_dragged && (Math.Abs(p.X - from.X) + Math.Abs(p.Y - from.Y)) < 4) return;
            _dragged = true;
            _vp.Pan(p.X - from.X, p.Y - from.Y);
            _dragFrom = p;
            InvalidateVisual();
            return;
        }
        uint hit = HitTest(p);
        if (hit != _hover)
        {
            _hover = hit;
            ToolTip = hit != 0 && _graph != null && _graph.Nodes.TryGetValue(hit, out var n) ? n.Name : null;
        }
        Cursor = hit != 0 ? Cursors.Hand : PlacingEnabled ? Cursors.Cross : Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        bool wasDrag = _dragged;
        _dragFrom = null;
        _dragged = false;
        if (wasDrag) { QueueTiles(); return; }
        var at = e.GetPosition(this);
        uint hit = HitTest(at);
        if (hit == 0 && PlacingEnabled)
        {
            var (lat, lon) = _vp.ToGeo(at.X, at.Y);
            MapClicked?.Invoke(lat, lon);
            return;
        }
        NodeClicked?.Invoke(hit, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
    }

    /// <summary>
    /// The nodes that stand on exactly the same spot as <paramref name="id"/>, itself included, the one
    /// on top first. Reduced position precision puts every node of a grid cell onto the same coordinates;
    /// a click can only reach the one on top, so the window asks which of them is meant (issue #128).
    /// </summary>
    public IReadOnlyList<uint> StackAt(uint id)
    {
        if (id == 0) return Array.Empty<uint>();
        if (_graph == null || !_graph.Nodes.TryGetValue(id, out var n) || !n.HasPosition) return new[] { id };
        var place = NodeStacks.PlaceOf(n.Lat!.Value, n.Lon!.Value);
        return StackOrder(_graph.Nodes.Values.Where(o => o.HasPosition && NodeStacks.PlaceOf(o.Lat!.Value, o.Lon!.Value) == place));
    }

    /// <summary>Who is on top of a spot: a selected node, then a critical one, then the better connected.</summary>
    private List<uint> StackOrder(IEnumerable<GraphNode> stack)
        => stack.OrderByDescending(o => _selected.Contains(o.Id)).ThenByDescending(o => _critical.ContainsKey(o.Id))
                .ThenByDescending(o => o.Partners.Count).ThenBy(o => o.Id).Select(o => o.Id).ToList();

    private uint HitTest(Point p)
    {
        // Blurred positions put several nodes on exactly the same spot. The one the user sees is the one
        // drawn last: a critical node first, then the better connected one; only then the distance.
        if (_graph == null) return 0;
        uint best = 0; (int crit, int partners, double d) bestKey = (-1, -1, double.MaxValue);
        foreach (var (id, s) in _screen)
        {
            double d = (s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y);
            if (d > 13 * 13 || !_graph.Nodes.TryGetValue(id, out var n)) continue;
            var key = (_critical.ContainsKey(id) ? 1 : 0, n.Partners.Count, d);
            bool better = d < 5 * 5 && bestKey.d < 5 * 5
                ? key.Item1 > bestKey.crit || key.Item1 == bestKey.crit && key.Item2 > bestKey.partners     // both right under the pointer
                : d < bestKey.d;
            if (best == 0 || better) { best = id; bestKey = key; }
        }
        return best;
    }

    // ── tiles ──

    private void QueueTiles()
    {
        ITileSource? source = null;
        try { source = _tileSource?.Invoke(); } catch { /* no map: the graph is drawn on a plain ground */ }
        if (source == null || ActualWidth < 10) return;
        int z = _vp.TileZoom(3, 15);
        var (x0, x1, y0, y1) = _vp.TileRange(z);
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 80) return;
        if (_tiles.Count > 400) _tiles.Clear();
        int maxIdx = (1 << z) - 1;
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                var key = (z, x, y);
                if (_tiles.ContainsKey(key) || !_pending.Add(key)) continue;
                int fx = x, fy = y;
                Task.Run(async () =>
                {
                    BitmapSource? img = null;
                    try
                    {
                        // BruTile counts rows from the south; the providers turn that back into the OSM row.
                        var bytes = await source.GetTileAsync(new TileInfo { Index = new TileIndex(fx, maxIdx - fy, z) });
                        if (bytes is { Length: > 0 })
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.StreamSource = new MemoryStream(bytes);
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.EndInit();
                            bmp.Freeze();
                            img = bmp;
                        }
                    }
                    catch { /* a missing tile stays empty */ }
                    await Dispatcher.BeginInvoke(() =>
                    {
                        _pending.Remove(key);
                        _tiles[key] = img;
                        if (img != null) InvalidateVisual();
                    });
                });
            }
    }

    // ── drawing ──

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static readonly Color Accent = Hex("#20C997"), Red = Hex("#F04C4C"), Yellow = Hex("#FFC107");
    /// <summary>The colour of a node that carries the mesh.</summary>
    public static readonly Color Violet = Hex("#B197FC");

    /// <summary>Radius around a node that is painted as "affected" when it loses its path, in kilometres.</summary>
    public const double AffectedRadiusKm = 3.0;
    public const int MaxSpofRegions = 40;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var ground = IsDark ? Color.FromRgb(13, 17, 23) : Color.FromRgb(236, 239, 242);
        dc.DrawRectangle(new SolidColorBrush(ground), null, new Rect(0, 0, w, h));
        if (w < 10 || h < 10) return;

        DrawTiles(dc, w, h, ground);
        if (_graph == null) return;
        Layout();

        var fg = IsDark ? Color.FromRgb(230, 237, 243) : Color.FromRgb(31, 35, 40);
        var muted = IsDark ? Color.FromRgb(139, 148, 158) : Color.FromRgb(96, 105, 115);
        var labels = new List<(Point P, string Text, bool Strong, bool Left)>();
        double kmPerPx = 40075.0 * Math.Cos(_vp.CenterLat * Math.PI / 180.0) / (MapViewport.TileSize * Math.Pow(2, _vp.Zoom));
        double regionR = Math.Clamp(AffectedRadiusKm / kmPerPx, 16, 120);

        // surfaces first: computed coverage, areas hanging on single nodes, the area of a simulated failure
        bool failing = _failed.Count > 0;
        if (_coverage != null && _coverageImage != null && !failing)           // a simulated failure is the subject then
        {
            var (lat0, lon0) = MapViewport.Geo(_coverage.WorldX0, _coverage.WorldY0, CoverageRaster.Zoom);
            var (lat1, lon1) = MapViewport.Geo(_coverage.WorldX0 + _coverage.WorldSpan, _coverage.WorldY0 + _coverage.WorldSpan, CoverageRaster.Zoom);
            var (sx0, sy0) = _vp.ToScreen(lat0, lon0);
            var (sx1, sy1) = _vp.ToScreen(lat1, lon1);
            // value (i, j) of the raster sits in the middle of its cell
            int size = _coverage.Size;
            Point Cell(double gx, double gy) => new(sx0 + (gx + 0.5) / size * (sx1 - sx0), sy0 + (gy + 0.5) / size * (sy1 - sy0));
            double half = 0.5 / CoverageUpsample;
            dc.DrawImage(_coverageImage, new Rect(Cell(-half, -half), Cell(size - 1 + half, size - 1 + half)));
            // the two edges as lines: where "plausible" ends and where "possible" ends
            var casing = new Pen(new SolidColorBrush(Color.FromArgb(110, ground.R, ground.G, ground.B)), 3.4) { LineJoin = PenLineJoin.Round };
            foreach (var (loops, col, alpha, width) in new[] { (_coveragePossible, Yellow, (byte)190, 1.3), (_coveragePlausible, Accent, (byte)245, 1.9) })
            {
                var edge = ToLines(loops, p => Cell(p.X, p.Y));
                if (edge == null) continue;
                dc.DrawGeometry(null, casing, edge);
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(alpha, col.R, col.G, col.B)), width) { LineJoin = PenLineJoin.Round }, edge);
            }
        }
        // Areas that hang on single nodes: each node of the mesh in one area only. The node that nearly
        // everything hangs on (the observer's own way in) keeps ring and number, but gets no surface.
        var areasShown = _showSpof && !failing ? _areas.Where(a => !a.Access && a.Members.Count > 0).Take(MaxSpofRegions).ToList() : new List<DependencyArea>();
        var spofShown = _showSpof && !failing ? _areas.Select(a => a.Node).ToList() : new List<CriticalNode>();
        var spofMembers = areasShown.SelectMany(a => a.Members).ToHashSet();
        var bridges = areasShown.ToDictionary(a => a.Node.Id, a => a.Members.ToHashSet());
        foreach (var area in Enumerable.Reverse(areasShown))                          // the largest last
        {
            var col = area.Node.Confirmed ? Red : Yellow;
            var shape = Blob(area.Members, regionR * 0.85, w, h);
            if (shape == null) continue;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(225, col.R, col.G, col.B)), 1.6) { LineJoin = PenLineJoin.Round };
            if (!area.Node.Confirmed) pen.DashStyle = new DashStyle(new double[] { 3, 2 }, 0);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(area.Node.Confirmed ? (byte)74 : (byte)46, col.R, col.G, col.B)), pen, shape);
        }
        if (failing && OutOfReach.Count > 0)
        {
            // still on a path, but beyond the hop limit: a lighter, dashed surface
            var shape = Blob(OutOfReach, regionR * 0.85, w, h);
            if (shape != null)
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(40, Yellow.R, Yellow.G, Yellow.B)),
                    new Pen(new SolidColorBrush(Color.FromArgb(220, Yellow.R, Yellow.G, Yellow.B)), 1.6) { LineJoin = PenLineJoin.Round, DashStyle = new DashStyle(new double[] { 3, 2 }, 0) }, shape);
        }
        if (failing && Lost.Count > 0)
        {
            // the area a failure cuts off: one hatched surface with a firm edge
            var shape = Blob(Lost, regionR, w, h);
            if (shape != null)
            {
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(44, Red.R, Red.G, Red.B)), 9) { LineJoin = PenLineJoin.Round }, shape);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(64, Red.R, Red.G, Red.B)), null, shape);
                dc.DrawGeometry(Hatch(Red, 84), new Pen(new SolidColorBrush(Color.FromArgb(240, Red.R, Red.G, Red.B)), 2) { LineJoin = PenLineJoin.Round }, shape);
            }
        }

        // links
        bool anySelected = _selected.Count > 0;
        foreach (var e in _graph.Edges)
        {
            if (!_screen.TryGetValue(e.A, out var a) || !_screen.TryGetValue(e.B, out var b)) continue;
            if (!Visible(a, w, h) && !Visible(b, w, h)) continue;
            bool sel = _selected.Contains(e.A) || _selected.Contains(e.B);
            bool lost = failing && (_failed.Contains(e.A) || _failed.Contains(e.B) || Lost.Contains(e.A) || Lost.Contains(e.B));
            bool spof = bridges.Count > 0 && (bridges.TryGetValue(e.A, out var ma) && ma.Contains(e.B) || bridges.TryGetValue(e.B, out var mb) && mb.Contains(e.A));
            Color col = e.WeakestSnr is float snr ? Hex(SignalRating.ColorHex(snr)) : muted;
            if (lost) col = Red;
            double alpha = sel || lost ? 1.0
                         : _quietLinks ? 0.10
                         : spof ? 0.95
                         : spofShown.Count > 0 ? 0.20
                         : anySelected || Highlighted.Count > 0 ? 0.28 : 0.7;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), col.R, col.G, col.B)),
                (e.Bidirectional ? 2.2 : 1.4) + (sel ? 0.8 : 0) + (spof ? 1.2 : 0));
            // only known from the online source: dashed; taken out by the simulation: dotted
            if (lost) pen.DashStyle = new DashStyle(new double[] { 1, 3 }, 0);
            else if (!e.Evidence.HasLocal()) pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            pen.Freeze();
            dc.DrawLine(pen, a, b);
        }

        // the cell a selected node's position was rounded to
        foreach (uint id in _selected)
        {
            if (!_graph.Nodes.TryGetValue(id, out var sn) || !sn.HasPosition || sn.PositionUncertaintyM is not double half || half <= 0) continue;
            double dLat = half / 111_320.0, dLon = dLat / Math.Cos(sn.Lat!.Value * Math.PI / 180.0);
            var (x0, y0) = _vp.ToScreen(sn.Lat.Value + dLat, sn.Lon!.Value - dLon);
            var (x1, y1) = _vp.ToScreen(sn.Lat.Value - dLat, sn.Lon.Value + dLon);
            var cellPen = new Pen(new SolidColorBrush(Color.FromArgb(160, fg.R, fg.G, fg.B)), 1) { DashStyle = DashStyles.Dash };
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(28, fg.R, fg.G, fg.B)), cellPen, new Rect(new Point(x0, y0), new Point(x1, y1)));
        }

        // where the directional antenna of a selected node points
        foreach (uint id in _selected)
            if (_graph.Nodes.TryGetValue(id, out var dn) && dn.Antenna is { IsDirectional: true } da && _screen.TryGetValue(id, out var dp) && Visible(dp, w, h))
                DrawWedge(dc, dp, da.BeamAngle!.Value, da.Orientation!.Value, fg);

        // nodes
        var partnersOfSelection = _selected.Where(_graph.Nodes.ContainsKey).SelectMany(s => _graph.Nodes[s].Partners).ToHashSet();
        // Nodes on exactly the same spot get one label together: the name of the one on top and how many
        // more there are. Each with its own label gave a heap of letters nobody could read.
        var stackOf = new Dictionary<uint, List<uint>>();
        foreach (var spot in _graph.Nodes.Values.Where(n => n.HasPosition)
                     .GroupBy(n => NodeStacks.PlaceOf(n.Lat!.Value, n.Lon!.Value)).Where(g => g.Skip(1).Any()))
        {
            var order = StackOrder(spot);
            foreach (uint member in order) stackOf[member] = order;
        }
        var stackLabels = new Dictionary<List<uint>, (int Rank, Point P, string Name, string Extras, bool Strong, bool Left)>();
        foreach (var n in _graph.Nodes.Values.OrderBy(n => n.Partners.Count))
        {
            if (!_screen.TryGetValue(n.Id, out var p) || !Visible(p, w, h)) continue;
            bool sel = _selected.Contains(n.Id);
            bool hi = Highlighted.Contains(n.Id);
            bool isCritical = _critical.TryGetValue(n.Id, out var crit);
            bool inFailure = failing && (Lost.Contains(n.Id) || _failed.Contains(n.Id));
            bool beyond = failing && !inFailure && OutOfReach.Contains(n.Id);
            _loads.TryGetValue(n.Id, out var load);
            bool carries = _showSpof && !failing && load != null;
            bool dim = !sel && !hi && !inFailure && !beyond && !carries
                    && (Highlighted.Count > 0 || anySelected && !partnersOfSelection.Contains(n.Id)
                        || _showSpof && !failing && (spofShown.Count > 0 || _loads.Count > 0) && !spofMembers.Contains(n.Id) && !_critical.ContainsKey(n.Id));
            double r = n.IsOwn ? 7.5 : Math.Clamp(3.5 + Math.Sqrt(n.Partners.Count) * 1.3, 3.5, 9);
            Color col = n.IsOwn ? Accent
                      : n.KnownOnlyFromMap ? muted
                      : n.OnlyViaMqtt ? Hex("#DB9A44")
                      : n.HeardOverRf ? Hex("#58A6FF")
                      : muted;
            if (inFailure) col = Red;
            else if (beyond) col = Yellow;
            byte a = (byte)(dim ? 80 : 255);
            var fill = new SolidColorBrush(Color.FromArgb(a, col.R, col.G, col.B));
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(a, ground.R, ground.G, ground.B)), 1.2);
            if (n.Antenna is { IsDirectional: true } dir)
            {
                // a directional antenna: a short stroke out of the dot, in its main direction
                double rad = dir.Orientation!.Value * Math.PI / 180;
                var stroke = new Pen(fill, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(stroke, new Point(p.X + Math.Sin(rad) * r, p.Y - Math.Cos(rad) * r), new Point(p.X + Math.Sin(rad) * (r + 7), p.Y - Math.Cos(rad) * (r + 7)));
            }
            dc.DrawEllipse(fill, edge, p, r, r);
            if (n.PositionPinned) dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(a, ground.R, ground.G, ground.B)), null, p, 1.8, 1.8);
            if (!n.Relays) dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(a, ground.R, ground.G, ground.B)), 1.6), new Point(p.X - r * 0.55, p.Y), new Point(p.X + r * 0.55, p.Y));

            if (isCritical && _rings)
            {
                var ringPen = new Pen(new SolidColorBrush(crit!.Confirmed ? Red : Yellow), 2);
                if (!crit.Confirmed) ringPen.DashStyle = new DashStyle(new double[] { 2, 2 }, 0);
                dc.DrawEllipse(null, ringPen, p, r + 3.5, r + 3.5);
            }
            if (carries)
            {
                // carries the mesh: a second ring, the firmer the more runs through the node. A node that is
                // only listed for its router role gets a thin dotted one.
                var c = load!.LoadBearing ? Violet : Color.FromArgb(200, Violet.R, Violet.G, Violet.B);
                var loadPen = new Pen(new SolidColorBrush(c), load.Heavy ? 3 : load.LoadBearing ? 2 : 1.2);
                if (!load.LoadBearing) loadPen.DashStyle = new DashStyle(new double[] { 1, 2 }, 0);
                double rr = r + (isCritical && _rings ? 7.5 : 4);
                dc.DrawEllipse(null, loadPen, p, rr, rr);
            }
            if (_failed.Contains(n.Id))
            {
                var x = new Pen(new SolidColorBrush(fg), 2.2);
                dc.DrawLine(x, new Point(p.X - r - 2, p.Y - r - 2), new Point(p.X + r + 2, p.Y + r + 2));
                dc.DrawLine(x, new Point(p.X - r - 2, p.Y + r + 2), new Point(p.X + r + 2, p.Y - r - 2));
            }
            if (sel || hi) dc.DrawEllipse(null, new Pen(new SolidColorBrush(fg), sel ? 2 : 1.3), p, r + (sel ? 6.5 : 5.5), r + (sel ? 6.5 : 5.5));

            bool spofLabel = isCritical && spofShown.Count > 0;
            bool loadLabel = carries && load!.LoadBearing;
            bool label = sel || hi || n.IsOwn || isCritical && _rings || carries
                      || _vp.Zoom >= 10.5 && n.Partners.Count > 0 || _vp.Zoom >= 9 && n.Partners.Count >= 4 || n.Partners.Count >= 8;
            if (label && !dim)
            {
                // the name stands to the right of the dot; where a directional antenna points that way, to the left
                bool left = n.Antenna is { IsDirectional: true } aim && aim.Orientation is > 20 and < 160;
                var anchor = new Point(left ? p.X - r - 4 : p.X + r + 4, p.Y - 7);
                string name = string.IsNullOrEmpty(n.ShortName) ? n.Name : n.ShortName;
                string extras = (spofLabel ? $"  {crit!.CutOff.Count}" : string.Empty)
                        + (loadLabel ? (spofLabel ? " · " : "  ") + (load!.Share * 100).ToString("0", CultureInfo.CurrentCulture) + " %" : string.Empty);
                bool strong = sel && n.Id == SelectedNode || n.IsOwn || spofLabel || loadLabel;
                if (stackOf.TryGetValue(n.Id, out var stack))
                {
                    int rank = stack.IndexOf(n.Id);
                    if (!stackLabels.TryGetValue(stack, out var best) || rank < best.Rank)
                        stackLabels[stack] = (rank, anchor, name, extras, strong, left);
                }
                else labels.Add((anchor, name + extras, strong, left));
            }
        }
        foreach (var (stack, l) in stackLabels)
            labels.Add((l.P, NodeStacks.Label(l.Name, stack.Count) + l.Extras, l.Strong, l.Left));

        // proposed chains between two nodes: the others thin, the chosen one in full with its new sites numbered
        if (_routes.Count > 0)
        {
            Point At(RouteStop s) { var (x, y) = _vp.ToScreen(s.Lat, s.Lon); return new Point(x, y); }
            for (int k = 0; k < _routes.Count; k++)
            {
                if (k == _routeSelected) continue;
                var other = new Pen(new SolidColorBrush(Color.FromArgb(150, fg.R, fg.G, fg.B)), 1.5) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
                var stops = _routes[k].Stops;
                for (int i = 1; i < stops.Count; i++) dc.DrawLine(other, At(stops[i - 1]), At(stops[i]));
                foreach (var s in stops.Where(s => s.IsNew)) dc.DrawEllipse(new SolidColorBrush(ground), new Pen(new SolidColorBrush(Color.FromArgb(190, fg.R, fg.G, fg.B)), 1.4), At(s), 4, 4);
            }
            if (_routeSelected >= 0 && _routeSelected < _routes.Count)
            {
                var route = _routes[_routeSelected];
                var casing = new Pen(new SolidColorBrush(Color.FromArgb(200, ground.R, ground.G, ground.B)), 6.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                for (int i = 1; i < route.Stops.Count; i++)
                {
                    var leg = route.Legs[i - 1];
                    Color c = leg.Measured ? Hex("#58A6FF") : leg.Likelihood == LinkLikelihood.Plausible ? Accent : Yellow;
                    Point p0 = At(route.Stops[i - 1]), p1 = At(route.Stops[i]);
                    dc.DrawLine(casing, p0, p1);
                    dc.DrawLine(new Pen(new SolidColorBrush(c), 3.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, p0, p1);
                }
                foreach (var s in route.Stops.Where(s => s.IsNew))
                {
                    var p = At(s);
                    var mark = new StreamGeometry();
                    using (var gc = mark.Open())
                    {
                        gc.BeginFigure(new Point(p.X, p.Y - 9), true, true);
                        gc.LineTo(new Point(p.X + 9, p.Y), true, false);
                        gc.LineTo(new Point(p.X, p.Y + 9), true, false);
                        gc.LineTo(new Point(p.X - 9, p.Y), true, false);
                    }
                    dc.DrawGeometry(new SolidColorBrush(Accent), new Pen(new SolidColorBrush(fg), 1.8), mark);
                    labels.Add((new Point(p.X + 12, p.Y - 7), string.Format(NewSiteFormat, s.Name), true, false));
                }
            }
        }

        // the planned node: computed links as dotted lines, the site as a diamond
        if (_plan != null)
        {
            var (px0, py0) = _vp.ToScreen(_plan.Lat, _plan.Lon);
            var site = new Point(px0, py0);
            foreach (var l in _planLinks)
            {
                if (l.Likelihood == LinkLikelihood.Unlikely || !_screen.TryGetValue(l.NodeId, out var to)) continue;
                var c = l.Likelihood == LinkLikelihood.Plausible ? Accent : Yellow;
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(l.Likelihood == LinkLikelihood.Plausible ? (byte)245 : (byte)170, c.R, c.G, c.B)),
                    l.Likelihood == LinkLikelihood.Plausible ? 2.4 : 1.4) { DashStyle = new DashStyle(new double[] { 1, 2.2 }, 0), DashCap = PenLineCap.Round };
                dc.DrawLine(pen, site, to);
            }
            if (AntennaPattern.IsDirectional(_plan.BeamAngle, _plan.Orientation)) DrawWedge(dc, site, _plan.BeamAngle!.Value, _plan.Orientation!.Value, fg);
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(site.X, site.Y - 10), true, true);
                g.LineTo(new Point(site.X + 10, site.Y), true, false);
                g.LineTo(new Point(site.X, site.Y + 10), true, false);
                g.LineTo(new Point(site.X - 10, site.Y), true, false);
            }
            dc.DrawGeometry(new SolidColorBrush(Accent), new Pen(new SolidColorBrush(fg), 2), diamond);
        }

        var face = new Typeface("Segoe UI");
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var (anchor, text, strong, left) in labels.Take(120))
        {
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, strong ? 12 : 10.5, new SolidColorBrush(fg), dpi);
            if (strong) ft.SetFontWeight(FontWeights.SemiBold);
            var p = left ? new Point(anchor.X - ft.Width, anchor.Y) : anchor;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, ground.R, ground.G, ground.B)), null, new Rect(p.X - 2, p.Y, ft.Width + 4, ft.Height));
            dc.DrawText(ft, p);
        }
    }

    /// <summary>The rounded area around a set of nodes: nodes close to each other grow together into one
    /// surface with one edge, a node far from the others keeps a disc of its own.</summary>
    private Geometry? Blob(IEnumerable<uint> nodes, double r, double w, double h)
    {
        var pts = new List<(double X, double Y)>();
        foreach (uint id in nodes)
            if (_screen.TryGetValue(id, out var p)) pts.Add((p.X, p.Y));
        return ToGeometry(RegionOutline.Blobs(pts, r, 0, 0, w, h), p => new Point(p.X, p.Y));
    }

    private static Geometry? ToGeometry(List<(double X, double Y)[]> loops, Func<(double X, double Y), Point> map)
    {
        if (loops.Count == 0) return null;
        var geo = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var g = geo.Open())
            foreach (var loop in loops)
            {
                g.BeginFigure(map(loop[0]), true, true);
                g.PolyLineTo(loop.Skip(1).Select(map).ToList(), true, true);
            }
        geo.Freeze();
        return geo;
    }

    private static Geometry? ToLines(List<(double X, double Y)[]> lines, Func<(double X, double Y), Point> map)
    {
        if (lines.Count == 0) return null;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
            foreach (var line in lines)
            {
                g.BeginFigure(map(line[0]), false, false);
                g.PolyLineTo(line.Skip(1).Select(map).ToList(), true, true);
            }
        geo.Freeze();
        return geo;
    }

    /// <summary>Diagonal stripes for a surface that means "out of service".</summary>
    private static Brush Hatch(Color c, byte alpha)
    {
        Color on = Color.FromArgb(alpha, c.R, c.G, c.B), off = Color.FromArgb(0, c.R, c.G, c.B);
        var b = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(6, 6),
            SpreadMethod = GradientSpreadMethod.Repeat,
        };
        b.GradientStops.Add(new GradientStop(off, 0));
        b.GradientStops.Add(new GradientStop(off, 0.66));
        b.GradientStops.Add(new GradientStop(on, 0.66));
        b.GradientStops.Add(new GradientStop(on, 1));
        b.Freeze();
        return b;
    }

    private static bool Visible(Point p, double w, double h) => p.X > -40 && p.Y > -40 && p.X < w + 40 && p.Y < h + 40;

    private void DrawTiles(DrawingContext dc, double w, double h, Color ground)
    {
        int z = _vp.TileZoom(3, 15);
        var (x0, x1, y0, y1) = _vp.TileRange(z);
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 80) return;
        bool any = false;
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (_tiles.TryGetValue((z, x, y), out var img) && img != null)
                {
                    var (sx, sy, size) = _vp.TileRect(x, y, z);
                    dc.DrawImage(img, new Rect(sx, sy, size + 0.6, size + 0.6));
                    any = true;
                }
        // The map is the ground, the graph is the picture: pull the map back.
        if (any) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(IsDark ? 150 : 110), ground.R, ground.G, ground.B)), null, new Rect(0, 0, w, h));
    }

    /// <summary>Screen position of every node that has a place on the map: the nodes with a known
    /// position. A node without one, and every link to it, is left out of the drawing.</summary>
    private void Layout()
    {
        _screen.Clear();
        if (_graph == null) return;
        foreach (var n in _graph.Nodes.Values)
            if (n.HasPosition)
            {
                var (x, y) = _vp.ToScreen(n.Lat!.Value, n.Lon!.Value);
                _screen[n.Id] = new Point(x, y);
            }
    }

    /// <summary>The sector a directional antenna points into, as a wedge at its site: the beam width
    /// around the main direction (compass degrees, north is up).</summary>
    public static Geometry Wedge(Point at, double beamAngle, double orientation, double radius)
    {
        double half = Math.Clamp(beamAngle, 1, 359) / 2;
        Point On(double compass) => new(at.X + Math.Sin(compass * Math.PI / 180) * radius, at.Y - Math.Cos(compass * Math.PI / 180) * radius);
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(at, true, true);
            g.LineTo(On(orientation - half), true, false);
            g.ArcTo(On(orientation + half), new Size(radius, radius), 0, beamAngle > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        return geo;
    }

    /// <summary>Radius of the wedge that shows where a directional antenna points: this far on the
    /// ground, so it grows when zooming in, and between these pixel sizes so it stays readable.</summary>
    public const double WedgeRadiusKm = 12, WedgeMinPx = 90, WedgeMaxPx = 260;

    private double WedgeRadius =>
        Math.Clamp(WedgeRadiusKm / (40075.0 * Math.Cos(_vp.CenterLat * Math.PI / 180.0) / (MapViewport.TileSize * Math.Pow(2, _vp.Zoom))), WedgeMinPx, WedgeMaxPx);

    private void DrawWedge(DrawingContext dc, Point at, double beamAngle, double orientation, Color c)
    {
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(46, c.R, c.G, c.B)),
            new Pen(new SolidColorBrush(Color.FromArgb(200, c.R, c.G, c.B)), 1.3) { LineJoin = PenLineJoin.Round },
            Wedge(at, beamAngle, orientation, WedgeRadius));
    }
}
