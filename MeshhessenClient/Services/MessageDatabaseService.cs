using System.IO;
using Microsoft.Data.Sqlite;
using MeshhessenClient.Models;

namespace MeshhessenClient.Services;

/// <summary>
/// SQLite-backed storage for a single messages DB file (one per channel or the shared dm.db).
/// Thread-safe via _lock.
/// </summary>
public class MessageDatabaseService : IDisposable
{
    private readonly string _connectionString;
    private readonly object _lock = new();
    private bool _disposed;

    public MessageDatabaseService(string dbPath)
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

CREATE TABLE IF NOT EXISTS messages (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    timestamp       INTEGER NOT NULL,
    from_name       TEXT    NOT NULL DEFAULT '',
    from_id         INTEGER NOT NULL DEFAULT 0,
    to_id           INTEGER NOT NULL DEFAULT 0,
    packet_id       INTEGER NOT NULL DEFAULT 0,
    message         TEXT    NOT NULL DEFAULT '',
    channel_index   INTEGER NOT NULL DEFAULT 0,
    channel_name    TEXT    NOT NULL DEFAULT '',
    is_encrypted    INTEGER NOT NULL DEFAULT 0,
    is_via_mqtt     INTEGER NOT NULL DEFAULT 0,
    reply_id        INTEGER NOT NULL DEFAULT 0,
    reply_from_name TEXT    NOT NULL DEFAULT '',
    reply_preview   TEXT    NOT NULL DEFAULT '',
    sender_color    TEXT    NOT NULL DEFAULT '',
    sender_note     TEXT    NOT NULL DEFAULT '',
    partner_id      INTEGER NOT NULL DEFAULT 0,
    cipher          BLOB,
    hop_count       INTEGER NOT NULL DEFAULT -1,
    rx_snr          REAL,
    rx_rssi         INTEGER,
    is_pki          INTEGER NOT NULL DEFAULT -1,
    is_signed       INTEGER NOT NULL DEFAULT 0,
    is_automated    INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS idx_msg_timestamp ON messages(timestamp);
CREATE INDEX IF NOT EXISTS idx_msg_partner   ON messages(partner_id, timestamp);
CREATE INDEX IF NOT EXISTS idx_msg_packet    ON messages(packet_id);
";
        cmd.ExecuteNonQuery();

        // Migrate older DBs (ADD COLUMN has no IF NOT EXISTS — a duplicate throws and is ignored):
        // cipher = PKI ciphertext (1.7.x); hop_count / rx_snr / rx_rssi = the bubble's "↪ N" and
        // SNR/RSSI, which were lost on every reload from the DB (they only existed live).
        // is_pki = how a DM was encrypted (1 PKI, 0 channel key, -1 unknown) for the bubble's lock glyph.
        // is_signed = the radio verified the packet's XEdDSA signature (FW 2.8) for the 🔏 glyph.
        // is_automated = the sender marked the packet as written by a bot or script, for the 🤖 glyph.
        foreach (var column in new[] { "cipher BLOB", "hop_count INTEGER NOT NULL DEFAULT -1", "rx_snr REAL", "rx_rssi INTEGER",
                                       "is_pki INTEGER NOT NULL DEFAULT -1", "is_signed INTEGER NOT NULL DEFAULT 0",
                                       "is_automated INTEGER NOT NULL DEFAULT 0" })
        {
            try
            {
                using var mig = con.CreateCommand();
                mig.CommandText = $"ALTER TABLE messages ADD COLUMN {column}";
                mig.ExecuteNonQuery();
            }
            catch { /* column already exists */ }
        }
    }

    private SqliteConnection Open()
    {
        var con = new SqliteConnection(_connectionString);
        con.Open();
        return con;
    }

    // ── Write ─────────────────────────────────────────────────────────────────

    public void Insert(MessageItem msg, int channelIndex, string channelName, uint partnerId = 0)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
INSERT INTO messages
    (timestamp, from_name, from_id, to_id, packet_id, message,
     channel_index, channel_name, is_encrypted, is_via_mqtt,
     reply_id, reply_from_name, reply_preview, sender_color, sender_note, partner_id, cipher,
     hop_count, rx_snr, rx_rssi, is_pki, is_signed, is_automated)
VALUES
    ($ts, $fn, $fi, $ti, $pi, $msg,
     $ci, $cn, $enc, $mqtt,
     $rid, $rfn, $rp, $sc, $sn, $pid, $cipher,
     $hops, $snr, $rssi, $pki, $signed, $auto)";

