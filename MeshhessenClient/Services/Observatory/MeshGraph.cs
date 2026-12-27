namespace MeshhessenClient.Services.Observatory;

/// <summary>Where the knowledge of a radio link comes from. A link can carry several sources.</summary>
[Flags]
public enum LinkSources
{
    None            = 0,
    /// <summary>Our own radio heard the neighbour directly (0 hops, not MQTT).</summary>
    OwnReception    = 1,
    /// <summary>A hop of a traceroute this client saw.</summary>
    Traceroute      = 2,
    /// <summary>The observer listed the neighbour in a NeighborInfo packet we received.</summary>
    NeighborInfo    = 4,
    /// <summary>NeighborInfo, taken from the community map.</summary>
    MapNeighborInfo = 8,
    /// <summary>Traceroute hop, taken from the community map.</summary>
    MapTraceroute   = 16,
    /// <summary>Zero-hop reception at an MQTT gateway, taken from the community map.</summary>
    MapGateway      = 32,
    /// <summary>Not observed at all: a link the planner computed for a node that does not exist yet.</summary>
    Planned         = 64,
}

public static class LinkSourcesInfo
{
    /// <summary>What this client recorded itself.</summary>
    public const LinkSources Local = LinkSources.OwnReception | LinkSources.Traceroute | LinkSources.NeighborInfo;
    /// <summary>What came from the optional online source.</summary>
    public const LinkSources External = LinkSources.MapNeighborInfo | LinkSources.MapTraceroute | LinkSources.MapGateway;
    /// <summary>Sources that list everything the observer hears. A traceroute only shows the one path
    /// a packet took: it proves a link, it says nothing about the observer's other neighbours.</summary>
    public const LinkSources WholeNeighbourhood =
        LinkSources.OwnReception | LinkSources.NeighborInfo | LinkSources.MapNeighborInfo | LinkSources.MapGateway;

    public static bool HasLocal(this LinkSources e)    => (e & Local) != 0;
    public static bool HasExternal(this LinkSources e) => (e & External) != 0;
}

/// <summary>Antenna of a node as its operator entered it at the community map (today: MQTT gateways,
/// where the fields are mandatory). <paramref name="Type"/> is the map's own word, e.g. "rundstrahler"
/// or "richtantenne". <paramref name="BeamAngle"/> and <paramref name="Orientation"/> (compass degrees of
/// the main lobe) are only filled for a directional antenna.</summary>
public sealed record NodeAntenna(string Type, double? GainDbi, double? HeightM, string Placement, double? BeamAngle, double? Orientation)
{
    public bool IsEmpty => string.IsNullOrEmpty(Type) && GainDbi == null && HeightM == null && string.IsNullOrEmpty(Placement);
    /// <summary>A directional antenna whose beam width and main direction are known: only then can its
    /// pattern be computed. Without them it counts as radiating all around.</summary>
    public bool IsDirectional => AntennaPattern.IsDirectional(BeamAngle, Orientation);
}

/// <summary>What is known about a node before the graph is built. Several inputs for one node are merged:
/// what the client knows itself wins, the online source fills the gaps.</summary>
public sealed record GraphNodeInput(
    uint Id, string? Name = null, string? ShortName = null, string? Role = null,
    double? Lat = null, double? Lon = null, int? PrecisionBits = null,
    DateTime? LastHeardUtc = null, bool HeardOverRf = false, bool HeardViaMqtt = false, bool External = false,
    bool IsGateway = false, NodeAntenna? Antenna = null, bool Pinned = false, bool AntennaManual = false);

/// <summary>One directed observation: <paramref name="Observer"/> heard <paramref name="Neighbor"/>.</summary>
public sealed record GraphLinkInput(
    uint Observer, uint Neighbor, float? Snr, LinkSources Evidence,
    DateTime FirstSeenUtc, DateTime LastSeenUtc, int Samples = 1);

