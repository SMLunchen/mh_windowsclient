using MeshhessenClient.Models;
using MeshhessenClient.Services;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The observed mesh as a graph (Mesh Observatory, stage 1). The rule these tests guard is the one from
/// the diagnostics rounds: a link that was not seen is not a link that does not exist. Every structure
/// result says whether it is confirmed or only what was observed so far.
/// </summary>
public class ObservatoryGraphTests
{
    private const uint Me = 0x10, R1 = 0x21, R2 = 0x22, X = 0x31, Y = 0x32, Z = 0x33, Far = 0x41;
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static GraphLinkInput Link(uint observer, uint neighbor, LinkSources src = LinkSources.Traceroute, float? snr = -3f, int hoursAgo = 1) =>
        new(observer, neighbor, snr, src, T0.AddHours(-hoursAgo - 1), T0.AddHours(-hoursAgo));

    private static GraphNodeInput Heard(uint id, string? role = null, string? name = null) =>
        new(id, name ?? $"N{id:x}", Role: role, HeardOverRf: true, LastHeardUtc: T0);

    // ── building ──

    [Fact]
    public void OwnKnowledgeWins_TheOnlineSourceFillsGaps()
    {
        var g = MeshGraph.Build(Me, new[]
        {
            new GraphNodeInput(R1, "Mapname", "MAP1", "ROUTER", 50.2, 8.5, 13, External: true),
            new GraphNodeInput(R1, "Eigener Name", "OWN1", "CLIENT", HeardOverRf: true),      // no position of our own
            new GraphNodeInput(X, "Nur Karte", "XMAP", "CLIENT", 50.1, 8.6, 32, External: true),
            new GraphNodeInput(Y, "Lokal", "YLOC", null, 50.0, 8.0, 15, HeardViaMqtt: true),
            new GraphNodeInput(Y, "Karte", "YMAP", null, 51.0, 9.0, 32, External: true),
        }, new[] { Link(Me, R1, LinkSources.OwnReception) });

        var r1 = g.Nodes[R1];
        Assert.Equal("Eigener Name", r1.Name);
        Assert.Equal("CLIENT", r1.Role);
        Assert.True(r1.PositionFromMap);                              // the map's position, for want of an own one
        Assert.InRange(r1.PositionUncertaintyM!.Value, 2900, 2930);   // 13 bits
        Assert.False(r1.KnownOnlyFromMap);

        Assert.True(g.Nodes[X].KnownOnlyFromMap);
        Assert.False(g.Nodes[X].Heard);
        Assert.Equal(0, g.Nodes[X].PositionUncertaintyM);

        var y = g.Nodes[Y];
        Assert.Equal(50.0, y.Lat);                                    // our own position stays
        Assert.False(y.PositionFromMap);
        Assert.True(y.OnlyViaMqtt);
        Assert.True(g.Nodes[Me].IsOwn);
    }

