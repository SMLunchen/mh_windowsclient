using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using MeshhessenClient.Services.Firmware;
using Meshtastic.Protobufs;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;
using NoticeType = Meshtastic.Protobufs.ClientNotification.Types.NotificationType;
using ProtoNodeInfo = Meshtastic.Protobufs.NodeInfo;
using VerifyMessage = Meshtastic.Protobufs.KeyVerificationAdmin.Types.MessageType;

namespace MeshhessenClient.Tests;

/// <summary>
/// The remaining open items after firmware 2.8.3 / 2.8.4: bootloader version and BLE address in the firmware
/// assistant (meshtastic/design#172), the key verification dialog's protocol side, the automation marker,
/// deprecated modem presets and Store &amp; Forward replays with their duplicate filter.
/// </summary>
public class Fw284FollowupTests : IDisposable
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private const uint Me = 0x11, A = 0xA1, Router = 0x5F;
    private static readonly string RepoRoot = FindRepoRoot();
    private readonly string _msgPath = Path.Combine(Path.GetTempPath(), $"mh_fw284_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_msgPath); } catch { /* best effort */ }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static Dictionary<string, string> Strings(string resourceFile)
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "MeshhessenClient", "Resources", resourceFile));
        return Regex.Matches(text, @"<sys:String x:Key=""([A-Za-z0-9_]+)"">(.*?)</sys:String>", RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[1].Value, m => System.Net.WebUtility.HtmlDecode(m.Groups[2].Value));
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

    private static MeshPacket LastSent(FakeConnectionService fake) =>
        ToRadio.Parser.ParseFrom(fake.Written[^1].AsSpan(4).ToArray()).Packet;

    private static FromRadio Text(uint from, uint id, string text, uint to = 0xFFFFFFFF, uint? bitfield = null)
    {
        var data = new Data { Portnum = PortNum.TextMessageApp, Payload = ByteString.CopyFromUtf8(text) };
        if (bitfield is { } bits) data.Bitfield = bits;
        return new FromRadio
        {
            Packet = new MeshPacket { From = from, To = to, Id = id, HopStart = 3, HopLimit = 3, Decoded = data },
        };
    }

    private static FromRadio Replay(uint from, uint headerId, uint originalId, string text, bool broadcast = true) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = Me, Id = headerId, HopStart = 3, HopLimit = 2,
            Decoded = new Data
            {
                Portnum = PortNum.StoreForwardApp,
                Payload = new StoreAndForward
                {
                    Rr = broadcast
                        ? StoreAndForward.Types.RequestResponse.RouterTextBroadcast
                        : StoreAndForward.Types.RequestResponse.RouterTextDirect,
                    Text = ByteString.CopyFromUtf8(text),
                    OriginalId = originalId,
                }.ToByteString(),
            },
        },
    };

    // ── Bootloader version (design#172) ──────────────────────────────────────

    [Fact]
    public void Bootloader_version_decodes_the_packed_value_and_treats_zero_as_not_reported()
    {
        Assert.Null(BootloaderStatus.Decode(0));
        Assert.Equal(new Version(2, 6, 0), BootloaderStatus.Decode(0x020600));
        Assert.Equal(new Version(0, 9, 2), BootloaderStatus.Decode(0x000902));
        Assert.Equal(new Version(255, 255, 255), BootloaderStatus.Decode(0xFFFFFF));
        Assert.Null(BootloaderStatus.Decode(0x01000000));                 // a major past one byte is no version
        Assert.Null(BootloaderStatus.From(0, "2.6.3"));                   // no row for ESP32 or older firmware
    }

    [Fact]
    public void Bootloader_latest_release_must_be_a_plain_version()
    {
        Assert.Equal(new Version(2, 6, 3), BootloaderStatus.ParsePlain("2.6.3"));
        Assert.Equal(new Version(2, 6, 3), BootloaderStatus.ParsePlain(" 2.6.3 "));
        Assert.Null(BootloaderStatus.ParsePlain("0.9.2-OTAFIX2.5"));
        Assert.Null(BootloaderStatus.ParsePlain("v2.6.3"));
        Assert.Null(BootloaderStatus.ParsePlain("2.6"));
        Assert.Null(BootloaderStatus.ParsePlain(""));
        Assert.Null(BootloaderStatus.ParsePlain(null));
    }

    [Fact]
    public void Bootloader_status_offers_an_upgrade_only_for_an_older_bootloader()
    {
        var current = BootloaderStatus.From(0x020603, "2.6.3")!;
        Assert.True(current.IsCurrent);
        Assert.False(current.UpgradeOffered);
        Assert.False(current.MayPredateFirstNumbered);

        var newer = BootloaderStatus.From(0x020700, "2.6.3")!;            // ahead of the published release
        Assert.True(newer.IsCurrent);
        Assert.False(newer.UpgradeOffered);

        var older = BootloaderStatus.From(0x020600, "2.6.3")!;
        Assert.False(older.IsCurrent);
        Assert.True(older.UpgradeOffered);
        Assert.False(older.MayPredateFirstNumbered);                      // 2.6.0 can take a Bluetooth update

        var shared = BootloaderStatus.From(0x000902, "2.6.3")!;           // stock Adafruit or any OTAFIX build
        Assert.True(shared.OlderThanFirstNumbered);
        Assert.Null(shared.InstalledText);
        Assert.True(shared.UpgradeOffered);
        Assert.True(shared.MayPredateFirstNumbered);

        var vendor = BootloaderStatus.From(0x000601, "2.6.3")!;           // another version below 2.6.0
        Assert.Equal("0.6.1", vendor.InstalledText);
        Assert.True(vendor.UpgradeOffered);
        Assert.True(vendor.MayPredateFirstNumbered);

        var noLatest = BootloaderStatus.From(0x020600, "0.9.2-OTAFIX2.5")!;
        Assert.Null(noLatest.Latest);
        Assert.False(noLatest.IsCurrent);
        Assert.False(noLatest.UpgradeOffered);                            // nothing to compare against
    }

    [Theory]
    [InlineData("Strings.de.xaml")]
    [InlineData("Strings.en.xaml")]
    public void Bootloader_row_text_never_names_a_version_for_the_shared_reading(string file)
    {
        var strings = Strings(file);
        string Lookup(string key) => strings[key];

        var older = BootloaderStatus.From(0x020600, "2.6.3")!.Describe(Lookup);
        Assert.StartsWith("2.6.0", older);
        Assert.Contains("2.6.3", older);

        var shared = BootloaderStatus.From(0x000902, "2.6.3")!.Describe(Lookup);
        Assert.DoesNotContain("0.9.2", shared);
        Assert.Contains("2.6.0", shared);                                 // "older than 2.6.0"
        Assert.Contains("2.6.3", shared);

        var current = BootloaderStatus.From(0x020603, "2.6.3")!.Describe(Lookup);
        Assert.NotEqual(BootloaderStatus.From(0x020600, "2.6.3")!.Describe(Lookup).Replace("2.6.0", "2.6.3"), current);

        Assert.Equal("2.6.0", BootloaderStatus.From(0x020600, "not-a-version")!.Describe(Lookup));
        Assert.DoesNotContain("0.9.2", BootloaderStatus.From(0x000902, null)!.Describe(Lookup));
    }

    [Fact]
    public void Bootloader_release_tag_is_read_from_the_maintenance_manifest()
    {
        const string manifest = """
            {"manifestVersion":1,"otafixReleaseTag":"2.6.3",
             "otafixBase":"https://github.com/meshtastic/nRF52_Bootloader/releases/download/2.6.3","erase":{}}
            """;
        Assert.Equal("2.6.3", BootloaderStatus.ParseOtafixReleaseTag(manifest));
        Assert.Null(BootloaderStatus.ParseOtafixReleaseTag("""{"manifestVersion":1}"""));
        Assert.Null(BootloaderStatus.ParseOtafixReleaseTag("""{"otafixReleaseTag":263}"""));
        Assert.Null(BootloaderStatus.ParseOtafixReleaseTag("<html>gateway timeout</html>"));
        Assert.Null(BootloaderStatus.ParseOtafixReleaseTag("[]"));
        Assert.Null(BootloaderStatus.ParseOtafixReleaseTag(null));
    }

    [Fact]
    public void Catalog_carries_no_bootloader_tag_unless_one_was_read()
    {
        var catalog = new FirmwareCatalog(Array.Empty<DeviceHardware>(), Array.Empty<FirmwareRelease>(), true, null, "no cache");
        Assert.Null(catalog.BootloaderReleaseTag);
    }

    [Fact]
    public void Reported_ble_address_parses_like_the_firmware_formats_it()
    {
        Assert.True(BleAddress.TryParse("AA:BB:CC:DD:EE:FF", out var address));
        Assert.Equal(0xAABBCCDDEEFFUL, address);
        Assert.Equal("AA:BB:CC:DD:EE:FF", BleAddress.Format(address));
        Assert.True(BleAddress.TryParse("aa-bb-cc-dd-ee-0f", out var lower));
        Assert.Equal(0xAABBCCDDEE0FUL, lower);

        foreach (var bad in new[] { "", "   ", null, "AA:BB:CC:DD:EE", "AA:BB:CC:DD:EE:FF:00", "ZZ:BB:CC:DD:EE:FF",
                                    "00:00:00:00:00:00", "FF:FF:FF:FF:FF:FF" })
            Assert.False(BleAddress.TryParse(bad, out _), bad ?? "null");
    }

    [Fact]
    public void Device_metadata_exposes_bootloader_version_and_ble_address()
    {
        var (svc, fake) = Setup();
        fake.Receive(Frame(new FromRadio
        {
            Metadata = new DeviceMetadata
            {
                FirmwareVersion = "2.8.4.abc1234", HwModel = HardwareModel.Rak4631, HasBluetooth = true,
                BootloaderVersion = 0x020601, BleAddress = "E1:22:33:44:55:66",
            },
        }));
        var meta = svc.GetDeviceMetadata()!;
        Assert.Equal("2.6.1", BootloaderStatus.From(meta.BootloaderVersion, "2.6.3")!.InstalledText);
        Assert.True(BleAddress.TryParse(meta.BleAddress, out var address));
        Assert.Equal(0xE12233445566UL, address);
    }

    // ── Key verification ─────────────────────────────────────────────────────

    private static byte[] Key(byte seed) => Enumerable.Range(0, 32).Select(i => (byte)(seed + i)).ToArray();

    [Fact]
    public void Verification_hashes_follow_the_firmware_byte_order()
    {
        const uint number = 123_456;
        const ulong nonce = 0x1122334455667788UL;
        byte[] keyA = Key(1), keyB = Key(100);

        // securityNumber, nonce, initiator, responder as little-endian memory images, then both keys.
        var image = new List<byte>();
        image.AddRange(BitConverter.GetBytes(number));
        image.AddRange(BitConverter.GetBytes(nonce));
        image.AddRange(BitConverter.GetBytes(Me));
        image.AddRange(BitConverter.GetBytes(A));
        image.AddRange(keyA);
        image.AddRange(keyB);
        Assert.True(BitConverter.IsLittleEndian);
        var expected1 = SHA256.HashData(image.ToArray());

        var hash1 = KeyVerificationCode.Hash1(number, nonce, Me, A, keyA, keyB);
        Assert.Equal(expected1, hash1);
        Assert.Equal(SHA256.HashData(BitConverter.GetBytes(nonce).Concat(expected1).ToArray()),
            KeyVerificationCode.Hash2(nonce, hash1));

        // Either side derives the same code; a swapped key or a wrong number gives another one.
        var code = KeyVerificationCode.ForInitiator(number, nonce, Me, A, keyA, keyB)!;
        Assert.Equal(KeyVerificationCode.FromHash1(hash1), code);
        Assert.True(KeyVerificationCode.IsCode(code));
        Assert.NotEqual(code, KeyVerificationCode.ForInitiator(number, nonce, Me, A, keyB, keyA));
        Assert.NotEqual(code, KeyVerificationCode.ForInitiator(number + 1, nonce, Me, A, keyA, keyB));
        Assert.Null(KeyVerificationCode.ForInitiator(number, nonce, Me, A, keyA, null));
        Assert.Null(KeyVerificationCode.ForInitiator(number, nonce, Me, A, new byte[31], keyB));
    }

    [Fact]
    public void Verification_code_uses_six_bits_of_bytes_0_to_3_and_5_to_8()
    {
        var hash1 = new byte[32];
        new byte[] { 0x00, 0x04, 0xFC, 0xFF, 0xAA, 0x08, 0x10, 0x80, 0x7C }.CopyTo(hash1, 0);
        Assert.Equal("01oo 24PO", KeyVerificationCode.FromHash1(hash1));  // byte 4 (0xAA) is skipped

        Assert.True(KeyVerificationCode.IsCode("01oo 24PO"));
        Assert.False(KeyVerificationCode.IsCode("01oo24PO"));
        Assert.False(KeyVerificationCode.IsCode("01oo 24Pz"));            // 'z' is beyond 48 + 63
        Assert.False(KeyVerificationCode.IsCode(""));
        Assert.False(KeyVerificationCode.IsCode(null));
    }

    [Fact]
    public void Verification_code_is_read_from_the_responders_notice_text()
    {
        Assert.Equal("01oo 24PO", KeyVerificationCode.FromNoticeText(
            "Final confirmation for incoming manual key verification Verification: \n01oo 24PO"));
        Assert.Null(KeyVerificationCode.FromNoticeText("Final confirmation for outgoing manual key verification "));
        Assert.Null(KeyVerificationCode.FromNoticeText("Verification: \n01o"));
        Assert.Null(KeyVerificationCode.FromNoticeText(null));
    }

    [Fact]
    public void Security_number_is_shown_and_parsed_in_two_groups()
    {
        Assert.Equal("001 234", KeyVerificationCode.FormatNumber(1234));
        Assert.Equal("999 999", KeyVerificationCode.FormatNumber(999_999));
        Assert.True(KeyVerificationCode.TryParseNumber("123 456", out var spaced));
        Assert.Equal(123_456u, spaced);
        Assert.True(KeyVerificationCode.TryParseNumber("001234", out var padded));
        Assert.Equal(1234u, padded);
        Assert.True(KeyVerificationCode.TryParseNumber("123-456", out var dashed));
        Assert.Equal(123_456u, dashed);
        foreach (var bad in new[] { "", " ", "0", "000 000", "1234567", "12a456", "12.5", null })
            Assert.False(KeyVerificationCode.TryParseNumber(bad, out _), bad ?? "null");
    }

    [Fact]
    public void Handshake_notices_map_to_their_steps()
    {
        var inform = MeshtasticProtocolService.ToKeyVerificationEvent(new ClientNotification
        {
            Type = NoticeType.KeyVerificationNumberInform,
            KeyVerificationNumberInform = new KeyVerificationNumberInform { Nonce = 7, RemoteLongname = "Anna", SecurityNumber = 42_001 },
        })!;
        Assert.Equal((KeyVerificationStep.NumberInform, 7UL, "Anna", 42_001u), (inform.Step, inform.Nonce, inform.RemoteName, inform.SecurityNumber));

        var request = MeshtasticProtocolService.ToKeyVerificationEvent(new ClientNotification
        {
            KeyVerificationNumberRequest = new KeyVerificationNumberRequest { Nonce = 8, RemoteLongname = "Ben" },
        })!;
        Assert.Equal((KeyVerificationStep.NumberRequest, 8UL, "Ben"), (request.Step, request.Nonce, request.RemoteName));

        var incoming = MeshtasticProtocolService.ToKeyVerificationEvent(new ClientNotification
        {
            Message = "Final confirmation for incoming manual key verification Verification: \n01oo 24PO",
            KeyVerificationFinal = new KeyVerificationFinal { Nonce = 9, RemoteLongname = "Anna", IsSender = false },
        })!;
        Assert.Equal((KeyVerificationStep.Final, false, "01oo 24PO"), (incoming.Step, incoming.IsSender, incoming.Code));

        // The initiating side's text is built from a buffer the firmware never refreshed: not trusted.
        var outgoing = MeshtasticProtocolService.ToKeyVerificationEvent(new ClientNotification
        {
            Message = "Final confirmation for outgoing manual key verification Verification: \nAAAA BBBB",
            KeyVerificationFinal = new KeyVerificationFinal { Nonce = 9, RemoteLongname = "Ben", IsSender = true },
        })!;
        Assert.True(outgoing.IsSender);
        Assert.Null(outgoing.Code);

        var withField = MeshtasticProtocolService.ToKeyVerificationEvent(new ClientNotification
        {
            KeyVerificationFinal = new KeyVerificationFinal { Nonce = 9, IsSender = true, VerificationCharacters = "CCCC DDDD" },
        })!;
        Assert.Equal("CCCC DDDD", withField.Code);

        Assert.Equal(KeyVerificationStep.Unavailable, MeshtasticProtocolService.ToKeyVerificationEvent(
            new ClientNotification { Type = NoticeType.KeyVerificationLicensedUnavailable })!.Step);
        Assert.Null(MeshtasticProtocolService.ToKeyVerificationEvent(
            new ClientNotification { Type = NoticeType.DutyCycleLimitExceeded, Message = "Duty cycle" }));
    }

    [Fact]
    public void Handshake_steps_go_to_the_dialog_and_not_to_the_notice_flyout()
    {
        var (svc, fake) = Setup();
        var steps = new List<KeyVerificationEvent>();
        var notices = new List<DeviceNotice>();
        svc.KeyVerificationReceived += (_, e) => steps.Add(e);
        svc.DeviceNoticeReceived += (_, n) => notices.Add(n);

        fake.Receive(Frame(new FromRadio
        {
            ClientNotification = new ClientNotification
            {
                Type = NoticeType.KeyVerificationNumberInform, Message = "Incoming Key Verification.\nSecurity Number\n042 001",
                KeyVerificationNumberInform = new KeyVerificationNumberInform { Nonce = 7, RemoteLongname = "Anna", SecurityNumber = 42_001 },
            },
        }));
        Assert.Single(steps);
        Assert.Empty(notices);

        // "Not available in ham mode" is an ordinary notice too: without an open dialog nobody else shows it.
        fake.Receive(Frame(new FromRadio
        {
            ClientNotification = new ClientNotification
            {
                Type = NoticeType.KeyVerificationLicensedUnavailable, Message = "Key verification is unavailable in licensed (ham) mode",
            },
        }));
        Assert.Equal(2, steps.Count);
        Assert.Single(notices);
    }

    [Fact]
    public async Task Verification_requests_are_admin_messages_to_our_own_node()
    {
        var (svc, fake) = Setup();

        await svc.StartKeyVerificationAsync(A);
        var start = LastSent(fake);
        Assert.Equal(Me, start.To);
        Assert.Equal(PortNum.AdminApp, start.Decoded.Portnum);
        var startMsg = AdminMessage.Parser.ParseFrom(start.Decoded.Payload).KeyVerification;
        Assert.Equal((VerifyMessage.InitiateVerification, A), (startMsg.MessageType, startMsg.RemoteNodenum));

        await svc.ProvideSecurityNumberAsync(77, 123_456);
        var number = AdminMessage.Parser.ParseFrom(LastSent(fake).Decoded.Payload).KeyVerification;
        Assert.Equal((VerifyMessage.ProvideSecurityNumber, 77UL), (number.MessageType, number.Nonce));
        Assert.True(number.HasSecurityNumber);
        Assert.Equal(123_456u, number.SecurityNumber);

        await svc.FinishKeyVerificationAsync(77, accept: true);
        var accept = AdminMessage.Parser.ParseFrom(LastSent(fake).Decoded.Payload).KeyVerification;
        Assert.Equal((VerifyMessage.DoVerify, 77UL), (accept.MessageType, accept.Nonce));

        await svc.FinishKeyVerificationAsync(77, accept: false);
        Assert.Equal(VerifyMessage.DoNotVerify,
            AdminMessage.Parser.ParseFrom(LastSent(fake).Decoded.Payload).KeyVerification.MessageType);
    }

    [Fact]
    public void Verified_key_comes_from_the_device_and_changes_the_key_icon()
    {
        Assert.Equal("🔑", new ModelNodeInfo { PkiKeyKnown = true }.PkiKeyIcon);
        Assert.Equal("🔐", new ModelNodeInfo { PkiKeyKnown = true, KeyVerified = true }.PkiKeyIcon);
        Assert.Equal("🔐🔏", new ModelNodeInfo { PkiKeyKnown = true, KeyVerified = true, SignsPackets = true }.PkiKeyIcon);
        Assert.Equal("", new ModelNodeInfo { KeyVerified = true }.PkiKeyIcon);   // no key, nothing to show

        var (svc, fake) = Setup();
        fake.Receive(Frame(new FromRadio
        {
            NodeInfo = new ProtoNodeInfo
            {
                Num = A, User = new User { Id = $"!{A:x8}", ShortName = "TST", LongName = "Test node" },
                IsKeyManuallyVerified = true,
            },
        }));
        Assert.True(svc.GetKnownNodes()[A].KeyVerified);

        const uint B = 0xB2;
        fake.Receive(Frame(new FromRadio
        {
            NodeInfo = new ProtoNodeInfo { Num = B, User = new User { Id = $"!{B:x8}", ShortName = "B", LongName = "Other" } },
        }));
        Assert.False(svc.GetKnownNodes()[B].KeyVerified);
        svc.MarkKeyVerified(B);
        Assert.True(svc.GetKnownNodes()[B].KeyVerified);
    }

    // ── Automation marker ────────────────────────────────────────────────────

    [Fact]
    public void Automation_bit_marks_the_message_and_survives_the_database()
    {
        var (svc, fake) = Setup();
        var received = new List<MessageItem>();
        svc.MessageReceived += (_, m) => received.Add(m);

        fake.Receive(Frame(Text(A, 101, "weather report", bitfield: MeshtasticProtocolService.DataBitfieldAutomation | 1)));
        fake.Receive(Frame(Text(A, 102, "typed by hand", bitfield: 1)));      // ok_to_mqtt only
        fake.Receive(Frame(Text(A, 103, "no bitfield at all")));
        Assert.Equal(new[] { true, false, false }, received.Select(m => m.IsAutomated));
        Assert.Equal("🤖", received[0].AutomatedGlyph);

        var db = new MessageDatabaseService(_msgPath);
        db.Insert(received[0], 0, "LongFast");
        db.Insert(received[1], 0, "LongFast");
        var rows = db.LoadNewest(10).OrderBy(r => r.PacketId).ToList();
        Assert.Equal(new[] { true, false }, rows.Select(r => r.IsAutomated));
    }

    // ── Deprecated modem presets ─────────────────────────────────────────────

    [Fact]
    public void Deprecated_presets_follow_the_protobuf_markers()
    {
#pragma warning disable CS0612, CS0618 // the deprecated members are the subject of the test
        Assert.True(ModemPresetInfo.IsDeprecated(ModemPreset.LongSlow));
        Assert.True(ModemPresetInfo.IsDeprecated(ModemPreset.VeryLongSlow));
#pragma warning restore CS0612, CS0618
        Assert.False(ModemPresetInfo.IsDeprecated(ModemPreset.LongFast));
        Assert.False(ModemPresetInfo.IsDeprecated(ModemPreset.MediumFast));
        Assert.True(ModemPresetInfo.IsDeprecated(1));
        Assert.False(ModemPresetInfo.IsDeprecated(999));

        Assert.Equal("LONG_SLOW (veraltet)", ModemPresetInfo.Label("LONG_SLOW", 1, "veraltet"));
        Assert.Equal("LONG_FAST", ModemPresetInfo.Label("LONG_FAST", 0, "veraltet"));
    }

    // ── Store & Forward replays ──────────────────────────────────────────────

    [Fact]
    public void Replayed_history_entry_becomes_the_text_packet_it_was()
    {
        var broadcast = Replay(A, headerId: 900, originalId: 501, "hello mesh").Packet;
        var text = MeshtasticProtocolService.ToReplayedText(broadcast, broadcast.Decoded,
            StoreAndForward.Parser.ParseFrom(broadcast.Decoded.Payload))!;
        Assert.Equal(PortNum.TextMessageApp, text.Decoded.Portnum);
        Assert.Equal("hello mesh", text.Decoded.Payload.ToStringUtf8());
        Assert.Equal(0xFFFFFFFFu, text.To);                                // the router addressed the replay to us
        Assert.Equal(501u, text.Id);
        Assert.Equal(A, text.From);
        Assert.Equal(900u, broadcast.Id);                                  // the original packet is left alone

        var direct = Replay(A, headerId: 901, originalId: 0, "just for you", broadcast: false).Packet;
        var dm = MeshtasticProtocolService.ToReplayedText(direct, direct.Decoded,
            StoreAndForward.Parser.ParseFrom(direct.Decoded.Payload))!;
        Assert.Equal(Me, dm.To);
        Assert.Equal(901u, dm.Id);                                         // older router: no original_id

        var heartbeat = new StoreAndForward
        {
            Rr = StoreAndForward.Types.RequestResponse.RouterHeartbeat,
            Heartbeat = new StoreAndForward.Types.Heartbeat { Period = 900 },
        };
        Assert.Null(MeshtasticProtocolService.ToReplayedText(direct, direct.Decoded, heartbeat));
    }

    [Fact]
    public void Replay_of_a_message_heard_live_is_not_shown_twice()
    {
        var (svc, fake) = Setup();
        var received = new List<MessageItem>();
        svc.MessageReceived += (_, m) => received.Add(m);

        fake.Receive(Frame(Text(A, 501, "heard live")));
        fake.Receive(Frame(Replay(A, headerId: 900, originalId: 501, "heard live")));
        Assert.Single(received);
        Assert.False(received[0].IsStoreForwardReplay);

        fake.Receive(Frame(Replay(A, headerId: 901, originalId: 502, "missed while away")));
        fake.Receive(Frame(Replay(A, headerId: 902, originalId: 502, "missed while away")));   // asked twice
        Assert.Equal(2, received.Count);
        Assert.True(received[1].IsStoreForwardReplay);
        Assert.Equal("missed while away", received[1].Message);
        Assert.Equal(502u, received[1].Id);
        Assert.Equal(0xFFFFFFFFu, received[1].ToId);

        // The same id from another sender is another message.
        fake.Receive(Frame(Text(Router, 501, "same id, other node")));
        Assert.Equal(3, received.Count);

        // A router heartbeat is no message.
        fake.Receive(Frame(new FromRadio
        {
            Packet = new MeshPacket
            {
                From = Router, To = 0xFFFFFFFF, Id = 950,
                Decoded = new Data
                {
                    Portnum = PortNum.StoreForwardApp,
                    Payload = new StoreAndForward { Rr = StoreAndForward.Types.RequestResponse.RouterHeartbeat }.ToByteString(),
                },
            },
        }));
        Assert.Equal(3, received.Count);
    }

    [Fact]
    public void Message_history_knows_a_packet_by_sender_and_id()
    {
        var db = new MessageDatabaseService(_msgPath);
        db.Insert(new MessageItem { Id = 501, FromId = A, Message = "stored earlier" }, 0, "LongFast");
        Assert.True(db.Contains(A, 501));
        Assert.False(db.Contains(Router, 501));
        Assert.False(db.Contains(A, 502));
        Assert.False(db.Contains(A, 0));                                    // "no id" never matches
    }

    // ── Texts ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Strings.de.xaml")]
    [InlineData("Strings.en.xaml")]
    public void New_texts_exist_in_both_languages(string file)
    {
        var strings = Strings(file);
        var keys = new[]
        {
            "StrFwLblBootloader", "StrFwBootloaderOlder", "StrFwBootloaderCurrent", "StrFwBootloaderOutdated",
            "StrFwBootloaderOutdatedNoLatest", "StrFwBootloaderLatest", "StrFwBootloaderOffer", "StrFwReasonNoBtAdapter",
            "StrFwEsp32SerialBleHint", "StrNiKeyVerified", "StrKvMenu", "StrKvMenuTip", "StrKvTitle", "StrKvNotConnected",
            "StrKvRequesting", "StrKvRequestingHint", "StrKvEnterNumber", "StrKvTimeoutHint", "StrKvSubmit",
            "StrKvNumberInvalid", "StrKvNumberWrong", "StrKvChecking", "StrKvShowNumber", "StrKvShowNumberHint",
            "StrKvCompare", "StrKvCodeUnknown", "StrKvCompareHint", "StrKvAccept", "StrKvReject", "StrKvDoneOk",
            "StrKvDoneRejected", "StrKvNoAnswer", "StrKvExpired", "StrKvLicensed", "StrKvSendFailed",
            "StrKvIncomingToast", "StrMsgAutomatedTooltip", "StrDeprecated",
        };
        foreach (var key in keys)
            Assert.True(strings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value), $"{file}: {key}");
        Assert.Contains("🔐", strings["StrNodeKeyColumnTip"]);
    }
}