            // The message's own time (rx_time of the packet / send time), not the insert moment: a backlog
            // delivered after connecting keeps its real times in the history as well.
            cmd.Parameters.AddWithValue("$ts",   new DateTimeOffset(msg.SortTime).ToUnixTimeSeconds());
            cmd.Parameters.AddWithValue("$fn",   msg.From ?? string.Empty);
            cmd.Parameters.AddWithValue("$fi",   (long)msg.FromId);
            cmd.Parameters.AddWithValue("$ti",   (long)msg.ToId);
            cmd.Parameters.AddWithValue("$pi",   (long)msg.Id);
            cmd.Parameters.AddWithValue("$msg",  msg.Message ?? string.Empty);
            cmd.Parameters.AddWithValue("$ci",   channelIndex);
            cmd.Parameters.AddWithValue("$cn",   channelName ?? string.Empty);
            cmd.Parameters.AddWithValue("$enc",  msg.IsEncrypted ? 1 : 0);
            cmd.Parameters.AddWithValue("$mqtt", msg.IsViaMqtt ? 1 : 0);
            cmd.Parameters.AddWithValue("$rid",  (long)msg.ReplyId);
            cmd.Parameters.AddWithValue("$rfn",  msg.ReplyFromName ?? string.Empty);
            cmd.Parameters.AddWithValue("$rp",   msg.ReplyPreview ?? string.Empty);
            cmd.Parameters.AddWithValue("$sc",   msg.SenderColorHex ?? string.Empty);
            cmd.Parameters.AddWithValue("$sn",   msg.SenderNote ?? string.Empty);
            cmd.Parameters.AddWithValue("$pid",  (long)partnerId);
            cmd.Parameters.AddWithValue("$cipher", (object?)msg.PkiCipher ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hops", msg.HopCount);
            cmd.Parameters.AddWithValue("$snr",  msg.RxSnr.HasValue  ? (double)msg.RxSnr.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$rssi", msg.RxRssi.HasValue ? msg.RxRssi.Value         : DBNull.Value);
            cmd.Parameters.AddWithValue("$pki",  msg.IsPki);
            cmd.Parameters.AddWithValue("$signed", msg.IsSigned ? 1 : 0);
            cmd.Parameters.AddWithValue("$auto", msg.IsAutomated ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Replace a stored message's text (and clear its encrypted flag) by
    /// packet id — used when a PKI DM is decrypted retroactively.</summary>
    /// <summary>True when a message of this sender with this packet id is already filed.</summary>
    public bool Contains(uint fromId, uint packetId)
    {
        if (packetId == 0) return false;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM messages WHERE packet_id = $pi AND from_id = $fi LIMIT 1";
            cmd.Parameters.AddWithValue("$pi", (long)packetId);
            cmd.Parameters.AddWithValue("$fi", (long)fromId);
            return cmd.ExecuteScalar() != null;
        }
    }

    public void UpdateMessageText(uint packetId, string message)
    {
        if (packetId == 0) return;
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "UPDATE messages SET message = $msg, is_encrypted = 0, cipher = NULL WHERE packet_id = $pi";
            cmd.Parameters.AddWithValue("$msg", message ?? string.Empty);
            cmd.Parameters.AddWithValue("$pi", (long)packetId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>A node moved to a new number (FW 2.8: number = crc32(public key)): re-file its messages —
    /// sender, recipient and DM partner — so the conversation follows the node. Returns the rows changed.</summary>
    public int RemapNode(uint oldId, uint newId)
    {
        if (oldId == 0 || newId == 0 || oldId == newId) return 0;
        lock (_lock)
        {
            using var con = Open();
            using var tx = con.BeginTransaction();
            int changed = 0;
            foreach (var column in new[] { "from_id", "to_id", "partner_id" })
            {
                using var cmd = con.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"UPDATE messages SET {column} = $new WHERE {column} = $old";
                cmd.Parameters.AddWithValue("$old", (long)oldId);
                cmd.Parameters.AddWithValue("$new", (long)newId);
                changed += cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return changed;
        }
    }

    // ── Read ──────────────────────────────────────────────────────────────────

    public List<MessageDbEntry> LoadSince(long sinceUnixSeconds, uint? partnerId = null)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            if (partnerId.HasValue)
            {
                cmd.CommandText = "SELECT * FROM messages WHERE timestamp >= $ts AND partner_id = $pid ORDER BY timestamp ASC, id ASC";
                cmd.Parameters.AddWithValue("$pid", (long)partnerId.Value);
            }
            else
            {
                cmd.CommandText = "SELECT * FROM messages WHERE timestamp >= $ts ORDER BY timestamp ASC, id ASC";
            }
            cmd.Parameters.AddWithValue("$ts", sinceUnixSeconds);
            return ReadAll(cmd);
        }
    }

    /// <summary>
    /// The newest <paramref name="count"/> rows before a point in time, oldest first. The second the page
    /// ends in always comes complete, so the page can be longer than asked for: the next page starts with
    /// "older than the oldest second of this one", and a second cut in half lost its other rows for good.
    /// Reconnect backlogs put a dozen rows into one second.
    /// </summary>
    public List<MessageDbEntry> LoadBefore(long beforeUnixSeconds, int count, uint? partnerId = null)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            if (partnerId.HasValue)
            {
                cmd.CommandText = @"
SELECT * FROM messages
WHERE timestamp < $ts AND partner_id = $pid
  AND timestamp >= IFNULL((SELECT MIN(timestamp) FROM (
        SELECT timestamp FROM messages WHERE timestamp < $ts AND partner_id = $pid
        ORDER BY timestamp DESC LIMIT $lim)), 0)
ORDER BY timestamp ASC, id ASC";
                cmd.Parameters.AddWithValue("$pid", (long)partnerId.Value);
            }
            else
            {
                cmd.CommandText = @"
SELECT * FROM messages
WHERE timestamp < $ts
  AND timestamp >= IFNULL((SELECT MIN(timestamp) FROM (
        SELECT timestamp FROM messages WHERE timestamp < $ts
        ORDER BY timestamp DESC LIMIT $lim)), 0)
ORDER BY timestamp ASC, id ASC";
            }
            cmd.Parameters.AddWithValue("$ts",  beforeUnixSeconds);
            cmd.Parameters.AddWithValue("$lim", count);
            return ReadAll(cmd);
        }
    }

    /// <summary>Newest <paramref name="count"/> rows regardless of age, oldest first.</summary>
    public List<MessageDbEntry> LoadNewest(int count) => LoadBefore(long.MaxValue, count);

    /// <summary>Newest <paramref name="perPartner"/> rows of every conversation (partner_id ≠ 0), oldest first —
    /// the sidebar lists every conversation from this, however old its last message is. As in
    /// <see cref="LoadBefore"/> the last second comes complete (RANK counts rows of one second as one place).</summary>
    public List<MessageDbEntry> LoadNewestPerPartner(int perPartner)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
SELECT * FROM (
    SELECT *, RANK() OVER (PARTITION BY partner_id ORDER BY timestamp DESC) AS rn
    FROM messages WHERE partner_id <> 0
) WHERE rn <= $n ORDER BY timestamp ASC, id ASC";
            cmd.Parameters.AddWithValue("$n", perPartner);
            return ReadAll(cmd);
        }
    }

    /// <summary>Every row from <paramref name="fromUnixSeconds"/> (inclusive) up to, but not including,
    /// <paramref name="beforeUnixSeconds"/>, oldest first: the gapless stretch between a search hit and what
    /// is already on screen.</summary>
    public List<MessageDbEntry> LoadRange(long fromUnixSeconds, long beforeUnixSeconds, uint? partnerId = null)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT * FROM messages WHERE timestamp >= $from AND timestamp < $before"
                + (partnerId.HasValue ? " AND partner_id = $pid" : "")
                + " ORDER BY timestamp ASC, id ASC";
            cmd.Parameters.AddWithValue("$from", fromUnixSeconds);
            cmd.Parameters.AddWithValue("$before", beforeUnixSeconds);
            if (partnerId.HasValue) cmd.Parameters.AddWithValue("$pid", (long)partnerId.Value);
            return ReadAll(cmd);
        }
    }

    // ── Search ────────────────────────────────────────────────────────────────

    /// <summary>The LIKE pattern for "contains <paramref name="needle"/>", with the wildcards of LIKE
    /// (% and _) and the escape character itself taken literally. Lower case: the query lowers the column
    /// with <c>mh_lower</c>, because SQLite's own LIKE only folds the case of ASCII letters.</summary>
    public static string LikePattern(string needle) =>
        "%" + needle.ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <summary>
    /// The newest <paramref name="limit"/> messages whose text or sender name contains
    /// <paramref name="needle"/>, newest first, whatever the case. Runs inside SQLite: nothing but the hits
    /// is read into memory. Messages that are still encrypted hold no text and are left out.
    /// </summary>
    public List<MessageDbEntry> Search(string needle, int limit)
    {
        if (string.IsNullOrWhiteSpace(needle) || limit <= 0) return new();
        lock (_lock)
        {
            using var con = Open();
            con.CreateFunction("mh_lower", (string? text) => text?.ToLowerInvariant());
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
SELECT * FROM messages
WHERE is_encrypted = 0
  AND (mh_lower(message) LIKE $p ESCAPE '\' OR mh_lower(from_name) LIKE $p ESCAPE '\')
ORDER BY timestamp DESC, id DESC
LIMIT $lim";
            cmd.Parameters.AddWithValue("$p", LikePattern(needle.Trim()));
            cmd.Parameters.AddWithValue("$lim", limit);
            return ReadAll(cmd);
        }
    }

    // ── Clear ─────────────────────────────────────────────────────────────────

    /// <summary>Deletes all messages (of one DM partner, if given). Returns the rows deleted.</summary>
    public int ClearAll(uint? partnerId = null)
    {
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            if (partnerId.HasValue)
            {
                cmd.CommandText = "DELETE FROM messages WHERE partner_id = $pid";
                cmd.Parameters.AddWithValue("$pid", (long)partnerId.Value);
            }
            else
            {
                cmd.CommandText = "DELETE FROM messages";
            }
            return cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Deletes messages older than N days. Returns the rows deleted.</summary>
    public int ClearOlderThan(int days, uint? partnerId = null)
    {
        if (days <= 0) return 0;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds();
        lock (_lock)
        {
            using var con = Open();
            using var cmd = con.CreateCommand();
            if (partnerId.HasValue)
            {
                cmd.CommandText = "DELETE FROM messages WHERE timestamp < $ts AND partner_id = $pid";
                cmd.Parameters.AddWithValue("$pid", (long)partnerId.Value);
            }
            else
            {
                cmd.CommandText = "DELETE FROM messages WHERE timestamp < $ts";
            }
            cmd.Parameters.AddWithValue("$ts", cutoff);
            return cmd.ExecuteNonQuery();
        }
    }

    // ── Internal ──────────────────────────────────────────────────────────────

    private static List<MessageDbEntry> ReadAll(SqliteCommand cmd)
    {
        var list = new List<MessageDbEntry>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new MessageDbEntry(
                Id:             r.GetInt64(r.GetOrdinal("id")),
                Timestamp:      r.GetInt64(r.GetOrdinal("timestamp")),
                FromName:       r.GetString(r.GetOrdinal("from_name")),
                FromId:         (uint)r.GetInt64(r.GetOrdinal("from_id")),
                ToId:           (uint)r.GetInt64(r.GetOrdinal("to_id")),
                PacketId:       (uint)r.GetInt64(r.GetOrdinal("packet_id")),
                Message:        r.GetString(r.GetOrdinal("message")),
                ChannelIndex:   r.GetInt32(r.GetOrdinal("channel_index")),
                ChannelName:    r.GetString(r.GetOrdinal("channel_name")),
                IsEncrypted:    r.GetInt64(r.GetOrdinal("is_encrypted")) != 0,
                IsViaMqtt:      r.GetInt64(r.GetOrdinal("is_via_mqtt")) != 0,
                ReplyId:        (uint)r.GetInt64(r.GetOrdinal("reply_id")),
                ReplyFromName:  r.GetString(r.GetOrdinal("reply_from_name")),
                ReplyPreview:   r.GetString(r.GetOrdinal("reply_preview")),
                SenderColorHex: r.GetString(r.GetOrdinal("sender_color")),
                SenderNote:     r.GetString(r.GetOrdinal("sender_note")),
                PartnerId:      (uint)r.GetInt64(r.GetOrdinal("partner_id")),
                Cipher:         r.IsDBNull(r.GetOrdinal("cipher")) ? null : (byte[])r.GetValue(r.GetOrdinal("cipher")),
                HopCount:       r.IsDBNull(r.GetOrdinal("hop_count")) ? -1 : (int)r.GetInt64(r.GetOrdinal("hop_count")),
                RxSnr:          r.IsDBNull(r.GetOrdinal("rx_snr"))  ? null : (float)r.GetDouble(r.GetOrdinal("rx_snr")),
                RxRssi:         r.IsDBNull(r.GetOrdinal("rx_rssi")) ? null : (int)r.GetInt64(r.GetOrdinal("rx_rssi")),
                IsPki:          r.IsDBNull(r.GetOrdinal("is_pki"))  ? -1   : (int)r.GetInt64(r.GetOrdinal("is_pki")),
                IsSigned:       !r.IsDBNull(r.GetOrdinal("is_signed")) && r.GetInt64(r.GetOrdinal("is_signed")) != 0,
                IsAutomated:    !r.IsDBNull(r.GetOrdinal("is_automated")) && r.GetInt64(r.GetOrdinal("is_automated")) != 0
            ));
        }
        return list;
    }

    public void Dispose() => _disposed = true;
}
