using MeshhessenClient.Services.Observatory;
using Microsoft.Data.Sqlite;

namespace MeshhessenClient.Services;

/// <summary>
/// Mesh observatory: the store for what an online source delivered, and the query that hands the graph
/// builder everything known about nodes and links. The online data lives in tables of its own
/// (<c>ext_nodes</c>, <c>ext_links</c>) and never touches <c>rf_links</c>: "Direct", "hears us" and the
/// Net LEDs rest on what this client recorded itself, and a server's view must not leak into them.
/// </summary>
public partial class TelemetryDatabaseService
{
    /// <summary>How long entries of the online source are kept after they were last seen there.</summary>
    public const int ExternalRetentionDays = 90;

    private static void EnsureObservatorySchema(SqliteConnection con)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS ext_nodes (
    source         TEXT    NOT NULL,   -- which online source, e.g. 'meshhessen-map'
    node_id        INTEGER NOT NULL,
    long_name      TEXT,
    short_name     TEXT,
    role           TEXT,
    hw_model       TEXT,
    latitude       REAL    NOT NULL,
    longitude      REAL    NOT NULL,
    precision_bits INTEGER,            -- NULL = not stated
    last_position  INTEGER,            -- when the node reported the position, as the source says
    updated        INTEGER NOT NULL,   -- when this client last saw the node in the source
    PRIMARY KEY (source, node_id)
);
CREATE TABLE IF NOT EXISTS ext_links (
    source     TEXT    NOT NULL,
    observer   INTEGER NOT NULL,       -- the node that HEARD
    neighbor   INTEGER NOT NULL,       -- the node that was heard
    kind       TEXT    NOT NULL,       -- 'ni' NeighborInfo | 'tr' traceroute hop | 'gw' zero-hop reception at a gateway
    snr        REAL,
    rssi       INTEGER,
    first_seen INTEGER NOT NULL,
    last_seen  INTEGER NOT NULL,       -- the source's own time of the latest reading
    samples    INTEGER NOT NULL DEFAULT 1,   -- how many distinct readings this client collected
    PRIMARY KEY (source, observer, neighbor, kind)
);
CREATE INDEX IF NOT EXISTS idx_extlinks_seen ON ext_links(last_seen);
-- Sites the user set by hand in the observatory (a node that sends no position, or only a blurred one).
-- Local only: never sent anywhere, used by the observatory alone.
CREATE TABLE IF NOT EXISTS node_site_pins (
    node_id   INTEGER PRIMARY KEY,
    latitude  REAL    NOT NULL,
    longitude REAL    NOT NULL,
    timestamp INTEGER NOT NULL
);
-- Antenna height and gain the user entered for a node in the observatory. Local only, like the site
-- pins; they outrank what the map has on record. NULL = not entered.
CREATE TABLE IF NOT EXISTS node_antenna_overrides (
    node_id   INTEGER PRIMARY KEY,
    height_m  REAL,
    gain_dbi  REAL,
    timestamp INTEGER NOT NULL
);
";
        cmd.ExecuteNonQuery();

