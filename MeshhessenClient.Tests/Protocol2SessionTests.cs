using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using WaypointEntry = MeshhessenClient.Services.TelemetryDatabaseService.WaypointEntry;

namespace MeshhessenClient.Tests;

/// <summary>
/// Waypoint locks, the Store &amp; Forward history request and what happens around the handshake: a stale
/// config_complete, a node that restarts while the link stays up.
/// </summary>
public class Protocol2SessionTests : IDisposable
{
    private const uint Me = 0x11, A = 0xA1, B = 0xB2, Server = 0x5F;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_proto2s_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private static byte[] Frame(FromRadio fr) => Protocol2WireTests.Frame(fr);
    private static List<MeshPacket> Sent(FakeConnectionService fake) => Protocol2WireTests.SentPackets(fake);

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup(TelemetryDatabaseService db)
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        svc.SetDatabase(db);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(Protocol2WireTests.Row(A, "Node A")));
        fake.Receive(Frame(Protocol2WireTests.Row(B, "Node B")));
        return (svc, fake);
    }

    // ── Waypoint locks ───────────────────────────────────────────────────────

    private static FromRadio WaypointPacket(uint from, uint id, string name, uint lockedTo = 0, uint expire = 0) =>
        Protocol2WireTests.Packet(from, 0xFFFFFFFF, PortNum.WaypointApp, new Waypoint
        {
            Id = id, Name = name, LatitudeI = 501000000, LongitudeI = 86000000, LockedTo = lockedTo, Expire = expire,
        }.ToByteString());

    [Fact]
    public void Waypoint_lock_rule()
    {
        Assert.True(MeshtasticProtocolService.WaypointModifiableBy(null, A));
        Assert.True(MeshtasticProtocolService.WaypointModifiableBy(0, A));
        Assert.True(MeshtasticProtocolService.WaypointModifiableBy(A, A));
        Assert.False(MeshtasticProtocolService.WaypointModifiableBy(A, B));
        Assert.False(MeshtasticProtocolService.WaypointModifiableBy(A, 0));      // our own number not known yet
    }

    [Fact]
    public void A_locked_waypoint_is_only_changed_or_deleted_by_its_owner()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var received = new List<WaypointEntry>();
        var deleted = new List<uint>();
        svc.WaypointReceived += (_, w) => received.Add(w);
        svc.WaypointDeleted += (_, id) => deleted.Add(id);

        // A creates a waypoint locked to itself.
        fake.Receive(Frame(WaypointPacket(A, 100, "Base", lockedTo: A)));
        Assert.Single(received);
        Assert.Equal(A, db.GetWaypoint(100)!.LockedTo);

        // B tries: the same id with the lock taken off, with the lock moved to itself, and a delete.
        fake.Receive(Frame(WaypointPacket(B, 100, "Hijacked")));
        fake.Receive(Frame(WaypointPacket(B, 100, "Hijacked", lockedTo: B)));
        fake.Receive(Frame(WaypointPacket(B, 100, "Base", expire: 1)));
        Assert.Single(received);
        Assert.Empty(deleted);
        Assert.Equal("Base", db.GetWaypoint(100)!.Name);
        Assert.Equal(A, db.GetWaypoint(100)!.LockedTo);

        // A packet that claims a lock for somebody else than its sender is dropped even without a stored copy.
        fake.Receive(Frame(WaypointPacket(B, 101, "Fake", lockedTo: A)));
        Assert.Null(db.GetWaypoint(101));

        // The owner may do both.
        fake.Receive(Frame(WaypointPacket(A, 100, "Base moved", lockedTo: A)));
        Assert.Equal(2, received.Count);
        Assert.Equal("Base moved", db.GetWaypoint(100)!.Name);
        fake.Receive(Frame(WaypointPacket(A, 100, "Base moved", lockedTo: A, expire: 1)));
        Assert.Equal(new List<uint> { 100 }, deleted);
        Assert.Null(db.GetWaypoint(100));

        // An unlocked waypoint stays free for everybody.
        fake.Receive(Frame(WaypointPacket(A, 102, "Open")));
        fake.Receive(Frame(WaypointPacket(B, 102, "Open, renamed")));
        Assert.Equal("Open, renamed", db.GetWaypoint(102)!.Name);
    }

    [Fact]
    public async Task The_client_does_not_send_changes_of_a_waypoint_locked_to_somebody_else()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        fake.Receive(Frame(WaypointPacket(A, 200, "Theirs", lockedTo: A)));
        var theirs = db.GetWaypoint(200)!;
        int before = Sent(fake).Count;

        Assert.False(svc.CanModifyWaypoint(theirs));
        Assert.False(svc.CanModifyWaypoint(200));
        Assert.False(await svc.SendWaypointAsync(theirs with { Expire = 1 }));       // the delete the map menu sends
        Assert.False(await svc.SendWaypointAsync(theirs with { Name = "Mine now" }));
        // The window deletes its local copy first: the entry it still holds keeps the answer the same.
        db.DeleteWaypoint(200);
        Assert.False(await svc.SendWaypointAsync(theirs with { Expire = 1 }));
        // And a copy with the lock stripped does not get past the stored one.
        db.UpsertWaypoint(theirs);
        Assert.False(await svc.SendWaypointAsync(theirs with { LockedTo = null, Name = "Unlocked" }));
        Assert.Equal(before, Sent(fake).Count);

        // Our own locked waypoint goes out, with the lock on the wire.
        var mine = new WaypointEntry(201, "Mine", "", 50.1, 8.6, null, Me, 0, Me, DateTime.Now);
        Assert.True(svc.CanModifyWaypoint(mine));
        Assert.True(await svc.SendWaypointAsync(mine));
        var sent = Waypoint.Parser.ParseFrom(Sent(fake)[^1].Decoded.Payload);
        Assert.Equal(Me, sent.LockedTo);
        Assert.Equal(201u, sent.Id);

        // An unlocked one as before.
        Assert.True(svc.CanModifyWaypoint(999));
        Assert.True(await svc.SendWaypointAsync(new WaypointEntry(202, "Free", "", 50.1, 8.6, null, null, 0, Me, DateTime.Now)));
        Assert.Equal(0u, Waypoint.Parser.ParseFrom(Sent(fake)[^1].Decoded.Payload).LockedTo);
    }

    // ── Store & Forward history ──────────────────────────────────────────────

    private static FromRadio StoreForward(uint from, uint to, StoreAndForward sf, uint id = 0, uint channel = 0) =>
        Protocol2WireTests.Packet(from, to, PortNum.StoreForwardApp, sf.ToByteString(), id: id, channel: channel);

    private static StoreAndForward Heartbeat() => new()
    {
        Rr = StoreAndForward.Types.RequestResponse.RouterHeartbeat,
        Heartbeat = new StoreAndForward.Types.Heartbeat { Period = 900 },
    };

    [Fact]
    public async Task The_history_request_goes_to_the_server_that_was_heard()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var heard = new List<StoreForwardServer>();
        svc.StoreForwardServerHeard += (_, s) => heard.Add(s);

        // Nobody announced itself: nothing to ask.
        Assert.Null(svc.GetStoreForwardServer());
        Assert.Equal(StoreForwardRequestResult.NoServerKnown, await svc.RequestStoreForwardHistoryAsync());
        Assert.DoesNotContain(Sent(fake), p => p.Decoded.Portnum == PortNum.StoreForwardApp);

        fake.Receive(Frame(StoreForward(Server, 0xFFFFFFFF, Heartbeat(), channel: 1)));
        fake.Receive(Frame(StoreForward(Server, 0xFFFFFFFF, Heartbeat(), channel: 1)));
        Assert.Equal(Server, Assert.Single(heard).NodeId);
        Assert.Equal(1u, svc.GetStoreForwardServer()!.Channel);
        Assert.Null(svc.GetLastStoreForwardRequestUtc());

        Assert.Equal(StoreForwardRequestResult.Sent, await svc.RequestStoreForwardHistoryAsync());

        var sent = Sent(fake)[^1];
        Assert.Equal(Server, sent.To);
        Assert.Equal(1u, sent.Channel);
        Assert.Equal(PortNum.StoreForwardApp, sent.Decoded.Portnum);
        Assert.True(sent.WantAck);
        Assert.False(sent.Decoded.WantResponse);
        Assert.NotEqual(0u, sent.Id);
        var request = StoreAndForward.Parser.ParseFrom(sent.Decoded.Payload);
        Assert.Equal(StoreAndForward.Types.RequestResponse.ClientHistory, request.Rr);
        Assert.Equal(StoreAndForward.VariantOneofCase.History, request.VariantCase);
        Assert.Equal(MeshtasticProtocolService.DefaultHistoryWindowMinutes, request.History.Window);      // never asked before
        Assert.Equal(MeshtasticProtocolService.DefaultHistoryMaxMessages, request.History.HistoryMessages);
        Assert.NotNull(svc.GetLastStoreForwardRequestUtc());
        Assert.InRange((DateTime.UtcNow - svc.GetLastStoreForwardRequestUtc()!.Value).TotalSeconds, -2, 30);
    }

    [Fact]
    public async Task The_history_request_follows_the_module_settings_and_the_last_answer()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        fake.Receive(Frame(new FromRadio
        {
            ModuleConfig = new ModuleConfig
            {
                StoreForward = new ModuleConfig.Types.StoreForwardConfig { Enabled = true, HistoryReturnWindow = 120, HistoryReturnMax = 20 },
            },
        }));
        var announced = new List<(uint ServerId, uint Messages, uint WindowMinutes)>();
        svc.StoreForwardHistoryAnnounced += (_, a) => announced.Add(a);

        // The user names the server (no heartbeat needed).
        Assert.Equal(StoreForwardRequestResult.Sent, await svc.RequestStoreForwardHistoryAsync(Server));
        var first = StoreAndForward.Parser.ParseFrom(Sent(fake)[^1].Decoded.Payload);
        Assert.Equal(Server, Sent(fake)[^1].To);
        Assert.Equal(120u, first.History.Window);
        Assert.Equal(20u, first.History.HistoryMessages);
        Assert.Equal(0u, first.History.LastRequest);

        // The server answers: 3 messages of the last 120 minutes, its mark is 41.
        fake.Receive(Frame(StoreForward(Server, Me, new StoreAndForward
        {
            Rr = StoreAndForward.Types.RequestResponse.RouterHistory,
            History = new StoreAndForward.Types.History { HistoryMessages = 3, Window = 120 * 60000, LastRequest = 41 },
        })));
        Assert.Equal((Server, 3u, 120u), Assert.Single(announced));
        Assert.Equal(Server, svc.GetStoreForwardServer()!.NodeId);       // an answer names the server as well
        Assert.NotNull(svc.GetLastStoreForwardHistoryUtc());

        // The next request only reaches back to that answer, and returns the server's mark.
        Assert.Equal(StoreForwardRequestResult.Sent, await svc.RequestStoreForwardHistoryAsync());
        var second = StoreAndForward.Parser.ParseFrom(Sent(fake)[^1].Decoded.Payload);
        Assert.Equal(10u, second.History.Window);
        Assert.Equal(41u, second.History.LastRequest);
    }

    [Fact]
    public void History_window()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1440u, MeshtasticProtocolService.HistoryWindowMinutes(null, 0, now));
        Assert.Equal(240u, MeshtasticProtocolService.HistoryWindowMinutes(null, 240, now));
        Assert.Equal(10u, MeshtasticProtocolService.HistoryWindowMinutes(now.AddMinutes(-1), 0, now));          // at least ten minutes
        Assert.Equal(95u, MeshtasticProtocolService.HistoryWindowMinutes(now.AddMinutes(-90), 0, now));         // the gap plus a little
        Assert.Equal(1440u, MeshtasticProtocolService.HistoryWindowMinutes(now.AddDays(-3), 0, now));           // never more than the cap
        Assert.Equal(60u, MeshtasticProtocolService.HistoryWindowMinutes(now.AddDays(-3), 60, now));
        Assert.Equal(1440u, MeshtasticProtocolService.HistoryWindowMinutes(now.AddHours(2), 0, now));           // a time in the future says nothing
        Assert.Equal(5u, MeshtasticProtocolService.HistoryWindowMinutes(now.AddMinutes(-1), 5, now));           // a cap below ten minutes
    }

    [Fact]
    public void The_public_default_channel_is_recognised()
    {
        var lora = new Config.Types.LoRaConfig { ModemPreset = Config.Types.LoRaConfig.Types.ModemPreset.LongFast, UsePreset = true };
        Channel Ch(string name, params byte[] psk) => new()
        {
            Index = 0, Role = Channel.Types.Role.Primary,
            Settings = new ChannelSettings { Name = name, Psk = ByteString.CopyFrom(psk) },
        };
        Assert.True(MeshtasticProtocolService.IsPublicDefaultChannel(Ch("", 1), lora));
        Assert.True(MeshtasticProtocolService.IsPublicDefaultChannel(Ch("LongFast", 1), lora));
        Assert.False(MeshtasticProtocolService.IsPublicDefaultChannel(Ch("Hessen", 1), lora));        // a name of its own
        Assert.False(MeshtasticProtocolService.IsPublicDefaultChannel(Ch("", 2), lora));              // another key
        Assert.False(MeshtasticProtocolService.IsPublicDefaultChannel(Ch("", Enumerable.Repeat((byte)7, 32).ToArray()), lora));
        Assert.False(MeshtasticProtocolService.IsPublicDefaultChannel(null, lora));
    }

    [Fact]
    public void The_server_is_remembered_for_the_next_connection()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (first, fake) = Setup(db);
        fake.Receive(Frame(StoreForward(Server, 0xFFFFFFFF, Heartbeat(), channel: 2)));
        Assert.Equal(Server, first.GetStoreForwardServer()!.NodeId);

        // A new session with the same node.
        var (second, _) = Setup(db);
        var remembered = second.GetStoreForwardServer();
        Assert.NotNull(remembered);
        Assert.Equal((Server, 2u), (remembered!.NodeId, remembered.Channel));

        // Another node has a memory of its own.
        var otherFake = new FakeConnectionService(ConnectionType.Tcp);
        var other = new MeshtasticProtocolService(otherFake);
        other.SetDatabase(db);
        otherFake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = 0x77 } }));
        Assert.Null(other.GetStoreForwardServer());
    }

    [Fact]
    public void A_replayed_message_is_not_shown_twice()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var (svc, fake) = Setup(db);
        var messages = new List<MessageItem>();
        svc.MessageReceived += (_, m) => messages.Add(m);

        // Heard live.
        fake.Receive(Frame(Protocol2WireTests.Packet(A, 0xFFFFFFFF, PortNum.TextMessageApp, ByteString.CopyFromUtf8("first"), id: 900)));
        Assert.Single(messages);

        // The server replays it, and one we missed. A replay travels under the number of its author.
        StoreAndForward Replay(string text, uint originalId) => new()
        {
            Rr = StoreAndForward.Types.RequestResponse.RouterTextBroadcast,
            Text = ByteString.CopyFromUtf8(text),
            OriginalId = originalId,
        };
        fake.Receive(Frame(StoreForward(A, Me, Replay("first", 900), id: 5001)));
        fake.Receive(Frame(StoreForward(A, Me, Replay("second", 901), id: 5002)));
        fake.Receive(Frame(StoreForward(A, Me, Replay("second", 901), id: 5003)));       // asked twice: replayed twice

        Assert.Equal(2, messages.Count);
        Assert.Equal("second", messages[1].Message);
        Assert.Equal(901u, messages[1].Id);
        Assert.True(messages[1].IsStoreForwardReplay);
        Assert.Equal(0xFFFFFFFFu, messages[1].ToId);
        // A replayed text does not make its author a server.
        Assert.Null(svc.GetStoreForwardServer());
    }

    // ── Handshake ────────────────────────────────────────────────────────────

    private static ToRadio? ParseFramed(byte[] frame)
    {
        if (frame.Length < 4 || frame[0] != 0x94 || frame[1] != 0xC3) return null;
        try { return ToRadio.Parser.ParseFrom(frame.AsSpan(4).ToArray()); }
        catch { return null; }
    }

    private static List<uint> WantConfigIds(FakeConnectionService fake) =>
        fake.Written.ToArray().Select(ParseFramed)
            .Where(t => t?.PayloadVariantCase == ToRadio.PayloadVariantOneofCase.WantConfigId)
            .Select(t => t!.WantConfigId).ToList();

    private static async Task<List<uint>> WaitForWantConfigAsync(FakeConnectionService fake, int expectedCount)
    {
        for (int i = 0; i < 200; i++)
        {
            var ids = WantConfigIds(fake);
            if (ids.Count >= expectedCount) return ids;
            await Task.Delay(50);
        }
        return WantConfigIds(fake);
    }

    /// <summary>my_info, eight channels (a named primary with a key of its own) and config_complete.</summary>
    private static void FeedConfig(FakeConnectionService fake, uint nodeNum, uint nonce, Action? beforeComplete = null)
    {
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = nodeNum } }));
        for (int i = 0; i < 8; i++)
        {
            fake.Receive(Frame(new FromRadio
            {
                Channel = new Channel
                {
                    Index = i,
                    Role = i == 0 ? Channel.Types.Role.Primary : Channel.Types.Role.Disabled,
                    Settings = new ChannelSettings { Name = i == 0 ? "Hessen" : "", Psk = ByteString.CopyFrom(Enumerable.Repeat((byte)(i + 3), 16).ToArray()) },
                },
            }));
        }
        beforeComplete?.Invoke();
        fake.Receive(Frame(new FromRadio { ConfigCompleteId = nonce }));
    }

    private static ReconnectCarryOver Carry(uint nodeNum) => new(nodeNum, new[]
    {
        new MeshhessenClient.Models.NodeInfo { NodeId = A, Id = "!000000a1", Name = "Node A" },
    });

    [Fact]
    public async Task A_stale_config_complete_does_not_end_the_handshake()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        await fake.ConnectAsync(new TcpConnectionParameters { Hostname = "h" });

        var init = svc.InitializeAsync(Carry(Me));
        var ids = await WaitForWantConfigAsync(fake, 1);
        uint nonce = Assert.Single(ids);

        // The end of a download that was started before ours.
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(new FromRadio { ConfigCompleteId = nonce + 7 }));
        await Task.Delay(600);
        Assert.False(init.IsCompleted, "a config_complete with another id must not count");

        FeedConfig(fake, Me, nonce);
        await init.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Single(WantConfigIds(fake));
    }

    [Fact]
    public async Task A_restart_during_the_handshake_repeats_the_request_and_one_after_it_reconnects()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        await fake.ConnectAsync(new TcpConnectionParameters { Hostname = "h" });
        var stale = new List<string>();
        int rebooted = 0;
        svc.LinkStale += (_, why) => stale.Add(why);
        svc.DeviceRebooted += (_, _) => rebooted++;

        // The boot message of a device that restarted when the port was opened: nothing was asked yet.
        fake.Receive(Frame(new FromRadio { Rebooted = true }));
        Assert.Empty(stale);
        Assert.Empty(WantConfigIds(fake));

        var init = svc.InitializeAsync(Carry(Me));
        var ids = await WaitForWantConfigAsync(fake, 1);
        Assert.Single(ids);

        // The device was still booting when our request arrived, and says so now.
        fake.Receive(Frame(new FromRadio { Rebooted = true }));
        ids = await WaitForWantConfigAsync(fake, 2);
        Assert.Equal(2, ids.Count);
        Assert.Equal(MeshtasticProtocolService.WantConfigOnlyNonce, ids[1]);      // the same kind of request again
        Assert.Empty(stale);

        FeedConfig(fake, Me, ids[1]);
        await init.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Empty(stale);

        // Connected and running: a restart now means the session is gone.
        fake.Receive(Frame(new FromRadio { Rebooted = true }));
        Assert.Contains("rebooted", Assert.Single(stale));
        Assert.Equal(2, WantConfigIds(fake).Count);            // no handshake in place: the window reconnects
        Assert.Equal(3, rebooted);
    }

    [Fact]
    public async Task After_the_handshake_the_known_server_is_asked_for_history()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake) { StoreForwardAutoDelay = TimeSpan.Zero };
        svc.SetDatabase(db);
        await fake.ConnectAsync(new TcpConnectionParameters { Hostname = "h" });

        var init = svc.InitializeAsync(Carry(Me));
        var ids = await WaitForWantConfigAsync(fake, 1);
        FeedConfig(fake, Me, ids[0], beforeComplete: () =>
        {
            fake.Receive(Frame(new FromRadio
            {
                ModuleConfig = new ModuleConfig { StoreForward = new ModuleConfig.Types.StoreForwardConfig { Enabled = true } },
            }));
            // A heartbeat from the backlog the node hands over while connecting.
            fake.Receive(Frame(StoreForward(Server, 0xFFFFFFFF, Heartbeat())));
        });
        await init.WaitAsync(TimeSpan.FromSeconds(15));

        MeshPacket? request = null;
        for (int i = 0; i < 100 && request == null; i++)
        {
            request = Sent(fake).FirstOrDefault(p => p.Decoded.Portnum == PortNum.StoreForwardApp);
            if (request == null) await Task.Delay(50);
        }
        Assert.NotNull(request);
        Assert.Equal(Server, request!.To);
        Assert.Equal(StoreAndForward.Types.RequestResponse.ClientHistory, StoreAndForward.Parser.ParseFrom(request.Decoded.Payload).Rr);
    }

    [Fact]
    public async Task No_automatic_history_request_without_the_module_or_on_the_public_channel()
    {
        using var db = new TelemetryDatabaseService(_dbPath);

        // Store & Forward is off on our node.
        var fakeOff = new FakeConnectionService(ConnectionType.Tcp);
        var off = new MeshtasticProtocolService(fakeOff) { StoreForwardAutoDelay = TimeSpan.Zero };
        off.SetDatabase(db);
        await fakeOff.ConnectAsync(new TcpConnectionParameters { Hostname = "h" });
        var initOff = off.InitializeAsync(Carry(Me));
        var idsOff = await WaitForWantConfigAsync(fakeOff, 1);
        FeedConfig(fakeOff, Me, idsOff[0], beforeComplete: () => fakeOff.Receive(Frame(StoreForward(Server, 0xFFFFFFFF, Heartbeat()))));
        await initOff.WaitAsync(TimeSpan.FromSeconds(15));

        // On, but the primary channel is the public default one, where a server refuses history.
        var fakePublic = new FakeConnectionService(ConnectionType.Tcp);
        var onPublic = new MeshtasticProtocolService(fakePublic) { StoreForwardAutoDelay = TimeSpan.Zero };
        onPublic.SetDatabase(db);
        await fakePublic.ConnectAsync(new TcpConnectionParameters { Hostname = "h" });
        var initPublic = onPublic.InitializeAsync(Carry(Me));
        var idsPublic = await WaitForWantConfigAsync(fakePublic, 1);
        FeedConfig(fakePublic, Me, idsPublic[0], beforeComplete: () =>
        {
            fakePublic.Receive(Frame(new FromRadio
            {
                ModuleConfig = new ModuleConfig { StoreForward = new ModuleConfig.Types.StoreForwardConfig { Enabled = true } },
            }));
            fakePublic.Receive(Frame(new FromRadio
            {
                Channel = new Channel
                {
                    Index = 0, Role = Channel.Types.Role.Primary,
                    Settings = new ChannelSettings { Psk = ByteString.CopyFrom(new byte[] { 1 }) },
                },
            }));
            fakePublic.Receive(Frame(StoreForward(Server, 0xFFFFFFFF, Heartbeat())));
        });
        await initPublic.WaitAsync(TimeSpan.FromSeconds(15));

        await Task.Delay(1000);
        Assert.DoesNotContain(Sent(fakeOff), p => p.Decoded.Portnum == PortNum.StoreForwardApp);
        Assert.DoesNotContain(Sent(fakePublic), p => p.Decoded.Portnum == PortNum.StoreForwardApp);

        // Asked for by hand it goes out all the same: the server's answer tells the user why not.
        Assert.Equal(StoreForwardRequestResult.Sent, await onPublic.RequestStoreForwardHistoryAsync());
    }
}
