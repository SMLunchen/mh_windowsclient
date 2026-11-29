using Meshtastic.Protobufs;

namespace MeshhessenClient.Models;

/// <summary>A ROUTING_APP ACK/NAK the radio reported for one of our packets (<see cref="PacketId"/> = its id).
/// <see cref="FromId"/> tells who answered: the node we addressed (a receipt), or OUR OWN node for the implicit
/// ack the firmware mints as soon as it overhears any relay repeating the packet
/// (<c>ReliableRouter::perhapsGenerateImplicitAckForOwnOverheard</c>; then <see cref="RelayNode"/> holds the
/// relayer's last id byte) and for its own NAKs (MAX_RETRANSMIT when the retries ran out, PKI_FAILED).
/// NO_CHANNEL / PKI_UNKNOWN_PUBKEY come from the node that could not decode the packet.
/// <see cref="AckProofStatus"/> mirrors MeshPacket.ack_proof_status (FW 2.8 authenticated acks):
/// 0 absent, 1 valid, 2 invalid (forged), 3 no key — pre-2.8 firmware always reports 0.</summary>
public sealed record DeliveryUpdate(uint PacketId, uint FromId, Routing.Types.Error Error, int AckProofStatus, uint RelayNode = 0)
{
    public bool IsAck => Error == Routing.Types.Error.None;
}
