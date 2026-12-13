using System.Text.RegularExpressions;
using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using NoticeType = Meshtastic.Protobufs.ClientNotification.Types.NotificationType;

namespace MeshhessenClient.Tests;

/// <summary>
/// Device notices (FromRadio.client_notification): since firmware 2.8.3 every one carries a type, so the client
/// shows it in the UI language instead of only logging the firmware's English text. Every type and every
/// routing error needs its text in BOTH dictionaries — a missing one would silently fall back to English.
/// </summary>
public class DeviceNoticeTests
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private static readonly string RepoRoot = FindRepoRoot();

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

    [Theory]
    [InlineData("Strings.de.xaml")]
    [InlineData("Strings.en.xaml")]
    public void Every_notification_type_has_a_title_and_a_text(string file)
    {
        var strings = Strings(file);
        Assert.True(strings.ContainsKey(DeviceNotice.Key(NoticeType.Unset)), "generic title missing");
        var problems = new List<string>();
        foreach (var type in Enum.GetValues<NoticeType>().Where(t => t != NoticeType.Unset))
        {
            if (!strings.TryGetValue(DeviceNotice.Key(type), out var entry)) { problems.Add($"{type}: missing"); continue; }
            var (title, text) = DeviceNotice.Split(entry);
            if (title.Length == 0 || text.Length == 0) problems.Add($"{type}: needs a title line and a text");
        }
        Assert.True(problems.Count == 0, $"{file}: " + string.Join("; ", problems));
    }

    [Theory]
    [InlineData("Strings.de.xaml")]
    [InlineData("Strings.en.xaml")]
    public void Every_routing_error_has_a_reason_text(string file)
    {
        var strings = Strings(file);
        var missing = Enum.GetValues<Routing.Types.Error>()
            .Where(e => e != Routing.Types.Error.None && !strings.ContainsKey(RoutingErrorText.Key(e)))
            .Select(e => e.ToString()).ToList();
        Assert.True(missing.Count == 0, $"{file}: no StrNak… text for " + string.Join(", ", missing));
    }

    [Fact]
    public void Notice_and_reason_keys_have_DE_EN_parity()
    {
        static HashSet<string> Mine(Dictionary<string, string> all) => all.Keys
            .Where(k => k.StartsWith("StrCn") || k.StartsWith("StrNak") || k.StartsWith("StrMirror")
                     || k.StartsWith("StrRaSave") || k.StartsWith("StrRaWrite") || k.StartsWith("StrRaAck")
                     || k.StartsWith("StrNodeRenumbered") || k.StartsWith("StrOwnBattery") || k.StartsWith("StrMsgRelayVia"))
            .ToHashSet();
        var de = Mine(Strings("Strings.de.xaml"));
        var en = Mine(Strings("Strings.en.xaml"));
        Assert.True(de.SetEquals(en),
            "Only DE: " + string.Join(", ", de.Except(en)) + " | Only EN: " + string.Join(", ", en.Except(de)));
    }

    [Fact]
    public void A_typed_notice_is_shown_localized_with_the_firmware_text_as_detail_where_it_names_something()
    {
        var de = Strings("Strings.de.xaml");
        string? Lookup(string key) => de.TryGetValue(key, out var v) ? v : null;

        var duty = new DeviceNotice(NoticeType.DutyCycleLimitExceeded, LogRecord.Types.Level.Warning,
            "Duty cycle limit exceeded. You can send again in 12 mins");
        var (title, text, detail) = duty.Describe(Lookup);
        Assert.Equal("Sendezeit-Limit erreicht", title);
        Assert.Contains("Duty-Cycle", text);
        Assert.Contains("12 mins", detail);                           // the minutes only exist in the firmware text
        Assert.Equal(DeviceNoticeSeverity.Warning, duty.Severity);

        var limited = new DeviceNotice(NoticeType.TracerouteRateLimited, LogRecord.Types.Level.Warning, "whatever");
        Assert.Equal(string.Empty, limited.Describe(Lookup).Detail);  // nothing variable in it
    }

    [Fact]
    public void An_untyped_or_unknown_notice_falls_back_to_the_firmware_text()
    {
        var en = Strings("Strings.en.xaml");
        string? Lookup(string key) => en.TryGetValue(key, out var v) ? v : null;

        var old = new DeviceNotice(NoticeType.Unset, LogRecord.Types.Level.Warning, "Something from older firmware");
        Assert.Equal(("Notice from the device", "Something from older firmware", ""), old.Describe(Lookup));

        var future = new DeviceNotice((NoticeType)4242, LogRecord.Types.Level.Warning, "A type this build does not know");
        Assert.Equal("A type this build does not know", future.Describe(Lookup).Text);
        Assert.False(DeviceNotice.IsTyped((NoticeType)4242));
    }

    [Fact]
    public void Severity_follows_level_and_progress_types_stay_calm()
    {
        Assert.Equal(DeviceNoticeSeverity.Error,
            new DeviceNotice(NoticeType.Unset, LogRecord.Types.Level.Error, "x").Severity);
        Assert.Equal(DeviceNoticeSeverity.Error,
            new DeviceNotice(NoticeType.OtaRebooting, LogRecord.Types.Level.Critical, "x").Severity);
        Assert.Equal(DeviceNoticeSeverity.Info,
            new DeviceNotice(NoticeType.OtaRebooting, LogRecord.Types.Level.Warning, "Rebooting to BLE OTA").Severity);
        Assert.Equal(DeviceNoticeSeverity.Info,
            new DeviceNotice(NoticeType.ChannelBlankPsk, LogRecord.Types.Level.Info, "x").Severity);
        Assert.Equal(DeviceNoticeSeverity.Warning,
            new DeviceNotice(NoticeType.ChannelBlankPsk, LogRecord.Types.Level.Warning, "x").Severity);
    }

    [Fact]
    public void The_service_raises_the_notice_with_type_and_level_and_keeps_the_text_event()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        var notices = new List<DeviceNotice>();
        var texts = new List<string>();
        svc.DeviceNoticeReceived += (_, n) => notices.Add(n);
        svc.ClientNotificationReceived += (_, t) => texts.Add(t);

        fake.Receive(Frame(new FromRadio
        {
            ClientNotification = new ClientNotification
            {
                Type = NoticeType.ChannelBlankPsk, Level = LogRecord.Types.Level.Warning,
                Message = "Channel 1 'Test' has a blank PSK (no encryption) instead of default key", ReplyId = 77,
            },
        }));
        fake.Receive(Frame(new FromRadio { ClientNotification = new ClientNotification { Message = "Rebooting to BLE OTA" } }));

        Assert.Equal(2, notices.Count);
        Assert.Equal(NoticeType.ChannelBlankPsk, notices[0].Type);
        Assert.Equal(LogRecord.Types.Level.Warning, notices[0].Level);
        Assert.Equal(77u, notices[0].ReplyId);
        Assert.Equal(NoticeType.Unset, notices[1].Type);
        Assert.Equal(2, texts.Count);                                 // the OTA wizard still gets the plain text
        Assert.NotEqual(notices[0].DedupeKey, notices[1].DedupeKey);
    }

    // ── Requests the node refuses (FW 2.8.3: RATE_LIMIT_EXCEEDED instead of a silent drop) ──

    [Fact]
    public async Task A_nak_for_our_own_request_is_reported_once()
    {
        const uint Me = 0x11, Dest = 0x42;
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        var refused = new List<(uint DestId, string Kind, Routing.Types.Error Error)>();
        svc.RequestRefused += (_, r) => refused.Add(r);

        await svc.SendTracerouteAsync(Dest);
        var sent = ToRadio.Parser.ParseFrom(fake.Written[^1].AsSpan(4).ToArray()).Packet;
        Assert.NotEqual(0u, sent.Id);

        FromRadio Nak(uint requestId) => new()
        {
            Packet = new MeshPacket
            {
                From = Me, To = Me, Id = 900,
                Decoded = new Data
                {
                    Portnum = PortNum.RoutingApp, RequestId = requestId,
                    Payload = new Routing { ErrorReason = Routing.Types.Error.RateLimitExceeded }.ToByteString(),
                },
            },
        };
        fake.Receive(Frame(Nak(sent.Id)));
        fake.Receive(Frame(Nak(sent.Id)));       // a repeat changes nothing
        fake.Receive(Frame(Nak(123456)));        // somebody else's packet id

        Assert.Equal((Dest, "Traceroute", Routing.Types.Error.RateLimitExceeded), Assert.Single(refused));
    }
}
