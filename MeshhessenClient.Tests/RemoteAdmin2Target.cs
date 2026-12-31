using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
// The main project maps these via global usings; the test project must name them explicitly.
using BluetoothConfig = Meshtastic.Protobufs.Config.Types.BluetoothConfig;
using ChannelRole = Meshtastic.Protobufs.Channel.Types.Role;
using DeviceConfig = Meshtastic.Protobufs.Config.Types.DeviceConfig;
using DisplayConfig = Meshtastic.Protobufs.Config.Types.DisplayConfig;
using GpsMode = Meshtastic.Protobufs.Config.Types.PositionConfig.Types.GpsMode;
using LoRaConfig = Meshtastic.Protobufs.Config.Types.LoRaConfig;
using MeshBeaconConfig = Meshtastic.Protobufs.ModuleConfig.Types.MeshBeaconConfig;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;
using NetworkConfig = Meshtastic.Protobufs.Config.Types.NetworkConfig;
using PositionConfig = Meshtastic.Protobufs.Config.Types.PositionConfig;
using RebroadcastMode = Meshtastic.Protobufs.Config.Types.DeviceConfig.Types.RebroadcastMode;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;
using Role = Meshtastic.Protobufs.Config.Types.DeviceConfig.Types.Role;
using SecurityConfig = Meshtastic.Protobufs.Config.Types.SecurityConfig;

namespace MeshhessenClient.Tests;

/// <summary>
/// A node on the other side of a fake connection, for the remote administration tests: it answers the gets
/// the way the firmware does (the answer carries the id of the request and the session passkey), acknowledges
/// writes, and can be told to stay silent, to refuse, or to insist on its current passkey. Answers come from
/// a thread of its own a moment later, in the order the packets went out (not from the thread pool: the
/// tests run on it, and a busy pool must not turn an answer into a timeout).
/// </summary>
internal sealed class RemoteAdmin2Target : IConnectionService
{
    public const uint Me = 0x11;
    public const uint Node = 0x42;

    private readonly object _lock = new();
    private readonly List<AdminMessage> _received = new();
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _answers = new();

    public RemoteAdmin2Target()
    {
        new Thread(() =>
        {
            foreach (var answer in _answers.GetConsumingEnumerable())
            {
                Thread.Sleep(5);
                try { answer(); } catch { /* a test that already ended */ }
            }
        }) { IsBackground = true, Name = "RemoteAdmin2Target" }.Start();
    }

    public ConnectionType Type => ConnectionType.Tcp;
    public string DisplayName => "remote target";
    public bool IsConnected => true;
#pragma warning disable CS0067
    public event EventHandler<bool>? ConnectionStateChanged;
#pragma warning restore CS0067
    public event EventHandler<byte[]>? DataReceived;

    // ── what the node holds ──────────────────────────────────────────────────
    public byte[] Passkey = { 1, 2, 3, 4, 5, 6, 7, 8 };
    public string Firmware = "2.8.3.65961e2";
    public bool CanShutdown = true;
    public User Owner = new() { Id = "!00000042", LongName = "Berg Nord", ShortName = "BN", HwModel = HardwareModel.HeltecV3, IsUnmessagable = true };
    public DeviceConfig Device = new() { Role = Role.Client, NodeInfoBroadcastSecs = 10800, RebroadcastMode = RebroadcastMode.LocalOnly, ButtonGpio = 7 };
    public PositionConfig Position = new() { GpsMode = GpsMode.NotPresent, PositionBroadcastSecs = 6 * 3600, GpsUpdateInterval = 120, PositionFlags = 811 };
    public LoRaConfig Lora = new() { UsePreset = true, Region = Region.Eu868, ModemPreset = ModemPreset.LongFast, HopLimit = 3, TxPower = 27, TxEnabled = true, ChannelNum = 1, Sx126XRxBoostedGain = true };
    public BluetoothConfig Bluetooth = new() { Enabled = true, Mode = BluetoothConfig.Types.PairingMode.FixedPin, FixedPin = 123456 };
    public NetworkConfig Network = new() { WifiEnabled = true, WifiSsid = "Huette", WifiPsk = "sekrit", NtpServer = "meshtastic.pool.ntp.org" };
    public DisplayConfig Display = new() { ScreenOnSecs = 600, Oled = DisplayConfig.Types.OledType.OledSh1106 };
    public SecurityConfig Security = new() { PublicKey = ByteString.CopyFrom(Key(0x50)), SerialEnabled = true };
    public MeshBeaconConfig MeshBeacon = new() { Flags = 1 | 16, BroadcastMessage = "Hallo" };

    // ── how it behaves ───────────────────────────────────────────────────────
    /// <summary>Messages for which this returns true get no answer at all.</summary>
    public Func<AdminMessage, bool>? Drop;
    /// <summary>A routing error to answer a message with, or null to handle it normally.</summary>
    public Func<AdminMessage, Routing.Types.Error?>? Refuse;
    /// <summary>Like the firmware: a write whose passkey is not the current one gets ADMIN_BAD_SESSION_KEY.</summary>
    public bool CheckPasskey;
    /// <summary>The connection to our own node is broken: every write throws.</summary>
    public bool ThrowOnWrite;

    public static byte[] Key(byte seed) => Enumerable.Range(0, 32).Select(i => (byte)(seed + i)).ToArray();

    /// <summary>A target with a protocol service on top that already knows its own node number.</summary>
    public static (MeshtasticProtocolService Service, RemoteAdmin2Target Target) Create()
    {
        var target = new RemoteAdmin2Target();
        return (target.NewService(), target);
    }

