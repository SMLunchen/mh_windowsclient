using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Tests;

/// <summary>
/// Delivery ticks read routing ACK/NAKs the way the Android app does: only the addressed node's ack is a
/// receipt (✓✓ green, final); the implicit ack the firmware mints from OUR node once a relay repeated the
/// packet (relay_node = the relayer) is "relayed" (✓✓ grey); MAX_RETRANSMIT after a relay ack says nothing
/// new (the retries only keep running when the relay was heard off LoRa, e.g. via MQTT) and is ignored;
/// an update for a packet id superseded by a resend is ignored too. Regression for "✓✓ turned red later".
/// </summary>
public class DeliveryStateTests
{
    private const uint Me = 0x11, Dest = 0x42, Other = 0x99;

    private static DeliveryUpdate Ack(uint from, uint id = 1000, int proof = 0, uint relay = 0) =>
        new(id, from, Routing.Types.Error.None, proof, relay);

    private static DeliveryUpdate Nak(uint from, Routing.Types.Error err, uint id = 1000) =>
        new(id, from, err, 0);

    private static MessageItem Dm() =>
        new() { IsOwnMessage = true, Id = 1000, FromId = Me, ToId = Dest, Status = SendState.Sent };

    [Fact]
    public void Relay_ack_relays_receipt_delivers_and_nothing_flips_a_receipt_back()
    {
        var m = Dm();

        Assert.True(m.ApplyDelivery(Ack(Me, relay: 0x7A)));          // implicit ack: from our own node
        Assert.Equal(SendState.Relayed, m.Status);
        Assert.Equal("✓✓", m.StatusGlyph);
        Assert.Equal("#9E9E9E", m.StatusColorHex);                   // muted, not green
        Assert.Contains("7a", m.StatusTooltip);                      // relayer's byte in the tooltip
        Assert.False(m.CanResend);

        // The scenario from the field: our node's retries ran out after the relay ack — not a failure.
        Assert.False(m.ApplyDelivery(Nak(Me, Routing.Types.Error.MaxRetransmit)));
        Assert.Equal(SendState.Relayed, m.Status);

        Assert.True(m.ApplyDelivery(Ack(Dest)));                     // receipt from the addressed node
        Assert.Equal(SendState.Delivered, m.Status);
        Assert.Equal("#25D366", m.StatusColorHex);

        // Settled: neither a late NAK nor a stray ack changes anything.
        Assert.False(m.ApplyDelivery(Nak(Me, Routing.Types.Error.MaxRetransmit)));
        Assert.False(m.ApplyDelivery(Nak(Dest, Routing.Types.Error.NoChannel)));
        Assert.False(m.ApplyDelivery(Ack(Other)));
        Assert.Equal(SendState.Delivered, m.Status);
    }

    [Fact]
    public void Nak_other_than_max_retransmit_after_a_relay_ack_fails_the_message_with_reason()
    {
        var m = Dm();
        m.ApplyDelivery(Ack(Me, relay: 0x7A));

        Assert.True(m.ApplyDelivery(Nak(Dest, Routing.Types.Error.PkiUnknownPubkey)));
        Assert.Equal(SendState.Failed, m.Status);
        Assert.True(m.CanResend);
        Assert.Contains("PKI_UNKNOWN_PUBKEY", m.StatusTooltip);   // the wire name, as the firmware log prints it
    }

    // ── Relay bearer (FW 2.8.3: the implicit ack carries the transport its copy was overheard on) ──

    private static DeliveryUpdate RelayAck(MeshPacket.Types.TransportMechanism transport, uint id = 1000) =>
        new(id, Me, Routing.Types.Error.None, 0, 0x7A, transport);

    [Fact]
    public void Relay_bearer_follows_the_implicit_acks_transport_and_lora_wins()
    {
        var m = Dm();
        Assert.Equal(RelayBearer.Unknown, m.RelayBearer);

        m.ApplyDelivery(RelayAck(MeshPacket.Types.TransportMechanism.TransportInternal));   // firmware before 2.8.3
        Assert.Equal(RelayBearer.Unknown, m.RelayBearer);

        m.ApplyDelivery(RelayAck(MeshPacket.Types.TransportMechanism.TransportMqtt));
        Assert.Equal(SendState.Relayed, m.Status);
        Assert.Equal(RelayBearer.Mqtt, m.RelayBearer);

        m.ApplyDelivery(RelayAck(MeshPacket.Types.TransportMechanism.TransportLoraAlt1));
        Assert.Equal(RelayBearer.Lora, m.RelayBearer);

        m.ApplyDelivery(RelayAck(MeshPacket.Types.TransportMechanism.TransportMqtt));        // a later MQTT copy
        Assert.Equal(RelayBearer.Lora, m.RelayBearer);                                       // …does not demote it
    }

