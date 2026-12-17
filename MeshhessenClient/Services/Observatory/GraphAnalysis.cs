namespace MeshhessenClient.Services.Observatory;

/// <summary>A node whose failure would cut others off, as far as the observations go.</summary>
/// <param name="CutOff">Nodes that would lose their known connection to the main part.</param>
/// <param name="ObservedCutOff">How many of them report their own neighbourhood.</param>
/// <param name="Confirmed">At least half of the cut-off nodes report their neighbourhood, so the missing
/// alternative means something. Otherwise the dependency is only what was observed so far.</param>
public sealed record CriticalNode(uint Id, IReadOnlyList<uint> CutOff, int ObservedCutOff, bool Confirmed);

/// <summary>The part of the mesh that hangs directly on one critical node.</summary>
/// <param name="Members">The cut-off nodes that hang on no nearer critical node. Every node belongs to
/// one area only, so the areas can be drawn side by side.</param>
/// <param name="Access">Nearly everything we know of hangs on this node (<see cref="GraphAnalysis.AccessShare"/>
/// of our own group): this is the observer's own way into the mesh, not an area of it.</param>
public sealed record DependencyArea(CriticalNode Node, IReadOnlyList<uint> Members, bool Access);

/// <summary>What a failure of one node would do to the reach of the reference node.</summary>
public sealed record FailureResult(uint Failed, uint Root, IReadOnlyList<uint> Lost, int ReachableBefore, int ReachableAfter);

public sealed class GraphSummary
{
    public int NodesTotal { get; init; }
    /// <summary>Nodes this client heard itself (radio or MQTT).</summary>
    public int NodesHeard { get; init; }
    public int NodesHeardOverRf { get; init; }
    public int NodesOnlyViaMqtt { get; init; }
    public int NodesOnlyFromMap { get; init; }
    /// <summary>Heard nodes that take part in at least one known link.</summary>
    public int HeardNodesWithLink { get; init; }
    public int NodesWithLink { get; init; }
    public int NodesWithPosition { get; init; }
    public int Links { get; init; }
    public int Edges { get; init; }
    public int BidirectionalEdges { get; init; }
    public int EdgesOnlyFromMap { get; init; }
    /// <summary>Groups of nodes that are connected among themselves, largest first.</summary>
    public IReadOnlyList<IReadOnlyList<uint>> Components { get; init; } = Array.Empty<IReadOnlyList<uint>>();
    /// <summary>Radio links between us and each node we can reach over known links (1 = direct neighbour).</summary>
    public IReadOnlyDictionary<uint, int> LinksFromOwn { get; init; } = new Dictionary<uint, int>();
    public int HopLimit { get; init; }
    public int ReachableFromOwn { get; init; }
    /// <summary>Reachable over known links, but only with more relays than the hop limit allows.</summary>
    public int BeyondHopLimit { get; init; }
    public IReadOnlyList<CriticalNode> Critical { get; init; } = Array.Empty<CriticalNode>();
    /// <summary>Share of the heard nodes for which at least one link is known: how much of the mesh the
    /// structure figures can speak about at all.</summary>
    public double TopologyCoverage => NodesHeard > 0 ? (double)HeardNodesWithLink / NodesHeard : 0;
}

/// <summary>
/// Structure of the observed mesh. Meshtastic floods: every node that rebroadcasts passes a packet on, up
/// to the hop limit. So reach is "a chain of relaying nodes", and a node in the role CLIENT_MUTE can be an
/// end of such a chain but never a link in it. Links are taken as usable in both directions, also where
/// only one direction was observed: most radio links are, and one-way evidence is mostly a missing report.
/// </summary>
public static class GraphAnalysis
{
    /// <summary>A node counts as critical when at least this many others would be cut off. One leaf
    /// behind a node is the normal edge of a mesh, not a weak point of its structure.</summary>
    public const int MinCutOff = 2;

    /// <summary>Nodes reachable from <paramref name="start"/> over known links, with the number of radio
    /// links on the shortest way. <paramref name="without"/> = a node taken out of service.</summary>
    public static Dictionary<uint, int> Reach(MeshGraph g, uint start, uint? without = null) =>
        Reach(g, start, without is uint w ? new HashSet<uint> { w } : null);

