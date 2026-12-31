using System.IO;
using Microsoft.Data.Sqlite;
using MeshhessenClient.Models;

namespace MeshhessenClient.Services;

/// <summary>
/// SQLite-based telemetry storage. One DB file (telemetry.db) next to the EXE.
/// Thread-safe: all writes are serialized via _lock, reads use pooled connections.
/// </summary>
public partial class TelemetryDatabaseService : IDisposable
{
    private readonly string _connectionString;
    private readonly object _lock = new();
    private bool _disposed;

    // Position used for day/night classification (updated from MainWindow)
    public double Latitude  { get; set; } = 50.9;
    public double Longitude { get; set; } = 9.5;

    /// <summary>Our own node number once the connection reported it (0 = unknown). The mesh health score
    /// reads the channel utilization of this node and of its direct neighbours.</summary>
    public uint OwnNodeId
    {
        get => _ownNodeId;
        set
        {
            if (_ownNodeId == value) return;
            _ownNodeId = value;
            _analysisEpochTs = LoadAnalysisEpoch(value);
        }
    }
    private uint _ownNodeId;
    private long _analysisEpochTs;

    /// <summary>
    /// Start of the current analysis period of the connected node, null when its whole history counts.
    /// A node that changed its radio settings (region, modem preset or spreading factor, frequency) is
    /// in a different radio environment afterwards: the SNR of the same link changes with the bandwidth,
    /// the decoding limit with the spreading factor, and after a preset change it hears another mesh.
    /// Trends, baselines and link reserves that reach across such a change compare two different things,
    /// so every analysis behind the "Net:" strip starts at the change (see <see cref="NoteRadioSettings"/>).
    /// Charts and tables keep showing the whole history.
    /// </summary>
    public DateTime? AnalysisEpochUtc =>
        _analysisEpochTs > 0 ? DateTime.UnixEpoch.AddSeconds(_analysisEpochTs) : null;

    /// <summary>Window start of an analysis: never before the current analysis period.</summary>
    private long AnalysisSince(long since) => Math.Max(since, _analysisEpochTs);

    private long LoadAnalysisEpoch(uint ownNode)
    {
        if (ownNode == 0) return 0;
        try
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT timestamp FROM radio_settings_log WHERE own_node=$n ORDER BY rowid DESC LIMIT 1";
            cmd.Parameters.AddWithValue("$n", (long)ownNode);
            return cmd.ExecuteScalar() is long ts ? ts : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// Tells the database which radio settings the connected node runs (a compact signature, see
    /// LoRaAirtime.RadioSettingsSignature). The first sighting of a node is only remembered: nobody knows
    /// since when it has run them, so its history counts in full. When the signature differs from the
    /// one remembered last, a new analysis period starts now. Returns true in that case.
    /// </summary>
    public bool NoteRadioSettings(string signature, DateTime? nowUtc = null)
    {
        if (_ownNodeId == 0 || string.IsNullOrEmpty(signature)) return false;
        lock (_lock)
        {
            using var con = Open();
            string? last = null;
            using (var q = con.CreateCommand())
            {
                q.CommandText = "SELECT signature FROM radio_settings_log WHERE own_node=$n ORDER BY rowid DESC LIMIT 1";
                q.Parameters.AddWithValue("$n", (long)_ownNodeId);
                last = q.ExecuteScalar() as string;
            }
            if (last == signature) return false;

            long ts = last == null ? 0 : ToUnix(nowUtc ?? DateTime.UtcNow);
            using var ins = con.CreateCommand();
            ins.CommandText = "INSERT INTO radio_settings_log (own_node, timestamp, signature) VALUES ($n, $ts, $sig)";
            ins.Parameters.AddWithValue("$n", (long)_ownNodeId);
            ins.Parameters.AddWithValue("$ts", ts);
            ins.Parameters.AddWithValue("$sig", signature);
            ins.ExecuteNonQuery();
            _analysisEpochTs = ts;
            if (last != null)
                Logger.Info($"[Analysis] radio settings of !{_ownNodeId:x8} changed ({last} -> {signature}): new analysis period");
            return last != null;
        }
    }

    /// <summary>Since when the client has been receiving in the current session (null = not connected).
    /// Lets the reception rate tell "connected and nothing heard" from "not listening".</summary>
    public DateTime? ListeningSinceUtc { get; set; }

    /// <summary>SNR below which the mesh's modem preset cannot be decoded (set from the LoRa
    /// configuration of the connected node, see LoRaAirtime.SnrLimitDb). Default: LongFast.</summary>
    public float SnrLimitDb { get; set; } = -17.5f;

    /// <summary>Transmit airtime per hour the region allows, in percent (100 = no limit). Set from the
    /// LoRa configuration of the connected node.</summary>
    public float DutyCyclePercent { get; set; } = 100f;

    public TelemetryDatabaseService(string dbPath)
    {
        _connectionString = $"Data Source={dbPath};";
        InitSchema();
    }

    // ── Schema ────────────────────────────────────────────────────────────────

    private void InitSchema()
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
PRAGMA journal_mode=WAL;
PRAGMA synchronous=NORMAL;

CREATE TABLE IF NOT EXISTS packet_rx (
    id           INTEGER PRIMARY KEY AUTOINCREMENT,
    node_id      INTEGER NOT NULL,
    packet_id    INTEGER NOT NULL DEFAULT 0,
    timestamp    INTEGER NOT NULL,
    rx_snr       REAL,
    rx_rssi      INTEGER,
    hop_count    INTEGER,
    want_ack     INTEGER DEFAULT 0,
    ack_received INTEGER DEFAULT 0,
    via_mqtt     INTEGER,
    rx_node      INTEGER    -- the own node that received the packet; NULL = row from before 1.7.4.1
);
CREATE INDEX IF NOT EXISTS idx_pkt_node_time ON packet_rx(node_id, timestamp);
CREATE INDEX IF NOT EXISTS idx_pkt_id ON packet_rx(packet_id);
CREATE INDEX IF NOT EXISTS idx_pkt_time ON packet_rx(timestamp);

CREATE TABLE IF NOT EXISTS device_telemetry (
    id                  INTEGER PRIMARY KEY AUTOINCREMENT,
    node_id             INTEGER NOT NULL,
    timestamp           INTEGER NOT NULL,
    battery_percent     REAL,
    voltage             REAL,
    channel_utilization REAL,
    air_util_tx         REAL,
    uptime_seconds      INTEGER
);
CREATE INDEX IF NOT EXISTS idx_devtel_node_time ON device_telemetry(node_id, timestamp);

CREATE TABLE IF NOT EXISTS environment_telemetry (
    id                  INTEGER PRIMARY KEY AUTOINCREMENT,
    node_id             INTEGER NOT NULL,
    timestamp           INTEGER NOT NULL,
    temperature         REAL,
    relative_humidity   REAL,
    barometric_pressure REAL,
    iaq                 INTEGER
);
CREATE INDEX IF NOT EXISTS idx_envtel_node_time ON environment_telemetry(node_id, timestamp);

CREATE TABLE IF NOT EXISTS traceroute_hops (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    request_id      INTEGER NOT NULL,
    source_node_id  INTEGER NOT NULL,
    dest_node_id    INTEGER NOT NULL,
    timestamp       INTEGER NOT NULL,
    hop_index       INTEGER,
    node_id         INTEGER,
    snr_towards     REAL,
    snr_back        REAL,
    leg             INTEGER    -- 0 = way out, 1 = way back; NULL = row of the format before 1.7.4.1
);
CREATE INDEX IF NOT EXISTS idx_trhop_source ON traceroute_hops(source_node_id, timestamp);
CREATE INDEX IF NOT EXISTS idx_trhop_dest   ON traceroute_hops(dest_node_id, timestamp);

CREATE TABLE IF NOT EXISTS meta (
    key   TEXT PRIMARY KEY,
    value TEXT
);

CREATE TABLE IF NOT EXISTS local_stats (
    id                    INTEGER PRIMARY KEY AUTOINCREMENT,
    node_id               INTEGER NOT NULL,
    timestamp             INTEGER NOT NULL,
    noise_floor           INTEGER,
    num_packets_tx        INTEGER,
    num_packets_rx        INTEGER,
    num_packets_rx_bad    INTEGER,
    num_rx_dupe           INTEGER,
    num_tx_relay          INTEGER,
    num_tx_relay_canceled INTEGER,
    num_tx_dropped        INTEGER,
    num_online_nodes      INTEGER,
    num_total_nodes       INTEGER
);
CREATE INDEX IF NOT EXISTS idx_localstats_node_time ON local_stats(node_id, timestamp);

CREATE TABLE IF NOT EXISTS rf_links (
    observer  INTEGER NOT NULL,   -- node that HEARD the transmission
    neighbor  INTEGER NOT NULL,   -- node that was heard (direct RF, never MQTT)
    snr       REAL,               -- SNR in dB as measured by observer, NULL = unknown
    source    TEXT    NOT NULL,   -- 'rx' (0-hop reception) | 'traceroute' | 'neighborinfo'
    last_seen INTEGER NOT NULL,
    PRIMARY KEY (observer, neighbor, source)
);
CREATE INDEX IF NOT EXISTS idx_rflinks_neighbor ON rf_links(neighbor);

CREATE TABLE IF NOT EXISTS rf_link_obs (
    observer  INTEGER NOT NULL,   -- node that HEARD the transmission
    neighbor  INTEGER NOT NULL,   -- node that was heard
    snr       REAL    NOT NULL,   -- one SNR measurement (dB)
    source    TEXT    NOT NULL,   -- 'traceroute' | 'neighborinfo' ('rx' history lives in packet_rx)
    timestamp INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_rflinkobs_pair ON rf_link_obs(observer, neighbor, timestamp);

CREATE TABLE IF NOT EXISTS node_positions (
    id           INTEGER PRIMARY KEY AUTOINCREMENT,
    node_id      INTEGER NOT NULL,
    latitude     REAL    NOT NULL,
    longitude    REAL    NOT NULL,
    altitude     REAL,
    ground_speed REAL,
    ground_track REAL,
    timestamp    INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_nodepos_node_ts ON node_positions(node_id, timestamp DESC);

CREATE TABLE IF NOT EXISTS waypoints (
    id           INTEGER PRIMARY KEY,   -- waypoint ID from Meshtastic proto
    name         TEXT    NOT NULL,
    description  TEXT,
    latitude     REAL    NOT NULL,
    longitude    REAL    NOT NULL,
    expire       INTEGER,               -- Unix timestamp, NULL = never
    locked_to    INTEGER,               -- Node ID that owns it, NULL = anyone
    icon         INTEGER,               -- Unicode codepoint, 0 = default
    from_node    INTEGER,               -- Sender node ID
    received_at  INTEGER NOT NULL       -- local Unix timestamp when received
);

-- Funk-Echo: directed requests other stations sent to our node. One row per burst:
-- repeats of the same (node, type) within the aggregation window bump count/last_ts.
CREATE TABLE IF NOT EXISTS request_echo (
    id        INTEGER PRIMARY KEY AUTOINCREMENT,
    node_id   INTEGER NOT NULL,
    req_type  TEXT    NOT NULL,          -- RequestEchoType name
    first_ts  INTEGER NOT NULL,          -- Unix seconds (UTC)
    last_ts   INTEGER NOT NULL,
    count     INTEGER NOT NULL DEFAULT 1,
    hops      INTEGER,                   -- NULL = unknown
    via_mqtt  INTEGER NOT NULL DEFAULT 0,
    route     TEXT,                      -- traceroute request path towards us ('!id,!id,…')
    detail    TEXT,                      -- telemetry variant ('Device','Environment',…)
    expected  TEXT                       -- reply expectation code ('yes','prec:13','no-pos','sensor','auth')
);
CREATE INDEX IF NOT EXISTS idx_reqecho_ts   ON request_echo(last_ts);
CREATE INDEX IF NOT EXISTS idx_reqecho_node ON request_echo(node_id, req_type, last_ts);

-- Last broadcast free-text status per node (StatusMessage module, port 36)
CREATE TABLE IF NOT EXISTS node_status (
    node_id   INTEGER PRIMARY KEY,
    status    TEXT    NOT NULL,
    timestamp INTEGER NOT NULL
);

-- Last known identity (names, hardware, role) per node. The device NodeDB forgets it
-- (eviction, reboot, PKI packets only this client could decode); without this a
-- reconnect turned a known node back into a placeholder name.
CREATE TABLE IF NOT EXISTS node_identity (
    node_id    INTEGER PRIMARY KEY,
    short_name TEXT    NOT NULL DEFAULT '',
    long_name  TEXT    NOT NULL DEFAULT '',
    hw_model   TEXT    NOT NULL DEFAULT '',
    role       TEXT    NOT NULL DEFAULT '',
    timestamp  INTEGER NOT NULL
);

-- Node numbers that moved (firmware 2.8: number = crc32(public key), so a node is renumbered by the
-- 2.7 -> 2.8 upgrade, a factory reset or a new key). old_id's history was re-filed under new_id; a stale
-- row or packet still presenting old_id with the same key is not allowed to bring the old number back.
CREATE TABLE IF NOT EXISTS node_renumber (
    old_id    INTEGER PRIMARY KEY,
    new_id    INTEGER NOT NULL,
    key       TEXT    NOT NULL DEFAULT '',   -- public key (Base64) the move was recognised by, '' = own device
    timestamp INTEGER NOT NULL
);

-- Radio settings an own node was seen with, one row per change (see NoteRadioSettings). timestamp 0 =
-- first sighting, the settings may be older than the recordings. The latest row of a node starts its
-- current analysis period.
CREATE TABLE IF NOT EXISTS radio_settings_log (
    own_node  INTEGER NOT NULL,
    timestamp INTEGER NOT NULL,
    signature TEXT    NOT NULL
);

-- Every traceroute this client asked for, answered or not. The hop rows above only exist for answered
-- ones: judged by them alone, a path looks fine when four of five requests never came back.
CREATE TABLE IF NOT EXISTS traceroute_requests (
    request_id  INTEGER NOT NULL,   -- packet id of the request, the reply names it
    source_node INTEGER NOT NULL,   -- the own node that asked
    dest_node   INTEGER NOT NULL,
    timestamp   INTEGER NOT NULL,   -- when it was sent
    rf_only     INTEGER NOT NULL DEFAULT 0,
    answered_at INTEGER,            -- NULL = no usable reply (yet)
    PRIMARY KEY (request_id, source_node)
);
CREATE INDEX IF NOT EXISTS idx_trreq_time ON traceroute_requests(source_node, timestamp);
";
        cmd.ExecuteNonQuery();

        // Extend environment_telemetry with the full sensor set (migration for existing DBs).
        EnsureEnvironmentColumns(con);

        // Mesh observatory: what the optional online source delivered (TelemetryDatabaseService.Observatory.cs).
        EnsureObservatorySchema(con);

        // request_echo.detail / .expected — added after the table shipped.
        foreach (var col in new[] { "detail", "expected" })
        {
            try
            {
                using var add = con.CreateCommand();
                add.CommandText = $"ALTER TABLE request_echo ADD COLUMN {col} TEXT";
                add.ExecuteNonQuery();
            }
            catch { /* column already exists */ }
        }

        // packet_rx.via_mqtt — added with the RF-memory link classification (NodeInfo.Link). NULL = row predates
        // the column; such rows count as a radio reception only when they carry an RSSI (an MQTT reception has none).
        try
        {
            using var add = con.CreateCommand();
            add.CommandText = "ALTER TABLE packet_rx ADD COLUMN via_mqtt INTEGER";
            add.ExecuteNonQuery();
        }
        catch { /* column already exists */ }

        // Migration: LocalStats keep uptime and heap (reboot detection, resource hints).
        // channel_utilization / air_util_tx: LocalStats carry them too (a node asked for its LocalStats
        // reports them there and nowhere else); they were dropped.
        foreach (var col in new[] { "uptime_seconds INTEGER", "heap_free_bytes INTEGER", "heap_total_bytes INTEGER",
                                    "channel_utilization REAL", "air_util_tx REAL" })
        {
            try
            {
                using var add = con.CreateCommand();
                add.CommandText = "ALTER TABLE local_stats ADD COLUMN " + col;
                add.ExecuteNonQuery();
            }
            catch { /* column already exists */ }
        }

        // Migration: a reception names the own node that heard it since 1.7.4.1 (see OwnRx).
        try
        {
            using var add = con.CreateCommand();
            add.CommandText = "ALTER TABLE packet_rx ADD COLUMN rx_node INTEGER";
            add.ExecuteNonQuery();
        }
        catch { /* column already exists */ }

        // Migration: traceroute rows carry their leg since 1.7.4.1 (see InsertTracerouteHops).
        // Existing rows keep NULL and are read as the earlier format.
        try
        {
            using var add = con.CreateCommand();
            add.CommandText = "ALTER TABLE traceroute_hops ADD COLUMN leg INTEGER";
            add.ExecuteNonQuery();
        }
        catch { /* column already exists */ }

        // Cleanup (idempotent): SNR 0 in traceroute evidence means "no RF measurement"
        // (rx_snr of an MQTT-downlinked packet is 0; the firmware appends it unfiltered).
        // Earlier versions recorded such bridge segments as real 0 dB links — delete them;
        // the pair may never have heard each other over RF at all. For other sources the
        // LINK is real (own 0-hop reception / NeighborInfo), only the value is bogus → NULL.
        // The same for links to 0xFFFFFFFF: the unknown hop of a traceroute, recorded as a node before.
        using var fix = con.CreateCommand();
        fix.CommandText = @"
DELETE FROM rf_links WHERE source = 'traceroute' AND snr = 0;
UPDATE rf_links SET snr = NULL WHERE snr = 0;
DELETE FROM rf_link_obs WHERE snr = 0;
DELETE FROM rf_links    WHERE observer = 4294967295 OR neighbor = 4294967295;
DELETE FROM rf_link_obs WHERE observer = 4294967295 OR neighbor = 4294967295;";
        fix.ExecuteNonQuery();
    }

    /// <summary>Adds any environment metric column from <see cref="EnvironmentMetricInfo"/>
    /// that an older DB doesn't have yet. SQLite ADD COLUMN is cheap and non-destructive;
    /// column names come from the fixed registry (never user input).</summary>
    private void EnsureEnvironmentColumns(SqliteConnection con)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var pragma = con.CreateCommand())
        {
            pragma.CommandText = "PRAGMA table_info(environment_telemetry)";
            using var r = pragma.ExecuteReader();
            while (r.Read()) existing.Add(r.GetString(1)); // col 1 = name
        }
        foreach (var col in EnvironmentMetricInfo.Columns)
        {
            if (existing.Contains(col)) continue;
            using var alter = con.CreateCommand();
            alter.CommandText = $"ALTER TABLE environment_telemetry ADD COLUMN {col} REAL";
            alter.ExecuteNonQuery();
        }
    }

    // ── Write methods ─────────────────────────────────────────────────────────

    public void InsertNodePosition(uint nodeId, double lat, double lon, double? alt,
        float? speed, float? track, long unixTimestamp)
    {
        lock (_lock)
        {
            using var con = Open();

            // Duplicate guard: skip if same node had a position within 60s that is < 5m away
            using (var chk = con.CreateCommand())
            {
                chk.CommandText = @"
SELECT latitude, longitude FROM node_positions
WHERE node_id = $n AND timestamp >= $minTs
ORDER BY timestamp DESC LIMIT 1";
                chk.Parameters.AddWithValue("$n",     (long)nodeId);
                chk.Parameters.AddWithValue("$minTs", unixTimestamp - 60);
                using var rdr = chk.ExecuteReader();
                if (rdr.Read())
                {
                    var prevLat = rdr.GetDouble(0);
                    var prevLon = rdr.GetDouble(1);
                    if (HaversineMeters(lat, lon, prevLat, prevLon) < 5.0)
                        return;
                }
            }

            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO node_positions (node_id, latitude, longitude, altitude, ground_speed, ground_track, timestamp)
VALUES ($n, $lat, $lon, $alt, $spd, $trk, $ts)";
            cmd.Parameters.AddWithValue("$n",   (long)nodeId);
            cmd.Parameters.AddWithValue("$lat", lat);
            cmd.Parameters.AddWithValue("$lon", lon);
            cmd.Parameters.AddWithValue("$alt", alt.HasValue  ? alt.Value   : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$spd", speed.HasValue ? speed.Value : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$trk", track.HasValue ? track.Value : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$ts",  unixTimestamp);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Store a node's broadcast free-text status; empty status deletes the row.</summary>
    public void UpsertNodeStatus(uint nodeId, string status)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            if (string.IsNullOrWhiteSpace(status))
            {
                cmd.CommandText = "DELETE FROM node_status WHERE node_id = $n";
                cmd.Parameters.AddWithValue("$n", (long)nodeId);
            }
            else
            {
                cmd.CommandText = @"
INSERT INTO node_status (node_id, status, timestamp) VALUES ($n, $s, $ts)
ON CONFLICT(node_id) DO UPDATE SET status = $s, timestamp = $ts";
                cmd.Parameters.AddWithValue("$n",  (long)nodeId);
                cmd.Parameters.AddWithValue("$s",  status);
                cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            }
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Last known status per node, for backfilling after a restart. Statuses are
    /// rebroadcast every 12 h, so anything much older than that is likely stale.</summary>
    public Dictionary<uint, string> GetNodeStatuses(int maxAgeDays = 7)
    {
        var result = new Dictionary<uint, string>();
        long since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)maxAgeDays * 86400;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT node_id, status FROM node_status WHERE timestamp >= $since";
            cmd.Parameters.AddWithValue("$since", since);
            using var rdr = cmd.ExecuteReader();
            while (rdr.Read())
                result[(uint)rdr.GetInt64(0)] = rdr.GetString(1);
        }
        return result;
    }

    // ── Node identity (names / hardware / role the device NodeDB may forget) ──────

    public record NodeIdentity(uint NodeId, string ShortName, string LongName, string HwModel, string Role);

    /// <summary>Remember one node's identity (see <see cref="UpsertNodeIdentities"/>).</summary>
    public void UpsertNodeIdentity(NodeIdentity id) => UpsertNodeIdentities(new[] { id });

    /// <summary>Remember node identities in one transaction. Rows without any name are skipped (they would
    /// replace a real name with nothing); an empty hardware model / role keeps the stored value.</summary>
    public void UpsertNodeIdentities(IEnumerable<NodeIdentity> ids)
    {
        var rows = ids.Where(i => !string.IsNullOrEmpty(i.LongName) || !string.IsNullOrEmpty(i.ShortName)).ToList();
        if (rows.Count == 0) return;
        long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_lock)
        {
            using var con = Open();
            using var tx  = con.BeginTransaction();
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
INSERT INTO node_identity (node_id, short_name, long_name, hw_model, role, timestamp)
VALUES ($n, $s, $l, $h, $r, $ts)
ON CONFLICT(node_id) DO UPDATE SET
    short_name = $s,
    long_name  = $l,
    hw_model   = CASE WHEN $h = '' THEN hw_model ELSE $h END,
    role       = CASE WHEN $r = '' THEN role     ELSE $r END,
    timestamp  = $ts";
            var pN = cmd.Parameters.AddWithValue("$n", 0L);
            var pS = cmd.Parameters.AddWithValue("$s", string.Empty);
            var pL = cmd.Parameters.AddWithValue("$l", string.Empty);
            var pH = cmd.Parameters.AddWithValue("$h", string.Empty);
            var pR = cmd.Parameters.AddWithValue("$r", string.Empty);
            cmd.Parameters.AddWithValue("$ts", ts);
            foreach (var row in rows)
            {
                pN.Value = (long)row.NodeId;
                pS.Value = row.ShortName ?? string.Empty;
                pL.Value = row.LongName  ?? string.Empty;
                pH.Value = row.HwModel   ?? string.Empty;
                pR.Value = row.Role      ?? string.Empty;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>All stored identities, keyed by node id — loaded once per connection into the protocol
    /// service's cache so a NodeDB row without user can be named without a query per node.</summary>
    public Dictionary<uint, NodeIdentity> GetNodeIdentities()
    {
        var result = new Dictionary<uint, NodeIdentity>();
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT node_id, short_name, long_name, hw_model, role FROM node_identity";
            using var rdr = cmd.ExecuteReader();
            while (rdr.Read())
            {
                var id = (uint)rdr.GetInt64(0);
                result[id] = new NodeIdentity(id, rdr.GetString(1), rdr.GetString(2), rdr.GetString(3), rdr.GetString(4));
            }
        }
        return result;
    }

    public void DeleteOldNodePositions(int retentionHours)
    {
        if (retentionHours <= 0) return;
        var cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)retentionHours * 3600;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM node_positions WHERE timestamp < $cut";
            cmd.Parameters.AddWithValue("$cut", cutoff);
            cmd.ExecuteNonQuery();
        }
    }

