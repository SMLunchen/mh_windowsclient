namespace MeshhessenClient.Services.Observatory;

/// <summary>What a proposed chain of nodes is best at, like the choices of a car navigation.</summary>
public enum RouteKind { FewestNodes, BestReserve, Independent, Alternative }

/// <summary>One stop of a proposed chain: an end, an existing node, or a site for a new node
/// (<see cref="NodeId"/> 0). <paramref name="GroundM"/> = terrain height at the site, where known.</summary>
public sealed record RouteStop(double Lat, double Lon, uint NodeId, string Name, double? GroundM)
{
    public bool IsNew => NodeId == 0;
}

/// <summary>One radio link of a proposed chain. A measured link is one the mesh was observed with; a
/// computed one carries the score of <see cref="LinkPredictor"/>.</summary>
public sealed record RouteLeg(double DistanceKm, double Score, double TerrainLossDb, bool Measured, float? Snr)
{
    /// <summary>How far the computed link lies inside "plausible", in dB of score. Not an SNR: the model
    /// ranks links, it cannot promise a level. Positive = plausible with that much to spare.</summary>
    public double ReserveDb => LinkPredictor.PlausibleScore - Score;
    /// <summary>Margin by <see cref="LinkBudget"/>: 0 dB is where links practically end, from
    /// <see cref="LinkBudget.PlausibleMarginDb"/> on a link counts as plausible.</summary>
    public double MarginDb => LinkBudget.MarginDb(Score);
    public LinkLikelihood Likelihood => Measured ? LinkLikelihood.Plausible : LinkPredictor.Classify(Score);
}

public sealed record RouteProposal(RouteKind Kind, IReadOnlyList<RouteStop> Stops, IReadOnlyList<RouteLeg> Legs)
{
    public int NewNodes => Stops.Count(s => s.IsNew);
    /// <summary>Nodes between the two ends: each of them relays once.</summary>
    public int Relays => Stops.Count - 2;
    public double TotalKm => Legs.Sum(l => l.DistanceKm);
    /// <summary>Reserve of the weakest computed link; null when every link is a measured one.</summary>
    public double? WeakestReserveDb => Legs.Any(l => !l.Measured) ? Legs.Where(l => !l.Measured).Min(l => l.ReserveDb) : null;
    public double? WeakestMarginDb => WeakestReserveDb + LinkBudget.PlausibleMarginDb;
    public bool AllPlausible => Legs.All(l => l.Likelihood == LinkLikelihood.Plausible);
}

/// <param name="Direct">The direct link between the two ends by the model.</param>
/// <param name="Candidates">Sites for new nodes that were examined.</param>
/// <param name="EndsCoarse">An end has only a blurred position: the terrain around it says little.</param>
public sealed record RoutePlan(uint A, uint B, double DirectKm, RouteLeg? Direct, IReadOnlyList<RouteProposal> Proposals,
    int Candidates, bool WithTerrain, bool EndsCoarse, double NewHeightM, double NewGainDbi)
{
    public static RoutePlan Empty(uint a, uint b) => new(a, b, 0, null, Array.Empty<RouteProposal>(), 0, false, false, 0, 0);
}

/// <summary>
/// Finds chains of nodes that would connect two nodes: which sites would have to be set up so that every
/// link of the chain counts as plausible. Like a route search: the stops are the two ends, the existing
/// nodes (with the links they were observed with) and candidate sites for new nodes, the roads are radio
/// links by <see cref="LinkPredictor"/>.
///
/// Candidate sites are the highest points of a grid over the corridor between the two ends. That is a
/// first choice by terrain alone: whether a mast can stand there, who owns the ground and what grows
/// around it the model does not know. Between two existing nodes only observed links are used; a link
/// nobody has seen is not assumed. All of it inherits the limits of the model: classes, not levels.
/// </summary>
public static class LinkRoutePlanner
{
    public const int DefaultCandidates = 200;
    /// <summary>Most existing nodes taken into the search, the ones nearest to the direct line first.</summary>
    public const int MaxExistingNodes = 150;
    /// <summary>So many proposals are looked for, like the choices of a route search.</summary>
    public const int WantedProposals = 3;
    /// <summary>So often the search runs again around what the proposals so far use.</summary>
    public const int MaxAlternativeRounds = 8;
    /// <summary>A proposal with more reserve may cost this many more new nodes than the leanest one.</summary>
    public const int ReserveNodeBudget = 2;
    /// <summary>Antenna height of a node where neither the map nor the user says one: the same everywhere
    /// in the model (<see cref="LinkPredictor.DefaultHeightM"/>).</summary>
    public const double EndDefaultHeightM = LinkPredictor.DefaultHeightM;

