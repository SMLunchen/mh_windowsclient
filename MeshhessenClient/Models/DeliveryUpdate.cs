using Meshtastic.Protobufs;

namespace MeshhessenClient.Models;

/// <summary>A ROUTING_APP ACK/NAK the radio reported for one of our packets (<see cref="PacketId"/> = its id).
/// <see cref="FromId"/> tells who answered: the node we addressed (a receipt), or OUR OWN node for the implicit
/// ack the firmware mints as soon as it overhears any relay repeating the packet
/// (<c>ReliableRouter::perhapsGenerateImplicitAckForOwnOverheard</c>; then <see cref="RelayNode"/> holds the
/// relayer's last id byte) and for its own NAKs (MAX_RETRANSMIT when the retries ran out, PKI_FAILED).
/// NO_CHANNEL / PKI_UNKNOWN_PUBKEY come from the node that could not decode the packet.
/// <see cref="AckProofStatus"/> mirrors MeshPacket.ack_proof_status (FW 2.8 authenticated acks):
/// 0 absent, 1 valid, 2 invalid (forged), 3 no key — pre-2.8 firmware always reports 0.
/// <see cref="Transport"/> is the ack packet's transport_mechanism: since FW 2.8.3 the implicit ack carries the
/// bearer the overheard copy came in on (LoRa, MQTT, multicast UDP) — only a LoRa copy ends the radio's
/// retries. Older firmware stamps every implicit ack INTERNAL, which says nothing.</summary>
public sealed record DeliveryUpdate(uint PacketId, uint FromId, Routing.Types.Error Error, int AckProofStatus, uint RelayNode = 0,
    MeshPacket.Types.TransportMechanism Transport = MeshPacket.Types.TransportMechanism.TransportInternal)
{
    public bool IsAck => Error == Routing.Types.Error.None;
}

/// <summary>Result of waiting for a packet's routing answer: <see cref="Acked"/> true = acknowledged, false =
/// refused with <see cref="Error"/>, null = nothing came within the timeout.</summary>
public readonly record struct AckOutcome(bool? Acked, Routing.Types.Error Error)
{
    public bool IsAck => Acked == true;
    public bool IsNak => Acked == false;
    public bool TimedOut => Acked is null;
    public override string ToString() => Acked switch { true => "ACK", false => $"NAK {Error}", _ => "no answer" };
}

/// <summary>How a relay's copy of our packet was overheard (from the implicit ack's transport, FW 2.8.3+).</summary>
public enum RelayBearer
{
    /// <summary>Not reported (firmware before 2.8.3, or not an implicit ack).</summary>
    Unknown,
    /// <summary>Heard on LoRa: the radio stops retrying, the packet is on the air path.</summary>
    Lora,
    /// <summary>Heard only via MQTT: delivery is reported, the LoRa retries keep running.</summary>
    Mqtt,
    /// <summary>Heard only via UDP on the local network: same as MQTT for the retries.</summary>
    Udp,
}

public static class RelayBearerExtensions
{
    public static RelayBearer ToRelayBearer(this MeshPacket.Types.TransportMechanism t) => t switch
    {
        MeshPacket.Types.TransportMechanism.TransportLora
            or MeshPacket.Types.TransportMechanism.TransportLoraAlt1
            or MeshPacket.Types.TransportMechanism.TransportLoraAlt2
            or MeshPacket.Types.TransportMechanism.TransportLoraAlt3 => RelayBearer.Lora,
        MeshPacket.Types.TransportMechanism.TransportMqtt => RelayBearer.Mqtt,
        MeshPacket.Types.TransportMechanism.TransportMulticastUdp
            or MeshPacket.Types.TransportMechanism.TransportUnicastUdp => RelayBearer.Udp,
        _ => RelayBearer.Unknown,
    };
}