        // Gateway flag and antenna (what the operators entered at the map), added after the tables.
        foreach (var col in new[] { "is_gateway INTEGER NOT NULL DEFAULT 0", "antenna_type TEXT", "antenna_gain REAL", "antenna_height_m REAL",
                                    "antenna_placement TEXT", "antenna_beam REAL", "antenna_orientation REAL", "antenna_checked INTEGER" })
        {
            try
            {
                using var add = con.CreateCommand();
                add.CommandText = "ALTER TABLE ext_nodes ADD COLUMN " + col;
                add.ExecuteNonQuery();
            }
            catch { /* column already exists */ }
        }
    }

    public void SetSitePin(uint nodeId, double lat, double lon, DateTime? nowUtc = null)
    {
        if (nodeId == 0 || !MeshGraph.IsUsablePosition(lat, lon)) return;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"INSERT INTO node_site_pins (node_id, latitude, longitude, timestamp) VALUES ($n, $lat, $lon, $ts)
ON CONFLICT(node_id) DO UPDATE SET latitude = excluded.latitude, longitude = excluded.longitude, timestamp = excluded.timestamp";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.Parameters.AddWithValue("$lat", lat);
            cmd.Parameters.AddWithValue("$lon", lon);
            cmd.Parameters.AddWithValue("$ts", ToUnix(nowUtc ?? DateTime.UtcNow));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Stores the antenna height and gain the user entered for a node (null = leave to the map).
    /// Both null removes the entry.</summary>
    public void SetAntennaOverride(uint nodeId, double? heightM, double? gainDbi, DateTime? nowUtc = null)
    {
        if (nodeId == 0) return;
        if (heightM is double h && (double.IsNaN(h) || h < 0 || h > 500)) heightM = null;
        if (gainDbi is double g && (double.IsNaN(g) || g < -10 || g > 30)) gainDbi = null;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            if (heightM == null && gainDbi == null) cmd.CommandText = "DELETE FROM node_antenna_overrides WHERE node_id = $n";
            else
            {
                cmd.CommandText = @"INSERT INTO node_antenna_overrides (node_id, height_m, gain_dbi, timestamp) VALUES ($n, $h, $g, $ts)
ON CONFLICT(node_id) DO UPDATE SET height_m = excluded.height_m, gain_dbi = excluded.gain_dbi, timestamp = excluded.timestamp";
                cmd.Parameters.AddWithValue("$h", (object?)heightM ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$g", (object?)gainDbi ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ts", ToUnix(nowUtc ?? DateTime.UtcNow));
            }
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearSitePin(uint nodeId)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM node_site_pins WHERE node_id = $n";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>The latest traceroute this client asked for towards each node since <paramref name="sinceUtc"/>.
    /// A request younger than the answer timeout is pending, not unanswered.</summary>
    public Dictionary<uint, TracerouteAttempt> GetRecentTraceroutes(DateTime sinceUtc, DateTime? nowUtc = null)
    {
        var result = new Dictionary<uint, TracerouteAttempt>();
        long closed = ToUnix(nowUtc ?? DateTime.UtcNow) - MeshHealthThresholds.TracerouteAnswerTimeoutSeconds;
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT dest_node, timestamp, answered_at FROM traceroute_requests WHERE timestamp >= $s ORDER BY timestamp";
        cmd.Parameters.AddWithValue("$s", ToUnix(sinceUtc));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            bool answered = !r.IsDBNull(2);
            result[(uint)r.GetInt64(0)] = new TracerouteAttempt(DateTime.UnixEpoch.AddSeconds(r.GetInt64(1)), answered,
                Pending: !answered && r.GetInt64(1) > closed);                 // still waiting for the answer
        }
        return result;
    }

    /// <summary>Nodes of the online source whose antenna was never asked for, or not since
    /// <paramref name="olderThanUtc"/>: the gateways first (the entry is mandatory for them), then every
    /// node that takes part in a link, in the map's data or in this client's own. A node without any link
    /// is not asked for: its antenna would change nothing in the picture. A directional antenna stored
    /// without its direction is asked for again (an earlier version could not read the direction).</summary>
    public List<uint> GetNodesNeedingAntenna(string source, DateTime olderThanUtc, int max)
    {
        var list = new List<uint>();
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
SELECT node_id FROM ext_nodes
WHERE source = $s
  AND (antenna_checked IS NULL OR antenna_checked < $t OR (antenna_type = 'richtantenne' AND antenna_orientation IS NULL))
  AND (is_gateway = 1 OR node_id IN (
        SELECT observer FROM ext_links WHERE source = $s UNION SELECT neighbor FROM ext_links WHERE source = $s
        UNION SELECT observer FROM rf_links UNION SELECT neighbor FROM rf_links))
ORDER BY is_gateway DESC, antenna_checked LIMIT $max";
        cmd.Parameters.AddWithValue("$s", source);
        cmd.Parameters.AddWithValue("$t", ToUnix(olderThanUtc));
        cmd.Parameters.AddWithValue("$max", max);
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add((uint)r.GetInt64(0));
        return list;
    }

    /// <summary>Takes over the map's whole antenna list: the listed nodes get their entry, every other
    /// node of the source has none. So an entry made, changed or removed at the map arrives with the next
    /// download.</summary>
    public void StoreAntennaList(string source, IReadOnlyDictionary<uint, NodeAntenna> antennas, DateTime nowUtc)
    {
        lock (_lock)
        {
            using var con = Open();
            using var tx = con.BeginTransaction();
            using (var clear = con.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = @"UPDATE ext_nodes SET antenna_type = NULL, antenna_gain = NULL, antenna_height_m = NULL, antenna_placement = NULL,
    antenna_beam = NULL, antenna_orientation = NULL, antenna_checked = $now WHERE source = $s";
                clear.Parameters.AddWithValue("$now", ToUnix(nowUtc));
                clear.Parameters.AddWithValue("$s", source);
                clear.ExecuteNonQuery();
            }
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"UPDATE ext_nodes SET antenna_type = $type, antenna_gain = $gain, antenna_height_m = $h, antenna_placement = $pl,
    antenna_beam = $beam, antenna_orientation = $ori WHERE source = $s AND node_id = $id";
            var pType = cmd.Parameters.Add("$type", SqliteType.Text); var pGain = cmd.Parameters.Add("$gain", SqliteType.Real);
            var pH = cmd.Parameters.Add("$h", SqliteType.Real);       var pPl = cmd.Parameters.Add("$pl", SqliteType.Text);
            var pBeam = cmd.Parameters.Add("$beam", SqliteType.Real); var pOri = cmd.Parameters.Add("$ori", SqliteType.Real);
            var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
            cmd.Parameters.AddWithValue("$s", source);
            static object V(object? v) => v ?? DBNull.Value;
            foreach (var (id, a) in antennas)
            {
                pType.Value = V(string.IsNullOrEmpty(a.Type) ? null : a.Type); pGain.Value = V(a.GainDbi); pH.Value = V(a.HeightM);
                pPl.Value = V(string.IsNullOrEmpty(a.Placement) ? null : a.Placement); pBeam.Value = V(a.BeamAngle); pOri.Value = V(a.Orientation);
                pId.Value = (long)id;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Remembers the antenna of a node, or that the map has none for it (null).</summary>
    public void StoreAntenna(string source, uint nodeId, NodeAntenna? antenna, DateTime nowUtc)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"UPDATE ext_nodes SET antenna_type = $type, antenna_gain = $gain, antenna_height_m = $h, antenna_placement = $pl,
    antenna_beam = $beam, antenna_orientation = $ori, antenna_checked = $now WHERE source = $s AND node_id = $id";
            static object V(object? v) => v ?? DBNull.Value;
            cmd.Parameters.AddWithValue("$type", V(string.IsNullOrEmpty(antenna?.Type) ? null : antenna!.Type));
            cmd.Parameters.AddWithValue("$gain", V(antenna?.GainDbi));
            cmd.Parameters.AddWithValue("$h", V(antenna?.HeightM));
            cmd.Parameters.AddWithValue("$pl", V(string.IsNullOrEmpty(antenna?.Placement) ? null : antenna!.Placement));
            cmd.Parameters.AddWithValue("$beam", V(antenna?.BeamAngle));
            cmd.Parameters.AddWithValue("$ori", V(antenna?.Orientation));
            cmd.Parameters.AddWithValue("$now", ToUnix(nowUtc));
            cmd.Parameters.AddWithValue("$s", source);
            cmd.Parameters.AddWithValue("$id", (long)nodeId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Adds one download of the community map to the local store. A link entry that is already
    /// known only counts as a new reading when the source's time moved on: the map keeps an entry for
    /// hours, and downloading it again is not a second observation.</summary>
    public void StoreMapSnapshot(string source, MeshMapSnapshot snap, DateTime nowUtc)
    {
        long now = ToUnix(nowUtc);
        lock (_lock)
        {
            using var con = Open();
            using var tx = con.BeginTransaction();

            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"
INSERT INTO ext_nodes (source, node_id, long_name, short_name, role, hw_model, latitude, longitude, precision_bits, last_position, updated, is_gateway)
VALUES ($s, $id, $ln, $sn, $role, $hw, $lat, $lon, $bits, $pos, $now, $gw)
ON CONFLICT(source, node_id) DO UPDATE SET
    long_name = excluded.long_name, short_name = excluded.short_name, role = excluded.role, hw_model = excluded.hw_model,
    latitude = excluded.latitude, longitude = excluded.longitude, precision_bits = excluded.precision_bits,
    last_position = excluded.last_position, updated = excluded.updated, is_gateway = excluded.is_gateway";
                var pS = cmd.Parameters.Add("$s", SqliteType.Text);       var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
                var pLn = cmd.Parameters.Add("$ln", SqliteType.Text);     var pSn = cmd.Parameters.Add("$sn", SqliteType.Text);
                var pRole = cmd.Parameters.Add("$role", SqliteType.Text); var pHw = cmd.Parameters.Add("$hw", SqliteType.Text);
                var pLat = cmd.Parameters.Add("$lat", SqliteType.Real);   var pLon = cmd.Parameters.Add("$lon", SqliteType.Real);
                var pBits = cmd.Parameters.Add("$bits", SqliteType.Integer); var pPos = cmd.Parameters.Add("$pos", SqliteType.Integer);
                var pNow = cmd.Parameters.Add("$now", SqliteType.Integer);
                var pGw = cmd.Parameters.Add("$gw", SqliteType.Integer);
                foreach (var n in snap.Nodes)
                {
                    pGw.Value = n.IsGateway ? 1 : 0;
                    pS.Value = source; pId.Value = (long)n.Id; pLn.Value = n.LongName; pSn.Value = n.ShortName;
                    pRole.Value = n.Role; pHw.Value = n.HwModel; pLat.Value = n.Lat; pLon.Value = n.Lon;
                    pBits.Value = n.PrecisionBits.HasValue ? n.PrecisionBits.Value : DBNull.Value;
                    pPos.Value = n.LastPositionUtc.HasValue ? ToUnix(n.LastPositionUtc.Value) : DBNull.Value;
                    pNow.Value = now;
                    cmd.ExecuteNonQuery();
                }
            }

            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"
INSERT INTO ext_links (source, observer, neighbor, kind, snr, rssi, first_seen, last_seen, samples)
VALUES ($s, $o, $n, $k, $snr, $rssi, $ts, $ts, 1)
ON CONFLICT(source, observer, neighbor, kind) DO UPDATE SET
    snr       = CASE WHEN $ts > last_seen THEN COALESCE($snr, snr)   ELSE snr  END,
    rssi      = CASE WHEN $ts > last_seen THEN COALESCE($rssi, rssi) ELSE rssi END,
    samples   = samples + (CASE WHEN $ts > last_seen THEN 1 ELSE 0 END),
    first_seen = MIN(first_seen, $ts),
    last_seen = MAX(last_seen, $ts)";
                var pS = cmd.Parameters.Add("$s", SqliteType.Text);    var pO = cmd.Parameters.Add("$o", SqliteType.Integer);
                var pN = cmd.Parameters.Add("$n", SqliteType.Integer); var pK = cmd.Parameters.Add("$k", SqliteType.Text);
                var pSnr = cmd.Parameters.Add("$snr", SqliteType.Real); var pRssi = cmd.Parameters.Add("$rssi", SqliteType.Integer);
                var pTs = cmd.Parameters.Add("$ts", SqliteType.Integer);
                foreach (var l in snap.Links)
                {
                    pS.Value = source; pO.Value = (long)l.Observer; pN.Value = (long)l.Neighbor; pK.Value = l.Kind;
                    pSnr.Value = l.Snr.HasValue ? l.Snr.Value : DBNull.Value;
                    pRssi.Value = l.Rssi.HasValue ? l.Rssi.Value : DBNull.Value;
                    pTs.Value = ToUnix(l.UpdatedUtc);
                    cmd.ExecuteNonQuery();
                }
            }

            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"
DELETE FROM ext_links WHERE source = $s AND last_seen < $cut;
DELETE FROM ext_nodes WHERE source = $s AND updated < $cut;
INSERT INTO meta (key, value) VALUES ($key, $now) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
                cmd.Parameters.AddWithValue("$s", source);
                cmd.Parameters.AddWithValue("$cut", now - ExternalRetentionDays * 86400L);
                cmd.Parameters.AddWithValue("$key", "ext_import:" + source);
                cmd.Parameters.AddWithValue("$now", now.ToString());
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Whether anything of an online source is in the store: it was downloaded at least once and
    /// not deleted since. Switching the source off keeps the data and only leaves it out of the picture.</summary>
    public bool HasExternalData(string source)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM meta WHERE key = $key) OR EXISTS(SELECT 1 FROM ext_nodes WHERE source = $s) OR EXISTS(SELECT 1 FROM ext_links WHERE source = $s)";
        cmd.Parameters.AddWithValue("$s", source);
        cmd.Parameters.AddWithValue("$key", "ext_import:" + source);
        return Convert.ToInt64(cmd.ExecuteScalar()) != 0;
    }

    /// <summary>Removes everything an online source delivered (the user asked for exactly that).</summary>
    public void ClearExternalData(string source)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM ext_links WHERE source = $s; DELETE FROM ext_nodes WHERE source = $s; DELETE FROM meta WHERE key = $key;";
            cmd.Parameters.AddWithValue("$s", source);
            cmd.Parameters.AddWithValue("$key", "ext_import:" + source);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>What the graph builder needs: nodes and links of the window, the client's own records
    /// first. <paramref name="ExternalLinks"/> counts the link entries of the online source in the store,
    /// also when they were not asked for.</summary>
    public sealed record ObservatoryInputs(List<GraphNodeInput> Nodes, List<GraphLinkInput> Links,
        DateTime? LastImportUtc, int ExternalLinks);

    /// <summary>
    /// Everything recorded about nodes and links in the last <paramref name="days"/> days. The client's own
    /// records are limited to the current analysis period (a changed preset is another mesh); links a
    /// NeighborInfo packet reported without an SNR are left out, because a neighbour table can carry
    /// nodes that were only heard over MQTT and those come without a reading.
    /// </summary>
    public ObservatoryInputs GetObservatoryInputs(int days, bool includeExternal, DateTime? nowUtc = null)
    {
        long nowTs = ToUnix(nowUtc ?? DateTime.UtcNow);
        long since = days <= 0 ? 0 : nowTs - days * 86400L;
        long localSince = AnalysisSince(since);
        var nodes = new List<GraphNodeInput>();
        var links = new List<GraphLinkInput>();
        DateTime? lastImport = null;
        int externalLinks = 0;
        static DateTime Utc(long ts) => DateTime.UnixEpoch.AddSeconds(ts);

        using var con = Open();

        // ── nodes this client heard ──
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = @"
SELECT node_id, MAX(timestamp),
       SUM(CASE WHEN rx_rssi IS NOT NULL AND (via_mqtt IS NULL OR via_mqtt = 0) THEN 1 ELSE 0 END),
       SUM(CASE WHEN via_mqtt = 1 THEN 1 ELSE 0 END)
FROM packet_rx WHERE timestamp >= $s AND timestamp <= $now GROUP BY node_id";
            cmd.Parameters.AddWithValue("$s", localSince);
            cmd.Parameters.AddWithValue("$now", nowTs);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                nodes.Add(new GraphNodeInput((uint)r.GetInt64(0), LastHeardUtc: Utc(r.GetInt64(1)),
                    HeardOverRf: r.GetInt64(2) > 0, HeardViaMqtt: r.GetInt64(3) > 0));
        }

        // ── their last stored position; the precision is read from the bit pattern ──
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = @"
SELECT node_id, latitude, longitude FROM node_positions p
WHERE id = (SELECT MAX(id) FROM node_positions WHERE node_id = p.node_id)";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                double lat = r.GetDouble(1), lon = r.GetDouble(2);
                if (!MeshGraph.IsUsablePosition(lat, lon)) continue;
                nodes.Add(new GraphNodeInput((uint)r.GetInt64(0), Lat: lat, Lon: lon, PrecisionBits: MeshGraph.EstimatePrecisionBits(lat)));
            }
        }

        // ── sites the user set by hand: they outrank every reported position ──
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT node_id, latitude, longitude FROM node_site_pins";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                nodes.Add(new GraphNodeInput((uint)r.GetInt64(0), Lat: r.GetDouble(1), Lon: r.GetDouble(2), PrecisionBits: 32, Pinned: true));
        }

        // ── antennas the user entered by hand: they outrank the map's entry ──
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT node_id, height_m, gain_dbi FROM node_antenna_overrides";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                nodes.Add(new GraphNodeInput((uint)r.GetInt64(0), AntennaManual: true,
                    Antenna: new NodeAntenna(string.Empty, r.IsDBNull(2) ? null : r.GetDouble(2), r.IsDBNull(1) ? null : r.GetDouble(1), string.Empty, null, null)));
        }

        // ── names and roles the client remembers for nodes the device no longer lists ──
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT node_id, short_name, long_name, role FROM node_identity";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                nodes.Add(new GraphNodeInput((uint)r.GetInt64(0),
                    Name: r.GetString(2).Length > 0 ? r.GetString(2) : null, ShortName: r.GetString(1).Length > 0 ? r.GetString(1) : null,
                    Role: r.GetString(3).Length > 0 ? r.GetString(3) : null));
        }

        // ── links this client recorded ──
        var history = new Dictionary<(long, long, string), (long first, int count)>();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT observer, neighbor, source, MIN(timestamp), COUNT(*) FROM rf_link_obs WHERE timestamp >= $s AND timestamp <= $now GROUP BY 1, 2, 3";
            cmd.Parameters.AddWithValue("$s", localSince);
            cmd.Parameters.AddWithValue("$now", nowTs);
            using var r = cmd.ExecuteReader();
            while (r.Read()) history[(r.GetInt64(0), r.GetInt64(1), r.GetString(2))] = (r.GetInt64(3), (int)r.GetInt64(4));
        }
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT observer, neighbor, source, snr, last_seen FROM rf_links WHERE last_seen >= $s AND last_seen <= $now";
            cmd.Parameters.AddWithValue("$s", localSince);
            cmd.Parameters.AddWithValue("$now", nowTs);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string src = r.GetString(2);
                float? snr = r.IsDBNull(3) ? null : (float)r.GetDouble(3);
                var evidence = src switch
                {
                    "rx"           => LinkSources.OwnReception,
                    "traceroute"   => LinkSources.Traceroute,
                    "neighborinfo" => LinkSources.NeighborInfo,
                    _              => LinkSources.None,
                };
                if (evidence == LinkSources.None) continue;
                if (evidence == LinkSources.NeighborInfo && snr == null) continue;     // unverified: may be an MQTT-heard entry
                long last = r.GetInt64(4);
                var (first, count) = history.TryGetValue((r.GetInt64(0), r.GetInt64(1), src), out var h) ? h : (last, 1);
                links.Add(new GraphLinkInput((uint)r.GetInt64(0), (uint)r.GetInt64(1), snr, evidence, Utc(Math.Min(first, last)), Utc(last), count));
            }
        }

        // ── the online source ──
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM ext_links WHERE last_seen >= $s";
            cmd.Parameters.AddWithValue("$s", since);
            externalLinks = (int)(long)cmd.ExecuteScalar()!;
        }
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT MAX(CAST(value AS INTEGER)) FROM meta WHERE key LIKE 'ext_import:%'";
            if (cmd.ExecuteScalar() is long ts && ts > 0) lastImport = Utc(ts);
        }
        if (includeExternal)
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = @"SELECT node_id, long_name, short_name, role, latitude, longitude, precision_bits,
       is_gateway, antenna_type, antenna_gain, antenna_height_m, antenna_placement, antenna_beam, antenna_orientation FROM ext_nodes";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    double? D(int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
                    string T(int i) => r.IsDBNull(i) ? string.Empty : r.GetString(i);
                    var antenna = new NodeAntenna(T(8), D(9), D(10), T(11), D(12), D(13));
                    nodes.Add(new GraphNodeInput((uint)r.GetInt64(0),
                        r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                        r.GetDouble(4), r.GetDouble(5), r.IsDBNull(6) ? null : r.GetInt32(6), External: true,
                        IsGateway: r.GetInt64(7) != 0, Antenna: antenna.IsEmpty ? null : antenna));
                }
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = "SELECT observer, neighbor, kind, snr, first_seen, last_seen, samples FROM ext_links WHERE last_seen >= $s AND last_seen <= $now";
                cmd.Parameters.AddWithValue("$s", since);
                cmd.Parameters.AddWithValue("$now", nowTs + 600);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var evidence = r.GetString(2) switch
                    {
                        "ni" => LinkSources.MapNeighborInfo,
                        "tr" => LinkSources.MapTraceroute,
                        "gw" => LinkSources.MapGateway,
                        _    => LinkSources.None,
                    };
                    if (evidence == LinkSources.None) continue;
                    links.Add(new GraphLinkInput((uint)r.GetInt64(0), (uint)r.GetInt64(1), r.IsDBNull(3) ? null : (float)r.GetDouble(3),
                        evidence, Utc(r.GetInt64(4)), Utc(r.GetInt64(5)), r.GetInt32(6)));
                }
            }
        }
        return new ObservatoryInputs(nodes, links, lastImport, externalLinks);
    }
}