    private sealed record Vertex(double Lat, double Lon, double HeightM, double GainDbi, NodeAntenna? Antenna, uint NodeId, string Name, double? GroundM, int Kind);   // 0 end, 1 existing, 2 new
    private readonly record struct Edge(int To, double Km, double Score, double Loss, bool Measured, float? Snr);

    public static RoutePlan Plan(MeshGraph g, uint a, uint b, Func<double, double, double?>? elev, double newHeightM, double newGainDbi,
        int maxCandidates = DefaultCandidates, CancellationToken ct = default, Func<double, double, bool?>? forest = null, LinkSettings? budget = null, Func<double, double, double>? canopy = null,
        Func<double, double, byte?>? landUse = null)
    {
        if (a == b || !g.Nodes.TryGetValue(a, out var na) || !g.Nodes.TryGetValue(b, out var nb) || !na.HasPosition || !nb.HasPosition)
            return RoutePlan.Empty(a, b);

        // a flat frame in kilometres around the middle, with the direct line as its first axis
        double lat0 = (na.Lat!.Value + nb.Lat!.Value) / 2, lon0 = (na.Lon!.Value + nb.Lon!.Value) / 2;
        double kmLat = 111.32, kmLon = 111.32 * Math.Cos(lat0 * Math.PI / 180);
        (double X, double Y) Km(double lat, double lon) => ((lon - lon0) * kmLon, (lat - lat0) * kmLat);
        var pa = Km(na.Lat.Value, na.Lon.Value);
        var pb = Km(nb.Lat.Value, nb.Lon.Value);
        double d = Math.Sqrt((pb.X - pa.X) * (pb.X - pa.X) + (pb.Y - pa.Y) * (pb.Y - pa.Y));
        double ux = d > 0.01 ? (pb.X - pa.X) / d : 1, uy = d > 0.01 ? (pb.Y - pa.Y) / d : 0;
        (double Lat, double Lon) Geo(double t, double u)
        {
            double x = pa.X + ux * t - uy * u, y = pa.Y + uy * t + ux * u;
            return (lat0 + y / kmLat, lon0 + x / kmLon);
        }
        (double T, double U) Along(double lat, double lon)
        {
            var p = Km(lat, lon);
            double dx = p.X - pa.X, dy = p.Y - pa.Y;
            return (dx * ux + dy * uy, -dx * uy + dy * ux);
        }

        Vertex Node(GraphNode n, int kind) => new(n.Lat!.Value, n.Lon!.Value, n.Antenna?.HeightM ?? LinkPredictor.DefaultHeightM,
            n.Antenna?.GainDbi ?? LinkPredictor.ReferenceGainDbi, n.Antenna, n.Id, n.Name, elev?.Invoke(n.Lat.Value, n.Lon.Value), kind);
        var vertices = new List<Vertex> { Node(na, 0), Node(nb, 0) };

        double width = Math.Clamp(0.3 * d, 6, 25), over = Math.Clamp(0.1 * d, 2, 10);

        // existing nodes around the corridor that relay and whose position can be used
        vertices.AddRange(g.Nodes.Values
            .Where(n => n.Id != a && n.Id != b && n.HasPosition && n.Relays && n.Partners.Count > 0 && (n.PositionUncertaintyM ?? 0) <= LinkPredictor.CoarsePositionM)
            .Select(n => (Node: n, At: Along(n.Lat!.Value, n.Lon!.Value)))
            .Where(x => x.At.T >= -over - 20 && x.At.T <= d + over + 20 && Math.Abs(x.At.U) <= width + 20)
            .OrderBy(x => Math.Abs(x.At.U) + Math.Max(0, Math.Max(-x.At.T, x.At.T - d))).ThenBy(x => x.Node.Id)
            .Take(MaxExistingNodes).Select(x => Node(x.Node, 1)));
        int firstNew = vertices.Count;

        // candidate sites: the highest point of each cell of a grid over the corridor
        double cell = Math.Clamp(Math.Sqrt((d + 2 * over) * 2 * width / Math.Max(10, maxCandidates)), 1.5, 8);
        for (double t = -over; t < d + over; t += cell)
            for (double u = -width; u < width; u += cell)
            {
                (double Lat, double Lon)? best = null;
                double? ground = null;
                if (elev == null) best = Geo(t + cell / 2, u + cell / 2);
                else
                    for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                        {
                            var p = Geo(t + (i + 0.5) * cell / 4, u + (j + 0.5) * cell / 4);
                            if (elev(p.Lat, p.Lon) is double h && (ground == null || h > ground)) { ground = h; best = p; }
                        }
                if (best is not { } site) continue;
                if (TriangulationService.HaversineKm(site.Lat, site.Lon, na.Lat.Value, na.Lon.Value) < 0.7
                    || TriangulationService.HaversineKm(site.Lat, site.Lon, nb.Lat.Value, nb.Lon.Value) < 0.7) continue;
                vertices.Add(new Vertex(site.Lat, site.Lon, newHeightM, newGainDbi, null, 0, string.Empty, ground, 2));
            }
        int count = vertices.Count;

        // links: what was observed between existing nodes, and what the model computes wherever a new site is one end
        var edges = new List<Edge>[count];
        for (int i = 0; i < count; i++) edges[i] = new List<Edge>();
        var index = new Dictionary<uint, int>();
        for (int i = 0; i < firstNew; i++) index[vertices[i].NodeId] = i;
        var measured = new HashSet<(int, int)>();
        foreach (var e in g.Edges)
        {
            if (!index.TryGetValue(e.A, out int i) || !index.TryGetValue(e.B, out int j)) continue;
            double km = TriangulationService.HaversineKm(vertices[i].Lat, vertices[i].Lon, vertices[j].Lat, vertices[j].Lon);
            edges[i].Add(new Edge(j, km, double.NaN, 0, true, e.WeakestSnr));
            edges[j].Add(new Edge(i, km, double.NaN, 0, true, e.WeakestSnr));
            measured.Add((Math.Min(i, j), Math.Max(i, j)));
        }
        double Gain(Vertex from, Vertex to) => from.Kind == 2 ? from.GainDbi : LinkPredictor.GainTowards(from.Antenna, from.Lat, from.Lon, to.Lat, to.Lon);
        (double Score, double Km, double Loss) Compute(int i, int j)
        {
            Vertex v = vertices[i], w = vertices[j];
            var (score, km, loss) = LinkPredictor.Score(elev, v.Lat, v.Lon, v.HeightM, w.Lat, w.Lon, w.HeightM, Gain(v, w), Gain(w, v), canopy);
            // trees around a new site cost the links that leave it through them (existing nodes are left
            // alone: their position is often blurred, and their links are measured where it counts)
            if (forest != null)
            {
                if (v.Kind == 2) score += LinkPredictor.ForestLossDb(forest, v.Lat, v.Lon, v.HeightM, AntennaPattern.Bearing(v.Lat, v.Lon, w.Lat, w.Lon));
                if (w.Kind == 2) score += LinkPredictor.ForestLossDb(forest, w.Lat, w.Lon, w.HeightM, AntennaPattern.Bearing(w.Lat, w.Lon, v.Lat, v.Lon));
            }
            // the same for buildings: a new site in built-up area, by the land-use class of the map (see Clutter)
            if (landUse != null)
            {
                if (v.Kind == 2) score += Clutter.LandUseLossDb(landUse, v.Lat, v.Lon, v.HeightM, AntennaPattern.Bearing(v.Lat, v.Lon, w.Lat, w.Lon),
                    Clutter.TanElevation(v.GroundM, v.HeightM, w.GroundM, w.HeightM, km));
                if (w.Kind == 2) score += Clutter.LandUseLossDb(landUse, w.Lat, w.Lon, w.HeightM, AntennaPattern.Bearing(w.Lat, w.Lon, v.Lat, v.Lon),
                    Clutter.TanElevation(w.GroundM, w.HeightM, v.GroundM, v.HeightM, km));
            }
            // power, cable and modem setting of the new nodes against the setup the model was fitted on
            if (budget != null) score += LinkBudget.OffsetDb(budget, v.Kind == 2, w.Kind == 2);
            return (score, km, loss);
        }
        var computed = new List<(int I, int J, double Score, double Km, double Loss)>[count];
        Parallel.For(firstNew, count, new ParallelOptions { CancellationToken = ct }, i =>
        {
            var list = new List<(int, int, double, double, double)>();
            for (int j = 0; j < i; j++)
            {
                if (TriangulationService.HaversineKm(vertices[i].Lat, vertices[i].Lon, vertices[j].Lat, vertices[j].Lon) > LinkPredictor.MaxRangeKm) continue;
                var (score, km, loss) = Compute(i, j);
                if (score <= LinkPredictor.PossibleScore) list.Add((i, j, score, km, loss));
            }
            computed[i] = list;
        });
        for (int i = firstNew; i < count; i++)
            foreach (var (vi, vj, score, km, loss) in computed[i])
            {
                edges[vi].Add(new Edge(vj, km, score, loss, false, null));
                edges[vj].Add(new Edge(vi, km, score, loss, false, null));
            }
        var direct = Compute(0, 1);
        var directLeg = new RouteLeg(direct.Km, direct.Score, direct.Loss, false, null);
        if (!measured.Contains((0, 1)) && direct.Score <= LinkPredictor.PossibleScore)
        {
            edges[0].Add(new Edge(1, direct.Km, direct.Score, direct.Loss, false, null));
            edges[1].Add(new Edge(0, direct.Km, direct.Score, direct.Loss, false, null));
        }

        // the search: fewest new nodes first, then fewest links, then the better links
        List<(int V, Edge In)>? Path(double maxScore, bool useExisting, HashSet<int>? banned)
        {
            var cost = new double[count];
            Array.Fill(cost, double.PositiveInfinity);
            var from = new (int V, Edge E)[count];
            var done = new bool[count];
            cost[0] = 0;
            var queue = new PriorityQueue<int, double>();
            queue.Enqueue(0, 0);
            while (queue.TryDequeue(out int u, out _))
            {
                if (done[u]) continue;
                done[u] = true;
                if (u == 1) break;
                foreach (var e in edges[u])
                {
                    int kind = vertices[e.To].Kind;
                    if (done[e.To] || kind == 1 && !useExisting || banned != null && banned.Contains(e.To)) continue;
                    if (e.Measured ? !useExisting && !(u <= 1 && e.To <= 1) : e.Score > maxScore) continue;
                    double c = cost[u] + (kind == 2 ? 1000 : 0) + 1 + (e.Measured ? 0.1 : Math.Max(0, e.Score) / 200.0);
                    if (c >= cost[e.To]) continue;
                    cost[e.To] = c;
                    from[e.To] = (u, e);
                    queue.Enqueue(e.To, c);
                }
            }
            if (double.IsInfinity(cost[1])) return null;
            var path = new List<(int, Edge)>();
            for (int v = 1; v != 0; v = from[v].V) path.Add((v, from[v].E));
            path.Reverse();
            return path;
        }

        var proposals = new List<RouteProposal>();
        var seen = new HashSet<string>();
        RouteProposal? Add(RouteKind kind, List<(int V, Edge In)>? path)
        {
            if (path == null || !seen.Add(string.Join(",", path.Select(p => p.V)))) return null;
            var stops = new List<RouteStop> { Stop(0, 0) };
            int fresh = 0;
            foreach (var (v, _) in path) stops.Add(Stop(v, vertices[v].Kind == 2 ? ++fresh : 0));
            var proposal = new RouteProposal(kind, stops, path.Select(p => new RouteLeg(p.In.Km, p.In.Score, p.In.Loss, p.In.Measured, p.In.Snr)).ToList());
            proposals.Add(proposal);
            return proposal;
        }
        RouteStop Stop(int v, int number) => new(vertices[v].Lat, vertices[v].Lon, vertices[v].NodeId,
            vertices[v].Kind == 2 ? number.ToString() : vertices[v].Name, vertices[v].GroundM);
        int NewIn(List<(int V, Edge In)> path) => path.Count(p => vertices[p.V].Kind == 2);

        // every link plausible if that can be done; otherwise chains that need a "possible" link are shown as such
        double limit = LinkPredictor.PlausibleScore;
        var lean = Path(limit, true, null);
        if (lean == null) { limit = LinkPredictor.PossibleScore; lean = Path(limit, true, null); }
        if (lean != null)
        {
            Add(RouteKind.FewestNodes, lean);
            // more reserve on every computed link, for at most a few more nodes
            for (double reserve = 24; reserve >= 3; reserve -= 3)
            {
                var p = Path(limit - reserve, true, null);
                if (p == null || NewIn(p) > NewIn(lean) + ReserveNodeBudget) continue;
                Add(RouteKind.BestReserve, p);
                break;
            }
            // a chain of its own, without anybody else's node in it
            Add(RouteKind.Independent, Path(limit, false, null));
            // and other ways, until there are three to choose from: what the proposals so far run over is
            // closed and the search runs again. First only the cells around their new sites, then the
            // existing nodes they use as well (a chain over existing nodes alone has no site to close).
            // Where no other chain stays within the class, one with links of the class "possible" is
            // shown, and marked as such by its links.
            var sites = new HashSet<int>();
            var all = new HashSet<int>();
            for (int round = 0; round < MaxAlternativeRounds && proposals.Count < WantedProposals; round++)
            {
                foreach (var p in proposals)
                    foreach (var stop in p.Stops.Skip(1).SkipLast(1))
                    {
                        if (!stop.IsNew) { if (index.TryGetValue(stop.NodeId, out int existing)) all.Add(existing); continue; }
                        for (int v = firstNew; v < count; v++)
                            if (TriangulationService.HaversineKm(stop.Lat, stop.Lon, vertices[v].Lat, vertices[v].Lon) <= cell * 1.5) { sites.Add(v); all.Add(v); }
                    }
                if (all.Count == 0) break;                         // the direct link alone: nothing to go around
                int had = proposals.Count;
                foreach (double within in limit < LinkPredictor.PossibleScore ? new[] { limit, LinkPredictor.PossibleScore } : new[] { limit })
                    foreach (var closed in new[] { sites, all })
                        if (proposals.Count == had && closed.Count > 0) Add(RouteKind.Alternative, Path(within, true, closed));
                if (proposals.Count == had) break;                 // nothing else in the corridor
            }
        }

        bool coarse = (na.PositionUncertaintyM ?? 0) > LinkPredictor.CoarsePositionM || (nb.PositionUncertaintyM ?? 0) > LinkPredictor.CoarsePositionM;
        return new RoutePlan(a, b, direct.Km, directLeg, proposals, count - firstNew, elev != null, coarse, newHeightM, newGainDbi);
    }
}