public sealed class GraphNode
{
    public uint Id { get; init; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    /// <summary>Half the edge of the cell the reported position was rounded to, in metres. Null = not known,
    /// 0 = exact. 13 precision bits are about 2.9 km, 15 bits about 730 m.</summary>
    public double? PositionUncertaintyM { get; set; }
    /// <summary>The position came from the online source, the client itself has none.</summary>
    public bool PositionFromMap { get; set; }
    /// <summary>The user set the site by hand in the observatory. It outranks every reported position.</summary>
    public bool PositionPinned { get; set; }
    public DateTime? LastHeardUtc { get; set; }
    /// <summary>This client received a packet of the node over the radio (any number of hops).</summary>
    public bool HeardOverRf { get; set; }
    public bool HeardViaMqtt { get; set; }
    /// <summary>This client received a packet of the node itself, over the radio or over MQTT.</summary>
    public bool Heard => HeardOverRf || HeardViaMqtt;
    /// <summary>Nothing the client recorded itself names the node: it only appears in the online source.</summary>
    public bool KnownOnlyFromMap { get; set; }
    public bool IsOwn { get; set; }
    /// <summary>The online source lists the node as an MQTT gateway (it sent a map report).</summary>
    public bool IsGateway { get; set; }
    public NodeAntenna? Antenna { get; set; }
    /// <summary>Height or gain of the antenna were entered by the user in the observatory. They outrank
    /// the map; kind, beam width and direction still come from the map.</summary>
    public bool AntennaManual { get; set; }
    /// <summary>The values the user entered, as entered (null where a value was left to the map).</summary>
    public NodeAntenna? ManualAntenna { get; set; }
    /// <summary>Whether the node rebroadcasts. The firmware relays in every role except CLIENT_MUTE
    /// (FloodingRouter::isRebroadcaster); a rebroadcast mode of NONE cannot be seen from outside.</summary>
    public bool Relays { get; set; } = true;
    /// <summary>Links in which this node is the observer.</summary>
    public List<GraphLink> Hears { get; } = new();
    /// <summary>Links in which this node is the one being heard.</summary>
    public List<GraphLink> HeardBy { get; } = new();
    /// <summary>Distinct partners, whatever the direction.</summary>
    public HashSet<uint> Partners { get; } = new();
    public bool HasPosition => Lat.HasValue && Lon.HasValue;
    public bool OnlyViaMqtt => HeardViaMqtt && !HeardOverRf;
    /// <summary>The node reports its whole neighbourhood from at least one source. Only then does a
    /// missing link of this node say anything.</summary>
    public bool ReportsNeighbourhood => Hears.Any(l => (l.Evidence & LinkSourcesInfo.WholeNeighbourhood) != 0);
}

public sealed class GraphLink
{
    public uint Observer { get; init; }
    public uint Neighbor { get; init; }
    public float? Snr { get; set; }
    public LinkSources Evidence { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public int Samples { get; set; }
}

/// <summary>The two directions of one pair of nodes. <see cref="A"/> is the smaller id.</summary>
public sealed class GraphEdge
{
    public uint A { get; init; }
    public uint B { get; init; }
    public GraphLink? AHearsB { get; set; }
    public GraphLink? BHearsA { get; set; }
    public bool Bidirectional => AHearsB != null && BHearsA != null;
    public LinkSources Evidence => (AHearsB?.Evidence ?? LinkSources.None) | (BHearsA?.Evidence ?? LinkSources.None);
    public DateTime LastSeenUtc => new[] { AHearsB?.LastSeenUtc, BHearsA?.LastSeenUtc }.Max() ?? DateTime.MinValue;
    /// <summary>The weaker of the two directions that are known: a link is as good as its worse direction.</summary>
    public float? WeakestSnr
    {
        get
        {
            var v = new[] { AHearsB?.Snr, BHearsA?.Snr }.Where(s => s.HasValue).Select(s => s!.Value).ToList();
            return v.Count == 0 ? null : v.Min();
        }
    }
    public uint Other(uint id) => id == A ? B : A;
}

/// <summary>
/// The mesh as far as it was observed: nodes, directed links "who heard whom" and the pairs they form.
/// It is a picture of the observations, not of the mesh: a link that is missing here was not seen, which is
/// not the same as not being there. Pure data, built by <see cref="Build"/>.
/// </summary>
public sealed class MeshGraph
{
    public uint OwnNodeId { get; private init; }
    public IReadOnlyDictionary<uint, GraphNode> Nodes { get; private init; } = new Dictionary<uint, GraphNode>();
    public IReadOnlyList<GraphLink> Links { get; private init; } = Array.Empty<GraphLink>();
    public IReadOnlyList<GraphEdge> Edges { get; private init; } = Array.Empty<GraphEdge>();

    /// <summary>Half cell in metres of a Meshtastic position with this many precision bits (latitude).</summary>
    public static double? PrecisionToMeters(int? bits)
    {
        if (bits is not int b || b <= 0) return null;
        if (b >= 24) return 0;                                  // below two metres: exact for every purpose here
        return Math.Pow(2, 31 - b) * 1e-7 * 111_320.0;
    }

