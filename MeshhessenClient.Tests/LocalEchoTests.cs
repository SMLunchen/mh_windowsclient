using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Tests;

/// <summary>
/// #100: a phone connected through the Virtual Node never saw what was typed on the PC — the firmware only echoes
/// a client's own packet when it is addressed to the node itself. The protocol service now raises a stamped copy
/// of every sent text/reaction (from = our node, rx_time, pki flag) which the Virtual Node replays to its clients.
/// </summary>
public class LocalEchoTests
{
    [Fact]
    public void Echo_is_a_stamped_copy_and_leaves_the_original_alone()
    {
        var sent = new MeshPacket
        {
            From = 0, To = 0x42, Id = 77, Channel = 0, HopLimit = 7,
            Decoded = new Data { Portnum = PortNum.TextMessageApp, Payload = ByteString.CopyFromUtf8("hi") },
        };
        var now = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

        var echo = MeshtasticProtocolService.LocalEcho(sent, 0x11, pki: true, now);

        Assert.Equal(0x11u, echo.From);
        Assert.True(echo.PkiEncrypted);                       // Android files it in the end-to-end conversation
        Assert.Equal((uint)new DateTimeOffset(now).ToUnixTimeSeconds(), echo.RxTime);
        Assert.Equal(77u, echo.Id);                           // same id → the phone can match the routing ACKs
        Assert.Equal("hi", echo.Decoded.Payload.ToStringUtf8());

        Assert.Equal(0u, sent.From);
        Assert.False(sent.PkiEncrypted);
        Assert.Equal(0u, sent.RxTime);
    }

    [Fact]
    public async Task Sending_a_text_raises_the_echo_after_the_frame_went_to_the_radio()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        MeshPacket? echo = null;
        int writtenAtEcho = -1;
        svc.LocalPacketSent += (_, p) => { echo = p; writtenAtEcho = fake.Written.Count; };

        uint id = await svc.SendTextMessageAsync("hallo", 0xFFFFFFFF, channel: 1);

        Assert.NotNull(echo);
        Assert.Equal(id, echo!.Id);
        Assert.Equal(1u, echo.Channel);
        Assert.Equal("hallo", echo.Decoded.Payload.ToStringUtf8());
        Assert.False(echo.PkiEncrypted);                      // broadcast: channel key
        Assert.NotEqual(0u, echo.RxTime);
        Assert.Equal(fake.Written.Count, writtenAtEcho);      // the ToRadio frame was out before the echo
    }

    [Fact]
    public async Task Reactions_are_echoed_too()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        MeshPacket? echo = null;
        svc.LocalPacketSent += (_, p) => echo = p;

        await svc.SendReactionAsync("👍", replyId: 123, destinationId: 0xFFFFFFFF, channel: 0);

        Assert.NotNull(echo);
        Assert.Equal(1u, echo!.Decoded.Emoji);
        Assert.Equal(123u, echo.Decoded.ReplyId);
        Assert.Equal("👍", echo.Decoded.Payload.ToStringUtf8());
    }
}
