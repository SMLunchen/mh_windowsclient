using MeshhessenClient.Controls;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using MeshhessenClient.Services.Observatory;
using NodeInfo = MeshhessenClient.Models.NodeInfo;

namespace MeshhessenClient.Tests;

/// <summary>
/// Several nodes on exactly the same spot (issue #128). A node publishes its position with reduced
/// precision; the firmware cuts the low bits off and puts it into the middle of the grid cell, so all
/// nodes of a cell report the same coordinates. The maps drew them one over the other and only the last
/// one could be seen or clicked. Now a spot has one pin that says how many nodes it stands for, and a
/// click lists them. And 0xFFFFFFFF is not a node at all: the broadcast address, which the firmware
/// also writes into a traceroute for a hop it does not know.
/// </summary>
public class NodeStacksTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_stack_{Guid.NewGuid():N}.db");
    private static readonly DateTime T0 = new(2026, 12, 20, 12, 0, 0);

    public void Dispose()
    {
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private static NodeInfo Node(uint id, string shortName, double? lat, double? lon, int heardMinutesAgo = -1, string note = "") => new()
    {
        NodeId = id, Id = $"!{id:x8}", ShortName = shortName, Name = shortName + " long", Latitude = lat, Longitude = lon, Note = note,
        LastSeenDateTime = heardMinutesAgo < 0 ? null : T0.AddMinutes(-heardMinutesAgo),
    };

    // the centre of a 13-bit grid cell near Friedrichshafen, as four nodes of the report sent it
    private const double CellLat = 47.683994, CellLon = 9.463398;

    [Fact]
    public void NodesOfOneGridCell_ShareOnePin_TheOneHeardLastOnTop()
    {
        var nodes = new[]
        {
            Node(1, "MW03", CellLat, CellLon, heardMinutesAgo: 240),
            Node(2, "Floh", CellLat, CellLon, heardMinutesAgo: 300),
            Node(3, "35f7", CellLat, CellLon, heardMinutesAgo: 360),
            Node(4, "StSP", CellLat, CellLon, heardMinutesAgo: 51),
            Node(5, "Solo", 47.70, 9.50, heardMinutesAgo: 5),
            Node(6, "NoGps", null, null, heardMinutesAgo: 1),
        };

        var pins = NodeStacks.Group(nodes);
        Assert.Equal(2, pins.Count);                                             // one pin per spot; no position, no pin
        Assert.Equal(new[] { "StSP", "MW03", "Floh", "35f7" }, pins[0].Select(n => n.ShortName));
        Assert.Equal("StSP +3", NodeStacks.Label(NodeStacks.PinLabel(pins[0][0]), pins[0].Count));
        Assert.Equal("Solo", NodeStacks.Label(NodeStacks.PinLabel(pins[1][0]), pins[1].Count));

        // whichever of the four the click hits: the list is the same
        Assert.Equal(new uint[] { 4, 1, 2, 3 }, NodeStacks.At(nodes[2], nodes).Select(n => n.NodeId));
        Assert.Equal(new uint[] { 5 }, NodeStacks.At(nodes[4], nodes).Select(n => n.NodeId));
        Assert.Equal(new uint[] { 6 }, NodeStacks.At(nodes[5], nodes).Select(n => n.NodeId));
    }

    [Fact]
    public void NodesThatMerelyStandClose_KeepTheirOwnPins()
    {
        // 30 m apart: zooming in separates them, so they are not one spot
        Assert.NotEqual(NodeStacks.PlaceOf(50.100000, 8.600000), NodeStacks.PlaceOf(50.100270, 8.600000));
        // the same cell centre, however it was computed
        Assert.Equal(NodeStacks.PlaceOf(CellLat, CellLon), NodeStacks.PlaceOf(476839940 * 1e-7, 94633980 * 1e-7));
    }

    [Fact]
    public void NeverHeardNodesComeLast_AndTheNoteStaysInTheLabel()
    {
        var stack = NodeStacks.Ordered(new[] { Node(9, "Never", 1, 1), Node(7, "Heard", 1, 1, heardMinutesAgo: 10), Node(8, "Never", 1, 1) });
        Assert.Equal(new uint[] { 7, 8, 9 }, stack.Select(n => n.NodeId));       // both never heard: the lower number first, so the order is fixed
        Assert.Equal("MHR7 (Dach) +1", NodeStacks.Label(NodeStacks.PinLabel(Node(1, "MHR7", 1, 1, note: "Dach")), 2));
        Assert.Equal("!0000000a", NodeStacks.PinLabel(Node(10, "", 1, 1)));
    }

    [Fact]
    public void ValueBoxesOfOneSpot_BecomeOneBox_TheNodesHeardLastSpelledOut()
    {
        // readings of five sensors in one grid cell and one somewhere else
        var readings = new[]
        {
            (Value: "21 °C", Node: Node(1, "S1", CellLat, CellLon, heardMinutesAgo: 50)),
            (Value: "22 °C", Node: Node(2, "S2", CellLat, CellLon, heardMinutesAgo: 10)),
            (Value: "23 °C", Node: Node(3, "S3", CellLat, CellLon, heardMinutesAgo: 30)),
            (Value: "24 °C", Node: Node(4, "S4", CellLat, CellLon, heardMinutesAgo: 20)),
            (Value: "25 °C", Node: Node(5, "S5", CellLat, CellLon, heardMinutesAgo: 40)),
            (Value: "9 °C",  Node: Node(6, "Far", 47.9, 9.9, heardMinutesAgo: 1)),
        };

        var spots = NodeStacks.Group(readings, r => r.Node);
        Assert.Equal(2, spots.Count);
        Assert.Equal(new[] { "S2", "S4", "S3", "S5", "S1" }, spots[0].Select(r => r.Node.ShortName));   // heard last first
        Assert.Equal("9 °C", Assert.Single(spots[1]).Value);

        var shown = spots[0].Take(NodeStacks.MaxBoxSections)
            .Select(r => new MapBoxSection(r.Node.ShortName, new[] { "Temperatur: " + r.Value }, "20.12. 11:50")).ToList();
        string text = NodeStacks.BoxText(shown, "+2 weitere");
        Assert.Equal(
            "S2\nTemperatur: 22 °C\n20.12. 11:50\n\n" +
            "S4\nTemperatur: 24 °C\n20.12. 11:50\n\n" +
            "S3\nTemperatur: 23 °C\n20.12. 11:50\n\n" +
            "+2 weitere", text);

        // a node alone keeps the box it always had
        Assert.Equal("Far\nTemperatur: 9 °C\n20.12. 11:59",
            NodeStacks.BoxText(new[] { new MapBoxSection("Far", new[] { "Temperatur: 9 °C" }, "20.12. 11:59") }, null));
    }

    // ── Observatory ──

    private static GraphNodeInput At(uint id, string name, double lat, double lon) =>
        new(id, name + " long", name, "CLIENT", lat, lon, 13, HeardOverRf: true, LastHeardUtc: T0);

    private static GraphLinkInput Seen(uint observer, uint neighbor) =>
        new(observer, neighbor, -3f, LinkSources.Traceroute, T0.AddHours(-2), T0.AddHours(-1));

    [Fact]
    public void TheObservatoryMap_ListsTheNodesOfASpot_TheBestConnectedOnTop()
    {
        var g = MeshGraph.Build(1, new[]
        {
            At(1, "Own", 50.0, 8.0), At(2, "Hub", CellLat, CellLon), At(3, "Leaf", CellLat, CellLon), At(4, "Quiet", CellLat, CellLon), At(5, "Far", 50.2, 8.2),
        }, new[] { Seen(1, 2), Seen(2, 5), Seen(1, 3) });

        WpfTestApp.Run(() =>
        {
            var view = new ObservatoryMapView();
            view.SetGraph(g, GraphAnalysis.Analyze(g));
            Assert.Equal(new uint[] { 2, 3, 4 }, view.StackAt(3));               // Hub has two partners, Leaf one, Quiet none
            Assert.Equal(new uint[] { 5 }, view.StackAt(5));
            Assert.Empty(view.StackAt(0));

            view.Select(4);                                                       // the selected one comes to the top: its name is the one shown
            Assert.Equal(new uint[] { 4, 2, 3 }, view.StackAt(2));
        });

        Assert.Equal("Hub  ·  Hub long  ·  Client", MeshObservatoryWindow.StackLine(g.Nodes[2]));
    }

    [Fact]
    public void TheBroadcastAddress_IsNotANode()
    {
        const uint unknownHop = 0xFFFFFFFF;
        var g = MeshGraph.Build(1, new[] { At(1, "Own", 50.0, 8.0), At(2, "Relay", 50.1, 8.1), At(unknownHop, "Nobody", 50.2, 8.2) },
            new[] { Seen(1, 2), Seen(2, unknownHop), Seen(unknownHop, 1) });

        Assert.False(g.Nodes.ContainsKey(unknownHop));
        Assert.Equal(new uint[] { 1, 2 }, g.Nodes.Keys.OrderBy(k => k));
        Assert.Single(g.Links);
        Assert.False(MeshGraph.IsNodeId(0));
        Assert.False(MeshGraph.IsNodeId(unknownHop));
        Assert.True(MeshGraph.IsNodeId(0xda8209c7));
    }

    [Fact]
    public void ALinkToTheUnknownHopOfATraceroute_IsNotStored_AndOldOnesAreRemoved()
    {
        var now = DateTime.UtcNow;
        using (var db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = 1 })
        {
            db.UpsertRfLink(observer: 2, neighbor: 0xFFFFFFFF, snr: 4.5f, source: "traceroute", timestamp: now);
            db.UpsertRfLink(observer: 0xFFFFFFFF, neighbor: 3, snr: 4.5f, source: "traceroute", timestamp: now);
            db.UpsertRfLink(observer: 2, neighbor: 3, snr: 4.5f, source: "traceroute", timestamp: now);
            var link = Assert.Single(db.GetObservatoryInputs(7, includeExternal: false, now.AddMinutes(1)).Links);
            Assert.Equal((2u, 3u), (link.Observer, link.Neighbor));
        }

        // a database written by an earlier version holds such rows: they go at the next start
        TestDb.Release(_dbPath);
        using (var con = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_dbPath};"))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO rf_links (observer, neighbor, source, snr, last_seen) VALUES (2, 4294967295, 'traceroute', 3.0, $ts);
INSERT INTO rf_link_obs (observer, neighbor, source, snr, timestamp) VALUES (2, 4294967295, 'traceroute', 3.0, $ts);";
            cmd.Parameters.AddWithValue("$ts", new DateTimeOffset(now).ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
        TestDb.Release(_dbPath);
        using (var db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = 1 })
        {
            var inputs = db.GetObservatoryInputs(7, includeExternal: false, now.AddMinutes(1));
            Assert.Single(inputs.Links);
            Assert.DoesNotContain(inputs.Links, l => l.Observer == 0xFFFFFFFF || l.Neighbor == 0xFFFFFFFF);
        }
    }

    /// <summary>The legend of the map explains and has nothing to switch. It names what is on the map: the
    /// green ring only while environment data is shown, the scale of the neighbour lines only while they
    /// are drawn, the traceroutes only while some are loaded. Raster and vector map draw the same model.</summary>
    [Fact]
    public void The_map_legend_explains_what_is_on_the_map_and_nothing_else()
    {
        static string Loc(string key) => key;
        var none = Array.Empty<(string Color, string Name)>();

        var plain = MapLegendModel.Build(new MapLegendState(false, false, false, none), Loc);
        Assert.Equal("StrLegendTitle", plain.Title);
        Assert.Equal(new[] { "StrLegendNodes", "StrLegendTraceLines" }, plain.Sections.Select(s => s.Title));
        var nodes = plain.Sections[0].Rows;
        Assert.Equal(new[] { "StrLegendNode", "StrLegendOwnPosition", "StrLegendNodeStack" }, nodes.Select(r => r.Text));
        Assert.Equal(LegendRowKind.Sample, nodes[^1].Kind);
        Assert.Equal("ABC +2", nodes[^1].Sample);                               // as the pin of three nodes is labelled
        Assert.Equal(3, plain.Sections[1].Rows.Count);
        Assert.All(plain.Sections[1].Rows, r => Assert.Equal(LegendRowKind.Line, r.Kind));
        Assert.Null(plain.Sections[1].Rows[0].Dash);                            // a normal hop is a solid line
        Assert.NotNull(plain.Sections[1].Rows[1].Dash);

        // environment data on: the green ring is explained, in the ring colour the map draws
        var env = MapLegendModel.Build(new MapLegendState(false, false, true, none), Loc);
        var ring = env.Sections[0].Rows.Single(r => r.Text == "StrLegendNodeEnv");
        Assert.Equal(LegendRowKind.Pin, ring.Kind);
        Assert.Equal(Services.DataColors.Hex(Services.DataColors.MapPinEnvOutline), ring.Ring);
        Assert.NotEqual(ring.Ring, env.Sections[0].Rows[0].Ring);

        // neighbour lines: one scale, by SNR or by age
        var snr = MapLegendModel.Build(new MapLegendState(true, false, false, none), Loc).Sections.Single(s => s.Title == "StrMapSecNeighbors");
        Assert.Equal(3, snr.Rows.Single().Stops!.Count);
        Assert.Equal("+10 dB", snr.Rows.Single().Right);
        var age = MapLegendModel.Build(new MapLegendState(true, true, false, none), Loc).Sections.Single(s => s.Title == "StrMapSecNeighbors");
        Assert.Equal(2, age.Rows.Single().Stops!.Count);
        Assert.Equal("24 h", age.Rows.Single().Right);

        // traceroutes: colour and name of each, no more
        var routes = MapLegendModel.Build(new MapLegendState(false, false, false, new[] { ("#00B0FF", "DTGT (27.12 14:30)"), ("#FF9100", "ABC") }), Loc);
        var list = routes.Sections.Single(s => s.Title == "StrMapTracerouteBtn");
        Assert.Equal(new[] { "DTGT (27.12 14:30)", "ABC" }, list.Rows.Select(r => r.Text));
        Assert.All(list.Rows, r => Assert.Equal(LegendRowKind.Dot, r.Kind));
        Assert.Equal("#00B0FF", list.Rows[0].Color);

        // shown unless the user hid it
        Assert.True(new Services.AppSettings().MapLegendVisible);
    }
}