    /// <summary>Precision bits of a position that carries none, read from its bit pattern: the firmware
    /// clears the low bits and sets the highest cleared one, so a rounded latitude ends in a run of zero
    /// bits. Seven or more of them (a cell of at least 2.8 m) are taken as rounding; one position in 128
    /// that is exact by chance is read as rounded, which errs on the careful side.</summary>
    public static int? EstimatePrecisionBits(double latitude)
    {
        long li = (long)Math.Round(latitude * 1e7);
        if (li == 0) return null;
        int tz = 0;
        while (tz < 31 && ((li >> tz) & 1) == 0) tz++;
        return tz >= 7 ? 31 - tz : 32;
    }

    public static bool RoleRelays(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return true;
        string r = role.Replace("_", string.Empty).Trim();
        return !r.Equals("ClientMute", StringComparison.OrdinalIgnoreCase);
    }

    private static string RoleKey(string? role) => (role ?? string.Empty).Replace("_", string.Empty).Trim().ToUpperInvariant();

    /// <summary>The operator set the node up as infrastructure that always relays: ROUTER and ROUTER_LATE
    /// never cancel a rebroadcast (firmware, FloodingRouter::roleAllowsCancelingDupe), every other role
    /// drops its own when it hears another station relay the packet first. REPEATER is the same idea in
    /// older firmware. CLIENT_BASE does it for its favourites only and is not counted here.</summary>
    public static bool RoleIsRouter(string? role) => RoleKey(role) is "ROUTER" or "ROUTERLATE" or "REPEATER" or "ROUTERCLIENT";

    /// <summary>A role as a readable word, whatever spelling it arrived in ("ROUTER_LATE", "RouterLate").</summary>
    public static string RoleLabel(string? role) => RoleKey(role) switch
    {
        "" => string.Empty,
        "CLIENT" => "Client", "CLIENTMUTE" => "Client Mute", "CLIENTBASE" => "Client Base", "CLIENTHIDDEN" => "Client Hidden",
        "ROUTER" => "Router", "ROUTERLATE" => "Router Late", "ROUTERCLIENT" => "Router Client", "REPEATER" => "Repeater",
        "TRACKER" => "Tracker", "SENSOR" => "Sensor", "TAK" => "TAK", "TAKTRACKER" => "TAK Tracker", "LOSTANDFOUND" => "Lost and Found",
        _ => role!.Trim(),
    };

    /// <summary>
    /// Whether a number can be a node at all. 0 is "none" and 0xFFFFFFFF is the broadcast address; the
    /// firmware also writes the latter into a traceroute for a hop that did not enter itself
    /// (TraceRouteModule::insertUnknownHops). Such a hop is unknown, not a node: it appeared in the
    /// Observatory as "!ffffffff" with links to everything that was ever reached through an unknown hop.
    /// </summary>
    public static bool IsNodeId(uint id) => id != 0 && id != 0xFFFFFFFF;

