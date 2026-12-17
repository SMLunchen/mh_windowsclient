using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using InfoType = MeshhessenClient.Services.MeshtasticProtocolService.InfoRequestType;

namespace MeshhessenClient.Tests;

/// <summary>
/// Issue #114: an information request can be sent on a channel the user picks. Issue #118: the node list
/// header shows which column is sorted and in which direction.
/// </summary>
public class RequestChannelAndSortTests
{
    private const uint Me = 0x11, A = 0xA1;

    private static byte[] Frame(FromRadio message)
    {
        var payload = message.ToByteArray();
        var frame = new byte[4 + payload.Length];
        frame[0] = 0x94;
        frame[1] = 0xC3;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        return (svc, fake);
    }

    private static MeshPacket LastPacket(FakeConnectionService fake) =>
        ToRadio.Parser.ParseFrom(fake.Written[^1].AsSpan(4).ToArray()).Packet;

    /// <summary>A decoded packet from <paramref name="from"/> on <paramref name="channel"/>: the client remembers
    /// that channel as the one this node can be reached on.</summary>
    private static void Hear(FakeConnectionService fake, uint from, uint channel) =>
        fake.Receive(Frame(new FromRadio
        {
            Packet = new MeshPacket
            {
                From = from,
                To = 0xFFFFFFFF,
                Channel = channel,
                Id = 4711,
                Decoded = new Data { Portnum = PortNum.TextMessageApp, Payload = ByteString.CopyFromUtf8("hi") },
            },
        }));

    [Fact]
    public async Task Request_without_a_choice_goes_out_on_the_primary_for_an_unheard_node()
    {
        var (svc, fake) = Setup();
        await svc.RequestNodeInfoAsync(A, InfoType.Position);

        var packet = LastPacket(fake);
        Assert.Equal((A, 0u, PortNum.PositionApp), (packet.To, packet.Channel, packet.Decoded.Portnum));
        Assert.True(packet.Decoded.WantResponse);
    }

    [Fact]
    public async Task Request_without_a_choice_uses_the_channel_the_node_was_heard_on()
    {
        var (svc, fake) = Setup();
        Hear(fake, A, channel: 2);
        await svc.RequestNodeInfoAsync(A, InfoType.DeviceMetrics);

        Assert.Equal(2u, LastPacket(fake).Channel);
    }

    [Theory]
    [InlineData(InfoType.UserInfo, PortNum.NodeinfoApp)]
    [InlineData(InfoType.Position, PortNum.PositionApp)]
    [InlineData(InfoType.EnvironmentMetrics, PortNum.TelemetryApp)]
    [InlineData(InfoType.NeighborInfo, PortNum.NeighborinfoApp)]
    public async Task The_chosen_channel_wins_over_the_remembered_one(InfoType type, PortNum port)
    {
        var (svc, fake) = Setup();
        Hear(fake, A, channel: 2);
        await svc.RequestNodeInfoAsync(A, type, channelOverride: 1);

        var packet = LastPacket(fake);
        Assert.Equal((A, 1u, port), (packet.To, packet.Channel, packet.Decoded.Portnum));
        Assert.True(packet.Decoded.WantResponse);
    }

    [Fact]
    public async Task Choosing_the_primary_explicitly_overrides_a_remembered_secondary()
    {
        var (svc, fake) = Setup();
        Hear(fake, A, channel: 3);
        await svc.RequestNodeInfoAsync(A, InfoType.Position, channelOverride: 0);

        Assert.Equal(0u, LastPacket(fake).Channel);
    }

    [Fact]
    public void Channel_entries_carry_their_slot()
    {
        Assert.Equal("0 · ShortSlow", new ChannelInfo { Index = 0, Name = "ShortSlow" }.IndexedName);
        Assert.Equal("3 · Mesh Hessen", new ChannelInfo { Index = 3, Name = "Mesh Hessen" }.IndexedName);
        Assert.Equal("2", new ChannelInfo { Index = 2, Name = " " }.IndexedName);
    }

    [Theory]
    [InlineData("Snr", "Snr", true, "▲")]
    [InlineData("Snr", "Snr", false, "▼")]
    [InlineData("Rssi", "Snr", true, "")]       // another column is sorted
    [InlineData("Snr", null, true, "")]         // default order: no column carries an arrow
    [InlineData("Snr", "", false, "")]
    public void Only_the_sorted_column_shows_an_arrow(string column, string? sortedBy, bool ascending, string expected) =>
        Assert.Equal(expected, NodeSortKeys.HeaderArrow(column, sortedBy, ascending));
}
