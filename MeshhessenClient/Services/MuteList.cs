namespace MeshhessenClient.Services;

/// <summary>
/// Muted conversations: channels by name, direct messages by partner node. A muted conversation raises no
/// toast, no sound and no DM popup; its unread counter keeps counting, and an alert (bell) still comes
/// through. A mute ends by itself at its time, or stays until it is switched off (<see cref="Forever"/>).
/// Channels go by name, not by slot: deleting a channel moves the ones behind it up a slot.
/// </summary>
public sealed class MuteList
{
    /// <summary>"Until switched on again".</summary>
    public const long Forever = 0;

    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<string, long> _channels;
    private readonly Dictionary<uint, long> _dms;

    public MuteList(IDictionary<string, long>? channels = null, IDictionary<uint, long>? dms = null,
        Func<DateTimeOffset>? now = null)
    {
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _channels = new Dictionary<string, long>(channels ?? new Dictionary<string, long>(), StringComparer.Ordinal);
        _dms = new Dictionary<uint, long>(dms ?? new Dictionary<uint, long>());
    }

    /// <summary>The stored form: name or node → unix seconds the mute ends, <see cref="Forever"/> for no end.</summary>
    public Dictionary<string, long> Channels => new(_channels, StringComparer.Ordinal);
    public Dictionary<uint, long> DmPartners => new(_dms);

    private bool Active(long until) => until == Forever || until > _now().ToUnixTimeSeconds();

    private long Until(TimeSpan? duration) =>
        duration is { } d ? _now().Add(d).ToUnixTimeSeconds() : Forever;

    public bool IsChannelMuted(string? name) =>
        !string.IsNullOrEmpty(name) && _channels.TryGetValue(name, out long until) && Active(until);

    public bool IsDmMuted(uint partnerId) => _dms.TryGetValue(partnerId, out long until) && Active(until);

    /// <summary>Mutes for <paramref name="duration"/>, or until switched off when it is null.</summary>
    public void MuteChannel(string name, TimeSpan? duration)
    {
        if (!string.IsNullOrEmpty(name)) _channels[name] = Until(duration);
    }

    public void MuteDm(uint partnerId, TimeSpan? duration) => _dms[partnerId] = Until(duration);

    public bool UnmuteChannel(string? name) => !string.IsNullOrEmpty(name) && _channels.Remove(name);

    public bool UnmuteDm(uint partnerId) => _dms.Remove(partnerId);

    /// <summary>Drops the mutes whose time is over. True when something was dropped (the caller saves).</summary>
    public bool PruneExpired()
    {
        var oldChannels = _channels.Where(kv => !Active(kv.Value)).Select(kv => kv.Key).ToList();
        var oldDms = _dms.Where(kv => !Active(kv.Value)).Select(kv => kv.Key).ToList();
        foreach (var name in oldChannels) _channels.Remove(name);
        foreach (var id in oldDms) _dms.Remove(id);
        return oldChannels.Count + oldDms.Count > 0;
    }

    /// <summary>A node moved to a new number: its mute goes with it.</summary>
    public bool MoveDm(uint oldId, uint newId)
    {
        if (!_dms.Remove(oldId, out long until)) return false;
        _dms[newId] = until;
        return true;
    }

    /// <summary>The duration behind the menu entries: "8h", "week", "forever" (null = no end).</summary>
    public static TimeSpan? DurationOf(string? choice) => choice switch
    {
        "8h" => TimeSpan.FromHours(8),
        "week" => TimeSpan.FromDays(7),
        _ => null,
    };
}
