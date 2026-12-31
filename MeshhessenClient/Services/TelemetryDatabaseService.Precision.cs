namespace MeshhessenClient.Services;

/// <summary>
/// How exactly a node shares its position (precision bits of its position packets), remembered across
/// restarts. The device's node database does not keep that value: its rows come without it, so after a
/// connect the client knew the precision only of nodes whose position packet it had seen in this session,
/// and the map layer "precision circles" stayed empty for minutes or hours.
/// </summary>
public partial class TelemetryDatabaseService
{
    private bool _precisionTableReady;

    private void EnsurePrecisionTable(Microsoft.Data.Sqlite.SqliteConnection con)
    {
        if (_precisionTableReady) return;
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS node_precision (
    node_id INTEGER PRIMARY KEY,
    bits    INTEGER NOT NULL,   -- precision_bits of the newest position packet (1..32)
    updated INTEGER NOT NULL
)";
        cmd.ExecuteNonQuery();
        _precisionTableReady = true;
    }

    /// <summary>Remembers the precision of a node's newest position packet. 0 or less is "not given" and
    /// leaves what is stored alone.</summary>
    public void UpsertPositionPrecision(uint nodeId, int bits, DateTime? nowUtc = null)
    {
        if (bits <= 0) return;
        lock (_lock)
        {
            using var con = Open();
            EnsurePrecisionTable(con);
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO node_precision (node_id, bits, updated) VALUES ($n, $b, $t)
ON CONFLICT(node_id) DO UPDATE SET bits = $b, updated = $t";
            cmd.Parameters.AddWithValue("$n", (long)nodeId);
            cmd.Parameters.AddWithValue("$b", bits);
            cmd.Parameters.AddWithValue("$t", ToUnix(nowUtc ?? DateTime.UtcNow));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>The remembered precision per node, not older than <paramref name="maxAgeDays"/> days (the
    /// same horizon as the remembered positions they belong to).</summary>
    public Dictionary<uint, int> GetPositionPrecisions(int maxAgeDays = 30, DateTime? nowUtc = null)
    {
        var result = new Dictionary<uint, int>();
        lock (_lock)
        {
            using var con = Open();
            EnsurePrecisionTable(con);
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT node_id, bits FROM node_precision WHERE updated >= $since";
            cmd.Parameters.AddWithValue("$since", ToUnix((nowUtc ?? DateTime.UtcNow).AddDays(-maxAgeDays)));
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[(uint)r.GetInt64(0)] = r.GetInt32(1);
        }
        return result;
    }
}
