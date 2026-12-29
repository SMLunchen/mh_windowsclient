using System.Net;
using System.Net.Sockets;
using Google.Protobuf;
using Meshtastic.Protobufs;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// Settings round after 1.7.4.5: the consent of the MQTT map report, the MQTT connection test, a private key
/// typed by hand and a backup restored onto another device with its keys. Everything here runs without a
/// node and without the internet; the broker is a few lines of MQTT 3.1.1 on a local port.
/// </summary>
public class SettingsRoundTests
{
    // RFC 7748, 6.1: Alice's private key and the public key that belongs to it
    private static readonly byte[] RfcPrivate = Convert.FromHexString("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
    private static readonly byte[] RfcPublic  = Convert.FromHexString("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a");

    // ── private key as text ─────────────────────────────────────────────────

    [Fact]
    public void AKeyIsReadTheWayTheFieldShowsIt_AndAsHex()
    {
        string base64 = Convert.ToBase64String(RfcPrivate);
        Assert.Equal(44, base64.Length);

        // The field shows Base64. Until 1.7.4.5 exactly this form was dropped without a word.
        Assert.Equal(KeyText.Kind.Valid, KeyText.Parse(base64, out var fromBase64));
        Assert.Equal(RfcPrivate, fromBase64);
        Assert.Equal(KeyText.Kind.Valid, KeyText.Parse("  base64:" + base64 + " \r\n", out var withPrefix));
        Assert.Equal(RfcPrivate, withPrefix);
        Assert.Equal(KeyText.Kind.Valid, KeyText.Parse(base64.TrimEnd('=').Replace('+', '-').Replace('/', '_'), out var urlSafe));
        Assert.Equal(RfcPrivate, urlSafe);

        string hex = Convert.ToHexString(RfcPrivate);
        Assert.Equal(KeyText.Kind.Valid, KeyText.Parse(hex.ToLowerInvariant(), out var fromHex));
        Assert.Equal(RfcPrivate, fromHex);
        Assert.Equal(KeyText.Kind.Valid, KeyText.Parse("0x" + string.Join(":", RfcPrivate.Select(b => b.ToString("X2"))), out var spaced));
        Assert.Equal(RfcPrivate, spaced);
    }

    [Theory]
    [InlineData("hallo")]
    [InlineData("AAAA")]                                  // Base64, but three bytes
    [InlineData("77076d0a7318a57d3c16c17251b26645")]      // half a key
    [InlineData("••••••••••••••••")]
    public void WhatIsNoKey_IsCalledInvalid_NotSilentlyKept(string text)
    {
        Assert.Equal(KeyText.Kind.Invalid, KeyText.Parse(text, out var key));
        Assert.Empty(key);
    }

    [Fact]
    public void AnEmptyField_IsNotAKeyChange()
    {
        Assert.Equal(KeyText.Kind.Empty, KeyText.Parse("   ", out _));
        Assert.Equal(KeyText.Kind.Empty, KeyText.Parse(null, out _));
    }

    [Fact]
    public void ThePublicKeyIsDerivedAsTheFirmwareDoes()
    {
        Assert.Equal(RfcPublic, KeyText.PublicKeyFor(RfcPrivate));
        Assert.Null(KeyText.PublicKeyFor(new byte[16]));
        Assert.Null(KeyText.PublicKeyFor(null));
    }

    [Fact]
    public void AKeyTypedIntoTheFieldIsSaved_WithThePublicKeyThatFits()
    {
        byte[] nodeKey = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var loaded = new Config.Types.SecurityConfig
        {
            PrivateKey = ByteString.CopyFrom(nodeKey),
            PublicKey = ByteString.CopyFrom(KeyText.PublicKeyFor(nodeKey)!),
            AdminKey = { ByteString.CopyFrom(new byte[32]) },
            SerialEnabled = true,
        };

        // the field as the window fills it: nothing to do
        Assert.Equal(KeyText.Edit.Unchanged, KeyText.EditOf(Convert.ToBase64String(nodeKey), nodeKey, out _));
        Assert.Equal(KeyText.Edit.Unchanged, KeyText.EditOf(Convert.ToHexString(nodeKey), nodeKey, out _));
        Assert.Equal(KeyText.Edit.Unchanged, KeyText.EditOf("", nodeKey, out _));

        // another key, typed the way the field shows keys: this was the case that did nothing
        Assert.Equal(KeyText.Edit.Changed, KeyText.EditOf(Convert.ToBase64String(RfcPrivate), nodeKey, out var typed));
        var saved = loaded.Clone();
        KeyText.ApplyTo(saved, typed);
        Assert.Equal(RfcPrivate, saved.PrivateKey.ToByteArray());
        Assert.Equal(RfcPublic, saved.PublicKey.ToByteArray());          // not the old public key next to the new private one
        Assert.Single(saved.AdminKey);                                    // the rest of the section stays
        Assert.True(saved.SerialEnabled);

        // the node stores a key in its clamped form: the same key read back differs in up to two bytes
        byte[] stored = KeyText.Clamp(RfcPrivate);
        byte[] asTyped = (byte[])stored.Clone();
        asTyped[0] |= 7; asTyped[31] |= 128;
        Assert.NotEqual(stored, asTyped);
        Assert.Equal(KeyText.PublicKeyFor(stored), KeyText.PublicKeyFor(asTyped));
        Assert.Equal(KeyText.Edit.Unchanged, KeyText.EditOf(Convert.ToBase64String(asTyped), stored, out _));

        Assert.Equal(KeyText.Edit.Invalid, KeyText.EditOf("kein Schlüssel", nodeKey, out _));
        Assert.Equal(KeyText.Edit.Invalid, KeyText.EditOf(Convert.ToBase64String(new byte[32]), nodeKey, out _));
        Assert.Equal(KeyText.Edit.Changed, KeyText.EditOf(Convert.ToBase64String(RfcPrivate), null, out _));
    }

    // ── map report ──────────────────────────────────────────────────────────

    [Fact]
    public void TheMapReportNeedsBothSwitches_AndTheClientNowSetsTheSecond()
    {
        var config = new ModuleConfig.Types.MQTTConfig { Enabled = true, Address = "mqtt.example", Root = "msh/EU_868/HE" };
        MapReportRules.Apply(config, mapReporting: true, consent: true, precision: 13, intervalSecs: 7200);

        Assert.True(config.MapReportingEnabled);
        Assert.True(config.MapReportSettings.ShouldReportLocation);     // the bit that was never set
        Assert.Equal(13u, config.MapReportSettings.PositionPrecision);
        Assert.Equal(7200u, config.MapReportSettings.PublishIntervalSecs);
        Assert.True(MapReportRules.WillPublish(config));
        Assert.Equal("mqtt.example", config.Address);                    // the rest stays

        // on the wire: MapReportSettings is field 11 of the MQTT config, should_report_location its field 3
        var wire = ModuleConfig.Types.MQTTConfig.Parser.ParseFrom(config.ToByteArray());
        Assert.True(wire.MapReportSettings.ShouldReportLocation);

        // ticked without the consent: on to look at, silent in fact
        MapReportRules.Apply(config, mapReporting: true, consent: false, precision: 13, intervalSecs: 7200);
        Assert.False(MapReportRules.WillPublish(config));
        Assert.True(MapReportRules.ConsentMissing(mapReporting: true, consent: false));
        Assert.False(MapReportRules.ConsentMissing(mapReporting: false, consent: false));
        Assert.False(MapReportRules.ConsentMissing(mapReporting: true, consent: true));
    }

    [Theory]
    [InlineData(0u, 14u)]      // "off" is no choice for the map report
    [InlineData(11u, 14u)]
    [InlineData(12u, 12u)]
    [InlineData(15u, 15u)]
    [InlineData(16u, 14u)]
    [InlineData(32u, 14u)]     // exact position: the firmware replaces it too
    public void ThePrecisionIsWhatTheFirmwareTakes(uint configured, uint used) =>
        Assert.Equal(used, MapReportRules.EffectivePrecision(configured));

    [Fact]
    public void TheIntervalIsAtLeastAnHour()
    {
        Assert.Equal(3600u, MapReportRules.EffectiveInterval(0));
        Assert.Equal(3600u, MapReportRules.EffectiveInterval(900));
        Assert.Equal(43200u, MapReportRules.EffectiveInterval(43200));
        Assert.All(MapReportRules.IntervalChoices, s => Assert.True(s >= MapReportRules.MinIntervalSecs));
    }

    // ── broker address ──────────────────────────────────────────────────────

    [Fact]
    public void AnEmptyAddressIsThePublicBrokerWithItsOwnCredentials()
    {
        var ep = MqttEndpoint.Resolve("", tls: false, username: "eigener", password: "geheim");
        Assert.Equal("mqtt.meshtastic.org", ep.Host);
        Assert.Equal(1883, ep.Port);
        Assert.Equal("meshdev", ep.Username);            // as the firmware does it: its defaults, not the fields
        Assert.Equal("large4cats", ep.Password);
        Assert.True(ep.IsDefaultServer);
        Assert.Equal(8883, MqttEndpoint.Resolve(null, tls: true, null, null).Port);
    }

    [Theory]
    [InlineData("mqtt.example", false, "mqtt.example", 1883)]
    [InlineData("mqtt.example", true, "mqtt.example", 8883)]
    [InlineData("mqtt.example:1884", false, "mqtt.example", 1884)]
    [InlineData("mqtt.example:8884", true, "mqtt.example", 8884)]
    [InlineData("  mqtts://mqtt.example:8884/ ", true, "mqtt.example", 8884)]
    [InlineData("tcp://192.168.1.5", false, "192.168.1.5", 1883)]
    [InlineData("[fd00::5]:1885", false, "fd00::5", 1885)]
    [InlineData("mqtt.example:abc", false, "mqtt.example", 1883)]
    public void TheAddressFieldIsReadLikeTheFirmwareReadsIt(string address, bool tls, string host, int port)
    {
        var ep = MqttEndpoint.Resolve(address, tls, "u", "p");
        Assert.Equal(host, ep.Host);
        Assert.Equal(port, ep.Port);
        Assert.Equal(tls, ep.Tls);
        Assert.Equal("u", ep.Username);
        Assert.False(ep.IsDefaultServer);
    }

    [Fact]
    public void WithoutAUserNameNoCredentialsAreSent_AndTheRootTopicHasNoSlashAtTheEnd()
    {
        var ep = MqttEndpoint.Resolve("mqtt.example", false, "", "übrig");
        Assert.Null(ep.Username);
        Assert.Null(ep.Password);
        Assert.Equal("msh", MqttEndpoint.RootTopic("  "));
        Assert.Equal("msh/EU_868/HE", MqttEndpoint.RootTopic("msh/EU_868/HE/"));
    }

    // ── connection test against a broker of a few lines ─────────────────────

    /// <summary>MQTT 3.1.1, as much of it as a connection test meets: CONNECT, SUBSCRIBE, PING, DISCONNECT.</summary>
    private sealed class TinyBroker : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly byte _connectCode, _subscribeCode;
        private readonly bool _silent;
        public int Port { get; }
        public string? SeenUser, SeenTopic;

        public TinyBroker(byte connectCode = 0, byte subscribeCode = 0, bool silent = false)
        {
            _connectCode = connectCode; _subscribeCode = subscribeCode; _silent = silent;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoop);
        }

