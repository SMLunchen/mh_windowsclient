using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MeshhessenClient.Controls;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The map of the Mesh Observatory is drawn by hand, so the drawing is tested by looking at the pixels:
/// the control is rendered off-screen with a small graph and the picture must contain what the graph
/// holds. On demand (MH_OBS_PROBE_PNG = output file, optionally MH_OBS_PROBE_NODES = a node file of the
/// community map) the same code renders a picture for inspection.
/// </summary>
public class ObservatoryRenderProbe
{
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static (byte[] Px, int W, int H) Render(MeshGraph g, Action<ObservatoryMapView>? prepare = null, string? png = null, int w = 900, int h = 600)
    {
        byte[] px = Array.Empty<byte>();
        WpfTestApp.Run(() =>
        {
            var view = new ObservatoryMapView { IsDark = true };
            view.Measure(new Size(w, h));
            view.Arrange(new Rect(0, 0, w, h));
            view.SetGraph(g, GraphAnalysis.Analyze(g));
            view.FitToGraph();
            prepare?.Invoke(view);
            view.UpdateLayout();
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(view);
            px = new byte[w * h * 4];
            rtb.CopyPixels(px, w * 4, 0);
            if (png != null)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(png);
                enc.Save(fs);
            }
        });
        return (px, w, h);
    }

    /// <summary>Pixels within a small distance of a colour (anti-aliasing blurs the edges).</summary>
    private static int Count(byte[] px, byte r, byte g, byte b, int tolerance = 12)
    {
        int n = 0;
        for (int i = 0; i < px.Length; i += 4)
            if (Math.Abs(px[i + 2] - r) <= tolerance && Math.Abs(px[i + 1] - g) <= tolerance && Math.Abs(px[i] - b) <= tolerance) n++;
        return n;
    }

    private static MeshGraph Sample()
    {
        const uint me = 1, r1 = 2, r2 = 3, x = 4, y = 5, mq = 6, noPos = 7;
        GraphNodeInput N(uint id, double lat, double lon, bool rf = true, bool mqtt = false, string? role = null) =>
            new(id, $"Node {id}", $"N{id}", role, lat, lon, 15, T0, rf, mqtt);
        GraphLinkInput L(uint o, uint n, float snr, LinkSources src = LinkSources.Traceroute) => new(o, n, snr, src, T0.AddHours(-2), T0.AddHours(-1));
        return MeshGraph.Build(me, new[]
        {
            N(me, 50.10, 8.60), N(r1, 50.20, 8.80), N(r2, 50.05, 8.95), N(x, 50.32, 9.05), N(y, 50.28, 9.20),
            N(mq, 50.00, 8.40, rf: false, mqtt: true),
            new GraphNodeInput(noPos, "Ohne Position", "NOPO", HeardOverRf: true),
        }, new[]
        {
            L(me, r1, 6f, LinkSources.OwnReception), L(r1, me, 4f, LinkSources.NeighborInfo), L(me, r2, -8f, LinkSources.OwnReception),
            L(x, r1, -1f, LinkSources.NeighborInfo), L(y, r1, 2f, LinkSources.NeighborInfo), L(r1, noPos, -3f),
            L(r2, mq, 1f, LinkSources.MapGateway),
        });
    }

    [Fact]
    public void TheMapShowsOurNodeTheOthersTheLinksAndTheCriticalRing()
    {
        var g = Sample();
        var (px, _, _) = Render(g);
        Assert.True(Count(px, 0x20, 0xC9, 0x97) > 60, "our own node, in the accent colour");
        Assert.True(Count(px, 0x58, 0xA6, 0xFF) > 150, "nodes heard over the radio, blue");
        Assert.True(Count(px, 0xDB, 0x9A, 0x44) > 20, "a node heard only over MQTT, orange");
        Assert.True(Count(px, 0xF0, 0x4C, 0x4C) > 40, "the ring around the confirmed critical node, red");
        Assert.Contains(GraphAnalysis.Analyze(g).Critical, c => c.Id == 2 && c.Confirmed);
    }

    [Fact]
    public void AFailureSimulationPaintsTheLostNodesRed()
    {
        var g = Sample();
        var fail = GraphAnalysis.SimulateFailure(g, 2);
        Assert.Equal(3, fail.Lost.Count);
        var (before, _, _) = Render(g);
        var (after, _, _) = Render(g, v => v.ShowFailure(2, fail.Lost));
        Assert.True(Count(after, 0xF0, 0x4C, 0x4C) > Count(before, 0xF0, 0x4C, 0x4C) + 150);
        Assert.True(Count(after, 0x58, 0xA6, 0xFF) < Count(before, 0x58, 0xA6, 0xFF));
    }

    [Fact]
    public void TheAffectedAreaOfAFailureIsOneRedSurface()
    {
        var g = Sample();
        var fail = GraphAnalysis.SimulateFailure(g, 2);
        var (dots, _, _) = Render(g);
        var (area, _, _) = Render(g, v => v.ShowFailure(2, fail.Lost));
        // The surface is the red of the lost nodes at about a third of its strength over the dark ground:
        // thousands of pixels, not the few hundred of dots and rings.
        int Tinted(byte[] px) { int n = 0; for (int i = 0; i < px.Length; i += 4) if (px[i + 2] > 70 && px[i + 2] < 130 && px[i + 1] < 50 && px[i] < 55) n++; return n; }
        Assert.True(Tinted(area) > Tinted(dots) + 3000, $"red surface: {Tinted(area)} against {Tinted(dots)} pixels");
    }

    [Fact]
    public void TheSinglePointOfFailureLayerPaintsTheAreaThatHangsOnANode()
    {
        var g = Sample();
        var (plain, _, _) = Render(g);
        var (spof, _, _) = Render(g, v => v.ShowSpof = true);
        int Tinted(byte[] px) { int n = 0; for (int i = 0; i < px.Length; i += 4) if (px[i + 2] > 55 && px[i + 2] < 110 && px[i + 1] < 45 && px[i] < 50) n++; return n; }
        Assert.True(Tinted(spof) > Tinted(plain) + 2000, $"area: {Tinted(spof)} against {Tinted(plain)} pixels");
    }

    [Fact]
    public void ANodeWithoutAPositionHasNoPlaceOnTheMap_NotEvenNextToItsPartner()
    {
        // our own node has a position, the two nodes it hears have none
        GraphLinkInput L(uint o, uint n) => new(o, n, 2f, LinkSources.OwnReception, T0.AddHours(-2), T0.AddHours(-1));
        var g = MeshGraph.Build(1, new[]
        {
            new GraphNodeInput(1, "Mein Node", "ICH", Lat: 50.1, Lon: 8.6, PrecisionBits: 32),
            new GraphNodeInput(2, "Ohne Position", "OHNE", HeardOverRf: true, LastHeardUtc: T0),
            new GraphNodeInput(3, "Auch ohne", "AUCH", HeardOverRf: true, LastHeardUtc: T0),
        }, new[] { L(1, 2), L(1, 3) });
        var (px, _, _) = Render(g);
        Assert.True(Count(px, 0x20, 0xC9, 0x97) > 60, "our own node, in the accent colour");
        Assert.Equal(0, Count(px, 0x58, 0xA6, 0xFF));                              // no dot or ring for the two, and no link to them

        // a mesh in which nobody has a position leaves the map empty
        GraphNodeInput N(uint id) => new(id, $"Node {id}", $"N{id}", HeardOverRf: true, LastHeardUtc: T0);
        var none = MeshGraph.Build(1, new[] { N(1), N(2), N(3) }, new[] { L(1, 2), L(1, 3) });
        Assert.DoesNotContain(none.Nodes.Values, n => n.HasPosition);
        var (empty, _, _) = Render(none);
        Assert.Equal(0, Count(empty, 0x20, 0xC9, 0x97) + Count(empty, 0x58, 0xA6, 0xFF));
    }

    [Fact]
    public void TheLayerMarksNodesThatCarryTheMesh_AndAFailurePaintsWhoFallsOutOfTheHopLimit()
    {
        var g = Sample();
        int Violet(byte[] px) => Count(px, 0xB1, 0x97, 0xFC);
        var loads = new[] { new NodeLoad(3, 40, 400, RouterRole: true) };                // node 3 carries a tenth
        var (plain, _, _) = Render(g, v => v.ShowSpof = true);
        var (marked, _, _) = Render(g, v => { v.SetLoads(loads); v.ShowSpof = true; });
        Assert.Equal(0, Violet(plain));
        Assert.True(Violet(marked) > 60, $"a ring around the node that carries: {Violet(marked)} pixels");
        var (topology, _, _) = Render(g, v => v.SetLoads(loads));
        Assert.Equal(0, Violet(topology));                                               // only the layer of the critical infrastructure shows it

        // failure simulation: the node that keeps a path beyond the hop limit turns yellow
        int Yellow(byte[] px) => Count(px, 0xFF, 0xC1, 0x07);
        var (before, _, _) = Render(g, v => v.ShowFailure(new uint[] { 2 }, new uint[] { 4, 5 }));
        var (after, _, _) = Render(g, v => v.ShowFailure(new uint[] { 2 }, new uint[] { 4, 5 }, new uint[] { 3 }));
        Assert.True(Yellow(after) > Yellow(before) + 40, $"yellow: {Yellow(after)} against {Yellow(before)}");
    }

    [Fact]
    public void AProposedConnectionIsDrawn_TheChosenOneInFull()
    {
        var g = Sample();
        var stops = new[] { new RouteStop(50.10, 8.60, 1, "A", null), new RouteStop(50.20, 8.95, 0, "1", 300), new RouteStop(50.28, 9.20, 5, "B", null) };
        var legs = new[] { new RouteLeg(27, 40, 0, false, null), new RouteLeg(20, 52, 0, false, null) };       // one plausible, one only possible
        var route = new RouteProposal(RouteKind.FewestNodes, stops, legs);
        var (plain, _, _) = Render(g);
        var (drawn, _, _) = Render(g, v => v.SetRoutes(new[] { route }, 0));
        Assert.True(Count(drawn, 0x20, 0xC9, 0x97) > Count(plain, 0x20, 0xC9, 0x97) + 300, "the plausible leg and the new site, in the accent colour");
        Assert.True(Count(drawn, 0xFF, 0xC1, 0x07) > Count(plain, 0xFF, 0xC1, 0x07) + 150, "the leg that is only possible, yellow");
        var (gone, _, _) = Render(g, v => { v.SetRoutes(new[] { route }, 0); v.SetRoutes(null); });
        Assert.Equal(Count(plain, 0xFF, 0xC1, 0x07), Count(gone, 0xFF, 0xC1, 0x07));
    }

    [Fact]
    public void ADirectionalAntennaShowsWhereItPoints()
    {
        MeshGraph G(NodeAntenna? antenna) => MeshGraph.Build(1, new[]
        {
            new GraphNodeInput(1, "Mein Node", "ICH", Lat: 50.10, Lon: 8.60, PrecisionBits: 32),
            new GraphNodeInput(2, "Richtfunk", "RIFU", Lat: 50.20, Lon: 8.80, PrecisionBits: 32, HeardOverRf: true, LastHeardUtc: T0),
            new GraphNodeInput(2, Lat: 50.20, Lon: 8.80, PrecisionBits: 32, External: true, Antenna: antenna),
        }, new[] { new GraphLinkInput(1, 2, 2f, LinkSources.OwnReception, T0.AddHours(-2), T0.AddHours(-1)) });
        var east = new NodeAntenna("richtantenne", 10, 12, "outdoor", 60, 90);
        var (plain, _, _) = Render(G(new NodeAntenna("rundstrahler", 5, 12, "outdoor", null, null)));
        var (aimed, _, _) = Render(G(east));
        Assert.True(Count(aimed, 0x58, 0xA6, 0xFF) > Count(plain, 0x58, 0xA6, 0xFF) + 6, "a stroke out of the dot, in the node's colour");

        // selected: the sector as a faint wedge, east of the node and not west of it
        var (px, w, h) = Render(G(east), v => v.Select(2));
        int nx = 0, ny = 0, hits = 0;
        var (dots, _, _) = Render(G(east));
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (Math.Abs(dots[i + 2] - 0x58) <= 12 && Math.Abs(dots[i + 1] - 0xA6) <= 12 && Math.Abs(dots[i] - 0xFF) <= 12) { nx += x; ny += y; hits++; }
            }
        Assert.True(hits > 0);
        nx /= hits; ny /= hits;                                                    // about where the node is drawn
        int Light(int x0, int x1)
        {
            int n = 0;
            for (int y = Math.Max(0, ny - 30); y < Math.Min(h, ny + 30); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(w, x1); x++)
                {
                    int i = (y * w + x) * 4;
                    if (px[i + 2] is > 40 and < 70 && px[i + 1] is > 44 and < 74 && px[i] is > 50 and < 80) n++;
                }
            return n;
        }
        int eastSide = Light(nx + 14, nx + 44), westSide = Light(nx - 44, nx - 14);
        Assert.True(eastSide > 250 && eastSide > 4 * (westSide + 10), $"wedge: {eastSide} pixels east, {westSide} west");

        WpfTestApp.Run(() =>
        {
            var b = ObservatoryMapView.Wedge(new Point(100, 100), 60, 90, 40).Bounds;      // 60° wide, towards the east
            Assert.InRange(b.Left, 99.5, 100.5); Assert.InRange(b.Right, 139.5, 140.5);
            Assert.InRange(b.Top, 79.5, 80.5);   Assert.InRange(b.Bottom, 119.5, 120.5);
            var n = ObservatoryMapView.Wedge(new Point(100, 100), 90, 0, 40).Bounds;       // north is up
            Assert.InRange(n.Top, 59.5, 60.5); Assert.InRange(n.Bottom, 99.5, 100.5);
        });
    }

    [Fact]
    public void TheCoverageSurfaceHasAnEdgeWhereAClassEnds_ButNoneWhereOnlyTheComputationEnds()
    {
        // no terrain: "plausible" ends 32 km out, "possible" would reach 100 km, the computation stops at 60
        var raster = CoverageCalculator.Compute(null, new[] { new CoverageSite(50.2, 8.6, 8, 2) }, radiusKm: 60, size: 90);
        var field = ObservatoryMapView.Smoothed(raster.Scores, 90);
        Assert.All(field, v => Assert.InRange(v, -20, ObservatoryMapView.CoverageCap));
        var plausible = ObservatoryMapView.EdgeLines(RegionOutline.Trace(field, 90, 90, 45, below: true, cap: 45), raster);
        var possible = ObservatoryMapView.EdgeLines(RegionOutline.Trace(field, 90, 90, 60, below: true, cap: 30), raster);
        var line = Assert.Single(plausible);
        Assert.Equal(line[0], line[^1]);                                           // a closed edge
        Assert.Empty(possible);                                                    // its only edge would be the rim of the computation
        var site = raster.SiteCells[0];
        Assert.Equal(1, ObservatoryMapView.RimFade(raster, site.X, site.Y));
        Assert.Equal(0, ObservatoryMapView.RimFade(raster, site.X + raster.RadiusCells, site.Y));
        Assert.InRange(ObservatoryMapView.RimFade(raster, site.X + raster.RadiusCells * 0.93, site.Y), 0.3, 0.7);
    }

    [Fact]
    public void TheCoverageColourIsStrongNearTheSiteAndFadesOut()
    {
        var near = ObservatoryMapView.CoverageColor(20);
        var edge = ObservatoryMapView.CoverageColor(45);
        var possible = ObservatoryMapView.CoverageColor(52);
        Assert.True(near.A > edge.A && edge.A > possible.A && possible.A > 60);
        Assert.Equal((0x20, 0xC9, 0x97), (near.R, near.G, near.B));
        Assert.Equal((0xFF, 0xC1, 0x07), (possible.R, possible.G, possible.B));
        Assert.Equal(0, ObservatoryMapView.CoverageColor(61).A);
        Assert.Equal(0, ObservatoryMapView.CoverageColor(float.PositiveInfinity).A);
    }

    [Fact]
    public void ANodeFarAwayDoesNotShrinkTheMesh_AWholeRegionAtTheEdgeStays()
    {
        var cluster = Enumerable.Range(0, 40).Select(i => (50.0 + i % 8 * 0.05, 8.5 + i / 8 * 0.08)).ToList();
        var withIceland = cluster.Append((65.7, -18.1)).ToList();
        Assert.Equal(40, ObservatoryMapView.WithoutFarOutliers(withIceland).Count);
        // two far nodes standing together are no region either
        var withTwo = cluster.Append((63.4, 10.4)).Append((63.5, 10.5)).ToList();
        Assert.Equal(40, ObservatoryMapView.WithoutFarOutliers(withTwo).Count);
        // six nodes two degrees further north are a region of the mesh, not an outlier
        var north = cluster.Concat(Enumerable.Range(0, 6).Select(i => (52.4 + i * 0.01, 9.0 + i * 0.01))).ToList();
        Assert.Equal(46, ObservatoryMapView.WithoutFarOutliers(north).Count);
    }

    [Fact]
    public void RenderForInspection_OnDemand()
    {
        var outPath = Environment.GetEnvironmentVariable("MH_OBS_PROBE_PNG");
        if (string.IsNullOrEmpty(outPath)) return;
        var g = Sample();
        var file = Environment.GetEnvironmentVariable("MH_OBS_PROBE_NODES");
        if (!string.IsNullOrEmpty(file) && File.Exists(file))
        {
            var snap = MeshMapSnapshot.Parse(File.ReadAllBytes(file), DateTime.UtcNow);
            var nodes = snap.Nodes.Select(n => new GraphNodeInput(n.Id, n.LongName, n.ShortName, n.Role, n.Lat, n.Lon, n.PrecisionBits, External: true));
            var links = snap.Links.Select(l => new GraphLinkInput(l.Observer, l.Neighbor, l.Snr,
                l.Kind == "gw" ? LinkSources.MapGateway : l.Kind == "ni" ? LinkSources.MapNeighborInfo : LinkSources.MapTraceroute, l.UpdatedUtc, l.UpdatedUtc));
            g = MeshGraph.Build(0, nodes, links);
        }
        Render(g, png: outPath, w: 1200, h: 800);
    }
}
