using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Tests;

/// <summary>
/// A received message is stamped with the packet's rx_time (when OUR node heard it), not with the moment the client
/// processes it. The firmware queues packets for the phone while no app is connected and back-dates their rx_time,
/// so the backlog after connecting keeps its real times — every backlog message used to show the connect time.
/// A packet without a usable rx_time (0, uptime placeholder before the clock was valid) falls back to now.
/// </summary>
public class MessageTimestampTests
{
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

    private static FromRadio Text(uint from, string text, uint rxTime, uint id, bool viaMqtt = false) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = 0xFFFFFFFF, Id = id, HopStart = 3, HopLimit = 2, RxTime = rxTime, ViaMqtt = viaMqtt,
            Decoded = new Data { Portnum = PortNum.TextMessageApp, Payload = ByteString.CopyFromUtf8(text) },
        },
    };

    [Fact]
    public void Backlog_messages_keep_the_time_our_node_heard_them()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        var received = new List<MessageItem>();
        svc.MessageReceived += (_, m) => received.Add(m);

        var twoHoursAgo = DateTimeOffset.Now.AddHours(-2);
        var yesterday   = DateTimeOffset.Now.AddDays(-1);
        fake.Receive(Frame(Text(0x42, "Moin.", (uint)twoHoursAgo.ToUnixTimeSeconds(), id: 1, viaMqtt: true)));
        fake.Receive(Frame(Text(0x43, "Guten Morgen", (uint)yesterday.ToUnixTimeSeconds(), id: 2)));
        fake.Receive(Frame(Text(0x44, "no clock", 0, id: 3)));

        Assert.Equal(3, received.Count);
        Assert.True(Math.Abs((received[0].SortTime - twoHoursAgo.LocalDateTime).TotalSeconds) < 2);
        Assert.Equal(MessageItem.FormatTime(twoHoursAgo.LocalDateTime), received[0].Time);
        Assert.True(Math.Abs((received[1].SortTime - yesterday.LocalDateTime).TotalSeconds) < 2);
        // Not compared with a second FormatTime call: the "yesterday" word comes from the WPF resources, and
        // another test class may create the shared application in between (label vs. resource key).
        Assert.EndsWith(yesterday.LocalDateTime.ToString("HH:mm"), received[1].Time);
        Assert.NotEqual(yesterday.LocalDateTime.ToString("HH:mm"), received[1].Time);
        Assert.True((DateTime.Now - received[2].SortTime).TotalSeconds < 5);   // no rx_time → now
    }

    [Fact]
    public void Time_label_shows_the_day_once_it_is_not_today()
    {
        var now = DateTime.Now;
        Assert.Equal(now.ToString("HH:mm"), MessageItem.FormatTime(now));
        var y = now.AddDays(-1);
        Assert.EndsWith(y.ToString("HH:mm"), MessageItem.FormatTime(y));
        Assert.NotEqual(y.ToString("HH:mm"), MessageItem.FormatTime(y));          // carries the "yesterday" word
        var old = now.AddDays(-5);
        Assert.Equal(old.ToString("dd.MM. HH:mm"), MessageItem.FormatTime(old));
    }
}
