using System.Net;
using System.Net.Http;
using System.Text;
using MeshhessenClient.Services;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The local store for the optional online source and the query that feeds the graph. Two things must
/// hold: downloading the same entry twice is not a second observation, and the online data never ends
/// up in the tables the rest of the client reads its own evidence from.
/// </summary>
public class ObservatoryStoreTests : IDisposable
{
    private const uint Me = 0x11, A = 0xA1, B = 0xB2, C = 0xC3;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_obs_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;
    private readonly DateTime _now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    public ObservatoryStoreTests() => _db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = Me };

    public void Dispose()
    {
        _db.Dispose();
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private static long Unix(DateTime t) => (long)(t - DateTime.UnixEpoch).TotalSeconds;

    private string File1(DateTime linkTime, double snr = -5) => """
        {
          "@A@": {"longName":"Alpha Gateway","shortName":"ALF","hwModel":"RAK4631","role":"CLIENT_BASE",
                    "latitude":501000000,"longitude":86000000,"precision":15,"lastPosition":@T@,
                    "neighbors":{"@B@":{"snr":@SNR@,"rssi":-101,"src":"gw","updated":@T@}}},
          "@B@": {"longName":"Bravo","shortName":"BRV","hwModel":"T1000","role":"CLIENT_MUTE",
                    "latitude":502000000,"longitude":87000000,"precision":32,"lastPosition":@T@}
        }
        """.Replace("@A@", A.ToString()).Replace("@B@", B.ToString()).Replace("@T@", Unix(linkTime).ToString())
           .Replace("@SNR@", snr.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private MeshMapSnapshot Snap(string json) => MeshMapSnapshot.Parse(Encoding.UTF8.GetBytes(json), _now);

    [Fact]
    public void TheSameEntryDownloadedTwice_IsOneObservation_AFresherOneIsASecond()
    {
        _db.StoreMapSnapshot("map", Snap(File1(_now.AddHours(-3), -5)), _now);
        _db.StoreMapSnapshot("map", Snap(File1(_now.AddHours(-3), -5)), _now.AddMinutes(30));
        var once = Assert.Single(_db.GetObservatoryInputs(7, includeExternal: true, _now.AddHours(1)).Links);
        Assert.Equal(1, once.Samples);

        _db.StoreMapSnapshot("map", Snap(File1(_now.AddHours(-1), -9)), _now.AddHours(1));
        var twice = Assert.Single(_db.GetObservatoryInputs(7, true, _now.AddHours(1)).Links);
        Assert.Equal(2, twice.Samples);
        Assert.Equal(-9f, twice.Snr);
        Assert.Equal(_now.AddHours(-3), twice.FirstSeenUtc);
        Assert.Equal(_now.AddHours(-1), twice.LastSeenUtc);
        Assert.Equal(LinkSources.MapGateway, twice.Evidence);
        Assert.Equal((A, B), (twice.Observer, twice.Neighbor));
    }

    [Fact]
    public void OnlineDataStaysOutOfTheClientsOwnEvidence()
    {
        _db.StoreMapSnapshot("map", Snap(File1(_now.AddHours(-1))), _now);
        Assert.Empty(_db.GetRfNeighbors(A, 30, new Dictionary<uint, string>()));                      // the "real RF neighbours" table reads rf_links only
        var off = _db.GetObservatoryInputs(7, includeExternal: false, _now);
        Assert.Empty(off.Links);
        Assert.Empty(off.Nodes);
        Assert.Equal(1, off.ExternalLinks);                           // but the window can say that there is something
        Assert.NotNull(off.LastImportUtc);

        _db.ClearExternalData("map");
        var cleared = _db.GetObservatoryInputs(7, true, _now);
        Assert.Empty(cleared.Links);
        Assert.Equal(0, cleared.ExternalLinks);
        Assert.Null(cleared.LastImportUtc);
    }

    [Fact]
    public void OwnRecordsAndTheOnlineSource_ComeTogetherInTheGraph()
    {
        _db.InsertPacketRx(A, 1, _now.AddHours(-2), 4f, -90, hopCount: 0, wantAck: false, viaMqtt: false, rxNode: Me);
        _db.InsertPacketRx(C, 2, _now.AddHours(-2), 0f, 0, hopCount: 3, wantAck: false, viaMqtt: true, rxNode: Me);
        _db.UpsertRfLink(Me, A, 4f, "rx", _now.AddHours(-2));
        _db.UpsertRfLink(A, C, -8f, "traceroute", _now.AddHours(-5));
        _db.UpsertRfLink(A, C, -6f, "traceroute", _now.AddHours(-4));
        _db.UpsertRfLink(C, B, null, "neighborinfo", _now.AddHours(-4));     // reported without a reading: left out
        _db.InsertNodePosition(C, 50.3, 8.8, null, null, null, Unix(_now.AddHours(-6)));
        _db.StoreMapSnapshot(MeshMapImportService.SourceId, Snap(File1(_now.AddHours(-1))), _now);

        var inputs = _db.GetObservatoryInputs(7, includeExternal: true, _now);
        var g = MeshGraph.Build(Me, inputs.Nodes, inputs.Links);

        Assert.Equal(3, g.Edges.Count);                               // Me-A, A-C, A-B
        var ac = g.Links.Single(l => l.Observer == A && l.Neighbor == C);
        Assert.Equal(2, ac.Samples);
        Assert.Equal(_now.AddHours(-5), ac.FirstSeenUtc);
        Assert.DoesNotContain(g.Links, l => l.Evidence == LinkSources.NeighborInfo);
        Assert.True(g.Nodes[A].HeardOverRf);
        Assert.Equal("Alpha Gateway", g.Nodes[A].Name);               // the name only the map knows
        Assert.True(g.Nodes[A].PositionFromMap);
        Assert.True(g.Nodes[C].OnlyViaMqtt);
        Assert.False(g.Nodes[C].PositionFromMap);
        Assert.Equal(50.3, g.Nodes[C].Lat);
        Assert.True(g.Nodes[B].KnownOnlyFromMap);
        Assert.False(g.Nodes[B].Relays);                              // CLIENT_MUTE, as the map says
    }

    [Fact]
    public void TheWindowLimitsBothSources()
    {
        _db.UpsertRfLink(A, C, -6f, "traceroute", _now.AddDays(-10));
        _db.StoreMapSnapshot("map", Snap(File1(_now.AddDays(-9))), _now.AddDays(-9));
        Assert.Empty(_db.GetObservatoryInputs(7, true, _now).Links);
        Assert.Equal(2, _db.GetObservatoryInputs(30, true, _now).Links.Count);
    }

    [Fact]
    public void EntriesTheSourceHasNotShownForNinetyDays_AreDropped()
    {
        _db.StoreMapSnapshot("map", Snap(File1(_now.AddDays(-100))), _now.AddDays(-100));
        _db.StoreMapSnapshot("map", new MeshMapSnapshot(), _now);     // a later download without them
        var inputs = _db.GetObservatoryInputs(0, true, _now);
        Assert.Empty(inputs.Links);
        Assert.Empty(inputs.Nodes);
    }

    // ── the download ──

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond = _ => new HttpResponseMessage(HttpStatusCode.OK);
        /// <summary>Downloads of the node file; the small antenna requests that follow one are not counted.</summary>
        public int Calls;
        public string? UserAgent;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/nodes.json")) Calls++;
            UserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(Respond(request));
        }
    }

    [Fact]
    public async Task ADownloadIsStored_AndNotRepeatedWithinTheMinimumInterval()
    {
        var handler = new FakeHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(File1(_now.AddHours(-1))) } };
        using var svc = new MeshMapImportService(_db, handler);
        var first = await svc.FetchAsync(nowUtc: _now);
        Assert.True(first.Ok);
        Assert.Equal((2, 1), (first.Nodes, first.Links));
        Assert.StartsWith("MeshhessenClient/", handler.UserAgent);

        await svc.FetchAsync(nowUtc: _now.AddMinutes(2));             // too soon: the earlier result
        Assert.Equal(1, handler.Calls);
        await svc.FetchAsync(force: true, nowUtc: _now.AddMinutes(2));
        Assert.Equal(2, handler.Calls);
        await svc.FetchAsync(nowUtc: _now.AddMinutes(10));
        Assert.Equal(3, handler.Calls);
        Assert.Single(_db.GetObservatoryInputs(7, true, _now.AddMinutes(10)).Links);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "<html>502</html>")]
    [InlineData(HttpStatusCode.OK, "<html>maintenance</html>")]
    [InlineData(HttpStatusCode.OK, "[]")]
    public async Task AFailedOrForeignAnswer_StoresNothingAndSaysWhy(HttpStatusCode code, string body)
    {
        var handler = new FakeHandler { Respond = _ => new HttpResponseMessage(code) { Content = new StringContent(body) } };
        using var svc = new MeshMapImportService(_db, handler);
        var result = await svc.FetchAsync(nowUtc: _now);
        Assert.False(result.Ok);
        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.Equal(0, _db.GetObservatoryInputs(0, true, _now).ExternalLinks);
        Assert.Null(_db.GetObservatoryInputs(0, true, _now).LastImportUtc);
    }

    [Fact]
    public async Task TheAntennasOfTheGatewaysAreAskedForOnce()
    {
        string file = "{" +
            $"\"{A}\":{{\"longName\":\"Gateway Alpha\",\"latitude\":501000000,\"longitude\":86000000,\"precision\":32,\"lastMapReport\":{Unix(_now.AddHours(-1))}}}," +
            $"\"{B}\":{{\"longName\":\"Gateway ohne Eintrag\",\"latitude\":502000000,\"longitude\":87000000,\"lastMapReport\":{Unix(_now.AddHours(-1))}}}," +
            $"\"{C}\":{{\"longName\":\"Kein Gateway\",\"latitude\":503000000,\"longitude\":88000000}}}}";
        var asked = new List<string>();
        var handler = new FakeHandler
        {
            Respond = req =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path.EndsWith("/nodes.json")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(file) };
                if (path == "/api/antennas") return new HttpResponseMessage(HttpStatusCode.NotFound);     // a map without the list: node by node
                asked.Add(path);
                return path.Contains($"{A:x8}")
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"antenna\":{\"type\":\"rundstrahler\",\"gain\":\"6 dBi\",\"height_m\":14,\"placement\":\"Mast\"}}") }
                    : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"Node nicht gefunden oder nicht aktiv\"}") };
            },
        };
        using var svc = new MeshMapImportService(_db, handler);
        Assert.True((await svc.FetchAsync(nowUtc: _now)).Ok);
        Assert.Equal(2, asked.Count);                                 // the two gateways, not the third node
        Assert.All(asked, p => Assert.StartsWith("/api/nodes/!", p));

        var nodes = _db.GetObservatoryInputs(7, true, _now).Nodes;
        var alpha = nodes.Single(n => n.Id == A);
        Assert.True(alpha.IsGateway);
        Assert.Equal(new NodeAntenna("rundstrahler", 6, 14, "Mast", null, null), alpha.Antenna);
        Assert.True(nodes.Single(n => n.Id == B).IsGateway);
        Assert.Null(nodes.Single(n => n.Id == B).Antenna);
        Assert.False(nodes.Single(n => n.Id == C).IsGateway);

        await svc.FetchAsync(force: true, nowUtc: _now.AddHours(2));  // the next download does not ask again …
        Assert.Equal(2, asked.Count);
        await svc.FetchAsync(force: true, nowUtc: _now.AddDays(8));   // … until the entries are a week old
        Assert.Equal(4, asked.Count);
        Assert.Equal(14, _db.GetObservatoryInputs(30, true, _now.AddDays(8)).Nodes.Single(n => n.Id == A).Antenna!.HeightM);
    }

    [Fact]
    public async Task TheMapsAntennaListIsLoadedInOneRequest_AndAnEntryMadeLaterArrivesWithTheNextDownload()
    {
        // B is no gateway and has no link at all; its owner enters a Yagi at the map after our first download
        string file = "{" +
            $"\"{A}\":{{\"longName\":\"Gateway Alpha\",\"latitude\":501000000,\"longitude\":86000000,\"lastMapReport\":{Unix(_now.AddHours(-1))}}}," +
            $"\"{B}\":{{\"longName\":\"Bravo\",\"latitude\":502000000,\"longitude\":87000000}}}}";
        string alpha = $"{{\"node_id\":\"!{A:x8}\",\"source\":\"gateway\",\"antenna\":{{\"type\":\"rundstrahler\",\"gain\":\"6 dBi\",\"height_m\":14,\"placement\":\"outdoor\"}}}}";
        string bravo = $"{{\"node_id\":\"!{B:x8}\",\"source\":\"mesh\",\"antenna\":{{\"type\":\"richtantenne\",\"beam_angle\":38.7,\"orientation\":\"ne\",\"gain\":\"15 dBi\",\"gain_dbi\":15,\"height_m\":30,\"placement\":\"outdoor\"}}}}";
        string unknown = "{\"node_id\":\"!0badc0de\",\"antenna\":{\"type\":\"rundstrahler\",\"gain_dbi\":3}},{\"node_id\":\"kaputt\",\"antenna\":{\"gain_dbi\":3}}";
        string list = $"{{\"count\":1,\"antennas\":[{alpha},{unknown}]}}";
        var asked = new List<string>();
        var handler = new FakeHandler
        {
            Respond = req =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path.EndsWith("/nodes.json")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(file) };
                asked.Add(path);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(list) };
            },
        };
        using var svc = new MeshMapImportService(_db, handler);
        Assert.True((await svc.FetchAsync(nowUtc: _now)).Ok);
        Assert.Equal(new[] { "/api/antennas" }, asked);                              // one request, nobody asked for singly
        var nodes = _db.GetObservatoryInputs(7, true, _now).Nodes;
        Assert.Equal(new NodeAntenna("rundstrahler", 6, 14, "outdoor", null, null), nodes.Single(n => n.Id == A && n.External).Antenna);
        Assert.Null(nodes.Single(n => n.Id == B && n.External).Antenna);

        list = $"{{\"count\":2,\"antennas\":[{bravo}]}}";                              // the Yagi is entered, the gateway's entry is gone
        Assert.True((await svc.FetchAsync(force: true, nowUtc: _now.AddMinutes(30))).Ok);
        Assert.Equal(2, asked.Count);
        nodes = _db.GetObservatoryInputs(7, true, _now.AddMinutes(30)).Nodes;
        var yagi = nodes.Single(n => n.Id == B && n.External).Antenna!;
        Assert.Equal(new NodeAntenna("richtantenne", 15, 30, "outdoor", 38.7, 45), yagi);
        Assert.True(yagi.IsDirectional);
        Assert.Null(nodes.Single(n => n.Id == A && n.External).Antenna);

        list = "<html>gateway timeout</html>";                                       // not the list: what is stored stays
        await svc.FetchAsync(force: true, nowUtc: _now.AddMinutes(60));
        Assert.Equal(3, asked.Count);
        Assert.NotNull(_db.GetObservatoryInputs(7, true, _now.AddMinutes(60)).Nodes.Single(n => n.Id == B && n.External).Antenna);
        Assert.Null(MeshMapSnapshot.ParseAntennaList(Encoding.UTF8.GetBytes("{\"antenna\":{}}")));
    }

    [Fact]
    public async Task AntennasAreAlsoAskedForNodesThatTakePartInALink_TheGatewaysFirst()
    {
        // A is a gateway that heard B; C is on the map without any link
        long t = Unix(_now.AddHours(-1));
        string file = "{" +
            $"\"{A}\":{{\"longName\":\"Gateway Alpha\",\"latitude\":501000000,\"longitude\":86000000,\"precision\":32,\"lastMapReport\":{t}," +
                $"\"neighbors\":{{\"{B}\":{{\"snr\":-4,\"src\":\"gw\",\"updated\":{t}}}}}}}," +
            $"\"{B}\":{{\"longName\":\"Bravo\",\"latitude\":502000000,\"longitude\":87000000}}," +
            $"\"{C}\":{{\"longName\":\"Abseits\",\"latitude\":503000000,\"longitude\":88000000}}}}";
        var asked = new List<string>();
        var handler = new FakeHandler
        {
            Respond = req =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path.EndsWith("/nodes.json")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(file) };
                if (path == "/api/antennas") return new HttpResponseMessage(HttpStatusCode.NotFound);     // a map without the list: node by node
                asked.Add(path);
                return path.Contains($"{B:x8}")
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                        "{\"source\":\"mesh\",\"antenna\":{\"type\":\"richtantenne\",\"beam_angle\":40,\"orientation\":\"sw\",\"gain\":\"11 dBi\",\"gain_dbi\":11,\"height_m\":9,\"placement\":\"outdoor\"}}") }
                    : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"Node nicht gefunden oder nicht aktiv\"}") };
            },
        };
        using var svc = new MeshMapImportService(_db, handler);
        Assert.True((await svc.FetchAsync(nowUtc: _now)).Ok);
        Assert.Equal(new[] { $"/api/nodes/!{A:x8}/antenna", $"/api/nodes/!{B:x8}/antenna" }, asked);       // the gateway first; the node without a link not at all

        var bravo = _db.GetObservatoryInputs(7, true, _now).Nodes.Single(n => n.Id == B && n.External);
        Assert.False(bravo.IsGateway);
        Assert.Equal(new NodeAntenna("richtantenne", 11, 9, "outdoor", 40, 225), bravo.Antenna);          // the direction as degrees
        Assert.True(bravo.Antenna!.IsDirectional);
        Assert.Empty(_db.GetNodesNeedingAntenna(MeshMapImportService.SourceId, _now.AddDays(-7), 40));

        // a directional antenna stored without its direction (an earlier version could not read it) is asked for again at once
        _db.StoreAntenna(MeshMapImportService.SourceId, B, new NodeAntenna("richtantenne", 11, 9, "outdoor", 40, null), _now);
        Assert.Equal(new[] { B }, _db.GetNodesNeedingAntenna(MeshMapImportService.SourceId, _now.AddDays(-7), 40));
    }

    [Fact]
    public void SwitchingTheSourceOffHidesItsData_OnlyDeletingRemovesIt()
    {
        Assert.False(_db.HasExternalData(MeshMapImportService.SourceId));
        _db.StoreMapSnapshot(MeshMapImportService.SourceId, Snap(File1(_now.AddHours(-1))), _now);
        Assert.True(_db.HasExternalData(MeshMapImportService.SourceId));

        // off: the query leaves the map's nodes and links out, and still says that something is stored
        var hidden = _db.GetObservatoryInputs(7, includeExternal: false, _now);
        Assert.DoesNotContain(hidden.Nodes, n => n.External);
        Assert.Empty(hidden.Links);
        Assert.NotNull(hidden.LastImportUtc);
        // on again: everything is back, nothing was lost in between
        var shown = _db.GetObservatoryInputs(7, includeExternal: true, _now);
        Assert.Equal(2, shown.Nodes.Count(n => n.External));
        Assert.Single(shown.Links);

        _db.ClearExternalData(MeshMapImportService.SourceId);
        Assert.False(_db.HasExternalData(MeshMapImportService.SourceId));
        Assert.Null(_db.GetObservatoryInputs(7, true, _now).LastImportUtc);
    }

    [Fact]
    public void NamesTheClientRemembers_ReachTheGraphForNodesTheDeviceForgot()
    {
        _db.UpsertNodeIdentity(new TelemetryDatabaseService.NodeIdentity(C, "CHA", "Charlie vom Berg", "RAK4631", "ROUTER"));
        _db.UpsertRfLink(Me, C, 3f, "rx", _now.AddHours(-1));
        var inputs = _db.GetObservatoryInputs(7, false, _now);
        var g = MeshGraph.Build(Me, inputs.Nodes, inputs.Links);
        Assert.Equal("Charlie vom Berg", g.Nodes[C].Name);
        Assert.Equal("CHA", g.Nodes[C].ShortName);
        Assert.Equal("ROUTER", g.Nodes[C].Role);
    }

    [Fact]
    public void AnAntennaEnteredByHand_OutranksTheMapForHeightAndGain_AndKeepsItsDirection()
    {
        _db.StoreMapSnapshot(MeshMapImportService.SourceId, Snap(File1(_now.AddHours(-1))), _now);
        _db.StoreAntenna(MeshMapImportService.SourceId, A, new NodeAntenna("richtantenne", 9, 6, "outdoor", 60, 45), _now);
        MeshGraph Graph() { var i = _db.GetObservatoryInputs(7, true, _now); return MeshGraph.Build(Me, i.Nodes, i.Links); }

        Assert.False(Graph().Nodes[A].AntennaManual);
        _db.SetAntennaOverride(A, 18, null, _now);                                  // the mast is higher than the map says; the gain is left to the map
        var a = Graph().Nodes[A];
        Assert.True(a.AntennaManual);
        Assert.Equal(new NodeAntenna("richtantenne", 9, 18, "outdoor", 60, 45), a.Antenna);   // the direction stays the map's
        Assert.True(a.Antenna!.IsDirectional);

        _db.SetAntennaOverride(B, 3.5, 2, _now);                                    // a node the map has no antenna for
        var b = Graph().Nodes[B];
        Assert.Equal((3.5, 2.0, true), (b.Antenna!.HeightM!.Value, b.Antenna.GainDbi!.Value, b.AntennaManual));
        // without the online source the entry still holds
        var local = _db.GetObservatoryInputs(7, false, _now);
        Assert.Equal(3.5, MeshGraph.Build(Me, local.Nodes, local.Links).Nodes[B].Antenna!.HeightM);

        _db.SetAntennaOverride(A, null, null, _now);                                // removed: the map's values again
        Assert.Equal(6, Graph().Nodes[A].Antenna!.HeightM);
        Assert.False(Graph().Nodes[A].AntennaManual);
        _db.SetAntennaOverride(B, 9000, 99, _now);                                  // nonsense is not stored
        Assert.False(Graph().Nodes[B].AntennaManual);
    }

    [Fact]
    public void ASiteSetByHand_IsStoredLocally_AndCanBeRemoved()
    {
        _db.UpsertRfLink(Me, C, 3f, "rx", _now.AddHours(-1));
        _db.SetSitePin(C, 50.4321, 8.7654, _now);
        _db.SetSitePin(C, 50.5, 8.8, _now);                                  // set again: moved, not doubled
        _db.SetSitePin(B, 0, 0, _now);                                       // no position
        var inputs = _db.GetObservatoryInputs(7, false, _now);
        var pin = Assert.Single(inputs.Nodes, n => n.Pinned);
        Assert.Equal((C, 50.5, 8.8), (pin.Id, pin.Lat, pin.Lon));
        Assert.True(MeshGraph.Build(Me, inputs.Nodes, inputs.Links).Nodes[C].PositionPinned);
        _db.ClearSitePin(C);
        Assert.DoesNotContain(_db.GetObservatoryInputs(7, false, _now).Nodes, n => n.Pinned);
    }

    [Fact]
    public void TheLatestTraceroutePerNode_AnsweredUnansweredOrStillRunning()
    {
        _db.OwnNodeId = Me;
        _db.NoteTracerouteRequest(1, A, rfOnly: false, _now.AddHours(-5));
        _db.NoteTracerouteRequest(2, A, rfOnly: false, _now.AddHours(-1));
        _db.NoteTracerouteAnswered(1, _now.AddHours(-5).AddSeconds(8));      // the older one was answered, the newer one not
        _db.NoteTracerouteRequest(3, B, rfOnly: false, _now.AddHours(-2));
        _db.NoteTracerouteAnswered(3, _now.AddHours(-2).AddSeconds(5));
        _db.NoteTracerouteRequest(4, C, rfOnly: false, _now.AddSeconds(-30));   // still waiting for its answer
        var t = _db.GetRecentTraceroutes(_now.AddHours(-24), _now);
        Assert.False(t[A].Answered);
        Assert.Equal(_now.AddHours(-1), t[A].AtUtc);
        Assert.True(t[B].Answered);
        Assert.False(t[A].Pending);
        Assert.True(t[C].Pending && !t[C].Answered);                          // asked for, and the answer may still come
        Assert.Equal(new[] { C }, _db.GetRecentTraceroutes(_now.AddMinutes(-20), _now).Keys);
    }

    [Fact]
    public async Task AnAnswerFarTooLargeIsNotRead()
    {
        var handler = new FakeHandler
        {
            Respond = _ =>
            {
                var content = new ByteArrayContent(Array.Empty<byte>());
                content.Headers.ContentLength = MeshMapImportService.MaxBytes + 1L;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            },
        };
        using var svc = new MeshMapImportService(_db, handler);
        var result = await svc.FetchAsync(nowUtc: _now);
        Assert.False(result.Ok);
    }
}
