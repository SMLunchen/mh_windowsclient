using MeshhessenClient.Models;

namespace MeshhessenClient.Services.Observatory;

public enum FindingSeverity { Info = 0, Warning = 1, Alert = 2 }

/// <summary>What the user can do about a finding with one click.</summary>
public enum FindingAction { None, Traceroute, EnableOnlineSource, SetSite }

/// <summary>One line of "needs attention": a title and a detail, each a text key with its arguments, the
/// nodes it is about, and optionally an action. Keys instead of texts so the list can be tested and shown
/// in either language.</summary>
public sealed record Finding(
    FindingSeverity Severity, string TitleKey, object[] TitleArgs, string DetailKey, object[] DetailArgs,
    IReadOnlyList<uint> Nodes, FindingAction Action = FindingAction.None, uint ActionNode = 0,
    string? NoteKey = null, object[]? NoteArgs = null);

/// <summary>The latest traceroute this client asked for towards a node.</summary>
/// <param name="Pending">Asked for, not answered yet, and still within the time an answer may take.</param>
public sealed record TracerouteAttempt(DateTime AtUtc, bool Answered, bool Pending = false);

/// <summary>
/// The list "needs attention" of the observatory. Rule-based: every entry names what was observed and
/// what it rests on. Structure findings say whether a dependency is confirmed or only what was observed
/// so far; where a single traceroute would settle it, the entry offers that traceroute. Nothing here
/// sends anything by itself.
/// </summary>
public static class ObservatoryFindings
{
    /// <summary>From this many cut-off nodes on a confirmed critical node is an alert.</summary>
    public const int CriticalAlertNodes = 10;
    public const int MaxCriticalListed = 5;
    public const int MaxLoadListed = 5;
    public const double LowCoverage = 0.5;

    /// <summary>A suggested traceroute counts as made when one was asked for within this time.</summary>
    public static readonly TimeSpan TracerouteFresh = TimeSpan.FromHours(24);

    public static List<Finding> Build(MeshGraph g, GraphSummary s, MeshHealthScore? health, SignalAnalysisResult? analysis, bool onlineSourceOn,
        IReadOnlyDictionary<uint, TracerouteAttempt>? traceroutes = null, DateTime? nowUtc = null, IReadOnlyList<NodeLoad>? loads = null,
        int loadHopLimit = GraphAnalysis.DefaultHopLimit)
    {
        var list = Collect(g, s, health, analysis, onlineSourceOn, loads, loadHopLimit);
        if (traceroutes == null || traceroutes.Count == 0) return list;
        // The traceroute a finding offers was made: the button goes at once, the state is named. Whether the
        // finding itself goes is decided by the data: an answered traceroute adds links, and a neighbour
        // that answered is heard again.
        var now = nowUtc ?? DateTime.UtcNow;
        for (int i = 0; i < list.Count; i++)
        {
            var f = list[i];
            if (f.Action != FindingAction.Traceroute || !traceroutes.TryGetValue(f.ActionNode, out var t) || now - t.AtUtc > TracerouteFresh) continue;
            list[i] = f with
            {
                Action = FindingAction.None,
                NoteKey = t.Answered ? "StrObsTraceDoneAnswered" : t.Pending ? "StrObsTraceRunning" : "StrObsTraceDoneUnanswered",
                NoteArgs = new object[] { t.AtUtc.ToLocalTime() },
            };
            // A neighbour we no longer hear directly that answers a traceroute is not lost: it runs and can
            // be reached, only over other nodes now (a direct answer would have counted as a reception and
            // ended the finding by itself). That is worth a line, not a warning.
            if (t.Answered && f.TitleKey == "StrObsFindLostNeighbour")
                list[i] = list[i] with
                {
                    Severity = FindingSeverity.Info, TitleKey = "StrObsFindNeighbourRelayed",
                    DetailKey = "StrObsFindNeighbourRelayedDetail", NoteKey = "StrObsTraceRelayed",
                };
        }
        return list.OrderByDescending(f => f.Severity).ToList();       // stable: a finding that became a note moves down
    }