    public record NodePositionEntry(double Lat, double Lon, double? Alt, float? Track, float? Speed, long Timestamp);

    public List<NodePositionEntry> GetNodePositionHistory(uint nodeId, int hours)
    {
        var result = new List<NodePositionEntry>();
        long since = hours > 0
            ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)hours * 3600
            : 0;

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
SELECT latitude, longitude, altitude, ground_track, ground_speed, timestamp
FROM node_positions
WHERE node_id = $n AND timestamp >= $since
ORDER BY timestamp ASC";
        cmd.Parameters.AddWithValue("$n",     (long)nodeId);
        cmd.Parameters.AddWithValue("$since", since);

        using var rdr = cmd.ExecuteReader();
        while (rdr.Read())
        {
            result.Add(new NodePositionEntry(
                Lat:       rdr.GetDouble(0),
                Lon:       rdr.GetDouble(1),
                Alt:       rdr.IsDBNull(2) ? null : rdr.GetDouble(2),
                Track:     rdr.IsDBNull(3) ? null : (float)rdr.GetDouble(3),
                Speed:     rdr.IsDBNull(4) ? null : (float)rdr.GetDouble(4),
                Timestamp: rdr.GetInt64(5)
            ));
        }
        return result;
    }

    // ── Write methods ─────────────────────────────────────────────────────────

    /// <param name="rxNode">Our own node that received the packet (0 = unknown). One telemetry.db
    /// serves every device the client connects to; what one of them heard says nothing about the
    /// radio surroundings of another.</param>
    public void InsertPacketRx(uint nodeId, uint packetId, DateTime timestamp, float snr, int rssi, int? hopCount, bool wantAck,
                               bool viaMqtt = false, uint rxNode = 0)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO packet_rx (node_id, packet_id, timestamp, rx_snr, rx_rssi, hop_count, want_ack, ack_received, via_mqtt, rx_node)
