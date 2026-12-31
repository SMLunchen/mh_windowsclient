using Meshtastic.Protobufs;

namespace MeshhessenClient.Models;

/// <summary>
/// A Mesh Beacon another node broadcast (port 37, zero hops): an invitation to its mesh. It names a channel
/// to join, with the region and modem preset that mesh uses, and may carry a short text. It is advisory: it
/// is not a message and does not make the sender a contact.
/// </summary>
/// <param name="FromId">Node that sent the beacon.</param>
/// <param name="FromName">Its name when the node is known, else the placeholder name.</param>
/// <param name="Message">Text of the beacon, may be empty.</param>
/// <param name="Channel">The offered channel (name and key), or null for a beacon that only carries a text.
/// The key is a secret of that mesh: never write it to a log.</param>
/// <param name="OfferedRegion">Region of the offering mesh; Unset = not told.</param>
/// <param name="OfferedPreset">Modem preset of the offering mesh, or null when not told.</param>
/// <param name="FrequencySlot">Frequency slot of the offering mesh, or null when not told.</param>
/// <param name="Snr">SNR the beacon was heard with (0 = unknown).</param>
/// <param name="Rssi">RSSI the beacon was heard with (0 = unknown).</param>
/// <param name="HeardAt">When our node heard it (local time).</param>
/// <param name="AlreadyJoined">Our node already has this channel and runs on the offered region and preset.</param>
/// <param name="IsNew">First time in this session this offer was heard from this node (beacons repeat).</param>
public sealed record MeshBeaconOffer(
    uint FromId,
    string FromName,
    string Message,
    ChannelSettings? Channel,
    Region OfferedRegion,
    ModemPreset? OfferedPreset,
    uint? FrequencySlot,
    float Snr,
    int Rssi,
    DateTime HeardAt,
    bool AlreadyJoined,
    bool IsNew)
{
    /// <summary>True when the beacon offers a channel to join (the actionable kind).</summary>
    public bool HasChannelOffer => Channel != null;

    /// <summary>Name of the offered channel, "" for an unnamed one or a beacon without an offer.</summary>
    public string ChannelName => Channel?.Name ?? string.Empty;
}

/// <summary>A Paxcounter report of a node (port 34): devices it counted nearby.</summary>
/// <param name="NodeId">Reporting node.</param>
/// <param name="Wifi">Wi-Fi devices seen.</param>
/// <param name="Ble">Bluetooth devices seen.</param>
/// <param name="UptimeSeconds">Uptime of the reporting node.</param>
/// <param name="HeardAt">When our node heard the report (local time).</param>
/// <param name="IsReply">The report answers a request (request_id set), as opposed to the periodic broadcast.</param>
public sealed record PaxcountReading(uint NodeId, uint Wifi, uint Ble, uint UptimeSeconds, DateTime HeardAt, bool IsReply);
