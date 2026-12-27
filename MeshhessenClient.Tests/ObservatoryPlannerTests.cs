using MeshhessenClient.Services;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The computed part of the observatory: link prediction, coverage and the planned node. The model gives
/// classes, not levels; these tests pin how the classes react to distance, terrain, antenna height and gain.
/// </summary>
public class ObservatoryPlannerTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private const double Lat = 50.0, Lon = 8.5;
    /// <summary>Degrees of longitude for a distance in km at the test latitude.</summary>
    private static double East(double km) => km / (111.32 * Math.Cos(Lat * Math.PI / 180));

    private static Func<double, double, double?> Flat(double h = 200) => (_, _) => h;
    /// <summary>A ridge running north to south at a given distance east of the origin.</summary>
    private static Func<double, double, double?> Ridge(double atKm, double heightM, double widthKm = 0.6) =>
        (_, lon) => Math.Abs((lon - Lon) - East(atKm)) < East(widthKm) / 2 ? 200 + heightM : 200;

    [Fact]
    public void TheScoreGrowsWithDistance_AndAClassFollows()
    {
        var near = LinkPredictor.Score(Flat(), Lat, Lon, 8, Lat, Lon + East(5), 8);
        var far  = LinkPredictor.Score(Flat(), Lat, Lon, 8, Lat, Lon + East(60), 8);
        Assert.InRange(near.DistanceKm, 4.9, 5.1);
        Assert.True(near.Score < far.Score);
        Assert.Equal(LinkLikelihood.Plausible, LinkPredictor.Classify(near.Score));
        Assert.Equal(LinkLikelihood.Unlikely, LinkPredictor.Classify(far.Score));       // 60 km over level ground: the earth is in the way
        Assert.Equal(LinkLikelihood.Possible, LinkPredictor.Classify(50));
    }

    [Fact]
    public void ARidgeInThePathCosts_AndAHigherAntennaWinsSomeOfItBack()
    {
        var open  = LinkPredictor.Score(Flat(), Lat, Lon, 8, Lat, Lon + East(10), 8);
        var ridge = LinkPredictor.Score(Ridge(5, 60), Lat, Lon, 8, Lat, Lon + East(10), 8);
        var mast  = LinkPredictor.Score(Ridge(5, 60), Lat, Lon, 40, Lat, Lon + East(10), 40);
        Assert.InRange(open.TerrainLossDb, 0, 6);                               // level ground still grazes the Fresnel zone of antennas at 8 m
        Assert.True(ridge.TerrainLossDb > 15, $"ridge loss {ridge.TerrainLossDb:0.0} dB");
        Assert.True(mast.TerrainLossDb < ridge.TerrainLossDb - 5);
        Assert.True(ridge.Score > open.Score + 15);
    }

    [Fact]
    public void ANarrowRidgeOnALongPathIsNotMissed()
    {
        // 40 km with a 300 m wide ridge: the client's 24 fixed samples (one every 1.7 km) can step over it.
        var s = LinkPredictor.Score(Ridge(23.4, 120, 0.3), Lat, Lon, 8, Lat, Lon + East(40), 8);
        Assert.True(s.TerrainLossDb > 20, $"loss {s.TerrainLossDb:0.0} dB");
    }

    [Fact]
    public void GainLowersTheScore_AndWithoutTerrainOnlyDistanceCounts()
    {
        var plain = LinkPredictor.Score(Flat(), Lat, Lon, 8, Lat, Lon + East(8), 8);
        var yagi  = LinkPredictor.Score(Flat(), Lat, Lon, 8, Lat, Lon + East(8), 8, gain1Dbi: 8);
        Assert.Equal(plain.Score - 6, yagi.Score, 6);
        var blind = LinkPredictor.Score(null, Lat, Lon, 8, Lat, Lon + East(8), 8);
        Assert.Equal(0, blind.TerrainLossDb);
        Assert.Equal(30 * Math.Log10(blind.DistanceKm), blind.Score, 6);
    }

    [Fact]
    public void Predict_UsesKnownAntennas_SkipsNodesWithoutPosition_AndMarksCoarseOnes()
    {
        var g = MeshGraph.Build(0, new[]
        {
            new GraphNodeInput(1, "nah", Lat: Lat, Lon: Lon + East(4), PrecisionBits: 32),
            new GraphNodeInput(2, "grob", Lat: Lat, Lon: Lon + East(6), PrecisionBits: 13),
            new GraphNodeInput(3, "ohne Position"),
            new GraphNodeInput(4, "weit", Lat: Lat + 3, Lon: Lon, PrecisionBits: 32),
            new GraphNodeInput(5, "Mast", Lat: Lat, Lon: Lon + East(10), PrecisionBits: 32, External: true,
                Antenna: new NodeAntenna("rundstrahler", 8, 40, "Mast", null, null)),
            new GraphNodeInput(6, "Dach", Lat: Lat, Lon: Lon - East(10), PrecisionBits: 32),
        }, Array.Empty<GraphLinkInput>());
        var links = LinkPredictor.Predict(g, Ridge(5, 60), Lat, Lon, 8, 2);
        Assert.Equal(new uint[] { 1, 2, 5, 6 }, links.Select(l => l.NodeId).OrderBy(x => x));
        Assert.True(links.Single(l => l.NodeId == 2).PositionCoarse);
        Assert.False(links.Single(l => l.NodeId == 1).PositionCoarse);
        Assert.Equal(1u, links[0].NodeId);                                       // best first
        // behind the ridge at the same distance: the node with the high mast and the good antenna scores better than a roof would
        var behind = LinkPredictor.Score(Ridge(5, 60), Lat, Lon, 8, Lat, Lon + East(10), 8);
        Assert.True(links.Single(l => l.NodeId == 5).Score < behind.Score - 6);
    }

    [Fact]
    public void ADirectionalAntennaLosesAwayFromItsMainDirection_UpToTheFrontToBackRatio()
    {
        Assert.Equal(0, AntennaPattern.LossDb(60, 90, 90));                       // in the main direction
        Assert.Equal(3, AntennaPattern.LossDb(60, 90, 120), 6);                   // half the beam width off: 3 dB, by definition
        Assert.Equal(3, AntennaPattern.LossDb(60, 90, 60), 6);
        Assert.Equal(12, AntennaPattern.LossDb(60, 90, 150), 6);                  // one beam width off
        Assert.Equal(20, AntennaPattern.LossDb(60, 90, 270), 6);                  // the back of a 60° beam
        Assert.Equal(new[] { 15.0, 15.0, 20.0, 25.0, 25.0 }, new[] { 120.0, 90.0, 60.0, 30.0, 10.0 }.Select(AntennaPattern.FrontToBackFor));   // a narrower beam has a deeper back
        Assert.Equal(3, AntennaPattern.LossDb(40, 350, 10), 6);                   // across north
        Assert.Equal(0, AntennaPattern.LossDb(null, 90, 270));                    // no beam width: all around
        Assert.Equal(0, AntennaPattern.LossDb(60, null, 270));                    // direction not known: all around
        Assert.Equal(0, AntennaPattern.LossDb(360, 90, 270));                     // a full circle is no direction

        Assert.Equal(0, AntennaPattern.Bearing(Lat, Lon, Lat + 0.1, Lon), 6);
        Assert.InRange(AntennaPattern.Bearing(Lat, Lon, Lat, Lon + 0.1), 89.9, 90.1);
        Assert.Equal(180, AntennaPattern.Bearing(Lat, Lon, Lat - 0.1, Lon), 6);
        Assert.InRange(AntennaPattern.Bearing(Lat, Lon, Lat, Lon - 0.1), 269.9, 270.1);
        Assert.Equal(new[] { 0, 1, 8, 15, 0 }, new[] { 0.0, 22.5, 180, 337.5, 350 }.Select(AntennaPattern.CompassPoint));

        // the gain of a node towards another point: what was entered, less the pattern
        Assert.Equal(LinkPredictor.ReferenceGainDbi, LinkPredictor.GainTowards(null, Lat, Lon, Lat, Lon + 1));
        var omni = new NodeAntenna("rundstrahler", 6, 12, "outdoor", null, null);
        Assert.Equal(6, LinkPredictor.GainTowards(omni, Lat, Lon, Lat - 1, Lon));
        var yagi = new NodeAntenna("richtantenne", 12, 12, "outdoor", 30, 0);     // points north
        Assert.Equal(12, LinkPredictor.GainTowards(yagi, Lat, Lon, Lat + 1, Lon), 6);
        Assert.Equal(12 - AntennaPattern.FrontToBackFor(30), LinkPredictor.GainTowards(yagi, Lat, Lon, Lat - 1, Lon), 6);
    }

    [Fact]
    public void TheCoverageOfADirectionalAntennaReachesFurtherWhereItPoints()
    {
        // 10 dBi towards the east, 60° wide, no terrain; 2 km per cell, the site in the middle
        var beam = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 8, 10, 0, BeamAngle: 60, Orientation: 90) }, radiusKm: 60, size: 60);
        var omni = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 8, 10) }, radiusKm: 60, size: 60);
        int east = 30 * 60 + 45, west = 30 * 60 + 14;
        Assert.InRange(beam.Scores[east] - omni.Scores[east], -0.1, 0.1);         // where it points: the full gain
        Assert.InRange(beam.Scores[west] - omni.Scores[west], AntennaPattern.FrontToBackFor(60) - 0.1, AntennaPattern.FrontToBackFor(60) + 0.1);
        int Half(CoverageRaster r, bool eastHalf) { int n = 0; for (int j = 0; j < 60; j++) for (int i = eastHalf ? 30 : 0; i < (eastHalf ? 60 : 30); i++) if (r.Cells[j * 60 + i] == 2) n++; return n; }
        Assert.True(Half(beam, true) > 3 * Half(beam, false), $"east {Half(beam, true)} against west {Half(beam, false)}");
        Assert.True(beam.PlausibleCells < omni.PlausibleCells);                   // the same gain all around would be more
    }

    [Fact]
    public void Predict_CountsWhereADirectionalAntennaPoints_AtTheNodeAndAtTheSite()
    {
        NodeAntenna West(double gain = 10) => new("richtantenne", gain, 8, "outdoor", 40, 270);
        var g = MeshGraph.Build(0, new[]
        {
            new GraphNodeInput(1, "zeigt her", Lat: Lat, Lon: Lon + East(20), PrecisionBits: 32, External: true, Antenna: West()),
            new GraphNodeInput(2, "zeigt weg", Lat: Lat, Lon: Lon - East(20), PrecisionBits: 32, External: true, Antenna: West()),
        }, Array.Empty<GraphLinkInput>());
        double f = AntennaPattern.FrontToBackFor(40);
        var links = LinkPredictor.Predict(g, null, Lat, Lon, 8, 2);
        Assert.InRange(links.Single(l => l.NodeId == 2).Score - links.Single(l => l.NodeId == 1).Score, f - 0.2, f + 0.2);
        // the site's own antenna pointing east as well: the node behind it loses twice
        var aimed = LinkPredictor.Predict(g, null, Lat, Lon, 8, 10, beamAngle: 40, orientation: 90);
        Assert.InRange(aimed.Single(l => l.NodeId == 2).Score - aimed.Single(l => l.NodeId == 1).Score, 2 * f - 0.3, 2 * f + 0.3);
        Assert.Equal(1u, aimed[0].NodeId);
    }

    [Fact]
    public void APlannedDirectionalAntenna_OnlyLinksWhereItPoints()
    {
        // two nodes 25 km east and west of the site: 10 dBi all around reaches both, the same gain aimed east only one
        var nodes = new[]
        {
            new GraphNodeInput(1, "Ost", Lat: Lat, Lon: Lon + East(25), PrecisionBits: 32, HeardOverRf: true),
            new GraphNodeInput(2, "West", Lat: Lat, Lon: Lon - East(25), PrecisionBits: 32, HeardOverRf: true),
        };
        var all = MeshPlanner.Evaluate(0, nodes, Array.Empty<GraphLinkInput>(), new PlannedNode(Lat, Lon, 10, 10, "ROUTER"), null, 3, T0);
        Assert.Equal(2, all.Links.Count(l => l.Likelihood == LinkLikelihood.Plausible));
        var aimed = MeshPlanner.Evaluate(0, nodes, Array.Empty<GraphLinkInput>(), new PlannedNode(Lat, Lon, 10, 10, "ROUTER", BeamAngle: 60, Orientation: 90), null, 3, T0);
        Assert.Equal(new uint[] { 1 }, aimed.Links.Where(l => l.Likelihood == LinkLikelihood.Plausible).Select(l => l.NodeId));
        Assert.Equal(LinkLikelihood.Possible, aimed.Links.Single(l => l.NodeId == 2).Likelihood);
        Assert.Single(aimed.After.Nodes[MeshPlanner.PlannedNodeId].Partners);
    }

    [Fact]
    public void Coverage_IsADiscOnLevelGround_AndARidgeCastsAShadow()
    {
        var open = CoverageCalculator.Compute(Flat(), Lat, Lon, 8, 2, radiusKm: 30, size: 60);
        var ridge = CoverageCalculator.Compute(Ridge(4, 80, 1.0), Lat, Lon, 8, 2, radiusKm: 30, size: 60);
        Assert.True(open.PlausibleCells > 300);
        Assert.Equal(2, open.Cells[30 * 60 + 31]);                               // right next to the site
        Assert.Equal(0, open.Cells[0]);                                          // the corner lies outside the radius
        // east of the ridge fewer cells are plausible than without it; west of it nothing changes
        int East2(CoverageRaster r) { int n = 0; for (int j = 0; j < 60; j++) for (int i = 42; i < 60; i++) if (r.Cells[j * 60 + i] == 2) n++; return n; }
        int West2(CoverageRaster r) { int n = 0; for (int j = 0; j < 60; j++) for (int i = 0; i < 18; i++) if (r.Cells[j * 60 + i] == 2) n++; return n; }
        Assert.True(East2(ridge) < East2(open) / 2, $"east: {East2(ridge)} against {East2(open)}");
        Assert.Equal(West2(open), West2(ridge));
        Assert.InRange(open.CellKm2, 0.9, 1.1);                                  // 60 km across 60 cells
        var blind = CoverageCalculator.Compute(null, Lat, Lon, 8, 2, radiusKm: 30, size: 60);
        Assert.False(blind.WithTerrain);
        Assert.True(blind.PlausibleCells >= open.PlausibleCells);
    }

    [Fact]
    public void ANodeThatDemonstrablyReachesFar_GetsItsCoverageAlignedWithThat()
    {
        // a router observed with partners 60 to 80 km away: the bare model calls that "possible" at best
        GraphNodeInput N(uint id, double kmEast, int bits = 32) => new(id, $"N{id}", Lat: Lat, Lon: Lon + East(kmEast), PrecisionBits: bits);
        GraphLinkInput L(uint o, uint n) => new(o, n, 1f, LinkSources.MapGateway, T0, T0);
        var g = MeshGraph.Build(0, new[] { N(1, 0), N(2, 60), N(3, 70), N(4, 80), N(5, 5), N(6, 75, bits: 13) },
            new[] { L(1, 2), L(1, 3), L(1, 4), L(1, 5), L(1, 6) });
        var cal = LinkPredictor.Calibrate(g, g.Nodes[1], null);
        Assert.Equal(4, cal.Links);                                              // the partner with the coarse position is left out
        Assert.InRange(cal.FarthestKm, 79, 81);
        Assert.InRange(cal.OffsetDb, 7, 10);                                     // the middle link: 30·log10(60) = 53.3, eight dB over "plausible"
        Assert.False(cal.HeightRaised);                                          // without terrain there is no height to fit
        Assert.Equal(LinkPredictor.DefaultHeightM, cal.HeightM);
        // a node with too few links is left as the model has it, and no node is ever marked down
        Assert.Equal(0, LinkPredictor.Calibrate(g, g.Nodes[5], null).OffsetDb);
        var near = MeshGraph.Build(0, new[] { N(1, 0), N(2, 3), N(3, 4), N(4, 5) }, new[] { L(1, 2), L(1, 3), L(1, 4) });
        Assert.Equal(0, LinkPredictor.Calibrate(near, near.Nodes[1], null).OffsetDb);
        // and however far the links reach, the correction has an end
        var extreme = MeshGraph.Build(0, new[] { N(1, 0), N(2, 300), N(3, 310), N(4, 320) }, new[] { L(1, 2), L(1, 3), L(1, 4) });
        Assert.Equal(LinkPredictor.MaxCalibrationDb, LinkPredictor.Calibrate(extreme, extreme.Nodes[1], null).OffsetDb);

        var bare = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 8, 2) }, radiusKm: 60, size: 60);
        var aligned = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 8, 2, cal.OffsetDb) }, radiusKm: 60, size: 60);
        Assert.True(aligned.PlausibleCells > bare.PlausibleCells * 2, $"{aligned.PlausibleCells} against {bare.PlausibleCells}");
    }

    [Fact]
    public void LinksAcrossAHillTheModelSeesInTheWay_AreExplainedByAHigherSite_NotByABlanketBonus()
    {
        // The reported position lies behind a 70 m rise one kilometre to the east; the node nevertheless
        // has three links eastwards. A blurred position does that: the real site is up on the rise.
        GraphNodeInput N(uint id, double kmEast) => new(id, $"N{id}", Lat: Lat, Lon: Lon + East(kmEast), PrecisionBits: 32);
        GraphLinkInput L(uint o, uint n) => new(o, n, 1f, LinkSources.OwnReception, T0, T0);
        var g = MeshGraph.Build(0, new[] { N(1, 0), N(2, 12), N(3, 16), N(4, 20) }, new[] { L(1, 2), L(1, 3), L(1, 4) });
        var rise = Ridge(1, 70, 0.4);
        var low = LinkPredictor.Score(rise, Lat, Lon, 8, Lat, Lon + East(16), 8);
        Assert.True(low.TerrainLossDb > 15, $"loss {low.TerrainLossDb:0.0} dB");

        var cal = LinkPredictor.Calibrate(g, g.Nodes[1], rise);
        Assert.True(cal.HeightRaised);
        Assert.InRange(cal.HeightM, 40, 130);
        Assert.True(cal.OffsetDb < 3, $"offset {cal.OffsetDb:0.0} dB");           // the height explains it: no bonus in every direction on top
        // the lowest height that makes the middle link plausible, not the highest on the list
        Assert.True(LinkPredictor.Score(rise, Lat, Lon, cal.HeightM, Lat, Lon + East(16), 8).Score <= LinkPredictor.PlausibleScore);
        double lower = LinkPredictor.CalibrationHeightsM.Last(h => h < cal.HeightM);
        Assert.True(LinkPredictor.Score(rise, Lat, Lon, lower, Lat, Lon + East(16), 8).Score > LinkPredictor.PlausibleScore);
        // on open ground nothing is raised
        Assert.False(LinkPredictor.Calibrate(g, g.Nodes[1], Flat()).HeightRaised);
        // the raster knows where its sites are and how far it was computed
        var raster = CoverageCalculator.Compute(rise, new[] { new CoverageSite(Lat, Lon, cal.HeightM, 2, cal.OffsetDb) }, radiusKm: 30, size: 60);
        var site = Assert.Single(raster.SiteCells);
        Assert.InRange(site.X, 29, 30);
        Assert.InRange(raster.RadiusCells, 29, 31);
    }

    [Fact]
    public void SeveralSitesGiveOneSurface_ThatHoldsEachOfThem()
    {
        var a = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 8, 2) }, radiusKm: 30, size: 60);
        var both = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 8, 2), new CoverageSite(Lat, Lon + East(50), 8, 2) }, radiusKm: 30, size: 80);
        Assert.True(both.PlausibleCells * both.CellKm2 > 1.8 * a.PlausibleCells * a.CellKm2);   // two discs that do not touch
        Assert.True(both.WorldSpan > a.WorldSpan * 1.5);
        Assert.Empty(CoverageCalculator.Compute(null, Array.Empty<CoverageSite>()).Cells);
    }

    [Fact]
    public void APlannedNodeBetweenTwoGroups_JoinsThem_AndTakesAwayADependency()
    {
        // our side: Me - R1 - X, Y (R1 carries two nodes). An island 14 km east: I1 - I2.
        const uint me = 1, r1 = 2, x = 3, y = 4, i1 = 10, i2 = 11;
        GraphNodeInput N(uint id, double kmEast, double kmNorth = 0) =>
            new(id, $"N{id}", Lat: Lat + kmNorth / 111.32, Lon: Lon + East(kmEast), PrecisionBits: 32, HeardOverRf: true);
        GraphLinkInput L(uint o, uint n) => new(o, n, 2f, LinkSources.NeighborInfo, T0, T0);
        var nodes = new[] { N(me, 0), N(r1, 3), N(x, 6, 1), N(y, 6, -1), N(i1, 20), N(i2, 22) };
        var links = new[] { L(me, r1), L(r1, me), L(x, r1), L(y, r1), L(i1, i2), L(i2, i1) };

        // a hill in the east hides the island from everybody; the planned node stands on it
        var plan = new PlannedNode(Lat, Lon + East(13), 15, 5, "ROUTER");
        var result = MeshPlanner.Evaluate(me, nodes, links, plan, Flat(), hopLimit: 3, T0);

        Assert.True(result.WithTerrain);
        Assert.Contains(result.Links, l => l.NodeId == i1 && l.Likelihood == LinkLikelihood.Plausible);
        Assert.Equal(new uint[] { i1, i2 }, result.NewlyReachable);              // the island gets a path to us
        Assert.Contains(MeshPlanner.PlannedNodeId, result.After.Nodes.Keys);
        Assert.DoesNotContain(MeshPlanner.PlannedNodeId, result.Before.Nodes.Keys);
        Assert.All(result.After.Links.Where(l => l.Observer == MeshPlanner.PlannedNodeId), l => Assert.Equal(LinkSources.Planned, l.Evidence));
        // X and Y hung on R1 alone; the planned node hears them too, so R1 is no longer the only way
        Assert.Contains(r1, result.SummaryBefore.Critical.Select(c => c.Id));
        Assert.Contains(r1, result.NoLongerCritical);
        Assert.True(result.SummaryAfter.ReachableFromOwn > result.SummaryBefore.ReachableFromOwn);
    }

    [Fact]
    public void APlannedNodeThatReachesNobody_ChangesNothing()
    {
        var nodes = new[] { new GraphNodeInput(1, "A", Lat: Lat, Lon: Lon, PrecisionBits: 32), new GraphNodeInput(2, "B", Lat: Lat, Lon: Lon + East(3), PrecisionBits: 32) };
        var links = new[] { new GraphLinkInput(1, 2, 1f, LinkSources.OwnReception, T0, T0) };
        var result = MeshPlanner.Evaluate(1, nodes, links, new PlannedNode(Lat + 2.5, Lon, 8, 2, "CLIENT"), Flat(), 3, T0);
        Assert.Empty(result.NewlyReachable);
        Assert.Empty(result.NoLongerCritical);
        Assert.DoesNotContain(result.Links, l => l.Likelihood == LinkLikelihood.Plausible);
    }
}