VALUES ($n, $pid, $ts, $snr, $rssi, $hops, $wa, 0, $mqtt, $rxn)";
            cmd.Parameters.AddWithValue("$n",    (long)nodeId);
            cmd.Parameters.AddWithValue("$pid",  (long)packetId);
            cmd.Parameters.AddWithValue("$ts",   ToUnix(timestamp));
            // No radio measurement (MQTT, API) arrives as RSSI 0 and SNR 0. An SNR of exactly 0.0 dB next
            // to a real RSSI is a reading like any other (the SNR comes in quarter-dB steps).
            bool measured = rssi != 0 || snr != 0f;
            cmd.Parameters.AddWithValue("$snr",  measured  ? snr  : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$rssi", rssi != 0 ? rssi : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$hops", hopCount.HasValue ? hopCount.Value : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$wa",   wantAck ? 1 : 0);
            cmd.Parameters.AddWithValue("$mqtt", viaMqtt ? 1 : 0);
            cmd.Parameters.AddWithValue("$rxn",  rxNode != 0 ? (long)rxNode : DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Remove the receptions filed under OUR OWN node number. Until 1.7.3.8 every packet the node
    /// handed the client was recorded in packet_rx — also what it generated itself (its telemetry and position
    /// readings for the app, texts typed on the device). None of that was received from anybody; it inflated
    /// the reception rate, the packets-per-hour series and the activity grid. Returns the rows removed.</summary>
    public int DeleteOwnPacketRx(uint myNodeId)
    {
        if (myNodeId == 0) return 0;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM packet_rx WHERE node_id = $me";
            cmd.Parameters.AddWithValue("$me", (long)myNodeId);
            return cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Direct reception as the SNR/RSSI queries define it: 0 hops (an unknown hop count is NOT local),
    /// not via MQTT. Rows older than the via_mqtt column pass; they never carry an RSSI/SNR for MQTT receptions.</summary>
    private const string DirectRxFilter = "hop_count = 0 AND (via_mqtt IS NULL OR via_mqtt = 0)";

    /// <summary>Remembers a traceroute this client asked for. Whether it is ever answered is the other
    /// half of the picture: <see cref="NoteTracerouteAnswered"/>.</summary>
    public void NoteTracerouteRequest(uint requestId, uint destNode, bool rfOnly, DateTime? nowUtc = null)
    {
        if (requestId == 0 || _ownNodeId == 0) return;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"INSERT OR IGNORE INTO traceroute_requests (request_id, source_node, dest_node, timestamp, rf_only)
VALUES ($r, $s, $d, $ts, $rf)";
            cmd.Parameters.AddWithValue("$r", (long)requestId);
            cmd.Parameters.AddWithValue("$s", (long)_ownNodeId);
            cmd.Parameters.AddWithValue("$d", (long)destNode);
            cmd.Parameters.AddWithValue("$ts", ToUnix(nowUtc ?? DateTime.UtcNow));
            cmd.Parameters.AddWithValue("$rf", rfOnly ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>A reply to one of our requests arrived. A reply to a request this client did not send
    /// (another app on the Virtual Node, an older version) matches no row and changes nothing.</summary>
    public void NoteTracerouteAnswered(uint requestId, DateTime answeredUtc)
    {
        if (requestId == 0 || _ownNodeId == 0) return;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "UPDATE traceroute_requests SET answered_at = $a WHERE request_id = $r AND source_node = $s AND answered_at IS NULL";
            cmd.Parameters.AddWithValue("$a", ToUnix(answeredUtc));
            cmd.Parameters.AddWithValue("$r", (long)requestId);
            cmd.Parameters.AddWithValue("$s", (long)_ownNodeId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// How many of the traceroutes the connected node asked for in the window were answered. A request
    /// younger than <see cref="MeshHealthThresholds.TracerouteAnswerTimeoutSeconds"/> is still open and
    /// counts for neither side. No answer does not prove that the request never reached its target:
    /// it says that no usable reply came back.
    /// destNode = 0: all targets.
    /// </summary>
    public (int requests, int answered) GetTracerouteSuccess(int days, DateTime? nowUtc = null, uint destNode = 0)
    {
        if (_ownNodeId == 0) return (0, 0);
        long nowTs = ToUnix(nowUtc ?? DateTime.UtcNow);
        long since = AnalysisSince(days <= 0 ? 0 : nowTs - days * 86400L);
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"SELECT COUNT(*), SUM(CASE WHEN answered_at IS NOT NULL THEN 1 ELSE 0 END)
FROM traceroute_requests
WHERE source_node = $s AND timestamp >= $since AND timestamp <= $now
  AND (answered_at IS NOT NULL OR timestamp <= $closed)" + (destNode != 0 ? " AND dest_node = $d" : "");
        cmd.Parameters.AddWithValue("$s", (long)_ownNodeId);
        cmd.Parameters.AddWithValue("$since", since);
        cmd.Parameters.AddWithValue("$now", nowTs);
        cmd.Parameters.AddWithValue("$closed", nowTs - MeshHealthThresholds.TracerouteAnswerTimeoutSeconds);
        if (destNode != 0) cmd.Parameters.AddWithValue("$d", (long)destNode);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return (0, 0);
        return ((int)r.GetInt64(0), r.IsDBNull(1) ? 0 : (int)r.GetInt64(1));
    }

    public void MarkAckReceived(uint packetId)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "UPDATE packet_rx SET ack_received=1 WHERE packet_id=$pid";
            cmd.Parameters.AddWithValue("$pid", (long)packetId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Stores one device reading. A battery level below zero means "not reported"; zero is an
    /// empty battery and is stored (it used to be dropped, at the one moment the value matters most).</summary>
    public void InsertDeviceTelemetry(uint nodeId, DateTime timestamp,
        float batteryPercent, float voltage, float channelUtil, float airTxUtil, uint uptimeSeconds)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO device_telemetry (node_id, timestamp, battery_percent, voltage, channel_utilization, air_util_tx, uptime_seconds)
VALUES ($n, $ts, $bat, $v, $cu, $au, $up)";
            cmd.Parameters.AddWithValue("$n",  (long)nodeId);
            cmd.Parameters.AddWithValue("$ts", ToUnix(timestamp));
            cmd.Parameters.AddWithValue("$bat", batteryPercent >= 0 ? batteryPercent : DBNull.Value);
            cmd.Parameters.AddWithValue("$v",   voltage > 0 ? voltage : DBNull.Value);
            cmd.Parameters.AddWithValue("$cu",  channelUtil >= 0 ? channelUtil : DBNull.Value);
            cmd.Parameters.AddWithValue("$au",  airTxUtil >= 0 ? airTxUtil : DBNull.Value);
            cmd.Parameters.AddWithValue("$up",  uptimeSeconds > 0 ? (long)uptimeSeconds : DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Inserts one environment reading. <paramref name="metrics"/> is keyed by
    /// <see cref="EnvironmentMetricInfo"/> metric Key (only present sensors); unknown keys
    /// are ignored. Columns are resolved from the registry, so this stores the full sensor
    /// set without a fixed signature.</summary>
    public void InsertEnvironmentTelemetry(uint nodeId, DateTime timestamp,
        IReadOnlyDictionary<string, double> metrics)
    {
        if (metrics == null || metrics.Count == 0) return;

        var cols = new List<string>();
        var vals = new List<double>();
        foreach (var kv in metrics)
        {
            var m = EnvironmentMetricInfo.ByKey(kv.Key);
            if (m == null) continue;               // ignore anything not in the registry
            cols.Add(m.Column);
            vals.Add(kv.Value);
        }
        if (cols.Count == 0) return;

        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            var colList = string.Join(", ", cols);
            var parList = string.Join(", ", cols.Select((_, i) => "$v" + i));
            cmd.CommandText =
                $"INSERT INTO environment_telemetry (node_id, timestamp, {colList}) VALUES ($n, $ts, {parList})";
            cmd.Parameters.AddWithValue("$n",  (long)nodeId);
            cmd.Parameters.AddWithValue("$ts", ToUnix(timestamp));
            for (int i = 0; i < vals.Count; i++)
                cmd.Parameters.AddWithValue("$v" + i, vals[i]);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Stores a LocalStats telemetry reading (newer firmware: noise floor, RX/TX
    /// packet counters, relay stats). Counters are cumulative since the node's last boot.
    /// noise_floor 0 = not reported → NULL.</summary>
    public void InsertLocalStats(uint nodeId, DateTime timestamp, Meshtastic.Protobufs.LocalStats ls)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO local_stats (node_id, timestamp, noise_floor, num_packets_tx, num_packets_rx,
    num_packets_rx_bad, num_rx_dupe, num_tx_relay, num_tx_relay_canceled, num_tx_dropped,
    num_online_nodes, num_total_nodes, uptime_seconds, heap_free_bytes, heap_total_bytes,
    channel_utilization, air_util_tx)
VALUES ($n, $ts, $noise, $tx, $rx, $rxbad, $dupe, $relay, $relayc, $drop, $online, $total, $up, $heapf, $heapt, $cu, $au)";
            cmd.Parameters.AddWithValue("$n",      (long)nodeId);
            cmd.Parameters.AddWithValue("$ts",     ToUnix(timestamp));
            cmd.Parameters.AddWithValue("$noise",  ls.NoiseFloor != 0 ? ls.NoiseFloor : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$tx",     (long)ls.NumPacketsTx);
            cmd.Parameters.AddWithValue("$rx",     (long)ls.NumPacketsRx);
            cmd.Parameters.AddWithValue("$rxbad",  (long)ls.NumPacketsRxBad);
            cmd.Parameters.AddWithValue("$dupe",   (long)ls.NumRxDupe);
            cmd.Parameters.AddWithValue("$relay",  (long)ls.NumTxRelay);
            cmd.Parameters.AddWithValue("$relayc", (long)ls.NumTxRelayCanceled);
            cmd.Parameters.AddWithValue("$drop",   (long)ls.NumTxDropped);
            // 0 = the firmware did not report the field; stored as "unknown", not as a reading.
            cmd.Parameters.AddWithValue("$up",    ls.UptimeSeconds  != 0 ? (long)ls.UptimeSeconds  : DBNull.Value);
            cmd.Parameters.AddWithValue("$heapf", ls.HeapFreeBytes  != 0 ? (long)ls.HeapFreeBytes  : DBNull.Value);
            cmd.Parameters.AddWithValue("$heapt", ls.HeapTotalBytes != 0 ? (long)ls.HeapTotalBytes : DBNull.Value);
            cmd.Parameters.AddWithValue("$online", (long)ls.NumOnlineNodes);
            cmd.Parameters.AddWithValue("$total",  (long)ls.NumTotalNodes);
            // Plain floats on the wire: the firmware always fills them, and an idle channel really reads 0.
            cmd.Parameters.AddWithValue("$cu", (double)ls.ChannelUtilization);
            cmd.Parameters.AddWithValue("$au", (double)ls.AirUtilTx);
            cmd.ExecuteNonQuery();
        }
    }

    public sealed class LocalStatsReading
    {
        public DateTime Timestamp { get; init; }
        public int?  NoiseFloor { get; init; }
        public long PacketsTx { get; init; }
        public long PacketsRx { get; init; }
        public long PacketsRxBad { get; init; }
        public long RxDupe { get; init; }
        public long TxRelay { get; init; }
        public long TxRelayCanceled { get; init; }
        public long TxDropped { get; init; }
        public long OnlineNodes { get; init; }
        public long TotalNodes { get; init; }
        /// <summary>Channel utilisation and own transmit share in percent as the LocalStats report gave
        /// them; null for rows stored before the client kept them.</summary>
        public float? ChannelUtilization { get; init; }
        public float? AirUtilTx { get; init; }
    }

    /// <summary>Rate series (per hour) derived from a cumulative local_stats counter:
    /// each point = (counterΔ / hoursΔ) between two consecutive readings, stamped at the
    /// later reading. A pair with a reboot in between is skipped: the uptime fell back, or the
    /// counter went down (reset, or wrapped at 32 bits). So are degenerate intervals
    /// (&lt; 1 min or &gt; 24 h apart). A counter can stand higher after a reboot than before it,
    /// so the uptime is looked at first.</summary>
    private List<TimeSeriesPoint> GetLocalStatsRateSeries(
        IEnumerable<uint> nodeIds, string col, int days, string metricName)
    {
        long since = Since(days);
        var result = new List<TimeSeriesPoint>();

        using var con = Open();
        foreach (var nodeId in nodeIds)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT timestamp, {col}, uptime_seconds FROM local_stats " +
                              $"WHERE node_id=$n AND timestamp>=$s AND {col} IS NOT NULL ORDER BY timestamp";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.Parameters.AddWithValue("$s", since);

            long prevTs = 0; double prevVal = double.NaN; long? prevUp = null;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long ts = r.GetInt64(0);
                double v = r.GetDouble(1);
                long? up = r.IsDBNull(2) ? null : r.GetInt64(2);
                bool rebooted = prevUp.HasValue && up.HasValue && up.Value < prevUp.Value;
                if (!double.IsNaN(prevVal))
                {
                    double dtHours = (ts - prevTs) / 3600.0;
                    double delta = v - prevVal;
                    if (dtHours >= 1.0 / 60 && dtHours <= 24 && delta >= 0 && !rebooted)
                        result.Add(new TimeSeriesPoint
                        {
                            NodeId    = nodeId,
                            Timestamp = FromUnix(ts),
                            Value     = delta / dtHours,
                            Metric    = metricName,
                        });
                }
                prevTs = ts; prevVal = v; prevUp = up;
            }
        }
        return result;
    }

    /// <summary>Most recent LocalStats reading of a node, or null if none stored.</summary>
    public LocalStatsReading? GetLatestLocalStats(uint nodeId)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
SELECT timestamp, noise_floor, num_packets_tx, num_packets_rx, num_packets_rx_bad,
       num_rx_dupe, num_tx_relay, num_tx_relay_canceled, num_tx_dropped,
       num_online_nodes, num_total_nodes, channel_utilization, air_util_tx
FROM local_stats WHERE node_id=$n ORDER BY timestamp DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LocalStatsReading
        {
            Timestamp       = FromUnix(r.GetInt64(0)),
            NoiseFloor      = r.IsDBNull(1) ? null : r.GetInt32(1),
            PacketsTx       = r.GetInt64(2),
            PacketsRx       = r.GetInt64(3),
            PacketsRxBad    = r.GetInt64(4),
            RxDupe          = r.GetInt64(5),
            TxRelay         = r.GetInt64(6),
            TxRelayCanceled = r.GetInt64(7),
            TxDropped       = r.GetInt64(8),
            OnlineNodes     = r.GetInt64(9),
            TotalNodes      = r.GetInt64(10),
            ChannelUtilization = r.IsDBNull(11) ? null : (float)r.GetDouble(11),
            AirUtilTx          = r.IsDBNull(12) ? null : (float)r.GetDouble(12),
        };
    }

    /// <summary>Records an observed direct RF link: <paramref name="observer"/> heard
    /// <paramref name="neighbor"/> at <paramref name="snr"/> dB. One row per
    /// (observer, neighbor, source); repeats update SNR + last_seen. Evidence sources:
    /// 'rx' = our own 0-hop non-MQTT reception, 'traceroute' = adjacent hop pair from a
    /// traceroute reply, 'neighborinfo' = a node's own NEIGHBORINFO_APP broadcast.</summary>
    private bool _rfStartMarkerSet;

    public void UpsertRfLink(uint observer, uint neighbor, float? snr, string source, DateTime timestamp)
    {
        if (observer == 0 || neighbor == 0 || observer == neighbor) return;
        // 0xFFFFFFFF is not a node: the broadcast address, and in a traceroute the firmware's mark for a hop
        // that did not enter itself. A link to it is a link to nobody.
        if (observer == 0xFFFFFFFF || neighbor == 0xFFFFFFFF) return;
        // SNR exactly 0 = "no measurement" in Meshtastic evidence (proto3 default /
        // rx_snr of a non-RF reception) — keep the link row, drop the bogus value.
        if (snr == 0f) snr = null;
        lock (_lock)
        {
            using var con = Open();

            // One-time marker: when RF-link collection began. The neighbor view uses it to
            // decide when sparse data (1–2 partners) is trustworthy rather than just young.
            if (!_rfStartMarkerSet)
            {
                using var meta = con.CreateCommand();
                meta.CommandText = "INSERT OR IGNORE INTO meta (key, value) VALUES ('rf_links_started', $v)";
                meta.Parameters.AddWithValue("$v", ToUnix(timestamp).ToString());
                meta.ExecuteNonQuery();
                _rfStartMarkerSet = true;
            }

            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO rf_links (observer, neighbor, snr, source, last_seen)
VALUES ($o, $n, $snr, $src, $ts)
ON CONFLICT(observer, neighbor, source)
DO UPDATE SET snr       = CASE WHEN $ts >= last_seen THEN COALESCE($snr, snr) ELSE snr END,
              last_seen = MAX(last_seen, $ts)";   // links are stamped with the HEARD time: a backlog packet
                                                   // delivered after connecting must not pull a fresher contact back
            cmd.Parameters.AddWithValue("$o",   (long)observer);
            cmd.Parameters.AddWithValue("$n",   (long)neighbor);
            cmd.Parameters.AddWithValue("$snr", snr.HasValue ? snr.Value : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$src", source);
            cmd.Parameters.AddWithValue("$ts",  ToUnix(timestamp));
            cmd.ExecuteNonQuery();

            // Measurement HISTORY (one row per observation) for robust medians — only
            // for sources without their own history table ('rx' is already in packet_rx).
            if (snr.HasValue && source != "rx")
            {
                using var obs = con.CreateCommand();
                obs.CommandText = @"
INSERT INTO rf_link_obs (observer, neighbor, snr, source, timestamp)
VALUES ($o, $n, $snr, $src, $ts)";
                obs.Parameters.AddWithValue("$o",   (long)observer);
                obs.Parameters.AddWithValue("$n",   (long)neighbor);
                obs.Parameters.AddWithValue("$snr", snr.Value);
                obs.Parameters.AddWithValue("$src", source);
                obs.Parameters.AddWithValue("$ts",  ToUnix(timestamp));
                obs.ExecuteNonQuery();
            }
        }
    }

    public class RfNeighbor
    {
        public uint      NeighborId   { get; set; }
        public string    NeighborName { get; set; } = "";
        public float?    SnrIn        { get; set; }  // selected node heard the partner at …
        public float?    SnrOut       { get; set; }  // partner heard the selected node at …
        // Each direction is its own measurement with its own age and source: two opposite readings can
        // lie days apart, so "both directions known" does not mean "both confirmed now". For the source
        // 'neighborinfo' the time is when the REPORT was heard; the firmware does not send when the
        // neighbour was measured.
        public DateTime? InAt         { get; set; }
        public string?   InSource     { get; set; }
        public DateTime? OutAt        { get; set; }
        public string?   OutSource    { get; set; }
        public List<string> Sources   { get; set; } = new();
        public DateTime  LastSeen     { get; set; }
    }

    /// <summary>Earliest packet ever recorded from this node (local time), or null.
    /// Persistent "first seen" across client restarts — the in-memory node list only
    /// knows the current session.</summary>
    public DateTime? GetFirstSeen(uint nodeId)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT MIN(timestamp) FROM packet_rx WHERE node_id=$n";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        var v = cmd.ExecuteScalar();
        return v is long unix and > 0 ? FromUnix(unix) : null;
    }

    /// <summary>Raw RF-link rows with a known SNR, recent first (for path-loss
    /// self-calibration against links whose both ends have GPS positions).</summary>
    public List<(uint Observer, uint Neighbor, float Snr)> GetRfLinkSnrRows(int days)
    {
        long since = Since(days);
        var result = new List<(uint, uint, float)>();
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT observer, neighbor, snr FROM rf_links WHERE snr IS NOT NULL AND last_seen >= $s";
        cmd.Parameters.AddWithValue("$s", since);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            result.Add(((uint)r.GetInt64(0), (uint)r.GetInt64(1), (float)r.GetDouble(2)));
        return result;
    }

    /// <summary>All individual SNR measurements for the direction "<paramref name="observer"/>
    /// heard <paramref name="neighbor"/>" within the window: traceroute/NeighborInfo
    /// observations from rf_link_obs, plus — when WE are the observer — every direct
    /// (0-hop) reception from packet_rx. Feed into a trimmed median for a robust value.</summary>
    public List<double> GetRfLinkSnrSamples(uint observer, uint neighbor, uint myNodeId, int days)
    {
        long since = Since(days);
        var samples = new List<double>();
        using var con = Open();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT snr FROM rf_link_obs WHERE observer=$o AND neighbor=$n AND timestamp>=$s";
            cmd.Parameters.AddWithValue("$o", (long)observer);
            cmd.Parameters.AddWithValue("$n", (long)neighbor);
            cmd.Parameters.AddWithValue("$s", since);
            using var r = cmd.ExecuteReader();
            while (r.Read()) samples.Add(r.GetDouble(0));
        }
        if (observer == myNodeId && myNodeId != 0)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = $@"
SELECT rx_snr FROM packet_rx
WHERE node_id=$n AND timestamp>=$s AND rx_snr IS NOT NULL
  AND {DirectRxFilter}";
            cmd.Parameters.AddWithValue("$n", (long)neighbor);
            cmd.Parameters.AddWithValue("$s", since);
            using var r = cmd.ExecuteReader();
            while (r.Read()) samples.Add(r.GetDouble(0));
        }
        return samples;
    }

    /// <summary>All direct-reception (0-hop) RSSI measurements of a node within the
    /// window — the raw series behind a robust median for triangulation.</summary>
    public List<double> GetDirectRssiSamples(uint nodeId, int days)
    {
        long since = Since(days);
        var samples = new List<double>();
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $@"
SELECT rx_rssi FROM packet_rx
WHERE node_id=$n AND timestamp>=$s AND rx_rssi IS NOT NULL AND rx_rssi != 0
  AND {DirectRxFilter}";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);
        using var r = cmd.ExecuteReader();
        while (r.Read()) samples.Add(r.GetInt64(0));
        return samples;
    }

    /// <summary>When RF-link collection started (first ever rf_links insert), or null.</summary>
    public DateTime? GetRfCollectionStart()
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key='rf_links_started'";
        var v = cmd.ExecuteScalar() as string;
        return long.TryParse(v, out var unix) ? FromUnix(unix) : null;
    }

    /// <summary>All direct-RF partners of <paramref name="nodeId"/> from collected link
    /// evidence, newest first. <paramref name="days"/> &gt; 0 limits to links confirmed
    /// within that window.</summary>
    public List<RfNeighbor> GetRfNeighbors(uint nodeId, int days, Dictionary<uint, string> nodeNames)
    {
        long since = Since(days);
        var byPartner = new Dictionary<uint, RfNeighbor>();

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
SELECT observer, neighbor, snr, source, last_seen
FROM rf_links
WHERE (observer = $n OR neighbor = $n) AND last_seen >= $s
ORDER BY last_seen ASC"; // newest row read last → deterministically wins the SNR columns
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            uint observer = (uint)r.GetInt64(0);
            uint neighbor = (uint)r.GetInt64(1);
            float? snr    = r.IsDBNull(2) ? null : (float)r.GetDouble(2);
            string source = r.GetString(3);
            var lastSeen  = FromUnix(r.GetInt64(4));

            uint partner = observer == nodeId ? neighbor : observer;
            if (!byPartner.TryGetValue(partner, out var row))
            {
                nodeNames.TryGetValue(partner, out var name);
                row = new RfNeighbor { NeighborId = partner, NeighborName = name ?? $"!{partner:x8}" };
                byPartner[partner] = row;
            }

            // observer == selected node ⇒ the selected node HEARD the partner (SnrIn)
            if (observer == nodeId) { if (snr.HasValue) { row.SnrIn = snr;  row.InAt = lastSeen;  row.InSource = source; } }
            else                    { if (snr.HasValue) { row.SnrOut = snr; row.OutAt = lastSeen; row.OutSource = source; } }
            if (!row.Sources.Contains(source)) row.Sources.Add(source);
            if (lastSeen > row.LastSeen) row.LastSeen = lastSeen;
        }

        return byPartner.Values.OrderByDescending(x => x.LastSeen).ToList();
    }

    /// <summary>
    /// Stores a traceroute as the firmware reports it (TraceRouteModule): two legs, and on each leg one
    /// row per node that RECEIVED the packet, with the SNR it measured.
    ///   leg 0, the way out:  every relay of <c>route</c> in order, then the destination.
    ///   leg 1, the way back: every relay of <c>route_back</c> in order, then our own node.
    /// So row i of a leg says: node_id heard the node before it (the previous row, or the sender of
    /// that leg for row 0) with this SNR. The way out fills snr_towards, the way back snr_back.
    ///
    /// Until 1.7.4 only the relays of the way back were stored, each with the way-out SNR of the same
    /// index. That is right for a path with one relay and wrong for every longer one, the last leg of
    /// either way was missing, and a direct connection had no SNR at all. Those rows stay readable:
    /// they have no leg (NULL), see <see cref="GetRecentTracerouteResults"/>.
    /// </summary>
    public void InsertTracerouteHops(TracerouteResult result)
    {
        // -128 (unknown hop) and raw 0 (MQTT segment) are no measurements, see IsNonRfSnr.
        static object Db(List<int> list, int index) =>
            index < list.Count && !Models.TracerouteResult.IsNonRfSnr(list[index]) ? list[index] / 4f : DBNull.Value;

        lock (_lock)
        {
            using var con = Open();
            using var tx = con.BeginTransaction();
            long ts = ToUnix(result.ReceivedAt);

            void Row(int leg, int hopIndex, uint node, object snrTowards, object snrBack)
            {
                using var cmd = con.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = @"
INSERT INTO traceroute_hops (request_id, source_node_id, dest_node_id, timestamp, leg, hop_index, node_id, snr_towards, snr_back)
VALUES ($rid, $src, $dst, $ts, $leg, $hi, $nid, $st, $sb)";
                cmd.Parameters.AddWithValue("$rid", (long)result.RequestId);
                cmd.Parameters.AddWithValue("$src", (long)result.SourceNodeId);
                cmd.Parameters.AddWithValue("$dst", (long)result.DestinationNodeId);
                cmd.Parameters.AddWithValue("$ts",  ts);
                cmd.Parameters.AddWithValue("$leg", leg);
                cmd.Parameters.AddWithValue("$hi",  hopIndex);
                cmd.Parameters.AddWithValue("$nid", (long)node);
                cmd.Parameters.AddWithValue("$st",  snrTowards);
                cmd.Parameters.AddWithValue("$sb",  snrBack);
                cmd.ExecuteNonQuery();
            }

            // The way out: relays, then the destination
            for (int i = 0; i < result.RouteForward.Count; i++)
                Row(0, i, result.RouteForward[i], Db(result.SnrTowards, i), DBNull.Value);
            Row(0, result.RouteForward.Count, result.DestinationNodeId, Db(result.SnrTowards, result.RouteForward.Count), DBNull.Value);

            // The way back: relays, then us. Very old firmware reports no way back at all; then there
            // is nothing to store for it.
            if (result.RouteBack.Count > 0 || result.SnrBack.Count > 0)
            {
                for (int i = 0; i < result.RouteBack.Count; i++)
                    Row(1, i, result.RouteBack[i], DBNull.Value, Db(result.SnrBack, i));
                Row(1, result.RouteBack.Count, result.SourceNodeId, DBNull.Value, Db(result.SnrBack, result.RouteBack.Count));
            }

            tx.Commit();
        }
    }

    public void RunRetentionCleanup(int retentionDays)
    {
        if (retentionDays <= 0) return;
        long cutoff = ToUnix(DateTime.UtcNow.AddDays(-retentionDays));
        lock (_lock)
        {
            using var con = Open();
            foreach (var table in new[] { "packet_rx", "device_telemetry", "environment_telemetry", "traceroute_hops" })
            {
                using var cmd = con.CreateCommand();
                cmd.CommandText = $"DELETE FROM {table} WHERE timestamp < $cutoff";
                cmd.Parameters.AddWithValue("$cutoff", cutoff);
                cmd.ExecuteNonQuery();
            }
            using (var echo = con.CreateCommand())
            {
                echo.CommandText = "DELETE FROM request_echo WHERE last_ts < $cutoff";
                echo.Parameters.AddWithValue("$cutoff", cutoff);
                echo.ExecuteNonQuery();
            }
            using var vacuum = con.CreateCommand();
            vacuum.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            vacuum.ExecuteNonQuery();
        }
        Logger.Info($"TelemetryDB: retention cleanup done (>{retentionDays}d removed)");
    }

    // ── Query: Signal ─────────────────────────────────────────────────────────

    public SignalStats GetSignalStats(uint nodeId, int days)
    {
        long since = Since(days);
        var rows = new List<(long ts, float snr, int? rssi)>();

        using var con = Open();
        using var cmd = con.CreateCommand();
        // Direct receptions only: the rx_snr of a relayed packet is the SNR of the last relay.
        cmd.CommandText = "SELECT timestamp, rx_snr, rx_rssi FROM packet_rx WHERE node_id=$n AND timestamp>=$s AND rx_snr IS NOT NULL " +
                          $"AND {DirectRxFilter} ORDER BY timestamp";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            rows.Add(((long)r.GetInt64(0), (float)r.GetDouble(1), r.IsDBNull(2) ? null : (int?)r.GetInt32(2)));

        using var cnt = con.CreateCommand();
        cnt.CommandText = "SELECT COUNT(*) FROM packet_rx WHERE node_id=$n AND timestamp>=$s";
        cnt.Parameters.AddWithValue("$n", (long)nodeId);
        cnt.Parameters.AddWithValue("$s", since);
        int total = (int)(long)cnt.ExecuteScalar()!;

        var day   = rows.Where(x => IsDay(x.ts)).ToList();
        var night = rows.Where(x => !IsDay(x.ts)).ToList();
        var withRssi = rows.Where(x => x.rssi.HasValue).ToList();

        return new SignalStats
        {
            Days         = days,
            TotalPackets = total,
            DaySnrMedian    = Median(day.Select(x => x.snr)),
            NightSnrMedian  = Median(night.Select(x => x.snr)),
            SnrMin          = rows.Count > 0 ? rows.Min(x => x.snr) : null,
            SnrMax          = rows.Count > 0 ? rows.Max(x => x.snr) : null,
            SnrVariance     = Variance(rows.Select(x => x.snr)),
            DayRssiMedian   = Median(day.Where(x => x.rssi.HasValue).Select(x => (float)x.rssi!.Value)),
            NightRssiMedian = Median(night.Where(x => x.rssi.HasValue).Select(x => (float)x.rssi!.Value)),
            RssiMin         = withRssi.Count > 0 ? (float?)withRssi.Min(x => x.rssi!.Value) : null,
            RssiMax         = withRssi.Count > 0 ? (float?)withRssi.Max(x => x.rssi!.Value) : null,
        };
    }

    // ── Query: Power ─────────────────────────────────────────────────────────

    public PowerStats GetPowerStats(uint nodeId, int days)
    {
        long since = Since(days);
        var rows = new List<(long ts, float? bat, float? volt, long? uptime)>();

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT timestamp, battery_percent, voltage, uptime_seconds FROM device_telemetry WHERE node_id=$n AND timestamp>=$s ORDER BY timestamp";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            float? bat  = r.IsDBNull(1) ? null : (float)r.GetDouble(1);
            float? volt = r.IsDBNull(2) ? null : (float)r.GetDouble(2);
            long?  up   = r.IsDBNull(3) ? null : r.GetInt64(3);
            rows.Add(((long)r.GetInt64(0), bat, volt, up));
        }

        // Level 101 is the firmware's marker for "charging / external power / no battery", not a percentage:
        // counted as its own share, kept out of the averages (it used to lift them towards 101 %).
        var levelRows = rows.Where(x => x.bat.HasValue).ToList();
        var batRows   = levelRows.Where(x => x.bat <= 100f).ToList();
        var voltRows = rows.Where(x => x.volt.HasValue).ToList();

        var dayBat   = batRows.Where(x => IsDay(x.ts)).Select(x => x.bat!.Value).ToList();
        var nightBat = batRows.Where(x => !IsDay(x.ts)).Select(x => x.bat!.Value).ToList();
        var dayVolt  = voltRows.Where(x => IsDay(x.ts)).Select(x => x.volt!.Value).ToList();
        var nightVolt = voltRows.Where(x => !IsDay(x.ts)).Select(x => x.volt!.Value).ToList();

        float? dayBatAvg   = dayBat.Count   > 0 ? dayBat.Average()   : null;
        float? nightBatAvg = nightBat.Count > 0 ? nightBat.Average() : null;
        float? dayVoltAvg  = dayVolt.Count  > 0 ? dayVolt.Average()  : null;
        float? nightVoltAvg = nightVolt.Count > 0 ? nightVolt.Average() : null;

        return new PowerStats
        {
            Days             = days,
            TotalReadings    = rows.Count,
            DayBatteryAvg    = dayBatAvg,
            NightBatteryAvg  = nightBatAvg,
            NightBatteryDrop = dayBatAvg.HasValue && nightBatAvg.HasValue ? nightBatAvg - dayBatAvg : null,
            DayVoltageAvg    = dayVoltAvg,
            NightVoltageAvg  = nightVoltAvg,
            NightVoltageDrop = dayVoltAvg.HasValue && nightVoltAvg.HasValue ? nightVoltAvg - dayVoltAvg : null,
            VoltageMin       = voltRows.Count > 0 ? voltRows.Min(x => x.volt) : null,
            VoltageMax       = voltRows.Count > 0 ? voltRows.Max(x => x.volt) : null,
            LastUptimeSeconds = rows.LastOrDefault(x => x.uptime.HasValue).uptime,
            BatteryReadings   = levelRows.Count,
            PoweredReadings   = levelRows.Count - batRows.Count,
        };
    }

    // ── Query: Airtime ────────────────────────────────────────────────────────

    public AirtimeStats GetAirtimeStats(uint nodeId, int days)
    {
        long since = Since(days);
        var rows = new List<(long ts, float? cu, float? au)>();

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT timestamp, channel_utilization, air_util_tx FROM device_telemetry WHERE node_id=$n AND timestamp>=$s ORDER BY timestamp";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            float? cu = r.IsDBNull(1) ? null : (float)r.GetDouble(1);
            float? au = r.IsDBNull(2) ? null : (float)r.GetDouble(2);
            rows.Add(((long)r.GetInt64(0), cu, au));
        }

        var cuRows = rows.Where(x => x.cu.HasValue).ToList();
        var auRows = rows.Where(x => x.au.HasValue).ToList();

        return new AirtimeStats
        {
            Days               = days,
            DayChannelUtilAvg  = Average(cuRows.Where(x => IsDay(x.ts)).Select(x => x.cu!.Value)),
            NightChannelUtilAvg= Average(cuRows.Where(x => !IsDay(x.ts)).Select(x => x.cu!.Value)),
            ChannelUtilMax     = cuRows.Count > 0 ? cuRows.Max(x => x.cu) : null,
            DayAirTxUtilAvg    = Average(auRows.Where(x => IsDay(x.ts)).Select(x => x.au!.Value)),
            NightAirTxUtilAvg  = Average(auRows.Where(x => !IsDay(x.ts)).Select(x => x.au!.Value)),
            AirTxUtilMax       = auRows.Count > 0 ? auRows.Max(x => x.au) : null,
        };
    }

    // ── Query: Routing ────────────────────────────────────────────────────────

    public RoutingStats GetRoutingStats(uint nodeId, int days)
    {
        long since = Since(days);

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT hop_count, want_ack, ack_received FROM packet_rx WHERE node_id=$n AND timestamp>=$s";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);

        var hops = new List<int>();
        int total = 0, ackReq = 0, ackRcv = 0;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            total++;
            if (!r.IsDBNull(0)) hops.Add(r.GetInt32(0));
            if (r.GetInt32(1) == 1) { ackReq++; if (r.GetInt32(2) == 1) ackRcv++; }
        }

        using var uniq = con.CreateCommand();
        uniq.CommandText = "SELECT COUNT(DISTINCT node_id) FROM packet_rx WHERE node_id=$n AND timestamp>=$s";
        // Actually "from" node is the sender - but here node_id IS the sender node.
        // We want unique intermediate relays. For now use hope data from traceroutes.
        // Approximate: count distinct "from" nodes seen for packets to us
        uniq.Parameters.AddWithValue("$n", (long)nodeId);
        uniq.Parameters.AddWithValue("$s", since);

        // Get unique from-node variants via traceroute hops
        using var ufrom = con.CreateCommand();
        ufrom.CommandText = "SELECT COUNT(DISTINCT node_id) FROM traceroute_hops WHERE (source_node_id=$n OR dest_node_id=$n) AND timestamp>=$s " +
                            "AND node_id != source_node_id AND node_id != dest_node_id";
        ufrom.Parameters.AddWithValue("$n", (long)nodeId);
        ufrom.Parameters.AddWithValue("$s", since);
        int uniqueFrom = (int)(long)(ufrom.ExecuteScalar() ?? 0L);

        var hopDist = hops.GroupBy(h => h).ToDictionary(g => g.Key, g => g.Count());

        return new RoutingStats
        {
            Days            = days,
            TotalPackets    = total,
            AckRequested    = ackReq,
            AckReceived     = ackRcv,
            // Only report a rate when at least one ACK has been confirmed via serial API.
            // If ackRcv==0 but ackReq>0, ACKs are handled entirely by firmware and never
            // forwarded to the client — treat as NoData rather than 100% timeout.
            AckSuccessRate  = ackReq > 0 && ackRcv > 0 ? (float)ackRcv / ackReq : null,
            AvgHops         = hops.Count > 0 ? (float?)hops.Average() : null,
            MinHops         = hops.Count > 0 ? hops.Min() : null,
            MaxHops         = hops.Count > 0 ? hops.Max() : null,
            UniqueFromNodes = uniqueFrom,
            HopDistribution = hopDist,
        };
    }

    // ── Query: Neighbors ──────────────────────────────────────────────────────

    /// <summary>
    /// Returns per-neighbor link stats based on packet_rx records.
    /// node_id in packet_rx = the last-hop sender (i.e., the neighbor we heard directly).
    /// </summary>
    public List<NeighborStats> GetNeighborStats(uint myNodeId, int days, Dictionary<uint, string> nodeNames)
    {
        long since = Since(days);
        var result = new List<NeighborStats>();

        using var con = Open();
        // Group by node_id (= originator of the packet), median RSSI/SNR from its direct receptions
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
SELECT node_id,
       COUNT(*) as cnt,
       MAX(timestamp) as last_ts
FROM packet_rx
WHERE timestamp >= $s AND node_id != $me
GROUP BY node_id
ORDER BY cnt DESC
LIMIT 50";
        cmd.Parameters.AddWithValue("$s",  since);
        cmd.Parameters.AddWithValue("$me", (long)myNodeId);

        var groups = new List<(uint nid, int cnt, long lastTs)>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            groups.Add(((uint)r.GetInt64(0), r.GetInt32(1), r.GetInt64(2)));

        foreach (var (nid, cnt, lastTs) in groups)
        {
            using var detail = con.CreateCommand();
            detail.CommandText = "SELECT rx_snr, rx_rssi FROM packet_rx WHERE node_id=$n AND timestamp>=$s AND rx_snr IS NOT NULL " +
                                 $"AND {DirectRxFilter} ORDER BY timestamp";
            detail.Parameters.AddWithValue("$n", (long)nid);
            detail.Parameters.AddWithValue("$s", since);
            var snrs  = new List<float>();
            var rssis = new List<float>();
            using var dr = detail.ExecuteReader();
            while (dr.Read())
            {
                snrs.Add((float)dr.GetDouble(0));
                if (!dr.IsDBNull(1)) rssis.Add(dr.GetInt32(1));
            }

            double spanHours = Math.Max(1, (DateTime.UtcNow - FromUnix(since)).TotalHours);
            nodeNames.TryGetValue(nid, out var name);

            result.Add(new NeighborStats
            {
                NeighborId     = nid,
                NeighborName   = name ?? $"!{nid:x8}",
                MedianSnr      = Median(snrs),
                MedianRssi     = Median(rssis),
                PacketsPerHour = (float)(cnt / spanHours),
                LastSeen       = FromUnix(lastTs),
                TotalPackets   = cnt,
            });
        }

        return result;
    }

    // ── Query: Time series (for PlotWindow) ──────────────────────────────────

    /// <summary>
    /// Available metrics: snr, rssi, battery, voltage, channel_util, air_tx_util, hop_count,
    /// temperature, humidity, pressure, packet_count (aggregated per hour).
    /// </summary>
    public List<TimeSeriesPoint> GetTimeSeries(IEnumerable<uint> nodeIds, string metric, int days)
    {
        // packet_count is an aggregate (packets per hour bucket) — handled separately
        if (string.Equals(metric, "packet_count", StringComparison.OrdinalIgnoreCase))
            return QueryPacketCountSeries(nodeIds, days);

        // funk_echo: requests/h this node sent TO us (from the request_echo journal)
        if (string.Equals(metric, "funk_echo", StringComparison.OrdinalIgnoreCase))
            return QueryFunkEchoSeries(nodeIds, days);

        // Derived rates from cumulative LocalStats counters: delta between consecutive
        // polls ÷ elapsed time → packets per hour. Counter resets (reboot) are skipped.
        string? rateCol = metric.ToLowerInvariant() switch
        {
            "rx_pph"       => "num_packets_rx",
            "tx_pph"       => "num_packets_tx",
            "rx_bad_pph"   => "num_packets_rx_bad",
            "rx_dupe_pph"  => "num_rx_dupe",
            "tx_relay_pph" => "num_tx_relay",
            _              => null,
        };
        if (rateCol != null)
            return GetLocalStatsRateSeries(nodeIds, rateCol, days, metric);

        long since = Since(days);
        var result = new List<TimeSeriesPoint>();

        (string table, string col) = MetricSource(metric) ?? ("packet_rx", "rx_snr");
        string hopFilter = MetricRowFilter(table, col);

        using var con = Open();
        foreach (var nodeId in nodeIds)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT timestamp, {col} FROM {table} WHERE node_id=$n AND timestamp>=$s AND {col} IS NOT NULL{hopFilter} ORDER BY timestamp";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.Parameters.AddWithValue("$s", since);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                result.Add(new TimeSeriesPoint
                {
                    NodeId    = nodeId,
                    Timestamp = FromUnix(r.GetInt64(0)),
                    Value     = r.GetDouble(1),
                    Metric    = metric,
                });
            }
        }

        return result;
    }

    /// <summary>Table and column a stored metric lives in, or null for a metric that is computed (rates,
    /// packet counts) or unknown.</summary>
    private static (string Table, string Column)? MetricSource(string metric) => metric.ToLowerInvariant() switch
    {
        "snr"          => ("packet_rx",             "rx_snr"),
        "rssi"         => ("packet_rx",             "rx_rssi"),
        "hop_count"    => ("packet_rx",             "hop_count"),
        "battery"      => ("device_telemetry",      "battery_percent"),
        "voltage"      => ("device_telemetry",      "voltage"),
        "channel_util" => ("device_telemetry",      "channel_utilization"),
        "air_tx_util"  => ("device_telemetry",      "air_util_tx"),
        "uptime"       => ("device_telemetry",      "uptime_seconds"),
        // LocalStats telemetry (newer firmware)
        "noise_floor"       => ("local_stats", "noise_floor"),
        "rx_bad"            => ("local_stats", "num_packets_rx_bad"),
        "rx_dupe"           => ("local_stats", "num_rx_dupe"),
        "tx_relay"          => ("local_stats", "num_tx_relay"),
        "tx_relay_canceled" => ("local_stats", "num_tx_relay_canceled"),
        "tx_dropped"        => ("local_stats", "num_tx_dropped"),
        _ when EnvironmentMetricInfo.ByKey(metric) is { } envM && !envM.Virtual
                       => ("environment_telemetry", envM.Column),
        _              => null,
    };

    /// <summary>SNR/RSSI describe OUR link to the node — only direct receptions count (a relayed
    /// packet's rx_snr/rssi is the last hop's, not the originator's; an unknown hop count
    /// is not direct, like everywhere else in the client).</summary>
    private static string MetricRowFilter(string table, string col) =>
        table == "packet_rx" && (col == "rx_snr" || col == "rx_rssi") ? $" AND {DirectRxFilter}" : "";

    /// <summary>Newest stored value of one metric of a node, with the time it was heard (local time), or
    /// null when the node never reported it. Looked up per metric: a node's newest row need not carry every
    /// value. Same metric names as <see cref="GetTimeSeries"/>, plus "uptime" (seconds).</summary>
    public (double Value, DateTime At)? GetLatestMetric(uint nodeId, string metric)
    {
        if (MetricSource(metric) is not { } src) return null;
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"SELECT timestamp, {src.Column} FROM {src.Table} WHERE node_id=$n AND {src.Column} IS NOT NULL" +
                          $"{MetricRowFilter(src.Table, src.Column)} ORDER BY timestamp DESC, id DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetDouble(1), FromUnix(r.GetInt64(0))) : null;
    }

    /// <summary>The newest packet heard from a node, however it came: when, over how many hops (null =
    /// unknown) and whether it arrived over MQTT. Null when nothing was ever heard.</summary>
    public (DateTime At, int? Hops, bool ViaMqtt)? GetLatestReception(uint nodeId)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT timestamp, hop_count, via_mqtt FROM packet_rx WHERE node_id=$n ORDER BY timestamp DESC, id DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return (FromUnix(r.GetInt64(0)), r.IsDBNull(1) ? null : r.GetInt32(1), !r.IsDBNull(2) && r.GetInt64(2) != 0);
    }

    // ── Query: Latest environment reading per node (for map info-boxes) ──────

    /// <summary>Latest environment reading of one node: timestamp + every present metric
    /// (keyed by <see cref="EnvironmentMetricInfo"/> Key), NULL columns omitted.</summary>
    public sealed class EnvReading
    {
        public uint NodeId { get; init; }
        public DateTime Timestamp { get; init; }
        public Dictionary<string, double> Values { get; } = new();
    }

    /// <summary>How far back from a node's newest sensor row its other readings still count as current.</summary>
    public static readonly TimeSpan LatestEnvironmentWindow = TimeSpan.FromHours(6);

    /// <summary>Returns, for every node that ever reported sensor data, its current reading: the newest
    /// value of EVERY metric within <see cref="LatestEnvironmentWindow"/> before the node's newest row.
    /// Each Telemetry variant (environment, air quality, soil/water, power …) is stored as a row of its own,
    /// so "the newest row" alone would show a node's air quality and drop its temperature, or the other
    /// way round, depending on which packet came last. Used to render the on-map value boxes.</summary>
    public List<EnvReading> GetLatestEnvironmentPerNode()
    {
        var cols = EnvironmentMetricInfo.EnvOnly.ToList();      // fixed order = read order (no virtual metrics)
        var colList = string.Join(", ", cols.Select(m => "e." + m.Column));
        var result = new List<EnvReading>();

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $@"
SELECT e.node_id, e.timestamp, {colList}
FROM environment_telemetry e
JOIN (SELECT node_id, MAX(timestamp) AS mt FROM environment_telemetry GROUP BY node_id) m
  ON e.node_id = m.node_id
WHERE e.timestamp >= m.mt - $window
ORDER BY e.node_id, e.timestamp DESC, e.id DESC";
        cmd.Parameters.AddWithValue("$window", (long)LatestEnvironmentWindow.TotalSeconds);
        using var r = cmd.ExecuteReader();
        EnvReading? reading = null;
        while (r.Read())
        {
            uint nodeId = (uint)r.GetInt64(0);
            if (reading == null || reading.NodeId != nodeId)
            {
                // Rows arrive newest first: the first one opens the node's reading and gives it its time.
                reading = new EnvReading { NodeId = nodeId, Timestamp = FromUnix(r.GetInt64(1)) };
                result.Add(reading);
            }
            for (int i = 0; i < cols.Count; i++)
            {
                int ord = i + 2;                                // after node_id, timestamp
                if (!r.IsDBNull(ord) && !reading.Values.ContainsKey(cols[i].Key))
                    reading.Values[cols[i].Key] = r.GetDouble(ord);
            }
        }
        return result;
    }

    // ── Query: Sensor values of one node (telemetry window, tab "Messwerte") ──

    /// <summary>One sensor metric of a node within a period: its newest value with the time it was heard,
    /// and the spread over the period.</summary>
    public sealed record SensorSummary(EnvMetric Metric, double Latest, DateTime LatestAt, double Min, double Max, double Avg, int Count);

    /// <summary>Every sensor metric the node reported within the last <paramref name="days"/> days (0 = all),
    /// in registry order. Each Telemetry variant is stored as a row of its own, so the newest value of each
    /// metric is looked up on its own: a node's newest row may hold its air quality and not its temperature.</summary>
    public List<SensorSummary> GetSensorSummary(uint nodeId, int days)
    {
        var cols = EnvironmentMetricInfo.EnvOnly;
        long since = Since(days);
        var result = new List<SensorSummary>();

        using var con = Open();
        var agg = new (double Min, double Max, double Avg, int Count)[cols.Count];
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT " + string.Join(", ", cols.Select(m =>
                    $"MIN({m.Column}), MAX({m.Column}), AVG({m.Column}), COUNT({m.Column})")) +
                " FROM environment_telemetry WHERE node_id=$n AND timestamp>=$s";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.Parameters.AddWithValue("$s", since);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return result;
            for (int i = 0; i < cols.Count; i++)
            {
                int count = r.GetInt32(i * 4 + 3);
                if (count > 0) agg[i] = (r.GetDouble(i * 4), r.GetDouble(i * 4 + 1), r.GetDouble(i * 4 + 2), count);
            }
        }

        var latest = new (double Value, long At)?[cols.Count];
        int open = agg.Count(a => a.Count > 0);
        if (open == 0) return result;
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT timestamp, " + string.Join(", ", cols.Select(m => m.Column)) +
                " FROM environment_telemetry WHERE node_id=$n AND timestamp>=$s ORDER BY timestamp DESC, id DESC";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.Parameters.AddWithValue("$s", since);
            using var r = cmd.ExecuteReader();
            while (open > 0 && r.Read())
                for (int i = 0; i < cols.Count; i++)
                    if (latest[i] == null && !r.IsDBNull(i + 1))
                    {
                        latest[i] = (r.GetDouble(i + 1), r.GetInt64(0));
                        open--;
                    }
        }

        for (int i = 0; i < cols.Count; i++)
            if (agg[i].Count > 0 && latest[i] is { } l)
                result.Add(new SensorSummary(cols[i], l.Value, FromUnix(l.At), agg[i].Min, agg[i].Max, agg[i].Avg, agg[i].Count));
        return result;
    }

    /// <summary>Newest stored row of a node in one of the telemetry tables or of its reported neighbour
    /// table ("neighborinfo"), in local time, or null. The telemetry
    /// window compares it before and after a request to see whether the node has answered.</summary>
    public DateTime? GetNewestTelemetryTime(uint nodeId, string table)
    {
        if (table is not ("device_telemetry" or "environment_telemetry" or "local_stats" or "packet_rx" or "neighborinfo")) return null;
        using var con = Open();
        using var cmd = con.CreateCommand();
        // "neighborinfo": the node's own neighbour table, as it reported it (rf_links rows it observed)
        cmd.CommandText = table == "neighborinfo"
            ? "SELECT MAX(last_seen) FROM rf_links WHERE observer=$n AND source='neighborinfo'"
            : $"SELECT MAX(timestamp) FROM {table} WHERE node_id=$n";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        var v = cmd.ExecuteScalar();
        return v == null || v is DBNull ? null : FromUnix(Convert.ToInt64(v));
    }

    // ── Query: Packet count per time bucket ─────────────────────────────────

    /// <summary>
    /// Returns packets-per-hour time series for each node. Value = count within the hour bucket.
    /// </summary>
    private List<TimeSeriesPoint> QueryPacketCountSeries(IEnumerable<uint> nodeIds, int days)
    {
        long since = Since(days);
        const int bucketSec = 3600;
        var result = new List<TimeSeriesPoint>();

        using var con = Open();
        foreach (var nodeId in nodeIds)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = $@"
SELECT (timestamp / {bucketSec}) * {bucketSec} AS bucket, COUNT(*) AS cnt
FROM packet_rx
WHERE node_id = $n AND timestamp >= $s
GROUP BY bucket
ORDER BY bucket";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.Parameters.AddWithValue("$s", since);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                result.Add(new TimeSeriesPoint
                {
                    NodeId    = nodeId,
                    Timestamp = FromUnix(r.GetInt64(0)),
                    Value     = r.GetInt64(1),
                    Metric    = "packet_count",
                });
            }
        }
        return result;
    }

    // ── Query: Heatmap (hour-of-day × day) ──────────────────────────────────

    /// <summary>
    /// Returns a 2D array [dayIndex, hourOfDay] with average metric value (or NaN if no data).
    /// dayIndex 0 = oldest day, dayIndex days-1 = most recent day.
    /// </summary>
    public double[,] GetHeatmapData(uint nodeId, string metric, int days)
    {
        int effectiveDays = days > 0 ? days : 30;
        long since = Since(effectiveDays);

        // packet_count: count packets per (day, hour) cell
        if (string.Equals(metric, "packet_count", StringComparison.OrdinalIgnoreCase))
            return BuildPacketCountHeatmap(nodeId, effectiveDays, since);

        (string table, string col) = metric.ToLowerInvariant() switch
        {
            "snr"          => ("packet_rx",             "rx_snr"),
            "rssi"         => ("packet_rx",             "rx_rssi"),
            "battery"      => ("device_telemetry",      "battery_percent"),
            "noise_floor"       => ("local_stats", "noise_floor"),
            "rx_bad"            => ("local_stats", "num_packets_rx_bad"),
            "rx_dupe"           => ("local_stats", "num_rx_dupe"),
            "tx_relay"          => ("local_stats", "num_tx_relay"),
            "tx_relay_canceled" => ("local_stats", "num_tx_relay_canceled"),
            "tx_dropped"        => ("local_stats", "num_tx_dropped"),
            _ when EnvironmentMetricInfo.ByKey(metric) is { } envM && !envM.Virtual
                           => ("environment_telemetry", envM.Column),
            _              => ("packet_rx",             "rx_snr"),
        };

        // Direct receptions only for SNR/RSSI (see GetTimeSeries)
        string hopFilter = table == "packet_rx" && (col == "rx_snr" || col == "rx_rssi")
            ? $" AND {DirectRxFilter}"
            : "";

        var sums   = new double[effectiveDays, 24];
        var counts = new int[effectiveDays, 24];

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"SELECT timestamp, {col} FROM {table} WHERE node_id=$n AND timestamp>=$s AND {col} IS NOT NULL{hopFilter} ORDER BY timestamp";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);

        using var r = cmd.ExecuteReader();
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        while (r.Read())
        {
            long ts  = r.GetInt64(0);
            double v = r.GetDouble(1);
            var dt   = DateTimeOffset.FromUnixTimeSeconds(ts).ToLocalTime();
            int hour = dt.Hour;
            int day  = (int)((nowUnix - ts) / 86400);
            int dayIdx = effectiveDays - 1 - day;
            if (dayIdx < 0 || dayIdx >= effectiveDays) continue;
            sums[dayIdx, hour]   += v;
            counts[dayIdx, hour] += 1;
        }

        var result = new double[effectiveDays, 24];
        for (int d = 0; d < effectiveDays; d++)
            for (int h = 0; h < 24; h++)
                result[d, h] = counts[d, h] > 0 ? sums[d, h] / counts[d, h] : double.NaN;
        return result;
    }

    private double[,] BuildPacketCountHeatmap(uint nodeId, int days, long since)
    {
        var result   = new double[days, 24];
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT timestamp FROM packet_rx WHERE node_id=$n AND timestamp>=$s";
        cmd.Parameters.AddWithValue("$n", (long)nodeId);
        cmd.Parameters.AddWithValue("$s", since);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long ts = r.GetInt64(0);
            var dt  = DateTimeOffset.FromUnixTimeSeconds(ts).ToLocalTime();
            int hour = dt.Hour;
            int day  = (int)((nowUnix - ts) / 86400);
            int dayIdx = days - 1 - day;
            if (dayIdx >= 0 && dayIdx < days)
                result[dayIdx, hour] += 1;
        }
        return result;
    }

    // ── Query: Candlestick (daily OHLC) ─────────────────────────────────────

    public record CandlePoint(DateTime Time, double Open, double High, double Low, double Close);

    public List<CandlePoint> GetCandlestickData(uint nodeId, string metric, int days)
    {
        var pts = GetTimeSeries(new[] { nodeId }, metric, days)
                  .OrderBy(p => p.Timestamp).ToList();
        if (pts.Count == 0) return new();

        // Group by LOCAL calendar day: UTC day boundaries cut candles at 01:00/02:00
        // local time, so close(n) ≈ open(n+1) and midnight noise flipped the candle
        // color pseudo-randomly. Candle timestamp = local noon (renders mid-day).
        return pts.GroupBy(p => p.Timestamp.ToLocalTime().Date)
                  .OrderBy(g => g.Key)
                  .Select(g =>
                  {
                      var vals = g.OrderBy(x => x.Timestamp).Select(x => x.Value).ToList();
                      return new CandlePoint(
                          DateTime.SpecifyKind(g.Key.AddHours(12), DateTimeKind.Local),
                          vals.First(), vals.Max(), vals.Min(), vals.Last());
                  })
                  .ToList();
    }

    // ── Query: Node activity grid (for state timeline) ────────────────────────

    /// <summary>
    /// Returns a 2D array [dayIndex, hourOfDay] where 1.0 = node was heard, 0.0 = silent.
    /// dayIndex 0 = oldest, dayIndex days-1 = most recent.
    /// </summary>
    public double[,] GetNodeActivityGrid(uint nodeId, int days)
    {
        int effectiveDays = days > 0 ? days : 14;
        long since    = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)effectiveDays * 86400;
        var  startDt  = DateTimeOffset.FromUnixTimeSeconds(since).UtcDateTime.Date;
        var  result   = new double[effectiveDays, 24];

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT timestamp FROM packet_rx WHERE node_id=$n AND timestamp>=$since";
        cmd.Parameters.AddWithValue("$n",     (long)nodeId);
        cmd.Parameters.AddWithValue("$since", since);

        using var rdr = cmd.ExecuteReader();
        while (rdr.Read())
        {
            var ts     = DateTimeOffset.FromUnixTimeSeconds(rdr.GetInt64(0)).UtcDateTime;
            int dayIdx = (int)(ts.Date - startDt).TotalDays;
            int hour   = ts.Hour;
            if (dayIdx >= 0 && dayIdx < effectiveDays)
                result[dayIdx, hour] = 1.0;
        }
        return result;
    }

    /// <summary>Latest stored position per node (for backfilling the node list after a
    /// connect: the device's NodeDB forgets positions on eviction/reboot, but we logged
    /// them). SQLite's bare-column-with-MAX() semantics pick the newest row per group.</summary>
    public Dictionary<uint, (double Lat, double Lon, double? Alt)> GetLatestPositions(int maxAgeDays = 30)
    {
        var result = new Dictionary<uint, (double, double, double?)>();
        long since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)maxAgeDays * 86400;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
