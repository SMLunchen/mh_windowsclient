using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Tests;

/// <summary>
/// #104 ignore / #103 delete: the device flag is_ignored is read from the NodeDB dump and merged like a favourite;
/// toggling it sends set_ignored_node / remove_ignored_node to our own node; deleting sends remove_by_nodenum and
/// drops the node from the client's cache. (Each admin call first waits for a session key the fake never answers.)
/// </summary>
public class NodeIgnoreRemoveTests
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private const uint Me = 0x11, A = 0xA1;

    private static byte[] Frame(FromRadio fr)
    {
        var payload = fr.ToByteArray();
        var frame = new byte[4 + payload.Length];
        frame[0] = Start1;
        frame[1] = Start2;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 4 - 4, frame, 4, 0);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    private static List<AdminMessage> AdminSentSince(FakeConnectionService fake, int from) =>
        fake.Written.Skip(from)
            .Select(w => ToRadio.Parser.ParseFrom(w.AsSpan(4).ToArray()))
            .Where(t => t.Packet?.Decoded != null && t.Packet.Decoded.Portnum == PortNum.AdminApp)
            .Select(t => AdminMessage.Parser.ParseFrom(t.Packet.Decoded.Payload))
            .ToList();

    [Fact]
    public async Task Ignored_flag_is_read_from_the_nodedb_and_toggled_with_admin_messages()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(new FromRadio
        {
            NodeInfo = new NodeInfo { Num = A, User = new User { Id = "!000000a1", ShortName = "IGN", LongName = "Ignored" }, IsIgnored = true },
        }));
        Assert.True(svc.GetKnownNodes()[A].IsIgnored);

        int before = fake.Written.Count;
        await svc.SetNodeIgnoredAsync(A, false);
        var admin = AdminSentSince(fake, before);
        Assert.Contains(admin, m => m.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.RemoveIgnoredNode && m.RemoveIgnoredNode == A);
        Assert.False(svc.GetKnownNodes()[A].IsIgnored);

        before = fake.Written.Count;
        await svc.SetNodeIgnoredAsync(A, true);
        admin = AdminSentSince(fake, before);
        Assert.Contains(admin, m => m.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetIgnoredNode && m.SetIgnoredNode == A);
        Assert.True(svc.GetKnownNodes()[A].IsIgnored);
    }

    [Fact]
    public async Task Deleting_sends_remove_by_nodenum_and_forgets_the_node()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(new FromRadio
        {
            NodeInfo = new NodeInfo { Num = A, User = new User { Id = "!000000a1", ShortName = "DEL", LongName = "Delete me" } },
        }));
        Assert.True(svc.GetKnownNodes().ContainsKey(A));

        int before = fake.Written.Count;
        await svc.RemoveNodeFromDeviceAsync(A);

        var admin = AdminSentSince(fake, before);
        Assert.Contains(admin, m => m.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.RemoveByNodenum && m.RemoveByNodenum == A);
        Assert.False(svc.GetKnownNodes().ContainsKey(A));
    }
}
