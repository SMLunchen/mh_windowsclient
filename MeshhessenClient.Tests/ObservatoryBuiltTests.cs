using System.Text;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// Buildings around a planned site: the reader of land use and footprints in a vector tile, the height
/// taken for buildings without one, the loss by bearing, the cases on a roof, and what it does to a
/// plan. And the search for more ways between two nodes when the first proposals leave fewer than three.
/// </summary>
public class ObservatoryBuiltTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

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
    private static byte[] Text(string s) => Field(1, Encoding.UTF8.GetBytes(s));
    private static byte[] Int(long v) => Number(4, (ulong)v);
    private static byte[] Double(double v) => Join(Varint(3 << 3 | 1), BitConverter.GetBytes(v));
    private static byte[] Float(float v) => Join(Varint(2 << 3 | 5), BitConverter.GetBytes(v));

    /// <summary>A polygon feature whose first key has the value with the given index (-1: no attribute).</summary>
    private static byte[] Feature(int value, params (int X, int Y)[][] rings)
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
        return Join(value < 0 ? Array.Empty<byte>() : Field(2, Join(Varint(0), Varint((ulong)value))), Number(3, 3), Field(4, geometry.ToArray()));
    }

    private static byte[] Layer(string name, string key, byte[][] values, params byte[][] features) => Field(3, Join(
        Number(15, 2), Field(1, Encoding.UTF8.GetBytes(name)), Join(features.Select(f => Field(2, f)).ToArray()),
        Field(3, Encoding.UTF8.GetBytes(key)), Join(values.Select(v => Field(4, v)).ToArray()), Number(5, 4096)));

    private static (int X, int Y)[] Box(int x0, int y0, int x1, int y1) => new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };

    [Fact]
    public void BuiltUpAreaOfAVectorTileIsRead_DistrictsByNameAreNot()
    {
        // residential in the west, industry in the north-east, and a district name over everything
        byte[] tile = Layer("landuse", "class", new[] { Text("residential"), Text("industrial"), Text("suburb"), Text("retail") },
            Feature(2, Box(0, 0, 4096, 4096)), Feature(0, Box(0, 0, 2048, 4096)), Feature(1, Box(2048, 0, 4096, 2048)), Feature(3, Box(0, 0, 512, 512)));
        var cells = VectorTileBuilt.LandUse(tile)!;
        byte At(int col, int row) => cells[row * 256 + col];
        Assert.Equal(VectorTileBuilt.Residential, At(60, 200));
        Assert.Equal(VectorTileBuilt.Dense, At(200, 60));
        Assert.Equal(0, At(200, 200));                                             // only the district name lies here
        Assert.Equal(VectorTileBuilt.Dense, At(10, 10));                           // retail inside residential: the denser class counts

        Assert.Null(VectorTileBuilt.LandUse(new byte[] { 0x1A, 0x7F, 1, 2 }));     // a layer longer than the data
        Assert.All(VectorTileBuilt.LandUse(Layer("landcover", "class", new[] { Text("residential") }, Feature(0, Box(0, 0, 4096, 4096))))!, c => Assert.Equal(0, c));
    }

    [Fact]
    public void BuildingsOfAVectorTileAreReadWithTheirHeights_FiveMetresMeansNotKnown()
    {
        // heights as the map may write them: whole number, double, float; 5 m is its value for "no height", 0 is no building
        byte[] tile = Layer("building", "render_height", new[] { Int(20), Int(5), Double(12.4), Float(31.6f), Int(0), Int(400) },
            Feature(0, Box(0, 0, 800, 800)), Feature(1, Box(1600, 0, 2400, 800)), Feature(2, Box(0, 1600, 800, 2400)),
            Feature(3, Box(1600, 1600, 2400, 2400)), Feature(4, Box(3200, 0, 4000, 800)), Feature(5, Box(3200, 1600, 4000, 2400)),
            Feature(-1, Box(3200, 3200, 4000, 4000)),                                // no attribute at all
            Feature(1, Box(0, 0, 400, 400)));                                        // an unknown footprint over a known one
        var cells = VectorTileBuilt.Buildings(tile)!;
        byte At(int col, int row) => cells[row * 512 + col];
        Assert.Equal(20, At(80, 80));
        Assert.Equal(20, At(20, 20));                                              // the known height stays under the unknown footprint
        Assert.Equal(VectorTileBuilt.UnknownHeight, At(250, 50));
        Assert.Equal(12, At(50, 250));
        Assert.Equal(32, At(250, 250));
        Assert.Equal(0, At(450, 50));                                              // height 0: nothing above the ground
        Assert.Equal(VectorTileBuilt.MaxKnownHeightM, At(450, 250));               // capped
        Assert.Equal(VectorTileBuilt.UnknownHeight, At(450, 450));
        Assert.Equal(0, At(150, 150));                                             // between the buildings
    }

    // ── buildings around a site, drawn in metres ──

    /// <summary>The middle of the zoom-14 tile a place lies in: 780 m of the tile in every direction.</summary>
    internal static (double Lat, double Lon) TileCentre(double nearLat, double nearLon)
    {
        var tile = ForestService.TileOf(nearLat, nearLon, BuildingMap.Zoom);
        double n = Math.Pow(2, BuildingMap.Zoom);
        return (Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (tile.Y + 0.5) / n))) * 180 / Math.PI, (tile.X + 0.5) / n * 360 - 180);
    }
    private static (double Lat, double Lon) Centre => TileCentre(50.0, 8.5);
    private static BuildingMap Town(Func<double, double, byte> height) => Town(50.0, 8.5, height);

    /// <summary>One tile of buildings, the one a place lies in: <paramref name="height"/> says for a point
    /// east and north of the middle of the tile, in metres, what stands there (0 nothing, 255 a building
    /// without a height).</summary>
    internal static BuildingMap Town(double nearLat, double nearLon, Func<double, double, byte> height)
    {
        const int size = VectorTileBuilt.BuildingSize;
        var Home = ForestService.TileOf(nearLat, nearLon, BuildingMap.Zoom);
        var (lat0, lon0) = TileCentre(nearLat, nearLon);
        double n = Math.Pow(2, BuildingMap.Zoom), mLon = 111_320.0 * Math.Cos(lat0 * Math.PI / 180);
        var cells = new byte[size * size];
        for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col++)
            {
                double lon = (Home.X + (col + 0.5) / size) / n * 360 - 180;
                double lat = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (Home.Y + (row + 0.5) / size) / n))) * 180 / Math.PI;
                cells[row * size + col] = height((lon - lon0) * mLon, (lat - lat0) * 111_320.0);
            }
        return new BuildingMap(new Dictionary<(int X, int Y), byte[]?> { [Home] = cells });
    }

    [Fact]
    public void ARoofEdgeCostsNothingOnceTheAntennaClearsIt_AndNeverMoreThanTheCap()
    {
        Assert.Equal(0, Clutter.EdgeLossDb(-5, 30));                               // five metres above the roof
        Assert.InRange(Clutter.EdgeLossDb(0, 30), 5.5, 6.5);                       // grazing: the 6 dB of a knife edge
        Assert.Equal(Clutter.MaxLossDb, Clutter.EdgeLossDb(15, 30));               // deep below it
        Assert.True(Clutter.EdgeLossDb(3, 300) < Clutter.EdgeLossDb(3, 30));       // the same roof further away shadows less
    }

    [Fact]
    public void ARowOfHousesShadowsItsSideOnly_UntilTheAntennaStandsAboveIt()
    {
        var (lat, lon) = Centre;
        // a row 20 m high, 40 to 60 m north of the site, 400 m long
        var map = Town((east, north) => north is >= 40 and <= 60 && Math.Abs(east) <= 200 ? (byte)20 : (byte)0);
        var low = Clutter.FromBuildings(map, null, lat, lon, 2)!;
        Assert.True(low.FromBuildings);
        Assert.Null(low.OwnBuildingM);
        Assert.Equal(Clutter.MaxLossDb, low.LossDb(0), 1);
        Assert.Equal(Clutter.MaxLossDb, low.LossDb(40), 1);
        Assert.Equal(Clutter.MaxLossDb, low.LossDb(-40), 1);                       // a bearing may come negative
        Assert.Equal(0, low.LossDb(180), 3);
        Assert.Equal(0, low.LossDb(95), 3);                                        // along the row, past its end
        Assert.InRange(low.ClearBins, 36, 44);                                     // a little more than the southern half
        Assert.InRange(low.MeanDb, 6, 10);

        Assert.InRange(Clutter.FromBuildings(map, null, lat, lon, 19)!.LossDb(0), 7, 12);   // a metre below the eaves
        Assert.Equal(0, Clutter.FromBuildings(map, null, lat, lon, 30)!.MaxDb, 3);          // above the roof

        // outside the loaded tiles nothing can be said
        Assert.Null(Clutter.FromBuildings(map, null, lat + 0.1, lon, 2));
    }

    [Fact]
    public void RoofsCountWithWhatTheyRiseAboveThePath_ARouterOnAHillIsSeenOverThem()
    {
        var (lat, lon) = Centre;
        // a row 20 m high, 200 m north of the site; the antenna at 2 m
        var map = Town((east, north) => north is >= 200 and <= 220 && Math.Abs(east) <= 300 ? (byte)20 : (byte)0);
        var c = Clutter.FromBuildings(map, null, lat, lon, 2)!;
        Assert.Equal(Clutter.MaxLossDb, c.LossDb(0), 1);                           // a station at the same height: behind the row
        Assert.Equal(c.LossDb(0), c.LossDb(0, 0));
        Assert.Equal(0, c.LossDb(0, 0.15), 3);                                     // 8.5° up: the path passes 12 m above the roof
        Assert.InRange(c.LossDb(0, 0.09), 4, 12);                                  // grazing it
        Assert.True(c.LossDb(0, 0.05) > c.LossDb(0, 0.09) && c.LossDb(0, 0.09) > c.LossDb(0, 0.12));
        Assert.Equal(Clutter.MaxLossDb, c.LossDb(0, -0.2), 1);                     // down into a valley: still behind it
        Assert.Equal(0, c.LossDb(180, 0.05), 3);

        // the slope of a path: 300 m higher over 10 km is 0.03, less the curve of the earth
        Assert.Equal(0.03 - 10_000 / (2 * 8_495_000.0), Clutter.TanElevation(100, 2, 400, 2, 10), 6);
        Assert.Equal(0, Clutter.TanElevation(null, 2, 400, 2, 10));
        // by land use the same holds: 9 m of roofs 25 m ahead are below a path that rises by a third
        Func<double, double, byte?> town = (_, _) => VectorTileBuilt.Residential;
        Assert.Equal(Clutter.MaxLossDb, Clutter.LandUseLossDb(town, 50, 8.5, 2, 0));
        Assert.Equal(0, Clutter.LandUseLossDb(town, 50, 8.5, 2, 0, 0.5));
        // the table of a site ends at 14° (0.25); a steeper path takes its last row
        Assert.Equal(Clutter.LandUseLossDb(town, 50, 8.5, 2, 2.5, 0.25), Clutter.FromLandUse(town, 50, 8.5, 2)!.LossDb(0, 0.5), 3);
    }

    [Fact]
    public void ATowerNarrowerThanAStepOfBearingShadowsOnlyItsShare()
    {
        var (lat, lon) = Centre;
        // 100 m high, 9 m wide, 300 m to the east: under two degrees of the view
        var map = Town((east, north) => east is >= 300 and <= 320 && Math.Abs(north) <= 4.5 ? (byte)100 : (byte)0);
        var c = Clutter.FromBuildings(map, null, lat, lon, 10)!;
        Assert.InRange(c.LossDb(90), 0.5, 5);                                      // not the full 20 dB
        Assert.Equal(0, c.LossDb(80), 3);
        Assert.Equal(0, c.LossDb(270), 3);
    }

    [Fact]
    public void OnABuilding_TheAntennaBelowTheRoofIsShadowedAllAround_AboveItTheOwnRoofDoesNotCount()
    {
        var (lat, lon) = Centre;
        // the site on a house of 15 m, 30 m square; a taller one of 25 m joins it in the east
        var map = Town((east, north) => Math.Abs(north) <= 15 ? Math.Abs(east) <= 15 ? (byte)15 : east is > 15 and <= 45 ? (byte)25 : (byte)0 : (byte)0);
        var inside = Clutter.FromBuildings(map, null, lat, lon, 10)!;
        Assert.True(inside.BelowOwnRoof);
        Assert.Equal(15, inside.OwnBuildingM);
        Assert.All(inside.Bins, b => Assert.Equal(Clutter.MaxLossDb, b));

        var onRoof = Clutter.FromBuildings(map, null, lat, lon, 18)!;
        Assert.False(onRoof.BelowOwnRoof);
        Assert.Equal(15, onRoof.OwnBuildingM);
        Assert.Equal(0, onRoof.LossDb(270), 3);                                    // over the own roof to the west: free
        Assert.Equal(Clutter.MaxLossDb, onRoof.LossDb(90), 1);                     // the taller neighbour still stands in the way
        Assert.Equal(0, Clutter.FromBuildings(map, null, lat, lon, 30)!.MaxDb, 3);
    }

    [Fact]
    public void OnASlopeTheSiteLooksOverTheRoofsBelowIt()
    {
        var (lat, lon) = Centre;
        var map = Town((east, north) => north is >= 40 and <= 60 && Math.Abs(east) <= 200 ? (byte)10 : (byte)0);
        Assert.Equal(Clutter.MaxLossDb, Clutter.FromBuildings(map, null, lat, lon, 2)!.LossDb(0), 1);
        // the ground falls 30 m per 100 m towards the north: the row stands 15 m lower than the site
        Func<double, double, double?> slope = (la, _) => 300 - (la - lat) * 111_320.0 * 0.3;
        Assert.Equal(0, Clutter.FromBuildings(map, slope, lat, lon, 2)!.LossDb(0), 3);
        // no ground height at the site itself: level ground, as without a model
        Func<double, double, double?> hole = (la, _) => Math.Abs(la - lat) < 1e-7 ? null : 300 - (la - lat) * 111_320.0 * 0.3;
        Assert.Equal(Clutter.MaxLossDb, Clutter.FromBuildings(map, hole, lat, lon, 2)!.LossDb(0), 1);
    }

    [Fact]
    public void BuildingsWithoutAHeightTakeTheUsualHeightAround_WhereEnoughIsKnown()
    {
        var (lat, lon) = Centre;
        // a town: most footprints without a height, some with 12 and 18 m
        var town = Town((east, north) => Math.Abs(east) > 600 || Math.Abs(north) > 600 ? (byte)0
            : north > 500 ? east < 0 ? (byte)12 : (byte)18 : VectorTileBuilt.UnknownHeight);
        Assert.True(town.TypicalFromMap);
        Assert.Equal(12, town.TypicalHeightM);
        Assert.InRange(town.EstimatedShare, 0.85, 0.95);
        Assert.Equal(12, town.HeightAt(lat, lon));                                 // the site stands on one of them
        Assert.Equal(18, town.HeightAt(lat + 550 / 111_320.0, lon + 0.002));

        // a village: one tall building on record, everything else without: that one does not set the height
        var village = Town((east, north) => Math.Abs(east) <= 9 && north is >= 100 and <= 118 ? (byte)40
            : Math.Abs(east) <= 300 && Math.Abs(north) <= 300 ? VectorTileBuilt.UnknownHeight : (byte)0);
        Assert.False(village.TypicalFromMap);
        Assert.Equal(Clutter.ResidentialHeightM, village.TypicalHeightM);

        // known heights are kept within what a row of houses is: not a garage, not a tower
        Assert.Equal(Clutter.MaxTypicalHeightM, Town((east, north) => Math.Abs(east) <= 300 && Math.Abs(north) <= 300 ? (byte)80 : (byte)0).TypicalHeightM);
        Assert.Equal(Clutter.MinTypicalHeightM, Town((east, north) => Math.Abs(east) <= 300 && Math.Abs(north) <= 300 ? (byte)4 : (byte)0).TypicalHeightM);
        Assert.Equal(0, Town((_, _) => 0).EstimatedShare);
    }

    [Fact]
    public void ByLandUseASiteInATownLosesBelowTheRoofs_AndNothingOutwardsAtItsEdge()
    {
        const double lat = 50.0, lon = 8.5;
        double mLon = 111_320.0 * Math.Cos(lat * Math.PI / 180);
        // residential west of 8.5° E, commerce in a strip further north, open land in the east
        Func<double, double, byte?> use = (la, lo) => la > 50.3 ? null : lo >= lon ? (byte)0 : la > 50.01 ? VectorTileBuilt.Dense : VectorTileBuilt.Residential;
        double inside = lon - 200 / mLon, edge = lon - 10 / mLon;
        Assert.Equal(Clutter.MaxLossDb, Clutter.LandUseLossDb(use, lat, inside, 2, 90));
        Assert.Equal(Clutter.MaxLossDb, Clutter.LandUseLossDb(use, lat, inside, 2, 270));
        // three metres above the nominal roofs of 9 m: the near ones are cleared, the far ones still graze the path
        Assert.InRange(Clutter.LandUseLossDb(use, lat, inside, 12, 270), 1, 5);
        Assert.Equal(0, Clutter.LandUseLossDb(use, lat, inside, 25, 270));         // well above them
        Assert.Equal(0, Clutter.LandUseLossDb(use, lat, edge, 2, 90));             // looking out of the town
        Assert.Equal(Clutter.MaxLossDb, Clutter.LandUseLossDb(use, lat, edge, 2, 270));
        Assert.InRange(Clutter.LandUseLossDb(use, 50.02, inside, 12, 270), 12, 19); // commerce: roofs of 15 m, the antenna below them
        Assert.Equal(0, Clutter.LandUseLossDb(use, 50.4, inside, 2, 270));         // no data
        Assert.Equal(0, Clutter.LandUseLossDb(null, lat, inside, 2, 270));

        var all = Clutter.FromLandUse(use, lat, edge, 2)!;
        Assert.False(all.FromBuildings);
        Assert.InRange(all.ClearBins, 24, 30);                                     // the bearings that leave the town within the first 25 m
        Assert.Null(Clutter.FromLandUse(use, 50.4, inside, 2));
        Assert.Null(Clutter.FromLandUse(null, lat, inside, 2));
    }

    // ── what it does to a plan ──

    private const double Lat = 50.0, Lon = 8.5;
    private static double East(double km) => km / (111.32 * Math.Cos(Lat * Math.PI / 180));
    private static GraphNodeInput At(uint id, double eastKm, string name, double northKm = 0) =>
        new(id, name, name, Lat: Lat + northKm / 111.32, Lon: Lon + East(eastKm), PrecisionBits: 32, HeardOverRf: true, LastHeardUtc: T0);
    private static GraphLinkInput Seen(uint a, uint b) => new(a, b, 3f, LinkSources.Traceroute, T0.AddHours(-2), T0.AddHours(-1));

    [Fact]
    public void TheLinksAndTheCoverageOfAPlannedNodeLoseWhereBuildingsStand()
    {
        var g = MeshGraph.Build(0, new[] { At(1, 0, "Nord", 10), At(2, 0, "Süd", -10) }, Array.Empty<GraphLinkInput>());
        Func<double, double> north = bearing => bearing is < 90 or > 270 ? 15 : 0;
        var free = LinkPredictor.Predict(g, null, Lat, Lon, 2, 2).ToDictionary(l => l.NodeId, l => l.Score);
        var shadowed = LinkPredictor.Predict(g, null, Lat, Lon, 2, 2, clutter: (bearing, _) => north(bearing)).ToDictionary(l => l.NodeId, l => l.Score);
        Assert.Equal(free[1] + 15, shadowed[1], 6);
        Assert.Equal(free[2], shadowed[2], 6);

        var bins = Enumerable.Range(0, SiteClutter.BinCount).Select(k => north(k * 5 + 2.5)).ToArray();
        var open = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 2, 2) }, 40, 60);
        var town = CoverageCalculator.Compute(null, new[] { new CoverageSite(Lat, Lon, 2, 2, Clutter: new SiteClutter(bins, false, null, false)) }, 40, 60);
        Assert.True(town.PlausibleCells < open.PlausibleCells * 0.75);
        // the southern half is as it was, the northern one worse
        int size = open.Size;
        Assert.Equal(open.Scores[(size - 5) * size + size / 2], town.Scores[(size - 5) * size + size / 2], 3);
        Assert.Equal(open.Scores[5 * size + size / 2] + 15, town.Scores[5 * size + size / 2], 3);
    }

    [Fact]
    public void AConnectionKeepsItsNewNodesOutOfBuiltUpArea_UnlessTheirAntennaStandsAboveTheRoofs()
    {
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 60, "B") }, Array.Empty<GraphLinkInput>());
        // a town across the whole corridor, except a strip in the north
        Func<double, double, byte?> use = (la, _) => la > Lat + 6 / 111.32 ? (byte)0 : VectorTileBuilt.Residential;
        var open = LinkRoutePlanner.Plan(g, 1, 2, null, 2, 2).Proposals[0];
        var town = LinkRoutePlanner.Plan(g, 1, 2, null, 2, 2, landUse: use).Proposals[0];
        Assert.All(town.Stops.Where(s => s.IsNew), s => Assert.True(s.Lat > Lat + 5.5 / 111.32));    // every new site in the open strip
        Assert.Contains(open.Stops, s => s.IsNew && s.Lat < Lat + 5.5 / 111.32);
        // with the antenna above the roofs the town does not matter
        var above = LinkRoutePlanner.Plan(g, 1, 2, null, 30, 2, landUse: use).Proposals[0];
        var aboveOpen = LinkRoutePlanner.Plan(g, 1, 2, null, 30, 2).Proposals[0];
        Assert.Equal(aboveOpen.Stops.Select(s => (s.Lat, s.Lon)), above.Stops.Select(s => (s.Lat, s.Lon)));
    }

    // ── more than one way ──

    [Fact]
    public void AChainOverExistingNodesGetsWaysAroundIt_UntilThereAreThree()
    {
        // A and B 50 km apart, X in the middle, both links observed: the leanest way needs no new node
        var g = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 50, "B"), At(3, 25, "X") }, new[] { Seen(1, 3), Seen(3, 2) });
        var plan = LinkRoutePlanner.Plan(g, 1, 2, null, 10, 2);
        Assert.Equal(LinkRoutePlanner.WantedProposals, plan.Proposals.Count);
        Assert.Equal(new[] { "A", "X", "B" }, plan.Proposals[0].Stops.Select(s => s.Name));
        Assert.Equal(3, plan.Proposals.Select(p => string.Join("|", p.Stops.Select(s => $"{s.Lat:0.0000},{s.Lon:0.0000}"))).Distinct().Count());
        var around = plan.Proposals.Last();
        Assert.Equal(RouteKind.Alternative, around.Kind);
        Assert.True(around.AllPlausible);
    }

    [Fact]
    public void WhereNoOtherChainStaysPlausible_AWayAroundWithPossibleLinksIsOffered_AndMarked()
    {
        // new nodes that reach nothing (a hopeless antenna), so only what exists can carry:
        // X and Y each join the two ends by observed links, and the direct link is "possible" by the model
        var nodes = new[] { At(1, 0, "A"), At(2, 50, "B"), At(3, 25, "X", 3), At(4, 25, "Y", -3) };
        var g = MeshGraph.Build(0, nodes, new[] { Seen(1, 3), Seen(3, 2), Seen(1, 4), Seen(4, 2) });
        var plan = LinkRoutePlanner.Plan(g, 1, 2, null, 2, -60);
        Assert.Equal(3, plan.Proposals.Count);
        Assert.Equal(new[] { "X", "Y" }, plan.Proposals.Take(2).Select(p => p.Stops[1].Name).OrderBy(n => n));
        Assert.All(plan.Proposals.Take(2), p => Assert.True(p.AllPlausible));
        var direct = plan.Proposals[2];
        Assert.Equal((RouteKind.Alternative, 0), (direct.Kind, direct.Relays));
        Assert.False(direct.AllPlausible);
        Assert.Equal(LinkLikelihood.Possible, direct.Legs[0].Likelihood);

        // with X alone there are two, and no third is made up
        var two = MeshGraph.Build(0, nodes.Take(3).ToArray(), new[] { Seen(1, 3), Seen(3, 2) });
        Assert.Equal(2, LinkRoutePlanner.Plan(two, 1, 2, null, 2, -60).Proposals.Count);
        // a direct link that carries has nothing to go around
        var near = MeshGraph.Build(0, new[] { At(1, 0, "A"), At(2, 8, "B") }, Array.Empty<GraphLinkInput>());
        Assert.Single(LinkRoutePlanner.Plan(near, 1, 2, null, 2, -60).Proposals);
    }
}