    /// <summary>The same with several nodes taken out of service at once.</summary>
    public static Dictionary<uint, int> Reach(MeshGraph g, uint start, IReadOnlySet<uint>? without)
    {
        var dist = new Dictionary<uint, int>();
        if (!g.Nodes.ContainsKey(start) || without != null && without.Contains(start)) return dist;
        dist[start] = 0;
        var queue = new Queue<uint>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            uint u = queue.Dequeue();
            var node = g.Nodes[u];
            if (u != start && !node.Relays) continue;            // heard the packet, does not pass it on
            foreach (uint v in node.Partners)
            {
                if (without != null && without.Contains(v) || dist.ContainsKey(v)) continue;
                dist[v] = dist[u] + 1;
                queue.Enqueue(v);
            }
        }
        return dist;
    }

    /// <summary>Connected groups by known links alone, whatever the roles. Largest first.</summary>
    public static List<IReadOnlyList<uint>> Components(MeshGraph g)
    {
        var seen = new HashSet<uint>();
        var result = new List<IReadOnlyList<uint>>();
        foreach (var n in g.Nodes.Values.Where(n => n.Partners.Count > 0).OrderBy(n => n.Id))
        {
            if (!seen.Add(n.Id)) continue;
            var comp = new List<uint>();
            var stack = new Stack<uint>();
            stack.Push(n.Id);
            while (stack.Count > 0)
            {
                uint u = stack.Pop();
                comp.Add(u);
                foreach (uint v in g.Nodes[u].Partners)
                    if (seen.Add(v)) stack.Push(v);
            }
            comp.Sort();
            result.Add(comp);
        }
        return result.OrderByDescending(c => c.Count).ThenBy(c => c[0]).ToList();
    }

    /// <summary>The node a group is looked at from: our own node if it belongs to the group, otherwise
    /// the best connected relaying node.</summary>
    public static uint RootOf(MeshGraph g, IReadOnlyList<uint> component)
    {
        if (g.OwnNodeId != 0 && component.Contains(g.OwnNodeId)) return g.OwnNodeId;
        return component.Select(id => g.Nodes[id])
            .OrderByDescending(n => n.Relays).ThenByDescending(n => n.Partners.Count).ThenBy(n => n.Id).First().Id;
    }

    public static FailureResult SimulateFailure(MeshGraph g, uint failed, uint? root = null)
    {
        // Looked at from our own node when it belongs to the same group as the failed one; a group we
        // have no known path into is looked at from its best connected node that stays in service.
        var comp = Components(g).FirstOrDefault(c => c.Contains(failed));
        uint from = root ?? 0;
        if (from == 0 && comp != null)
            from = g.OwnNodeId != 0 && g.OwnNodeId != failed && comp.Contains(g.OwnNodeId)
                ? g.OwnNodeId
                : comp.Where(id => id != failed).Select(id => g.Nodes[id])
                      .OrderByDescending(n => n.Relays).ThenByDescending(n => n.Partners.Count).ThenBy(n => n.Id)
                      .Select(n => n.Id).FirstOrDefault();
        if (from == 0 || from == failed || !g.Nodes.ContainsKey(from)) return new FailureResult(failed, 0, Array.Empty<uint>(), 0, 0);
        var before = Reach(g, from);
        var after  = Reach(g, from, without: failed);
        var lost = before.Keys.Where(id => id != failed && !after.ContainsKey(id)).OrderBy(id => id).ToList();
        return new FailureResult(failed, from, lost, before.Count - 1, after.Count - 1);
    }

    /// <summary>What the failure of several nodes at once would cut off. Looked at from our own node when
    /// it stays in service and has links; otherwise from the best connected relaying node that stays.</summary>
    public static FailureResult SimulateFailures(MeshGraph g, IReadOnlyCollection<uint> failed)
    {
        var set = failed.Where(g.Nodes.ContainsKey).ToHashSet();
        if (set.Count == 0) return new FailureResult(0, 0, Array.Empty<uint>(), 0, 0);
        if (set.Count == 1) return SimulateFailure(g, set.First());
        uint root = g.OwnNodeId != 0 && !set.Contains(g.OwnNodeId) && g.Nodes.TryGetValue(g.OwnNodeId, out var own) && own.Partners.Count > 0
            ? g.OwnNodeId
            : g.Nodes.Values.Where(n => !set.Contains(n.Id) && n.Partners.Count > 0)
                .OrderByDescending(n => n.Relays).ThenByDescending(n => n.Partners.Count).ThenBy(n => n.Id).Select(n => n.Id).FirstOrDefault();
        if (root == 0) return new FailureResult(set.First(), 0, Array.Empty<uint>(), 0, 0);
        var before = Reach(g, root);
        var after = Reach(g, root, set);
        var lost = before.Keys.Where(id => !set.Contains(id) && !after.ContainsKey(id)).OrderBy(id => id).ToList();
        return new FailureResult(set.First(), root, lost, before.Count - 1, after.Count - 1);
    }

    /// <summary>From this share of our own group on, a dependency is our own way into the mesh.</summary>
    public const double AccessShare = 0.8;

    /// <summary>The critical nodes with the area that hangs directly on each. Where one critical node
    /// lies behind another, its nodes count for the nearer one: the areas do not overlap.</summary>
    public static IReadOnlyList<DependencyArea> DependencyAreas(MeshGraph g, GraphSummary s)
    {
        var owner = new Dictionary<uint, uint>();
        foreach (var c in s.Critical.OrderByDescending(c => c.CutOff.Count).ThenBy(c => c.Id))      // the smallest last: it wins
            foreach (uint id in c.CutOff) owner[id] = c.Id;
        var areas = new List<DependencyArea>();
        foreach (var c in s.Critical)
        {
            var group = s.Components.FirstOrDefault(x => x.Contains(c.Id));
            int others = (group?.Count ?? 0) - 2;                                                   // without ourselves and the node itself
            bool access = g.OwnNodeId != 0 && group != null && group.Contains(g.OwnNodeId) && others > 0 && c.CutOff.Count >= AccessShare * others;
            areas.Add(new DependencyArea(c, c.CutOff.Where(id => owner[id] == c.Id).ToList(), access));
        }
        return areas;
    }

    public static GraphSummary Analyze(MeshGraph g, int hopLimit = 3)
    {
        var components = Components(g);
        var critical = new List<CriticalNode>();
        foreach (var comp in components.Where(c => c.Count >= 3))
        {
            uint root = RootOf(g, comp);
            var before = Reach(g, root);
            foreach (uint id in comp)
            {
                var node = g.Nodes[id];
                if (id == root || !node.Relays || node.Partners.Count < 2) continue;
                var after = Reach(g, root, without: id);
                var cut = before.Keys.Where(x => x != id && !after.ContainsKey(x)).OrderBy(x => x).ToList();
                if (cut.Count < MinCutOff) continue;
                int observed = cut.Count(x => g.Nodes[x].ReportsNeighbourhood);
                critical.Add(new CriticalNode(id, cut, observed, observed * 2 >= cut.Count));
            }
        }

        var fromOwn = g.OwnNodeId != 0 ? Reach(g, g.OwnNodeId) : new Dictionary<uint, int>();
        fromOwn.Remove(g.OwnNodeId);
        // hop limit = number of relays allowed, so a packet crosses at most hopLimit + 1 radio links
        int beyond = fromOwn.Values.Count(d => d > hopLimit + 1);

        var heard = g.Nodes.Values.Where(n => n.Heard && !n.IsOwn).ToList();
        return new GraphSummary
        {
            NodesTotal         = g.Nodes.Count,
            NodesHeard         = heard.Count,
            NodesHeardOverRf   = heard.Count(n => n.HeardOverRf),
            NodesOnlyViaMqtt   = heard.Count(n => n.OnlyViaMqtt),
            NodesOnlyFromMap   = g.Nodes.Values.Count(n => n.KnownOnlyFromMap),
            HeardNodesWithLink = heard.Count(n => n.Partners.Count > 0),
            NodesWithLink      = g.Nodes.Values.Count(n => n.Partners.Count > 0),
            NodesWithPosition  = g.Nodes.Values.Count(n => n.HasPosition),
            Links              = g.Links.Count,
            Edges              = g.Edges.Count,
            BidirectionalEdges = g.Edges.Count(e => e.Bidirectional),
            EdgesOnlyFromMap   = g.Edges.Count(e => !e.Evidence.HasLocal()),
            Components         = components,
            LinksFromOwn       = fromOwn,
            HopLimit           = hopLimit,
            ReachableFromOwn   = fromOwn.Count,
            BeyondHopLimit     = beyond,
            Critical           = critical.OrderByDescending(c => c.CutOff.Count).ThenBy(c => c.Id).ToList(),
        };
    }
}