    [Fact]
    public void The_receipt_of_a_dm_says_nothing_about_a_relay_but_a_broadcast_records_the_bearer()
    {
        var dm = Dm();
        dm.ApplyDelivery(new DeliveryUpdate(1000, Dest, Routing.Types.Error.None, 0, 0,
            MeshPacket.Types.TransportMechanism.TransportLora));
        Assert.Equal(SendState.Delivered, dm.Status);
        Assert.Equal(RelayBearer.Unknown, dm.RelayBearer);

        var broadcast = new MessageItem { IsOwnMessage = true, Id = 1000, FromId = Me, ToId = 0xFFFFFFFF, Status = SendState.Sent };
        broadcast.ApplyDelivery(RelayAck(MeshPacket.Types.TransportMechanism.TransportMulticastUdp));
        Assert.Equal(SendState.Delivered, broadcast.Status);
        Assert.Equal(RelayBearer.Udp, broadcast.RelayBearer);
    }

    [Fact]
    public void Transport_maps_to_bearer()
    {
        Assert.Equal(RelayBearer.Lora, MeshPacket.Types.TransportMechanism.TransportLora.ToRelayBearer());
        Assert.Equal(RelayBearer.Lora, MeshPacket.Types.TransportMechanism.TransportLoraAlt3.ToRelayBearer());
        Assert.Equal(RelayBearer.Mqtt, MeshPacket.Types.TransportMechanism.TransportMqtt.ToRelayBearer());
        Assert.Equal(RelayBearer.Udp, MeshPacket.Types.TransportMechanism.TransportUnicastUdp.ToRelayBearer());
        Assert.Equal(RelayBearer.Unknown, MeshPacket.Types.TransportMechanism.TransportApi.ToRelayBearer());
    }

    [Fact]
    public void Routing_error_names_are_printed_as_on_the_wire()
    {
        Assert.Equal("MAX_RETRANSMIT", RoutingErrorText.WireName(Routing.Types.Error.MaxRetransmit));
        Assert.Equal("PKI_SEND_FAIL_PUBLIC_KEY", RoutingErrorText.WireName(Routing.Types.Error.PkiSendFailPublicKey));
        Assert.Equal("ADMIN_PUBLIC_KEY_UNAUTHORIZED", RoutingErrorText.WireName(Routing.Types.Error.AdminPublicKeyUnauthorized));
        Assert.Equal("StrNakRateLimitExceeded", RoutingErrorText.Key(Routing.Types.Error.RateLimitExceeded));
        Assert.Equal(string.Empty, RoutingErrorText.Describe(Routing.Types.Error.None));
    }

    [Fact]
    public void Max_retransmit_without_any_ack_fails()
    {
        var m = Dm();
        Assert.True(m.ApplyDelivery(Nak(Me, Routing.Types.Error.MaxRetransmit)));
        Assert.Equal(SendState.Failed, m.Status);
        Assert.Equal(Routing.Types.Error.MaxRetransmit, m.DeliveryError);
    }

    [Fact]
    public void Broadcast_is_delivered_by_any_ack()
    {
        var m = new MessageItem { IsOwnMessage = true, Id = 1000, FromId = Me, ToId = 0xFFFFFFFF, Status = SendState.Sent };
        Assert.True(m.ApplyDelivery(Ack(Me, relay: 0x7A)));
        Assert.Equal(SendState.Delivered, m.Status);
    }

    [Fact]
    public void Update_for_a_packet_id_superseded_by_a_resend_is_ignored()
    {
        var m = Dm();            // first attempt: id 1000
        m.Id = 2000;             // resent under a new id, the bubble is reused

        Assert.False(m.ApplyDelivery(Nak(Me, Routing.Types.Error.MaxRetransmit, id: 1000)));
        Assert.Equal(SendState.Sent, m.Status);

        Assert.True(m.ApplyDelivery(Ack(Dest, id: 2000)));
        Assert.Equal(SendState.Delivered, m.Status);
    }

    [Fact]
    public void Late_receipt_recovers_a_message_the_timeout_failed()
    {
        var m = Dm();
        m.Status = SendState.Failed;
        Assert.True(m.ApplyDelivery(Ack(Dest)));
        Assert.Equal(SendState.Delivered, m.Status);
        Assert.Equal(Routing.Types.Error.None, m.DeliveryError);
    }