SELECT node_id, latitude, longitude, altitude, MAX(timestamp)
FROM node_positions
WHERE timestamp >= $since AND latitude != 0 AND longitude != 0
GROUP BY node_id";
            cmd.Parameters.AddWithValue("$since", since);
            using var rdr = cmd.ExecuteReader();
            while (rdr.Read())
            {
                result[(uint)rdr.GetInt64(0)] = (
                    rdr.GetDouble(1),
                    rdr.GetDouble(2),
                    rdr.IsDBNull(3) ? null : rdr.GetDouble(3));
            }
        }
        return result;
    }

    // ── Funk-Echo: directed requests other stations sent to us ───────────────

    public record RequestEchoRow(long Id, uint NodeId, string Type, DateTime FirstUtc,
        DateTime LastUtc, int Count, int? Hops, bool ViaMqtt, string? Route, string? Detail,
        string? Expected);

    /// <summary>Insert a request or bump an existing burst: the same (node, type, detail)
    /// within <paramref name="aggregateWindowMinutes"/> of the burst's last activity counts
    /// up instead of creating a new journal row. Returns the row's new count (1 = new entry).</summary>
    public int UpsertRequestEcho(uint nodeId, string type, DateTime tsUtc,
        int? hops, bool viaMqtt, string? route, string? detail = null,
        string? expected = null, int aggregateWindowMinutes = 10)
    {
        long ts = ToUnix(tsUtc);
        lock (_lock)
        {
            using var con = Open();
            using (var find = con.CreateCommand())
            {
                find.CommandText = @"SELECT id, count FROM request_echo
                    WHERE node_id=$n AND req_type=$t AND COALESCE(detail,'')=COALESCE($d,'')
                      AND last_ts >= $windowStart
                    ORDER BY last_ts DESC LIMIT 1";
                find.Parameters.AddWithValue("$n", (long)nodeId);
                find.Parameters.AddWithValue("$t", type);
                find.Parameters.AddWithValue("$d", (object?)detail ?? DBNull.Value);
                find.Parameters.AddWithValue("$windowStart", ts - aggregateWindowMinutes * 60L);
                using var rdr = find.ExecuteReader();
                if (rdr.Read())
                {
                    long id = rdr.GetInt64(0);
                    int newCount = rdr.GetInt32(1) + 1;
                    rdr.Close();
                    using var upd = con.CreateCommand();
                    upd.CommandText = @"UPDATE request_echo
                        SET last_ts=$ts, count=$c, hops=$h, via_mqtt=$m,
                            route=COALESCE($r, route), expected=COALESCE($e, expected)
                        WHERE id=$id";
                    upd.Parameters.AddWithValue("$ts", ts);
                    upd.Parameters.AddWithValue("$c", newCount);
                    upd.Parameters.AddWithValue("$h", (object?)hops ?? DBNull.Value);
                    upd.Parameters.AddWithValue("$m", viaMqtt ? 1 : 0);
                    upd.Parameters.AddWithValue("$r", (object?)route ?? DBNull.Value);
                    upd.Parameters.AddWithValue("$e", (object?)expected ?? DBNull.Value);
                    upd.Parameters.AddWithValue("$id", id);
                    upd.ExecuteNonQuery();
                    return newCount;
                }
            }
            using var ins = con.CreateCommand();
            ins.CommandText = @"INSERT INTO request_echo(node_id, req_type, first_ts, last_ts, count, hops, via_mqtt, route, detail, expected)
                VALUES ($n, $t, $ts, $ts, 1, $h, $m, $r, $d, $e)";
            ins.Parameters.AddWithValue("$n", (long)nodeId);
            ins.Parameters.AddWithValue("$t", type);
            ins.Parameters.AddWithValue("$ts", ts);
            ins.Parameters.AddWithValue("$h", (object?)hops ?? DBNull.Value);
            ins.Parameters.AddWithValue("$m", viaMqtt ? 1 : 0);
            ins.Parameters.AddWithValue("$r", (object?)route ?? DBNull.Value);
            ins.Parameters.AddWithValue("$d", (object?)detail ?? DBNull.Value);
            ins.Parameters.AddWithValue("$e", (object?)expected ?? DBNull.Value);
            ins.ExecuteNonQuery();
            return 1;
        }
    }

    public List<RequestEchoRow> GetRequestEchoJournal(DateTime sinceUtc, int limit = 500)
    {
        var result = new List<RequestEchoRow>();
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"SELECT id, node_id, req_type, first_ts, last_ts, count, hops, via_mqtt, route, detail, expected
                FROM request_echo WHERE last_ts >= $since ORDER BY last_ts DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$since", ToUnix(sinceUtc));
            cmd.Parameters.AddWithValue("$lim", limit);
            using var rdr = cmd.ExecuteReader();
            while (rdr.Read())
            {
                result.Add(new RequestEchoRow(
                    rdr.GetInt64(0),
                    (uint)rdr.GetInt64(1),
                    rdr.GetString(2),
                    FromUnix(rdr.GetInt64(3)),
                    FromUnix(rdr.GetInt64(4)),
                    rdr.GetInt32(5),
                    rdr.IsDBNull(6) ? null : rdr.GetInt32(6),
                    rdr.GetInt32(7) != 0,
                    rdr.IsDBNull(8) ? null : rdr.GetString(8),
                    rdr.IsDBNull(9) ? null : rdr.GetString(9),
                    rdr.IsDBNull(10) ? null : rdr.GetString(10)));
            }
        }
        return result;
    }

    public (int TotalRequests, int Stations, Dictionary<string, int> PerType,
            Dictionary<string, int> TelemetryDetails,
            List<(uint NodeId, int Count)> TopNodes) GetRequestEchoStats(int days)
    {
        long since = Since(days);
        var perType = new Dictionary<string, int>();
        var telemetryDetails = new Dictionary<string, int>();
        var topNodes = new List<(uint, int)>();
        int total = 0, stations = 0;
        lock (_lock)
        {
            using var con = Open();
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = @"SELECT req_type, SUM(count) FROM request_echo
                    WHERE last_ts >= $since GROUP BY req_type";
                cmd.Parameters.AddWithValue("$since", since);
                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                {
                    int c = rdr.GetInt32(1);
                    perType[rdr.GetString(0)] = c;
                    total += c;
                }
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = @"SELECT COALESCE(detail,''), SUM(count) FROM request_echo
                    WHERE last_ts >= $since AND req_type='Telemetry' GROUP BY COALESCE(detail,'')";
                cmd.Parameters.AddWithValue("$since", since);
                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                    telemetryDetails[rdr.GetString(0)] = rdr.GetInt32(1);
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = @"SELECT node_id, SUM(count) AS c FROM request_echo
                    WHERE last_ts >= $since GROUP BY node_id ORDER BY c DESC LIMIT 5";
                cmd.Parameters.AddWithValue("$since", since);
                using var rdr = cmd.ExecuteReader();
                while (rdr.Read())
                    topNodes.Add(((uint)rdr.GetInt64(0), rdr.GetInt32(1)));
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(DISTINCT node_id) FROM request_echo WHERE last_ts >= $since";
                cmd.Parameters.AddWithValue("$since", since);
                stations = Convert.ToInt32(cmd.ExecuteScalar());
            }
        }
        return (total, stations, perType, telemetryDetails, topNodes);
    }

    /// <summary>Hourly request rate for the dashboard metric "funk_echo": sum of request
    /// counts per hour bucket, per requesting node. Bursts span at most the aggregation
    /// window (10 min), so attributing a burst to its last_ts hour is accurate enough.</summary>
    private List<TimeSeriesPoint> QueryFunkEchoSeries(IEnumerable<uint> nodeIds, int days)
    {
        long since = Since(days);
        const int bucketSec = 3600;
        var result = new List<TimeSeriesPoint>();
        lock (_lock)
        {
            using var con = Open();
            foreach (var nodeId in nodeIds)
            {
                using var cmd = con.CreateCommand();
                cmd.CommandText = $@"
SELECT (last_ts / {bucketSec}) * {bucketSec} AS bucket, SUM(count) AS cnt
FROM request_echo
WHERE node_id = $n AND last_ts >= $s
GROUP BY bucket
ORDER BY bucket";
                cmd.Parameters.AddWithValue("$n", (long)nodeId);
                cmd.Parameters.AddWithValue("$s", since);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    result.Add(new TimeSeriesPoint
                    {
                        NodeId    = nodeId,
                        Timestamp = FromUnix(r.GetInt64(0)),
                        Value     = r.GetInt64(1),
                        Metric    = "funk_echo",
                    });
                }
            }
        }
        return result;
    }

    // ── Query: Rolling average helper (for PlotWindow) ───────────────────────

    public static List<TimeSeriesPoint> RollingAverage(IEnumerable<TimeSeriesPoint> points, TimeSpan window)
    {
        var list   = points.OrderBy(p => p.Timestamp).ToList();
        var result = new List<TimeSeriesPoint>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var cutoff = list[i].Timestamp - window;
            var vals   = list.Skip(Math.Max(0, i - 500))
                             .TakeWhile(p => p.NodeId == list[i].NodeId)
                             .Where(p => p.Timestamp >= cutoff && p.Timestamp <= list[i].Timestamp)
                             .Select(p => p.Value)
                             .ToList();
            result.Add(new TimeSeriesPoint
            {
                NodeId    = list[i].NodeId,
                Timestamp = list[i].Timestamp,
                Value     = vals.Count > 0 ? vals.Average() : list[i].Value,
                Metric    = list[i].Metric,
            });
        }
        return result;
    }

    // ── Signal Analysis ───────────────────────────────────────────────────────

    /// <summary>Radio receptions: measured by our own radio, not handed over by the MQTT broker.
    /// Rows older than the via_mqtt column pass when they carry an RSSI (a broker packet never does).</summary>
    private const string RadioRxFilter = "rx_rssi IS NOT NULL AND (via_mqtt IS NULL OR via_mqtt = 0)";

    /// <summary>
    /// SQL condition "received by the node we are connected to". The LEDs describe the radio surroundings
    /// of ONE node: its neighbours, its reception rate, its paths. A client that is used with several
    /// devices has all of them in the same telemetry.db, and mixing them turned a change of device into a
    /// signal trend and a baseline of one site into the yardstick for another.
    /// Rows from before 1.7.4.1 name no receiver and count for whichever node is connected, as they did
    /// before. Without a known own node (not connected yet) nothing is filtered.
    /// </summary>
    private string OwnRx(string alias = "") =>
        OwnNodeId == 0 ? "1=1" : $"({alias}rx_node IS NULL OR {alias}rx_node = {OwnNodeId})";

    /// <summary>SQL condition "traceroute started by the node we are connected to".</summary>
    private string OwnTrace(string alias = "") =>
        OwnNodeId == 0 ? "1=1" : $"{alias}source_node_id = {OwnNodeId}";

    private static NeighborTrend BuildTrend(uint nodeId, List<(long ts, float val)> pts, long shortSince,
        int shortHours, int longDays, Dictionary<uint, string> nodeNames)
    {
        var shortPts   = pts.Where(p => p.ts >= shortSince).ToList();
        float? shortSlope = SignalTrendMath.ShortSlope(shortPts, shortHours);
        float? longSlope  = SignalTrendMath.LongSlopePerDay(pts, longDays);

        nodeNames.TryGetValue(nodeId, out var name);
        return new NeighborTrend
        {
            NeighborId      = nodeId,
            NeighborName    = name ?? $"!{nodeId:x8}",
            ShortSlope      = shortSlope ?? 0f,
            LongSlope       = longSlope ?? 0f,
            ShortValid      = shortSlope.HasValue,
            LongValid       = longSlope.HasValue,
            PointCount      = pts.Count,
            ShortPointCount = shortPts.Count,
        };
    }

    /// <summary>
    /// SNR trend of one node as our radio heard it directly. Returns null with fewer than 5 direct
    /// receptions in the window. A relayed packet says nothing about the originator's signal: its rx_snr
    /// is the SNR of the last relay.
    /// </summary>
    public NeighborTrend? GetSingleNodeTrend(
        uint targetNodeId, int shortHours, int longDays, Dictionary<uint, string> nodeNames)
    {
        long since      = AnalysisSince(Since(longDays));
        long shortSince = ToUnix(DateTime.UtcNow.AddHours(-shortHours));

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT timestamp, rx_snr FROM packet_rx WHERE node_id=$n AND timestamp>=$s " +
                          $"AND rx_snr IS NOT NULL AND {DirectRxFilter} AND {OwnRx()} ORDER BY timestamp";
        cmd.Parameters.AddWithValue("$n", (long)targetNodeId);
        cmd.Parameters.AddWithValue("$s", since);

        var pts = new List<(long ts, float val)>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) pts.Add((r.GetInt64(0), (float)r.GetDouble(1)));

        if (pts.Count < 5) return null;
        return BuildTrend(targetNodeId, pts, shortSince, shortHours, longDays, nodeNames);
    }

    /// <summary>
    /// Short-term and long-term SNR trend per DIRECT neighbour (0 hops, heard by our radio).
    /// nodeId = 0: every direct neighbour. Otherwise only that node, for the per-node view.
    /// Nodes with fewer than 5 direct receptions in the window are left out.
    /// </summary>
    public List<NeighborTrend> GetNeighborSnrTrends(
        uint nodeId, int shortHours, int longDays, Dictionary<uint, string> nodeNames, DateTime? nowUtc = null)
    {
        long nowTs = ToUnix(nowUtc ?? DateTime.UtcNow);
        long since = AnalysisSince(longDays <= 0 ? 0 : nowTs - longDays * 86400L);
        long shortSince = nowTs - shortHours * 3600L;

        var rawData  = new Dictionary<uint, List<(long ts, float val)>>();
        var rssiData = new Dictionary<uint, List<(long ts, float val)>>();

        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText =
            "SELECT node_id, timestamp, rx_snr, rx_rssi FROM packet_rx WHERE timestamp>=$s AND rx_snr IS NOT NULL " +
            $"AND {DirectRxFilter} AND {OwnRx()}" + (nodeId != 0 ? " AND node_id=$n" : "") + " ORDER BY node_id, timestamp";
        cmd.Parameters.AddWithValue("$s", since);
        if (nodeId != 0) cmd.Parameters.AddWithValue("$n", (long)nodeId);

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var nid = (uint)r.GetInt64(0);
            if (!rawData.TryGetValue(nid, out var list)) rawData[nid] = list = new List<(long, float)>();
            list.Add((r.GetInt64(1), (float)r.GetDouble(2)));
            // The received level of the same packets: together with SNR and noise floor it tells
            // attenuation from interference (see GetSignalAnalysis). 0 = not reported.
            if (!r.IsDBNull(3) && r.GetInt64(3) != 0)
            {
                if (!rssiData.TryGetValue(nid, out var rl)) rssiData[nid] = rl = new List<(long, float)>();
                rl.Add((r.GetInt64(1), r.GetInt64(3)));
            }
        }

        var result = new List<NeighborTrend>();
        foreach (var (nid, pts) in rawData)
        {
            if (pts.Count < 5) continue;  // not enough data for any statement
            var trend = BuildTrend(nid, pts, shortSince, shortHours, longDays, nodeNames);
            if (rssiData.TryGetValue(nid, out var rssi))
                trend.RssiLongSlope = SignalTrendMath.LongSlopePerDay(rssi, longDays);
            result.Add(trend);
        }
        return result;
    }

    /// <summary>
    /// How the regularly heard direct neighbours are doing, judged by how often they are heard.
    ///
    /// The SNR trend only sees packets that arrive. A link that gets worse loses its weak packets
    /// first, so the median SNR of what still comes through stays level or even rises (survivorship
    /// bias), and a neighbour that has gone silent drops out of the trend altogether, which made the
    /// picture look BETTER. So a reference set is kept: the nodes heard directly on most of the days
    /// the client was listening during the last <see cref="MeshHealthThresholds.NeighborReferenceDays"/>
    /// days. For each of them three numbers are held against each other:
    ///   absolute: receptions per hour of LISTENING, last 24 hours against before. Is it heard less?
    ///   relative: its share of all direct receptions. Does it behave differently from the rest?
    ///   common:   all direct receptions per listening hour. Is everything heard less?
    /// The shares alone (the first version) could not see a loss that hits all neighbours alike, and a
    /// new busy node pushed everybody's share down. A neighbour is therefore judged by its absolute
    /// rate, scaled by the common ratio: "lost" and "quiet" mean clearly worse than the common change
    /// explains. A common drop is reported on its own.
    /// Listening hours are hours with any radio reception or with a report of the own radio (the client
    /// asks for its LocalStats every five minutes while connected), so a night with the PC switched off
    /// thins out nobody.
    /// </summary>
    /// <returns>The reference set with states, the common ratio (null when it cannot be judged) and
    /// the listening hours of the last 24.</returns>
    public (List<NeighborAvailability> neighbours, float? commonRatio, int recentListeningHours)
        GetNeighbourAvailability(Dictionary<uint, string> nodeNames, DateTime? nowUtc = null)
    {
        long nowTs    = ToUnix(nowUtc ?? DateTime.UtcNow);
        long refSince = AnalysisSince(nowTs - MeshHealthThresholds.NeighborReferenceDays * 86400L);
        var neighbours = new List<NeighborAvailability>();

        // Hour buckets counted back from now: bucket 0 is the last 60 minutes, 0..23 the last 24 hours.
        var listening = new HashSet<long>();
        var perNode   = new Dictionary<uint, (int recent, int earlier, HashSet<long> days, long last)>();
        using (var con = Open())
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = $"SELECT node_id, ($now - timestamp) / 3600, COUNT(*), MAX(timestamp) FROM packet_rx " +
                                  $"WHERE timestamp >= $s AND timestamp <= $now AND {DirectRxFilter} AND {OwnRx()} GROUP BY 1, 2";
                cmd.Parameters.AddWithValue("$s", refSince);
                cmd.Parameters.AddWithValue("$now", nowTs);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var nid = (uint)r.GetInt64(0);
                    long bucket = r.GetInt64(1);
                    int count = (int)r.GetInt64(2);
                    if (!perNode.TryGetValue(nid, out var n)) n = (0, 0, new HashSet<long>(), 0);
                    if (bucket < 24) n.recent += count;
                    else { n.earlier += count; n.days.Add(bucket / 24); }
                    n.last = Math.Max(n.last, r.GetInt64(3));
                    perNode[nid] = n;
                }
            }
            void AddHours(string sql)
            {
                using var cmd = con.CreateCommand();
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$s", refSince);
                cmd.Parameters.AddWithValue("$now", nowTs);
                cmd.Parameters.AddWithValue("$own", (long)OwnNodeId);
                using var r = cmd.ExecuteReader();
                while (r.Read()) listening.Add(r.GetInt64(0));
            }
            AddHours($"SELECT DISTINCT ($now - timestamp) / 3600 FROM packet_rx WHERE timestamp >= $s AND timestamp <= $now AND {RadioRxFilter} AND {OwnRx()}");
            if (OwnNodeId != 0)
            {
                AddHours("SELECT DISTINCT ($now - timestamp) / 3600 FROM local_stats WHERE node_id = $own AND timestamp >= $s AND timestamp <= $now");
                AddHours("SELECT DISTINCT ($now - timestamp) / 3600 FROM device_telemetry WHERE node_id = $own AND timestamp >= $s AND timestamp <= $now");
            }
        }

        int recentHours   = listening.Count(b => b < 24);
        int earlierHours  = listening.Count(b => b >= 24);
        int listeningDays = listening.Where(b => b >= 24).Select(b => b / 24).Distinct().Count();
        if (recentHours < MeshHealthThresholds.NeighborMinRecentListeningHours
            || earlierHours < MeshHealthThresholds.NeighborMinEarlierListeningHours)
            return (neighbours, null, recentHours);

        long totalRecent  = perNode.Values.Sum(n => (long)n.recent);
        long totalEarlier = perNode.Values.Sum(n => (long)n.earlier);
        float? common = totalEarlier > 0
            ? (totalRecent / (float)recentHours) / (totalEarlier / (float)earlierHours)
            : null;
        // What a drop shared by everybody explains. A rise explains nothing away.
        float scale = common.HasValue ? Math.Min(1f, common.Value) : 1f;

        foreach (var (nid, n) in perNode)
        {
            // Only stations that were regular before: a hiker heard once raises no alarm.
            if (n.days.Count < MeshHealthThresholds.NeighborRegularMinDays
                || n.days.Count < MeshHealthThresholds.NeighborRegularDayShare * listeningDays) continue;

            float usual       = n.earlier / (float)earlierHours;
            float expected    = usual * recentHours;
            float expectedOwn = expected * scale;
            var state = n.recent == 0 && expectedOwn >= MeshHealthThresholds.NeighborLostMinExpected
                    ? NeighborAvailabilityState.Lost
                : n.recent > 0 && expectedOwn >= MeshHealthThresholds.NeighborQuietMinExpected
                               && n.recent < expectedOwn * MeshHealthThresholds.NeighborQuietRatio
                    ? NeighborAvailabilityState.Quiet
                : NeighborAvailabilityState.Regular;

            nodeNames.TryGetValue(nid, out var name);
            neighbours.Add(new NeighborAvailability
            {
                NodeId = nid, Name = name ?? $"!{nid:x8}", State = state,
                RecentRx = n.recent, UsualPerHour = usual, RecentPerHour = n.recent / (float)recentHours,
                ExpectedRx = expected, ExpectedGivenAll = expectedOwn,
                ShareRatio = totalRecent > 0 && n.earlier > 0
                    ? (n.recent / (float)totalRecent) / (n.earlier / (float)totalEarlier) : 0f,
                HeardDays = n.days.Count, LastHeardUtc = DateTime.UnixEpoch.AddSeconds(n.last),
            });
        }
        neighbours = neighbours.OrderByDescending(a => a.State).ThenBy(a => a.RecentRx / Math.Max(1f, a.ExpectedRx)).ToList();
        return (neighbours, common, recentHours);
    }

    private static float MedianOf(IEnumerable<float> values) => Median(values) ?? 0f;

    /// <summary>
    /// LED states for the indicators. All limits come from <see cref="MeshHealthThresholds"/>.
    /// nodeId = 0: the global view over all direct neighbours plus the own radio (status strip of the
    /// main window).
    /// nodeId != 0: the link between us and that one node (dashboard tile). One link cannot tell a
    /// weather effect from a single-node problem, so there the weather LED has no data, "antenna" is the
    /// long-term trend of this link and "neighbour" its short-term trend.
    /// </summary>
    public SignalAnalysisResult GetSignalAnalysis(
        uint nodeId, int shortHours, int longDays, Dictionary<uint, string> nodeNames, DateTime? nowUtc = null)
    {
        var trends = GetNeighborSnrTrends(nodeId, shortHours, longDays, nodeNames, nowUtc);
        var result = new SignalAnalysisResult { Trends = trends, TotalNeighbors = trends.Count };

        var shortValid = trends.Where(t => t.ShortValid).ToList();
        var longValid  = trends.Where(t => t.LongValid).ToList();
        result.ShortValidNeighbors = shortValid.Count;
        result.LongValidNeighbors  = longValid.Count;

        float fallingSlope = MeshHealthThresholds.ShortFallingSlope(shortHours);
        float problemSlope = MeshHealthThresholds.NeighborProblemSlope(shortHours);

        if (nodeId != 0)
        {
            // Per-node view: the one link to this node.
            var t = trends.FirstOrDefault();
            result.WeatherLed = LedState.NoData;
            if (t != null && t.LongValid)
            {
                result.MedianLongSlope = t.LongSlope;
                result.AntennaLed = t.LongSlope < MeshHealthThresholds.LongAlert   ? LedState.Alert
                                  : t.LongSlope < MeshHealthThresholds.LongWarning ? LedState.Warning
                                  : LedState.Good;
            }
            if (t != null && t.ShortValid)
            {
                result.NeighborLed = t.ShortSlope < problemSlope ? LedState.Alert
                                   : t.ShortSlope < fallingSlope ? LedState.Warning
                                   : LedState.Good;
                if (result.NeighborLed != LedState.Good)
                {
                    result.ProblemNeighborId   = t.NeighborId;
                    result.ProblemNeighborName = t.NeighborName;
                    result.DecliningNeighbors  = 1;
                }
            }
        }
        else
        {
            // The own radio as the firmware sees it (LocalStats). Also tells the antenna LED whether
            // a falling SNR comes with a rising noise floor.
            result.Radio    = GetRadioHealth(longDays, nowUtc);
            result.RadioLed = result.Radio.State;

            // LED 1: Weather — several neighbours falling at the same time in the short window.
            // Only neighbours with enough recent data vote.
            if (shortValid.Count >= 2)
            {
                int decliningShort = shortValid.Count(t => t.ShortSlope < fallingSlope);
                result.DecliningNeighbors = decliningShort;
                result.WeatherLed = decliningShort >= 2 && decliningShort >= shortValid.Count * MeshHealthThresholds.WeatherAlertShare
                    ? LedState.Alert
                    : decliningShort >= 1 && decliningShort >= shortValid.Count * MeshHealthThresholds.WeatherWarningShare
                        ? LedState.Warning
                        : LedState.Good;
            }

            // LED 2: Long-term SNR — MOST neighbours falling over the long window. The median, not the
            // mean: one neighbour that moved away must not pull the verdict towards "own antenna". With
            // a single neighbour a drop cannot be told apart from that neighbour's own problem.
            if (longValid.Count >= 2)
            {
                float median       = MedianOf(longValid.Select(t => t.LongSlope));
                float fallingShare = longValid.Count(t => t.LongSlope < MeshHealthThresholds.LongFalling) / (float)longValid.Count;
                result.MedianLongSlope = median;
                result.AntennaLed =
                      median < MeshHealthThresholds.LongAlert   && fallingShare >= MeshHealthThresholds.LongAlertShare   ? LedState.Alert
                    : median < MeshHealthThresholds.LongWarning && fallingShare >= MeshHealthThresholds.LongWarningShare ? LedState.Warning
                    : LedState.Good;

                // Why is it falling? Three levels together say more than two: the SNR, the received
                // level of the packets (RSSI) and the noise floor. SNR and noise floor alone cannot tell
                // whether the neighbours are still as loud as before.
                //   noise up                 -> more interference power
                //   RSSI down, noise steady  -> attenuation: antenna, cable, plug or the path
                //   RSSI down, noise down    -> the receive chain attenuates signal and noise alike
                //   both steady              -> the levels do not show it
                // A heuristic, not an assignment: RSSI and noise floor are not measured at the same moment.
                var rssiSlopes = longValid.Where(t => t.RssiLongSlope.HasValue).Select(t => t.RssiLongSlope!.Value).ToList();
                if (rssiSlopes.Count >= 2) result.MedianRssiSlope = MedianOf(rssiSlopes);
                if (result.AntennaLed != LedState.Good)
                {
                    float? noiseSlope = result.Radio.NoiseSlopePerDay;
                    float? rssiSlope  = result.MedianRssiSlope;
                    bool noiseUp   = noiseSlope.HasValue && noiseSlope.Value >= Math.Max(MeshHealthThresholds.NoiseExplainsSlope, -median / 2f);
                    bool noiseDown = noiseSlope.HasValue && noiseSlope.Value <= -MeshHealthThresholds.LevelFallingSlope;
                    bool rssiDown  = rssiSlope.HasValue  && rssiSlope.Value  <= -MeshHealthThresholds.LevelFallingSlope;
                    result.AntennaCause =
                          noiseUp                              ? SnrLossCause.Interference
                        : rssiDown && noiseDown                ? SnrLossCause.ReceiveChain
                        : rssiDown                             ? SnrLossCause.OwnSide
                        : noiseSlope.HasValue && rssiSlope.HasValue ? SnrLossCause.Unclear
                        : noiseSlope.HasValue                  ? SnrLossCause.OwnSide      // no RSSI trend: as before
                        : SnrLossCause.Unknown;
                }
            }

            // LED 3: Neighbour problem — single neighbours clearly worse than the median of all.
            if (shortValid.Count >= 2)
            {
                float medianSlope = MedianOf(shortValid.Select(t => t.ShortSlope));
                float vsMedian    = MeshHealthThresholds.NeighborVsMedianSlope(shortHours);
                var problemNodes = shortValid
                    .Where(t => t.ShortSlope < problemSlope && t.ShortSlope < medianSlope - vsMedian)
                    .OrderBy(t => t.ShortSlope)
                    .ToList();
                var problemNode = problemNodes.FirstOrDefault();
                if (problemNode != null)
                {
                    result.ProblemNeighborId   = problemNode.NeighborId;
                    result.ProblemNeighborName = problemNode.NeighborName;
                    // Alert only with two or more problem nodes or more than a quarter of the neighbours
                    result.NeighborLed = problemNodes.Count >= 2 || problemNodes.Count >= shortValid.Count * 0.25
                        ? LedState.Alert
                        : LedState.Warning;
                }
                else
                {
                    result.NeighborLed = LedState.Good;
                }
            }

            // Availability of the regular neighbours. A neighbour that has gone silent takes no part in
            // the trends above any more; it must not make the LED greener by disappearing.
            var (avail, common, recentHours) = GetNeighbourAvailability(nodeNames, nowUtc);
            result.Neighbours           = avail;
            result.CommonRxRatio        = common;
            result.CommonRxDrop         = common.HasValue && common.Value < MeshHealthThresholds.CommonRxDropRatio;
            result.RecentListeningHours = recentHours;
            foreach (var t in trends)
            {
                var a = avail.FirstOrDefault(x => x.NodeId == t.NeighborId);
                if (a == null) continue;
                t.RecentRx = a.RecentRx; t.ExpectedRx = a.ExpectedGivenAll;
                t.Quiet = a.State == NeighborAvailabilityState.Quiet;
            }
            var ledCut = (nowUtc ?? DateTime.UtcNow).AddDays(-MeshHealthThresholds.NeighborLostLedDays);
            int lost = avail.Count(a => a.State == NeighborAvailabilityState.Lost && a.LastHeardUtc >= ledCut);
            if (lost > 0)
            {
                var lostLed = lost >= 2 || lost > avail.Count * 0.25 ? LedState.Alert : LedState.Warning;
                if (lostLed > result.NeighborLed) result.NeighborLed = lostLed;
            }
        }

        // LED 4: Paths, from the traceroutes
        var hop = GetHopCost(nodeId, longDays, nowUtc);
        var (changes, comparisons) = GetRouteChanges(nodeId, longDays, nowUtc);
        result.HopCost          = hop.Cost;
        result.HopSamples       = hop.Samples;
        result.HopMedianSnr     = hop.MedianSnr;
        result.HopMarginDb      = hop.MarginDb;
        result.PathP10MarginDb     = hop.P10MarginDb;
        result.WeakestLinkMarginDb = hop.WeakestMarginDb;
        result.WeakestLinkObserver = hop.WeakestObserver;
        result.WeakestLinkNeighbor = hop.WeakestNeighbor;
        result.RouteChanges     = changes;
        result.RouteComparisons = comparisons;
        (result.TraceRequests, result.TraceAnswered) = GetTracerouteSuccess(longDays, nowUtc, nodeId);
        // Two or three comparisons say little: the share only counts from a handful on.
        float share = comparisons >= MeshHealthThresholds.PathChangeMinComparisons ? result.RouteChangeShare : 0f;

        if (hop.Samples == 0)
        {
            // No measured link SNR. Are there traceroutes at all?
            if (CountTracerouteRows(nodeId, longDays, nowUtc) == 0)
                result.PathLed = LedState.NoData;
            else
                result.PathLed = share > MeshHealthThresholds.PathChangeWarningShare
                    ? LedState.Warning
                    : LedState.Good;
        }
        else
        {
            // The quality of the links decides; a changing path only adds a little.
            float pathScore = hop.Cost * 0.8f + share * 0.2f;
            result.PathLed = pathScore > MeshHealthThresholds.PathAlert   ? LedState.Alert
                           : pathScore > MeshHealthThresholds.PathWarning ? LedState.Warning
                           : LedState.Good;
        }

        // What the cost of the answered traceroutes cannot show:
        // links that regularly drop below the decoding limit, although the median looks fine …
        if (hop.Samples >= MeshHealthThresholds.PathP10MinSamples && hop.P10MarginDb < 0f && result.PathLed < LedState.Warning)
            result.PathLed = LedState.Warning;
        // … and requests that never came back. Twenty good answers out of a hundred requests are not a good path.
        if (result.TraceRequests >= MeshHealthThresholds.TracerouteMinRequests
            && result.TraceAnswered < result.TraceRequests * MeshHealthThresholds.TracerouteSuccessWarning
            && result.PathLed < LedState.Warning)
            result.PathLed = LedState.Warning;

        return result;
    }

    /// <summary>
    /// Returns the total number of traceroute rows (including direct-link sentinels) for a node.
    /// Used to distinguish "no data" from "data but no SNR".
    /// </summary>
    public int CountTracerouteRows(uint myNodeId, int days, DateTime? nowUtc = null)
    {
        long since = AnalysisSince(Since(days, nowUtc));
        using var con = Open();
        using var cmd = con.CreateCommand();
        if (myNodeId == 0)
        {
            cmd.CommandText = $"SELECT COUNT(*) FROM traceroute_hops WHERE timestamp>=$s AND {OwnTrace()}";
        }
        else
        {
            cmd.CommandText = $@"SELECT COUNT(*) FROM traceroute_hops
                WHERE (source_node_id=$me OR dest_node_id=$me) AND timestamp>=$s AND {OwnTrace()}";
            cmd.Parameters.AddWithValue("$me", (long)myNodeId);
        }
        cmd.Parameters.AddWithValue("$s", since);
        var val = cmd.ExecuteScalar();
        return val != null && val != DBNull.Value ? (int)(long)val : 0;
    }

    /// <summary>Quality of the radio links that traceroutes measured.</summary>
    /// <param name="Cost">0 = perfect, 1 = worst.</param>
    /// <param name="Samples">Measured link SNRs behind it (0 = no statement).</param>
    /// <param name="MedianSnr">Median SNR of these links in dB.</param>
    /// <param name="MarginDb">Median SNR above the decoding limit of the modem preset.</param>
    /// <param name="P10MarginDb">Reserve of the weakest tenth of the readings: what the links regularly drop to.</param>
    /// <param name="WeakestMarginDb">Reserve of the weakest single link (by its median).</param>
    /// <param name="WeakestObserver">The node that heard on that link …</param>
    /// <param name="WeakestNeighbor">… and the node it heard.</param>
    public sealed record HopCostResult(float Cost, int Samples, float MedianSnr, float MarginDb,
        float? P10MarginDb = null, float? WeakestMarginDb = null, uint WeakestObserver = 0, uint WeakestNeighbor = 0);

    /// <summary>
    /// Path cost from the link SNRs that traceroutes measured.
    /// Source is rf_link_obs: one row per measured link of either leg, including the last leg into our
    /// own node and direct links, without unknown hops (-128) and MQTT segments (raw 0).
    ///
    /// 70 % of the cost is how close the median SNR sits to the decoding limit of the modem preset
    /// (<see cref="SnrLimitDb"/>): at the limit the cost is 1, with 15 dB of reserve it is 0. The limit
    /// depends on the spreading factor, about -10 dB on ShortSlow and -17.5 dB on LongFast, so the same
    /// SNR is a good link on one mesh and a marginal one on another. The other 30 % is how much the SNR
    /// of one and the same link scatters between traceroutes; different links having different SNRs is
    /// no unsteadiness.
    /// nodeId = 0: all links. Otherwise the links that touch this node.
    /// </summary>
    public HopCostResult GetHopCost(uint nodeId, int days, DateTime? nowUtc = null)
    {
        long since = AnalysisSince(Since(days, nowUtc));

        var byLink = new Dictionary<(long observer, long neighbor), List<float>>();
        using (var con = Open())
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT observer, neighbor, snr FROM rf_link_obs WHERE source='traceroute' AND timestamp>=$s"
                            + (nodeId != 0 ? " AND (observer=$n OR neighbor=$n)" : "")
                            // Links measured by traceroutes of the connected node: a link reading carries
                            // the time of its traceroute, and that names its source.
                            + (OwnNodeId != 0
                                ? $" AND EXISTS (SELECT 1 FROM traceroute_hops h WHERE {OwnTrace("h.")} AND h.timestamp = rf_link_obs.timestamp)"
                                : "");
            cmd.Parameters.AddWithValue("$s", since);
            if (nodeId != 0) cmd.Parameters.AddWithValue("$n", (long)nodeId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var key = (r.GetInt64(0), r.GetInt64(1));
                if (!byLink.TryGetValue(key, out var list)) byLink[key] = list = new List<float>();
                list.Add((float)r.GetDouble(2));
            }
        }

        var all = byLink.Values.SelectMany(v => v).ToList();
        if (all.Count == 0) return new HopCostResult(0f, 0, 0f, 0f);

        float median = Median(all) ?? 0f;
        float margin = median - SnrLimitDb;
        var linkVariances = byLink.Values.Where(v => v.Count >= 3).Select(v => Variance(v) ?? 0f).ToList();
        float linkVariance = linkVariances.Count > 0 ? linkVariances.Average() : 0f;

        float level = Math.Clamp(1f - margin / MeshHealthThresholds.FullMarginDb, 0f, 1f);
        float cost  = 0.7f * level + 0.3f * Math.Min(1f, linkVariance / MeshHealthThresholds.FullLinkVariance);

        // A path is as good as its weakest link, and a median over many good links hides one bad one.
        var sorted = all.OrderBy(v => v).ToList();
        float p10 = sorted[(int)Math.Floor(0.1 * (sorted.Count - 1))];
        var weakest = byLink.Select(kv => (kv.Key, median: Median(kv.Value) ?? 0f)).OrderBy(x => x.median).First();
        return new HopCostResult(Math.Clamp(cost, 0f, 1f), all.Count, median, margin,
            p10 - SnrLimitDb, weakest.median - SnrLimitDb, (uint)weakest.Key.observer, (uint)weakest.Key.neighbor);
    }

    /// <summary>
    /// How often two consecutive traceroutes between the same two nodes took a different way back:
    /// the number of such changes and the number of comparisons. The share of the two says how settled
    /// the paths are, whether ten traceroutes ran within ten minutes or over a week; the earlier
    /// "changes per hour" gave opposite verdicts for the same behaviour.
    /// Traceroutes are only compared within the same source and destination (a telemetry.db that saw
    /// several own nodes holds several sources), an unknown hop matches any node, and a traceroute
    /// without a return leg is left out.
    /// nodeId = 0: all traceroutes. Otherwise those from or to this node.
    /// </summary>
    public (int changes, int comparisons) GetRouteChanges(uint nodeId, int days, DateTime? nowUtc = null)
    {
        long since = AnalysisSince(Since(days, nowUtc));

        // One traceroute = (source, destination, request) → time and the relays of the way back
        var routes = new Dictionary<(long src, long dst, long req), (long ts, List<uint> relays, bool hasBack)>();
        using (var con = Open())
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT request_id, source_node_id, dest_node_id, node_id, timestamp, hop_index, leg FROM traceroute_hops WHERE timestamp>=$s"
                            + (nodeId != 0 ? " AND (source_node_id=$n OR dest_node_id=$n)" : "")
                            + $" AND {OwnTrace()}"
                            + " ORDER BY source_node_id, dest_node_id, request_id, leg, hop_index";
            cmd.Parameters.AddWithValue("$s", since);
            if (nodeId != 0) cmd.Parameters.AddWithValue("$n", (long)nodeId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long src = r.GetInt64(1);
                var key = (src, r.GetInt64(2), r.GetInt64(0));
                if (!routes.TryGetValue(key, out var route))
                    route = (r.GetInt64(4), new List<uint>(), false);

                var node = (uint)r.GetInt64(3);
                long hopIndex = r.IsDBNull(5) ? 0 : r.GetInt64(5);
                if (r.IsDBNull(6))
                {
                    // Row of the earlier format: one row per relay of the way back, or the marker
                    // (hop_index -1) for a direct way back.
                    route.hasBack = true;
                    if (hopIndex >= 0) route.relays.Add(node);
                }
                else if (r.GetInt64(6) == 1)
                {
                    // Way back. Its last row is our own node receiving the reply, no relay.
                    route.hasBack = true;
                    if (node != (uint)src) route.relays.Add(node);
                }
                routes[key] = route;
            }
        }

        int changes = 0, comparisons = 0;
        foreach (var pair in routes.Where(kv => kv.Value.hasBack).GroupBy(kv => (kv.Key.src, kv.Key.dst)))
        {
            var ordered = pair.OrderBy(kv => kv.Value.ts).ThenBy(kv => kv.Key.req)
                              .Select(kv => kv.Value.relays).ToList();
            for (int i = 1; i < ordered.Count; i++)
            {
                comparisons++;
                if (!SignalTrendMath.SameRoute(ordered[i - 1], ordered[i])) changes++;
            }
        }
        return (changes, comparisons);
    }

    /// <summary>
    /// The state of our own radio as the firmware reports it in LocalStats, for the last
    /// <see cref="MeshHealthThresholds.RadioWindowHours"/> hours, plus the transmit airtime against the
    /// duty-cycle allowance of the region.
    ///
    /// The counters (packets received, bad, duplicate, relays, dropped) count since the node booted.
    /// What matters is their increase between two readings. A pair of readings is skipped when the
    /// radio rebooted in between: its uptime fell back, or (older rows without uptime, and a 32-bit
    /// counter that wrapped) a counter went down. A pair more than two hours apart is skipped too: the
    /// client was not connected and cannot say when the packets came. So a reboot or a gap never
    /// produces a negative or an inflated rate; the time that IS covered is reported with the result.
    /// A field the firmware does not report is "unknown", not zero. The noise floor is compared with the node's own usual level,
    /// the median over the long window: what is normal differs from site to site and radio to radio.
    /// </summary>
    /// <param name="days">Window for the usual noise level and its trend.</param>
    /// <param name="nowUtc">Reference time, for tests. Default: now.</param>
    public RadioHealth GetRadioHealth(int days, DateTime? nowUtc = null)
    {
        var radio = new RadioHealth { DutyCyclePercent = DutyCyclePercent };
        if (OwnNodeId == 0) return radio;

        long nowTs    = ToUnix(nowUtc ?? DateTime.UtcNow);
        long since    = AnalysisSince(days <= 0 ? 0 : nowTs - days * 86400L);
        long winStart = nowTs - MeshHealthThresholds.RadioWindowHours * 3600L;

        var rows = new List<(long ts, int? noise, long rx, long bad, long dupe, long relay, long canceled, long dropped, long? uptime, long? heap)>();
        float? airUtil = null;
        using (var con = Open())
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = @"
SELECT timestamp, noise_floor, num_packets_rx, num_packets_rx_bad, num_rx_dupe, num_tx_relay, num_tx_relay_canceled, num_tx_dropped,
       uptime_seconds, heap_free_bytes
FROM local_stats WHERE node_id = $n AND timestamp >= $s AND timestamp <= $now ORDER BY timestamp";
                cmd.Parameters.AddWithValue("$n", (long)OwnNodeId);
                cmd.Parameters.AddWithValue("$s", since);
                cmd.Parameters.AddWithValue("$now", nowTs);
                using var r = cmd.ExecuteReader();
                long V(int i) => r.IsDBNull(i) ? 0 : r.GetInt64(i);
                long? N(int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
                while (r.Read())
                    rows.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt32(1), V(2), V(3), V(4), V(5), V(6), V(7), N(8), N(9)));
            }
            using (var cmd = con.CreateCommand())
            {
                // SQLite: the bare column of a MAX() query comes from the row holding the maximum.
                cmd.CommandText = @"
SELECT air_util_tx, MAX(timestamp) FROM device_telemetry
WHERE node_id = $n AND air_util_tx IS NOT NULL AND timestamp >= $w AND timestamp <= $now";
                cmd.Parameters.AddWithValue("$n", (long)OwnNodeId);
                cmd.Parameters.AddWithValue("$w", winStart);
                cmd.Parameters.AddWithValue("$now", nowTs);
                using var r = cmd.ExecuteReader();
                if (r.Read() && !r.IsDBNull(0)) airUtil = (float)r.GetDouble(0);
            }
        }

        if (rows.Count > 0)
        {
            radio.LastReportUtc = DateTime.UnixEpoch.AddSeconds(rows[^1].ts);
            radio.HeapFreeBytes = rows[^1].heap;
        }

        // ── Counters: what was added inside the current window ──
        long rx = 0, bad = 0, dupe = 0, relay = 0, canceled = 0, dropped = 0, covered = 0;
        int reboots = 0;
        for (int i = 1; i < rows.Count; i++)
        {
            var a = rows[i - 1];
            var b = rows[i];
            bool rebooted = (a.uptime.HasValue && b.uptime.HasValue && b.uptime.Value < a.uptime.Value)
                         || b.rx < a.rx || b.bad < a.bad || b.dupe < a.dupe || b.relay < a.relay
                         || b.canceled < a.canceled || b.dropped < a.dropped;
            if (rebooted && b.ts >= nowTs - 86400) reboots++;
            if (b.ts < winStart) continue;
            if (b.ts - a.ts > 2 * 3600) continue;      // a gap: the client was not connected
            if (rebooted) continue;
            rx += b.rx - a.rx; bad += b.bad - a.bad; dupe += b.dupe - a.dupe;
            relay += b.relay - a.relay; canceled += b.canceled - a.canceled; dropped += b.dropped - a.dropped;
            covered += b.ts - a.ts;
        }
        radio.Reboots24h   = reboots;
        radio.CoveredHours = covered / 3600f;
        // Dropped transmissions are judged from the first one on, whatever the packet count: a full
        // transmit queue on a quiet channel is still a full transmit queue.
        if (covered > 0)
        {
            radio.TxDropped        = (int)Math.Min(int.MaxValue, dropped);
            radio.TxDroppedPerHour = dropped / radio.CoveredHours;
        }
        if (rx >= MeshHealthThresholds.RadioMinPackets)
        {
            radio.PacketsRx        = (int)Math.Min(int.MaxValue, rx);
            radio.BadSharePercent  = 100f * bad / rx;
            // A firmware that never reports duplicates leaves the counter at zero for ever. In a mesh
            // that is no reading of "none", it is "not reported".
            if (rows.Any(x => x.dupe > 0)) radio.DupeSharePercent = 100f * dupe / rx;
            if (relay + canceled > 0)
                radio.RelayCanceledSharePercent = 100f * canceled / (relay + canceled);
        }

        // ── Noise floor: now against the node's own usual level, and its trend ──
        var noise = rows.Where(x => x.noise.HasValue).Select(x => (x.ts, val: (float)x.noise!.Value)).ToList();
        var current  = noise.Where(x => x.ts >= winStart).Select(x => x.val).TakeLast(3).ToList();
        var baseline = noise.Where(x => x.ts < winStart).Select(x => x.val).ToList();
        if (current.Count > 0) radio.NoiseFloorNow = Median(current);
        if (baseline.Count >= MeshHealthThresholds.NoiseMinBaseline) radio.NoiseFloorBaseline = Median(baseline);
        radio.NoiseSlopePerDay = SignalTrendMath.LongSlopePerDay(noise, Math.Max(1, days));

        // ── Transmit airtime against the duty cycle ──
        radio.AirUtilTx = airUtil;

        // ── Verdict: the worst of the parts that have data ──
        var states = new List<LedState>();
        if (radio.BadSharePercent is float badShare)
        {
            states.Add(badShare > MeshHealthThresholds.BadShareAlert   ? LedState.Alert
                     : badShare > MeshHealthThresholds.BadShareWarning ? LedState.Warning
                     : LedState.Good);
        }
        if (radio.TxDropped > 0) states.Add(LedState.Warning);
        if (radio.NoiseRiseDb is float rise)
            states.Add(rise >= MeshHealthThresholds.NoiseRiseAlert   ? LedState.Alert
                     : rise >= MeshHealthThresholds.NoiseRiseWarning ? LedState.Warning
                     : LedState.Good);
        if (radio.DutyShare is float duty)
            states.Add(duty >= MeshHealthThresholds.DutyAlertShare  ? LedState.Alert
                     : duty >= MeshHealthThresholds.DutyPoliteShare ? LedState.Warning
                     : LedState.Good);
        radio.State = states.Count == 0 ? LedState.NoData : states.Max();
        return radio;
    }

    /// <summary>Reception rate of our radio: baseline per day and night, and the current window.</summary>
    /// <param name="DayPerHour">Typical receptions per hour by day (median over recorded hours).</param>
    /// <param name="NightPerHour">The same by night.</param>
    /// <param name="CurrentPerHour">Receptions per hour in the current window.</param>
    /// <param name="HasCurrent">False while the current window is too short to be compared.</param>
    /// <param name="IsDay">Whether it is day at the reference time.</param>
    public sealed record ReceptionRate(float DayPerHour, float NightPerHour, float CurrentPerHour, bool HasCurrent, bool IsDay)
    {
        public float Expected => IsDay ? DayPerHour : NightPerHour;
        /// <summary>A baseline for the current period exists and the current window can be compared to it.</summary>
        public bool Known => HasCurrent && Expected > 0f;
        /// <summary>current / expected, capped at 1. 1 when nothing can be said.</summary>
        public float Score => Known ? Math.Min(1f, CurrentPerHour / Expected) : 1f;
    }

    /// <summary>The current window needs at least this much listening time before it is compared.</summary>
    private const double MinCurrentWindowHours = 0.25;

    /// <summary>A new session continues the one before when that one's last reception is no older
    /// than this (a reconnect, a device reboot after saving its configuration).</summary>
    private const long ReconnectGapSeconds = 600;

    /// <summary>
    /// Day and night baseline of the reception rate and the rate of the current window.
    ///
    /// Counted are packets our radio received; what the MQTT broker delivered says nothing about the
    /// radio side. The baseline is the median over the hours in which the client recorded anything: an
    /// hour without a single row is an hour the client was not listening, not an hour of silence, and
    /// must not thin out the baseline. The current window never reaches across sunrise or sunset and
    /// only covers time in which the client was listening: since <see cref="ListeningSinceUtc"/>, and
    /// further back only when the session before ended no more than a reconnect ago. A break between
    /// two sessions is not silence. Without a running session there is no current rate at all.
    /// </summary>
    /// <param name="days">Baseline window in days.</param>
    /// <param name="currentWindowHours">How many hours back count as "current".</param>
    /// <param name="nowUtc">Reference time, for tests. Default: now.</param>
    public ReceptionRate GetReceptionRate(int days, int currentWindowHours = 2, DateTime? nowUtc = null)
    {
        long nowTs    = ToUnix(nowUtc ?? DateTime.UtcNow);
        long since    = AnalysisSince(days <= 0 ? 0 : nowTs - days * 86400L);
        long winStart = nowTs - Math.Max(1, currentWindowHours) * 3600L;
        bool isDayNow = IsDay(nowTs);

        using var con = Open();

        long Scalar(string sql, params (string name, long value)[] args)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
            var v = cmd.ExecuteScalar();
            return v == null || v == DBNull.Value ? -1 : (long)v;
        }

        // ── Baseline: receptions per recorded hour, before the current window ──
        var day = new List<float>();
        var night = new List<float>();
        long partialHour = winStart / 3600;   // the hour the window starts in is only partly baseline
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = $"SELECT timestamp / 3600, COUNT(*) FROM packet_rx WHERE timestamp >= $s AND timestamp < $w AND {RadioRxFilter} AND {OwnRx()} GROUP BY 1";
            cmd.Parameters.AddWithValue("$s", since);
            cmd.Parameters.AddWithValue("$w", winStart);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long hour = r.GetInt64(0);
                if (hour == partialHour) continue;
                (IsDay(hour * 3600 + 1800) ? day : night).Add(r.GetInt64(1));
            }
        }
        float dayRate   = Median(day)   ?? 0f;
        float nightRate = Median(night) ?? 0f;

        // ── Current window ──
        long effStart = winStart;
        // Not across sunrise or sunset: the rate before the change belongs to the other baseline.
        for (long t = nowTs - 300; t >= winStart; t -= 300)
        {
            if (IsDay(t) == isDayNow) continue;
            effStart = t + 300;
            break;
        }

        // Only time in which the client was listening. Not connected: nothing current to say.
        if (!ListeningSinceUtc.HasValue)
            return new ReceptionRate(dayRate, nightRate, 0f, false, isDayNow);
        long listening = ToUnix(ListeningSinceUtc.Value);
        if (listening > effStart)
        {
            // This session began inside the window. The time before it only counts when the session
            // before ended a reconnect ago (its last reception is at most ten minutes older) and was
            // itself recording from the start of the window on (rows in the hour before it); otherwise
            // from that session's first reception in the window.
            long lastBefore = Scalar($"SELECT MAX(timestamp) FROM packet_rx WHERE timestamp >= $a AND timestamp < $b AND {RadioRxFilter} AND {OwnRx()}",
                ("$a", effStart), ("$b", listening));
            if (lastBefore >= 0 && listening - lastBefore <= ReconnectGapSeconds)
            {
                long hourBefore = Scalar($"SELECT COUNT(*) FROM packet_rx WHERE timestamp >= $a AND timestamp < $b AND {RadioRxFilter} AND {OwnRx()}",
                    ("$a", effStart - 3600), ("$b", effStart));
                if (hourBefore <= 0)
                {
                    long first = Scalar($"SELECT MIN(timestamp) FROM packet_rx WHERE timestamp >= $a AND timestamp < $b AND {RadioRxFilter} AND {OwnRx()}",
                        ("$a", effStart), ("$b", listening));
                    effStart = Math.Max(effStart, first);
                }
            }
            else
            {
                effStart = listening;
            }
        }

        double hours = (nowTs - effStart) / 3600.0;
        if (hours < MinCurrentWindowHours)
            return new ReceptionRate(dayRate, nightRate, 0f, false, isDayNow);

        long current = Scalar($"SELECT COUNT(*) FROM packet_rx WHERE timestamp >= $a AND timestamp <= $b AND {RadioRxFilter} AND {OwnRx()}",
            ("$a", effStart), ("$b", nowTs));
        return new ReceptionRate(dayRate, nightRate, (float)(Math.Max(0, current) / hours), true, isDayNow);
    }

    /// <summary>A channel utilization reading older than this says nothing about the channel now.</summary>
    private const int ChannelUtilMaxAgeHours = 3;

    /// <summary>
    /// Global mesh health score (0–100) from six parts: quality of the radio links, share of changed
    /// paths, reception rate, channel utilization, the own radio (bad packets and noise floor) and the
    /// own transmit airtime against the duty cycle. Weights and limits are in
    /// <see cref="MeshHealthThresholds"/>. A part without data does not count as perfect; the score is
    /// formed from the parts that have data, and without any data there is no score.
    /// </summary>
    /// <param name="days">Window for the baselines and the traceroute data.</param>
    /// <param name="nowUtc">Reference time, for tests. Default: now.</param>
    public MeshHealthScore GetMeshHealthScore(int days, DateTime? nowUtc = null)
    {
        long nowTs = ToUnix(nowUtc ?? DateTime.UtcNow);
        long windowStart = days <= 0 ? 0 : nowTs - days * 86400L;
        long since = AnalysisSince(windowStart);

        // 1. Reception rate against the day or night baseline. (The ACK rate would be the obvious
        //    measure, but the firmware keeps it to itself.)
        var rx = GetReceptionRate(days, 2, nowUtc);

        // 2. Channel utilization where it matters for us: our own node and the nodes our radio hears
        //    directly, and only readings that are still fresh. A node far away that reached us over MQTT
        //    measures a different channel.
        //    A reading covers about one minute (the firmware sums six ten-second slots) and a node
        //    reports one every quarter of an hour or less often. Taking each node's LATEST reading let a
        //    single busy minute stand for three hours. So each node counts with the MEDIAN of its
        //    readings in the window; the peak and the age of the last reading are kept for the tooltip.
        var relevant = new HashSet<uint>();
        if (OwnNodeId != 0) relevant.Add(OwnNodeId);
        var chanUtilPerNode = new List<(uint nodeId, float cu)>();
        var chanReadings = new Dictionary<uint, List<(long ts, float cu)>>();
        var chanNodes = new List<ChannelUtilNode>();
        using (var con = Open())
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = $"SELECT DISTINCT node_id FROM packet_rx WHERE timestamp >= $s AND {DirectRxFilter} AND {OwnRx()}";
                cmd.Parameters.AddWithValue("$s", since);
                using var r = cmd.ExecuteReader();
                while (r.Read()) relevant.Add((uint)r.GetInt64(0));
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = @"
SELECT node_id, timestamp, channel_utilization
FROM device_telemetry
WHERE channel_utilization IS NOT NULL AND timestamp >= $recent AND timestamp <= $now
ORDER BY node_id, timestamp";
                cmd.Parameters.AddWithValue("$recent", nowTs - ChannelUtilMaxAgeHours * 3600L);
                cmd.Parameters.AddWithValue("$now", nowTs);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var nid = (uint)r.GetInt64(0);
                    if (!relevant.Contains(nid)) continue;
                    if (!chanReadings.TryGetValue(nid, out var list)) chanReadings[nid] = list = new List<(long, float)>();
                    list.Add((r.GetInt64(1), Math.Clamp((float)r.GetDouble(2), 0f, 100f)));
                }
            }
        }
        foreach (var (nid, list) in chanReadings)
        {
            float med = Median(list.Select(x => x.cu)) ?? 0f;
            chanUtilPerNode.Add((nid, med));
            chanNodes.Add(new ChannelUtilNode(nid, med, list.Max(x => x.cu), list.Count,
                (int)Math.Max(0, (nowTs - list[^1].ts) / 60)));
        }
        chanNodes = chanNodes.OrderByDescending(n => n.Median).ToList();
        // What the value stands on: how long this node has been recorded (inside the current analysis
        // period) and how many direct neighbours the window holds. Two nodes with the same score and the
        // same coverage can rest on one day with two neighbours or on months with thirty.
        float observedDays = 0f;
        using (var con = Open())
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT MIN(timestamp) FROM packet_rx WHERE timestamp >= $e AND {RadioRxFilter} AND {OwnRx()}";
            cmd.Parameters.AddWithValue("$e", _analysisEpochTs);
            if (cmd.ExecuteScalar() is long first && first > 0 && first < nowTs)
                observedDays = (nowTs - first) / 86400f;
        }
        int directNeighbours = relevant.Count - (OwnNodeId != 0 ? 1 : 0);

        bool  chanKnown   = chanUtilPerNode.Count > 0;
        float channelUtil = chanKnown ? chanUtilPerNode.Average(x => x.cu) : 0f;

        // 3. Paths: link quality and share of changed paths over all recorded traceroutes
        var hop = GetHopCost(0, days, nowUtc);
        var (changes, comparisons) = GetRouteChanges(0, days, nowUtc);
        float changeShare = comparisons > 0 ? changes / (float)comparisons : 0f;
        bool  routesKnown = comparisons > 0 || CountTracerouteRows(0, days, nowUtc) > 0;

        // 4. The own radio and its transmit airtime
        var radio = GetRadioHealth(days, nowUtc);

        // 5. Traceroutes asked for and answered
        var (traceRequests, traceAnswered) = GetTracerouteSuccess(days, nowUtc);

        // Score: 100 = perfect. Each part is a penalty between 0 and 1 with a weight; only parts with
        // data take part.
        var parts   = new List<(float weight, float penalty)>();
        var missing = new List<string>();
        void Part(string name, bool known, float weight, float penalty)
        {
            if (known) parts.Add((weight, penalty));
            else missing.Add(name);
        }
        Part("StrMeshPartPathCost",   hop.Samples > 0, MeshHealthThresholds.WeightPathCost, hop.Cost);
        Part("StrMeshPartPathChange", comparisons >= MeshHealthThresholds.PathChangeMinComparisons,
                                      MeshHealthThresholds.WeightPathChange, changeShare);
        Part("StrMeshPartReception",  rx.Known, MeshHealthThresholds.WeightReception, MeshHealthThresholds.RxPenalty(rx.Score));
        Part("StrMeshPartChannel",    chanKnown, MeshHealthThresholds.WeightChannel,
                                      Math.Min(1f, channelUtil / MeshHealthThresholds.ChannelUtilFull));
        Part("StrMeshPartRadio",      radio.PenaltyKnown, MeshHealthThresholds.WeightRadio, radio.Penalty);
        Part("StrMeshPartDuty",       radio.DutyShare.HasValue, MeshHealthThresholds.WeightDutyCycle,
                                      Math.Clamp(radio.DutyShare ?? 0f, 0f, 1f));

        // How much of the score stands on data: the weights of the parts that have some.
        float coverage = Math.Clamp(parts.Sum(p => p.weight) / MeshHealthThresholds.WeightTotal, 0f, 1f);

        bool  hasData = parts.Count > 0;
        float score   = hasData
            ? Math.Clamp(100f * (1f - parts.Sum(p => p.weight * p.penalty) / parts.Sum(p => p.weight)), 0f, 100f)
            : 0f;

        var scoreState = !hasData                                  ? LedState.NoData
                       : score > MeshHealthThresholds.ScoreGood    ? LedState.Good
                       : score > MeshHealthThresholds.ScoreWarning ? LedState.Warning
                       : LedState.Alert;

        // ── Conditions that take precedence over the score ──
        // The score is a weighted mean. A radio that hears nothing at all has an idle channel, no bad
        // packets and little airtime of its own: with the reception part at zero the mean still came to
        // 75 % and a green LED. A critical single condition must not be averaged away by the rest, so
        // it is named on its own and the LED is never better than its severity. The score stays what it
        // is, a figure to compare over time.
        var issues = new List<HealthIssue>();
        if (rx.Known && rx.Score <= MeshHealthThresholds.RxCritical)
            issues.Add(new HealthIssue("StrIssueReceptionLost", LedState.Alert, new object[] { rx.CurrentPerHour, rx.Expected }));
        if (radio.DutyShare is float dutyNow && dutyNow >= MeshHealthThresholds.DutyAlertShare)
            issues.Add(new HealthIssue("StrIssueDutyLimit", LedState.Alert, new object[] { radio.AirUtilTx ?? 0f, radio.DutyCyclePercent }));
        if (radio.TxDropped > 0)
            issues.Add(radio.TxDropped == 1
                ? new HealthIssue("StrIssueTxQueueOne", LedState.Warning, new object[] { radio.CoveredHours })
                : new HealthIssue("StrIssueTxQueue", LedState.Warning, new object[] { radio.TxDropped, radio.CoveredHours }));
        var state = issues.Count > 0 && issues.Max(i => i.Severity) > scoreState ? issues.Max(i => i.Severity) : scoreState;

        // ── Diagnosis hints: readings that only mean something together ──
        // They colour nothing and claim nothing: each names what the combination points to.
        var hints = new List<HealthHint>();
        if (radio.BadSharePercent is float badNow && badNow > MeshHealthThresholds.BadShareWarning && chanKnown)
            hints.Add(channelUtil >= MeshHealthThresholds.CollisionChannelUtil
                ? new HealthHint("StrHintCollisions", new object[] { badNow, channelUtil })
                : new HealthHint("StrHintBadWithoutLoad", new object[] { badNow, channelUtil }));
        if (radio.TxDropped > 0 && ((radio.DutyShare ?? 0f) >= MeshHealthThresholds.DutyPoliteShare || (radio.AirUtilTx ?? 0f) >= 5f))
            hints.Add(new HealthHint("StrHintRelayOverload", new object[] { radio.TxDropped, radio.AirUtilTx ?? 0f }));
        if (traceRequests >= MeshHealthThresholds.TracerouteMinRequests
            && traceAnswered < traceRequests * MeshHealthThresholds.TracerouteSuccessWarning
            && (!rx.Known || rx.Score >= MeshHealthThresholds.RxTolerance)
            && (hop.Samples == 0 || hop.Cost <= MeshHealthThresholds.PathWarning))
            hints.Add(new HealthHint("StrHintRemoteMesh", new object[] { traceAnswered, traceRequests }));
        if (rx.Known && rx.Score < MeshHealthThresholds.RxLow)
        {
            // Does MQTT hide it? The radio side is thin while the broker delivers as much as ever.
            float? mqtt = MqttRateRatio(since, nowTs);
            if (mqtt >= 0.7f)
                hints.Add(new HealthHint("StrHintMqttMasks", new object[] { rx.Score * 100f, mqtt.Value * 100f }));
        }
        if (radio.Reboots24h >= MeshHealthThresholds.RebootHintCount)
            hints.Add(new HealthHint("StrHintReboots", new object[] { radio.Reboots24h }));

        // While the radio transmits it hears nothing (half duplex). With noticeable airtime of its own,
        // also relate the receptions to the time it could listen at all. An approximation: switching
        // times are not in it.
        float? rxTxCorrected = rx.HasCurrent && radio.AirUtilTx is float txNow
                               && txNow >= MeshHealthThresholds.TxCorrectionMinPercent && txNow < 100f
            ? rx.CurrentPerHour / (1f - txNow / 100f)
            : null;

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var ordered = chanUtilPerNode.OrderByDescending(x => x.cu).ToList();
        Logger.Debug($"[MeshHealth] score={score.ToString("F0", inv)} parts={parts.Count} coverage={coverage.ToString("F2", inv)} rx={rx.CurrentPerHour.ToString("F1", inv)}/h of {rx.Expected.ToString("F1", inv)}/h known={rx.Known} " +
                     $"hopCost={hop.Cost.ToString("F2", inv)} margin={hop.MarginDb.ToString("F1", inv)}dB changes={changes}/{comparisons} radio={radio.State} " +
                     $"channelUtil={channelUtil.ToString("F2", inv)}% from {ordered.Count} nodes: [{string.Join(", ", ordered.Select(x => $"!{x.nodeId:x8}={x.cu.ToString("F1", inv)}%"))}]");

        return new MeshHealthScore
        {
            Score                = score,
            Coverage             = coverage,
            MissingParts         = missing,
            ObservedDays         = observedDays,
            DirectNeighbors      = Math.Max(0, directNeighbours),
            AnalysisSinceUtc     = _analysisEpochTs > windowStart ? AnalysisEpochUtc : null,
            State                = state,
            AvgPathCost          = hop.Cost,
            PathSamples          = hop.Samples,
            PathMedianSnr        = hop.MedianSnr,
            PathMarginDb         = hop.MarginDb,
            SnrLimitDb           = SnrLimitDb,
            PathKnown            = hop.Samples > 0 || routesKnown,
            RouteChanges         = changes,
            RouteComparisons     = comparisons,
            DayRxPerHour         = rx.DayPerHour,
            NightRxPerHour       = rx.NightPerHour,
            CurrentRxPerHour     = rx.CurrentPerHour,
            RxScore              = rx.Score,
            RxKnown              = rx.Known,
            IsDay                = rx.IsDay,
            ChannelUtilization   = channelUtil,
            ChannelUtilKnown     = chanKnown,
            ChannelUtilNodeCount = ordered.Count,
            ChannelUtilDetail    = string.Join("\n  ", ordered.Take(5).Select(x => $"!{x.nodeId:x8} = {x.cu.ToString("F1", inv)}%")),
            ChannelUtilNodes     = chanNodes,
            Radio                = radio,
            ScoreState           = scoreState,
            Issues               = issues,
            Hints                = hints,
            RxPerHourTxCorrected = rxTxCorrected,
            PathP10MarginDb      = hop.P10MarginDb,
            WeakestLinkMarginDb  = hop.WeakestMarginDb,
            WeakestLinkObserver  = hop.WeakestObserver,
            WeakestLinkNeighbor  = hop.WeakestNeighbor,
            TraceRequests        = traceRequests,
            TraceAnswered        = traceAnswered,
        };
    }

    /// <summary>Packets from the MQTT broker per hour in the last two hours against the usual hourly
    /// count before (median over the hours that had any). Null when there is no usual level.</summary>
    private float? MqttRateRatio(long since, long nowTs)
    {
        long winStart = nowTs - 2 * 3600L;
        var hourly = new List<float>();
        long current = 0;
        using var con = Open();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = $"SELECT timestamp / 3600, COUNT(*) FROM packet_rx WHERE timestamp >= $s AND timestamp < $w AND via_mqtt = 1 AND {OwnRx()} GROUP BY 1";
            cmd.Parameters.AddWithValue("$s", since);
            cmd.Parameters.AddWithValue("$w", winStart);
            using var r = cmd.ExecuteReader();
            while (r.Read()) hourly.Add(r.GetInt64(1));
        }
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = $"SELECT COUNT(*) FROM packet_rx WHERE timestamp >= $w AND timestamp <= $now AND via_mqtt = 1 AND {OwnRx()}";
            cmd.Parameters.AddWithValue("$w", winStart);
            cmd.Parameters.AddWithValue("$now", nowTs);
            current = cmd.ExecuteScalar() is long c ? c : 0;
        }
        float usual = Median(hourly) ?? 0f;
        return usual >= 5f ? (current / 2f) / usual : null;
    }

    /// <summary>Every node id that has rows in one of the telemetry tables.</summary>
    public List<uint> GetKnownNodeIds()
    {
        var result = new HashSet<uint>();
        using var con = Open();
        foreach (var table in new[] { "device_telemetry", "environment_telemetry", "packet_rx" })
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT DISTINCT node_id FROM {table}";
            using var r = cmd.ExecuteReader();
            while (r.Read()) result.Add((uint)r.GetInt64(0));
        }
        return result.ToList();
    }

    /// <summary>
    /// Returns the most recent rx_snr per node within the given day window.
    /// Used to pre-populate SignalQualityColor on startup from DB history.
    /// </summary>
    public Dictionary<uint, float> GetLastSnrPerNode(int days)
    {
        long since = Since(days);
        using var con = Open();
        using var cmd = con.CreateCommand();
        // Direct receptions only (hop_count 0, not MQTT; an unknown hop count is not local) — a
        // relayed packet's rx_snr is the LAST HOP's SNR and must not be restored as the
        // originator's signal quality (it painted far nodes red/green).
        cmd.CommandText = $@"
SELECT node_id, rx_snr FROM packet_rx
WHERE timestamp = (
    SELECT MAX(timestamp) FROM packet_rx p2
    WHERE p2.node_id = packet_rx.node_id AND p2.timestamp >= $s AND p2.rx_snr IS NOT NULL
      AND p2.hop_count = 0 AND (p2.via_mqtt IS NULL OR p2.via_mqtt = 0) AND {OwnRx("p2.")}
)
AND timestamp >= $s AND rx_snr IS NOT NULL AND {DirectRxFilter} AND {OwnRx()}";
        cmd.Parameters.AddWithValue("$s", since);
        var result = new Dictionary<uint, float>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            result[(uint)r.GetInt64(0)] = (float)r.GetDouble(1);
        return result;
    }

    /// <summary>
    /// Returns the most recent battery_percent per node within the given day window.
    /// Used to pre-populate BatteryStatusColor on startup from DB history.
    /// </summary>
    public Dictionary<uint, float> GetLastBatteryPerNode(int days)
    {
        long since = Since(days);
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
SELECT node_id, battery_percent FROM device_telemetry
WHERE timestamp = (
    SELECT MAX(timestamp) FROM device_telemetry d2
    WHERE d2.node_id = device_telemetry.node_id AND d2.timestamp >= $s AND d2.battery_percent IS NOT NULL
)
AND timestamp >= $s AND battery_percent IS NOT NULL";
        cmd.Parameters.AddWithValue("$s", since);
        var result = new Dictionary<uint, float>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            result[(uint)r.GetInt64(0)] = (float)r.GetDouble(1);
        return result;
    }

    // ── Utilities ─────────────────────────────────────────────────────────────

    private SqliteConnection Open()
    {
        var con = new SqliteConnection(_connectionString);
        con.Open();
        return con;
    }

    /// Returns the most recent 0-hop (direct HF, not MQTT) contact for a node: timestamp + SNR + RSSI.
    public (DateTime? LastSeen, float? Snr, int? Rssi) GetDirectNeighborContact(uint nodeId)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            // SQLite: non-aggregated columns come from the MAX(timestamp) row
            cmd.CommandText =
                "SELECT MAX(timestamp), rx_snr, rx_rssi FROM packet_rx " +
                $"WHERE node_id = $n AND rx_rssi IS NOT NULL AND {DirectRxFilter} GROUP BY node_id";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            using var r = cmd.ExecuteReader();
            if (!r.Read() || r.IsDBNull(0)) return (null, null, null);
            var ts   = FromUnix(r.GetInt64(0));
            float? snr  = r.IsDBNull(1) ? null : (float)r.GetDouble(1);
            int?   rssi = r.IsDBNull(2) ? null : (int)r.GetInt64(2);
            return (ts, snr, rssi);
        }
    }

    /// <summary>What our own records say about how a node reached us — the basis of <c>NodeInfo.Link</c>,
    /// independent of the device NodeDB whose rows rotate out. Direct = our radio heard it with 0 hops (real
    /// RSSI, not MQTT; or an rf_links row we observed), RF = any hop count over our radio, MQTT = packets flagged
    /// via_mqtt, HeardUs = the node's own report (NeighborInfo list / traceroute leg) of hearing us directly.
    /// Rows written before the via_mqtt column count as radio receptions only when they carry an RSSI.</summary>
    public sealed record LinkEvidence(uint NodeId)
    {
        public DateTime? LastRfAt     { get; init; }
        public int?      LastRfHops   { get; init; }
        public DateTime? LastDirectAt { get; init; }
        public float?    DirectSnr    { get; init; }
        public int?      DirectRssi   { get; init; }
        public DateTime? LastMqttAt   { get; init; }
        public DateTime? HeardUsAt    { get; init; }
        public float?    HeardUsSnr   { get; init; }
    }

    public Dictionary<uint, LinkEvidence> GetLinkEvidence(uint myNodeId)
    {
        var result = new Dictionary<uint, LinkEvidence>();
        LinkEvidence Get(uint id) => result.TryGetValue(id, out var e) ? e : (result[id] = new LinkEvidence(id));
        const string radio = "rx_rssi IS NOT NULL AND (via_mqtt IS NULL OR via_mqtt = 0)";
        // What THIS node received: a node that another of our devices hears directly at another site
        // is no direct neighbour of the one connected now. Rows without a receiver (before 1.7.4.1) count.
        string own = myNodeId == 0 ? "1=1" : $"(rx_node IS NULL OR rx_node = {myNodeId})";

        lock (_lock)
        {
            using var con = Open();

            // SQLite: the bare columns of a MAX() query come from the row holding the maximum.
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = $"SELECT node_id, MAX(timestamp), hop_count FROM packet_rx WHERE {radio} AND {own} GROUP BY node_id";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = (uint)r.GetInt64(0);
                    result[id] = Get(id) with
                    {
                        LastRfAt   = FromUnix(r.GetInt64(1)),
                        LastRfHops = r.IsDBNull(2) ? null : (int)r.GetInt64(2),
                    };
                }
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = $"SELECT node_id, MAX(timestamp), rx_snr, rx_rssi FROM packet_rx WHERE {radio} AND {own} AND hop_count = 0 GROUP BY node_id";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = (uint)r.GetInt64(0);
                    result[id] = Get(id) with
                    {
                        LastDirectAt = FromUnix(r.GetInt64(1)),
                        DirectSnr    = r.IsDBNull(2) ? null : (float)r.GetDouble(2),
                        DirectRssi   = r.IsDBNull(3) ? null : (int)r.GetInt64(3),
                    };
                }
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText = $"SELECT node_id, MAX(timestamp) FROM packet_rx WHERE via_mqtt = 1 AND {own} GROUP BY node_id";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = (uint)r.GetInt64(0);
                    result[id] = Get(id) with { LastMqttAt = FromUnix(r.GetInt64(1)) };
                }
            }
            if (myNodeId != 0)
            {
                // Links WE observed (own 0-hop receptions, the last leg of a traceroute reply): direct evidence
                // with no retention limit — the map's "permanent" neighbour lines rely on it.
                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = "SELECT neighbor, MAX(last_seen), snr FROM rf_links WHERE observer = $me GROUP BY neighbor";
                    cmd.Parameters.AddWithValue("$me", (long)myNodeId);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var id = (uint)r.GetInt64(0);
                        var at = FromUnix(r.GetInt64(1));
                        var e  = Get(id);
                        if (e.LastDirectAt is DateTime known && known >= at) continue;
                        result[id] = e with
                        {
                            LastDirectAt = at,
                            DirectSnr    = r.IsDBNull(2) ? e.DirectSnr : (float)r.GetDouble(2),
                        };
                    }
                }
                // Links where WE are the neighbour: the observer reported hearing us directly.
                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = "SELECT observer, MAX(last_seen), snr FROM rf_links WHERE neighbor = $me GROUP BY observer";
                    cmd.Parameters.AddWithValue("$me", (long)myNodeId);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var id = (uint)r.GetInt64(0);
                        result[id] = Get(id) with
                        {
                            HeardUsAt  = FromUnix(r.GetInt64(1)),
                            HeardUsSnr = r.IsDBNull(2) ? null : (float)r.GetDouble(2),
                        };
                    }
                }
            }
        }
        return result;
    }

    /// <summary>Forgets a node's locally remembered identity (names, hardware, role) — used when the node is
    /// deleted from the device NodeDB so it does not come back named from this store.</summary>
    public void DeleteNodeIdentity(uint nodeId)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM node_identity WHERE node_id = $n";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.ExecuteNonQuery();
        }
    }

    // ── Identity moves (FW 2.8: node number = crc32(public key)) ─────────────

    /// <summary>A node number that was re-filed under another one.</summary>
    public sealed record NodeRenumber(uint OldId, uint NewId, string KeyBase64, DateTime At);

    /// <summary>Re-file everything stored under <paramref name="oldId"/> under <paramref name="newId"/> and
    /// remember the move. One transaction: history rows are re-keyed, the per-node singletons (status,
    /// identity, RF links) keep whichever row is newer, and a link a node would get to itself is dropped.
    /// Returns the number of rows that changed.</summary>
    public int MigrateNodeId(uint oldId, uint newId, string keyBase64)
    {
        if (oldId == 0 || newId == 0 || oldId == newId) return 0;
        lock (_lock)
        {
            using var con = Open();
            using var tx = con.BeginTransaction();
            int changed = 0;

            int Exec(string sql)
            {
                using var c = con.CreateCommand();
                c.Transaction = tx;
                c.CommandText = sql;
                c.Parameters.AddWithValue("$old", (long)oldId);
                c.Parameters.AddWithValue("$new", (long)newId);
                return c.ExecuteNonQuery();
            }

            // History: plain re-key
            foreach (var table in new[] { "packet_rx", "device_telemetry", "environment_telemetry", "local_stats",
                                          "node_positions", "request_echo" })
                changed += Exec($"UPDATE {table} SET node_id = $new WHERE node_id = $old");
            changed += Exec("UPDATE packet_rx SET rx_node = $new WHERE rx_node = $old");
            changed += Exec("UPDATE radio_settings_log SET own_node = $new WHERE own_node = $old");
            changed += Exec("UPDATE OR IGNORE traceroute_requests SET source_node = $new WHERE source_node = $old");
            changed += Exec("UPDATE traceroute_requests SET dest_node = $new WHERE dest_node = $old");
            foreach (var col in new[] { "source_node_id", "dest_node_id", "node_id" })
                changed += Exec($"UPDATE traceroute_hops SET {col} = $new WHERE {col} = $old");
            foreach (var col in new[] { "observer", "neighbor" })
                changed += Exec($"UPDATE rf_link_obs SET {col} = $new WHERE {col} = $old");
            foreach (var col in new[] { "locked_to", "from_node" })
                changed += Exec($"UPDATE waypoints SET {col} = $new WHERE {col} = $old");

            // RF links (primary key observer+neighbor+source): where the new number already has the link,
            // the fresher of the two rows wins.
            foreach (var (col, other) in new[] { ("observer", "neighbor"), ("neighbor", "observer") })
            {
                Exec($@"DELETE FROM rf_links WHERE {col} = $old AND EXISTS (
                            SELECT 1 FROM rf_links n WHERE n.{col} = $new AND n.{other} = rf_links.{other}
                              AND n.source = rf_links.source AND n.last_seen >= rf_links.last_seen)");
                changed += Exec($"UPDATE OR REPLACE rf_links SET {col} = $new WHERE {col} = $old");
            }
            Exec("DELETE FROM rf_links WHERE observer = neighbor");
            Exec("DELETE FROM rf_link_obs WHERE observer = neighbor");

            // One row per node: keep the newer one
            foreach (var table in new[] { "node_status", "node_identity" })
            {
                Exec($@"DELETE FROM {table} WHERE node_id = $new AND EXISTS (
                            SELECT 1 FROM {table} o WHERE o.node_id = $old AND o.timestamp > {table}.timestamp)");
                changed += Exec($"UPDATE OR IGNORE {table} SET node_id = $new WHERE node_id = $old");
                Exec($"DELETE FROM {table} WHERE node_id = $old");
            }

            // A chain (A -> B earlier, now B -> C) keeps pointing at the newest number.
            Exec("UPDATE node_renumber SET new_id = $new WHERE new_id = $old");
            using (var ins = con.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = @"INSERT OR REPLACE INTO node_renumber (old_id, new_id, key, timestamp)
                                    VALUES ($old, $new, $key, $ts)";
                ins.Parameters.AddWithValue("$old", (long)oldId);
                ins.Parameters.AddWithValue("$new", (long)newId);
                ins.Parameters.AddWithValue("$key", keyBase64 ?? string.Empty);
                ins.Parameters.AddWithValue("$ts", ToUnix(DateTime.UtcNow));
                ins.ExecuteNonQuery();
            }
            // The number a node moved TO is alive by definition.
            Exec("DELETE FROM node_renumber WHERE old_id = $new");

            tx.Commit();
            return changed;
        }
    }

    /// <summary>All retired node numbers (old → where they went).</summary>
    public Dictionary<uint, NodeRenumber> GetRetiredNodes()
    {
        var result = new Dictionary<uint, NodeRenumber>();
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT old_id, new_id, key, timestamp FROM node_renumber";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                uint oldId = (uint)r.GetInt64(0);
                result[oldId] = new NodeRenumber(oldId, (uint)r.GetInt64(1), r.GetString(2), FromUnix(r.GetInt64(3)));
            }
        }
        return result;
    }

    /// <summary>A retired number is in use again by a different node — stop suppressing it.</summary>
    public void UnretireNode(uint oldId)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM node_renumber WHERE old_id = $n";
            cmd.Parameters.AddWithValue("$n", (long)oldId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Node number the device with this factory id (MyNodeInfo.device_id, hex) had when we last
    /// connected to it; 0 = never seen. Lets the client follow its OWN device across a new key, where the
    /// public key no longer links the old number to the new one.</summary>
    public uint GetDeviceNodeNum(string deviceIdHex)
    {
        if (string.IsNullOrEmpty(deviceIdHex)) return 0;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT value FROM meta WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", "device_node:" + deviceIdHex);
            return cmd.ExecuteScalar() is string s && uint.TryParse(s, out var n) ? n : 0;
        }
    }

    public void SetDeviceNodeNum(string deviceIdHex, uint nodeNum)
    {
        if (string.IsNullOrEmpty(deviceIdHex) || nodeNum == 0) return;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO meta (key, value) VALUES ($k, $v)";
            cmd.Parameters.AddWithValue("$k", "device_node:" + deviceIdHex);
            cmd.Parameters.AddWithValue("$v", nodeNum.ToString());
            cmd.ExecuteNonQuery();
        }
    }

    private static long ToUnix(DateTime dt)
        => (long)(dt.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds;

    private static DateTime FromUnix(long unix)
        => DateTime.UnixEpoch.AddSeconds(unix).ToLocalTime();

    private long Since(int days, DateTime? nowUtc = null)
        => days <= 0 ? 0 : ToUnix((nowUtc ?? DateTime.UtcNow).AddDays(-days));

    private bool IsDay(long unixTs)
        => SunriseSunsetService.IsDay(DateTime.UnixEpoch.AddSeconds(unixTs), Latitude, Longitude);

    private static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6_371_000;
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180)
              * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static float? Median(IEnumerable<float> values)
    {
        var arr = values.OrderBy(x => x).ToArray();
        if (arr.Length == 0) return null;
        int mid = arr.Length / 2;
        return arr.Length % 2 == 1 ? arr[mid] : (arr[mid - 1] + arr[mid]) / 2f;
    }

    private static float? Variance(IEnumerable<float> values)
    {
        var arr = values.ToArray();
        if (arr.Length < 2) return null;
        double mean = arr.Average();
        return (float)(arr.Sum(x => (x - mean) * (x - mean)) / (arr.Length - 1));
    }

    private static float? Average(IEnumerable<float> values)
    {
        var arr = values.ToArray();
        return arr.Length > 0 ? (float?)arr.Average() : null;
    }

    /// <summary>
    /// Returns recent TracerouteResult objects reconstructed from the DB. days=0 means no cutoff.
    /// Traceroutes stored since 1.7.4.1 come back as they were received: both legs, every SNR, direct
    /// connections included. For older rows only the relays of the way back are known; their way out is
    /// approximated as the reversed way back, as before.
    /// </summary>
    public List<Models.TracerouteResult> GetRecentTracerouteResults(int days)
    {
        long cutoff = days > 0 ? ToUnix(DateTime.UtcNow.AddDays(-days)) : 0;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            // hop_index -1 is the marker row of the earlier format for a direct way back: it carries no hop.
            cmd.CommandText = @"
SELECT request_id, source_node_id, dest_node_id, timestamp, leg, hop_index, node_id, snr_towards, snr_back
FROM traceroute_hops
WHERE ($cutoff = 0 OR timestamp >= $cutoff) AND hop_index >= 0
ORDER BY timestamp DESC, request_id, source_node_id, dest_node_id, leg, hop_index";
            cmd.Parameters.AddWithValue("$cutoff", cutoff);

            // Unknown SNR as the firmware's own marker, so every reader treats it alike (IsNonRfSnr).
            static int Scaled(SqliteDataReader r, int column) =>
                r.IsDBNull(column) ? int.MinValue : (int)Math.Round(r.GetDouble(column) * 4);

            var order = new List<(long req, uint src, uint dst)>();
            var byRequest = new Dictionary<(long req, uint src, uint dst),
                (long ts, List<(uint node, int snr)> forward, List<(uint node, int snr)> back, List<(uint node, int towards, int back)> legacy)>();
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    var key = (r.GetInt64(0), (uint)r.GetInt64(1), (uint)r.GetInt64(2));
                    if (!byRequest.TryGetValue(key, out var t))
                    {
                        t = (r.GetInt64(3), new(), new(), new());
                        byRequest[key] = t;
                        order.Add(key);
                    }
                    var node = (uint)r.GetInt64(6);
                    if (r.IsDBNull(4))            t.legacy.Add((node, Scaled(r, 7), Scaled(r, 8)));
                    else if (r.GetInt64(4) == 0)  t.forward.Add((node, Scaled(r, 7)));
                    else                          t.back.Add((node, Scaled(r, 8)));
                }
            }

            var results = new List<Models.TracerouteResult>();
            foreach (var key in order)
            {
                var t = byRequest[key];
                var result = new Models.TracerouteResult
                {
                    RequestId         = (uint)key.req,
                    SourceNodeId      = key.src,
                    DestinationNodeId = key.dst,
                    ReceivedAt        = DateTimeOffset.FromUnixTimeSeconds(t.ts).LocalDateTime,
                };

                if (t.forward.Count > 0)
                {
                    // Current format. The last row of a leg is its end point (destination, or us),
                    // the rows before it are the relays; every row carries the SNR of the link INTO it.
                    result.RouteForward = t.forward.Take(t.forward.Count - 1).Select(h => h.node).ToList();
                    result.SnrTowards   = t.forward.Select(h => h.snr).ToList();
                    if (t.back.Count > 0)
                    {
                        result.RouteBack = t.back.Take(t.back.Count - 1).Select(h => h.node).ToList();
                        result.SnrBack   = t.back.Select(h => h.snr).ToList();
                    }
                }
                else if (t.legacy.Count > 0)
                {
                    result.RouteBack    = t.legacy.Select(h => h.node).ToList();
                    result.RouteForward = Enumerable.Reverse(result.RouteBack).ToList();
                    result.SnrTowards   = t.legacy.Select(h => h.towards).ToList();
                    result.SnrBack      = t.legacy.Select(h => h.back).ToList();
                }
                else
                {
                    continue;
                }
                results.Add(result);
            }
            return results;
        }
    }

    /// <summary>
    /// SNR statistics of one radio link, <paramref name="fromNode"/> sending and <paramref name="toNode"/>
    /// receiving, across all recorded traceroutes.
    /// Read from rf_link_obs, where every measured link of either leg is filed under the pair it belongs
    /// to. The earlier query took the value from the traceroute rows by position, which paired a way-out
    /// SNR with a way-back hop on every path longer than one relay.
    /// </summary>
    public record SegmentSnrStats(float Min, float Max, float Avg, int Count);

    public SegmentSnrStats? GetSegmentSnrStats(uint fromNode, uint toNode, int days = 30)
    {
        long cutoff = ToUnix(DateTime.UtcNow.AddDays(-days));
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
SELECT MIN(snr), MAX(snr), AVG(snr), COUNT(snr) FROM rf_link_obs
WHERE observer = $to AND neighbor = $from AND source = 'traceroute' AND timestamp >= $cutoff";
            cmd.Parameters.AddWithValue("$from", (long)fromNode);
            cmd.Parameters.AddWithValue("$to",   (long)toNode);
            cmd.Parameters.AddWithValue("$cutoff", cutoff);
            using var r = cmd.ExecuteReader();
            if (!r.Read() || r.IsDBNull(3)) return null;
            int count = r.GetInt32(3);
            if (count == 0) return null;
            return new SegmentSnrStats((float)r.GetDouble(0), (float)r.GetDouble(1), (float)r.GetDouble(2), count);
        }
    }

    // ── Waypoints ─────────────────────────────────────────────────────────────

    public record WaypointEntry(
        uint Id, string Name, string Description,
        double Latitude, double Longitude,
        uint? Expire, uint? LockedTo, uint Icon,
        uint FromNode, DateTime ReceivedAt);

    public void UpsertWaypoint(WaypointEntry wp)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO waypoints (id, name, description, latitude, longitude, expire, locked_to, icon, from_node, received_at)
