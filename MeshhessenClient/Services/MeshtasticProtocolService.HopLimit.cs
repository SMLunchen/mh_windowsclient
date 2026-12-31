using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// Hop limit of what this client sends. It used to be a fixed 7 (waypoints 3, the automatic user-info
/// request none at all): the "hop limit" the user set on the node only applied to what the node sent by
/// itself. Now every packet the client originates carries the node's own LoRa hop limit, as in the Android
/// app (CommandSenderImpl.computeHopLimit).
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>HOP_RELIABLE (firmware MeshTypes.h): what a fresh node is configured with, and what the Android
    /// app uses for a configuration that says 0.</summary>
    public const uint FirmwareDefaultHopLimit = 3;

    /// <summary>HOP_MAX (firmware MeshTypes.h): the header has three bits for it.</summary>
    public const uint MaxHopLimit = 7;

    /// <summary>Hop limit for a packet of ours under this LoRa configuration: its hop_limit, 3 when that is
    /// 0, never more than 7. Without a configuration (not received yet) the old fixed 7 stays, so a request
    /// sent in the first moments of a connection is not cut short.</summary>
    public static uint HopLimitFor(LoRaConfig? lora) =>
        lora == null ? MaxHopLimit
        : lora.HopLimit == 0 ? FirmwareDefaultHopLimit
        : Math.Min(lora.HopLimit, MaxHopLimit);

    /// <summary>Hop limit for the next packet this client sends (see <see cref="HopLimitFor"/>).</summary>
    public uint OutgoingHopLimit()
    {
        LoRaConfig? lora;
        lock (_dataLock) { lora = _currentLoRaConfig; }
        return HopLimitFor(lora);
    }
}