        private async Task AcceptLoop()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    _ = Task.Run(() => Serve(client));
                }
            }
            catch { /* stopped */ }
        }

        private async Task Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    while (!_stop.IsCancellationRequested)
                    {
                        int head = stream.ReadByte();
                        if (head < 0) return;
                        int length = 0, shift = 0, b;
                        do { b = stream.ReadByte(); if (b < 0) return; length |= (b & 0x7F) << shift; shift += 7; } while ((b & 0x80) != 0);
                        var body = new byte[length];
                        int read = 0;
                        while (read < length) { int n = await stream.ReadAsync(body.AsMemory(read), _stop.Token); if (n <= 0) return; read += n; }
                        if (_silent) continue;                                  // takes the bytes, says nothing

                        switch (head >> 4)
                        {
                            case 1:   // CONNECT: protocol name, level, flags, keep alive, client id, [user], [password]
                                int at = 2 + ((body[0] << 8) | body[1]);       // behind the protocol name
                                byte flags = body[at + 1];
                                at += 4;                                        // level, flags, keep alive
                                at += 2 + ((body[at] << 8) | body[at + 1]);    // client id
                                if ((flags & 0x80) != 0)
                                {
                                    int userLength = (body[at] << 8) | body[at + 1];
                                    SeenUser = System.Text.Encoding.UTF8.GetString(body, at + 2, userLength);
                                }
                                await stream.WriteAsync(new byte[] { 0x20, 0x02, 0x00, _connectCode }, _stop.Token);
                                if (_connectCode != 0) return;
                                break;
                            case 8:   // SUBSCRIBE: packet id, topic filter, QoS
                                int topicLength = (body[2] << 8) | body[3];
                                SeenTopic = System.Text.Encoding.UTF8.GetString(body, 4, topicLength);
                                await stream.WriteAsync(new byte[] { 0x90, 0x03, body[0], body[1], _subscribeCode }, _stop.Token);
                                break;
                            case 12:
                                await stream.WriteAsync(new byte[] { 0xD0, 0x00 }, _stop.Token);
                                break;
                            case 14:
                                return;
                        }
                    }
                }
                catch { /* the test is over */ }
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }
    }

    private static MqttEndpoint Local(int port, string? user = "meshuser", string? password = "geheim", bool tls = false) =>
        MqttEndpoint.Resolve($"127.0.0.1:{port}", tls, user, password);

    [Fact]
    public async Task ABrokerThatAcceptsTheLogin_IsReachable_AndTheSubscriptionIsAsked()
    {
        using var broker = new TinyBroker();
        var result = await MqttProbe.RunAsync(Local(broker.Port), "msh/EU_868/HE/#", TimeSpan.FromSeconds(10));

        Assert.Equal(MqttProbeOutcome.Success, result.Outcome);
        Assert.True(result.SubscribeAllowed);
        Assert.Equal("msh/EU_868/HE/#", result.SubscribeTopic);
        Assert.Equal("meshuser", broker.SeenUser);
        Assert.Equal("msh/EU_868/HE/#", broker.SeenTopic);
    }

    [Fact]
    public async Task WithoutATopicNothingIsSubscribed()
    {
        using var broker = new TinyBroker();
        var result = await MqttProbe.RunAsync(Local(broker.Port), null, TimeSpan.FromSeconds(10));
        Assert.Equal(MqttProbeOutcome.Success, result.Outcome);
        Assert.Null(result.SubscribeAllowed);
        Assert.Null(broker.SeenTopic);
    }

    [Theory]
    [InlineData((byte)4, "BadUserNameOrPassword")]
    [InlineData((byte)5, "NotAuthorized")]
    public async Task ABrokerThatRefusesTheLogin_IsNamedAsSuch(byte code, string reason)
    {
        using var broker = new TinyBroker(connectCode: code);
        var result = await MqttProbe.RunAsync(Local(broker.Port), "msh/#", TimeSpan.FromSeconds(10));
        Assert.Equal(MqttProbeOutcome.Rejected, result.Outcome);
        Assert.Equal(reason, result.Detail);
        Assert.Null(result.SubscribeAllowed);
    }

    [Fact]
    public async Task ABrokerThatRefusesTheTopic_StillCountsAsReachable_ButSaysSo()
    {
        using var broker = new TinyBroker(subscribeCode: 0x80);
        var result = await MqttProbe.RunAsync(Local(broker.Port), "msh/#", TimeSpan.FromSeconds(10));
        Assert.Equal(MqttProbeOutcome.Success, result.Outcome);
        Assert.False(result.SubscribeAllowed);
    }

    [Fact]
    public async Task APortNobodyListensOn_IsATcpFailure()
    {
        int port;
        using (var broker = new TinyBroker()) port = broker.Port;      // free again after this line
        var result = await MqttProbe.RunAsync(Local(port), "msh/#", TimeSpan.FromSeconds(10));
        Assert.Equal(MqttProbeOutcome.TcpFailure, result.Outcome);
    }

    [Fact]
    public async Task ANameThatDoesNotResolve_IsADnsFailure_WithoutAskingTheNetwork()
    {
        var endpoint = MqttEndpoint.Resolve("broker.invalid", false, null, null);
        var result = await MqttProbe.RunAsync(endpoint, "msh/#", TimeSpan.FromSeconds(5), default,
            resolver: (_, _) => throw new SocketException((int)SocketError.HostNotFound));
        Assert.Equal(MqttProbeOutcome.DnsFailure, result.Outcome);

        var none = await MqttProbe.RunAsync(endpoint, "msh/#", TimeSpan.FromSeconds(5), default,
            resolver: (_, _) => Task.FromResult(Array.Empty<IPAddress>()));
        Assert.Equal(MqttProbeOutcome.DnsFailure, none.Outcome);
    }

    [Fact]
    public async Task APortThatTakesTheBytesAndSaysNothing_IsATimeout()
    {
        using var broker = new TinyBroker(silent: true);
        var result = await MqttProbe.RunAsync(Local(broker.Port), "msh/#", TimeSpan.FromSeconds(2));
        Assert.Equal(MqttProbeOutcome.Timeout, result.Outcome);
    }

    [Fact]
    public async Task TlsAgainstAPortWithoutTls_IsNotASuccess()
    {
        using var broker = new TinyBroker();
        var result = await MqttProbe.RunAsync(Local(broker.Port, tls: true), "msh/#", TimeSpan.FromSeconds(4));
        Assert.NotEqual(MqttProbeOutcome.Success, result.Outcome);
    }

    [Fact]
    public void TheTestClientIdIsItsOwn_AndCarriesNoNodeNumber()
    {
        string a = MqttProbe.NewClientId(), b = MqttProbe.NewClientId();
        Assert.NotEqual(a, b);
        Assert.StartsWith("meshhessenclient-probe-", a);
        Assert.DoesNotContain("!", a);
        Assert.True(a.Length <= 36);
    }

    // ── what the test says ──────────────────────────────────────────────────

    private static MqttProbeResult Probe(MqttProbeOutcome outcome, string address = "mqtt.example", bool tls = false,
        string? detail = null, bool? subscribed = null) =>
        new(outcome, MqttEndpoint.Resolve(address, tls, "u", "p"), detail, TimeSpan.FromMilliseconds(120),
            subscribed == null ? null : "msh/#", subscribed);

    private static readonly MqttTestInput ProxyOn  = new(MqttEnabled: true, ProxyToClient: true,  MapReporting: false, AnyChannelUsesMqtt: true, UnsavedChanges: false);
    private static readonly MqttTestInput DirectOn = new(MqttEnabled: true, ProxyToClient: false, MapReporting: false, AnyChannelUsesMqtt: true, UnsavedChanges: false);

    private static List<string> Keys(IEnumerable<MqttTestLine> lines) => lines.Select(l => l.Key).ToList();

    [Fact]
    public void ProxyMode_TheProbeFromHereIsThePath_AndTheProxyStateIsShown()
    {
        var up = MqttTestReport.Build(ProxyOn, Probe(MqttProbeOutcome.Success, subscribed: true), null, nodeAnswered: false, proxyConnected: true);
        Assert.Equal(new[] { "StrNcMqttTestOk", "StrNcMqttTestSubOk", "StrNcMqttTestModeProxy", "StrNcMqttTestProxyUp" }, Keys(up));
        Assert.Equal("mqtt.example:1883", up[0].Args[0]);
        Assert.Equal("120", up[0].Args[1]);

        var down = MqttTestReport.Build(ProxyOn, Probe(MqttProbeOutcome.Success, tls: true), null, false, proxyConnected: false);
        Assert.Contains("StrNcMqttTestOkTls", Keys(down));
        Assert.Equal(MqttTestTone.Warn, down.Single(l => l.Key == "StrNcMqttTestProxyDown").Tone);

        // a proxy that is only ticked in the form cannot run yet: no warning, an explanation
        var unsaved = MqttTestReport.Build(ProxyOn with { UnsavedChanges = true }, Probe(MqttProbeOutcome.Success), null, false, false);
        Assert.Contains("StrNcMqttTestProxyAfterSave", Keys(unsaved));
        Assert.DoesNotContain("StrNcMqttTestProxyDown", Keys(unsaved));
    }

    [Fact]
    public void DirectMode_TheNodeAnswersForItsOwnConnection()
    {
        var status = new DeviceConnectionStatus
        {
            Wifi = new WifiConnectionStatus
            {
                Ssid = "mesh", Rssi = -61,
                Status = new NetworkConnectionStatus { IsConnected = true, IsMqttConnected = true, IpAddress = 0x0A2C16AC },   // 172.22.44.10
            }
        };
        var good = MqttTestReport.Build(DirectOn, Probe(MqttProbeOutcome.Success), status, nodeAnswered: true, proxyConnected: false);
        Assert.Equal(new[] { "StrNcMqttTestOk", "StrNcMqttTestModeDirect", "StrNcMqttTestWifiUp", "StrNcMqttTestNodeMqttUp" }, Keys(good));
        Assert.Equal(new[] { "mesh", "172.22.44.10", "-61" }, good.Single(l => l.Key == "StrNcMqttTestWifiUp").Args);

        // the broker is fine from here, the node has Wi-Fi, and still it is not through: that is the finding
        status.Wifi.Status.IsMqttConnected = false;
        var stuck = MqttTestReport.Build(DirectOn, Probe(MqttProbeOutcome.Success), status, true, false);
        Assert.Equal(MqttTestTone.Fail, stuck.Single(l => l.Key == "StrNcMqttTestNodeMqttDown").Tone);

        // MQTT switched off: "not connected" is expected and said once, not twice
        var off = MqttTestReport.Build(DirectOn with { MqttEnabled = false }, Probe(MqttProbeOutcome.Success), status, true, false);
        Assert.DoesNotContain("StrNcMqttTestNodeMqttDown", Keys(off));
        Assert.Contains("StrNcMqttTestDisabled", Keys(off));

        status.Wifi.Status.IsConnected = false;
        var offline = MqttTestReport.Build(DirectOn, Probe(MqttProbeOutcome.Success), status, true, false);
        Assert.Contains("StrNcMqttTestWifiDown", Keys(offline));
        Assert.DoesNotContain("StrNcMqttTestNodeMqttDown", Keys(offline));      // one cause, not two

        var ethernet = new DeviceConnectionStatus
        {
            Ethernet = new EthernetConnectionStatus { Status = new NetworkConnectionStatus { IsConnected = true, IsMqttConnected = true, IpAddress = 0x0500A8C0 } }
        };
        var wired = MqttTestReport.Build(DirectOn, Probe(MqttProbeOutcome.Success), ethernet, true, false);
        Assert.Equal("192.168.0.5", wired.Single(l => l.Key == "StrNcMqttTestEthUp").Args[0]);
        Assert.Contains("StrNcMqttTestNodeMqttUp", Keys(wired));
    }

    [Fact]
    public void DirectMode_ADeviceWithoutNetwork_OrWithoutAnAnswer_IsSaidPlainly()
    {
        var bare = MqttTestReport.Build(DirectOn, Probe(MqttProbeOutcome.Success), new DeviceConnectionStatus(), nodeAnswered: true, false);
        Assert.Equal(MqttTestTone.Fail, bare.Single(l => l.Key == "StrNcMqttTestNodeNoNetwork").Tone);

        var silent = MqttTestReport.Build(DirectOn, Probe(MqttProbeOutcome.Success), null, nodeAnswered: false, false);
        Assert.Contains("StrNcMqttTestNodeSilent", Keys(silent));

        var unsaved = MqttTestReport.Build(DirectOn with { UnsavedChanges = true }, Probe(MqttProbeOutcome.Success),
            new DeviceConnectionStatus { Wifi = new WifiConnectionStatus { Status = new NetworkConnectionStatus { IsConnected = true } } }, true, false);
        Assert.Contains("StrNcMqttTestNodeSavedState", Keys(unsaved));
    }

    [Theory]
    [InlineData(MqttProbeOutcome.DnsFailure, null, "StrNcMqttTestDns")]
    [InlineData(MqttProbeOutcome.TcpFailure, "refused", "StrNcMqttTestTcp")]
    [InlineData(MqttProbeOutcome.TlsFailure, "certificate", "StrNcMqttTestTls")]
    [InlineData(MqttProbeOutcome.Rejected, "BadUserNameOrPassword", "StrNcMqttTestBadLogin")]
    [InlineData(MqttProbeOutcome.Rejected, "NotAuthorized", "StrNcMqttTestNotAuthorized")]
    [InlineData(MqttProbeOutcome.Rejected, "ServerUnavailable", "StrNcMqttTestRejected")]
    [InlineData(MqttProbeOutcome.Timeout, null, "StrNcMqttTestTimeout")]
    [InlineData(MqttProbeOutcome.Other, "boom", "StrNcMqttTestOther")]
    public void EveryWayToFailHasItsOwnLine(MqttProbeOutcome outcome, string? detail, string key)
    {
        var lines = MqttTestReport.Build(ProxyOn, Probe(outcome, detail: detail), null, false, false);
        Assert.Equal(key, lines[0].Key);
        Assert.Equal(MqttTestTone.Fail, lines[0].Tone);
    }

    [Fact]
    public void TheUsualMixUpOfPortAndTls_GetsAHint()
    {
        var tlsPortPlain = MqttTestReport.Build(ProxyOn, Probe(MqttProbeOutcome.Other, "mqtt.example:8883", tls: false), null, false, false);
        Assert.Contains("StrNcMqttTestHintNeedsTls", Keys(tlsPortPlain));
        var plainPortTls = MqttTestReport.Build(ProxyOn, Probe(MqttProbeOutcome.TlsFailure, "mqtt.example:1883", tls: true), null, false, false);
        Assert.Contains("StrNcMqttTestHintNoTls", Keys(plainPortTls));
        var fine = MqttTestReport.Build(ProxyOn, Probe(MqttProbeOutcome.Success, "mqtt.example:8883", tls: false), null, false, true);
        Assert.DoesNotContain("StrNcMqttTestHintNeedsTls", Keys(fine));
    }

    [Fact]
    public void AConnectionThatWorksButCarriesNothing_IsPointedOut()
    {
        var noChannel = MqttTestReport.Build(ProxyOn with { AnyChannelUsesMqtt = false }, Probe(MqttProbeOutcome.Success), null, false, true);
        Assert.Contains("StrNcMqttTestNoChannel", Keys(noChannel));
        var mapOnly = MqttTestReport.Build(ProxyOn with { AnyChannelUsesMqtt = false, MapReporting = true }, Probe(MqttProbeOutcome.Success), null, false, true);
        Assert.DoesNotContain("StrNcMqttTestNoChannel", Keys(mapOnly));
        var off = MqttTestReport.Build(ProxyOn with { MqttEnabled = false }, Probe(MqttProbeOutcome.Success), null, false, false);
        Assert.Contains("StrNcMqttTestDisabled", Keys(off));
    }

    [Fact]
    public void EveryLineOfTheTestHasItsTextInBothLanguages()
    {
        string[] keys =
        {
            "StrNcMqttTest", "StrNcDescMqttTest", "StrNcMqttTestRunning", "StrNcMqttTestOk", "StrNcMqttTestOkTls", "StrNcMqttTestPublicBroker",
            "StrNcMqttTestSubOk", "StrNcMqttTestSubDenied", "StrNcMqttTestDns", "StrNcMqttTestTcp", "StrNcMqttTestTls", "StrNcMqttTestBadLogin",
            "StrNcMqttTestNotAuthorized", "StrNcMqttTestRejected", "StrNcMqttTestTimeout", "StrNcMqttTestOther", "StrNcMqttTestHintNeedsTls",
            "StrNcMqttTestHintNoTls", "StrNcMqttTestModeProxy", "StrNcMqttTestProxyUp", "StrNcMqttTestProxyDown", "StrNcMqttTestProxyAfterSave",
            "StrNcMqttTestModeDirect", "StrNcMqttTestNodeSilent", "StrNcMqttTestNodeNoNetwork", "StrNcMqttTestWifiUp", "StrNcMqttTestWifiDown",
            "StrNcMqttTestEthUp", "StrNcMqttTestEthDown", "StrNcMqttTestNodeMqttUp", "StrNcMqttTestNodeMqttDown", "StrNcMqttTestNodeSavedState",
            "StrNcMqttTestDisabled", "StrNcMqttTestNoChannel",
        };
        foreach (var file in new[] { "Strings.de.xaml", "Strings.en.xaml" })
        {
            string text = File.ReadAllText(Path.Combine(RepoRoot(), "MeshhessenClient", "Resources", file));
            foreach (var key in keys) Assert.Contains($"x:Key=\"{key}\"", text);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    // ── questions to the node ───────────────────────────────────────────────

    private const uint Me = 0x12345678;

    [Fact]
    public async Task TheNodeIsAskedForItsConnectionStatus_AndTheAnswerComesBack()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));

        var asking = svc.GetDeviceConnectionStatusAsync(TimeSpan.FromSeconds(5));
        await WaitFor(() => Admins(fake).Any(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetDeviceConnectionStatusRequest));
        fake.Receive(AdminFromNode(new AdminMessage
        {
            GetDeviceConnectionStatusResponse = new DeviceConnectionStatus
            {
                Wifi = new WifiConnectionStatus { Ssid = "mesh", Status = new NetworkConnectionStatus { IsConnected = true, IsMqttConnected = true } }
            }
        }));
        var status = await asking;
        Assert.NotNull(status);
        Assert.True(status!.Wifi.Status.IsMqttConnected);
        Assert.Equal("mesh", status.Wifi.Ssid);
    }

    [Fact]
    public async Task ANodeThatDoesNotAnswer_CostsTheTimeLimit_AndNothingElse()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        Assert.Null(await svc.GetDeviceConnectionStatusAsync(TimeSpan.FromMilliseconds(150)));
        Assert.Null(await svc.GetRingtoneAsync(TimeSpan.FromMilliseconds(150)));
    }

    // ── backup and full restore ─────────────────────────────────────────────

    private static (MeshtasticProtocolService Svc, FakeConnectionService Fake) NodeWithEverything()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        fake.Receive(Frame(new FromRadio
        {
            NodeInfo = new Meshtastic.Protobufs.NodeInfo
            {
                Num = Me,
                User = new User { Id = "!12345678", LongName = "Relais Nord", ShortName = "RNOR" },
                Position = new Position { LatitudeI = 505528001, LongitudeI = 96753003, Altitude = 312 },
            }
        }));
        fake.Receive(Frame(new FromRadio { Config = new Config { Lora = new Config.Types.LoRaConfig { Region = Config.Types.LoRaConfig.Types.RegionCode.Eu868, HopLimit = 4 } } }));
        fake.Receive(Frame(new FromRadio { Config = new Config { Position = new Config.Types.PositionConfig { FixedPosition = true } } }));
        fake.Receive(Frame(new FromRadio
        {
            Config = new Config
            {
                Security = new Config.Types.SecurityConfig
                {
                    PrivateKey = ByteString.CopyFrom(RfcPrivate),
                    PublicKey = ByteString.CopyFrom(new byte[32]),              // deliberately not the fitting one
                    SerialEnabled = true,
                    AdminKey = { ByteString.CopyFrom(Enumerable.Repeat((byte)7, 32).ToArray()) },
                }
            }
        }));
        fake.Receive(Frame(new FromRadio { ModuleConfig = new ModuleConfig { Mqtt = new ModuleConfig.Types.MQTTConfig { Enabled = true, Address = "mqtt.example" } } }));
        fake.Receive(Frame(new FromRadio { Channel = new Channel { Index = 0, Role = Channel.Types.Role.Primary, Settings = new ChannelSettings { Name = "Hessen", Psk = ByteString.CopyFrom(new byte[16]) } } }));
        return (svc, fake);
    }

    [Fact]
    public void TheBackupHoldsWhatAFullRestoreNeeds()
    {
        var (svc, _) = NodeWithEverything();
        var backup = ConfigBackupFile.Parse(svc.BuildConfigBackupJson("Alarm:d=4,o=5,b=120:c,e,g", "Ja|Nein|Bin unterwegs \"gleich\" da"));

        Assert.True(backup.HasPrivateKey);
        Assert.Equal(RfcPrivate, backup.PrivateKey);
        Assert.Equal(RfcPublic, backup.PublicKey);                               // derived, whatever the file says
        Assert.Equal(NodeIdentityRules.Crc32(RfcPublic), backup.KeyNodeNum);
        Assert.True(backup.WantsFixedPosition);
        Assert.Equal(505528001, backup.Position!.LatitudeI);
        Assert.Equal(96753003, backup.Position.LongitudeI);
        Assert.Equal(312, backup.Position.Altitude);
        Assert.Equal("Alarm:d=4,o=5,b=120:c,e,g", backup.Ringtone);
        Assert.Equal("Ja|Nein|Bin unterwegs \"gleich\" da", backup.CannedMessages);

        // without the extras the file is still a backup, and an older file without these entries still reads
        var plain = ConfigBackupFile.Parse(svc.BuildConfigBackupJson());
        Assert.Null(plain.Ringtone);
        Assert.Null(plain.CannedMessages);
        var old = ConfigBackupFile.Parse("{\"nodeId\":\"!0000abcd\",\"config\":[]}");
        Assert.Null(old.Position);
        Assert.False(old.HasPrivateKey);
        Assert.False(old.WantsFixedPosition);
        Assert.Equal(0u, old.KeyNodeNum);
    }

    [Fact]
    public async Task TheBackupAsksTheNodeForRingtoneAndCannedMessages()
    {
        var (svc, fake) = NodeWithEverything();
        var building = svc.BuildConfigBackupJsonAsync();
        await WaitFor(() => Admins(fake).Any(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetRingtoneRequest));
        fake.Receive(AdminFromNode(new AdminMessage { GetRingtoneResponse = "Ton:d=4,o=5,b=100:c" }));
        await WaitFor(() => Admins(fake).Any(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetCannedMessageModuleMessagesRequest));
        fake.Receive(AdminFromNode(new AdminMessage { GetCannedMessageModuleMessagesResponse = "Ja|Nein" }));

        var backup = ConfigBackupFile.Parse(await building);
        Assert.Equal("Ton:d=4,o=5,b=100:c", backup.Ringtone);
        Assert.Equal("Ja|Nein", backup.CannedMessages);
    }

    [Fact]
    public async Task AFullRestoreWritesTheKeysLast_WithThePublicKeyThatFits()
    {
        var (source, _) = NodeWithEverything();
        var backup = ConfigBackupFile.Parse(source.BuildConfigBackupJson("Ton:d=4,o=5,b=100:c", "Ja|Nein"));

        var target = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(target);
        SeedSessionKey(svc);
        await svc.RestoreConfigBackupAsync(backup, includeSecurity: true);
        var sent = Admins(target);

        Assert.Equal(AdminMessage.PayloadVariantOneofCase.BeginEditSettings, sent.First().PayloadVariantCase);
        Assert.Equal(AdminMessage.PayloadVariantOneofCase.CommitEditSettings, sent.Last().PayloadVariantCase);

        // security is the last thing before the commit: the identity must not move while writes still follow
        var beforeCommit = sent[^2];
        Assert.Equal(AdminMessage.PayloadVariantOneofCase.SetConfig, beforeCommit.PayloadVariantCase);
        Assert.Equal(Config.PayloadVariantOneofCase.Security, beforeCommit.SetConfig.PayloadVariantCase);
        var security = beforeCommit.SetConfig.Security;
        Assert.Equal(RfcPrivate, security.PrivateKey.ToByteArray());
        Assert.Equal(RfcPublic, security.PublicKey.ToByteArray());              // the pair that fits, not the one in the file
        Assert.Single(security.AdminKey);                                        // admin keys travel along
        Assert.True(security.SerialEnabled);
        Assert.Single(sent, a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetConfig &&
                                 a.SetConfig.PayloadVariantCase == Config.PayloadVariantOneofCase.Security);

        // and what the handshake never carried
        var position = sent.Single(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetFixedPosition).SetFixedPosition;
        Assert.Equal(505528001, position.LatitudeI);                            // to the last digit
        Assert.Equal(96753003, position.LongitudeI);
        Assert.Equal(312, position.Altitude);
        Assert.Equal("Ton:d=4,o=5,b=100:c", sent.Single(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetRingtoneMessage).SetRingtoneMessage);
        Assert.Equal("Ja|Nein", sent.Single(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetCannedMessageModuleMessages).SetCannedMessageModuleMessages);

        // the position config comes before the coordinates, or its flag would be written over them
        int positionConfig = sent.FindIndex(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetConfig &&
                                                 a.SetConfig.PayloadVariantCase == Config.PayloadVariantOneofCase.Position);
        int coordinates = sent.FindIndex(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetFixedPosition);
        Assert.True(positionConfig >= 0 && positionConfig < coordinates);
    }

    [Fact]
    public async Task SettingsOnly_LeavesTheKeysOfTheDeviceAlone_AndThePositionCanWaitForTheReboot()
    {
        var (source, _) = NodeWithEverything();
        var backup = ConfigBackupFile.Parse(source.BuildConfigBackupJson());

        var target = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(target);
        SeedSessionKey(svc);
        await svc.RestoreConfigBackupAsync(backup, includeSecurity: false);
        var sent = Admins(target);
        Assert.DoesNotContain(sent, a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetConfig &&
                                         a.SetConfig.PayloadVariantCase == Config.PayloadVariantOneofCase.Security);
        Assert.Contains(sent, a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetFixedPosition);

        // when the node number is about to move the coordinates stay out: they are written after the reboot
        var later = new FakeConnectionService(ConnectionType.Tcp);
        var svc2 = new MeshtasticProtocolService(later);
        SeedSessionKey(svc2);
        await svc2.RestoreConfigBackupAsync(backup, includeSecurity: true, progress: null, includeFixedPosition: false);
        Assert.DoesNotContain(Admins(later), a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetFixedPosition);
        Assert.Contains(Admins(later), a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetConfig &&
                                            a.SetConfig.PayloadVariantCase == Config.PayloadVariantOneofCase.Security);
    }

    [Fact]
    public async Task TheFixedPositionIsWrittenFromTheIntegersOfTheBackup()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        SeedSessionKey(svc);
        await svc.SetFixedPositionE7Async(505528001, 96753003, 312);
        var position = Admins(fake).Single(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.SetFixedPosition).SetFixedPosition;
        Assert.Equal(505528001, position.LatitudeI);
        Assert.Equal(96753003, position.LongitudeI);
    }

    [Fact]
    public void WhatARestoreMeansForTheIdentity()
    {
        var (source, _) = NodeWithEverything();
        var backup = ConfigBackupFile.Parse(source.BuildConfigBackupJson());
        uint keyNum = NodeIdentityRules.Crc32(RfcPublic);
        byte[] otherKey = Enumerable.Repeat((byte)9, 32).ToArray();

        // the device the backup came from, by number
        var own = ConfigRestorePlan.For(backup, Me, otherKey, "2.7.21.abc");
        Assert.True(own.SameNode);
        Assert.False(own.CanTakeOverIdentity);

        // renumbered by the 2.8 upgrade: another number, the same key, still the same node
        var renumbered = ConfigRestorePlan.For(backup, keyNum, RfcPublic, "2.8.3.65961e2");
        Assert.True(renumbered.SameNode);
        Assert.False(renumbered.NodeNumberMoves);
        Assert.Equal(keyNum, renumbered.NodeNumAfter);

        // another device on firmware 2.8.3: it becomes the node of the backup, number and all
        var replacement = ConfigRestorePlan.For(backup, 0xAABBCCDD, otherKey, "2.8.3.65961e2");
        Assert.False(replacement.SameNode);
        Assert.True(replacement.CanTakeOverIdentity);
        Assert.True(replacement.NodeNumberMoves);
        Assert.Equal(keyNum, replacement.NodeNumAfter);

        // another device on older firmware: same keys, but it keeps the number from its MAC address
        var older = ConfigRestorePlan.For(backup, 0xAABBCCDD, otherKey, "2.7.21.abc");
        Assert.True(older.CanTakeOverIdentity);
        Assert.False(older.NodeNumberMoves);
        Assert.Equal(0xAABBCCDDu, older.NodeNumAfter);

        // a file without a key can only bring settings
        var keyless = ConfigBackupFile.Parse("{\"nodeId\":\"!0000abcd\",\"config\":[]}");
        var plain = ConfigRestorePlan.For(keyless, 0xAABBCCDD, otherKey, "2.8.3.65961e2");
        Assert.False(plain.SameNode);
        Assert.False(plain.CanTakeOverIdentity);
        Assert.False(plain.NodeNumberMoves);
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static void SeedSessionKey(MeshtasticProtocolService svc) =>
        typeof(MeshtasticProtocolService)
            .GetField("_sessionPasskey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(svc, new byte[] { 1, 2, 3, 4 });

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition(), "waited five seconds for the request to be sent");
    }

    private static byte[] Frame(FromRadio fr)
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

    private static byte[] AdminFromNode(AdminMessage answer) => Frame(new FromRadio
    {
        Packet = new MeshPacket { From = Me, To = Me, Decoded = new Data { Portnum = PortNum.AdminApp, Payload = answer.ToByteString() } }
    });

    private static List<AdminMessage> Admins(FakeConnectionService fake)
    {
        var result = new List<AdminMessage>();
        byte[][] frames;
        // the fake appends from the sending thread: a copy taken in the middle of that is taken again
        try { frames = fake.Written.ToArray(); }
        catch (Exception) { Thread.Sleep(5); frames = fake.Written.ToArray(); }
        foreach (var frame in frames)
        {
            try
            {
                if (frame.Length < 4 || frame[0] != 0x94 || frame[1] != 0xC3) continue;
                var toRadio = ToRadio.Parser.ParseFrom(frame.AsSpan(4).ToArray());
                if (toRadio.PayloadVariantCase != ToRadio.PayloadVariantOneofCase.Packet) continue;
                if (toRadio.Packet.Decoded?.Portnum != PortNum.AdminApp) continue;
                result.Add(AdminMessage.Parser.ParseFrom(toRadio.Packet.Decoded.Payload));
            }
            catch { /* not an admin frame */ }
        }
        return result;
    }
}
