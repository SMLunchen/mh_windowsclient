using System.IO;
using MeshhessenClient.Models;

namespace MeshhessenClient.Services;

/// <summary>
/// High-level manager that owns all message DB files.
/// Channel messages  → messages/channel_{index}_{safename}.db  (one per channel)
/// Direct messages   → messages/dm.db  (shared, keyed by partner_id)
/// </summary>
public class MessageDbManager : IDisposable
{
    private readonly string _baseDir;
    private readonly Dictionary<string, MessageDatabaseService> _channelDbs = new();
    private MessageDatabaseService? _dmDb;
    private readonly object _lock = new();

    public MessageDbManager(string baseDir)
    {
        _baseDir = baseDir;
        Directory.CreateDirectory(baseDir);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string SafeName(string name) =>
        string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));

    private string ChannelKey(int index, string name) => $"{index}_{SafeName(name)}";

    public string ChannelDbPath(int index, string name) =>
        Path.Combine(_baseDir, $"channel_{ChannelKey(index, name)}.db");

    // ── DB access ─────────────────────────────────────────────────────────────

    private MessageDatabaseService GetOrCreateChannelDb(int index, string name)
    {
        var key = ChannelKey(index, name);
        lock (_lock)
        {
            if (!_channelDbs.TryGetValue(key, out var svc))
            {
                svc = new MessageDatabaseService(ChannelDbPath(index, name));
                _channelDbs[key] = svc;
            }
            return svc;
        }
    }

    /// <summary>The cached service for an existing channel_*.db file.</summary>
    private MessageDatabaseService ChannelDbForFile(string path)
    {
        var key = Path.GetFileNameWithoutExtension(path)["channel_".Length..];
        lock (_lock)
        {
            if (!_channelDbs.TryGetValue(key, out var svc))
            {
                svc = new MessageDatabaseService(path);
                _channelDbs[key] = svc;
            }
            return svc;
        }
    }

    /// <summary>
    /// Every database file that holds messages of one channel index. A channel has more than one: the
    /// file is named after index AND name at the time a message is stored, so a message that arrived
    /// before the channel list was loaded sits in "channel_1_Kanal_1.db" and the rest in
    /// "channel_1_Mesh_Hessen.db"; a renamed channel leaves its old file behind too. The view shows them
    /// all together (it loads every channel_*.db and sorts by index), so everything that acts on "the
    /// channel" has to cover all of them. Clearing only the file with the current name left the others,
    /// and their messages were back after the next start.
    /// </summary>
    private List<MessageDatabaseService> ChannelDbsForIndex(int index)
    {
        string prefix = $"channel_{index}_";
        return Directory.EnumerateFiles(_baseDir, prefix + "*.db")
            .Where(p => Path.GetFileName(p).StartsWith(prefix, StringComparison.Ordinal))
            .Select(ChannelDbForFile)
            .ToList();
    }

    private MessageDatabaseService GetOrCreateDmDb()
    {
        lock (_lock)
        {
            if (_dmDb == null)
                _dmDb = new MessageDatabaseService(Path.Combine(_baseDir, "dm.db"));
            return _dmDb;
        }
    }

    // ── Write ─────────────────────────────────────────────────────────────────

    public void InsertChannelMessage(int channelIndex, string channelName, MessageItem msg)
    {
        try { GetOrCreateChannelDb(channelIndex, channelName).Insert(msg, channelIndex, channelName); }
        catch (Exception ex) { Logger.Error($"[MsgDB] InsertChannel: {ex.Message}"); }
    }

    public void InsertDmMessage(uint partnerId, MessageItem msg)
    {
        // Persist the channel index/hash (for an encrypted DM this is the channel
        // hash) so a restored DM can be channel-decrypted without brute-forcing.
        try { GetOrCreateDmDb().Insert(msg, channelIndex: (int)msg.ChannelIndex, channelName: string.Empty, partnerId: partnerId); }
        catch (Exception ex) { Logger.Error($"[MsgDB] InsertDM: {ex.Message}"); }
    }

    /// <summary>True when the channel's history already holds this sender's packet (Store &amp; Forward dedupe).</summary>
    public bool ContainsChannelMessage(int channelIndex, string channelName, uint fromId, uint packetId)
    {
        try { return GetOrCreateChannelDb(channelIndex, channelName).Contains(fromId, packetId); }
        catch (Exception ex) { Logger.Error($"[MsgDB] ContainsChannel: {ex.Message}"); return false; }
    }

    /// <summary>True when the DM history already holds this sender's packet (Store &amp; Forward dedupe).</summary>
    public bool ContainsDmMessage(uint fromId, uint packetId)
    {
        try { return GetOrCreateDmDb().Contains(fromId, packetId); }
        catch (Exception ex) { Logger.Error($"[MsgDB] ContainsDM: {ex.Message}"); return false; }
    }

    /// <summary>Correct a stored DM's text after retroactive PKI decryption.</summary>
    public void UpdateDmMessage(uint packetId, string text)
    {
        try { GetOrCreateDmDb().UpdateMessageText(packetId, text); }
        catch (Exception ex) { Logger.Error($"[MsgDB] UpdateDM: {ex.Message}"); }
    }

    /// <summary>A node moved to a new number: re-file its messages in every channel DB and in dm.db, so chat
    /// history and the DM conversation follow the node. Returns the rows changed.</summary>
    public int RemapNode(uint oldId, uint newId)
    {
        int changed = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(_baseDir, "channel_*.db"))
            {
                var key = Path.GetFileNameWithoutExtension(path)["channel_".Length..];
                MessageDatabaseService svc;
                lock (_lock)
                {
                    if (!_channelDbs.TryGetValue(key, out svc!))
                    {
                        svc = new MessageDatabaseService(path);
                        _channelDbs[key] = svc;
                    }
                }
                changed += svc.RemapNode(oldId, newId);
            }
            if (File.Exists(Path.Combine(_baseDir, "dm.db")))
                changed += GetOrCreateDmDb().RemapNode(oldId, newId);
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] RemapNode: {ex.Message}"); }
        return changed;
    }

    // ── Read ──────────────────────────────────────────────────────────────────

    /// <summary>Load last-24h messages from all channel_*.db files in the base directory.</summary>
    public List<MessageDbEntry> LoadAllChannelMessagesSince(long sinceUnixSeconds)
    {
        var result = new List<MessageDbEntry>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(_baseDir, "channel_*.db"))
            {
                // Open or re-use the cached service for this file
                var key = Path.GetFileNameWithoutExtension(path)["channel_".Length..];
                MessageDatabaseService svc;
                lock (_lock)
                {
                    if (!_channelDbs.TryGetValue(key, out svc!))
                    {
                        svc = new MessageDatabaseService(path);
                        _channelDbs[key] = svc;
                    }
                }
                result.AddRange(svc.LoadSince(sinceUnixSeconds));
            }
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] LoadAllChannels: {ex.Message}"); }
        return result;
    }

    /// <summary>The newest <paramref name="count"/> messages of a channel before a point in time, from
    /// every file of that channel index (see <see cref="ChannelDbsForIndex"/>). The name is not needed
    /// any more; it stays in the signature for the callers.</summary>
    public List<MessageDbEntry> LoadChannelMessagesBefore(int channelIndex, string channelName,
        long beforeUnixSeconds, int count)
    {
        try
        {
            // Only existing files are read (no empty DB is created just for a read)
            return MessageHistory.NewestCompleteSeconds(
                ChannelDbsForIndex(channelIndex).SelectMany(db => db.LoadBefore(beforeUnixSeconds, count)), count);
        }
        catch (Exception ex)
        {
            Logger.Error($"[MsgDB] LoadChannelBefore: {ex.Message}");
            return new();
        }
    }

    /// <summary>
    /// Newest <paramref name="count"/> messages of every channel, regardless of age: the floor a channel
    /// starts with so a quiet channel is not empty (and the lazy loader has something to scroll from).
    /// Per channel INDEX, not per file. A channel usually has two files (see <see cref="ChannelDbsForIndex"/>),
    /// and the newest messages of each file are not the newest of the channel: the old ones out of
    /// "channel_0_Kanal_0.db" sat weeks before the rest, the history in between was never paged in
    /// (the pager continues below the oldest message on screen), and what came instead was the very
    /// beginning of the history.
    /// </summary>
    public List<MessageDbEntry> LoadAllChannelMessagesNewest(int count)
    {
        var result = new List<MessageDbEntry>();
        try
        {
            foreach (var files in Directory.EnumerateFiles(_baseDir, "channel_*.db")
                         .GroupBy(p => ChannelIndexOfFile(p)).Where(g => g.Key >= 0))
                result.AddRange(MessageHistory.NewestCompleteSeconds(
                    files.SelectMany(p => ChannelDbForFile(p).LoadNewest(count)), count));
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] LoadAllChannelsNewest: {ex.Message}"); }
        return result;
    }

    /// <summary>The channel index out of "channel_{index}_{name}.db", or -1 for a file that is not named so.</summary>
    public static int ChannelIndexOfFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (!name.StartsWith("channel_", StringComparison.Ordinal)) return -1;
        var rest = name["channel_".Length..];
        int cut = rest.IndexOf('_');
        return cut > 0 && int.TryParse(rest[..cut], System.Globalization.NumberStyles.None,
                                       System.Globalization.CultureInfo.InvariantCulture, out var index) ? index : -1;
    }

    public List<MessageDbEntry> LoadDmMessagesSince(long sinceUnixSeconds)
    {
        try   { return GetOrCreateDmDb().LoadSince(sinceUnixSeconds); }
        catch (Exception ex) { Logger.Error($"[MsgDB] LoadDmSince: {ex.Message}"); return new(); }
    }

    /// <summary>Newest <paramref name="perPartner"/> messages of EVERY conversation — one query for the whole
    /// sidebar, so a conversation keeps its entry however old its last message is.</summary>
    public List<MessageDbEntry> LoadDmNewestPerPartner(int perPartner)
    {
        try   { return GetOrCreateDmDb().LoadNewestPerPartner(perPartner); }
        catch (Exception ex) { Logger.Error($"[MsgDB] LoadDmNewestPerPartner: {ex.Message}"); return new(); }
    }

    public List<MessageDbEntry> LoadDmConversationBefore(uint partnerId,
        long beforeUnixSeconds, int count)
    {
        try   { return GetOrCreateDmDb().LoadBefore(beforeUnixSeconds, count, partnerId); }
        catch (Exception ex) { Logger.Error($"[MsgDB] LoadDmBefore: {ex.Message}"); return new(); }
    }

    /// <summary>The messages of a channel from a point in time up to (not including) another, from every
    /// file of that channel index, oldest first.</summary>
    public List<MessageDbEntry> LoadChannelMessagesRange(int channelIndex, long fromUnixSeconds, long beforeUnixSeconds)
    {
        try
        {
            return MessageHistory.InTimeOrder(
                ChannelDbsForIndex(channelIndex).SelectMany(db => db.LoadRange(fromUnixSeconds, beforeUnixSeconds)).ToList());
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] LoadChannelRange: {ex.Message}"); return new(); }
    }

    public List<MessageDbEntry> LoadDmConversationRange(uint partnerId, long fromUnixSeconds, long beforeUnixSeconds)
    {
        try   { return GetOrCreateDmDb().LoadRange(fromUnixSeconds, beforeUnixSeconds, partnerId); }
        catch (Exception ex) { Logger.Error($"[MsgDB] LoadDmRange: {ex.Message}"); return new(); }
    }

    // ── Search ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Searches the stored messages of every channel and every direct conversation for
    /// <paramref name="needle"/> (text and sender name, any case), newest first, at most
    /// <paramref name="limit"/> hits. Each database answers with its own newest hits, so no history is
    /// read into memory. Meant to be called off the UI thread.
    /// </summary>
    public List<MessageDbEntry> Search(string needle, int limit = 200)
    {
        var hits = new List<MessageDbEntry>();
        if (string.IsNullOrWhiteSpace(needle)) return hits;
        try
        {
            foreach (var path in Directory.EnumerateFiles(_baseDir, "channel_*.db"))
            {
                if (ChannelIndexOfFile(path) < 0) continue;
                hits.AddRange(ChannelDbForFile(path).Search(needle, limit).Where(e => e.PartnerId == 0));
            }
            if (File.Exists(Path.Combine(_baseDir, "dm.db")))
                hits.AddRange(GetOrCreateDmDb().Search(needle, limit).Where(e => e.PartnerId != 0));
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] Search: {ex.Message}"); }
        return hits.OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id).Take(limit).ToList();
    }

    // ── Clear ─────────────────────────────────────────────────────────────────

    /// <summary>Clear the stored messages of one channel (optionally only those older than N days), in
    /// every file of that channel index. Returns the number of messages deleted.</summary>
    public int ClearChannelDb(int channelIndex, string channelName, int olderThanDays = 0)
    {
        int deleted = 0;
        try
        {
            foreach (var svc in ChannelDbsForIndex(channelIndex))
                deleted += olderThanDays > 0 ? svc.ClearOlderThan(olderThanDays) : svc.ClearAll();
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] ClearChannel: {ex.Message}"); }
        return deleted;
    }

    /// <summary>Clear all channel DBs in the base directory. Returns the number of messages deleted.</summary>
    public int ClearAllChannelDbs(int olderThanDays = 0)
    {
        int deleted = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(_baseDir, "channel_*.db"))
            {
                var svc = ChannelDbForFile(path);
                deleted += olderThanDays > 0 ? svc.ClearOlderThan(olderThanDays) : svc.ClearAll();
            }
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] ClearAllChannels: {ex.Message}"); }
        return deleted;
    }

    public void ClearDmConversation(uint partnerId)
    {
        try   { GetOrCreateDmDb().ClearAll(partnerId); }
        catch (Exception ex) { Logger.Error($"[MsgDB] ClearDm: {ex.Message}"); }
    }

    /// <summary>Deletes every stored direct message. Returns the number deleted.</summary>
    public int ClearAllDms()
    {
        try   { return GetOrCreateDmDb().ClearAll(); }
        catch (Exception ex) { Logger.Error($"[MsgDB] ClearAllDms: {ex.Message}"); return 0; }
    }

    /// <summary>Apply retention policy: delete all messages older than N days (0 = skip).</summary>
    public void ApplyRetention(int days)
    {
        if (days <= 0) return;
        try
        {
            foreach (var path in Directory.EnumerateFiles(_baseDir, "channel_*.db"))
            {
                var key = Path.GetFileNameWithoutExtension(path)["channel_".Length..];
                MessageDatabaseService svc;
                lock (_lock)
                {
                    if (!_channelDbs.TryGetValue(key, out svc!))
                    {
                        svc = new MessageDatabaseService(path);
                        _channelDbs[key] = svc;
                    }
                }
                svc.ClearOlderThan(days);
            }
            if (File.Exists(Path.Combine(_baseDir, "dm.db")))
                GetOrCreateDmDb().ClearOlderThan(days);
        }
        catch (Exception ex) { Logger.Error($"[MsgDB] ApplyRetention: {ex.Message}"); }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var svc in _channelDbs.Values) svc.Dispose();
            _channelDbs.Clear();
            _dmDb?.Dispose();
            _dmDb = null;
        }
    }
}
