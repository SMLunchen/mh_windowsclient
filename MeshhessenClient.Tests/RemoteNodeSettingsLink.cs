using System.Collections.Concurrent;
using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Kind = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;

namespace MeshhessenClient.Tests;

/// <summary>
/// The scripted remote node of the remote administration tests (<see cref="RemoteAdmin2Target"/>) with what
/// the full settings window asks for on top: the power section, every module section, the ringtone, the
/// canned messages and the connection status. Everything else (owner, the other sections, channels, the
/// acknowledgement or refusal of writes, the passkey check, the record of what arrived) stays with the node
/// underneath, so <see cref="Node"/> is what the tests look at.
/// </summary>
internal sealed class RemoteNodeSettingsLink : IConnectionService
{
    public readonly RemoteAdmin2Target Node = new();
    private readonly BlockingCollection<Action> _answers = new();

    public RemoteNodeSettingsLink()
    {
        Node.DataReceived += (_, data) => DataReceived?.Invoke(this, data);
        // the node underneath stays silent for what is answered here, and for what a test wants unanswered
        Node.Drop = message => Mine(message) || Silent?.Invoke(message) == true;
        new Thread(() =>
        {
            foreach (var answer in _answers.GetConsumingEnumerable())
            {
                Thread.Sleep(5);
                try { answer(); } catch { /* a test that already ended */ }
            }
        }) { IsBackground = true, Name = "RemoteNodeSettingsLink" }.Start();

        void Mod(ModType type, Action<ModuleConfig> set) { var m = new ModuleConfig(); set(m); Modules[type] = m; }
        Mod(ModType.MqttConfig, m => m.Mqtt = FakeNodeConfigTarget.Filled<ModuleConfig.Types.MQTTConfig>());
        Mod(ModType.TelemetryConfig, m => m.Telemetry = FakeNodeConfigTarget.Filled<ModuleConfig.Types.TelemetryConfig>());
        Mod(ModType.NeighborinfoConfig, m => m.NeighborInfo = FakeNodeConfigTarget.Filled<ModuleConfig.Types.NeighborInfoConfig>());
        Mod(ModType.StoreforwardConfig, m => m.StoreForward = FakeNodeConfigTarget.Filled<ModuleConfig.Types.StoreForwardConfig>());
        Mod(ModType.ExtnotifConfig, m => m.ExternalNotification = FakeNodeConfigTarget.Filled<ModuleConfig.Types.ExternalNotificationConfig>());
        Mod(ModType.CannedmsgConfig, m => m.CannedMessage = FakeNodeConfigTarget.Filled<ModuleConfig.Types.CannedMessageConfig>());
        Mod(ModType.RangetestConfig, m => m.RangeTest = FakeNodeConfigTarget.Filled<ModuleConfig.Types.RangeTestConfig>());
        Mod(ModType.SerialConfig, m => m.Serial = FakeNodeConfigTarget.Filled<ModuleConfig.Types.SerialConfig>());
        Mod(ModType.AudioConfig, m => m.Audio = FakeNodeConfigTarget.Filled<ModuleConfig.Types.AudioConfig>());
        Mod(ModType.RemotehardwareConfig, m => m.RemoteHardware = FakeNodeConfigTarget.Filled<ModuleConfig.Types.RemoteHardwareConfig>());
        Mod(ModType.AmbientlightingConfig, m => m.AmbientLighting = FakeNodeConfigTarget.Filled<ModuleConfig.Types.AmbientLightingConfig>());
        Mod(ModType.DetectionsensorConfig, m => m.DetectionSensor = FakeNodeConfigTarget.Filled<ModuleConfig.Types.DetectionSensorConfig>());
        Mod(ModType.PaxcounterConfig, m => m.Paxcounter = FakeNodeConfigTarget.Filled<ModuleConfig.Types.PaxcounterConfig>());
        Mod(ModType.TakConfig, m => m.Tak = FakeNodeConfigTarget.Filled<ModuleConfig.Types.TAKConfig>());
        Mod(ModType.TrafficmanagementConfig, m => m.TrafficManagement = FakeNodeConfigTarget.Filled<ModuleConfig.Types.TrafficManagementConfig>());
    }

    // ── what the node holds on top of RemoteAdmin2Target ──
    public Config.Types.PowerConfig Power = FakeNodeConfigTarget.Filled<Config.Types.PowerConfig>();
    public readonly Dictionary<ModType, ModuleConfig> Modules = new();
    public string? Ringtone = "24:d=32,o=5,b=565:f6,p,f6,4p,p,f6,p,f6,2p";
    public string? CannedMessages = "Ja|Nein|Bin unterwegs";