    [Fact]
    public void Ack_proof_verdict_is_kept_once_established()
    {
        var m = Dm();
        m.ApplyDelivery(Ack(Dest, proof: 1));
        Assert.Equal(1, m.AckProofStatus);
        m.ApplyDelivery(Ack(Other, proof: 0));          // unproven later ack must not erase it
        Assert.Equal(1, m.AckProofStatus);
        m.ApplyDelivery(Ack(Other, proof: 2));          // settled: only a VALID proof is still recorded
        Assert.Equal(1, m.AckProofStatus);

        var f = Dm();
        f.ApplyDelivery(Ack(Me));                       // relayed first
        f.ApplyDelivery(Ack(Dest, proof: 2));           // forged receipt: delivered, but flagged
        Assert.Equal(SendState.Delivered, f.Status);
        Assert.Equal(2, f.AckProofStatus);
        Assert.Equal("#E53935", f.StatusColorHex);
    }

    [Fact]
    public void Incoming_messages_ignore_delivery_updates()
    {
        var m = new MessageItem { Id = 1000, FromId = Dest, ToId = Me };
        Assert.False(m.ApplyDelivery(Ack(Me)));
        Assert.Equal(SendState.None, m.Status);
    }

    // ── Service: the event carries sender, error and relay byte; WaitForAckAsync honours the target ──

    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;

    private static byte[] Frame(FromRadio fr)
    {
        var payload = fr.ToByteArray();
        var frame = new byte[4 + payload.Length];
        frame[0] = Start1;
        frame[1] = Start2;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    private static FromRadio RoutingReply(uint from, uint requestId, Routing.Types.Error error, uint relay = 0, uint hopStart = 3) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = Me, Id = 555, HopStart = hopStart, HopLimit = hopStart, RelayNode = relay,
            Decoded = new Data
            {
                Portnum = PortNum.RoutingApp, RequestId = requestId,
                Payload = new Routing { ErrorReason = error }.ToByteString(),
            },
        },
    };

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        return (svc, fake);
    }

    [Fact]
    public void Routing_packets_raise_delivery_updates_with_sender_error_and_relay()
    {
        var (svc, fake) = Setup();
        var seen = new List<DeliveryUpdate>();
        svc.MessageDeliveryUpdated += (_, u) => seen.Add(u);

        fake.Receive(Frame(RoutingReply(Me, 1000, Routing.Types.Error.None, relay: 0x7A, hopStart: 0))); // implicit ack
        fake.Receive(Frame(RoutingReply(Dest, 1000, Routing.Types.Error.None)));                         // receipt
        fake.Receive(Frame(RoutingReply(Me, 1000, Routing.Types.Error.MaxRetransmit)));                  // own NAK

        Assert.Equal(3, seen.Count);
        Assert.Equal(new DeliveryUpdate(1000, Me, Routing.Types.Error.None, 0, 0x7A), seen[0]);
        Assert.True(seen[0].IsAck);
        Assert.Equal(Dest, seen[1].FromId);
        Assert.Equal(0u, seen[1].RelayNode);
        Assert.Equal(Routing.Types.Error.MaxRetransmit, seen[2].Error);
        Assert.False(seen[2].IsAck);
    }

    [Fact]
    public async Task Wait_for_a_nodes_ack_skips_relay_acks_and_max_retransmit_after_them()
    {
        var (svc, fake) = Setup();

        var pending = svc.WaitForAckAsync(1001, TimeSpan.FromSeconds(5), fromNode: Dest);
        fake.Receive(Frame(RoutingReply(Me, 1001, Routing.Types.Error.None, relay: 0x7A, hopStart: 0)));
        await Task.Delay(100);
        Assert.False(pending.IsCompleted);                                   // relay ack: keep waiting
        fake.Receive(Frame(RoutingReply(Me, 1001, Routing.Types.Error.MaxRetransmit)));
        await Task.Delay(100);
        Assert.False(pending.IsCompleted);                                   // retries ran out after it: keep waiting
        fake.Receive(Frame(RoutingReply(Dest, 1001, Routing.Types.Error.None)));
        Assert.True(await pending);

        var nak = svc.WaitForAckAsync(1002, TimeSpan.FromSeconds(5), fromNode: Dest);
        fake.Receive(Frame(RoutingReply(Dest, 1002, Routing.Types.Error.NoChannel)));
        Assert.False(await nak);

        var exhausted = svc.WaitForAckAsync(1003, TimeSpan.FromSeconds(5), fromNode: Dest);
        fake.Receive(Frame(RoutingReply(Me, 1003, Routing.Types.Error.MaxRetransmit)));   // no relay ack before
        Assert.False(await exhausted);

        // Without a target any ack still counts (plain delivery wait).
        var any = svc.WaitForAckAsync(1004, TimeSpan.FromSeconds(5));
        fake.Receive(Frame(RoutingReply(Me, 1004, Routing.Types.Error.None, relay: 0x7A, hopStart: 0)));
        Assert.True(await any);
    }
}
