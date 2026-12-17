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
    public void AMeshWithoutAnyPositionIsStillDrawn_AroundTheMiddleOfTheView()
    {
        // no GPS on our node, no map data: three links and not one position
        GraphNodeInput N(uint id) => new(id, $"Node {id}", $"N{id}", HeardOverRf: true, LastHeardUtc: T0);
        GraphLinkInput L(uint o, uint n) => new(o, n, 2f, LinkSources.OwnReception, T0.AddHours(-2), T0.AddHours(-1));
        var g = MeshGraph.Build(1, new[] { N(1), N(2), N(3), N(4) }, new[] { L(1, 2), L(1, 3), L(3, 4) });
        Assert.DoesNotContain(g.Nodes.Values, n => n.HasPosition);
        var (px, w, h) = Render(g);
        Assert.True(Count(px, 0x20, 0xC9, 0x97) > 20, "our own node, as a ring in the accent colour");
        Assert.True(Count(px, 0x58, 0xA6, 0xFF) > 30, "the nodes heard over the radio, as rings around it");
        // our own node sits in the middle
        bool nearMiddle = false;
        for (int dy = -12; dy <= 12 && !nearMiddle; dy++)
            for (int dx = -12; dx <= 12; dx++)
            {
                int i = ((h / 2 + dy) * w + w / 2 + dx) * 4;
                if (Math.Abs(px[i + 2] - 0x20) < 14 && Math.Abs(px[i + 1] - 0xC9) < 14 && Math.Abs(px[i] - 0x97) < 14) { nearMiddle = true; break; }
            }
        Assert.True(nearMiddle, "accent colour around the middle of the view");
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