    /// <summary>Messages for which this returns true get no answer at all (reads and writes).</summary>
    public Func<AdminMessage, bool>? Silent;

    public ConnectionType Type => ConnectionType.Tcp;
    public string DisplayName => "remote node with every section";
    public bool IsConnected => true;
#pragma warning disable CS0067
    public event EventHandler<bool>? ConnectionStateChanged;
#pragma warning restore CS0067
    public event EventHandler<byte[]>? DataReceived;

    public Task ConnectAsync(ConnectionParameters parameters) => Task.CompletedTask;
    public void Disconnect() { }

    public void Dispose()
    {
        _answers.CompleteAdding();
        Node.Dispose();
    }

    /// <summary>A protocol service on this link that already knows its own node number.</summary>
    public MeshtasticProtocolService NewService()
    {
        var service = new MeshtasticProtocolService(this);
        Node.Feed(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = RemoteAdmin2Target.Me } });
        return service;
    }

    /// <summary>How often a message of this kind reached the node.</summary>
    public int Count(Kind kind) => Node.Kinds.Count(k => k == kind);

    /// <summary>The gets for one config section that reached the node.</summary>
    public int ConfigGets(CfgType type) =>
        Node.Received.Count(m => m.PayloadVariantCase == Kind.GetConfigRequest && m.GetConfigRequest == type);

    public int ModuleGets(ModType type) =>
        Node.Received.Count(m => m.PayloadVariantCase == Kind.GetModuleConfigRequest && m.GetModuleConfigRequest == type);

    private static bool Mine(AdminMessage m) => m.PayloadVariantCase switch
    {
        Kind.GetModuleConfigRequest => true,
        Kind.GetRingtoneRequest => true,
        Kind.GetCannedMessageModuleMessagesRequest => true,
        Kind.GetDeviceConnectionStatusRequest => true,
        Kind.GetConfigRequest => m.GetConfigRequest == CfgType.PowerConfig,
        _ => false,
    };

    public async Task WriteAsync(byte[] data)
    {
        await Node.WriteAsync(data);   // records it; throws when the test broke the connection
        var toRadio = ToRadio.Parser.ParseFrom(data.AsSpan(4).ToArray());
        if (toRadio.PayloadVariantCase != ToRadio.PayloadVariantOneofCase.Packet) return;
        var packet = toRadio.Packet;
        if (packet.To != RemoteAdmin2Target.Node || packet.Decoded?.Portnum != PortNum.AdminApp) return;
        var message = AdminMessage.Parser.ParseFrom(packet.Decoded.Payload);
        if (!Mine(message)) return;
        _answers.Add(() => Answer(packet.Id, message));
    }

    private void Answer(uint id, AdminMessage message)
    {
        if (Silent?.Invoke(message) == true) return;
        if (Node.Refuse?.Invoke(message) is { } error)
        {
            Node.Feed(RemoteAdmin2Target.RoutingPacket(RemoteAdmin2Target.Node, id, error));
            return;
        }
        var answer = new AdminMessage { SessionPasskey = ByteString.CopyFrom(Node.Passkey) };
        switch (message.PayloadVariantCase)
        {
            case Kind.GetConfigRequest:
                answer.GetConfigResponse = new Config { Power = Power.Clone() };
                break;
            case Kind.GetModuleConfigRequest:
                if (message.GetModuleConfigRequest == ModType.MeshbeaconConfig)
                    answer.GetModuleConfigResponse = new ModuleConfig { MeshBeacon = Node.MeshBeacon.Clone() };
                else if (Modules.TryGetValue(message.GetModuleConfigRequest, out var module))
                    answer.GetModuleConfigResponse = module.Clone();
                else
                    return;   // a build without the module says nothing useful
                break;
            case Kind.GetRingtoneRequest:
                if (Ringtone == null) return;
                answer.GetRingtoneResponse = Ringtone;
                break;
            case Kind.GetCannedMessageModuleMessagesRequest:
                if (CannedMessages == null) return;
                answer.GetCannedMessageModuleMessagesResponse = CannedMessages;
                break;
            case Kind.GetDeviceConnectionStatusRequest:
                answer.GetDeviceConnectionStatusResponse = new DeviceConnectionStatus
                {
                    Wifi = new WifiConnectionStatus { Ssid = "Huette", Rssi = -61 },
                };
                break;
            default:
                return;
        }
        Node.Feed(RemoteAdmin2Target.AdminPacket(RemoteAdmin2Target.Node, answer, id));
    }
}