    /// <summary>Another protocol service on the same connection, as after a reconnect of the client.</summary>
    public MeshtasticProtocolService NewService()
    {
        var service = new MeshtasticProtocolService(this);
        Feed(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } });
        return service;
    }

    /// <summary>Every admin message that reached the node, in order.</summary>
    public List<AdminMessage> Received
    {
        get { lock (_lock) { return _received.ToList(); } }
    }

    /// <summary>The kinds of the messages that reached the node, in order.</summary>
    public List<AdminMessage.PayloadVariantOneofCase> Kinds => Received.Select(m => m.PayloadVariantCase).ToList();

    /// <summary>The writes (everything that is not a get), in order.</summary>
    public List<AdminMessage> Writes => Received.Where(m => !IsGet(m)).ToList();

    private static bool IsGet(AdminMessage m) => m.PayloadVariantCase.ToString().EndsWith("Request", StringComparison.Ordinal);

    public static byte[] Frame(FromRadio fr)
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

    public void Feed(FromRadio fr) => DataReceived?.Invoke(this, Frame(fr));

    /// <summary>An admin message from <paramref name="from"/> as the mesh delivers it.</summary>
    public static FromRadio AdminPacket(uint from, AdminMessage message, uint requestId) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = Me, Id = (uint)Random.Shared.Next(1, int.MaxValue), HopStart = 3, HopLimit = 3,
            Decoded = new Data { Portnum = PortNum.AdminApp, Payload = message.ToByteString(), RequestId = requestId },
        },
    };

    public static FromRadio RoutingPacket(uint from, uint requestId, Routing.Types.Error error) => new()
    {
        Packet = new MeshPacket
        {
            From = from, To = Me, Id = (uint)Random.Shared.Next(1, int.MaxValue), HopStart = 3, HopLimit = 3,
            Decoded = new Data
            {
                Portnum = PortNum.RoutingApp, RequestId = requestId,
                Payload = new Routing { ErrorReason = error }.ToByteString(),
            },
        },
    };

    public Task ConnectAsync(ConnectionParameters parameters) => Task.CompletedTask;
    public void Disconnect() { }
    public void Dispose() => _answers.CompleteAdding();

    public Task WriteAsync(byte[] data)
    {
        if (ThrowOnWrite) throw new InvalidOperationException("connection is closed");
        var toRadio = ToRadio.Parser.ParseFrom(data.AsSpan(4).ToArray());
        if (toRadio.PayloadVariantCase != ToRadio.PayloadVariantOneofCase.Packet) return Task.CompletedTask;
        var packet = toRadio.Packet;
        if (packet.To != Node || packet.Decoded?.Portnum != PortNum.AdminApp) return Task.CompletedTask;
        var message = AdminMessage.Parser.ParseFrom(packet.Decoded.Payload);
        lock (_lock) { _received.Add(message); }
        _answers.Add(() => Answer(packet.Id, message));
        return Task.CompletedTask;
    }

    private void Answer(uint id, AdminMessage message)
    {
        if (Drop?.Invoke(message) == true) return;
        if (Refuse?.Invoke(message) is { } error)
        {
            Feed(RoutingPacket(Node, id, error));
            return;
        }
        if (!IsGet(message))
        {
            bool stale = CheckPasskey && !message.SessionPasskey.Span.SequenceEqual(Passkey);
            Feed(RoutingPacket(Node, id, stale ? Routing.Types.Error.AdminBadSessionKey : Routing.Types.Error.None));
            return;
        }

        var answer = new AdminMessage { SessionPasskey = ByteString.CopyFrom(Passkey) };
        switch (message.PayloadVariantCase)
        {
            case AdminMessage.PayloadVariantOneofCase.GetDeviceMetadataRequest:
                answer.GetDeviceMetadataResponse = new DeviceMetadata
                    { FirmwareVersion = Firmware, CanShutdown = CanShutdown, HwModel = HardwareModel.HeltecV3 };
                break;
            case AdminMessage.PayloadVariantOneofCase.GetOwnerRequest:
                answer.GetOwnerResponse = Owner.Clone();
                break;
            case AdminMessage.PayloadVariantOneofCase.GetChannelRequest:
                int index = (int)message.GetChannelRequest - 1;
                answer.GetChannelResponse = new Channel
                {
                    Index = index,
                    Role = index == 0 ? ChannelRole.Primary : index == 1 ? ChannelRole.Secondary : ChannelRole.Disabled,
                    Settings = new ChannelSettings { Name = index == 0 ? "Hessen" : index == 1 ? "Nord" : "", Psk = ByteString.CopyFrom(1) },
                };
                break;
            case AdminMessage.PayloadVariantOneofCase.GetModuleConfigRequest:
                answer.GetModuleConfigResponse = new ModuleConfig { MeshBeacon = MeshBeacon.Clone() };
                break;
            case AdminMessage.PayloadVariantOneofCase.GetConfigRequest:
                answer.GetConfigResponse = (int)message.GetConfigRequest switch
                {
                    0 => new Config { Device = Device.Clone() },
                    1 => new Config { Position = Position.Clone() },
                    3 => new Config { Network = Network.Clone() },
                    4 => new Config { Display = Display.Clone() },
                    5 => new Config { Lora = Lora.Clone() },
                    6 => new Config { Bluetooth = Bluetooth.Clone() },
                    7 => new Config { Security = Security.Clone() },
                    _ => new Config { Sessionkey = new Config.Types.SessionkeyConfig() },
                };
                break;
            default:
                return;
        }
        Feed(AdminPacket(Node, answer, id));
    }
}
