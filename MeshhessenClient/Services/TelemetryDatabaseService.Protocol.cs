namespace MeshhessenClient.Services;

// Small lookups the protocol service needs: one stored waypoint (lock rules) and named values in the
// meta table (when a Store & Forward server was last asked for its history).
public partial class TelemetryDatabaseService
{
    /// <summary>The stored waypoint with this id, expired or not, or null.</summary>
    public WaypointEntry? GetWaypoint(uint waypointId)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT id,name,description,latitude,longitude,expire,locked_to,icon,from_node,received_at " +
                              "FROM waypoints WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", (long)waypointId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new WaypointEntry(
                Id:          (uint)r.GetInt64(0),
                Name:        r.GetString(1),
                Description: r.IsDBNull(2) ? string.Empty : r.GetString(2),
                Latitude:    r.GetDouble(3),
                Longitude:   r.GetDouble(4),
                Expire:      r.IsDBNull(5) ? null : (uint?)r.GetInt64(5),
                LockedTo:    r.IsDBNull(6) ? null : (uint?)r.GetInt64(6),
                Icon:        r.IsDBNull(7) ? 0u : (uint)r.GetInt64(7),
                FromNode:    (uint)r.GetInt64(8),
                ReceivedAt:  DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(9)).LocalDateTime);
        }
    }

    /// <summary>A named value of the meta table, or null when it was never written.</summary>
    public string? GetMetaValue(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT value FROM meta WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetMetaValue(string key, string value)
    {
        if (string.IsNullOrEmpty(key)) return;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO meta (key, value) VALUES ($k, $v)";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value ?? string.Empty);
            cmd.ExecuteNonQuery();
        }
    }
}
