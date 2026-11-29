using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Tests;

/// <summary>
/// Remote favourites sequenced like the Android app: add_contact only with a public key, set_favorite_node
/// only after the target acknowledged the contact. Covers the ACK wait and the key gate.
/// </summary>
public class RemoteAdminAckTests : IDisposable
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private readonly string _csv = Path.Combine(Path.GetTempPath(), $"mh_nk_{Guid.NewGuid():N}.csv");

    public void Dispose()
    {
        try { File.Delete(_csv); } catch { /* best effort */ }
    }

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

    /// <summary>ROUTING_APP reply from <paramref name="from"/> for our packet <paramref name="requestId"/>.</summary>
    private static FromRadio RoutingReply(uint from, uint requestId, Routing.Types.Error error) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = 0x11, Id = 555, HopStart = 3, HopLimit = 3,
            Decoded = new Data
            {
                Portnum = PortNum.RoutingApp, RequestId = requestId,
                Payload = new Routing { ErrorReason = error }.ToByteString(),
            },
        },
    };

    [Fact]
    public async Task Ack_resolves_true_nak_false_and_silence_null()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = 0x11 } }));

        var ack = svc.WaitForAckAsync(1001, TimeSpan.FromSeconds(5));
        fake.Receive(Frame(RoutingReply(0x42, 1001, Routing.Types.Error.None)));
        Assert.True(await ack);

        var nak = svc.WaitForAckAsync(1002, TimeSpan.FromSeconds(5));
        fake.Receive(Frame(RoutingReply(0x42, 1002, Routing.Types.Error.MaxRetransmit)));
        Assert.False(await nak);

        // a reply for a different packet must not resolve ours
        var other = svc.WaitForAckAsync(1003, TimeSpan.FromMilliseconds(300));
        fake.Receive(Frame(RoutingReply(0x42, 9999, Routing.Types.Error.None)));
        Assert.Null(await other);
    }

    [Fact]
    public async Task Add_contact_is_refused_without_a_public_key_and_sent_with_one()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        var keys = new NodeKeyService(_csv);
        svc.SetNodeKeyService(keys);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = 0x11 } }));

        int before = fake.Written.Count;
        Assert.Null(await svc.SendRemoteAddContactAsync(destNodeId: 0x42, contactNodeId: 0x77));
        Assert.Equal(before, fake.Written.Count);   // nothing went out

        var key = new byte[32];
        for (int i = 0; i < key.Length; i++) key[i] = (byte)(i + 1);
        keys.CheckAndUpdate(0x77, "C77", "Contact 77", key, PskMismatchAction.Overwrite);

        uint? pktId = await svc.SendRemoteAddContactAsync(destNodeId: 0x42, contactNodeId: 0x77);
        Assert.NotNull(pktId);
        Assert.Equal(before + 1, fake.Written.Count);

        var sent = ToRadio.Parser.ParseFrom(fake.Written.Last().AsSpan(4).ToArray()).Packet;
        Assert.Equal(0x42u, sent.To);
        Assert.Equal(pktId!.Value, sent.Id);
        Assert.Equal(PortNum.AdminApp, sent.Decoded.Portnum);
        var admin = AdminMessage.Parser.ParseFrom(sent.Decoded.Payload);
        Assert.Equal(AdminMessage.PayloadVariantOneofCase.AddContact, admin.PayloadVariantCase);
        Assert.Equal(0x77u, admin.AddContact.NodeNum);
        Assert.Equal(32, admin.AddContact.User.PublicKey.Length);
        Assert.Equal("Contact 77", admin.AddContact.User.LongName);
    }
}
