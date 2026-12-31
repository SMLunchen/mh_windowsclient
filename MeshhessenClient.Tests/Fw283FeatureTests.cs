using System.Reflection;
using System.Windows.Input;
using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;
using ProtoNodeInfo = Meshtastic.Protobufs.NodeInfo;

namespace MeshhessenClient.Tests;

/// <summary>
/// Follow-ups to firmware 2.8.3 / 2.8.4: the battery column (external power, no reset by a NodeInfo packet),
/// the header battery text, signed packets, the display mirror's request/answer and remote control, confirmed
/// remote-admin writes and the official meshtasticd MSI.
/// </summary>
public class Fw283FeatureTests : IDisposable
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private const uint Me = 0x11, A = 0xA1;
    private readonly string _msgPath = Path.Combine(Path.GetTempPath(), $"mh_fw283_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        TestDb.Release(_msgPath);
        try { File.Delete(_msgPath); } catch { /* best effort */ }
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

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        return (svc, fake);
    }

    private static FromRadio Row(uint num, DeviceMetrics? metrics = null, bool signs = false) => new()
    {
        NodeInfo = new ProtoNodeInfo
        {
            Num = num, User = new User { Id = $"!{num:x8}", ShortName = "TST", LongName = "Test node" },
            DeviceMetrics = metrics, HasXeddsaSigned = signs,
        },
    };

    private static FromRadio Packet(uint from, PortNum port, ByteString payload, bool signed = false) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = 0xFFFFFFFF, Id = (uint)Random.Shared.Next(1, int.MaxValue), HopStart = 3, HopLimit = 3,
            RxSnr = 6f, RxRssi = -88, XeddsaSigned = signed,
            Decoded = new Data { Portnum = port, Payload = payload },
        },
    };

    private static MeshPacket LastSent(FakeConnectionService fake) =>
        ToRadio.Parser.ParseFrom(fake.Written[^1].AsSpan(4).ToArray()).Packet;

    private static FromRadio RoutingReply(uint from, uint requestId, Routing.Types.Error error) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = Me, Id = 555,
            Decoded = new Data
            {
                Portnum = PortNum.RoutingApp, RequestId = requestId,
                Payload = new Routing { ErrorReason = error }.ToByteString(),
            },
        },
    };

    // ── Battery ──────────────────────────────────────────────────────────────

    [Fact]
    public void Battery_text_comes_from_the_level_and_shows_external_power_as_a_plug()
    {
        Assert.Equal("-", new ModelNodeInfo().Battery);
        Assert.Equal("87%", new ModelNodeInfo { BatteryValue = 87f }.Battery);
        Assert.Equal("0%", new ModelNodeInfo { BatteryValue = 0f }.Battery);
        var powered = new ModelNodeInfo { BatteryValue = 101f };          // firmware: plugged in / no battery
        Assert.Equal("🔌", powered.Battery);
        Assert.True(powered.IsPowered);
    }

    [Fact]
    public void Header_battery_text_and_warning_colour()
    {
        Assert.Equal($"🔌 {4.1f:F2} V", BatteryDisplay.HeaderText(101f, 4.1f));   // on the plug: the voltage, issue #132
        Assert.Equal("🔌", BatteryDisplay.HeaderText(101f, null));
        Assert.Equal("🔋 87 %", BatteryDisplay.HeaderText(87f, null));
        Assert.Equal(string.Empty, BatteryDisplay.HeaderText(null, null));
        Assert.StartsWith("🔋 3", BatteryDisplay.HeaderText(null, 3.98f));  // only a voltage is known
        Assert.Equal(string.Empty, BatteryDisplay.WarnColorHex(101f));
        Assert.Equal(string.Empty, BatteryDisplay.WarnColorHex(80f));
        Assert.Equal("#FFC107", BatteryDisplay.WarnColorHex(35f));
        Assert.Equal("#F44336", BatteryDisplay.WarnColorHex(12f));
    }

    [Fact]
    public void Nodedb_row_sets_the_battery_only_from_what_it_carries()
    {
        var (svc, fake) = Setup();
        fake.Receive(Frame(Row(A, new DeviceMetrics { BatteryLevel = 101, Voltage = 4.12f })));
        var node = svc.GetKnownNodes()[A];
        Assert.Equal("🔌", node.Battery);                                 // was shown as "101%"
        Assert.Equal(4.12f, node.BatteryVoltage);

        const uint B = 0xB2;
        fake.Receive(Frame(Row(B, new DeviceMetrics { ChannelUtilization = 3.5f })));   // metrics without a battery level
        Assert.Equal("-", svc.GetKnownNodes()[B].Battery);                // was "0%"
        Assert.False(svc.GetKnownNodes()[B].HasBattery);
    }

    [Fact]
    public void A_nodeinfo_packet_no_longer_resets_the_battery()
    {
        var (svc, fake) = Setup();
        fake.Receive(Frame(Row(A)));
        fake.Receive(Frame(Packet(A, PortNum.TelemetryApp,
            new Telemetry { DeviceMetrics = new DeviceMetrics { BatteryLevel = 55, Voltage = 3.9f } }.ToByteString())));
        Assert.Equal("55%", svc.GetKnownNodes()[A].Battery);

        fake.Receive(Frame(Packet(A, PortNum.NodeinfoApp,
            new User { Id = "!000000a1", ShortName = "TST", LongName = "Test node" }.ToByteString())));
        fake.Receive(Frame(Row(A)));                                      // a NodeDB row without metrics either
        Assert.Equal("55%", svc.GetKnownNodes()[A].Battery);
        Assert.Equal(3.9f, svc.GetKnownNodes()[A].BatteryVoltage);
    }

    [Fact]
    public void Battery_sorts_by_level_with_external_power_on_top()
    {
        var powered = new ModelNodeInfo { BatteryValue = 101f };
        var full = new ModelNodeInfo { BatteryValue = 100f };
        var unknown = new ModelNodeInfo();
        Assert.Equal(0, NodeSortKeys.BatteryGroup(powered));
        Assert.Equal(1, NodeSortKeys.BatteryGroup(unknown));
        Assert.True(NodeSortKeys.BatteryKey(powered) > NodeSortKeys.BatteryKey(full));
    }

    // ── Signed packets ───────────────────────────────────────────────────────

    [Fact]
    public void A_verified_signature_marks_the_message_and_the_node()
    {
        var (svc, fake) = Setup();
        fake.Receive(Frame(Row(A)));
        var messages = new List<MessageItem>();
        svc.MessageReceived += (_, m) => messages.Add(m);

        fake.Receive(Frame(Packet(A, PortNum.TextMessageApp, ByteString.CopyFromUtf8("plain"))));
        fake.Receive(Frame(Packet(A, PortNum.TextMessageApp, ByteString.CopyFromUtf8("signed"), signed: true)));

        Assert.Equal(2, messages.Count);
        Assert.False(messages[0].IsSigned);
        Assert.Equal(string.Empty, messages[0].SignedTooltip);
        Assert.True(messages[1].IsSigned);
        Assert.True(svc.GetKnownNodes()[A].SignsPackets);                 // sticky, like the firmware's own bit
        Assert.Contains("🔏", svc.GetKnownNodes()[A].PkiKeyIcon);
    }

    [Fact]
    public void The_device_flag_marks_a_signer_and_a_later_row_does_not_unmark_it()
    {
        var (svc, fake) = Setup();
        fake.Receive(Frame(Row(A, signs: true)));
        Assert.True(svc.GetKnownNodes()[A].SignsPackets);
        fake.Receive(Frame(Row(A, signs: false)));
        Assert.True(svc.GetKnownNodes()[A].SignsPackets);
    }

    [Fact]
    public void The_signed_flag_survives_the_message_database()
    {
        var db = new MessageDatabaseService(_msgPath);
        db.Insert(new MessageItem { Id = 1, FromId = A, Message = "signed", IsSigned = true }, 0, "LongFast");
        db.Insert(new MessageItem { Id = 2, FromId = A, Message = "plain" }, 0, "LongFast");
        var rows = db.LoadSince(0);
        Assert.True(rows.Single(r => r.PacketId == 1).IsSigned);
        Assert.False(rows.Single(r => r.PacketId == 2).IsSigned);
    }

    // ── Display mirror ───────────────────────────────────────────────────────

    private static void GiveSessionKey(MeshtasticProtocolService svc) =>
        typeof(MeshtasticProtocolService)
            .GetField("_sessionPasskey", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(svc, new byte[] { 1, 2, 3, 4 });

    [Fact]
    public async Task Mirror_request_asks_for_an_answer_and_reports_the_refusal()
    {
        var (svc, fake) = Setup();
        GiveSessionKey(svc);
        int before = fake.Written.Count;

        var pending = svc.SetDisplayMirrorAsync(true, TimeSpan.FromSeconds(5));
        SpinWait.SpinUntil(() => fake.Written.Count > before, TimeSpan.FromSeconds(2));
        var sent = LastSent(fake);
        Assert.True(sent.WantAck);                                        // PhoneAPI only answers want_ack + id
        Assert.NotEqual(0u, sent.Id);
        Assert.Equal(Me, sent.To);                                        // …and only a packet addressed to the node itself
        Assert.True(AdminMessage.Parser.ParseFrom(sent.Decoded.Payload).SetDisplayMirror);

        fake.Receive(Frame(RoutingReply(Me, sent.Id, Routing.Types.Error.NoResponse)));   // every mirror slot taken
        var outcome = await pending;
        Assert.True(outcome.IsNak);
        Assert.Equal(Routing.Types.Error.NoResponse, outcome.Error);
    }

    [Fact]
    public async Task Mirror_request_without_any_answer_times_out_and_an_ack_confirms()
    {
        var (svc, fake) = Setup();
        GiveSessionKey(svc);
        var silent = await svc.RequestDisplayFrameAsync(TimeSpan.FromMilliseconds(80));
        Assert.True(silent.TimedOut);                                     // older firmware / locked device

        int before = fake.Written.Count;
        var pending = svc.SetDisplayMirrorAsync(false, TimeSpan.FromSeconds(5));
        SpinWait.SpinUntil(() => fake.Written.Count > before, TimeSpan.FromSeconds(2));
        fake.Receive(Frame(RoutingReply(Me, LastSent(fake).Id, Routing.Types.Error.None)));
        Assert.True((await pending).IsAck);
    }

    [Fact]
    public void Keys_map_to_the_firmwares_input_events()
    {
        Assert.Equal(17u, DisplayMirrorInput.NavigationEvent(Key.Up));
        Assert.Equal(18u, DisplayMirrorInput.NavigationEvent(Key.Down));
        Assert.Equal(19u, DisplayMirrorInput.NavigationEvent(Key.Left));
        Assert.Equal(20u, DisplayMirrorInput.NavigationEvent(Key.Right));
        Assert.Equal(10u, DisplayMirrorInput.NavigationEvent(Key.Enter));    // SELECT
        Assert.Equal(27u, DisplayMirrorInput.NavigationEvent(Key.Escape));   // BACK
        Assert.Null(DisplayMirrorInput.NavigationEvent(Key.A));
        Assert.Equal(8u, DisplayMirrorInput.ControlChar(Key.Back));
        Assert.Equal(9u, DisplayMirrorInput.ControlChar(Key.Tab));
        Assert.Null(DisplayMirrorInput.ControlChar(Key.Enter));
        Assert.Equal(new uint[] { 'A', 0xE4, 0x1F600 }, DisplayMirrorInput.CodePoints("Aä\r\b😀").ToArray());
    }

    [Fact]
    public void A_click_on_the_scaled_image_becomes_panel_coordinates()
    {
        Assert.Equal((64u, 32u), DisplayMirrorInput.ToPanel(320, 160, 640, 320, 128, 64));
        Assert.Equal((127u, 63u), DisplayMirrorInput.ToPanel(640, 320, 640, 320, 128, 64));   // clamped to the panel
        Assert.Equal((0u, 0u), DisplayMirrorInput.ToPanel(-5, -5, 640, 320, 128, 64));
        Assert.Null(DisplayMirrorInput.ToPanel(10, 10, 0, 0, 128, 64));                        // no image yet
    }

    [Fact]
    public async Task Remote_input_goes_out_as_send_input_event_to_the_own_node()
    {
        var (svc, fake) = Setup();
        GiveSessionKey(svc);
        await svc.SendInputEventAsync(MeshtasticProtocolService.InputUserPress, touchX: 35, touchY: 105);
        var sent = LastSent(fake);
        var input = AdminMessage.Parser.ParseFrom(sent.Decoded.Payload).SendInputEvent;
        Assert.Equal(Me, sent.To);
        Assert.Equal((28u, 0u, 35u, 105u), (input.EventCode, input.KbChar, input.TouchX, input.TouchY));

        var typed = MeshtasticProtocolService.BuildInputEvent(MeshtasticProtocolService.InputAnyKey, kbChar: 'x').SendInputEvent;
        Assert.Equal((0xFFu, (uint)'x'), (typed.EventCode, typed.KbChar));
    }

    // ── Remote admin: confirmed writes ───────────────────────────────────────

    [Fact]
    public async Task A_remote_write_reports_the_targets_refusal_with_its_reason()
    {
        var (svc, fake) = Setup();
        int before = fake.Written.Count;
        var pending = svc.SendRemoteAdminWriteConfirmedAsync(A, new AdminMessage { BeginEditSettings = true }, TimeSpan.FromSeconds(5));
        SpinWait.SpinUntil(() => fake.Written.Count > before, TimeSpan.FromSeconds(2));
        var sent = LastSent(fake);
        Assert.True(sent.WantAck);

        fake.Receive(Frame(RoutingReply(Me, sent.Id, Routing.Types.Error.None)));               // a relay's implicit ack
        await Task.Delay(50);
        Assert.False(pending.IsCompleted);                                                       // …is not the target's answer
        fake.Receive(Frame(RoutingReply(A, sent.Id, Routing.Types.Error.AdminBadSessionKey)));
        var outcome = await pending;
        Assert.True(outcome.IsNak);
        Assert.Equal(Routing.Types.Error.AdminBadSessionKey, outcome.Error);
    }

    [Fact]
    public async Task Tracked_writes_can_be_judged_together_afterwards()
    {
        var (svc, fake) = Setup();
        var first = await svc.SendRemoteAdminWriteTrackedAsync(A, new AdminMessage { BeginEditSettings = true }, TimeSpan.FromSeconds(5));
        uint firstId = LastSent(fake).Id;
        var second = await svc.SendRemoteAdminWriteTrackedAsync(A, new AdminMessage { CommitEditSettings = true }, TimeSpan.FromMilliseconds(150));
        Assert.False(first.IsCompleted);

        fake.Receive(Frame(RoutingReply(A, firstId, Routing.Types.Error.None)));
        var outcomes = await Task.WhenAll(first, second);
        Assert.True(outcomes[0].IsAck);
        Assert.True(outcomes[1].TimedOut);                                // nothing came for the commit
        Assert.Equal("no answer", outcomes[1].ToString());
    }

    [Fact]
    public void Only_firmware_2_8_3_and_newer_naks_a_refused_write()
    {
        Assert.False(FirmwareCaps.NaksRefusedAdminWrites("2.8.2.d5f1619"));
        Assert.True(FirmwareCaps.NaksRefusedAdminWrites("2.8.3.65961e2"));
        Assert.True(FirmwareCaps.NaksRefusedAdminWrites("2.9.0"));
        Assert.False(FirmwareCaps.NaksRefusedAdminWrites(null));
        Assert.True(FirmwareCaps.AtLeast("2.8.3", 2, 8, 3));
        Assert.False(FirmwareCaps.AtLeast("2.7.26", 2, 8, 0));
    }

    // ── MeshStick ────────────────────────────────────────────────────────────

    [Fact]
    public void The_official_2_8_3_release_lists_its_windows_msi()
    {
        // Asset names of meshtastic/firmware release v2.8.3.65961e2 (the first to attach the MSI).
        const string json = """
        [
          { "tag_name": "v2.8.3.65961e2", "draft": false, "prerelease": true, "published_at": "2026-11-30T00:54:48Z",
            "assets": [
              { "name": "firmware-esp32s3-2.8.3.65961e2.zip", "browser_download_url": "https://example.invalid/a.zip", "size": 1 },
              { "name": "meshtasticd-2.8.3-x64.msi", "browser_download_url": "https://example.invalid/meshtasticd-2.8.3-x64.msi", "size": 12345678 },
              { "name": "meshtasticd-2.8.3.36561.local65961e2-src.zip", "browser_download_url": "https://example.invalid/src.zip", "size": 2 }
            ] },
          { "tag_name": "v2.8.2.d5f1619", "draft": false, "prerelease": true, "published_at": "2026-11-03T00:00:00Z",
            "assets": [ { "name": "firmware-esp32s3-2.8.2.d5f1619.zip", "browser_download_url": "https://example.invalid/b.zip", "size": 1 } ] }
        ]
        """;
        var releases = Services.MeshStick.MeshtasticdReleases.ParseGitHubReleases(json, "meshtastic/firmware", "Meshtastic");
        var msi = Assert.Single(releases);
        Assert.Equal("2.8.3", msi.Version);
        Assert.Equal("meshtasticd-2.8.3-x64.msi", msi.AssetName);
    }
}
