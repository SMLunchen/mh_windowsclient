using System.IO.Compression;
using System.Text;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// Planning a connection between two nodes, and the forest it has to reckon with: the reader of the
/// vector tiles, the loss of a site among trees by direction, and the search for chains of new nodes.
/// </summary>
public class ObservatoryRouteTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private const double Lat = 50.0, Lon = 8.5;
    private static double East(double km) => km / (111.32 * Math.Cos(Lat * Math.PI / 180));
    private static Func<double, double, double?> Flat(double h = 200) => (_, _) => h;

    // ── a vector tile, written by hand ──

    private static byte[] Varint(ulong v)
    {
        var bytes = new List<byte>();
        do { byte b = (byte)(v & 0x7F); v >>= 7; bytes.Add(v != 0 ? (byte)(b | 0x80) : b); } while (v != 0);
        return bytes.ToArray();
    }
    private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
    private static byte[] Field(int number, byte[] payload) => Join(Varint((ulong)(number << 3 | 2)), Varint((ulong)payload.Length), payload);
    private static byte[] Number(int number, ulong value) => Join(Varint((ulong)(number << 3)), Varint(value));
    private static ulong Zig(int v) => (ulong)(uint)((v << 1) ^ (v >> 31));

    /// <summary>A polygon feature of the given class; the rings in tile units, the later ones holes.</summary>
    private static byte[] Feature(int classValue, params (int X, int Y)[][] rings)
    {
        var geometry = new List<byte>();
        int x = 0, y = 0;
        foreach (var ring in rings)
        {
            geometry.AddRange(Varint(1 | 1 << 3));
            geometry.AddRange(Varint(Zig(ring[0].X - x))); geometry.AddRange(Varint(Zig(ring[0].Y - y)));
            (x, y) = ring[0];
            geometry.AddRange(Varint((ulong)(2 | (ring.Length - 1) << 3)));
            foreach (var p in ring.Skip(1))
            {
                geometry.AddRange(Varint(Zig(p.X - x))); geometry.AddRange(Varint(Zig(p.Y - y)));
                (x, y) = p;
            }
            geometry.AddRange(Varint(7 | 1 << 3));
        }
        return Join(Field(2, Join(Varint(0), Varint((ulong)classValue))), Number(3, 3), Field(4, geometry.ToArray()));
    }

    private static byte[] Tile(string layer, params byte[][] features) => Field(3, Join(
        Number(15, 2), Field(1, Encoding.UTF8.GetBytes(layer)), Join(features.Select(f => Field(2, f)).ToArray()),
        Field(3, Encoding.UTF8.GetBytes("class")), Field(4, Field(1, Encoding.UTF8.GetBytes("wood"))), Field(4, Field(1, Encoding.UTF8.GetBytes("grass"))),
        Number(5, 4096)));

    private static (int X, int Y)[] Box(int x0, int y0, int x1, int y1) => new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };

    [Fact]
    public void TheForestOfAVectorTileIsRead_WoodOnly_WithItsClearings()
    {
        // the western half is wood with a clearing in it, the south-east is grass
        byte[] tile = Tile("landcover", Feature(0, Box(0, 0, 2048, 4096), Box(512, 512, 1024, 1024)), Feature(1, Box(2048, 2048, 4096, 4096)));
        var mask = VectorTileWood.Rasterize(tile)!;
        bool At(int col, int row) => mask[row * 256 + col];
        Assert.True(At(10, 10) && At(100, 200) && At(127, 128));
        Assert.False(At(130, 10));                                                 // east of the wood
        Assert.False(At(200, 200));                                                // grass is no forest
        Assert.False(At(48, 48));                                                  // the clearing
        Assert.True(At(70, 48));
        Assert.Equal(0.5 - 1.0 / 64, mask.Count(m => m) / 65536.0, 2);             // half the tile less the clearing

        // the same tile compressed, as some servers deliver it
        using var packed = new MemoryStream();
        using (var gz = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(tile);
        Assert.Equal(mask, VectorTileWood.Rasterize(packed.ToArray()));

        Assert.DoesNotContain(true, VectorTileWood.Rasterize(Tile("landuse", Feature(0, Box(0, 0, 4096, 4096))))!);   // another layer
        Assert.DoesNotContain(true, VectorTileWood.Rasterize(Array.Empty<byte>())!);
        Assert.Null(VectorTileWood.Rasterize(new byte[] { 0x1A, 0xFF, 0xFF, 0xFF, 0xFF, 0x0F, 1, 2, 3 }));               // a length that runs past the end
        Assert.Null(VectorTileWood.Rasterize(Encoding.UTF8.GetBytes("<html>not a tile</html>")));
    }

    [Fact]
    public async Task ForestIsLoadedForAnArea_AtAZoomThatKeepsTheNumberOfTilesSmall()
    {
        var asked = new List<(int Z, int X, int Y)>();
        var site = ForestService.TileOf(50.123, 8.456, 12);
        byte[] wood = Tile("landcover", Feature(0, Box(0, 0, 4096, 4096)));
        Task<(bool, byte[]?)> Fetch(int z, int x, int y)
        {
            lock (asked) asked.Add((z, x, y));
            return Task.FromResult<(bool, byte[]?)>(z == 12 && (x, y) == site ? (true, wood) : z == 12 && x == site.X + 1 ? (false, null) : (true, null));
        }
        var mask = (await ForestService.LoadAsync(Fetch, 50.11, 8.44, 50.14, 8.60))!;
        Assert.Equal(12, mask.Zoom);
        Assert.True(mask.IsForest(50.123, 8.456));
        var west = ForestService.TileOf(50.123, 8.44, 12);
        if (west != site) Assert.False(mask.IsForest(50.123, 8.44));               // a tile the server has nothing in: no forest
        Assert.Null(mask.IsForest(50.123, 8.456 + 360.0 / 4096));                  // the tile that could not be asked: no statement
        Assert.Null(mask.IsForest(51.5, 8.456));                                   // outside what was loaded

        asked.Clear();
        var wide = (await ForestService.LoadAsync(Fetch, 49.5, 8.0, 50.9, 9.8, maxTiles: 40))!;     // a whole region
        Assert.InRange(wide.Zoom, ForestService.MinZoom, 11);
        Assert.InRange(asked.Count, 1, 40);
        Assert.Null(await ForestService.LoadAsync((_, _, _) => Task.FromResult<(bool, byte[]?)>((false, null)), 47.11, 11.44, 47.14, 11.60));   // nothing could be asked
        Assert.Null(await ForestService.LoadAsync(Fetch, 30, -20, 70, 40));        // far too large for any zoom offered
    }

    // ── the loss of a site among trees ──

    [Fact]
    public void ASiteInAForestLosesByDirection_AndNothingAboveTheCrowns()
    {
        Func<double, double, bool?> west = (_, lon) => lon < Lon + East(0.03);     // forest to the west, its edge 30 m east of the site
        double into = LinkPredictor.ForestLossDb(west, Lat, Lon, 2, 270), outOf = LinkPredictor.ForestLossDb(west, Lat, Lon, 2, 90);
        Assert.InRange(into, 26, LinkPredictor.ForestLossDbBelowCrowns);            // 400 m of trees: nearly the whole limit
        Assert.InRange(outOf, 2, 8);                                                // a few metres to the edge
        Assert.Equal(0, LinkPredictor.ForestLossDb(west, Lat, Lon, LinkPredictor.ForestHeightM, 270));   // above the crowns
        Assert.Equal(0, LinkPredictor.ForestLossDb(west, Lat, Lon + East(1), 2, 270));                   // the site itself stands free
        Assert.Equal(0, LinkPredictor.ForestLossDb(null, Lat, Lon, 2, 270));                             // no data: no deduction
        Assert.Equal(0, LinkPredictor.ForestLossDb((_, _) => null, Lat, Lon, 2, 270));
    }

    [Fact]
    public void TheCoverageOfAPlannedNodeInAForestShrinks_UntilTheAntennaStandsAboveTheTrees()
    {
        Func<double, double, bool?> everywhere = (_, _) => true;
        CoverageRaster Cover(double height, bool inForest, Func<double, double, bool?>? forest) =>
            CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, height, 2, InForest: inForest) }, radiusKm: 40, size: 60, forest: forest);
        var open = Cover(2, true, null);
        var trees = Cover(2, true, everywhere);
        var above = Cover(25, true, everywhere);
        var existing = Cover(2, false, everywhere);                                 // not a planned site: left alone
        Assert.True(trees.PlausibleCells * 20 < open.PlausibleCells, $"{trees.PlausibleCells} against {open.PlausibleCells}");
        Assert.Equal(open.PlausibleCells, above.PlausibleCells);
        Assert.Equal(open.PlausibleCells, existing.PlausibleCells);

        // a site at the western edge of a forest still reaches the west
        Func<double, double, bool?> east = (_, lon) => lon > Lon - East(0.03);
        var edge = Cover(2, true, east);
        int Half(CoverageRaster r, bool westHalf) { int n = 0; for (int j = 0; j < 60; j++) for (int i = westHalf ? 0 : 30; i < (westHalf ? 30 : 60); i++) if (r.Cells[j * 60 + i] == 2) n++; return n; }
        Assert.True(Half(edge, true) > 5 * (Half(edge, false) + 1), $"west {Half(edge, true)}, east {Half(edge, false)}");

        // and the links of a planned node: the one through the trees is worse by the loss
        var g = MeshGraph.Build(0, new[]
        {
            new GraphNodeInput(1, "frei", Lat: Lat, Lon: Lon - East(10), PrecisionBits: 32),
            new GraphNodeInput(2, "hinter dem Wald", Lat: Lat, Lon: Lon + East(10), PrecisionBits: 32),
        }, Array.Empty<GraphLinkInput>());
        var links = LinkPredictor.Predict(g, null, Lat, Lon, 2, 2, forest: east);
        Assert.InRange(links.Single(l => l.NodeId == 2).Score - links.Single(l => l.NodeId == 1).Score, 20, 27);
    }

    [Fact]
    public void OnAGroundModelTheTreesBetweenTheEndsCountAsTerrain_TheOnesAroundAnEndDoNot()
    {
        // level ground, two antennas at 10 m, 20 km apart
        double B = Lon + East(20);
        var bare = LinkPredictor.Score(Flat(), Lat, Lon, 10, Lat, B, 10);
        // a forest across the middle of the way: on a ground model its crowns are put back as terrain
        Func<double, double, double> middle = (_, lon) => lon > Lon + East(8) && lon < Lon + East(12) ? LinkPredictor.ForestHeightM : 0;
        var wooded = LinkPredictor.Score(Flat(), Lat, Lon, 10, Lat, B, 10, canopy: middle);
        Assert.True(wooded.TerrainLossDb > bare.TerrainLossDb + 3, $"{wooded.TerrainLossDb:0.0} against {bare.TerrainLossDb:0.0}");
        // exactly what a surface model would have shown
        Func<double, double, double?> surface = (lat, lon) => 200 + middle(lat, lon);
        Assert.Equal(LinkPredictor.Score(surface, Lat, Lon, 10, Lat, B, 10).Score, wooded.Score, 6);

        // trees right around an end are that end's own matter: not counted as terrain as well
        Func<double, double, double> atTheEnd = (_, lon) => lon < Lon + East(0.35) ? LinkPredictor.ForestHeightM : 0;
        Assert.Equal(bare.Score, LinkPredictor.Score(Flat(), Lat, Lon, 10, Lat, B, 10, canopy: atTheEnd).Score, 6);
        // and without terrain data there is nothing to put trees on
        Assert.Equal(LinkPredictor.Score(null, Lat, Lon, 10, Lat, B, 10).Score, LinkPredictor.Score(null, Lat, Lon, 10, Lat, B, 10, canopy: middle).Score, 6);
        // the planner hands it through: a chain across the forest needs no worse links without the canopy than with it
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 20, "B") }, Array.Empty<GraphLinkInput>());
        var free = LinkPredictor.Predict(g, Flat(), Lat, Lon + East(10), 10, 2).Min(l => l.Score);
        var under = LinkPredictor.Predict(g, Flat(), Lat, Lon + East(10), 10, 2, canopy: (_, lon) => lon > Lon + East(3) && lon < Lon + East(7) ? 20 : 0).Single(l => l.NodeId == 1).Score;
        Assert.True(under > free);
    }

    // ── the link budget ──

    [Fact]
    public void TheLinkBudgetTurnsPowerCableAndModemSettingIntoDecibelsOfMargin()
    {
        Assert.Equal(-124.5, LinkBudget.SensitivityDbm(7, 125), 1);                 // the data sheet figures
        Assert.Equal(-137.0, LinkBudget.SensitivityDbm(12, 125), 1);
        Assert.Equal(-124.0, LinkBudget.ReferenceSensitivityDbm, 1);                // SF8 at 250 kHz, the mesh the model was fitted on
        Assert.Equal(15, LinkBudget.PlausibleMarginDb);
        Assert.Equal(15, LinkBudget.MarginDb(LinkPredictor.PlausibleScore));        // "plausible" starts at 15 dB of margin
        Assert.Equal(0, LinkBudget.MarginDb(LinkPredictor.PossibleScore));          // and at 0 dB links practically end

        var plain = new LinkSettings();
        Assert.Equal(0, LinkBudget.OffsetDb(plain, true, false), 6);                // the reference setup changes nothing
        // a link works in both directions: more power at one end does not help it, less does harm
        Assert.Equal(0, LinkBudget.OffsetDb(plain with { TxPowerDbm = 27 }, true, false), 6);
        Assert.Equal(8, LinkBudget.OffsetDb(plain with { TxPowerDbm = 14 }, true, false), 6);
        Assert.Equal(-5, LinkBudget.OffsetDb(plain with { TxPowerDbm = 27 }, true, true), 6);       // both ends new: both stronger
        Assert.Equal(2, LinkBudget.OffsetDb(plain with { CableLossDb = 2 }, true, false), 6);
        Assert.Equal(4, LinkBudget.OffsetDb(plain with { CableLossDb = 2 }, true, true), 6);
        Assert.Equal(0, LinkBudget.OffsetDb(plain with { TxPowerDbm = 14, CableLossDb = 3 }, false, false), 6);   // two existing nodes: their settings are not ours
        // a mesh on LongFast hears 7.5 dB deeper than one on ShortSlow
        Assert.Equal(-7.5, LinkBudget.OffsetDb(plain with { SensitivityDbm = LinkBudget.SensitivityDbm(11, 250) }, true, false), 1);

        // and it reaches the computed links: 8 dB less power, 8 dB less margin on each
        var g = MeshGraph.Build(0, new[] { At(1, 12, "A") }, Array.Empty<GraphLinkInput>());
        var strong = LinkPredictor.Predict(g, null, Lat, Lon, 10, 2, budget: plain).Single();
        var weak = LinkPredictor.Predict(g, null, Lat, Lon, 10, 2, budget: plain with { TxPowerDbm = 14 }).Single();
        Assert.Equal(8, strong.MarginDb - weak.MarginDb, 6);
        Assert.Equal(LinkPredictor.PossibleScore - strong.Score, strong.MarginDb, 6);
    }

    [Fact]
    public void WeakerRadiosNeedMoreNodesForTheSameConnection()
    {
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 90, "B") }, Array.Empty<GraphLinkInput>());
        var strong = LinkRoutePlanner.Plan(g, 1, 2, null, 10, 5, budget: new LinkSettings()).Proposals[0];
        var weak = LinkRoutePlanner.Plan(g, 1, 2, null, 10, 5, budget: new LinkSettings(TxPowerDbm: 14, CableLossDb: 3)).Proposals[0];
        Assert.True(weak.NewNodes > strong.NewNodes, $"{weak.NewNodes} against {strong.NewNodes}");
        Assert.True(weak.AllPlausible);
        Assert.Equal(strong.WeakestReserveDb + LinkBudget.PlausibleMarginDb, strong.WeakestMarginDb);
        Assert.All(strong.Legs, l => Assert.Equal(LinkPredictor.PossibleScore - l.Score, l.MarginDb, 6));
    }

    // ── chains of nodes between two ends ──

    private static GraphNodeInput At(uint id, double eastKm, string name, double northKm = 0) =>
        new(id, name, name, Lat: Lat + northKm / 111.32, Lon: Lon + East(eastKm), PrecisionBits: 32, HeardOverRf: true, LastHeardUtc: T0);
    private static GraphLinkInput Seen(uint a, uint b) => new(a, b, 3f, LinkSources.Traceroute, T0.AddHours(-2), T0.AddHours(-1));

    [Fact]
    public void TwoNodesWithinReachNeedNoNewNode()
    {
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 8, "B") }, Array.Empty<GraphLinkInput>());
        var plan = LinkRoutePlanner.Plan(g, 1, 2, Flat(), 10, 2);
        Assert.InRange(plan.DirectKm, 7.9, 8.1);
        Assert.Equal(LinkLikelihood.Plausible, plan.Direct!.Likelihood);
        var first = plan.Proposals[0];
        Assert.Equal((RouteKind.FewestNodes, 0, 0), (first.Kind, first.NewNodes, first.Relays));
        var leg = Assert.Single(first.Legs);
        Assert.False(leg.Measured);
        Assert.True(leg.ReserveDb > 10);
        Assert.Equal(new[] { "A", "B" }, first.Stops.Select(s => s.Name));
    }

    [Fact]
    public void AcrossALongDistance_AChainOfNewNodesIsProposed_EveryLinkPlausible()
    {
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 90, "B") }, Array.Empty<GraphLinkInput>());
        var plan = LinkRoutePlanner.Plan(g, 1, 2, null, 10, 5);                     // no terrain data: distance alone
        Assert.Equal(LinkLikelihood.Possible, plan.Direct!.Likelihood);             // 90 km: not plausible in one go
        Assert.True(plan.Candidates > 50);
        var lean = plan.Proposals[0];
        Assert.Equal(RouteKind.FewestNodes, lean.Kind);
        Assert.InRange(lean.NewNodes, 1, 4);
        Assert.Equal(lean.NewNodes + 1, lean.Legs.Count);
        Assert.True(lean.AllPlausible);
        Assert.Equal(lean.NewNodes, lean.Relays);
        Assert.Equal(Enumerable.Range(1, lean.NewNodes).Select(k => k.ToString()), lean.Stops.Where(s => s.IsNew).Select(s => s.Name));   // numbered along the way
        Assert.InRange(lean.TotalKm, 90, 110);
        Assert.True(lean.WeakestReserveDb >= 0);

        // more to choose from, each different, and the one with reserve has it on every link for at most two more nodes
        Assert.InRange(plan.Proposals.Count, 2, 4);
        Assert.Equal(plan.Proposals.Count, plan.Proposals.Select(p => string.Join("|", p.Stops.Select(s => $"{s.Lat:0.0000},{s.Lon:0.0000}"))).Distinct().Count());
        if (plan.Proposals.FirstOrDefault(p => p.Kind == RouteKind.BestReserve) is { } roomy)
        {
            Assert.True(roomy.WeakestReserveDb >= lean.WeakestReserveDb);
            Assert.InRange(roomy.NewNodes, lean.NewNodes, lean.NewNodes + LinkRoutePlanner.ReserveNodeBudget);
        }
    }

    [Fact]
    public void ExistingNodesAreUsedWithTheLinksTheyWereObservedWith_AndOneProposalDoesWithoutThem()
    {
        // A and B 50 km apart, X in the middle, both links observed
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 50, "B"), At(3, 25, "X") }, new[] { Seen(1, 3), Seen(3, 2) });
        var plan = LinkRoutePlanner.Plan(g, 1, 2, null, 10, 2);
        var lean = plan.Proposals[0];
        Assert.Equal((0, 1), (lean.NewNodes, lean.Relays));
        Assert.Equal(new[] { "A", "X", "B" }, lean.Stops.Select(s => s.Name));
        Assert.All(lean.Legs, l => Assert.True(l.Measured && l.Snr == 3f));
        Assert.Null(lean.WeakestReserveDb);                                         // nothing computed in it

        var own = plan.Proposals.Single(p => p.Kind == RouteKind.Independent);
        Assert.True(own.NewNodes >= 1);
        Assert.All(own.Stops.Skip(1).SkipLast(1), s => Assert.True(s.IsNew));
        Assert.All(own.Legs, l => Assert.False(l.Measured));

        // an existing node whose links nobody observed is not assumed to connect anything
        var unseen = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 50, "B"), At(3, 25, "X") }, new[] { Seen(3, 9) });
        Assert.DoesNotContain(LinkRoutePlanner.Plan(unseen, 1, 2, null, 10, 2).Proposals[0].Stops, s => s.Name == "X");
    }

    [Fact]
    public void ForestKeepsNewNodesOutOfTheTrees_UnlessTheirAntennaStandsAboveThem()
    {
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 60, "B") }, Array.Empty<GraphLinkInput>());
        // a forest across the middle of the way, 20 km wide
        Func<double, double, bool?> forest = (_, lon) => lon > Lon + East(20) && lon < Lon + East(40);
        var free = LinkRoutePlanner.Plan(g, 1, 2, null, 10, 5).Proposals[0];
        Assert.Contains(free.Stops, s => s.IsNew && forest(s.Lat, s.Lon) == true);   // without the forest the middle is the obvious place
        var wooded = LinkRoutePlanner.Plan(g, 1, 2, null, 10, 5, forest: forest).Proposals[0];
        Assert.DoesNotContain(wooded.Stops, s => s.IsNew && forest(s.Lat, s.Lon) == true);
        Assert.True(wooded.NewNodes >= free.NewNodes);
        Assert.True(wooded.AllPlausible);
        var tall = LinkRoutePlanner.Plan(g, 1, 2, null, 25, 5, forest: forest).Proposals[0];   // a mast above the crowns
        Assert.Equal(free.NewNodes, tall.NewNodes);
    }

    [Fact]
    public void TheEndsOfAConnectionCountWithTwoMetres_UnlessTheirAntennaIsKnown()
    {
        // a low rise between the two ends: at two metres it is in the way, from a mast it is not
        Func<double, double, double?> rise = (_, lon) => Math.Abs(lon - Lon - East(6)) < East(0.4) ? 212 : 200;
        var plain = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 12, "B") }, Array.Empty<GraphLinkInput>());
        var low = LinkRoutePlanner.Plan(plain, 1, 2, rise, 10, 2).Direct!;
        Assert.Equal(LinkPredictor.Score(rise, Lat, Lon, 2, Lat, Lon + East(12), 2).Score, low.Score, 6);
        Assert.Equal(2, LinkRoutePlanner.EndDefaultHeightM);

        var known = MeshGraph.Build(0, new[]
        {
            At(1, 0, "A") with { Antenna = new NodeAntenna(string.Empty, null, 25, string.Empty, null, null), AntennaManual = true },
            At(2, 12, "B") with { Antenna = new NodeAntenna("rundstrahler", 5, 25, "outdoor", null, null), External = true },
        }, Array.Empty<GraphLinkInput>());
        var high = LinkRoutePlanner.Plan(known, 1, 2, rise, 10, 2).Direct!;
        Assert.True(high.Score < low.Score - 5, $"{high.Score:0.0} against {low.Score:0.0}");
        Assert.Equal(LinkPredictor.Score(rise, Lat, Lon, 25, Lat, Lon + East(12), 25, 2, 5).Score, high.Score, 6);
    }

    [Fact]
    public void WithoutTwoPositionsThereIsNothingToPlan()
    {
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), new GraphNodeInput(2, "ohne Position") }, Array.Empty<GraphLinkInput>());
        Assert.Empty(LinkRoutePlanner.Plan(g, 1, 2, null, 10, 2).Proposals);
        Assert.Empty(LinkRoutePlanner.Plan(g, 1, 1, null, 10, 2).Proposals);
        Assert.Empty(LinkRoutePlanner.Plan(g, 1, 77, null, 10, 2).Proposals);
    }
}
