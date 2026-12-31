using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using LoRaConfig = Meshtastic.Protobufs.Config.Types.LoRaConfig;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;
using ProtoNodeInfo = Meshtastic.Protobufs.NodeInfo;

namespace MeshhessenClient.Tests;

/// <summary>
/// Protocol handling, round "what the client decodes and what it sends": a traceroute request to us is not a
/// result, the clock is set with set_time_only, the hop limit follows the node's LoRa configuration,
/// Paxcounter, the texts of detection sensor / alert / range test, Mesh Beacon offers, queue refusals, node
/// flags and the firmware build of my_info. All on the wire with <see cref="FakeConnectionService"/>.
/// </summary>
public class Protocol2WireTests : IDisposable
{
    private const uint Me = 0x11, A = 0xA1, B = 0xB2, Relay = 0xC3;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_proto2_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    internal static byte[] Frame(FromRadio fr)
    {
        var payload = fr.ToByteArray();
        var frame = new byte[4 + payload.Length];
        frame[0] = 0x94;
        frame[1] = 0xC3;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    internal static FromRadio Row(uint num, string name, Action<ProtoNodeInfo>? more = null)
    {
        var row = new ProtoNodeInfo { Num = num, User = new User { Id = $"!{num:x8}", ShortName = name[..1], LongName = name } };
        more?.Invoke(row);
        return new FromRadio { NodeInfo = row };
    }

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup(TelemetryDatabaseService? db = null)
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        if (db != null) svc.SetDatabase(db);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(Row(A, "Node A")));
        fake.Receive(Frame(Row(B, "Node B")));
        return (svc, fake);
    }

    internal static FromRadio Packet(uint from, uint to, PortNum port, ByteString payload, uint id = 0,
        uint requestId = 0, bool wantResponse = false, uint channel = 0, uint hopStart = 3, uint hopLimit = 2) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = to, Id = id != 0 ? id : (uint)Random.Shared.Next(1, int.MaxValue),
            Channel = channel, HopStart = hopStart, HopLimit = hopLimit, RxSnr = 5f, RxRssi = -90,
            Decoded = new Data { Portnum = port, Payload = payload, RequestId = requestId, WantResponse = wantResponse },
        },
    };

    internal static List<MeshPacket> SentPackets(FakeConnectionService fake)
    {
        var list = new List<MeshPacket>();
        foreach (var frame in fake.Written.ToArray())
        {
            if (frame.Length < 4 || frame[0] != 0x94 || frame[1] != 0xC3) continue;
            ToRadio tr;
            try { tr = ToRadio.Parser.ParseFrom(frame.AsSpan(4).ToArray()); } catch { continue; }
            if (tr.PayloadVariantCase == ToRadio.PayloadVariantOneofCase.Packet) list.Add(tr.Packet);
        }
        return list;
    }

    private static MeshPacket LastSent(FakeConnectionService fake) => SentPackets(fake)[^1];

    private static FromRadio RoutingNak(uint requestId, Routing.Types.Error error) =>
        Packet(Me, Me, PortNum.RoutingApp, new Routing { ErrorReason = error }.ToByteString(), requestId: requestId);

    // ── Traceroute: request and reply ────────────────────────────────────────

    [Fact]
    public void A_traceroute_request_to_us_is_not_a_result_and_writes_no_links()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var results = new List<TracerouteResult>();
        var echoes = new List<RequestEchoEvent>();
        svc.TracerouteReceived += (_, r) => results.Add(r);
        svc.RequestEchoReceived += (_, e) => echoes.Add(e);
        // The relay is a node we hear over the radio (one hop away): the kind of node that could be
        // promoted to "hears us directly" by a wrong reading of the path.
        fake.Receive(Frame(Row(Relay, "Relay")));
        fake.Receive(Frame(Packet(Relay, 0xFFFFFFFF, PortNum.TextMessageApp, ByteString.CopyFromUtf8("x"))));
        Assert.Equal(LinkClass.Rf, svc.GetKnownNodes()[Relay].Link);

        // A traces towards us through one relay. The firmware has already added our own SNR.
        var request = new RouteDiscovery();
        request.Route.Add(Relay);
        request.SnrTowards.Add(20);
        request.SnrTowards.Add(16);
        fake.Receive(Frame(Packet(A, Me, PortNum.TracerouteApp, request.ToByteString(), wantResponse: true)));

        Assert.Empty(results);
        Assert.Empty(db.GetRfLinkSnrRows(30));
        Assert.Empty(db.GetRecentTracerouteResults(30));
        // Funk-Echo still sees it, with the relays it came through.
        var echo = Assert.Single(echoes);
        Assert.Equal(RequestEchoType.Traceroute, echo.Type);
        Assert.Equal(A, echo.FromId);
        Assert.Equal(new List<uint> { Relay }, echo.RouteTowards);
        // And the relay has not become a node that "hears us directly".
        Assert.Null(svc.GetKnownNodes()[Relay].HeardUsDirectAt);
        Assert.Equal(LinkClass.Rf, svc.GetKnownNodes()[Relay].Link);
    }

    [Fact]
    public void A_traceroute_reply_is_still_a_result_with_its_links()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var results = new List<TracerouteResult>();
        svc.TracerouteReceived += (_, r) => results.Add(r);

        var reply = new RouteDiscovery();
        reply.Route.Add(Relay);
        reply.SnrTowards.Add(20);      // the relay heard us at 5 dB
        reply.SnrTowards.Add(16);      // A heard the relay at 4 dB
        reply.RouteBack.Add(Relay);
        reply.SnrBack.Add(12);         // the relay heard A at 3 dB
        reply.SnrBack.Add(8);          // we heard the relay at 2 dB
        fake.Receive(Frame(Packet(A, Me, PortNum.TracerouteApp, reply.ToByteString(), requestId: 77)));

        var result = Assert.Single(results);
        Assert.Equal(77u, result.RequestId);
        Assert.Equal(A, result.DestinationNodeId);
        var links = db.GetRfLinkSnrRows(30);
        Assert.Contains(links, l => l.Observer == Relay && l.Neighbor == Me && Math.Abs(l.Snr - 5f) < 0.01f);
        Assert.Contains(links, l => l.Observer == A && l.Neighbor == Relay && Math.Abs(l.Snr - 4f) < 0.01f);
        Assert.Contains(links, l => l.Observer == Relay && l.Neighbor == A && Math.Abs(l.Snr - 3f) < 0.01f);
        Assert.Contains(links, l => l.Observer == Me && l.Neighbor == Relay && Math.Abs(l.Snr - 2f) < 0.01f);
    }

    [Fact]
    public void Request_and_reply_are_told_apart_by_the_request_id()
    {
        Assert.False(MeshtasticProtocolService.IsTracerouteReply(new Data { Portnum = PortNum.TracerouteApp, WantResponse = true }));
        Assert.False(MeshtasticProtocolService.IsTracerouteReply(new Data { Portnum = PortNum.TracerouteApp }));
        Assert.True(MeshtasticProtocolService.IsTracerouteReply(new Data { Portnum = PortNum.TracerouteApp, RequestId = 1 }));
    }

    // ── Time sync ────────────────────────────────────────────────────────────

    private static void Firmware(FakeConnectionService fake, string version) =>
        fake.Receive(Frame(new FromRadio { Metadata = new DeviceMetadata { FirmwareVersion = version } }));

    [Theory]
    [InlineData("2.5.0.abcdef0")]
    [InlineData("2.7.21.1234567")]
    [InlineData("2.8.3.0000000")]
    public async Task Time_sync_uses_set_time_only_on_firmware_that_knows_it(string version)
    {
        var (svc, fake) = Setup();
        Firmware(fake, version);
        long before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        Assert.True(await svc.SendTimeSyncAsync());

        var sent = LastSent(fake);
        Assert.Equal(Me, sent.To);
        Assert.Equal(PortNum.AdminApp, sent.Decoded.Portnum);
        var admin = AdminMessage.Parser.ParseFrom(sent.Decoded.Payload);
        Assert.Equal(AdminMessage.PayloadVariantOneofCase.SetTimeOnly, admin.PayloadVariantCase);
        Assert.InRange((long)admin.SetTimeOnly, before, before + 30);
        // Nothing on the position port: that packet overwrote the node's position.
        Assert.DoesNotContain(SentPackets(fake), p => p.Decoded.Portnum == PortNum.PositionApp);
    }

    [Theory]
    [InlineData("2.4.2.abcdef0")]
    [InlineData("2.3.15.1234567")]
    [InlineData(null)]              // metadata not received: version unknown
    public async Task Time_sync_keeps_the_position_packet_for_old_firmware(string? version)
    {
        var (svc, fake) = Setup();
        if (version != null) Firmware(fake, version);
        long before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        Assert.True(await svc.SendTimeSyncAsync());

        var sent = LastSent(fake);
        Assert.Equal(Me, sent.To);
        Assert.Equal(PortNum.PositionApp, sent.Decoded.Portnum);
        var position = Position.Parser.ParseFrom(sent.Decoded.Payload);
        Assert.InRange((long)position.Time, before, before + 30);
        Assert.DoesNotContain(SentPackets(fake), p => p.Decoded.Portnum == PortNum.AdminApp);
    }

    [Fact]
    public void Set_time_only_exists_from_firmware_2_5_0()
    {
        Assert.False(MeshtasticProtocolService.SupportsSetTimeOnly("2.4.9.x"));
        Assert.True(MeshtasticProtocolService.SupportsSetTimeOnly("2.5.0.x"));
        Assert.True(MeshtasticProtocolService.SupportsSetTimeOnly("3.0.0"));
        Assert.False(MeshtasticProtocolService.SupportsSetTimeOnly(null));
        Assert.False(MeshtasticProtocolService.SupportsSetTimeOnly(""));
    }

    // ── Hop limit ────────────────────────────────────────────────────────────

    [Fact]
    public void Hop_limit_rule()
    {
        Assert.Equal(7u, MeshtasticProtocolService.HopLimitFor(null));                          // not known yet
        Assert.Equal(3u, MeshtasticProtocolService.HopLimitFor(new LoRaConfig { HopLimit = 0 }));   // firmware default
        Assert.Equal(1u, MeshtasticProtocolService.HopLimitFor(new LoRaConfig { HopLimit = 1 }));
        Assert.Equal(5u, MeshtasticProtocolService.HopLimitFor(new LoRaConfig { HopLimit = 5 }));
        Assert.Equal(7u, MeshtasticProtocolService.HopLimitFor(new LoRaConfig { HopLimit = 7 }));
        Assert.Equal(7u, MeshtasticProtocolService.HopLimitFor(new LoRaConfig { HopLimit = 9 }));   // more does not fit the header
    }

    [Theory]
    [InlineData(-1, 7u)]   // no LoRa configuration received
    [InlineData(0, 3u)]
    [InlineData(2, 2u)]
    [InlineData(5, 5u)]
    public async Task Everything_the_client_sends_carries_the_nodes_hop_limit(int configured, uint expected)
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        if (configured >= 0)
            fake.Receive(Frame(new FromRadio { Config = new Config { Lora = new LoRaConfig { HopLimit = (uint)configured, TxEnabled = true } } }));
        Assert.Equal(expected, svc.OutgoingHopLimit());
        int before = SentPackets(fake).Count;

        await svc.SendTextMessageAsync("hello", 0xFFFFFFFF, 0);
        await svc.SendReactionAsync("👍", 123, 0xFFFFFFFF, 0);
        await svc.SendTracerouteAsync(A);
        await svc.RequestNodeInfoAsync(A, MeshtasticProtocolService.InfoRequestType.Position);
        await svc.RequestNodeInfoAsync(A, MeshtasticProtocolService.InfoRequestType.DeviceMetrics);
        await svc.RequestNodeInfoAsync(B, force: true, reason: "test");          // the automatic user-info request
        await svc.SendRemoteAdminWriteAsync(A, new AdminMessage { RebootSeconds = 5 });
        await svc.SendRemoteAdminRequestAsync(A, new AdminMessage { GetOwnerRequest = true }, timeoutMs: 20);
        Assert.True(await svc.SendWaypointAsync(new TelemetryDatabaseService.WaypointEntry(
            4711, "Camp", "", 50.1, 8.6, null, null, 0, Me, DateTime.Now)));

        var sent = SentPackets(fake).Skip(before).ToList();
        Assert.Equal(9, sent.Count);
        Assert.All(sent, p => Assert.Equal(expected, p.HopLimit));
    }

    // ── Paxcounter ───────────────────────────────────────────────────────────

    [Fact]
    public void A_paxcounter_report_is_stored_as_sensor_metrics()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var readings = new List<PaxcountReading>();
        svc.PaxcountReceived += (_, r) => readings.Add(r);

        // A request aimed at us carries nothing and is not a reading.
        fake.Receive(Frame(Packet(B, Me, PortNum.PaxcounterApp, new Paxcount().ToByteString(), wantResponse: true)));
        Assert.Empty(readings);
        Assert.Empty(db.GetSensorSummary(B, 0));

        // The periodic broadcast of A.
        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, PortNum.PaxcounterApp, new Paxcount { Wifi = 12, Ble = 3, Uptime = 600 }.ToByteString())));

        var reading = Assert.Single(readings);
        Assert.Equal((A, 12u, 3u, 600u, false), (reading.NodeId, reading.Wifi, reading.Ble, reading.UptimeSeconds, reading.IsReply));
        var summary = db.GetSensorSummary(A, 0);
        Assert.Equal(12, summary.Single(s => s.Metric.Key == "pax_wifi").Latest);
        Assert.Equal(3, summary.Single(s => s.Metric.Key == "pax_ble").Latest);
        var node = svc.GetKnownNodes()[A];
        Assert.Equal((12u, 3u), (node.PaxWifi!.Value, node.PaxBle!.Value));

        // Nobody around is a reading too.
        fake.Receive(Frame(Packet(B, 0xFFFFFFFF, PortNum.PaxcounterApp, new Paxcount().ToByteString())));
        Assert.Equal(0, db.GetSensorSummary(B, 0).Single(s => s.Metric.Key == "pax_wifi").Latest);
    }

    [Fact]
    public async Task The_answer_to_a_paxcounter_request_completes_the_request()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var readings = new List<PaxcountReading>();
        var refused = new List<(uint DestId, string Kind, Routing.Types.Error Error)>();
        svc.PaxcountReceived += (_, r) => readings.Add(r);
        svc.RequestRefused += (_, r) => refused.Add(r);

        await svc.RequestNodeInfoAsync(A, MeshtasticProtocolService.InfoRequestType.PaxCounter);
        var request = LastSent(fake);
        Assert.Equal(PortNum.PaxcounterApp, request.Decoded.Portnum);
        Assert.True(request.Decoded.WantResponse);

        fake.Receive(Frame(Packet(A, Me, PortNum.PaxcounterApp, new Paxcount { Wifi = 4, Ble = 9 }.ToByteString(), requestId: request.Id)));

        Assert.True(Assert.Single(readings).IsReply);
        Assert.Equal(9, db.GetSensorSummary(A, 0).Single(s => s.Metric.Key == "pax_ble").Latest);
        // Answered: a NAK that still turns up for this id is not a refused request any more.
        fake.Receive(Frame(RoutingNak(request.Id, Routing.Types.Error.NoResponse)));
        Assert.Empty(refused);
    }

    // ── Texts of modules ─────────────────────────────────────────────────────

    private static bool HasLabel(string text, string key, string fallback) =>
        text.Contains(fallback) || TestLoc.Has(text, key);

    [Theory]
    [InlineData(PortNum.DetectionSensorApp, "StrPxMsgDetectionSensor", "[Detection sensor]", false)]
    [InlineData(PortNum.RangeTestApp, "StrPxMsgRangeTest", "[Range test]", false)]
    [InlineData(PortNum.AlertApp, "StrPxMsgAlert", "[Alert]", true)]
    public void Module_texts_arrive_as_messages_of_their_channel(PortNum port, string key, string fallback, bool alarm)
    {
        var (svc, fake) = Setup();
        var messages = new List<MessageItem>();
        svc.MessageReceived += (_, m) => messages.Add(m);

        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, port, ByteString.CopyFromUtf8("Door open"), id: 4242, channel: 2)));

        var message = Assert.Single(messages);
        Assert.Equal(A, message.FromId);
        Assert.Equal(0xFFFFFFFFu, message.ToId);
        Assert.Equal("2", message.Channel);
        Assert.Equal(4242u, message.Id);
        Assert.EndsWith(" Door open", message.Message);
        Assert.True(HasLabel(message.Message, key, fallback), message.Message);
        // An alert carries the bell the message intake reacts to; the others only when the module sent one.
        Assert.Equal(alarm, message.Message.Contains('\u0007'));

        // The same packet again (RF and MQTT): one message.
        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, port, ByteString.CopyFromUtf8("Door open"), id: 4242, channel: 2)));
        Assert.Single(messages);
    }

    [Fact]
    public void A_detection_sensor_bell_stays_and_an_alert_does_not_get_a_second_one()
    {
        Assert.Equal(1, MeshtasticProtocolService.ModuleText(PortNum.AlertApp, "Fire\u0007").Count(c => c == '\u0007'));
        Assert.Equal(1, MeshtasticProtocolService.ModuleText(PortNum.DetectionSensorApp, "Motion\u0007").Count(c => c == '\u0007'));
        Assert.Equal(0, MeshtasticProtocolService.ModuleText(PortNum.RangeTestApp, "seq 7").Count(c => c == '\u0007'));
        Assert.EndsWith("seq 7", MeshtasticProtocolService.ModuleText(PortNum.RangeTestApp, "seq 7"));
    }

    // ── Mesh Beacon ──────────────────────────────────────────────────────────

    [Fact]
    public void A_mesh_beacon_offer_is_decoded_and_announced()
    {
        var (svc, fake) = Setup();
        var offers = new List<MeshBeaconOffer>();
        svc.MeshBeaconOfferReceived += (_, o) => offers.Add(o);
        var key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var beacon = new MeshBeacon
        {
            Message = "Join the camp mesh",
            OfferChannel = new ChannelSettings { Name = "Camp", Psk = ByteString.CopyFrom(key) },
            OfferRegion = Config.Types.LoRaConfig.Types.RegionCode.Eu868,
            OfferPreset = Config.Types.LoRaConfig.Types.ModemPreset.MediumFast,
        };

        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, PortNum.MeshBeaconApp, beacon.ToByteString(), hopStart: 0, hopLimit: 0)));
        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, PortNum.MeshBeaconApp, beacon.ToByteString(), hopStart: 0, hopLimit: 0)));
        // Our own beacon handed back, and one that offers nothing.
        fake.Receive(Frame(Packet(Me, 0xFFFFFFFF, PortNum.MeshBeaconApp, beacon.ToByteString())));
        fake.Receive(Frame(Packet(B, 0xFFFFFFFF, PortNum.MeshBeaconApp, new MeshBeacon { Message = "hello" }.ToByteString())));

        Assert.Equal(3, offers.Count);
        var first = offers[0];
        Assert.Equal(A, first.FromId);
        Assert.Equal("Node A", first.FromName);
        Assert.True(first.HasChannelOffer);
        Assert.Equal("Camp", first.ChannelName);
        Assert.Equal(key, first.Channel!.Psk.ToByteArray());
        Assert.Equal(Config.Types.LoRaConfig.Types.RegionCode.Eu868, first.OfferedRegion);
        Assert.Equal(Config.Types.LoRaConfig.Types.ModemPreset.MediumFast, first.OfferedPreset);
        Assert.Null(first.FrequencySlot);
        Assert.Equal("Join the camp mesh", first.Message);
        Assert.True(first.IsNew);
        Assert.False(first.AlreadyJoined);
        Assert.False(offers[1].IsNew);              // the periodic repeat
        Assert.False(offers[2].HasChannelOffer);
        Assert.Equal(B, offers[2].FromId);
    }

    [Fact]
    public void A_beacon_for_the_mesh_we_are_on_is_marked_as_joined()
    {
        var (svc, fake) = Setup();
        var offers = new List<MeshBeaconOffer>();
        svc.MeshBeaconOfferReceived += (_, o) => offers.Add(o);
        var key = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        var region = Config.Types.LoRaConfig.Types.RegionCode.Eu868;
        var preset = Config.Types.LoRaConfig.Types.ModemPreset.ShortFast;
        fake.Receive(Frame(new FromRadio { Config = new Config { Lora = new LoRaConfig { Region = region, UsePreset = true, ModemPreset = preset } } }));
        fake.Receive(Frame(new FromRadio
        {
            Channel = new Channel
            {
                Index = 1, Role = Channel.Types.Role.Secondary,
                Settings = new ChannelSettings { Name = "Camp", Psk = ByteString.CopyFrom(key) },
            },
        }));

        var beacon = new MeshBeacon
        {
            OfferChannel = new ChannelSettings { Name = "Camp", Psk = ByteString.CopyFrom(key) },
            OfferRegion = region, OfferPreset = preset,
        };
        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, PortNum.MeshBeaconApp, beacon.ToByteString())));

        Assert.True(Assert.Single(offers).AlreadyJoined);
    }

    // ── Queue status: a packet the node did not take ─────────────────────────

    [Fact]
    public void Queue_refusal_mapping()
    {
        var on = new LoRaConfig { TxEnabled = true, Region = Config.Types.LoRaConfig.Types.RegionCode.Eu868 };
        var off = new LoRaConfig { TxEnabled = false, Region = Config.Types.LoRaConfig.Types.RegionCode.Eu868 };
        Routing.Types.Error? Reason(int res, LoRaConfig? lora, uint id = 5, uint free = 3) =>
            MeshtasticProtocolService.QueueRefusalReason(new QueueStatus { Res = res, MeshPacketId = id, Free = free, Maxlen = 16 }, lora);

        Assert.Null(Reason(0, on));                                             // taken (also: rate limit, which comes as a NAK)
        Assert.Null(Reason(MeshtasticProtocolService.QueueErrnoShouldRelease, on));  // for the node itself
        Assert.Null(Reason(34, off, id: 0));                                    // names no packet
        Assert.Equal(Routing.Types.Error.NoInterface, Reason(34, off));         // transmitter off
        Assert.Equal(Routing.Types.Error.NoInterface, Reason(34, new LoRaConfig { TxEnabled = true }));   // region unset
        Assert.Equal(Routing.Types.Error.NoInterface, Reason(34, null));
        Assert.Equal(Routing.Types.Error.PkiFailed, Reason(34, on));            // the same number from the encoder
        Assert.Equal(Routing.Types.Error.NoInterface, Reason(33, on));
        Assert.Equal(Routing.Types.Error.RateLimitExceeded, Reason(32, on, free: 0));   // queue full
        Assert.Equal(Routing.Types.Error.BadRequest, Reason(32, on));
        Assert.Equal(Routing.Types.Error.TooLarge, Reason((int)Routing.Types.Error.TooLarge, on));
        Assert.Equal(Routing.Types.Error.DutyCycleLimit, Reason((int)Routing.Types.Error.DutyCycleLimit, on));
        Assert.Equal(Routing.Types.Error.BadRequest, Reason(200, on));          // a number nobody knows
    }

    [Fact]
    public async Task A_packet_the_node_refuses_at_enqueue_is_reported_as_refused()
    {
        var (svc, fake) = Setup();
        fake.Receive(Frame(new FromRadio { Config = new Config { Lora = new LoRaConfig { TxEnabled = false, HopLimit = 3 } } }));
        var refused = new List<(uint DestId, string Kind, Routing.Types.Error Error)>();
        var deliveries = new List<DeliveryUpdate>();
        svc.RequestRefused += (_, r) => refused.Add(r);
        svc.MessageDeliveryUpdated += (_, d) => deliveries.Add(d);

        await svc.RequestNodeInfoAsync(A, MeshtasticProtocolService.InfoRequestType.Position);
        uint requestId = LastSent(fake).Id;
        uint textId = await svc.SendTextMessageAsync("hello", 0xFFFFFFFF, 0);

        // Accepted packets say nothing.
        fake.Receive(Frame(new FromRadio { QueueStatus = new QueueStatus { Res = 0, Free = 15, Maxlen = 16, MeshPacketId = requestId } }));
        Assert.Empty(refused);
        Assert.Empty(deliveries);

        fake.Receive(Frame(new FromRadio { QueueStatus = new QueueStatus { Res = 34, Free = 16, Maxlen = 16, MeshPacketId = requestId } }));
        fake.Receive(Frame(new FromRadio { QueueStatus = new QueueStatus { Res = 34, Free = 16, Maxlen = 16, MeshPacketId = textId } }));

        Assert.Equal((A, "Position", Routing.Types.Error.NoInterface), Assert.Single(refused));
        Assert.Equal(2, deliveries.Count);
        Assert.Contains(deliveries, d => d.PacketId == textId && d.Error == Routing.Types.Error.NoInterface && !d.IsAck);
    }

    [Fact]
    public async Task A_switched_off_transmitter_is_no_failure_while_mqtt_can_carry_the_packet()
    {
        var (svc, fake) = Setup();
        fake.Receive(Frame(new FromRadio { Config = new Config { Lora = new LoRaConfig { TxEnabled = false } } }));
        fake.Receive(Frame(new FromRadio { ModuleConfig = new ModuleConfig { Mqtt = new ModuleConfig.Types.MQTTConfig { Enabled = true } } }));
        var deliveries = new List<DeliveryUpdate>();
        svc.MessageDeliveryUpdated += (_, d) => deliveries.Add(d);

        uint textId = await svc.SendTextMessageAsync("hello", 0xFFFFFFFF, 0);
        fake.Receive(Frame(new FromRadio { QueueStatus = new QueueStatus { Res = 34, Free = 16, Maxlen = 16, MeshPacketId = textId } }));

        Assert.Empty(deliveries);
    }

    [Fact]
    public async Task A_rate_limited_reaction_or_waypoint_is_reported()
    {
        var (svc, fake) = Setup();
        var refused = new List<(uint DestId, string Kind, Routing.Types.Error Error)>();
        svc.RequestRefused += (_, r) => refused.Add(r);

        await svc.SendReactionAsync("👍", 123, A, 0);
        uint reactionId = LastSent(fake).Id;
        Assert.NotEqual(0u, reactionId);
        // PhoneAPI: queueStatus with res 0, then the NAK that names the reason.
        fake.Receive(Frame(new FromRadio { QueueStatus = new QueueStatus { Res = 0, Free = 16, Maxlen = 16, MeshPacketId = reactionId } }));
        fake.Receive(Frame(RoutingNak(reactionId, Routing.Types.Error.RateLimitExceeded)));

        await svc.SendWaypointAsync(new TelemetryDatabaseService.WaypointEntry(9, "WP", "", 50, 8, null, null, 0, Me, DateTime.Now));
        uint waypointId = LastSent(fake).Id;
        fake.Receive(Frame(RoutingNak(waypointId, Routing.Types.Error.RateLimitExceeded)));

        Assert.Equal(2, refused.Count);
        Assert.Equal((A, "Reaction", Routing.Types.Error.RateLimitExceeded), refused[0]);
        Assert.Equal((0xFFFFFFFFu, "Waypoint", Routing.Types.Error.RateLimitExceeded), refused[1]);
    }

    // ── Node flags and the channel of a request ──────────────────────────────

    [Fact]
    public async Task Unmessagable_muted_and_the_node_database_channel_are_kept()
    {
        var (svc, fake) = Setup();
        const uint C = 0xC1, D = 0xD1;
        fake.Receive(Frame(Row(C, "Router C", row =>
        {
            row.User.IsUnmessagable = true;
            row.IsMuted = true;
            row.Channel = 2;
        })));
        fake.Receive(Frame(Row(D, "Node D")));

        var nodes = svc.GetKnownNodes();
        Assert.True(nodes[C].IsUnmessagable);
        Assert.True(nodes[C].IsMuted);
        Assert.Equal(2u, nodes[C].DeviceChannel);
        Assert.False(nodes[D].IsUnmessagable);
        Assert.False(nodes[D].IsMuted);
        Assert.Equal(0u, nodes[D].DeviceChannel);

        // Nothing decoded from C in this session: the request goes on the channel the device heard it on.
        await svc.RequestNodeInfoAsync(C, MeshtasticProtocolService.InfoRequestType.Position);
        Assert.Equal(2u, LastSent(fake).Channel);
        // A channel picked by the user wins, and so does one a packet of the node was decoded on.
        await svc.RequestNodeInfoAsync(C, MeshtasticProtocolService.InfoRequestType.Position, channelOverride: 1);
        Assert.Equal(1u, LastSent(fake).Channel);
        fake.Receive(Frame(Packet(C, 0xFFFFFFFF, PortNum.TextMessageApp, ByteString.CopyFromUtf8("hi"), channel: 3)));
        await svc.RequestNodeInfoAsync(C, MeshtasticProtocolService.InfoRequestType.Position);
        Assert.Equal(3u, LastSent(fake).Channel);

        // The node's own user info takes the flag back; a later NodeDB row sets it again.
        fake.Receive(Frame(Packet(C, 0xFFFFFFFF, PortNum.NodeinfoApp,
            new User { Id = "!000000c1", ShortName = "R", LongName = "Router C", IsUnmessagable = false }.ToByteString())));
        Assert.False(svc.GetKnownNodes()[C].IsUnmessagable);
        Assert.True(svc.GetKnownNodes()[C].IsMuted);          // a user packet says nothing about device flags
        fake.Receive(Frame(Packet(D, 0xFFFFFFFF, PortNum.NodeinfoApp,
            new User { Id = "!000000d1", ShortName = "N", LongName = "Node D", IsUnmessagable = true }.ToByteString())));
        Assert.True(svc.GetKnownNodes()[D].IsUnmessagable);
    }

    // ── my_info: firmware build ──────────────────────────────────────────────

    [Fact]
    public void The_firmware_build_of_my_info_is_exposed()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        Assert.Null(svc.GetFirmwareBuildInfo());
        var seen = new List<FirmwareBuildInfo>();
        svc.FirmwareBuildInfoReceived += (_, b) => seen.Add(b);

        fake.Receive(Frame(new FromRadio
        {
            MyInfo = new MyNodeInfo { MyNodeNum = Me, MinAppVersion = 30200, FirmwareEdition = FirmwareEdition.Hamvention, PioEnv = "heltec-v3" },
        }));

        var build = svc.GetFirmwareBuildInfo()!;
        Assert.Same(build, Assert.Single(seen));
        Assert.Equal(30200u, build.MinAppVersion);
        Assert.Equal("2.2.0", build.MinAppVersionText);
        Assert.False(build.RequiresNewerApp);
        Assert.True(build.IsSpecialEdition);
        Assert.Equal("heltec-v3", build.PioEnv);

        Assert.True(new FirmwareBuildInfo(FirmwareBuildInfo.ClientAppVersion + 1, FirmwareEdition.Vanilla, "").RequiresNewerApp);
        Assert.False(new FirmwareBuildInfo(0, FirmwareEdition.Vanilla, "").RequiresNewerApp);     // a locked-down node tells nothing
        Assert.False(new FirmwareBuildInfo(0, FirmwareEdition.Vanilla, "").IsSpecialEdition);
        Assert.Equal("", FirmwareBuildInfo.FormatAppVersion(0));
        Assert.Equal("1.3.41", FirmwareBuildInfo.FormatAppVersion(20341));
    }

    // ── Telemetry ────────────────────────────────────────────────────────────

    [Fact]
    public void LocalStats_keep_channel_utilisation_and_air_time()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var stats = new LocalStats { ChannelUtilization = 12.5f, AirUtilTx = 1.25f, NumPacketsRx = 40, NumPacketsTx = 7, UptimeSeconds = 900 };

        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, PortNum.TelemetryApp, new Telemetry { LocalStats = stats }.ToByteString())));

        var latest = db.GetLatestLocalStats(A)!;
        Assert.Equal(12.5f, latest.ChannelUtilization);
        Assert.Equal(1.25f, latest.AirUtilTx);
        Assert.Equal(40, latest.PacketsRx);
    }

    [Fact]
    public void An_empty_battery_is_a_reading_for_the_telemetry_event_too()
    {
        var (svc, fake) = Setup();
        var events = new List<(uint NodeId, float BatteryPercent, float Voltage)>();
        svc.DeviceTelemetryReceived += (_, e) => events.Add(e);

        // No level at all: nothing to report.
        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, PortNum.TelemetryApp,
            new Telemetry { DeviceMetrics = new DeviceMetrics { UptimeSeconds = 10 } }.ToByteString())));
        Assert.Empty(events);

        fake.Receive(Frame(Packet(A, 0xFFFFFFFF, PortNum.TelemetryApp,
            new Telemetry { DeviceMetrics = new DeviceMetrics { BatteryLevel = 0 } }.ToByteString())));

        Assert.Equal((A, 0f, 0f), Assert.Single(events));
        Assert.Equal(0f, svc.GetKnownNodes()[A].BatteryValue);
    }

    // ── Node log records ─────────────────────────────────────────────────────

    [Fact]
    public void A_log_record_reads_like_the_bluetooth_node_log()
    {
        Assert.Equal("[NODE] WARN Router: queue full",
            MeshtasticProtocolService.FormatNodeLogLine(new LogRecord { Level = LogRecord.Types.Level.Warning, Source = "Router", Message = "queue full\r\n" }));
        Assert.Equal("[NODE] LOG: hello",
            MeshtasticProtocolService.FormatNodeLogLine(new LogRecord { Message = "hello" }));

        // On the wire it is taken without disturbing the packet count or anything else.
        var (svc, fake) = Setup();
        svc.SetDebugDevice(true);
        int stale = 0;
        svc.LinkStale += (_, _) => stale++;
        fake.Receive(Frame(new FromRadio { LogRecord = new LogRecord { Level = LogRecord.Types.Level.Info, Source = "Main", Message = "Booted" } }));
        Assert.Equal(0, stale);
        Assert.Equal(2, svc.GetKnownNodes().Count);
    }
}