    private static List<Finding> Collect(MeshGraph g, GraphSummary s, MeshHealthScore? health, SignalAnalysisResult? analysis, bool onlineSourceOn,
        IReadOnlyList<NodeLoad>? loads, int loadHopLimit)
    {
        var list = new List<Finding>();
        string Name(uint id) => g.Nodes.TryGetValue(id, out var n) ? n.Name : $"!{id:x8}";

        // ── the connected station: what Mesh Health already names ──
        if (health != null)
        {
            foreach (var issue in health.Issues)
                list.Add(new Finding(issue.Severity == LedState.Alert ? FindingSeverity.Alert : FindingSeverity.Warning,
                    issue.TextKey, issue.Args, "StrObsFromStation", Array.Empty<object>(), Array.Empty<uint>()));
            foreach (var hint in health.Hints)
                list.Add(new Finding(FindingSeverity.Info, hint.TextKey, hint.Args, "StrObsFromStation", Array.Empty<object>(), Array.Empty<uint>()));
        }
        if (analysis != null)
        {
            foreach (var lost in analysis.Neighbours.Where(a => a.State == NeighborAvailabilityState.Lost).Take(5))
                list.Add(new Finding(FindingSeverity.Warning, "StrObsFindLostNeighbour",
                    new object[] { lost.Name.StartsWith('!') ? Name(lost.NodeId) : lost.Name },     // the device may have forgotten the node; the client's own record has not
                    "StrObsFindLostNeighbourDetail", new object[] { lost.LastHeardUtc.ToLocalTime(), lost.ExpectedRx },
                    new[] { lost.NodeId }, FindingAction.Traceroute, lost.NodeId));
            if (analysis.CommonRxDrop && analysis.CommonRxRatio is float common)
                list.Add(new Finding(FindingSeverity.Warning, "StrObsFindCommonDrop", new object[] { common * 100f },
                    "StrObsFromStation", Array.Empty<object>(), Array.Empty<uint>()));
        }

        // ── our own station has no place on the map ──
        // Its links are the ones this client knows best, and without a position none of them is drawn.
        if (g.OwnNodeId != 0 && g.Nodes.TryGetValue(g.OwnNodeId, out var self) && !self.HasPosition && self.Partners.Count > 0)
            list.Add(new Finding(FindingSeverity.Warning, "StrObsFindOwnNoPosition", Array.Empty<object>(),
                "StrObsFindOwnNoPositionDetail", new object[] { self.Partners.Count }, Array.Empty<uint>(), FindingAction.SetSite, g.OwnNodeId));

        // ── our own station hangs on a single neighbour ──
        // Who we hear ourselves is known completely, so this one is no guess: everything we reach over
        // the radio runs through that node. It is named once, here, and not again in the list below.
        uint onlyNeighbour = 0;
        if (g.OwnNodeId != 0 && g.Nodes.TryGetValue(g.OwnNodeId, out var me) && me.Partners.Count == 1 && s.ReachableFromOwn > 1)
        {
            onlyNeighbour = me.Partners.First();
            list.Add(new Finding(FindingSeverity.Warning, "StrObsFindOwnSingle", new object[] { Name(onlyNeighbour), s.ReachableFromOwn - 1 },
                "StrObsFindOwnSingleDetail", Array.Empty<object>(), new[] { onlyNeighbour }));
        }

        // ── structure: nodes others depend on ──
        foreach (var c in s.Critical.Where(c => c.Confirmed && c.Id != onlyNeighbour).Take(MaxCriticalListed))
            list.Add(new Finding(c.CutOff.Count >= CriticalAlertNodes ? FindingSeverity.Alert : FindingSeverity.Warning,
                "StrObsFindCritical", new object[] { Name(c.Id), c.CutOff.Count },
                "StrObsFindCriticalDetail", new object[] { c.ObservedCutOff, c.CutOff.Count },
                new[] { c.Id }.Concat(c.CutOff).ToList()));
        foreach (var c in s.Critical.Where(c => !c.Confirmed && c.Id != onlyNeighbour).Take(MaxCriticalListed))
        {
            // The traceroute that says most: to a node behind it that we hear over the radio and that relays.
            uint target = c.CutOff.Select(id => g.Nodes[id])
                .OrderByDescending(n => n.HeardOverRf).ThenByDescending(n => n.Relays).ThenByDescending(n => n.Partners.Count).ThenBy(n => n.Id)
                .First().Id;
            list.Add(new Finding(FindingSeverity.Info, "StrObsFindCriticalOpen", new object[] { Name(c.Id), c.CutOff.Count },
                "StrObsFindCriticalOpenDetail", new object[] { Name(target) },
                new[] { c.Id }.Concat(c.CutOff).ToList(), FindingAction.Traceroute, target));
        }

        // ── structure: nodes that carry the mesh ──
        // Nobody is cut off when such a node fails, so the list above does not name it. But a large share
        // of the connections then needs more relays than the hop limit allows.
        if (loads != null)
            foreach (var l in loads.Where(l => l.LoadBearing && g.Nodes.ContainsKey(l.Id)).Take(MaxLoadListed))
            {
                string role = MeshGraph.RoleLabel(g.Nodes[l.Id].Role);
                list.Add(new Finding(l.Heavy ? FindingSeverity.Warning : FindingSeverity.Info,
                    "StrObsFindLoad", new object[] { Name(l.Id), l.Share * 100 },
                    role.Length > 0 ? "StrObsFindLoadDetailRole" : "StrObsFindLoadDetail", new object[] { loadHopLimit, role },
                    new[] { l.Id }));
            }

        // ── groups without a known radio path to us ──
        if (g.OwnNodeId != 0 && g.Nodes.TryGetValue(g.OwnNodeId, out var own) && own.Partners.Count > 0)
        {
            var islands = s.Components.Where(c => c.Count >= 3 && !c.Contains(g.OwnNodeId)).ToList();
            if (islands.Count > 0)
                list.Add(new Finding(FindingSeverity.Info,
                    islands.Count == 1 ? "StrObsFindIslandsOne" : "StrObsFindIslands",
                    islands.Count == 1 ? new object[] { islands[0].Count } : new object[] { islands.Count, islands.Sum(c => c.Count) },
                    "StrObsFindIslandsDetail", Array.Empty<object>(), islands.SelectMany(c => c).Take(200).ToList()));
        }
        if (s.BeyondHopLimit > 0)
            list.Add(new Finding(FindingSeverity.Info,
                s.BeyondHopLimit == 1 ? "StrObsFindBeyondHopsOne" : "StrObsFindBeyondHops",
                s.BeyondHopLimit == 1 ? new object[] { s.HopLimit } : new object[] { s.BeyondHopLimit, s.HopLimit },
                "StrObsFindBeyondHopsDetail", Array.Empty<object>(),
                s.LinksFromOwn.Where(kv => kv.Value > s.HopLimit + 1).Select(kv => kv.Key).Take(200).ToList()));

        // ── how much the structure figures can speak about ──
        if (s.NodesHeard >= 5 && s.TopologyCoverage < LowCoverage)
            list.Add(onlineSourceOn
                ? new Finding(FindingSeverity.Info, "StrObsFindCoverage", new object[] { s.HeardNodesWithLink, s.NodesHeard, s.TopologyCoverage * 100 },
                    "StrObsFindCoverageDetail", Array.Empty<object>(), Array.Empty<uint>())
                : new Finding(FindingSeverity.Info, "StrObsFindCoverage", new object[] { s.HeardNodesWithLink, s.NodesHeard, s.TopologyCoverage * 100 },
                    "StrObsFindCoverageDetailOffline", Array.Empty<object>(), Array.Empty<uint>(), FindingAction.EnableOnlineSource));
        if (s.NodesOnlyViaMqtt > 0)
            list.Add(new Finding(FindingSeverity.Info, s.NodesOnlyViaMqtt == 1 ? "StrObsFindMqttOnlyOne" : "StrObsFindMqttOnly", new object[] { s.NodesOnlyViaMqtt },
                "StrObsFindMqttOnlyDetail", Array.Empty<object>(),
                g.Nodes.Values.Where(n => n.OnlyViaMqtt).Select(n => n.Id).Take(200).ToList()));

        return list.OrderByDescending(f => f.Severity).ToList();     // stable: keeps the order above within one severity
    }
}