    public static MeshGraph Build(uint ownNodeId, IEnumerable<GraphNodeInput> nodes, IEnumerable<GraphLinkInput> links)
    {
        var map = new Dictionary<uint, GraphNode>();
        var knownLocally = new HashSet<uint>();
        GraphNode Node(uint id)
        {
            if (!map.TryGetValue(id, out var n))
                map[id] = n = new GraphNode { Id = id, Name = $"!{id:x8}", ShortName = $"{id & 0xFFFF:x4}" };
            return n;
        }

        // The client's own knowledge first, then the online source for what is still missing.
        foreach (var input in nodes.Where(n => IsNodeId(n.Id)).OrderBy(n => n.External))
        {
            var n = Node(input.Id);
            bool placeholderName = n.Name.StartsWith('!');
            if (!string.IsNullOrWhiteSpace(input.Name) && (placeholderName || !input.External)) n.Name = input.Name!;
            if (!string.IsNullOrWhiteSpace(input.ShortName) && (n.ShortName.Length == 4 && placeholderName || !input.External)) n.ShortName = input.ShortName!;
            if (!string.IsNullOrWhiteSpace(input.Role) && (string.IsNullOrEmpty(n.Role) || !input.External)) n.Role = input.Role!;
            if (input.Lat is double la && input.Lon is double lo && IsUsablePosition(la, lo)
                && (input.Pinned || !n.PositionPinned && (!n.HasPosition || !input.External && n.PositionFromMap)))
            {
                n.Lat = la; n.Lon = lo;
                n.PositionUncertaintyM = input.Pinned ? 0 : PrecisionToMeters(input.PrecisionBits);
                n.PositionFromMap = input.External && !input.Pinned;
                n.PositionPinned |= input.Pinned;
            }
            if (input.LastHeardUtc is DateTime heard && (n.LastHeardUtc == null || heard > n.LastHeardUtc)) n.LastHeardUtc = heard;
            n.IsGateway |= input.IsGateway;
            if (input.AntennaManual && input.Antenna is { } entered)
            {
                // what the user entered wins for height and gain; the rest stays as the map has it
                var basis = n.Antenna ?? new NodeAntenna(string.Empty, null, null, string.Empty, null, null);
                n.Antenna = basis with { HeightM = entered.HeightM ?? basis.HeightM, GainDbi = entered.GainDbi ?? basis.GainDbi };
                n.ManualAntenna = entered;
                n.AntennaManual = true;
            }
            else if (input.Antenna is { IsEmpty: false } recorded)
                n.Antenna = n.ManualAntenna is { } own
                    ? recorded with { HeightM = own.HeightM ?? recorded.HeightM, GainDbi = own.GainDbi ?? recorded.GainDbi }
                    : recorded;
            if (!input.External)
            {
                knownLocally.Add(input.Id);
                n.HeardOverRf |= input.HeardOverRf;
                n.HeardViaMqtt |= input.HeardViaMqtt;
            }
        }

        var linkMap = new Dictionary<(uint, uint), GraphLink>();
        foreach (var input in links)
        {
            if (!IsNodeId(input.Observer) || !IsNodeId(input.Neighbor) || input.Observer == input.Neighbor || input.Evidence == LinkSources.None) continue;
            var key = (input.Observer, input.Neighbor);
            if (!linkMap.TryGetValue(key, out var l))
            {
                linkMap[key] = new GraphLink
                {
                    Observer = input.Observer, Neighbor = input.Neighbor, Snr = input.Snr, Evidence = input.Evidence,
                    FirstSeenUtc = input.FirstSeenUtc, LastSeenUtc = input.LastSeenUtc, Samples = Math.Max(1, input.Samples),
                };
                continue;
            }
            // Own measurements outrank the online source; among equals the fresher reading counts.
            bool better = input.Snr.HasValue && (!l.Snr.HasValue
                || input.Evidence.HasLocal() && !l.Evidence.HasLocal()
                || input.Evidence.HasLocal() == l.Evidence.HasLocal() && input.LastSeenUtc >= l.LastSeenUtc);
            if (better) l.Snr = input.Snr;
            l.Evidence |= input.Evidence;
            if (input.FirstSeenUtc < l.FirstSeenUtc) l.FirstSeenUtc = input.FirstSeenUtc;
            if (input.LastSeenUtc > l.LastSeenUtc) l.LastSeenUtc = input.LastSeenUtc;
            l.Samples += Math.Max(1, input.Samples);
        }

        var edges = new Dictionary<(uint, uint), GraphEdge>();
        foreach (var l in linkMap.Values)
        {
            var o = Node(l.Observer); var nb = Node(l.Neighbor);
            o.Hears.Add(l); nb.HeardBy.Add(l);
            o.Partners.Add(nb.Id); nb.Partners.Add(o.Id);
            uint a = Math.Min(l.Observer, l.Neighbor), b = Math.Max(l.Observer, l.Neighbor);
            if (!edges.TryGetValue((a, b), out var e)) edges[(a, b)] = e = new GraphEdge { A = a, B = b };
            if (l.Observer == a) e.AHearsB = l; else e.BHearsA = l;
            if (l.Evidence.HasLocal()) { knownLocally.Add(l.Observer); knownLocally.Add(l.Neighbor); }
        }

        if (IsNodeId(ownNodeId))
        {
            var own = Node(ownNodeId);
            own.IsOwn = true;
            knownLocally.Add(ownNodeId);
        }
        foreach (var n in map.Values)
        {
            n.Relays = RoleRelays(n.Role);
            n.KnownOnlyFromMap = !knownLocally.Contains(n.Id);
        }

        return new MeshGraph
        {
            OwnNodeId = ownNodeId,
            Nodes = map,
            Links = linkMap.Values.OrderBy(l => l.Observer).ThenBy(l => l.Neighbor).ToList(),
            Edges = edges.Values.OrderBy(e => e.A).ThenBy(e => e.B).ToList(),
        };
    }

    /// <summary>Rejects the junk positions that circulate: null island and values out of range.</summary>
    public static bool IsUsablePosition(double lat, double lon) =>
        !double.IsNaN(lat) && !double.IsNaN(lon)
        && lat is >= -90 and <= 90 && lon is >= -180 and <= 180
        && !(Math.Abs(lat) < 0.01 && Math.Abs(lon) < 0.01);
}