    [Fact]
    public void TheSameLinkFromSeveralSources_IsOneLinkWithAllOfThem()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2) }, new[]
        {
            new GraphLinkInput(R1, R2, 4f, LinkSources.MapGateway, T0.AddDays(-3), T0.AddHours(-1), 5),
            new GraphLinkInput(R1, R2, -6f, LinkSources.Traceroute, T0.AddDays(-1), T0.AddHours(-5), 2),
            new GraphLinkInput(R2, R1, null, LinkSources.MapTraceroute, T0.AddHours(-2), T0.AddHours(-2)),
        });
        var l = Assert.Single(g.Links, l => l.Observer == R1);
        Assert.Equal(LinkSources.MapGateway | LinkSources.Traceroute, l.Evidence);
        Assert.Equal(-6f, l.Snr);                                     // our own reading outranks the map's fresher one
        Assert.Equal(T0.AddDays(-3), l.FirstSeenUtc);
        Assert.Equal(T0.AddHours(-1), l.LastSeenUtc);
        Assert.Equal(7, l.Samples);
        var e = Assert.Single(g.Edges);
        Assert.True(e.Bidirectional);
        Assert.Equal(-6f, e.WeakestSnr);
        Assert.True(e.Evidence.HasLocal() && e.Evidence.HasExternal());
    }

    [Fact]
    public void ANodeThatOnlyAppearsInAnOwnTraceroute_IsKnownLocallyButNotHeard()
    {
        var g = MeshGraph.Build(Me, Array.Empty<GraphNodeInput>(), new[] { Link(R1, X) });
        Assert.False(g.Nodes[X].KnownOnlyFromMap);
        Assert.False(g.Nodes[X].Heard);
        Assert.StartsWith("!", g.Nodes[X].Name);
    }

    [Fact]
    public void ASiteSetByHand_OutranksEveryReportedPosition()
    {
        var g = MeshGraph.Build(Me, new[]
        {
            new GraphNodeInput(R1, "Relais", Lat: 50.2, Lon: 8.5, PrecisionBits: 13, HeardOverRf: true),
            new GraphNodeInput(R1, Lat: 50.2314, Lon: 8.4567, PrecisionBits: 32, Pinned: true),
            new GraphNodeInput(R1, Lat: 51.0, Lon: 9.0, PrecisionBits: 32, External: true),
            new GraphNodeInput(X, "Ohne Position", HeardOverRf: true),
            new GraphNodeInput(X, Lat: 50.1, Lon: 8.6, Pinned: true),
        }, Array.Empty<GraphLinkInput>());
        Assert.Equal(50.2314, g.Nodes[R1].Lat);
        Assert.True(g.Nodes[R1].PositionPinned);
        Assert.Equal(0, g.Nodes[R1].PositionUncertaintyM);
        Assert.False(g.Nodes[R1].PositionFromMap);
        Assert.True(g.Nodes[X].HasPosition && g.Nodes[X].PositionPinned);
    }

    [Fact]
    public void TwoNodesFailingTogether_CutOffWhatEitherAloneWouldNot()
    {
        // X hangs on R1 and on R2: either may fail, both may not
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X), Heard(Y) },
            new[] { Link(Me, R1), Link(Me, R2), Link(R1, X), Link(R2, X), Link(R2, Y) });
        Assert.Empty(GraphAnalysis.SimulateFailure(g, R1).Lost);
        Assert.Equal(new[] { Y }, GraphAnalysis.SimulateFailure(g, R2).Lost);
        var both = GraphAnalysis.SimulateFailures(g, new[] { R1, R2 });
        Assert.Equal(new[] { X, Y }, both.Lost);
        Assert.Equal(Me, both.Root);
        Assert.Equal(0, both.ReachableAfter);
        Assert.Equal(new[] { Y }, GraphAnalysis.SimulateFailures(g, new[] { R2 }).Lost);      // one node: the same as before
    }

    [Fact]
    public void EveryNodeBelongsToTheAreaOfTheNearestCriticalNode_AndTheOwnWayInIsNoArea()
    {
        // R1 carries X and the relay R2, which in turn carries Y and Z. Six more nodes hang on us directly.
        uint[] direct = { 0x51, 0x52, 0x53, 0x54, 0x55, 0x56 };
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X), Heard(Y), Heard(Z) }.Concat(direct.Select(d => Heard(d))).ToArray(),
            new[] { Link(Me, R1), Link(R1, X), Link(R1, R2), Link(R2, Y), Link(R2, Z) }.Concat(direct.Select(d => Link(Me, d))).ToArray());
        var areas = GraphAnalysis.DependencyAreas(g, GraphAnalysis.Analyze(g));
        Assert.Equal(new[] { R1, R2 }, areas.Select(a => a.Node.Id));
        Assert.Equal(4, areas[0].Node.CutOff.Count);                              // the count on the map stays the whole dependency
        Assert.Equal(new[] { R2, X }, areas[0].Members);                          // the surface is what hangs on it directly
        Assert.Equal(new[] { Y, Z }, areas[1].Members);
        Assert.All(areas, a => Assert.False(a.Access));

        // a station that hears one node only: everything hangs on that node. That is our way in, not an area of the mesh.
        var single = MeshGraph.Build(Me, new[] { Heard(R1), Heard(X), Heard(Y), Heard(Z) },
            new[] { Link(Me, R1), Link(R1, X), Link(R1, Y), Link(R1, Z) });
        var way = Assert.Single(GraphAnalysis.DependencyAreas(single, GraphAnalysis.Analyze(single)));
        Assert.True(way.Access);
        Assert.Equal(3, way.Members.Count);
        // a group we have no path into has no "our way in": there the same picture is an area
        var foreign = MeshGraph.Build(Far, new[] { Heard(Me), Heard(R1), Heard(X), Heard(Y), Heard(Z) },
            new[] { Link(Me, R1), Link(R1, X), Link(R1, Y), Link(R1, Z) });
        Assert.All(GraphAnalysis.DependencyAreas(foreign, GraphAnalysis.Analyze(foreign)), a => Assert.False(a.Access));
    }

    [Theory]
    [InlineData(13, 2918)]
    [InlineData(15, 730)]
    [InlineData(16, 365)]
    public void PrecisionBits_GiveTheHalfCellInMetres(int bits, double metres) =>
        Assert.InRange(MeshGraph.PrecisionToMeters(bits)!.Value, metres - 2, metres + 2);

    [Fact]
    public void Precision_ExactUnknownAndReadFromTheBitPattern()
    {
        Assert.Equal(0, MeshGraph.PrecisionToMeters(32));
        Assert.Null(MeshGraph.PrecisionToMeters(null));
        Assert.Null(MeshGraph.PrecisionToMeters(0));
        // What the firmware does for 15 bits: clear the low 17 bits, set bit 16.
        long li = (501234567L & ~((1L << 17) - 1)) | (1L << 16);
        Assert.Equal(15, MeshGraph.EstimatePrecisionBits(li / 1e7));
        Assert.Equal(32, MeshGraph.EstimatePrecisionBits(50.1234567));
    }

    [Theory]
    [InlineData("CLIENT_MUTE", false)]
    [InlineData("ClientMute", false)]
    [InlineData("CLIENT", true)]
    [InlineData("ROUTER_LATE", true)]
    [InlineData("", true)]
    public void OnlyClientMuteDoesNotRelay(string role, bool relays) => Assert.Equal(relays, MeshGraph.RoleRelays(role));

    // ── reach ──

    [Fact]
    public void AMutedClientHearsButDoesNotPassOn()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1, "CLIENT_MUTE"), Heard(X) }, new[] { Link(Me, R1), Link(R1, X) });
        var reach = GraphAnalysis.Reach(g, Me);
        Assert.Equal(1, reach[R1]);
        Assert.False(reach.ContainsKey(X));                           // behind a node that does not relay
        // The muted node itself can still send: seen from it, everything is reachable.
        Assert.Equal(2, GraphAnalysis.Reach(g, R1).Count - 1);
    }

    [Fact]
    public void HopLimit_CountsRelaysNotLinks()
    {
        // Me - a - b - c - d - e - f : six links to f
        uint a = 1, b = 2, c = 3, d = 4, e = 5, f = 6;
        var g = MeshGraph.Build(Me, Array.Empty<GraphNodeInput>(), new[] { Link(Me, a), Link(a, b), Link(b, c), Link(c, d), Link(d, e), Link(e, f) });
        var s = GraphAnalysis.Analyze(g, hopLimit: 3);
        Assert.Equal(6, s.ReachableFromOwn);
        Assert.Equal(4, s.LinksFromOwn[d]);                           // three relays: just inside
        Assert.Equal(2, s.BeyondHopLimit);                            // e and f need four and five relays
    }

    // ── nodes others depend on ──

    [Fact]
    public void ARelayWithNodesBehindIt_IsCritical_AndItsFailureCutsThemOff()
    {
        // Me - R1 - R2 - X, and Y hangs on R2 as well; Me also hears Far directly
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X), Heard(Y), Heard(Far) },
            new[] { Link(Me, R1), Link(R1, R2), Link(R2, X), Link(R2, Y), Link(Me, Far) });
        var s = GraphAnalysis.Analyze(g);
        var r1 = Assert.Single(s.Critical, c => c.Id == R1);
        Assert.Equal(new uint[] { R2, X, Y }, r1.CutOff);
        var r2 = Assert.Single(s.Critical, c => c.Id == R2);
        Assert.Equal(new uint[] { X, Y }, r2.CutOff);
        Assert.Equal(R1, s.Critical[0].Id);                           // the one with more behind it comes first
        Assert.DoesNotContain(s.Critical, c => c.Id == Far || c.Id == Me);

        var fail = GraphAnalysis.SimulateFailure(g, R2);
        Assert.Equal(new uint[] { X, Y }, fail.Lost);
        Assert.Equal(5, fail.ReachableBefore);
        Assert.Equal(2, fail.ReachableAfter);                         // R1 and Far remain
    }

    [Fact]
    public void ASecondPath_TakesTheCriticalityAway()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X) },
            new[] { Link(Me, R1), Link(Me, R2), Link(R1, X), Link(R2, X) });
        Assert.Empty(GraphAnalysis.Analyze(g).Critical);
    }

    [Fact]
    public void ADependencySeenOnlyInTraceroutes_IsNotConfirmed()
    {
        // X and Y were only ever seen behind R1 in traceroutes. Nobody knows who else hears them.
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X), Heard(Y) },
            new[] { Link(Me, R1, LinkSources.OwnReception), Link(Me, R2, LinkSources.OwnReception), Link(R1, X, LinkSources.Traceroute), Link(R1, Y, LinkSources.Traceroute) });
        var c = Assert.Single(GraphAnalysis.Analyze(g).Critical);
        Assert.False(c.Confirmed);
        Assert.Equal(0, c.ObservedCutOff);
    }

    [Fact]
    public void ADependencyOfANodeThatReportsItsNeighbours_IsConfirmed()
    {
        // X reports its whole neighbourhood and lists R1 only; Y was merely seen behind R1.
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X), Heard(Y) },
            new[] { Link(Me, R1, LinkSources.OwnReception), Link(Me, R2, LinkSources.OwnReception), Link(X, R1, LinkSources.NeighborInfo), Link(R1, Y, LinkSources.Traceroute) });
        var c = Assert.Single(GraphAnalysis.Analyze(g).Critical);
        Assert.True(c.Confirmed);                                     // half of the nodes behind it speak for themselves
        Assert.Equal(1, c.ObservedCutOff);
    }

    [Fact]
    public void OneLeafBehindANode_IsTheEdgeOfTheMesh_NotAWeakPoint()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X) },
            new[] { Link(Me, R1, LinkSources.OwnReception), Link(Me, R2, LinkSources.OwnReception), Link(R1, X) });
        Assert.Empty(GraphAnalysis.Analyze(g).Critical);
        Assert.Equal(new[] { X }, GraphAnalysis.SimulateFailure(g, R1).Lost);     // the simulation still shows it
    }

    [Fact]
    public void AGroupWithoutOurNode_IsLookedAtFromItsBestConnectedNode()
    {
        // an island: hub - a, hub - a2, hub - b, b - c, b - d
        uint hub = 0x51, a = 0x52, a2 = 0x56, b = 0x53, c = 0x54, d = 0x55;
        var g = MeshGraph.Build(Me, new[] { Heard(R1) }, new[] { Link(Me, R1), Link(hub, a), Link(hub, a2), Link(hub, b), Link(b, c), Link(b, d) });
        var s = GraphAnalysis.Analyze(g);
        Assert.Equal(2, s.Components.Count);
        Assert.Equal(6, s.Components[0].Count);                       // largest first
        var crit = Assert.Single(s.Critical);
        Assert.Equal(b, crit.Id);
        Assert.Equal(new[] { c, d }, crit.CutOff);
        var fail = GraphAnalysis.SimulateFailure(g, b);               // our own node is not in that group
        Assert.Equal(hub, fail.Root);
        Assert.Equal(new[] { c, d }, fail.Lost);
    }

    [Fact]
    public void Summary_CountsWhatWasHeardAndWhatIsOnlyOnTheMap()
    {
        var g = MeshGraph.Build(Me, new[]
        {
            Heard(R1), Heard(R2),
            new GraphNodeInput(X, "MQTT", HeardViaMqtt: true),
            new GraphNodeInput(Y, "Ohne Strecke", HeardOverRf: true),
            new GraphNodeInput(Z, "Karte", Lat: 50, Lon: 8, External: true),
        }, new[] { Link(Me, R1, LinkSources.OwnReception), Link(R1, Me, LinkSources.NeighborInfo), Link(R1, R2), Link(Z, R2, LinkSources.MapGateway) });
        var s = GraphAnalysis.Analyze(g);
        Assert.Equal(4, s.NodesHeard);                                // R1, R2, X, Y (not us, not the map-only node)
        Assert.Equal(3, s.NodesHeardOverRf);
        Assert.Equal(1, s.NodesOnlyViaMqtt);
        Assert.Equal(1, s.NodesOnlyFromMap);
        Assert.Equal(2, s.HeardNodesWithLink);
        Assert.Equal(0.5, s.TopologyCoverage);
        Assert.Equal(3, s.Edges);
        Assert.Equal(1, s.BidirectionalEdges);
        Assert.Equal(1, s.EdgesOnlyFromMap);
    }

    // ── needs attention ──

    [Fact]
    public void Findings_AnOpenDependencyOffersTheTracerouteThatWouldSettleIt()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X), new GraphNodeInput(Y, "Nie gehört") },
            new[] { Link(Me, R1, LinkSources.OwnReception), Link(Me, R2, LinkSources.OwnReception), Link(R1, X), Link(R1, Y) });
        var s = GraphAnalysis.Analyze(g);
        var f = Assert.Single(ObservatoryFindings.Build(g, s, null, null, onlineSourceOn: true), f => f.TitleKey == "StrObsFindCriticalOpen");
        Assert.Equal(FindingSeverity.Info, f.Severity);
        Assert.Equal(FindingAction.Traceroute, f.Action);
        Assert.Equal(X, f.ActionNode);                                // the one we hear over the radio
        Assert.Contains(R1, f.Nodes);
    }

    [Fact]
    public void Findings_OurOwnNodeOnASingleNeighbour_IsNamedOnceAndAsAWarning()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(X), Heard(Y) },
            new[] { Link(Me, R1, LinkSources.OwnReception), Link(R1, X), Link(R1, Y) });
        var list = ObservatoryFindings.Build(g, GraphAnalysis.Analyze(g), null, null, true);
        var f = Assert.Single(list, f => f.TitleKey == "StrObsFindOwnSingle");
        Assert.Equal(FindingSeverity.Warning, f.Severity);
        Assert.Equal(new[] { R1 }, f.Nodes);
        Assert.DoesNotContain(list, x => x.TitleKey is "StrObsFindCritical" or "StrObsFindCriticalOpen");
    }

    [Fact]
    public void Findings_ASuggestedTracerouteThatWasMade_LosesItsButtonAndNamesTheOutcome()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1), Heard(R2), Heard(X), new GraphNodeInput(Y, "Nie gehört") },
            new[] { Link(Me, R1, LinkSources.OwnReception), Link(Me, R2, LinkSources.OwnReception), Link(R1, X), Link(R1, Y) });
        var s = GraphAnalysis.Analyze(g);
        Finding Open(Dictionary<uint, TracerouteAttempt>? t) =>
            ObservatoryFindings.Build(g, s, null, null, true, t, T0).Single(f => f.TitleKey == "StrObsFindCriticalOpen");

        Assert.Equal(FindingAction.Traceroute, Open(null).Action);
        var unanswered = Open(new() { [X] = new TracerouteAttempt(T0.AddHours(-2), false) });
        Assert.Equal(FindingAction.None, unanswered.Action);
        Assert.Equal("StrObsTraceDoneUnanswered", unanswered.NoteKey);
        Assert.Equal("StrObsTraceDoneAnswered", Open(new() { [X] = new TracerouteAttempt(T0.AddHours(-2), true) }).NoteKey);
        // just asked for: the button goes at once, not only when the three minutes for the answer are over
        var running = Open(new() { [X] = new TracerouteAttempt(T0.AddSeconds(-20), false, Pending: true) });
        Assert.Equal((FindingAction.None, "StrObsTraceRunning"), (running.Action, running.NoteKey));
        // a traceroute of the day before yesterday says nothing about today, and one to another node nothing at all
        Assert.Equal(FindingAction.Traceroute, Open(new() { [X] = new TracerouteAttempt(T0.AddHours(-30), true) }).Action);
        Assert.Equal(FindingAction.Traceroute, Open(new() { [R2] = new TracerouteAttempt(T0.AddHours(-1), true) }).Action);
    }

    [Fact]
    public void Findings_AConfirmedDependencyOfManyNodes_IsAnAlert()
    {
        var nodes = new List<GraphNodeInput> { Heard(R1), Heard(R2) };
        var links = new List<GraphLinkInput> { Link(Me, R1, LinkSources.OwnReception), Link(Me, R2, LinkSources.OwnReception) };
        for (uint i = 0; i < 12; i++) { nodes.Add(Heard(0x100 + i)); links.Add(Link(0x100 + i, R1, LinkSources.MapGateway)); }
        var g = MeshGraph.Build(Me, nodes, links);
        var s = GraphAnalysis.Analyze(g);
        var f = Assert.Single(ObservatoryFindings.Build(g, s, null, null, true), f => f.TitleKey == "StrObsFindCritical");
        Assert.Equal(FindingSeverity.Alert, f.Severity);
        Assert.Equal(12, (int)f.TitleArgs[1]);
    }

    [Fact]
    public void Findings_LowCoverageOffersTheOnlineSourceOnlyWhileItIsOff()
    {
        var nodes = Enumerable.Range(0, 10).Select(i => Heard((uint)(0x200 + i))).ToList();
        var g = MeshGraph.Build(Me, nodes, new[] { Link(Me, 0x200, LinkSources.OwnReception) });
        var s = GraphAnalysis.Analyze(g);
        var off = Assert.Single(ObservatoryFindings.Build(g, s, null, null, onlineSourceOn: false), f => f.TitleKey == "StrObsFindCoverage");
        Assert.Equal(FindingAction.EnableOnlineSource, off.Action);
        var on = Assert.Single(ObservatoryFindings.Build(g, s, null, null, onlineSourceOn: true), f => f.TitleKey == "StrObsFindCoverage");
        Assert.Equal(FindingAction.None, on.Action);
    }

    [Fact]
    public void Findings_TakeOverWhatMeshHealthNames_WorstFirst()
    {
        var g = MeshGraph.Build(Me, new[] { Heard(R1) }, new[] { Link(Me, R1, LinkSources.OwnReception) });
        var health = new MeshHealthScore
        {
            Issues = new List<HealthIssue> { new("StrIssueTxQueue", LedState.Warning, new object[] { 3, 2.5f }), new("StrIssueReceptionLost", LedState.Alert, new object[] { 0f, 40f }) },
            Hints = new List<HealthHint> { new("StrHintReboots", new object[] { 3 }) },
        };
        var analysis = new SignalAnalysisResult
        {
            Neighbours = new List<NeighborAvailability> { new() { NodeId = R1, Name = "Relais", State = NeighborAvailabilityState.Lost, LastHeardUtc = T0, ExpectedRx = 12 } },
        };
        var list = ObservatoryFindings.Build(g, GraphAnalysis.Analyze(g), health, analysis, true);
        Assert.Equal("StrIssueReceptionLost", list[0].TitleKey);
        Assert.Equal(FindingSeverity.Alert, list[0].Severity);
        Assert.Contains(list, f => f.TitleKey == "StrObsFindLostNeighbour" && f.Action == FindingAction.Traceroute && f.ActionNode == R1);
        Assert.Equal(FindingSeverity.Info, list[^1].Severity);
    }
}
