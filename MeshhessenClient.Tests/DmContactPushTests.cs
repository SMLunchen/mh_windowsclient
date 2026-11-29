using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Tests;

/// <summary>
/// Before a direct message the recipient's contact (identity + public key) is pushed to OUR node, as the
/// Android app does: firmware ≥ 2.7.12 gets add_contact, older firmware the legacy favourite; nothing without
/// a key, nothing for broadcasts, at most once per node and 10 minutes.
/// </summary>
public class DmContactPushTests : IDisposable
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private const uint Me = 0x11, Dest = 0x42;
    private readonly string _csv = Path.Combine(Path.GetTempPath(), $"mh_dmpush_{Guid.NewGuid():N}.csv");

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

    private (MeshtasticProtocolService svc, FakeConnectionService fake, NodeKeyService keys) Setup(string firmware)
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        var keys = new NodeKeyService(_csv);
        svc.SetNodeKeyService(keys);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(new FromRadio { Metadata = new DeviceMetadata { FirmwareVersion = firmware } }));
        return (svc, fake, keys);
    }

    private static void AddKey(NodeKeyService keys, uint nodeId)
    {
        var key = new byte[32];
        for (int i = 0; i < key.Length; i++) key[i] = (byte)(i + 7);
        keys.CheckAndUpdate(nodeId, "DST", "Dest Node", key, PskMismatchAction.Overwrite);
    }

    private static List<MeshPacket> SentSince(FakeConnectionService fake, int from) =>
        fake.Written.Skip(from)
            .Select(w => ToRadio.Parser.ParseFrom(w.AsSpan(4).ToArray()))
            .Where(t => t.Packet != null)
            .Select(t => t.Packet)
            .ToList();

    [Fact]
    public async Task Dm_on_current_firmware_pushes_add_contact_to_our_node_first()
    {
        var (svc, fake, keys) = Setup("2.7.14.abcdef");
        AddKey(keys, Dest);
        int before = fake.Written.Count;

        await svc.SendTextMessageAsync("hi", Dest, 0);

        var sent = SentSince(fake, before);
        Assert.Equal(2, sent.Count);

        var admin = sent[0];
        Assert.Equal(Me, admin.To);                                   // to OUR node, local admin
        Assert.Equal(PortNum.AdminApp, admin.Decoded.Portnum);
        var am = AdminMessage.Parser.ParseFrom(admin.Decoded.Payload);
        Assert.Equal(AdminMessage.PayloadVariantOneofCase.AddContact, am.PayloadVariantCase);
        Assert.Equal(Dest, am.AddContact.NodeNum);
        Assert.Equal(32, am.AddContact.User.PublicKey.Length);
        Assert.Equal("Dest Node", am.AddContact.User.LongName);        // names from the key store (node list empty)

        var text = sent[1];
        Assert.Equal(Dest, text.To);
        Assert.Equal(PortNum.TextMessageApp, text.Decoded.Portnum);

        // A second DM shortly after: no second push
        before = fake.Written.Count;
        await svc.SendTextMessageAsync("again", Dest, 0);
        Assert.Single(SentSince(fake, before));
    }

    [Fact]
    public async Task Dm_without_a_known_key_sends_only_the_text()
    {
        var (svc, fake, _) = Setup("2.7.14");
        int before = fake.Written.Count;

        await svc.SendTextMessageAsync("hi", Dest, 0);

        var sent = SentSince(fake, before);
        var only = Assert.Single(sent);
        Assert.Equal(PortNum.TextMessageApp, only.Decoded.Portnum);
    }

    [Fact]
    public async Task Dm_on_old_firmware_favourites_the_node_instead()
    {
        var (svc, fake, keys) = Setup("2.6.11.f00");
        AddKey(keys, Dest);
        int before = fake.Written.Count;

        await svc.SendTextMessageAsync("hi", Dest, 0);

        // AddFavoriteNodeAsync first asks for a session key (one more admin packet) — the favourite must come
        // before the text, which is the last packet out.
        var sent = SentSince(fake, before);
        int favIdx = sent.FindIndex(p => p.Decoded.Portnum == PortNum.AdminApp
            && AdminMessage.Parser.ParseFrom(p.Decoded.Payload) is { PayloadVariantCase: AdminMessage.PayloadVariantOneofCase.SetFavoriteNode } am
            && am.SetFavoriteNode == Dest);
        Assert.True(favIdx >= 0, "no set_favorite_node for the recipient");
        Assert.Equal(PortNum.TextMessageApp, sent[^1].Decoded.Portnum);
        Assert.True(favIdx < sent.Count - 1);
    }

    [Fact]
    public async Task Broadcast_pushes_nothing()
    {
        var (svc, fake, keys) = Setup("2.7.14");
        AddKey(keys, Dest);
        int before = fake.Written.Count;

        await svc.SendTextMessageAsync("all", 0xFFFFFFFF, 0);

        var only = Assert.Single(SentSince(fake, before));
        Assert.Equal(PortNum.TextMessageApp, only.Decoded.Portnum);
    }
}