VALUES ($id, $name, $desc, $lat, $lon, $exp, $lck, $icon, $from, $recv)
ON CONFLICT(id) DO UPDATE SET
    name=$name, description=$desc, latitude=$lat, longitude=$lon,
    expire=$exp, locked_to=$lck, icon=$icon, from_node=$from, received_at=$recv";
            cmd.Parameters.AddWithValue("$id",   (long)wp.Id);
            cmd.Parameters.AddWithValue("$name", wp.Name);
            cmd.Parameters.AddWithValue("$desc", wp.Description ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$lat",  wp.Latitude);
            cmd.Parameters.AddWithValue("$lon",  wp.Longitude);
            cmd.Parameters.AddWithValue("$exp",  wp.Expire.HasValue ? (long)wp.Expire.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$lck",  wp.LockedTo.HasValue ? (long)wp.LockedTo.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$icon", (long)wp.Icon);
            cmd.Parameters.AddWithValue("$from", (long)wp.FromNode);
            cmd.Parameters.AddWithValue("$recv", ToUnix(wp.ReceivedAt));
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteWaypoint(uint waypointId)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "DELETE FROM waypoints WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", (long)waypointId);
            cmd.ExecuteNonQuery();
        }
    }

    public List<WaypointEntry> GetAllWaypoints(bool excludeExpired = true)
    {
        long now = ToUnix(DateTime.UtcNow);
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = excludeExpired
                ? "SELECT id,name,description,latitude,longitude,expire,locked_to,icon,from_node,received_at FROM waypoints WHERE expire IS NULL OR expire=0 OR expire>$now ORDER BY received_at DESC"
                : "SELECT id,name,description,latitude,longitude,expire,locked_to,icon,from_node,received_at FROM waypoints ORDER BY received_at DESC";
            cmd.Parameters.AddWithValue("$now", now);
            var list = new List<WaypointEntry>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new WaypointEntry(
                    Id:          (uint)r.GetInt64(0),
                    Name:        r.GetString(1),
                    Description: r.IsDBNull(2) ? string.Empty : r.GetString(2),
                    Latitude:    r.GetDouble(3),
                    Longitude:   r.GetDouble(4),
                    Expire:      r.IsDBNull(5) ? null : (uint?)r.GetInt64(5),
                    LockedTo:    r.IsDBNull(6) ? null : (uint?)r.GetInt64(6),
                    Icon:        r.IsDBNull(7) ? 0u : (uint)r.GetInt64(7),
                    FromNode:    (uint)r.GetInt64(8),
                    ReceivedAt:  DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(9)).LocalDateTime
                ));
            }
            return list;
        }
    }

    public record SegmentSnrPoint(DateTime Timestamp, float Snr);

    /// <summary>
    /// The SNR of one radio link (fromNode sending, toNode receiving) over the last
    /// <paramref name="days"/> days, one point per traceroute that crossed it. Same source as
    /// <see cref="GetSegmentSnrStats"/>.
    /// </summary>
    public List<SegmentSnrPoint> GetSegmentSnrTimeSeries(uint fromNode, uint toNode, int days = 30)
    {
        long cutoff = ToUnix(DateTime.UtcNow.AddDays(-days));
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
SELECT timestamp, snr FROM rf_link_obs
WHERE observer = $to AND neighbor = $from AND source = 'traceroute' AND timestamp >= $cutoff
ORDER BY timestamp ASC";
            cmd.Parameters.AddWithValue("$from", (long)fromNode);
            cmd.Parameters.AddWithValue("$to",   (long)toNode);
            cmd.Parameters.AddWithValue("$cutoff", cutoff);

            var list = new List<SegmentSnrPoint>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)).LocalDateTime;
                list.Add(new SegmentSnrPoint(dt, (float)r.GetDouble(1)));
            }
            return list;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Only the pool of THIS database. ClearAllPools also closed the pooled handles of every other
        // SQLite file in the process (the message databases), in the middle of whatever they were doing.
        try
        {
            using var con = new SqliteConnection(_connectionString);
            SqliteConnection.ClearPool(con);
        }
        catch { /* nothing to release */ }
    }
}
