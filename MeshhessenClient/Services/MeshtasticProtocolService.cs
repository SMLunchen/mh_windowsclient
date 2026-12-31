using System.Text;
using Google.Protobuf;
using Meshtastic.Protobufs;
using MeshhessenClient.Models;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using ProtoNodeInfo = Meshtastic.Protobufs.NodeInfo;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;
using TracerouteResult = MeshhessenClient.Models.TracerouteResult;

namespace MeshhessenClient.Services;

public partial class MeshtasticProtocolService : Firmware.IFirmwareDeviceLink
{
    private readonly IConnectionService _connectionService;
    private readonly List<byte> _receiveBuffer = new();

    // RX diagnostics (reset on init) — always counted, independent of debug flags,
    // so a "device stays silent" report can be diagnosed from the default log.
    private long _statBytesReceived;
    private int  _statFramesParsed;
    private long _statTextBytes;    // bytes that were actually printable ASCII
    private long _statBinaryBytes;  // non-protobuf, non-ASCII bytes (garbage / wrong baud)
    // Rolling capture of the most recent device text lines (always, even without
    // debug) so the DIAG timeout dump shows what the device actually said.
    private readonly Queue<string> _recentDeviceLines = new();
    // First chunk of unrecognised bytes, kept for the DIAG hex dump
    private byte[]? _firstUnknownBytes;
    private uint _myNodeId;
    private DeviceInfo? _myDeviceInfo;
    private readonly Dictionary<uint, ModelNodeInfo> _knownNodes = new();
    // Nodes we recently sent an explicit want_response info-request to (UserInfo/Position/
    // Telemetry/…). An encrypted reply from such a node is that request's response, not a chat
    // DM, so we buffer it for portnum-routing instead of surfacing an "[Encrypted message]".
    private readonly Dictionary<uint, DateTime> _recentInfoRequests = new();
    private static readonly TimeSpan InfoReplyWindow = TimeSpan.FromSeconds(30);
    private readonly List<Channel> _tempChannels = new();
    private bool _configComplete = false;
    private LoRaConfig? _currentLoRaConfig;

    // --- Virtual Node config snapshot -------------------------------------
    // Transport-agnostic: recorded for EVERY parsed FromRadio (serial, BLE and
    // TCP), during init AND on later live updates, then retained for the whole
    // connection. The Virtual Node replays this to a TCP client that connects at
    // ANY time — including long after init, or when the VN is enabled late —
    // instead of depending on catching the one-time init frame stream live.
    private readonly object _snapLock = new();
    private byte[]? _snapMyInfo;
    private byte[]? _snapMetadata;
    private readonly Dictionary<int, byte[]> _snapChannels = new();       // channel index → framed FromRadio
    private readonly Dictionary<int, byte[]> _snapConfigs = new();        // Config.PayloadVariantCase → frame
    private readonly Dictionary<int, byte[]> _snapModuleConfigs = new();  // ModuleConfig.PayloadVariantCase → frame
    private readonly Dictionary<uint, byte[]> _snapNodes = new();         // nodeNum → frame
    private bool _snapConfigComplete;
    private bool _isInitializing = false;
    private bool _isDisconnecting = false; // Flag für sauberes Beenden
    private readonly object _dataLock = new(); // Lock für Thread-Safety
    private int _packetCount = 0;
    private DateTime _lastPacketTime = DateTime.MinValue;
    private bool _debugSerial = false;
    private bool _logSecrets = false;
    private bool _debugDevice = false;
    private readonly HashSet<int> _receivedChannelResponses = new(); // Tracks which channel indices we got via GetChannelResponse
    private byte[] _sessionPasskey = Array.Empty<byte>(); // Session key from admin responses (required for write operations)

    // Remote admin state — per-node session keys and pending request completions
    private readonly Dictionary<uint, byte[]> _remoteSessionKeys = new();
    private readonly Dictionary<uint, TaskCompletionSource<AdminMessage>> _pendingRemoteRequests = new();
    // Request-ID → (node, TCS): lets a ROUTING_APP NAK fail the pending admin request
    // immediately with a reason instead of silently running into the timeout.
    private readonly Dictionary<uint, (uint NodeId, TaskCompletionSource<AdminMessage> Tcs)> _pendingRemoteByReqId = new();
    /// <summary>Routing error of the most recent remote-admin NAK (null = no NAK; request either
    /// succeeded or timed out). Read by RemoteAdminWindow to show *why* a request failed.</summary>
    public Routing.Types.Error? LastRemoteAdminError { get; private set; }
    private DateTime _lastValidPacketTime = DateTime.MinValue;
    private int _consecutiveTextChunks = 0;
    private bool _recoveryInProgress = false;
    private readonly StringBuilder _textLineBuffer = new(); // Sammelt unvollständige Textzeilen
    private DateTime _bufferWaitingSince = DateTime.MinValue; // Tracks when we started waiting for a partial packet
    private const int MAX_PACKET_LENGTH = 512; // Per Meshtastic spec: >512 = corrupted

    public event EventHandler<MessageItem>? MessageReceived;
    /// <summary>Raised on a ROUTING_APP ACK/NAK for one of our sent packets. Carries who answered
    /// (the addressed node = a receipt; our own node = the firmware's implicit ack for a relay's
    /// rebroadcast, or its own NAK), the routing error and the FW 2.8 ack proof — the UI decides
    /// delivered / relayed / failed from that (<see cref="MeshhessenClient.Models.MessageItem.ApplyDelivery"/>).</summary>
    public event EventHandler<MeshhessenClient.Models.DeliveryUpdate>? MessageDeliveryUpdated;
    /// <summary>Fires with a copy of every text / reaction packet this client sent, stamped as the device would
    /// hand it to a phone (from = our node, rx_time = now, pki flag for an end-to-end DM). The Virtual Node
    /// replays it to connected phone apps so their conversation shows what was typed on the PC (#100) — the
    /// firmware itself only echoes a client's own packet when it is addressed to the node.</summary>
    public event EventHandler<MeshPacket>? LocalPacketSent;
    public event EventHandler<ModelNodeInfo>? NodeInfoReceived;
    /// <summary>Raised when the internal known-node cache is cleared (see <see cref="ClearKnownNodes"/>).</summary>
    public event EventHandler? NodeDbCleared;
    public event EventHandler<ChannelInfo>? ChannelInfoReceived;
    public event EventHandler<LoRaConfig>? LoRaConfigReceived;
    public event EventHandler<DeviceConfig>? DeviceConfigReceived;
    public event EventHandler<PositionConfig>? PositionConfigReceived;
    public event EventHandler<PowerConfig>? PowerConfigReceived;
    public event EventHandler<NetworkConfig>? NetworkConfigReceived;
    public event EventHandler<DisplayConfig>? DisplayConfigReceived;
    public event EventHandler<MQTTConfig>? MqttConfigReceived;
    public event EventHandler<TelemetryConfig>? TelemetryConfigReceived;
    public event EventHandler<BluetoothConfig>? BluetoothConfigReceived;
    public event EventHandler<NeighborInfoConfig>? NeighborInfoConfigReceived;
    public event EventHandler<StoreForwardConfig>? StoreForwardConfigReceived;
    public event EventHandler<StatusMessageConfig>? StatusMessageConfigReceived;
    public event EventHandler<MeshBeaconConfig>? MeshBeaconConfigReceived;
    public event EventHandler<AudioConfig>? AudioConfigReceived;
    public event EventHandler<RemoteHardwareConfig>? RemoteHardwareConfigReceived;
    public event EventHandler<AmbientLightingConfig>? AmbientLightingConfigReceived;
    public event EventHandler<DetectionSensorConfig>? DetectionSensorConfigReceived;
    public event EventHandler<PaxcounterConfig>? PaxcounterConfigReceived;
    public event EventHandler<TAKConfig>? TakConfigReceived;
    /// <summary>A node broadcast its free-text status (port 36); empty = cleared.</summary>
    public event EventHandler<(uint NodeId, string Status)>? NodeStatusReceived;
    /// <summary>Display-mirroring chunks (FW 2.8, local connection only).</summary>
    public event EventHandler<Meshtastic.Protobufs.DisplayFrame>? DisplayFrameReceived;
    public event EventHandler<Meshtastic.Protobufs.DisplayPalette>? DisplayPaletteReceived;
    /// <summary>Text of a FromRadio.client_notification (e.g. the firmware's answer to an OTA request).</summary>
    public event EventHandler<string>? ClientNotificationReceived;
    /// <summary>Every FromRadio.client_notification with its type (FW 2.8.3) and level — the UI shows it
    /// localized. Fires for typed notices without text as well.</summary>
    public event EventHandler<MeshhessenClient.Models.DeviceNotice>? DeviceNoticeReceived;
    public event EventHandler<ExternalNotificationConfig>? ExternalNotificationConfigReceived;
    public event EventHandler<CannedMessageConfig>? CannedMessageConfigReceived;
    public event EventHandler<RangeTestConfig>? RangeTestConfigReceived;
    public event EventHandler<SerialConfig>? SerialConfigReceived;
    public event EventHandler<SecurityConfig>? SecurityConfigReceived;
    public event EventHandler<User>? OwnerReceived;
    public event EventHandler<DeviceInfo>? DeviceInfoReceived;
    public event EventHandler<int>? PacketCountChanged;
    public event EventHandler<TracerouteResult>? TracerouteReceived;
    public event EventHandler<(uint ReplyId, string Emoji, uint FromId)>? ReactionReceived;
    public event EventHandler<(uint NodeId, float BatteryPercent, float Voltage)>? DeviceTelemetryReceived;
    /// <summary>The connected node sent its LocalStats (bad packets, noise floor, counters).</summary>
    public event EventHandler? OwnLocalStatsReceived;
    /// <summary>Fired when rx_time of a received packet differs from local UTC by more than <see cref="TimeDriftThresholdSeconds"/>.</summary>
    public event EventHandler<int>? TimeDriftDetected;  // arg: observed drift in seconds
    public event EventHandler<TelemetryDatabaseService.WaypointEntry>? WaypointReceived;
    public event EventHandler<uint>? WaypointDeleted;
    /// <summary>Raised when the radio sends an MqttClientProxyMessage (device→broker direction).</summary>
    public event EventHandler<MqttClientProxyMessage>? MqttProxyMessageReceived;
    /// <summary>Fired with each complete raw framed packet from the physical node (0x94 0xC3 + len + payload).</summary>
    public event EventHandler<byte[]>? RawFrameReceived;

    /// <summary>Funk-Echo: another station sent a directed request to our node
    /// (NodeInfo/Position/Telemetry/Traceroute with want_response, or any foreign admin packet).</summary>
    public event EventHandler<MeshhessenClient.Models.RequestEchoEvent>? RequestEchoReceived;

    /// <summary>Every decoded packet from another node once initialised (not the connect backlog) —
    /// feeds the live situation map in the Funk-Echo window. Raised on the protocol thread.</summary>
    public event EventHandler<MeshhessenClient.Models.PacketObservation>? PacketObserved;

    /// <summary>Injects a FromRadio payload originating from a VN client into the local processing pipeline.</summary>
    public void ProcessExternalPacket(byte[] fromRadioPayload)
    {
        try
        {
            var fr = FromRadio.Parser.ParseFrom(fromRadioPayload);
            if (fr.PayloadVariantCase != FromRadio.PayloadVariantOneofCase.Packet) return;

            var packet = fr.Packet;
            // Skip outgoing traceroute requests — the response will arrive via the normal physical path
            if (packet.Decoded != null && packet.Decoded.WantResponse && (int)packet.Decoded.Portnum == 70)
                return;

            // If the sender didn't fill in 'from', attribute the packet to our own node
            if (packet.From == 0 && _myNodeId != 0)
                packet.From = _myNodeId;

            ProcessPacket(fr.ToByteArray());
        }
        catch (Exception ex)
        {
            Logger.Error($"[VN inject] ProcessExternalPacket error: {ex.Message}");
        }
    }
    public int TimeDriftThresholdSeconds { get; set; } = 300; // 5 minutes

    private DateTime _lastDriftCheck = DateTime.MinValue;

    private TelemetryDatabaseService? _db;
    /// <summary>Names/hardware/role we stored for nodes earlier (telemetry.db node_identity), loaded once per
    /// connection. Names a NodeDB row the device only knows by id. Guarded by _dataLock.</summary>
    private Dictionary<uint, TelemetryDatabaseService.NodeIdentity> _identityCache = new();
    private NodeKeyService? _nodeKeyService;
    private PskMismatchAction _pskMismatchAction = PskMismatchAction.Overwrite;
    private readonly PkiDecryptionService _pkiDecrypt = new();
    private byte[]? _myPublicKey;   // our node's Curve25519 public key (from SecurityConfig)

    // --- Retroactive PKI decryption for DMs -------------------------------
    // A PKI-encrypted DM addressed to us that we can't decrypt yet (we lack the
    // sender's public key, or it rotated) is buffered here and its NodeInfo is
    // actively requested. Once the key arrives, the buffered ciphertext is
    // decrypted and the already-displayed placeholder is updated in place.
    // Channels/broadcasts are excluded — PKI is 1:1, so this only applies to DMs.
    private sealed class PendingPkiDm
    {
        public MeshhessenClient.Models.MessageItem Item = null!;  // carries the ciphertext in Item.PkiCipher
        public DateTime AddedAt;
    }
    private readonly Dictionary<uint, List<PendingPkiDm>> _pendingPki = new();
    private readonly Dictionary<uint, DateTime> _lastNodeInfoRequest = new();
    // Last VALID channel index (0–7) we decoded a packet from a node on. Used to
    // send NodeInfo requests on a reachable channel — an undecryptable packet only
    // carries the channel *hash* (e.g. 117), which is not a valid channel index.
    private readonly Dictionary<uint, uint> _lastGoodChannel = new();
    private DateTime _lastAutoNodeInfoAt = DateTime.MinValue; // global burst-guard for channel auto-requests
    private static readonly TimeSpan MinAutoRequestGap = TimeSpan.FromSeconds(8);
    private readonly object _pendingPkiLock = new();
    private static readonly TimeSpan NodeInfoRequestInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PendingPkiTtl = TimeSpan.FromMinutes(30);
    private const int MaxPendingPerNode = 20;

    /// <summary>Fired when a previously-encrypted DM was decrypted after its
    /// sender's key arrived; the UI updates the existing message in place.</summary>
    public event EventHandler<PkiLateDecryptedEventArgs>? PkiMessageDecrypted;

    // --- Buffered positions for not-yet-known nodes -----------------------
    // A Position from a node we have no NodeInfo for yet is kept here (instead of
    // being discarded) and applied to the node once it becomes known.
    /// <summary>True when the packet reached us directly over RF: not via MQTT and exactly 0 hops
    /// (hop_start set and still equal to hop_limit). An unknown hop count (hop_start 0, firmware before
    /// 2.3) is NOT direct — as in the Android app. Relayed packets carry the LAST HOP's SNR/RSSI,
    /// which must never be attributed to the originator's link quality.</summary>
    private static bool IsDirectRx(MeshPacket p) =>
        !p.ViaMqtt && p.HopStart != 0 && p.HopLimit == p.HopStart;

    private sealed class PendingPosition
    {
        public double Latitude, Longitude;
        public int Altitude;
        public float? GroundSpeed, GroundTrack;
        public int Rssi;
        public float Snr;
        public bool Direct;   // SNR/RSSI usable as the node's own link quality
        public int PrecisionBits;
        public DateTime AddedAt;
    }
    private readonly Dictionary<uint, PendingPosition> _pendingPositions = new(); // guarded by _dataLock
    private static readonly TimeSpan PendingPositionTtl = TimeSpan.FromHours(6);
    private const int MaxPendingPositions = 500;

    private const byte PACKET_START_BYTE_1 = 0x94;
    private const byte PACKET_START_BYTE_2 = 0xC3;

    /// <summary>Current display name for a node from the live node DB, or null if unknown.
    /// Used to resolve stale "!hex" names in restored chat history.</summary>
    public string? GetKnownNodeName(uint nodeId)
    {
        lock (_dataLock)
        {
            return _knownNodes.TryGetValue(nodeId, out var n) && !ModelNodeInfo.IsPlaceholderName(n.Name, nodeId)
                ? n.Name : null;
        }
    }

    public MeshtasticProtocolService(IConnectionService connectionService)
    {
        _connectionService = connectionService;
        _connectionService.DataReceived += OnDataReceived;
    }

    public void SetDatabase(TelemetryDatabaseService db)
    {
        _db = db;
        // Identities the device NodeDB may have forgotten (see HandleNodeInfo) — one query per connection.
        try
        {
            var ids = db.GetNodeIdentities();
            lock (_dataLock) { _identityCache = ids; }
        }
        catch (Exception ex) { Logger.Error($"Node identity cache load failed: {ex.Message}"); }
        LoadRetiredNodes(db);
    }

    public void SetNodeKeyService(NodeKeyService service)
    {
        _nodeKeyService = service;
    }

    public void SetPskMismatchAction(PskMismatchAction action)
    {
        _pskMismatchAction = action;
    }

    /// <param name="carry">Auto-reconnect to the node we were just talking to: its node list is kept and only
    /// config + channels are requested (<c>want_config_id</c> 69420, firmware ≥ 2.6.8; older firmware treats
    /// the value as an ordinary nonce and sends everything, which is harmless). Null = full download.</param>
    public async Task InitializeAsync(ReconnectCarryOver? carry = null)
    {
        Logger.Info(carry == null
            ? "=== Initializing ==="
            : $"=== Initializing (config-only reconnect: expecting node !{carry.NodeNum:x8}, {carry.Nodes.Count} nodes carried over) ===");

        lock (_dataLock)
        {
            _isInitializing = true;
            _isDisconnecting = false;

            // Clear all data from previous device
            _tempChannels.Clear();
            _knownNodes.Clear();
            if (carry != null)
                foreach (var n in carry.Nodes) _knownNodes[n.NodeId] = n;
            _pendingPositions.Clear();
            _myNodeId = 0;
            _myDeviceInfo = null;
            _myDisplayInfo = null;
            _currentLoRaConfig = null;
            _configComplete = false;
            _packetCount = 0;
            _receivedChannelResponses.Clear();
            _sessionPasskey = Array.Empty<byte>();
            _pkiDecrypt.ClearPrivateKey();
            _myPublicKey = null;
            Logger.Debug("Cleared all data from previous session");
        }
        ResetSessionTracking();   // config nonce, restart handling, firmware build (MeshtasticProtocolService.Session.cs)

        lock (_pendingPkiLock)
        {
            _pendingPki.Clear();
            _lastNodeInfoRequest.Clear();
            _lastGoodChannel.Clear();
        }

        // Reset the Virtual Node snapshot for the new device/session
        lock (_snapLock)
        {
            _snapMyInfo = null;
            _snapMetadata = null;
            _snapChannels.Clear();
            _snapConfigs.Clear();
            _snapModuleConfigs.Clear();
            _snapNodes.Clear();
            _snapConfigComplete = false;
        }

        // Clear receive buffer + RX diagnostics
        lock (_receiveBuffer)
        {
            _receiveBuffer.Clear();
            Logger.Debug("Cleared receive buffer");
        }
        System.Threading.Interlocked.Exchange(ref _statBytesReceived, 0);
        System.Threading.Interlocked.Exchange(ref _statFramesParsed, 0);
        System.Threading.Interlocked.Exchange(ref _statTextBytes, 0);
        System.Threading.Interlocked.Exchange(ref _statBinaryBytes, 0);
        _firstUnknownBytes = null;
        lock (_recentDeviceLines) { _recentDeviceLines.Clear(); }

        await Task.Delay(1000);

        if (_isDisconnecting)
        {
            return;
        }

        // Sende Wakeup-Sequenz (nur für Serial, nicht für BLE!)
        if (_connectionService.Type != ConnectionType.Bluetooth)
        {
            byte[] wakeup = new byte[64];
            for (int i = 0; i < 64; i++)
            {
                wakeup[i] = PACKET_START_BYTE_2; // 0xC3
            }
            Logger.Debug("Sending wakeup sequence...");
            if (_debugSerial)
            {
                Logger.Info($"[SERIAL TX] Wakeup {wakeup.Length} bytes:\n    {ToHexString(wakeup)}");
            }
            await _connectionService.WriteAsync(wakeup);
            await Task.Delay(500);

            if (_isDisconnecting) return;
        }
        else
        {
            Logger.Debug("[BLE] Skipping wakeup sequence (not needed for BLE)");
        }

        // Fordere Config an
        Logger.Info("Requesting config...");
        await RequestConfigAsync(carry != null ? WantConfigOnlyNonce : null);

        // Warte auf config_complete (max 15 Sekunden)
        Logger.Debug("Waiting for config_complete (max 15s)...");
        bool configReceivedInTime = await WaitForConfigCompleteAsync(150);
        if (_isDisconnecting) return;

        if (!configReceivedInTime)
        {
            Logger.Warn("config_complete NOT received within 15 seconds!");

            long rxBytes  = System.Threading.Interlocked.Read(ref _statBytesReceived);
            int  frames   = _statFramesParsed;
            long txtBytes = System.Threading.Interlocked.Read(ref _statTextBytes);
            long binBytes = System.Threading.Interlocked.Read(ref _statBinaryBytes);
            Logger.Warn($"[DIAG] RX since connect: {rxBytes} bytes total, {frames} protobuf frames, " +
                             $"{txtBytes} ASCII text bytes, {binBytes} unrecognised binary bytes");

            if (rxBytes == 0)
            {
                Logger.Warn("[DIAG] Device sent NOTHING. Likely causes: wrong COM port, another app holding the port, " +
                                 "device rebooting on connect (DTR/RTS auto-reset), or a driver issue. " +
                                 "Check whether the device screen/LED shows a reboot when clicking Connect.");
            }
            else if (frames == 0)
            {
                if (binBytes > txtBytes)
                    Logger.Warn("[DIAG] Data received, but it is neither protobuf frames nor readable text. " +
                                     "This usually means a BAUD RATE MISMATCH or a non-Meshtastic device on this port.");
                else
                    Logger.Warn("[DIAG] Data received but ZERO valid protobuf frames — the device is sending text/log " +
                                     "output instead of the protobuf API stream (serial console mode or stuck booting).");

                string[] lines;
                lock (_recentDeviceLines) { lines = _recentDeviceLines.ToArray(); }
                if (lines.Length > 0)
                {
                    Logger.Warn($"[DIAG] Last {lines.Length} device text line(s) received:");
                    foreach (var l in lines) Logger.Warn($"[DIAG]   > {l}");
                }

                // Raw sample of what actually arrived — the decisive evidence
                var sample = _firstUnknownBytes;
                if (sample is { Length: > 0 })
                {
                    var hex = Convert.ToHexString(sample).ToLowerInvariant();
                    var ascii = new string(sample.Select(b => b >= 0x20 && b <= 0x7E ? (char)b : '.').ToArray());
                    Logger.Warn($"[DIAG] First {sample.Length} unrecognised bytes (hex): {hex}");
                    Logger.Warn($"[DIAG] Same bytes as ASCII: {ascii}");
                }
            }
            else
            {
                Logger.Warn("[DIAG] Protobuf frames received but no config_complete — protocol-level issue. " +
                                 "Please attach the full log with serial debug enabled to the bug report.");
            }
        }

        // Config-only reconnect: the node must still be the one whose list we kept. A different node on the
        // same port/address (device swapped) gets the full download instead.
        if (carry != null && configReceivedInTime)
        {
            uint myId;
            lock (_dataLock) { myId = _myNodeId; }
            if (myId != carry.NodeNum)
            {
                Logger.Warn($"Node changed on reconnect (expected !{carry.NodeNum:x8}, got !{myId:x8}) — " +
                                 "discarding the carried-over node list, requesting the full config");
                lock (_dataLock)
                {
                    _knownNodes.Clear();
                    _configComplete = false;
                }
                NodeDbCleared?.Invoke(this, EventArgs.Empty);
                carry = null;
                await RequestConfigAsync();
                if (!await WaitForConfigCompleteAsync(150))
                    Logger.Warn("config_complete NOT received within 15 seconds (full download after node change)!");
                if (_isDisconnecting) return;
            }
        }

        if (carry == null)
        {
            // Dynamisch warten: Warte bis 3 Sekunden lang keine neuen Nodes mehr kommen
            // (T-Deck sendet 250+ Nodes, das kann dauern)
            Logger.Debug("Waiting for data stream to finish...");
            int lastNodeCount = 0;
            int stableCount = 0;
            for (int i = 0; i < 60; i++) // max 30 Sekunden
            {
                if (_isDisconnecting) break;
                await Task.Delay(500);

                int currentNodeCount;
                lock (_dataLock)
                {
                    currentNodeCount = _knownNodes.Count;
                }

                if (currentNodeCount == lastNodeCount)
                {
                    stableCount++;
                    if (stableCount >= 6) // 3 Sekunden keine neuen Daten
                    {
                        Logger.Info($"Data stream stable for 3s ({currentNodeCount} nodes)");
                        break;
                    }
                }
                else
                {
                    stableCount = 0;
                    lastNodeCount = currentNodeCount;
                }
            }
        }
        else
        {
            Logger.Info("Config-only reconnect: node list kept from the previous session, no node stream to wait for");
        }

        if (_isDisconnecting) return;

        // SecurityConfig + DeviceMetadata anfordern nach Init
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500); // kurz warten bis Gerät bereit
                var secReq = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)(uint)AdminMessage.Types.ConfigType.SecurityConfig };
                await SendAdminMessageAsync(secReq);
                Logger.Debug("SecurityConfig requested for PKI decryption");

                await Task.Delay(200);
                var metaReq = new AdminMessage { GetDeviceMetadataRequest = true };
                await SendAdminMessageAsync(metaReq);
                Logger.Debug("DeviceMetadata requested for firmware version");
            }
            catch (Exception ex)
            {
                Logger.Error($"Post-init admin request failed: {ex.Message}");
            }
        });

        // Kopiere Daten thread-safe
        List<ModelNodeInfo> nodesToFire;
        List<Channel> channelsToFire;
        LoRaConfig? loraConfigToFire;
        DeviceInfo? deviceInfoToFire;
        int nodeCount, channelCount;

        lock (_dataLock)
        {
            // Carried-over nodes are already in the UI — only fire what arrived fresh (own node, late arrivals).
            nodesToFire = carry == null
                ? new List<ModelNodeInfo>(_knownNodes.Values)
                : _knownNodes.Values.Where(n => !carry.Nodes.Contains(n, ReferenceEqualityComparer.Instance)).ToList();
            channelsToFire = new List<Channel>(_tempChannels);
            loraConfigToFire = _currentLoRaConfig;
            deviceInfoToFire = _myDeviceInfo;
            nodeCount = _knownNodes.Count;
            channelCount = _tempChannels.Count;
        }

        Logger.Info($"Init complete: {nodeCount} nodes, {channelCount} channels" +
                         (carry != null ? $" (config-only reconnect, {nodesToFire.Count} node events to fire)" : ""));
        StartHeartbeat();

        if (_debugSerial)
        {
            Logger.Info($"About to fire {nodesToFire.Count} node events");
        }
        if (channelCount > 0)
        {
            Logger.Info($"  Received channels during init: {string.Join(", ", channelsToFire.Select(c => $"[{c.Index}]{c.Role}"))}");
        }
        else
        {
            Logger.Warn("  NO channels received during init!");
        }

        // Backfill positions from our local history: the device's NodeDB forgets
        // coordinates (eviction, reboot), but node_positions remembers the last fix —
        // without this, every reconnect silently stripped positions from the node list.
        try
        {
            if (_db != null)
            {
                var lastPositions = _db.GetLatestPositions();   // query outside the lock
                // The device's rows carry no precision: without the remembered one the map's precision
                // circles would only show nodes whose position packet arrived in this session.
                var lastPrecisions = _db.GetPositionPrecisions();
                int filled = 0;
                lock (_dataLock)
                {
                    foreach (var node in _knownNodes.Values)
                    {
                        if (node.PositionPrecisionBits == null && lastPrecisions.TryGetValue(node.NodeId, out int bits))
                            node.PositionPrecisionBits = bits;
                        if (node.Latitude.HasValue) continue;
                        if (!lastPositions.TryGetValue(node.NodeId, out var p)) continue;
                        node.Latitude  = p.Lat;
                        node.Longitude = p.Lon;
                        node.Altitude  = p.Alt is double a ? (int)a : null;
                        filled++;
                    }
                }
                if (filled > 0)
                    Logger.Info($"Backfilled {filled} node positions from local DB (device NodeDB had none)");

                // Same idea for broadcast statuses: port-36 messages only arrive live
                // (rebroadcast every 12 h), the local DB remembers the last one.
                var statuses = _db.GetNodeStatuses();
                int statusFilled = 0;
                lock (_dataLock)
                {
                    foreach (var node in _knownNodes.Values)
                    {
                        if (node.HasStatus) continue;
                        if (!statuses.TryGetValue(node.NodeId, out var st)) continue;
                        node.Status = st;
                        statusFilled++;
                    }
                }
                if (statusFilled > 0)
                    Logger.Info($"Backfilled {statusFilled} node statuses from local DB");
            }
        }
        catch (Exception ex) { Logger.Error($"Position backfill failed: {ex.Message}"); }

        // Identities: name the nodes the device only knows by id from what an earlier session stored, then
        // remember every node that has real names now — one transaction instead of one write per NodeDB
        // row during init. Without this a reconnect turned a freshly learned node back into a placeholder.
        try
        {
            if (_db != null)
            {
                var toStore = new List<TelemetryDatabaseService.NodeIdentity>();
                int namesFilled = 0;
                lock (_dataLock)
                {
                    foreach (var node in _knownNodes.Values)
                    {
                        if (ModelNodeInfo.IsPlaceholderName(node.Name, node.NodeId))
                        {
                            if (!_identityCache.TryGetValue(node.NodeId, out var st)) continue;
                            ApplyStoredIdentity(node, st);
                            namesFilled++;
                        }
                        else
                        {
                            var id = IdentityOf(node);
                            _identityCache[node.NodeId] = id;
                            toStore.Add(id);
                        }
                    }
                }
                if (namesFilled > 0)
                    Logger.Info($"Backfilled {namesFilled} node names from local DB (device NodeDB had no user)");
                if (toStore.Count > 0)
                    _db.UpsertNodeIdentities(toStore);
            }
        }
        catch (Exception ex) { Logger.Error($"Node identity backfill failed: {ex.Message}"); }

        // Events erlauben
        lock (_dataLock)
        {
            _isInitializing = false;
        }

        // Feuere gespeicherte Events mit Delays um UI nicht zu überlasten
        foreach (var node in nodesToFire)
        {
            if (_isDisconnecting) break;
            NodeInfoReceived?.Invoke(this, node);

            // Kleine Pause alle 10 Nodes um UI nicht zu blockieren
            if (nodesToFire.IndexOf(node) % 10 == 9)
            {
                await Task.Delay(10);
            }
        }

        // Feuere DeviceInfo Event NACH allen NodeInfo Events
        // damit die eigene Node bereits in der Liste ist
        if (deviceInfoToFire != null)
        {
            DeviceInfoReceived?.Invoke(this, deviceInfoToFire);
            Logger.Debug($"DeviceInfo event fired for NodeId={deviceInfoToFire.NodeIdHex}");
        }

        foreach (var channel in channelsToFire)
        {
            if (_isDisconnecting) break;
            if (channel.Role == ChannelRole.Disabled) continue;

            var channelInfo = new ChannelInfo
            {
                Index             = channel.Index,
                Name              = ExtractChannelName(channel),
                Role              = channel.Role.ToString(),
                Psk               = channel.Settings?.Psk != null && channel.Settings.Psk.Length > 0
                    ? Convert.ToBase64String(channel.Settings.Psk.ToByteArray()) : "",
                Uplink            = channel.Settings?.UplinkEnabled ?? false,
                Downlink          = channel.Settings?.DownlinkEnabled ?? false,
                PositionPrecision = channel.Settings?.ModuleSettings?.PositionPrecision ?? 0,
                UseAead           = channel.Settings?.UseAead ?? false
            };
            ChannelInfoReceived?.Invoke(this, channelInfo);
            await Task.Delay(50);
        }

        if (loraConfigToFire != null)
        {
            LoRaConfigReceived?.Invoke(this, loraConfigToFire);
        }

        // T-Deck/Plus sendet Channels NICHT in der Config-Sequenz
        // Fordere IMMER alle Channels einzeln per AdminMessage an
        // Retry-Logik: T-Deck antwortet inkonsistent, bis zu 3 Runden
        if (_myNodeId != 0 && channelCount < 8)
        {
            lock (_dataLock)
            {
                _receivedChannelResponses.Clear();
            }

            const int maxRetries = 3;
            for (int round = 1; round <= maxRetries; round++)
            {
                if (_isDisconnecting) break;

                // Bestimme welche Channels noch fehlen
                List<int> missingChannels;
                lock (_dataLock)
                {
                    missingChannels = Enumerable.Range(0, 8)
                        .Where(i => !_receivedChannelResponses.Contains(i))
                        .ToList();
                }

                if (missingChannels.Count == 0)
                {
                    Logger.Info($"All 8 channels received after {round - 1} round(s)");
                    break;
                }

                Logger.Info($"Channel request round {round}/{maxRetries}: requesting {missingChannels.Count} missing channels [{string.Join(",", missingChannels)}]...");

                foreach (int ch in missingChannels)
                {
                    if (_isDisconnecting) break;
                    await RequestChannelAsync(ch);
                    await Task.Delay(1500); // Großzügige Pause für T-Deck
                }

                // Warte auf Antworten (5s pro Runde)
                Logger.Debug($"Waiting for channel responses (5s)...");
                await Task.Delay(5000);

                // Status loggen
                int receivedCount;
                lock (_dataLock)
                {
                    receivedCount = _receivedChannelResponses.Count;
                    var received = string.Join(",", _receivedChannelResponses.OrderBy(x => x));
                    Logger.Info($"  After round {round}: received channels [{received}] ({receivedCount}/8)");
                }
            }

            // Finale Zusammenfassung
            int finalChannelCount;
            lock (_dataLock)
            {
                finalChannelCount = _receivedChannelResponses.Count;
            }

            if (finalChannelCount > 0)
            {
                Logger.Info($"Channel loading complete: {finalChannelCount}/8 channels received");
            }
            else
            {
                Logger.Warn($"No channels received after {maxRetries} retry rounds!");
            }
        }
        else if (channelCount >= 8)
        {
            Logger.Info($"All {channelCount} channels received during init.");
        }

        // Store & Forward: ask the known server for what was missed (MeshtasticProtocolService.StoreForward.cs)
        if (!_isDisconnecting) ScheduleStoreForwardHistoryRequest();
    }

    private void OnDataReceived(object? sender, byte[] data)
    {
        try
        {
            // Ignore data if disconnecting
            if (_isDisconnecting)
            {
                if (_debugSerial)
                    Logger.Info($"[DEBUG RX] Ignoring {data.Length} bytes (disconnecting)");
                return;
            }

            System.Threading.Interlocked.Add(ref _statBytesReceived, data.Length);

            if (_debugSerial && data.Length > 0)
            {
                Logger.Info($"[SERIAL RX] {data.Length} bytes:\n    {ToHexString(data)}");
            }

            // BLE sends raw protobuf without framing - parse directly
            if (_connectionService.Type == ConnectionType.Bluetooth)
            {
                if (data.Length > 0)
                {
                    ProcessPacket(data);

                    // BLE has no framing layer, so serial/TCP's RawFrameReceived
                    // never fired here — frame the raw packet and fire it too, so
                    // the Virtual Node's live-broadcast path works over BLE as well.
                    if (RawFrameReceived != null)
                        RawFrameReceived.Invoke(this, FrameFromRadioPayload(data));
                }
            }
            else
            {
                // Serial/TCP use framing - buffer and process
                List<byte[]>? rawFrames = null;
                lock (_receiveBuffer)
                {
                    _receiveBuffer.AddRange(data);
                    ProcessBuffer(ref rawFrames);
                }
                // Fire RawFrameReceived outside the lock so VN cache/broadcast work
                // doesn't compete with the receive buffer on high-volume init streams
                if (rawFrames != null)
                    foreach (var rf in rawFrames)
                        RawFrameReceived?.Invoke(this, rf);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"OnDataReceived crashed: {ex.Message}");
            Logger.Error($"  Stack trace: {ex.StackTrace}");
            // Try to recover by clearing the buffer
            try
            {
                lock (_receiveBuffer)
                {
                    _receiveBuffer.Clear();
                }
            }
            catch
            {
                // Ignore
            }
        }
    }

    private void ProcessBuffer(ref List<byte[]>? rawFrames)
    {
        try
        {
            // Safety: If buffer grows too large, clear it to prevent memory issues
            if (_receiveBuffer.Count > 100000) // 100KB limit
            {
                Logger.Warn($"Receive buffer exceeded 100KB, clearing buffer");
                _receiveBuffer.Clear();
                _bufferWaitingSince = DateTime.MinValue;
                return;
            }

            while (_receiveBuffer.Count >= 4)
            {
                int startIndex = FindPacketStart();

                if (startIndex == -1)
                {
                    // Kein Protobuf-Paket gefunden - prüfe ob es ASCII-Text ist
                    // Letztes Byte behalten falls es 0x94 ist (könnte Start eines Headers sein)
                    int bytesToProcess = _receiveBuffer.Count;
                    if (_receiveBuffer[^1] == PACKET_START_BYTE_1)
                    {
                        bytesToProcess = _receiveBuffer.Count - 1;
                    }

                    if (bytesToProcess > 0)
                    {
                        ExtractAndLogAsciiText(bytesToProcess);
                        _receiveBuffer.RemoveRange(0, bytesToProcess);
                    }
                    _bufferWaitingSince = DateTime.MinValue;
                    break;
                }

                if (startIndex > 0)
                {
                    // Bytes VOR dem Paket-Start - könnten ASCII-Debug-Ausgaben sein
                    ExtractAndLogAsciiText(startIndex);
                    _receiveBuffer.RemoveRange(0, startIndex);
                }

                if (_receiveBuffer.Count < 4)
                {
                    break;
                }

                int packetLength = (_receiveBuffer[2] << 8) | _receiveBuffer[3];

                // Per Meshtastic spec: length > 512 = corrupted packet, skip this false start
                if (packetLength > MAX_PACKET_LENGTH)
                {
                    Logger.Warn($"Packet length {packetLength} exceeds max {MAX_PACKET_LENGTH}, skipping false start");
                    // Nur die 2 Start-Bytes überspringen, danach weiter suchen
                    _receiveBuffer.RemoveRange(0, 2);
                    _bufferWaitingSince = DateTime.MinValue;
                    continue;
                }

                if (packetLength == 0)
                {
                    // Leeres Paket - überspringen
                    _receiveBuffer.RemoveRange(0, 4);
                    _bufferWaitingSince = DateTime.MinValue;
                    continue;
                }

                if (_receiveBuffer.Count < 4 + packetLength)
                {
                    // Warten auf restliche Bytes - aber mit Timeout
                    if (_bufferWaitingSince == DateTime.MinValue)
                    {
                        _bufferWaitingSince = DateTime.Now;
                    }
                    else if ((DateTime.Now - _bufferWaitingSince).TotalSeconds > 5)
                    {
                        // 5 Sekunden gewartet - Paket wird nie komplett, ist wohl ein falscher Start
                        Logger.Warn($"Incomplete packet (need {4 + packetLength}, have {_receiveBuffer.Count}) timed out after 5s, skipping false start");
                        _receiveBuffer.RemoveRange(0, 2); // Skip false start bytes
                        _bufferWaitingSince = DateTime.MinValue;
                        continue;
                    }
                    break;
                }

                // Paket komplett - Timer zurücksetzen
                _bufferWaitingSince = DateTime.MinValue;
                System.Threading.Interlocked.Increment(ref _statFramesParsed);

                byte[] packet = _receiveBuffer.GetRange(4, packetLength).ToArray();
                _receiveBuffer.RemoveRange(0, 4 + packetLength);

                // Gültiges Protobuf-Paket empfangen - Text-Modus-Zähler zurücksetzen
                _consecutiveTextChunks = 0;
                _lastValidPacketTime = DateTime.Now;

                // Collect raw frame for Virtual Node proxy (fired outside lock)
                if (RawFrameReceived != null)
                {
                    var rawFrame = new byte[4 + packetLength];
                    rawFrame[0] = PACKET_START_BYTE_1;
                    rawFrame[1] = PACKET_START_BYTE_2;
                    rawFrame[2] = (byte)(packetLength >> 8);
                    rawFrame[3] = (byte)(packetLength & 0xFF);
                    Array.Copy(packet, 0, rawFrame, 4, packetLength);
                    rawFrames ??= new List<byte[]>();
                    rawFrames.Add(rawFrame);
                }

                try
                {
                    ProcessPacket(packet);
                }
                catch (Exception ex)
                {
                    Logger.Error($"Packet processing failed: {ex.Message}");
                    Logger.Error($"  Stack trace: {ex.StackTrace}");
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"ProcessBuffer crashed: {ex.Message}");
            Logger.Error($"  Stack trace: {ex.StackTrace}");
            _receiveBuffer.Clear();
            _bufferWaitingSince = DateTime.MinValue;
        }
    }

    /// <summary>
    /// Prüft ob Bytes im Buffer ASCII-Text sind (Device-Debug-Ausgabe) und loggt sie.
    /// Erkennt Zeilen wie "DEBUG | ...", "INFO | ..." etc.
    /// Wenn zu viel Text ohne Protobuf kommt, wird Recovery ausgelöst.
    /// </summary>
    private void ExtractAndLogAsciiText(int count)
    {
        if (count <= 0) return;

        // Keep the very first unrecognised bytes for the DIAG hex dump (always,
        // independent of debug flags) — this is what identifies a wrong baud rate
        // or a non-protobuf stream without asking the user to re-run with debug on.
        if (_firstUnknownBytes == null)
            _firstUnknownBytes = _receiveBuffer.GetRange(0, Math.Min(count, 64)).ToArray();

        // Prüfe ob die Bytes überwiegend druckbares ASCII sind
        // 0x1B = ESC (ANSI color codes vom Device-Debug-Output)
        int printableCount = 0;
        for (int i = 0; i < count; i++)
        {
            byte b = _receiveBuffer[i];
            if ((b >= 0x20 && b <= 0x7E) || b == 0x0A || b == 0x0D || b == 0x09 || b == 0x1B)
            {
                printableCount++;
            }
        }

        // Mindestens 80% druckbar = wahrscheinlich ASCII-Text
        if (printableCount < count * 0.8)
        {
            // Nicht-druckbare Bytes - normaler Datenmüll, nur bei Debug loggen
            System.Threading.Interlocked.Add(ref _statBinaryBytes, count);
            if (_debugSerial)
            {
                Logger.Info($"[SERIAL] Discarding {count} non-protobuf bytes");
            }
            return;
        }

        System.Threading.Interlocked.Add(ref _statTextBytes, count);

        // ASCII-Text extrahieren und loggen
        byte[] textBytes = _receiveBuffer.GetRange(0, count).ToArray();
        string text = Encoding.UTF8.GetString(textBytes);

        // In Zeilen aufteilen und loggen
        _textLineBuffer.Append(text);
        string bufferedText = _textLineBuffer.ToString();

        // Nur vollständige Zeilen verarbeiten
        int lastNewline = bufferedText.LastIndexOf('\n');
        if (lastNewline >= 0)
        {
            string completeLines = bufferedText.Substring(0, lastNewline + 1);
            _textLineBuffer.Clear();
            if (lastNewline + 1 < bufferedText.Length)
            {
                _textLineBuffer.Append(bufferedText.Substring(lastNewline + 1));
            }

            foreach (string line in completeLines.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = line.Trim('\r', ' ');
                if (!string.IsNullOrEmpty(trimmed))
                {
                    // ANSI color codes entfernen (z.B. \x1B[34m, \x1B[0m)
                    string clean = StripAnsiCodes(trimmed);
                    if (!string.IsNullOrEmpty(clean))
                    {
                        // Kritische Fehler IMMER loggen, auch wenn DebugDevice aus
                        CheckForCriticalErrors(clean);

                        // Rolling capture (last 15 lines) for the DIAG dump, regardless of debug flags
                        lock (_recentDeviceLines)
                        {
                            _recentDeviceLines.Enqueue(clean);
                            while (_recentDeviceLines.Count > 15) _recentDeviceLines.Dequeue();
                        }

                        if (_debugDevice)
                        {
                            Logger.Info($"[DEVICE] {clean}");
                        }
                    }
                }
            }
        }

        // Text-Modus Erkennung: Nur wenn LANGE kein Protobuf-Paket mehr kam
        // (Device sendet normalerweise Debug-Text NEBEN Protobuf - das ist normal)
        _consecutiveTextChunks++;
        if (!_recoveryInProgress && !_isInitializing
            && _lastValidPacketTime != DateTime.MinValue  // Mindestens 1 Paket empfangen
            && (DateTime.Now - _lastValidPacketTime).TotalSeconds > 60) // 60s ohne Protobuf
        {
            Logger.Warn($"No protobuf packets for {(DateTime.Now - _lastValidPacketTime).TotalSeconds:F0}s while receiving text. Attempting recovery...");
            _recoveryInProgress = true;
            Task.Run(async () => await RecoverProtobufModeAsync());
        }
    }

    /// <summary>
    /// Sendet Wakeup-Sequenz und WantConfigId um das Device zurück in den Protobuf-Modus zu bringen.
    /// </summary>
    private async Task RecoverProtobufModeAsync()
    {
        try
        {
            Logger.Info("[RECOVERY] Sending wakeup sequence...");

            // Wakeup-Sequenz senden
            byte[] wakeup = new byte[32];
            for (int i = 0; i < 32; i++)
            {
                wakeup[i] = PACKET_START_BYTE_2; // 0xC3
            }
            await _connectionService.WriteAsync(wakeup);
            await Task.Delay(500);

            if (_isDisconnecting) return;

            // WantConfigId senden um Protobuf-Modus zu erzwingen
            Logger.Info("[RECOVERY] Sending WantConfigId to force protobuf mode...");
            uint recoveryNonce = (uint)Random.Shared.Next();
            NoteWantConfigSent(recoveryNonce);
            var toRadio = new ToRadio
            {
                WantConfigId = recoveryNonce
            };
            await SendToRadioAsync(toRadio);

            // Warte und prüfe ob Recovery erfolgreich war
            await Task.Delay(3000);

            if (_consecutiveTextChunks == 0)
            {
                Logger.Info("[RECOVERY] Success - protobuf mode restored");
            }
            else
            {
                Logger.Warn("[RECOVERY] WARNING - still receiving text after recovery attempt");
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"[RECOVERY] {ex.Message}");
        }
        finally
        {
            _recoveryInProgress = false;
        }
    }

    private int FindPacketStart()
    {
        for (int i = 0; i < _receiveBuffer.Count - 1; i++)
        {
            if (_receiveBuffer[i] == PACKET_START_BYTE_1 && _receiveBuffer[i + 1] == PACKET_START_BYTE_2)
            {
                return i;
            }
        }
        return -1;
    }

    private void ProcessPacket(byte[] packet)
    {
        try
        {
            var fromRadio = FromRadio.Parser.ParseFrom(packet);

            if (_debugSerial)
            {
                Logger.Info($"Received FromRadio packet, type: {fromRadio.PayloadVariantCase}, isInit={_isInitializing}, isDisc={_isDisconnecting}");
            }

            // Update packet counter
            _packetCount++;
            _lastPacketTime = DateTime.Now;
            PacketCountChanged?.Invoke(this, _packetCount);

            // Record into the transport-agnostic Virtual Node snapshot before
            // handling, so BLE/serial/TCP all populate it identically.
            RecordVirtualNodeSnapshot(fromRadio, packet);

            HandleFromRadio(fromRadio);
        }
        catch (Exception ex)
        {
            Logger.Error($"Error parsing FromRadio: {ex.Message}");
        }
    }

    // Frame a raw FromRadio payload with the 0x94 0xC3 + length header used on
    // the wire (serial/TCP framing), so the Virtual Node can replay it verbatim.
    private static byte[] FrameFromRadioPayload(byte[] payload)
    {
        var frame = new byte[4 + payload.Length];
        frame[0] = PACKET_START_BYTE_1;
        frame[1] = PACKET_START_BYTE_2;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    // Record a parsed FromRadio into the Virtual Node snapshot. Called for every
    // FromRadio regardless of transport; keeps the last frame per config category
    // and per node so a late-connecting VN client still gets the full state.
    private void RecordVirtualNodeSnapshot(FromRadio fr, byte[] payload)
    {
        lock (_snapLock)
        {
            switch (fr.PayloadVariantCase)
            {
                case FromRadio.PayloadVariantOneofCase.MyInfo:
                    _snapMyInfo = FrameFromRadioPayload(payload);
                    break;
                case FromRadio.PayloadVariantOneofCase.Metadata:
                    _snapMetadata = FrameFromRadioPayload(payload);
                    break;
                case FromRadio.PayloadVariantOneofCase.Channel:
                    _snapChannels[fr.Channel.Index] = FrameFromRadioPayload(payload);
                    break;
                case FromRadio.PayloadVariantOneofCase.Config:
                    _snapConfigs[(int)fr.Config.PayloadVariantCase] = FrameFromRadioPayload(payload);
                    break;
                case FromRadio.PayloadVariantOneofCase.ModuleConfig:
                    _snapModuleConfigs[(int)fr.ModuleConfig.PayloadVariantCase] = FrameFromRadioPayload(payload);
                    break;
                case FromRadio.PayloadVariantOneofCase.NodeInfo:
                    _snapNodes[fr.NodeInfo.Num] = FrameFromRadioPayload(payload);
                    break;
                case FromRadio.PayloadVariantOneofCase.ConfigCompleteId:
                    _snapConfigComplete = true;
                    break;
            }
        }
    }

    /// <summary>
    /// Snapshot of the physical device's config/node set, framed and ready for
    /// Virtual Node replay. Transport-agnostic (serial/BLE/TCP) and retained for
    /// the whole connection, so a Virtual Node client connecting at any time gets
    /// the complete state. Pieces never received are null/empty; <c>IsReady</c> is
    /// true once the device has signalled config-complete at least once.
    /// </summary>
    public VirtualNodeSnapshot GetVirtualNodeSnapshot()
    {
        byte[]? myInfo, metadata;
        List<byte[]> configs, moduleConfigs, channels, nodes;
        bool ready, hasOwnNode;
        uint ownNum;

        lock (_snapLock)
        {
            myInfo        = _snapMyInfo;
            metadata      = _snapMetadata;
            configs       = _snapConfigs.Values.ToList();
            moduleConfigs = _snapModuleConfigs.Values.ToList();
            channels      = _snapChannels.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
            nodes         = _snapNodes.Values.ToList();
            ready         = _snapConfigComplete;
            ownNum        = _myNodeId;
            hasOwnNode    = ownNum != 0 && _snapNodes.ContainsKey(ownNum);
        }

        // Defensive: if the device never sent a NodeInfo for its OWN node, synthesize
        // a minimal one from my_info + our device info. Some firmwares / stream
        // orderings omit it, and a Meshtastic client (Android in particular) needs its
        // own node present in the DB to show the node list and enable sending. Harmless
        // when present — this only adds the node when it is genuinely missing, and it
        // self-heals once the real NodeInfo arrives.
        if (ownNum != 0 && !hasOwnNode)
        {
            var frame = BuildOwnNodeFrame(ownNum);
            if (frame != null) nodes.Add(frame);
        }

        return new VirtualNodeSnapshot
        {
            MyInfo        = myInfo,
            Metadata      = metadata,
            Configs       = configs,
            ModuleConfigs = moduleConfigs,
            Channels      = channels,
            Nodes         = nodes,
            IsReady       = ready
        };
    }

    // Build a framed NodeInfo for our own node from my_info + whatever device info
    // we already learned. Used only as a fallback when the device didn't include its
    // own node in the config stream.
    private byte[]? BuildOwnNodeFrame(uint num)
    {
        try
        {
            string longName, shortName;
            lock (_dataLock)
            {
                longName  = _myDeviceInfo?.LongName ?? "";
                shortName = _myDeviceInfo?.ShortName ?? "";
            }

            string idHex = $"!{num:x8}";
            if (string.IsNullOrEmpty(longName)) longName = idHex;
            if (string.IsNullOrEmpty(shortName)) shortName = idHex.Length >= 4 ? idHex[^4..] : idHex;

            var ni = new ProtoNodeInfo
            {
                Num = num,
                User = new User
                {
                    Id        = idHex,
                    LongName  = longName,
                    ShortName = shortName
                }
            };
            return FrameFromRadioPayload(new FromRadio { NodeInfo = ni }.ToByteArray());
        }
        catch (Exception ex)
        {
            Logger.Error($"[VN] Could not synthesize own-node frame: {ex.Message}");
            return null;
        }
    }

    private void HandleFromRadio(FromRadio fromRadio)
    {
        _linkWatchdog.OnFrameReceived(DateTime.UtcNow,
            fromRadio.PayloadVariantCase == FromRadio.PayloadVariantOneofCase.QueueStatus);

        switch (fromRadio.PayloadVariantCase)
        {
            case FromRadio.PayloadVariantOneofCase.Packet:
                HandleMeshPacket(fromRadio.Packet);
                break;

            case FromRadio.PayloadVariantOneofCase.QueueStatus:
                // Reply to our heartbeat (FW ≥ 2.8): bookkeeping, done above. It is also the node's answer to
                // every packet we hand it: a refusal ends the wait for that packet (Session.cs).
                HandleQueueStatus(fromRadio.QueueStatus);
                break;

            // The node restarted while the link stayed open: the handshake has to run again.
            case FromRadio.PayloadVariantOneofCase.Rebooted:
                HandleRebooted();
                break;

            // The node's own log on serial and TCP, sent as records once the handshake is done.
            case FromRadio.PayloadVariantOneofCase.LogRecord:
                HandleLogRecord(fromRadio.LogRecord);
                break;

            case FromRadio.PayloadVariantOneofCase.MyInfo:
                // A second my_info with another number within one session is the firmware telling us that OUR
                // node moved (FW 2.8.2+: PhoneAPI STATE_RESEND_MY_INFO, or a restarted config dump) — the
                // number follows the public key, so a first region set or a new key renumbers the node.
                uint numBeforeMyInfo = _myNodeId;
                _myNodeId = fromRadio.MyInfo.MyNodeNum;
                Logger.Info($"My Node ID: {_myNodeId:X8}");
                NoteOwnIdentity(numBeforeMyInfo, _myNodeId, fromRadio.MyInfo.DeviceId?.ToByteArray());
                NoteFirmwareBuild(fromRadio.MyInfo);   // min_app_version, firmware_edition (Session.cs)

                // DeviceInfo speichern, aber Event erst nach Init feuern
                lock (_dataLock)
                {
                    _myPioEnv = fromRadio.MyInfo.PioEnv ?? "";
                    // Keep firmware/hardware already learned from a handshake metadata frame or an
                    // earlier connection phase; my_info only contributes the node id.
                    var prev = _myDeviceInfo;
                    bool movedMidSession = numBeforeMyInfo != 0 && numBeforeMyInfo != _myNodeId;
                    _myDeviceInfo = new DeviceInfo
                    {
                        NodeId = _myNodeId,
                        FirmwareVersion = prev?.FirmwareVersion ?? "",
                        HardwareModel = prev?.HardwareModel ?? "",
                        // User-Daten werden später aus NodeInfo ergänzt — after a mid-session move no NodeInfo
                        // follows the re-announced my_info, so the names we already have stay.
                        ShortName = movedMidSession ? prev?.ShortName ?? "" : "",
                        LongName  = movedMidSession ? prev?.LongName  ?? "" : "",
                    };
                    if (movedMidSession && !_isInitializing)
                    {
                        var movedInfo = _myDeviceInfo;
                        _ = Task.Run(() => DeviceInfoReceived?.Invoke(this, movedInfo));
                    }
                }
                break;

            case FromRadio.PayloadVariantOneofCase.NodeInfo:
                HandleNodeInfo(fromRadio.NodeInfo);
                break;

            // The handshake carries the device metadata right after my_info (FW ≥ 2.2) — same payload the
            // explicit get_device_metadata admin request returns later. Taking it here means firmware
            // version / hardware model are known as soon as the connection is up, even if that admin
            // round-trip is lost.
            case FromRadio.PayloadVariantOneofCase.Metadata:
                ApplyDeviceMetadata(fromRadio.Metadata, fireEvent: !_isInitializing);
                break;

            case FromRadio.PayloadVariantOneofCase.Channel:
                Logger.Debug($"Channel packet received: Index={fromRadio.Channel.Index}, Role={fromRadio.Channel.Role}");
                HandleChannel(fromRadio.Channel);
                break;

            case FromRadio.PayloadVariantOneofCase.Config:
                HandleConfig(fromRadio.Config);
                break;

            case FromRadio.PayloadVariantOneofCase.ConfigCompleteId:
                // Only the answer to the want_config sent last ends the handshake (Session.cs).
                if (!IsCurrentConfigComplete(fromRadio.ConfigCompleteId)) break;
                lock (_dataLock)
                {
                    _configComplete = true;
                }
                Logger.Info("Config complete");
                break;

            case FromRadio.PayloadVariantOneofCase.ModuleConfig:
                break;

            case FromRadio.PayloadVariantOneofCase.MqttClientProxyMessage:
                MqttProxyMessageReceived?.Invoke(this, fromRadio.MqttClientProxyMessage);
                break;

            // Which modem presets each region allows (FW 2.8); kept for the node settings window.
            case FromRadio.PayloadVariantOneofCase.RegionPresets:
                RememberRegionPresets(fromRadio.RegionPresets);
                break;

            // Display mirroring (FW 2.8): framebuffer chunks + colorization palette.
            // Reassembly lives in the consumer (DisplayMirrorAssembler) — raw pass-through.
            case FromRadio.PayloadVariantOneofCase.DisplayFrame:
                DisplayFrameReceived?.Invoke(this, fromRadio.DisplayFrame);
                break;

            case FromRadio.PayloadVariantOneofCase.DisplayPalette:
                DisplayPaletteReceived?.Invoke(this, fromRadio.DisplayPalette);
                break;

            case FromRadio.PayloadVariantOneofCase.ClientNotification:
                var cn = fromRadio.ClientNotification;
                Logger.Info($"[ClientNotification] {cn.Level} {cn.Type}: {cn.Message}");
                if (!string.IsNullOrEmpty(cn.Message))
                    ClientNotificationReceived?.Invoke(this, cn.Message);
                // The key-verification dialog owns its handshake steps; everything else is a device notice.
                if (RouteKeyVerification(cn))
                    break;
                if (!string.IsNullOrEmpty(cn.Message) || cn.Type != ClientNotification.Types.NotificationType.Unset)
                    DeviceNoticeReceived?.Invoke(this, new MeshhessenClient.Models.DeviceNotice(
                        cn.Type, cn.Level, cn.Message ?? string.Empty, cn.HasReplyId ? cn.ReplyId : 0));
                break;
        }
    }

    private void HandleMeshPacket(MeshPacket packet)
    {
        // Drift detection: compare node's rx_time with our local UTC clock
        if (!_isInitializing && packet.RxTime > 0)
        {
            long localUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int drift = (int)(localUnix - packet.RxTime);
            if (Math.Abs(drift) > TimeDriftThresholdSeconds && (DateTime.UtcNow - _lastDriftCheck).TotalMinutes > 30)
            {
                _lastDriftCheck = DateTime.UtcNow;
                Logger.Info($"Time drift detected: {drift}s (local={localUnix}, rx_time={packet.RxTime})");
                TimeDriftDetected?.Invoke(this, drift);
            }
        }

        if (packet.PayloadVariantCase == MeshPacket.PayloadVariantOneofCase.Decoded)
        {
            var data = packet.Decoded;

            // Remember the valid channel index this node was decoded on (0–7), so a
            // NodeInfo request can be sent on a channel that actually reaches them.
            if (packet.From != 0 && packet.From != _myNodeId && packet.Channel <= 7)
            {
                lock (_pendingPkiLock) { _lastGoodChannel[packet.From] = packet.Channel; }
            }

            // Record every decoded packet for telemetry analysis + track direct-neighbor status
            if (packet.From != 0 && !_isInitializing)
            {
                int? hops = (packet.HopStart == 0 || packet.HopLimit > packet.HopStart)
                    ? null
                    : (int)(packet.HopStart - packet.HopLimit);

                // Everything below is filed under the time OUR NODE heard the packet (rx_time), not the moment
                // the client processes it: the firmware queues packets for the app while none is connected, and
                // a backlog delivered after connecting used to land in telemetry.db as one cluster at the
                // connect time — reception rate, activity grid and link memory all saw a burst that never was.
                var heardAt  = PacketHeardAt(packet);
                var heardUtc = heardAt.ToUniversalTime();

                // packet_rx is the record of RECEPTIONS. What our own node hands the client — its telemetry and
                // position readings that never touch the mesh (MeshService::sendToPhone), texts typed on the
                // device — was not received from anybody and must not count as traffic.
                bool ownPacket = _myNodeId != 0 && packet.From == _myNodeId;
                if (!ownPacket)
                {
                    try
                    {
                        _db?.InsertPacketRx(
                            nodeId:    packet.From,
                            packetId:  packet.Id,
                            timestamp: heardUtc,
                            snr:       packet.RxSnr,
                            rssi:      packet.RxRssi,
                            hopCount:  hops,
                            wantAck:   packet.WantAck,
                            viaMqtt:   packet.ViaMqtt,
                            rxNode:    _myNodeId);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"TelemetryDB packet_rx insert failed: {ex.Message}");
                    }
                }

                // Update direct-neighbor / routing metadata on every decoded packet
                if (packet.From != _myNodeId)
                {
                    // Heard over OUR radio: not an MQTT copy, and it carries an RSSI — a packet the firmware replays
                    // from its store after the NodeDB dump has none (the Android app's NodeDB-replay guard), and
                    // neither has anything that came from the broker. Direct = that with exactly 0 hops; an unknown
                    // hop count is never direct.
                    bool heardOnRadio = !packet.ViaMqtt && packet.RxRssi != 0;
                    bool directRf = heardOnRadio && hops == 0;
                    ModelNodeInfo? heard = null;
                    lock (_dataLock)
                    {
                        if (_knownNodes.TryGetValue(packet.From, out var knownNode))
                        {
                            knownNode.IsViaMqtt   = packet.ViaMqtt;
                            knownNode.HopsToReach = hops;
                            if (packet.XeddsaSigned) knownNode.SignsPackets = true;   // verified by the radio (FW 2.8)
                            // Link memory takes the time the packet was HEARD, and only moves forward: a
                            // backlog packet from hours ago is not a contact "now", and it must not pull a
                            // fresher contact back either.
                            if (packet.ViaMqtt && !(knownNode.LastMqttAt > heardAt)) knownNode.LastMqttAt = heardAt;
                            if (heardOnRadio && !(knownNode.LastRfAt > heardAt))
                            {
                                knownNode.LastRfAt   = heardAt;
                                knownNode.LastRfHops = hops;
                            }
                            if (directRf && packet.RxSnr != 0f && !(knownNode.DirectNeighborAt > heardAt))
                            {
                                knownNode.DirectNeighborAt  = heardAt;
                                knownNode.DirectNeighborSnr = packet.RxSnr;
                            }
                            // Every decoded packet is a contact — last seen and signal follow it, as the
                            // firmware's own NodeDB and the Android app do. Before, only position/telemetry/
                            // user packets refreshed the row: a text message or a traceroute reply left
                            // SNR/RSSI/"last seen" in the node list stale (issue #85).
                            var now = heardAt;
                            knownNode.LastSeen         = FormatLastSeen(now);
                            knownNode.LastSeenDateTime = now;
                            if (packet.RxRssi != 0) knownNode.Rssi = packet.RxRssi.ToString();
                            if (packet.RxSnr != 0f)
                            {
                                knownNode.Snr = packet.RxSnr.ToString("F1");
                                if (IsDirectRx(packet)) knownNode.SnrValue = packet.RxSnr;
                            }
                            heard = knownNode;
                        }
                    }
                    // Position, user and telemetry handlers fire NodeInfoReceived themselves (after their own
                    // updates); every other port needs the nudge here so the node list repaints the row.
                    if (heard != null && data.Portnum is not (PortNum.PositionApp or PortNum.NodeinfoApp or PortNum.TelemetryApp))
                        NodeInfoReceived?.Invoke(this, heard);

                    // Live situation map: who we hear, how, and any traceroute path in the payload.
                    if (PacketObserved is { } observers)
                    {
                        var obs = MeshhessenClient.Models.PacketObservation.From(packet, DateTime.UtcNow);
                        if (obs != null)
                        {
                            try { observers.Invoke(this, obs); }
                            catch (Exception ex) { Logger.Error($"[Scope] observer failed: {ex.Message}"); }
                        }
                    }
                    // RF-link evidence: we heard this node directly (0 hops, not MQTT)
                    if (directRf)
                    {
                        try
                        {
                            _db?.UpsertRfLink(_myNodeId, packet.From,
                                packet.RxSnr != 0f ? packet.RxSnr : null, "rx", heardUtc);
                        }
                        catch { /* non-critical */ }
                    }
                }
            }

            RouteDecodedData(packet, data);
        }
        else if (packet.PayloadVariantCase == MeshPacket.PayloadVariantOneofCase.Encrypted)
        {
            // Echo of own sent packet — skip silently
            if (_myNodeId != 0 && packet.From == _myNodeId)
                return;

            // --- PKI fallback: try client-side decryption ---
            // NOT gated on packet.PkiEncrypted: our own node resets that flag to false whenever it
            // couldn't decrypt the packet itself (Router.cpp:814) — e.g. after a NodeDB reset, when
            // its nodedb no longer holds the sender's key. So a genuine PKI DM routinely reaches the
            // client with pki_encrypted=false. We therefore try PKI for ANY encrypted DM addressed to
            // us whenever we hold a private key and can find the sender's key; a wrong guess just fails
            // the AES-CCM tag check and falls through to the channel-PSK / buffer path.
            bool isDmToUsEnc = _myNodeId != 0 && packet.To == _myNodeId;
            if (_pkiDecrypt.HasPrivateKey && isDmToUsEnc)
            {
                // Prefer the public key embedded in the packet (field 16, only set when the flag
                // survived); fall back to our own key store.
                byte[]? senderPublicKey = null;
                if (packet.PublicKey != null && packet.PublicKey.Length == 32)
                    senderPublicKey = packet.PublicKey.ToByteArray();
                else
                    senderPublicKey = _nodeKeyService?.GetPublicKey(packet.From) is { } b64
                        ? Convert.FromBase64String(b64) : null;

                if (senderPublicKey != null)
                {
                    var plaintext = _pkiDecrypt.TryDecrypt(
                        packet.Encrypted.ToByteArray(),
                        senderPublicKey,
                        packet.From,
                        packet.Id);

                    if (plaintext != null)
                    {
                        try
                        {
                            var data = Data.Parser.ParseFrom(plaintext);
                            Logger.Debug($"PKI decrypt OK: portnum={data.Portnum} from=!{packet.From:x8}");
                            // Record packet_rx for telemetry (same as firmware-decoded path)
                            try
                            {
                                int? hops = (packet.HopStart == 0 || packet.HopLimit > packet.HopStart)
                                    ? null : (int)(packet.HopStart - packet.HopLimit);
                                // Heard time and the MQTT flag as in the firmware-decoded path: a PKI DM that
                                // reached us through the broker is no radio contact.
                                _db?.InsertPacketRx(packet.From, packet.Id, PacketHeardAt(packet).ToUniversalTime(),
                                    packet.RxSnr, packet.RxRssi, hops, packet.WantAck, packet.ViaMqtt, _myNodeId);
                            }
                            catch { /* non-critical */ }
                            RouteDecodedData(packet, data);
                            return;
                        }
                        catch (Exception ex)
                        {
                            Logger.Error($"PKI decrypt: proto parse failed: {ex.Message}");
                        }
                    }
                }
            }

            // --- Channel-PSK fallback ---
            // MQTT-relayed packets are handed to us still channel-encrypted (the device
            // decrypts only its own radio traffic). If we hold a channel key whose hash
            // matches, decrypt it ourselves (AES-CTR) and route it as a normal packet.
            var chPlain = TryChannelDecrypt(packet.Encrypted.ToByteArray(), packet.Channel, packet.From, packet.Id, packet.To,
                                            out int matchedChannel);
            if (chPlain != null && matchedChannel >= 0)
            {
                try
                {
                    var cdata = Data.Parser.ParseFrom(chPlain);
                    if ((int)cdata.Portnum != 0) // not UNKNOWN_APP
                    {
                        Logger.Debug($"[ChanDec] decrypted channel-PSK packet from !{packet.From:x8} (hash={packet.Channel} → channel {matchedChannel}, portnum={cdata.Portnum})");
                        // From here on the packet looks like one the device decoded itself: channel = INDEX.
                        // (Bug report: primary-channel messages relayed over MQTT showed up under a secondary
                        // channel and vice versa — they carried the hash, not the index.)
                        packet.Channel = (uint)matchedChannel;
                        RouteDecodedData(packet, cdata);
                        return;
                    }
                }
                catch { /* hash collision / not our channel — fall through to placeholder */ }
            }

            // Zeige verschlüsselte Nachricht (MainWindow filtert basierend auf Einstellung)
            string fromName = ModelNodeInfo.DefaultName(packet.From);
            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(packet.From, out var node) &&
                    !string.IsNullOrEmpty(node.Name) && node.Name != "Unknown")
                {
                    fromName = node.Name;
                }
            }

            int encHops = (packet.HopStart == 0 || packet.HopLimit > packet.HopStart)
                ? -1 : (int)(packet.HopStart - packet.HopLimit);

            var encHeardAt = PacketHeardAt(packet);
            var messageItem = new MessageItem
            {
                Time = MessageItem.FormatTime(encHeardAt),
                SortTime = encHeardAt,
                RxUnix = PlausibleRxUnix(packet),
                From = fromName,
                FromId = packet.From,
                ToId = packet.To,
                Id = packet.Id,   // needed for the PKI nonce on retro-decrypt + dedup/persistence
                Message = System.Windows.Application.Current?.Resources["StrEncryptedMessage"] as string ?? "[Encrypted message – PSK required]",
                Channel = FormatChannelDisplay(packet.Channel),
                IsEncrypted = true,
                IsViaMqtt = packet.ViaMqtt,
                HopCount = encHops,
                RxSnr  = encHops == 0 && !packet.ViaMqtt && packet.RxSnr  != 0f ? packet.RxSnr  : null,
                RxRssi = encHops == 0 && !packet.ViaMqtt && packet.RxRssi != 0  ? packet.RxRssi : null,
            };

            // Encrypted unicast to someone else: overheard mesh traffic (other people's DMs /
            // directed packets). Never surface as a chat bubble — that made the DM window pop
            // open with "[Encrypted message – PSK required]" from nodes that never messaged us.
            const uint BroadcastAddr = 0xFFFFFFFF;
            bool toUs = _myNodeId != 0 && packet.To == _myNodeId;
            bool toBroadcast = packet.To == 0 || packet.To == BroadcastAddr;
            if (!toUs && !toBroadcast)
            {
                if (_debugDevice)
                    Logger.Info($"[PKI] Ignoring overheard encrypted packet !{packet.From:x8} → !{packet.To:x8} (not addressed to us)");
                return;
            }

            // Encrypted DM addressed to us that we couldn't decrypt: keep the
            // ciphertext and request the sender's NodeInfo for late PKI decrypt.
            // MQTT-relayed PKI DMs can arrive with pki_encrypted=false; non-PKI
            // ciphertext simply never parses on retry.
            if (toUs)
            {
                Logger.Info($"[PKI] Encrypted DM to us from !{packet.From:x8}: pki={packet.PkiEncrypted} " +
                    $"viaMqtt={packet.ViaMqtt} — capturing ciphertext ({packet.Encrypted.Length} bytes) for retry");
                messageItem.PkiCipher = packet.Encrypted.ToByteArray();
                messageItem.ChannelIndex = packet.Channel;
                BufferPendingPkiDm(messageItem);

                // If we just explicitly requested info (UserInfo/Position/Telemetry/…) from this
                // node, an encrypted reply is that request's response — not a chat message. Keep the
                // ciphertext buffered (so it routes by portnum via DispatchLateDecrypted if we later
                // get the key) but don't surface a bogus "[Encrypted message]" bubble and don't fire
                // off another NodeInfo request.
                if (HasRecentInfoRequest(packet.From))
                {
                    Logger.Debug($"[PKI] Encrypted packet from !{packet.From:x8} matches a recent info-request — buffered as reply, not shown as chat");
                    return;
                }

                _ = RequestNodeInfoAsync(packet.From, reason: "encrypted DM to us (PKI)", channel: packet.Channel);

                // Diagnostic: is this a channel-PSK DM (channel = hash) on a channel we
                // actually hold? If pki=false and the hash isn't one of ours, the device
                // couldn't decrypt it and neither can we — it's a channel we don't have.
                if (!packet.PkiEncrypted)
                    Logger.Info($"[ChanDec] undecryptable DM from !{packet.From:x8}: cipher={packet.Encrypted.Length}B, " +
                        $"packet channel-hash={packet.Channel}; our channels (idx(name)=hash): [{DescribeOurChannelHashes()}]");
            }

            MessageReceived?.Invoke(this, messageItem);
        }
    }

    private void BufferPendingPkiDm(MeshhessenClient.Models.MessageItem item)
    {
        if (item.PkiCipher is not { Length: > 0 }) return;
        lock (_pendingPkiLock)
        {
            // Drop expired entries across all senders
            var cutoff = DateTime.UtcNow - PendingPkiTtl;
            foreach (var key in _pendingPki.Keys.ToList())
            {
                _pendingPki[key].RemoveAll(p => p.AddedAt < cutoff);
                if (_pendingPki[key].Count == 0) _pendingPki.Remove(key);
            }

            if (!_pendingPki.TryGetValue(item.FromId, out var list))
            {
                list = new List<PendingPkiDm>();
                _pendingPki[item.FromId] = list;
            }
            if (item.Id != 0 && list.Any(p => p.Item.Id == item.Id)) return; // dedup by packet id
            if (list.Count >= MaxPendingPerNode) list.RemoveAt(0);
            list.Add(new PendingPkiDm { Item = item, AddedAt = DateTime.UtcNow });
        }
        Logger.Info($"[PKI] Buffered undecryptable DM from !{item.FromId:x8} (pktId={item.Id:x8})");
    }

    /// <summary>
    /// Decrypt a known-encrypted DM now if we have the sender's key, otherwise
    /// buffer it and request the sender's NodeInfo. Used for restored history and
    /// the manual "request key" action (<paramref name="force"/> bypasses the
    /// per-node request rate-limit).
    /// </summary>
    public void RetryOrRequestPendingDm(MeshhessenClient.Models.MessageItem item, bool force = false)
    {
        if (item?.PkiCipher is not { Length: > 0 } || item.FromId == 0)
        {
            Logger.Debug($"[PKI] Retry skipped: from=!{item?.FromId:x8} hasCipher={item?.PkiCipher is { Length: > 0 }} — " +
                "not a PKI DM with stored ciphertext (channel-encrypted, or received before ciphertext persistence)");
            return;
        }
        Logger.Info($"[PKI] Retry/request for DM from !{item.FromId:x8} (pkt=!{item.Id:x8}, force={force})");

        if (_pkiDecrypt.HasPrivateKey && _nodeKeyService?.GetPublicKey(item.FromId) is { } b64)
        {
            try { if (TryLateDecrypt(item, Convert.FromBase64String(b64))) return; }
            catch { /* malformed key — fall through */ }
        }

        // Channel-PSK fallback (e.g. an MQTT-relayed keyless DM on a channel we hold).
        // item.ChannelIndex holds the channel hash captured at receive time — but a
        // DM restored from the DB stores 0, so brute-force across channels here.
        // Restored DMs were addressed to us — toNode = our id (needed for the AEAD AAD).
        var chPlain = TryChannelDecrypt(item.PkiCipher!, item.ChannelIndex, item.FromId, item.Id, _myNodeId,
                                        out int matchedChannel, bruteForce: true);
        if (chPlain != null)
        {
            if (matchedChannel >= 0)
            {
                // The item carried the hash (or 0 for restored DMs); from now on it is the real channel index,
                // so replies/info requests go out on a channel the device accepts.
                item.ChannelIndex = (uint)matchedChannel;
                item.Channel = matchedChannel.ToString();
            }
            if (DispatchLateDecrypted(item, chPlain, "channel key"))
                return;
        }

        BufferPendingPkiDm(item);
        _ = RequestNodeInfoAsync(item.FromId, force, reason: "retry/decrypt DM", channel: item.ChannelIndex);
    }

    // Try to decrypt a single buffered DM with the given sender key; on success
    // raise PkiMessageDecrypted so the UI updates the message in place.
    private bool TryLateDecrypt(MeshhessenClient.Models.MessageItem item, byte[] senderPublicKey)
    {
        if (item.PkiCipher is not { Length: > 0 } || !_pkiDecrypt.HasPrivateKey) return false;
        var plaintext = _pkiDecrypt.TryDecrypt(item.PkiCipher, senderPublicKey, item.FromId, item.Id);
        if (plaintext == null) return false;
        return DispatchLateDecrypted(item, plaintext, "PKI");
    }

    /// <summary>
    /// Route a successfully late-decrypted buffered packet by portnum. A buffered "encrypted DM"
    /// can be any want_response reply we couldn't decrypt at receive time (NodeInfo/Position/
    /// Telemetry/…), not just chat text. Text (portnum 1) updates the shown DM bubble in place;
    /// everything else is fed through the normal decode pipeline so the node/telemetry/position is
    /// processed properly instead of being dropped or rendered as garbage text. Returns true when
    /// handled (caller then drops it from the pending buffer).
    /// </summary>
    private bool DispatchLateDecrypted(MeshhessenClient.Models.MessageItem item, byte[] plaintext, string via)
    {
        Data data;
        try { data = Data.Parser.ParseFrom(plaintext); }
        catch (Exception ex)
        {
            Logger.Error($"[PKI] Late-decrypt parse failed for !{item.FromId:x8}: {ex.Message}");
            return false;
        }

        if ((int)data.Portnum == 1) // TEXT_MESSAGE_APP → a real DM
        {
            var text = data.Payload.ToStringUtf8();
            Logger.Info($"[PKI] Late-decrypted DM ({via}) from !{item.FromId:x8} (pktId={item.Id:x8})");
            item.Message = text;
            item.IsEncrypted = false;
            item.IsPki = 1;   // decrypted with the sender's public key → it was a PKI DM
            // In-place update if a placeholder was already shown…
            PkiMessageDecrypted?.Invoke(this, new PkiLateDecryptedEventArgs
            {
                Item = item, Text = text, FromId = item.FromId, PacketId = item.Id
            });
            // …and deliver as a normal message so the DM UI gets it when placeholders
            // were suppressed (overheard/non-chat encrypted traffic no longer creates tabs).
            MessageReceived?.Invoke(this, item);
            return true;
        }

        // want_response reply captured as an opaque DM — feed it into the normal handler.
        Logger.Info($"[PKI] Late-decrypted portnum {(int)data.Portnum} ({via}) from !{item.FromId:x8} — routing to handler (not chat)");
        var reconstructed = new MeshPacket
        {
            From = item.FromId,
            To = _myNodeId,
            Id = item.Id,
            Channel = item.ChannelIndex,
            Decoded = data,
        };
        try { RouteDecodedData(reconstructed, data); }
        catch (Exception ex)
        {
            Logger.Error($"[PKI] Routing late-decrypted portnum {(int)data.Portnum} failed: {ex.Message}");
        }
        return true;
    }

    // After our own private key loads, sweep all buffered DMs whose sender key we
    // already know (covers key-arrives-before-private-key ordering).
    private void RetryAllPendingWithKnownKeys()
    {
        if (!_pkiDecrypt.HasPrivateKey) return;
        List<uint> nodes;
        lock (_pendingPkiLock) nodes = _pendingPki.Keys.ToList();
        foreach (var n in nodes)
        {
            if (_nodeKeyService?.GetPublicKey(n) is not { } b64) continue;
            try { RetryPendingPkiForNode(n, Convert.FromBase64String(b64)); } catch { }
        }
    }

    /// <summary>Actively request a node's NodeInfo (NODEINFO_APP with want_response)
    /// so it replies with its User incl. public key. Rate-limited per node unless forced.
    /// <paramref name="channel"/> is the channel index the triggering message arrived on —
    /// the request is sent on that same channel so a NodeInfo can reach a node we only
    /// hear via MQTT (that channel has the MQTT up/downlink). <paramref name="reason"/> is logged.</summary>
    public async Task RequestNodeInfoAsync(uint destNodeId, bool force = false, string reason = "unknown node", uint channel = 0)
    {
        if (destNodeId == 0 || destNodeId == _myNodeId) return;

        // Channel indices are 0–7. A value >7 is a channel *hash* from an
        // undecryptable packet, not a valid index — replace it with the last
        // channel we actually decoded a packet from this node on (else primary 0),
        // otherwise the device NAKs the request with "NoChannel".
        if (channel > 7)
        {
            lock (_pendingPkiLock)
                channel = _lastGoodChannel.TryGetValue(destNodeId, out var good) ? good : 0;
        }

        lock (_pendingPkiLock)
        {
            if (!force && _lastNodeInfoRequest.TryGetValue(destNodeId, out var last) &&
                DateTime.UtcNow - last < NodeInfoRequestInterval)
            {
                if (_debugDevice)
                    Logger.Info($"[NodeInfoReq] skip !{destNodeId:x8} — rate-limited ({(int)(DateTime.UtcNow - last).TotalSeconds}s ago, reason: {reason})");
                return;
            }
            _lastNodeInfoRequest[destNodeId] = DateTime.UtcNow;
        }

        try
        {
            var meshPacket = new MeshPacket
            {
                From = _myNodeId,
                To = destNodeId,
                Channel = channel,   // reply on the same channel (may carry MQTT up/downlink)
                Decoded = new Data
                {
                    Portnum = (PortNum)4, // NODEINFO_APP
                    Payload = BuildOwnUser().ToByteString(),
                    WantResponse = true
                },
                Id = NewPacketId(),
                // Without want_ack the firmware does not fill in a hop limit (Router::sendLocal): the request
                // left with hop_limit 0 and reached direct neighbours only.
                HopLimit = OutgoingHopLimit(),
            };
            await SendToRadioAsync(new ToRadio { Packet = meshPacket });
            Logger.Debug($"[NodeInfoReq] sent → !{destNodeId:x8} (want_response, ch={channel}, force={force}, reason: {reason})");
        }
        catch (Exception ex)
        {
            Logger.Error($"[NodeInfoReq] FAILED → !{destNodeId:x8}: {ex.Message}");
        }
    }

    // Auto-request NodeInfo for an unknown node seen on a channel. Per-node limited
    // (inside RequestNodeInfoAsync) plus a global gap so a busy channel with many
    // unknown nodes doesn't fire a burst of requests into the mesh at once.
    private void RequestUnknownNodeInfoThrottled(uint from, uint channel)
    {
        lock (_pendingPkiLock)
        {
            if (_lastNodeInfoRequest.TryGetValue(from, out var last) &&
                DateTime.UtcNow - last < NodeInfoRequestInterval)
            {
                if (_debugDevice)
                    Logger.Info($"[NodeInfoReq] skip !{from:x8} — rate-limited (channel auto)");
                return; // this node was requested recently
            }
            if (DateTime.UtcNow - _lastAutoNodeInfoAt < MinAutoRequestGap)
            {
                if (_debugDevice)
                    Logger.Info($"[NodeInfoReq] defer !{from:x8} — burst-guard (channel auto)");
                return; // global burst-guard
            }
            _lastAutoNodeInfoAt = DateTime.UtcNow;
        }
        // Send on the channel the message arrived on, so it can reach MQTT-only nodes.
        _ = RequestNodeInfoAsync(from, reason: "unknown channel sender", channel: channel);
    }

    // The well-known Meshtastic default PSK (alias index 1), from firmware Channels.h.
    private static readonly byte[] DefaultPsk =
        { 0xd4, 0xf1, 0xbb, 0x3a, 0x20, 0x29, 0x07, 0x59, 0xf0, 0xbc, 0xff, 0xab, 0xcf, 0x4e, 0x69, 0x01 };

    // Expand a channel PSK to the actual key (firmware Channels::getKey): a 1-byte
    // alias maps to the default PSK with its last byte bumped; 16/32-byte keys are
    // used as-is; 0 bytes / alias 0 means no encryption.
    private static byte[]? ExpandChannelKey(Channel ch)
    {
        var psk = ch.Settings?.Psk?.ToByteArray() ?? Array.Empty<byte>();
        if (psk.Length == 0) return null;
        if (psk.Length == 1)
        {
            if (psk[0] == 0) return null;
            var key = (byte[])DefaultPsk.Clone();
            key[^1] = (byte)(key[^1] + psk[0] - 1);
            return key;
        }
        return psk; // 16 or 32 bytes
    }

    /// <summary>The name the firmware actually hashes: an UNNAMED channel ("") is hashed
    /// under its preset-derived default name ("ShortSlow", "LongFast", …) — see firmware
    /// Channels::getName → DisplayFormatters::getModemPresetDisplayName (long form; note
    /// LONG_MODERATE = "LongMod"). Hashing "" instead made our hash wrong for every
    /// default-named channel (encrypt AND decrypt matching).</summary>
    private string EffectiveChannelName(Channel ch)
    {
        var name = ch.Settings?.Name ?? "";
        if (name.Length > 0) return name;
        var lora = _currentLoRaConfig;
        if (lora != null && !lora.UsePreset) return "Custom";
        return lora?.ModemPreset switch
        {
            ModemPreset.ShortTurbo   => "ShortTurbo",
            ModemPreset.ShortSlow    => "ShortSlow",
            ModemPreset.ShortFast    => "ShortFast",
            ModemPreset.MediumSlow   => "MediumSlow",
            ModemPreset.MediumFast   => "MediumFast",
            ModemPreset.LongSlow     => "LongSlow",
            ModemPreset.LongModerate => "LongMod",
            null                     => "LongFast",
            // Future presets: the C# enum name matches the firmware display name
            _                        => lora.ModemPreset.ToString(),
        };
    }

    // Channel hash = xor(effective name bytes) xor xor(key bytes) — firmware Channels::generateHash.
    private int ChannelHash(Channel ch, byte[] key)
    {
        byte h = 0;
        foreach (var b in Encoding.UTF8.GetBytes(EffectiveChannelName(ch))) h ^= b;
        foreach (var b in key) h ^= b;
        return h;
    }

    // Try to decrypt a channel-PSK packet (Meshtastic channel crypto = AES-CTR,
    // nonce [packetId 8 LE][fromNode 4 LE][0 4]). First matches the channel by hash
    // (authoritative for live packets). If <paramref name="bruteForce"/> and no hash
    // matches — e.g. a restored DM whose channel wasn't persisted (stored as 0) — it
    // tries every channel and accepts the first plaintext that parses as valid Data.
    /// <param name="matchedIndex">Index (0–7) of the channel whose key produced the plaintext, −1 when
    /// nothing matched. Callers route the packet under THIS index — the packet's own channel field holds
    /// the 8-bit hash, and routing by hash put MQTT-relayed messages into the wrong tab (the unnamed
    /// default primary channel hashes to 8 → "Anderer Kanal (8)", which fell through every filter).</param>
    private byte[]? TryChannelDecrypt(byte[] cipher, uint channelHash, uint fromNode, uint packetId, uint toNode,
                                      out int matchedIndex, bool bruteForce = false)
    {
        matchedIndex = -1;
        if (cipher.Length == 0) return null;
        List<Channel> chans;
        lock (_dataLock) { chans = new List<Channel>(_tempChannels); }

        // AEAD channels (use_aead, FW 2.8): AES-CCM with authenticated 12-byte tag instead
        // of plain CTR. The same channel-hash match applies; a tag failure means wrong
        // key OR a forged/damaged packet — both are a clean null here.
        byte[]? CryptFor(Channel ch, byte[] key) =>
            ch.Settings?.UseAead == true
                ? ChannelAead.Decrypt(key, fromNode, toNode, packetId, cipher)
                : AesCtrCrypt(key, fromNode, packetId, cipher);

        // Hash match first. Two channels can share an 8-bit hash and AES-CTR never "fails", so the
        // plaintext must also parse as Data before a candidate wins — otherwise the next one is tried.
        foreach (var ch in chans)
        {
            var key = ExpandChannelKey(ch);
            if (key == null || ChannelHash(ch, key) != channelHash) continue;
            var pt = CryptFor(ch, key);
            if (pt == null || !LooksLikeData(pt)) continue;
            matchedIndex = (int)ch.Index;
            return pt;
        }
        if (!bruteForce) return null;

        foreach (var ch in chans)
        {
            var key = ExpandChannelKey(ch);
            if (key == null) continue;
            var pt = CryptFor(ch, key);
            if (pt == null || !LooksLikeData(pt)) continue;
            Logger.Info($"[ChanDec] brute-force matched channel {ch.Index} ({ch.Settings?.Name})");
            matchedIndex = (int)ch.Index;
            return pt;
        }
        return null;
    }

    /// <summary>Plausibility check for a decrypted channel payload: parses as Data with a real portnum
    /// and a payload. Wrong-key CTR output is random bytes and almost never passes.</summary>
    private static bool LooksLikeData(byte[] plaintext)
    {
        try
        {
            var d = Data.Parser.ParseFrom(plaintext);
            return (int)d.Portnum != 0 && d.Payload.Length > 0;
        }
        catch { return false; }
    }

    // AES-CTR (Meshtastic channel scheme). Symmetric — used for decrypt.
    private static byte[]? AesCtrCrypt(byte[] key, uint fromNode, uint packetId, byte[] input)
    {
        try
        {
            var nonce = new byte[16];
            BitConverter.GetBytes((ulong)packetId).CopyTo(nonce, 0); // bytes 0-7 (high 4 = 0)
            BitConverter.GetBytes(fromNode).CopyTo(nonce, 8);        // bytes 8-11; 12-15 stay 0
            var ctr = new SicBlockCipher(new AesEngine());
            ctr.Init(false, new ParametersWithIV(new KeyParameter(key), nonce));
            var outBuf = new byte[input.Length];
            int full = (input.Length / 16) * 16;
            for (int i = 0; i < full; i += 16) ctr.ProcessBlock(input, i, outBuf, i);
            int rem = input.Length - full;
            if (rem > 0)
            {
                var inBlk = new byte[16]; Array.Copy(input, full, inBlk, 0, rem);
                var outBlk = new byte[16]; ctr.ProcessBlock(inBlk, 0, outBlk, 0);
                Array.Copy(outBlk, 0, outBuf, full, rem);
            }
            return outBuf;
        }
        catch { return null; }
    }

    // Diagnostic: does the channel hash of an undecryptable packet match any channel
    // we actually hold the key for? If not, the device couldn't decrypt it either and
    // it's on a channel we don't have — client-side channel decryption can't help.
    private string DescribeOurChannelHashes()
    {
        List<Channel> chans;
        lock (_dataLock) { chans = new List<Channel>(_tempChannels); }
        return string.Join(", ", chans.Select(c =>
        {
            var k = ExpandChannelKey(c);
            return $"{c.Index}({c.Settings?.Name})={(k != null ? ChannelHash(c, k) : -1)}";
        }));
    }

    /// <summary>Our own User as the firmware would broadcast it. Names come from the device (NodeDB row of
    /// our node or a live User packet), else from the known-node entry (a config-only reconnect skips the
    /// NodeDB download and my_info carries no names), else the id. Hardware and role ride along because the
    /// peer's NodeDB::updateUser copies them unconditionally — an Unset hardware model would wipe what the
    /// peer already knew about us.</summary>
    private User BuildOwnUser()
    {
        string longName, shortName, roleName = "";
        HardwareModel hw;
        lock (_dataLock)
        {
            longName  = _myDeviceInfo?.LongName ?? "";
            shortName = _myDeviceInfo?.ShortName ?? "";
            hw        = _myHwModel;
            if (_knownNodes.TryGetValue(_myNodeId, out var me))
            {
                if (string.IsNullOrEmpty(longName) && !ModelNodeInfo.IsPlaceholderName(me.LongName, _myNodeId))
                    longName = me.LongName;
                if (string.IsNullOrEmpty(shortName))
                    shortName = me.ShortName ?? "";
                roleName = me.Role ?? "";
                if (hw == HardwareModel.Unset &&
                    Enum.TryParse<HardwareModel>(me.HardwareModel, ignoreCase: true, out var hwParsed))
                    hw = hwParsed;
            }
        }
        string idHex = $"!{_myNodeId:x8}";
        var user = new User
        {
            Id        = idHex,
            LongName  = string.IsNullOrEmpty(longName) ? idHex : longName,
            ShortName = string.IsNullOrEmpty(shortName) ? (idHex.Length >= 4 ? idHex[^4..] : idHex) : shortName,
            HwModel   = hw,
        };
        if (Enum.TryParse<Role>(roleName, ignoreCase: true, out var role))
            user.Role = role;
        if (_myPublicKey is { Length: 32 })
            user.PublicKey = ByteString.CopyFrom(_myPublicKey);
        return user;
    }

    // Retry any buffered, undecryptable DMs from this node now that we have its
    // public key. On success the existing placeholder message is updated in place.
    private void RetryPendingPkiForNode(uint nodeId, byte[] senderPublicKey)
    {
        if (!_pkiDecrypt.HasPrivateKey || senderPublicKey is not { Length: 32 })
            return;

        List<PendingPkiDm>? list;
        lock (_pendingPkiLock)
        {
            if (!_pendingPki.TryGetValue(nodeId, out list) || list.Count == 0)
                return;
            _pendingPki.Remove(nodeId);
        }

        var stillPending = new List<PendingPkiDm>();
        foreach (var p in list)
            if (!TryLateDecrypt(p.Item, senderPublicKey))
                stillPending.Add(p);

        if (stillPending.Count > 0)
        {
            lock (_pendingPkiLock)
            {
                if (_pendingPki.TryGetValue(nodeId, out var cur)) cur.AddRange(stillPending);
                else _pendingPki[nodeId] = stillPending;
            }
        }
    }

    private void RouteDecodedData(MeshPacket packet, Data data)
    {
        // Funk-Echo: detect directed requests aimed at us. During the connect backlog
        // (_isInitializing) the node replays stale packets — skip those.
        if (!_isInitializing)
        {
            var echoType = MeshhessenClient.Models.RequestEchoClassifier.Classify(_myNodeId, packet);
            if (echoType != null)
            {
                var evt = new MeshhessenClient.Models.RequestEchoEvent(
                    FromId:       packet.From,
                    Type:         echoType.Value,
                    TimestampUtc: PacketHeardAt(packet).ToUniversalTime(),   // when our node heard the request
                    Hops:         MeshhessenClient.Models.RequestEchoClassifier.HopsOf(packet),
                    ViaMqtt:      packet.ViaMqtt,
                    Channel:      packet.Channel,
                    PacketId:     packet.Id,
                    RouteTowards: MeshhessenClient.Models.RequestEchoClassifier.ExtractRoute(packet),
                    Detail:       MeshhessenClient.Models.RequestEchoClassifier.ExtractTelemetryVariant(packet));
                Logger.Info($"[FunkEcho] {echoType}{(evt.Detail != null ? $"/{evt.Detail}" : "")} request from !{packet.From:x8} " +
                    $"(hops={evt.Hops?.ToString() ?? "?"}, mqtt={evt.ViaMqtt})");
                try { RequestEchoReceived?.Invoke(this, evt); }
                catch (Exception ex) { Logger.Error($"[FunkEcho] handler error: {ex.Message}"); }
            }
        }

        switch ((int)data.Portnum)
        {
            case 1: // TEXT_MESSAGE_APP
                HandleTextMessage(packet, data);
                break;

            case 5: // ROUTING_APP — ACK/NAK response
                if (data.RequestId != 0)
                    _db?.MarkAckReceived(data.RequestId);
                try
                {
                    var routing = Routing.Parser.ParseFrom(data.Payload);
                    if (routing.VariantCase == Routing.VariantOneofCase.ErrorReason)
                    {
                        bool ok = routing.ErrorReason == Routing.Types.Error.None;
                        if (ok)
                            Logger.Debug($"[Routing] ACK from !{packet.From:x8} for request {data.RequestId:x8}" +
                                (packet.RelayNode != 0 ? $" (relay …{packet.RelayNode:x2})" : ""));
                        else
                            Logger.Warn($"[Routing] *** NAK from !{packet.From:x8} for request {data.RequestId:x8}: {routing.ErrorReason} ***");

                        // Fail a pending remote-admin request immediately on NAK (PKI_FAILED from our
                        // own node, ADMIN_PUBLIC_KEY_UNAUTHORIZED from the target, MAX_RETRANSMIT from
                        // the route, …) so the UI can show the reason instead of a generic timeout.
                        if (!ok && data.RequestId != 0)
                        {
                            TaskCompletionSource<AdminMessage>? nakTcs = null;
                            lock (_dataLock)
                            {
                                if (_pendingRemoteByReqId.TryGetValue(data.RequestId, out var pend))
                                {
                                    LastRemoteAdminError = routing.ErrorReason;
                                    _remoteNakByReqId[data.RequestId] = routing.ErrorReason;
                                    _pendingRemoteByReqId.Remove(data.RequestId);
                                    if (_pendingRemoteRequests.TryGetValue(pend.NodeId, out var t) && ReferenceEquals(t, pend.Tcs))
                                        _pendingRemoteRequests.Remove(pend.NodeId);
                                    nakTcs = pend.Tcs;
                                }
                            }
                            // null result = "failed with LastRemoteAdminError", distinct from timeout
                            nakTcs?.TrySetResult(null!);
                        }

                        // A request we sent ourselves (traceroute, user info, position, telemetry) was refused:
                        // since FW 2.8.3 the node answers a rate-limited phone request with RATE_LIMIT_EXCEEDED
                        // instead of dropping it silently; NO_CHANNEL / NO_RESPONSE come from the mesh.
                        if (!ok && data.RequestId != 0 && TakeTrackedRequest(data.RequestId) is { } refused)
                        {
                            Logger.Warn($"[Request] {refused.Kind} to !{refused.Dest:x8} refused: {routing.ErrorReason}");
                            RequestRefused?.Invoke(this, (refused.Dest, refused.Kind, routing.ErrorReason));
                        }

                        // Notify the chat UI about delivery of one of our own sent messages: who answered
                        // (addressed node = receipt, our own node = implicit relay ack / own NAK), the error
                        // and the relayer's byte. ack_proof_status rides on the enclosing packet (FW 2.8+, else 0),
                        // as does the bearer the relay's copy was overheard on (transport_mechanism, FW 2.8.3+).
                        if (data.RequestId != 0)
                            MessageDeliveryUpdated?.Invoke(this, new MeshhessenClient.Models.DeliveryUpdate(
                                data.RequestId, packet.From, routing.ErrorReason, (int)packet.AckProofStatus, packet.RelayNode,
                                packet.TransportMechanism));
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error($"[Routing] Failed to parse routing payload: {ex.Message}");
                }
                break;

            case 4: // NODEINFO_APP
                HandleNodeInfoPacket(packet, data);
                break;

            case 3: // POSITION_APP
                HandlePositionPacket(packet, data);
                break;

            case 6: // ADMIN_APP
                HandleAdminMessage(packet, data);
                break;

            case 65: // STORE_FORWARD_APP — history a Store & Forward router replays to us
                HandleStoreForwardPacket(packet, data);
                break;

            case 67: // TELEMETRY_APP
                HandleTelemetryPacket(packet, data);
                break;

            case 70: // TRACEROUTE_APP
                HandleTraceroutePacket(packet, data);
                break;

            case 71: // NEIGHBORINFO_APP — a node's own report of who it hears directly
                HandleNeighborInfoPacket(packet, data);
                break;

            case 8: // WAYPOINT_APP
                HandleWaypointPacket(packet, data);
                break;

            case 36: // NODE_STATUS_APP — free-text status a node broadcasts (FW 2.7.20+)
                HandleNodeStatusPacket(packet, data);
                break;

            case 34: // PAXCOUNTER_APP: devices a node counted nearby, broadcast or answer to our request
                HandlePaxcounterPacket(packet, data);
                break;

            case 10: // DETECTION_SENSOR_APP
            case 11: // ALERT_APP
            case 66: // RANGE_TEST_APP: plain text of a module, shown as a message of its channel
                HandleModuleTextPacket(packet, data);
                break;

            case 37: // MESH_BEACON_APP: another mesh's invitation (channel, region, preset)
                HandleMeshBeaconPacket(packet, data);
                break;
        }
    }

    /// <summary>Port 36: a node's free-text status (StatusMessage proto). Updates the
    /// known-node entry and notifies the UI; an empty status clears the previous one.</summary>
    private void HandleNodeStatusPacket(MeshPacket packet, Data data)
    {
        try
        {
            var status = Meshtastic.Protobufs.StatusMessage.Parser.ParseFrom(data.Payload).Status ?? "";
            bool shouldFireEvent;
            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(packet.From, out var node))
                    node.Status = status;
                shouldFireEvent = !_isInitializing;
            }
            Logger.Debug($"[NodeStatus] !{packet.From:x8}: '{status}'");
            if (shouldFireEvent)
                NodeStatusReceived?.Invoke(this, (packet.From, status));
        }
        catch (Exception ex)
        {
            Logger.Error($"[NodeStatus] Failed to parse status payload: {ex.Message}");
        }
    }

    private string FormatChannelDisplay(uint channelValue)
    {
        // In Meshtastic: Channel 0-7 are valid indices
        // Higher values (>7) are channel hashes
        if (channelValue <= 7)
        {
            return channelValue.ToString();
        }
        else
        {
            // This is a channel hash - the message was sent on a different channel
            // where we don't have the matching PSK to decrypt it
            // This is normal when nodes in the network use additional channels
            return string.Format(System.Windows.Application.Current?.Resources["StrOtherChannel"] as string ?? "StrOtherChannel ({0})", channelValue & 0xFF);
        }
    }

    /// <summary>
    /// Store &amp; Forward history: a router replays stored texts to another node as STORE_FORWARD_APP packets
    /// (ROUTER_TEXT_DIRECT / ROUTER_TEXT_BROADCAST) under a fresh header id; the message's own id travels in
    /// original_id (FW 2.8.3). They are shown as the text messages they are; heartbeat, stats and history
    /// summaries only go to the log.
    /// </summary>
    private void HandleStoreForwardPacket(MeshPacket packet, Data data)
    {
        StoreAndForward sf;
        try { sf = StoreAndForward.Parser.ParseFrom(data.Payload); }
        catch (Exception ex)
        {
            Logger.Error($"[S&F] undecodable packet from !{packet.From:x8}: {ex.Message}");
            return;
        }

        NoteStoreForwardPacket(packet, sf);   // who the server is, what it announces (StoreForward.cs)

        var replay = ToReplayedText(packet, data, sf);
        if (replay == null)
        {
            Logger.Debug($"[S&F] {sf.Rr} from !{packet.From:x8}");
            return;
        }
        Logger.Debug($"[S&F] replayed text of !{replay.From:x8}, id {replay.Id:x8} (header id {packet.Id:x8})");
        HandleTextMessage(replay, replay.Decoded, storeForwardReplay: true);
    }

    /// <summary>Turns a replayed history entry back into the text packet it was: broadcast replays get their
    /// broadcast address back (the router addresses the replay to us), and the id becomes original_id when
    /// the router delivers it. Null for every other Store &amp; Forward message.</summary>
    public static MeshPacket? ToReplayedText(MeshPacket packet, Data data, StoreAndForward sf)
    {
        bool broadcast = sf.Rr == StoreAndForward.Types.RequestResponse.RouterTextBroadcast;
        bool direct = sf.Rr == StoreAndForward.Types.RequestResponse.RouterTextDirect;
        if (sf.VariantCase != StoreAndForward.VariantOneofCase.Text || !(broadcast || direct))
            return null;

        var replay = packet.Clone();
        var text = data.Clone();
        text.Portnum = PortNum.TextMessageApp;
        text.Payload = sf.Text;
        replay.Decoded = text;
        if (broadcast) replay.To = 0xFFFFFFFF;
        if (sf.OriginalId != 0) replay.Id = sf.OriginalId;
        return replay;
    }

    // ── Text packets already delivered in this session (sender + packet id) ──
    private readonly HashSet<ulong> _seenTextKeys = new();
    private readonly Queue<ulong> _seenTextOrder = new();
    private const int SeenTextCapacity = 2048;

    /// <summary>True the first time a text packet is seen in this session. The radio never hands the same
    /// packet over twice, but a Store &amp; Forward replay repeats a message we may have heard live, and a
    /// packet can arrive over RF and through the MQTT proxy.</summary>
    private bool NoteTextFirstSeen(uint from, uint id)
    {
        if (id == 0) return true;
        ulong key = ((ulong)from << 32) | id;
        lock (_seenTextKeys)
        {
            if (!_seenTextKeys.Add(key)) return false;
            _seenTextOrder.Enqueue(key);
            if (_seenTextOrder.Count > SeenTextCapacity)
                _seenTextKeys.Remove(_seenTextOrder.Dequeue());
            return true;
        }
    }

    private void HandleTextMessage(MeshPacket packet, Data data, bool storeForwardReplay = false)
    {
        try
        {
            if (!NoteTextFirstSeen(packet.From, packet.Id))
            {
                Logger.Debug($"[MSG] dropped: !{packet.From:x8} id {packet.Id:x8} was already delivered" +
                    (storeForwardReplay ? " (Store & Forward replay)" : ""));
                return;
            }

            // Ignored node (#104): the firmware already drops its packets at the router, so this only matters
            // for packets the client decodes itself (MQTT proxy) — keep those out of the chat as well.
            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(packet.From, out var ignoredNode) && ignoredNode.IsIgnored)
                {
                    Logger.Debug($"[MSG] dropped: !{packet.From:x8} is ignored");
                    return;
                }
            }

            // Check if this is a tap-back reaction (emoji flag != 0, reply_id set)
            // emoji is a fixed32 indicator flag (=1); actual emoji string is in payload
            if (data.Emoji != 0 && data.ReplyId != 0)
            {
                string emoji = Encoding.UTF8.GetString(data.Payload.ToByteArray());
                Logger.Debug($"Reaction received: '{emoji}' from !{packet.From:x8} for msg {data.ReplyId}");
                ReactionReceived?.Invoke(this, (data.ReplyId, emoji, packet.From));
                return;
            }

            byte[] payloadBytes = data.Payload.ToByteArray();
            string messageText = Encoding.UTF8.GetString(payloadBytes);

            // Debug: Log raw bytes for alert bell debugging (only log first few bytes to avoid spam)
            if (payloadBytes.Length > 0 && payloadBytes[0] == 0x07)
            {
                var hexDump = string.Join(" ", payloadBytes.Take(Math.Min(20, payloadBytes.Length)).Select(b => $"{b:X2}"));
                Logger.Info($"[MSG DEBUG] Alert Bell detected! First {Math.Min(20, payloadBytes.Length)} bytes from !{packet.From:x8}: {hexDump}");
            }

            string fromName = ModelNodeInfo.DefaultName(packet.From);
            bool senderKnown = false;
            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(packet.From, out var node))
                {
                    senderKnown = true;
                    if (!string.IsNullOrEmpty(node.Name) && node.Name != "Unknown")
                        fromName = node.Name;
                }
            }

            // Unknown sender in chat: silently request their NodeInfo so the name
            // (and, for PKI, their public key) resolves. A DM to us is requested
            // immediately (low volume, high value); a channel/broadcast sender goes
            // through a global burst-guard so a busy channel doesn't flood the mesh.
            if (!senderKnown && _myNodeId != 0 && packet.From != _myNodeId)
            {
                if (packet.To == _myNodeId)
                    _ = RequestNodeInfoAsync(packet.From, reason: "unknown DM sender", channel: packet.Channel);
                else
                    RequestUnknownNodeInfoThrottled(packet.From, packet.Channel);
            }

            int hops = (packet.HopStart == 0 || packet.HopLimit > packet.HopStart)
                ? -1 : (int)(packet.HopStart - packet.HopLimit);

            // The packet's rx_time (when our node heard it), not the moment we process it: the firmware queues
            // packets for the phone while no app is connected and back-dates their rx_time, so a backlog after
            // connecting keeps its real times — before, every backlog message carried the connect time.
            var heardAt = PacketHeardAt(packet);
            var messageItem = new MessageItem
            {
                Id = packet.Id,
                Time = MessageItem.FormatTime(heardAt),
                SortTime = heardAt,
                RxUnix = PlausibleRxUnix(packet),
                From = fromName,
                FromId = packet.From,
                ToId = packet.To,
                Message = messageText,
                Channel = FormatChannelDisplay(packet.Channel),
                IsViaMqtt = packet.ViaMqtt,
                ReplyId = data.ReplyId,
                HopCount = hops,
                RxSnr  = hops == 0 && !packet.ViaMqtt && packet.RxSnr  != 0f ? packet.RxSnr  : null,
                RxRssi = hops == 0 && !packet.ViaMqtt && packet.RxRssi != 0  ? packet.RxRssi : null,
                // A decoded DM: the firmware leaves pki_encrypted set when IT decrypted via PKI; false means the
                // sender used the channel key (no key for us). Channel messages carry no flag.
                IsPki = packet.To != 0xFFFFFFFF && packet.To != 0 ? (packet.PkiEncrypted ? 1 : 0) : -1,
                // The radio checked the XEdDSA signature against the sender's key (FW 2.8, policy Balanced/Strict
                // on the sending side). Store & Forward replays keep the verdict since FW 2.8.3.
                IsSigned = packet.XeddsaSigned,
                // Data.bitfield bit 2: the sending client says a bot or script wrote this, not a person.
                IsAutomated = data.HasBitfield && (data.Bitfield & DataBitfieldAutomation) != 0,
                IsStoreForwardReplay = storeForwardReplay,
            };

            MessageReceived?.Invoke(this, messageItem);
        }
        catch (Exception ex)
        {
            Logger.Error($"Text message handling failed: {ex.Message}");
        }
    }

    private void HandleWaypointPacket(MeshPacket packet, Data data)
    {
        try
        {
            var wp = Waypoint.Parser.ParseFrom(data.Payload);
            // id=0 with empty payload can be a delete signal – ignore
            if (wp.Id == 0) return;
            // A locked waypoint is only changed or deleted by the node it is locked to (Waypoints.cs).
            if (!AdmitWaypointPacket(wp, packet.From)) return;

            bool isDelete = (wp.LatitudeI == 0 && wp.LongitudeI == 0 && string.IsNullOrEmpty(wp.Name))
                         || wp.Expire == 1;
            if (isDelete)
            {
                _db?.DeleteWaypoint(wp.Id);
                Logger.Info($"Waypoint deleted: id={wp.Id}");
                WaypointDeleted?.Invoke(this, wp.Id);
                return;
            }

            var entry = new TelemetryDatabaseService.WaypointEntry(
                Id:          wp.Id,
                Name:        string.IsNullOrEmpty(wp.Name) ? $"WP-{wp.Id}" : wp.Name,
                Description: wp.Description,
                Latitude:    wp.LatitudeI / 1e7,
                Longitude:   wp.LongitudeI / 1e7,
                Expire:      wp.Expire > 0 ? wp.Expire : null,
                LockedTo:    wp.LockedTo > 0 ? wp.LockedTo : null,
                Icon:        wp.Icon,
                FromNode:    packet.From,
                ReceivedAt:  PacketHeardAt(packet));

            _db?.UpsertWaypoint(entry);
            Logger.Info($"Waypoint received: id={wp.Id}, name={entry.Name}, lat={entry.Latitude:F6}, lon={entry.Longitude:F6}");
            WaypointReceived?.Invoke(this, entry);
        }
        catch (Exception ex)
        {
            Logger.Error($"HandleWaypointPacket error: {ex.Message}");
        }
    }

    /// <summary>NEIGHBORINFO_APP: the reporting node lists every node it hears DIRECTLY
    /// over RF, with SNR. The packet may reach us over any route (relays, MQTT) — the
    /// content still describes genuine RF links at the reporter, so it feeds rf_links.
    /// If WE are in the list, the reporter hears us directly: that is neighbour evidence
    /// for the node list and map (see NoteHeardUsDirect for the MQTT guard).</summary>
    private void HandleNeighborInfoPacket(MeshPacket packet, Data data)
    {
        try
        {
            var ni = NeighborInfo.Parser.ParseFrom(data.Payload);
            if (ni.NodeId == 0) return;
            Logger.Debug($"NeighborInfo from !{ni.NodeId:x8}: {ni.Neighbors.Count} direct neighbors");
            var heardAt = PacketHeardAt(packet);   // when our node heard the report, not when we process it
            foreach (var n in ni.Neighbors)
            {
                if (n.NodeId == 0) continue;
                try
                {
                    _db?.UpsertRfLink(ni.NodeId, n.NodeId,
                        n.Snr != 0f ? n.Snr : null, "neighborinfo", heardAt.ToUniversalTime());
                }
                catch { /* non-critical */ }
                if (n.NodeId == _myNodeId && _myNodeId != 0)
                    NoteHeardUsDirect(ni.NodeId, n.Snr != 0f ? n.Snr : null, heardAt);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"NeighborInfo parse failed: {ex.Message}");
        }
    }

    /// <summary>Evidence that <paramref name="reporter"/> hears OUR node directly: its NeighborInfo lists us, or
    /// the first leg of a traceroute from us carried a real SNR measured by it. Accepted only for nodes we hear
    /// over RF ourselves within <see cref="ModelNodeInfo.RfMemory"/> (any hop count): a node that only ever
    /// reaches us via MQTT cannot become a direct neighbour through a claim in a payload — however that payload
    /// got here, and whatever the firmware's own neighbour table (which does not check via_mqtt) believes.</summary>
    private void NoteHeardUsDirect(uint reporter, float? snr, DateTime? at = null)
    {
        if (reporter == 0 || reporter == _myNodeId) return;
        var when = at ?? DateTime.Now;
        ModelNodeInfo? changed = null;
        lock (_dataLock)
        {
            if (_knownNodes.TryGetValue(reporter, out var n) && n.Link is LinkClass.Rf or LinkClass.Direct
                && !(n.HeardUsDirectAt > when))   // a backlog report must not pull a fresher one back
            {
                n.HeardUsDirectAt = when;
                if (snr.HasValue) n.HeardUsSnr = snr;
                changed = n;
            }
        }
        if (changed != null)
        {
            Logger.Debug($"[Links] !{reporter:x8} reports hearing us directly (snr {snr?.ToString("F1") ?? "?"})");
            NodeInfoReceived?.Invoke(this, changed);
        }
    }

    /// <summary>Our own radio heard <paramref name="neighbor"/> directly: the last leg of a traceroute reply
    /// is received and measured by our node (a reply that came via MQTT carries no RF SNR there and is
    /// filtered before this is called).</summary>
    private void NoteWeHeardDirect(uint neighbor, float? snr, DateTime? at = null)
    {
        if (neighbor == 0 || neighbor == _myNodeId) return;
        var when = at ?? DateTime.Now;
        ModelNodeInfo? changed = null;
        lock (_dataLock)
        {
            if (_knownNodes.TryGetValue(neighbor, out var n) && !(n.DirectNeighborAt > when))
            {
                n.DirectNeighborAt = when;
                if (snr.HasValue) n.DirectNeighborSnr = snr;
                changed = n;
            }
        }
        if (changed != null) NodeInfoReceived?.Invoke(this, changed);
    }

    private void HandleTraceroutePacket(MeshPacket packet, Data data)
    {
        try
        {
            var routeDiscovery = RouteDiscovery.Parser.ParseFrom(data.Payload);
            // Only an answer is a result. A trace another node runs towards us arrives here as well (the
            // firmware hands it over, Funk-Echo counts it): it used to be filed as OUR trace to the sender,
            // stored under request id 0 and written into rf_links with the path the wrong way round.
            if (!IsTracerouteReply(data))
            {
                Logger.Debug($"Traceroute request from !{packet.From:x8} to us ({routeDiscovery.Route.Count} relays on its way): our node answers it, not a result");
                return;
            }
            Logger.Info($"Traceroute received: {routeDiscovery.Route.Count} forward hops, {routeDiscovery.RouteBack.Count} return hops, from !{packet.From:x8}");

            var heardAt = PacketHeardAt(packet);   // when our node heard the reply — a backlog keeps its time
            var result = new TracerouteResult
            {
                RequestId = data.RequestId,
                DestinationNodeId = packet.From, // response comes FROM the destination
                SourceNodeId = _myNodeId,
                IsViaMqtt = packet.ViaMqtt,
                ArrivalBearer = packet.TransportMechanism.ToRelayBearer(),
                RouteForward = routeDiscovery.Route.ToList(),
                SnrTowards = routeDiscovery.SnrTowards.ToList(),
                RouteBack = routeDiscovery.RouteBack.ToList(),
                SnrBack = routeDiscovery.SnrBack.ToList(),
                ReceivedAt = heardAt,
            };

            TracerouteReceived?.Invoke(this, result);
            // The request is answered. Requests that never get here are the other half of the picture.
            try { _db?.NoteTracerouteAnswered(data.RequestId, heardAt.ToUniversalTime()); } catch { /* statistics only */ }

            // Persist hops for telemetry analysis
            try { _db?.InsertTracerouteHops(result); }
            catch (Exception ex) { Logger.Error($"TelemetryDB traceroute insert failed: {ex.Message}"); }

            // RF-link evidence: adjacent nodes in a traceroute path heard each other by
            // definition. SNR values are proto-scaled by 4; links are only recorded when a
            // real SNR was measured — an MQTT bridge segment inside the path carries no RF
            // SNR (sentinel −128, or raw 0 = rx_snr of a non-RF reception), so this also
            // keeps MQTT legs out of the RF-link table.
            try
            {
                void RecordPath(List<uint> path, List<int> snrs)
                {
                    for (int i = 0; i + 1 < path.Count; i++)
                    {
                        if (i >= snrs.Count || Models.TracerouteResult.IsNonRfSnr(snrs[i])) continue;
                        // An unknown hop (the firmware writes the broadcast address for a relay that did not
                        // enter itself) is nobody: the node after it measured a real SNR, but not of whom.
                        if (path[i] == 0xFFFFFFFF || path[i + 1] == 0xFFFFFFFF) continue;
                        _db?.UpsertRfLink(observer: path[i + 1], neighbor: path[i],
                            snr: snrs[i] / 4f, source: "traceroute", timestamp: heardAt.ToUniversalTime());
                        // Legs touching our own node are neighbour evidence: the leg INTO us was measured by
                        // our radio (we heard path[i] directly), the leg OUT of us by its receiver (it hears us).
                        if (_myNodeId == 0) continue;
                        if (path[i + 1] == _myNodeId) NoteWeHeardDirect(path[i], snrs[i] / 4f, heardAt);
                        else if (path[i] == _myNodeId) NoteHeardUsDirect(path[i + 1], snrs[i] / 4f, heardAt);
                    }
                }
                var fwd = new List<uint> { result.SourceNodeId };
                fwd.AddRange(result.RouteForward);
                fwd.Add(result.DestinationNodeId);
                RecordPath(fwd, result.SnrTowards);

                var back = new List<uint> { result.DestinationNodeId };
                back.AddRange(result.RouteBack);
                back.Add(result.SourceNodeId);
                RecordPath(back, result.SnrBack);
            }
            catch (Exception ex) { Logger.Error($"TelemetryDB rf_link insert failed: {ex.Message}"); }
        }
        catch (Exception ex)
        {
            Logger.Error($"Traceroute handling failed: {ex.Message}");
        }
    }

    public async Task SendTracerouteAsync(uint destinationId, bool hfOnly = false)
    {
        try
        {
            if (hfOnly && await TrySendHfOnlyTracerouteAsync(destinationId))
                return; // crafted packet sent; falls through to the normal path on failure

            var routeDiscovery = new RouteDiscovery();
            var meshPacket = new MeshPacket
            {
                From = _myNodeId,
                To = destinationId,
                Channel = 0,
                Decoded = new Data
                {
                    Portnum = (PortNum)70, // TRACEROUTE_APP
                    Payload = routeDiscovery.ToByteString(),
                    WantResponse = true,
                },
                Id = NewPacketId(),
                WantAck = false,
                HopLimit = OutgoingHopLimit(),
                HopStart = OutgoingHopLimit(),
            };

            var toRadio = new ToRadio { Packet = meshPacket };
            TrackRequest(meshPacket.Id, destinationId, "Traceroute");
            await SendToRadioAsync(toRadio);
            _db?.NoteTracerouteRequest(meshPacket.Id, destinationId, rfOnly: false);
            Logger.Info($"Traceroute request sent to !{destinationId:x8}{(hfOnly ? " (HF-only fallback to normal path!)" : "")}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Error sending traceroute: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// "HF only" traceroute: sends the request as a PRE-ENCRYPTED packet so the
    /// ok_to_mqtt bit inside the Data payload stays CLEARED. Background: for packets the
    /// phone hands over as plaintext, the firmware force-ORs its own
    /// lora.config_ok_to_mqtt into the bitfield (Router.cpp, perhapsEncode) — the client
    /// cannot clear it that way. For an already-encrypted packet the firmware transmits
    /// the payload untouched. MQTT gateways on public brokers (anything that is not a
    /// literal RFC1918 address, i.e. also the Meshhessen broker) then refuse to uplink
    /// the packet, so the traceroute runs over RF exclusively. Relays can still append
    /// themselves: they hold the channel key and re-encrypt without touching the
    /// bitfield (perhapsEncode only rewrites it for packets they originate).
    /// Returns false when crafting isn't possible (no primary channel key, channel hash
    /// 0, not connected) — caller falls back to the normal path.
    /// </summary>
    private async Task<bool> TrySendHfOnlyTracerouteAsync(uint destinationId)
    {
        if (_myNodeId == 0) return false;

        Channel? primary;
        lock (_dataLock)
        {
            primary = _tempChannels.FirstOrDefault(c => c.Role == ChannelRole.Primary)
                   ?? _tempChannels.FirstOrDefault(c => c.Index == 0);
        }
        if (primary == null) return false;
        var key = ExpandChannelKey(primary);
        if (key == null) return false;
        int hash = ChannelHash(primary, key);
        // Hash 0 would be rewritten to a channel INDEX by the firmware's sendLocal — bail out
        if (hash == 0) return false;

        uint id = (uint)Random.Shared.Next(1, int.MaxValue);
        var data = new Data
        {
            Portnum      = (PortNum)70, // TRACEROUTE_APP
            Payload      = new RouteDiscovery().ToByteString(),
            WantResponse = true,
            // bit0 = OK_TO_MQTT (deliberately 0), bit1 = WANT_RESPONSE
            Bitfield     = 1u << 1,
        };

        // AEAD channels (FW 2.8) use AES-CCM with appended tag instead of plain CTR —
        // a CTR pre-encryption would be rejected by every node on the channel.
        var cipher = primary.Settings?.UseAead == true
            ? ChannelAead.Encrypt(key, _myNodeId, destinationId, id, data.ToByteArray())
            : AesCtrCrypt(key, _myNodeId, id, data.ToByteArray());
        if (cipher == null) return false;

        var meshPacket = new MeshPacket
        {
            From      = _myNodeId, // firmware zeroes + restores this before TX → nonce matches
            To        = destinationId,
            Id        = id,
            Channel   = (uint)hash,
            Encrypted = ByteString.CopyFrom(cipher),
            WantAck   = false,
            // The hop limit sits in the header, outside the pre-encrypted payload: the node's own limit applies.
            HopLimit  = OutgoingHopLimit(),
            HopStart  = OutgoingHopLimit(),
        };
        await SendToRadioAsync(new ToRadio { Packet = meshPacket });
        _db?.NoteTracerouteRequest(id, destinationId, rfOnly: true);
        Logger.Info($"Traceroute request (HF only, ok_to_mqtt=0) sent to !{destinationId:x8} " +
            $"pktId={id:x8} chanHash=0x{hash:x2}");
        return true;
    }

    public async Task SendReactionAsync(string emoji, uint replyId, uint destinationId, uint channel = 0)
    {
        try
        {
            var meshPacket = new MeshPacket
            {
                From = _myNodeId,
                To = destinationId,
                Channel = channel,
                Decoded = new Data
                {
                    Portnum = (PortNum)1, // TEXT_MESSAGE_APP
                    Payload = ByteString.CopyFromUtf8(emoji), // emoji string in payload
                    ReplyId = replyId,
                    Emoji = 1, // fixed32 indicator flag: marks this as a tap-back reaction
                },
                Id = NewPacketId(),
                WantAck = false,
                HopLimit = OutgoingHopLimit(),
                HopStart = 0,
            };

            var toRadio = new ToRadio { Packet = meshPacket };
            // A reaction is a text packet: the firmware takes one every two seconds and refuses the next.
            TrackRequest(meshPacket.Id, destinationId, "Reaction");
            await SendToRadioAsync(toRadio);
            RaiseLocalPacketSent(meshPacket);
            Logger.Info($"Reaction '{emoji}' sent for msg {replyId} to !{destinationId:x8}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Error sending reaction: {ex.Message}");
            throw;
        }
    }

    // ── Info / telemetry requests (like the Android app's node menu) ──────────
    // All of these set want_response=true so the remote node replies with its data,
    // which then arrives as a normal packet routed through RouteDecodedData().

    public enum InfoRequestType
    {
        UserInfo, Position,
        DeviceMetrics, EnvironmentMetrics, AirQualityMetrics,
        PowerMetrics, LocalStats, HostMetrics, PaxCounter,
        NeighborInfo
    }

    /// <summary>Record that we just sent an explicit info-request to a node (see <see cref="_recentInfoRequests"/>).</summary>
    private void NoteInfoRequestSent(uint nodeId)
    {
        lock (_dataLock)
        {
            _recentInfoRequests[nodeId] = DateTime.UtcNow;
            if (_recentInfoRequests.Count > 32)
            {
                var cutoff = DateTime.UtcNow - InfoReplyWindow;
                foreach (var k in _recentInfoRequests.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList())
                    _recentInfoRequests.Remove(k);
            }
        }
    }

    /// <summary>True if we sent an explicit info-request to this node within <see cref="InfoReplyWindow"/>.</summary>
    private bool HasRecentInfoRequest(uint nodeId)
    {
        lock (_dataLock)
            return _recentInfoRequests.TryGetValue(nodeId, out var t) && (DateTime.UtcNow - t) < InfoReplyWindow;
    }

    /// <summary>Asks a node for one kind of information. <paramref name="channelOverride"/> sends the request on
    /// that channel index (issue #114, "request over channel"); without it the channel we last decoded a packet
    /// from this node on is used, else the primary.</summary>
    public async Task RequestNodeInfoAsync(uint destinationId, InfoRequestType type, uint? channelOverride = null)
    {
        try
        {
            uint portnum;
            ByteString payload;

            switch (type)
            {
                case InfoRequestType.UserInfo:
                    // NODEINFO_APP — want_response triggers the reply with their User. The payload must be
                    // OUR user (as Android sends it, and as the automatic request does): the firmware decodes
                    // an empty payload as a User with empty names and writes it into the peer's NodeDB
                    // (NodeDB::updateUser copies names unconditionally) — the manual request used to wipe
                    // our own name and hardware on the peer until our next NodeInfo broadcast. With our key
                    // in the payload the peer also learns it, which is what the yellow key needs.
                    portnum = 4;
                    payload = BuildOwnUser().ToByteString();
                    break;

                case InfoRequestType.Position:
                    portnum = 3; // POSITION_APP
                    payload = new Position
                    {
                        Time = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                    }.ToByteString();
                    break;

                case InfoRequestType.PaxCounter:
                    portnum = 34; // PAXCOUNTER_APP
                    payload = new Paxcount().ToByteString();
                    break;

                case InfoRequestType.NeighborInfo:
                    // NEIGHBORINFO_APP — the module answers want_response with the node's neighbour table
                    // (NeighborInfoModule::allocReply, throttled to one reply per 3 min). Remote nodes get an
                    // empty payload like the Android app sends; our own node gets Android's "dummy" NeighborInfo
                    // (one neighbour id 0 / snr 0, which the firmware recognises and ignores) so it answers
                    // without recording a phantom neighbour first. The reply lands in the rf_links table.
                    portnum = 71;
                    payload = destinationId == _myNodeId
                        ? new NeighborInfo
                        {
                            NodeId = _myNodeId,
                            LastSentById = _myNodeId,
                            NodeBroadcastIntervalSecs = 3600,
                            Neighbors =
                            {
                                new Neighbor
                                {
                                    NodeId = 0, Snr = 0f,
                                    LastRxTime = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                                    NodeBroadcastIntervalSecs = 3600,
                                },
                            },
                        }.ToByteString()
                        : ByteString.Empty;
                    break;

                default:
                    portnum = 67; // TELEMETRY_APP
                    var t = new Telemetry();
                    switch (type)
                    {
                        case InfoRequestType.DeviceMetrics:      t.DeviceMetrics      = new DeviceMetrics();      break;
                        case InfoRequestType.EnvironmentMetrics: t.EnvironmentMetrics = new EnvironmentMetrics(); break;
                        case InfoRequestType.AirQualityMetrics:  t.AirQualityMetrics  = new AirQualityMetrics();  break;
                        case InfoRequestType.PowerMetrics:       t.PowerMetrics       = new PowerMetrics();       break;
                        case InfoRequestType.LocalStats:         t.LocalStats         = new LocalStats();         break;
                        case InfoRequestType.HostMetrics:        t.HostMetrics        = new HostMetrics();        break;
                    }
                    payload = t.ToByteString();
                    break;
            }

            // Issue #81: this always went out on channel 0 (our primary). A node that only shares a secondary
            // channel with us (private channel added as index 1 here, index 0 there) could not decrypt it and
            // never answered — its public key stayed missing on both sides. Use the channel we last decoded a
            // packet from this node on, like the automatic requests do.
            uint channel;
            bool knownChannel;
            // A node this session has decoded nothing from: the channel the device's node database heard it
            // on (NodeInfo.channel), as the Android app does, instead of the primary.
            uint nodeDbChannel = NodeDbChannelOf(destinationId);
            lock (_pendingPkiLock)
            {
                knownChannel = _lastGoodChannel.TryGetValue(destinationId, out var good);
                channel = channelOverride ?? (knownChannel ? good : nodeDbChannel);
            }

            var meshPacket = new MeshPacket
            {
                From = _myNodeId,
                To = destinationId,
                Channel = channel,
                Decoded = new Data
                {
                    Portnum = (PortNum)portnum,
                    Payload = payload,
                    WantResponse = true,
                    Dest = destinationId,
                },
                Id = NewPacketId(),
                WantAck = false,
                HopLimit = OutgoingHopLimit(),
                HopStart = OutgoingHopLimit(),
            };

            TrackRequest(meshPacket.Id, destinationId, type.ToString());
            await SendToRadioAsync(new ToRadio { Packet = meshPacket });
            NoteInfoRequestSent(destinationId);
            Logger.Info($"Info request ({type}) sent to !{destinationId:x8} on channel {channel}" +
                             (channelOverride.HasValue ? " (channel picked by the user)"
                              : knownChannel ? ""
                              : nodeDbChannel != 0 ? " (channel from the device's node database)"
                              : " (no packet decoded from this node yet — primary channel)"));
        }
        catch (Exception ex)
        {
            Logger.Error($"Error sending info request ({type}): {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Asks our own node for its LocalStats now (bad packets, noise floor, relay counters).
    /// The firmware sends them on its own only every 15 minutes; the "Funk" LED would have nothing to
    /// show for that long after connecting, and its shares need two reports. The request is addressed
    /// to the node itself, so it never goes on air: the firmware answers it locally
    /// (DeviceTelemetryModule::allocReply, local_stats). The answer arrives like every other
    /// telemetry packet and raises <see cref="OwnLocalStatsReceived"/>.
    /// </summary>
    public async Task RequestOwnLocalStatsAsync()
    {
        if (_myNodeId == 0 || _isDisconnecting) return;
        try
        {
            var packet = new MeshPacket
            {
                From = _myNodeId,
                To = _myNodeId,
                Decoded = new Data
                {
                    Portnum = (PortNum)67,   // TELEMETRY_APP
                    Payload = new Telemetry { LocalStats = new LocalStats() }.ToByteString(),
                    WantResponse = true,
                    Dest = _myNodeId,
                },
                Id = NewPacketId(),
                WantAck = false,
            };
            await SendToRadioAsync(new ToRadio { Packet = packet });
            Logger.Debug("[LocalStats] asked our own node for its radio counters");
        }
        catch (Exception ex)
        {
            Logger.Warn($"[LocalStats] request to our own node failed: {ex.Message}");
        }
    }

    public Dictionary<uint, ModelNodeInfo> GetKnownNodes()
    {
        lock (_dataLock)
        {
            return new Dictionary<uint, ModelNodeInfo>(_knownNodes);
        }
    }

    public uint GetMyNodeId() => _myNodeId;

    private void HandleNodeInfo(Meshtastic.Protobufs.NodeInfo protoNodeInfo)
    {
        try
        {
            // Protobuf strings are never null: a user with empty names is as good as no user. Such a row
            // (the device heard the node by id only — e.g. packets only this client could decrypt, or the
            // NodeDB lost the user) must not overwrite a known name; it gets the identity we stored earlier.
            var user = protoNodeInfo.User;

            // Identity gate (FW 2.8: number = crc32(public key)): a node that reappears under its key-derived
            // number takes its history along; the stale row of a number whose node moved on is dropped.
            var rowKey = user?.PublicKey is { Length: > 0 } rowPk ? rowPk.ToByteArray() : null;
            if (!AdmitIdentity(protoNodeInfo.Num, rowKey, user?.LongName)) return;

            bool hasRealUser = user != null && (!string.IsNullOrEmpty(user.LongName) || !string.IsNullOrEmpty(user.ShortName));
            TelemetryDatabaseService.NodeIdentity? stored = null;
            if (!hasRealUser)
                lock (_dataLock) { _identityCache.TryGetValue(protoNodeInfo.Num, out stored); }

            var nodeInfo = new ModelNodeInfo
            {
                NodeId = protoNodeInfo.Num,
                Id = $"!{protoNodeInfo.Num:x8}",
                ShortName = hasRealUser ? user!.ShortName : $"{protoNodeInfo.Num:x4}",
                LongName = hasRealUser ? (!string.IsNullOrEmpty(user!.LongName) ? user.LongName : user.ShortName)
                                       : ModelNodeInfo.DefaultName(protoNodeInfo.Num),
                Name = hasRealUser ? (!string.IsNullOrEmpty(user!.LongName) ? user.LongName : user.ShortName)
                                   : ModelNodeInfo.DefaultName(protoNodeInfo.Num),
                Snr = protoNodeInfo.Snr.ToString("F1"),
                LastSeenDateTime = protoNodeInfo.LastHeard > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(protoNodeInfo.LastHeard).LocalDateTime
                    : DateTime.Now,
                LastSeen = FormatLastSeen(protoNodeInfo.LastHeard > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(protoNodeInfo.LastHeard).LocalDateTime
                    : DateTime.Now)
            };

            if (protoNodeInfo.Position != null)
            {
                if (protoNodeInfo.Position.LatitudeI != 0 || protoNodeInfo.Position.LongitudeI != 0)
                {
                    nodeInfo.Latitude = protoNodeInfo.Position.LatitudeI / 1e7;
                    nodeInfo.Longitude = protoNodeInfo.Position.LongitudeI / 1e7;
                    nodeInfo.Altitude = protoNodeInfo.Position.Altitude;
                    if (protoNodeInfo.Position.PrecisionBits > 0)
                        nodeInfo.PositionPrecisionBits = (int)protoNodeInfo.Position.PrecisionBits;
                    Logger.Debug($"  Node {nodeInfo.Id}: GPS lat={nodeInfo.Latitude:F6}, lon={nodeInfo.Longitude:F6}, alt={nodeInfo.Altitude}m");
                }
                else
                {
                    Logger.Debug($"  Node {nodeInfo.Id}: Position present but LatI=LonI=0 (no GPS fix)");
                }
            }
            else
            {
                Logger.Debug($"  Node {nodeInfo.Id}: No position data");
            }

            // Only what the row really carries: battery_level and voltage are optional, and a row whose metrics
            // lack them must not show "0%". Level 101 = external power / no battery (shown as 🔌).
            if (protoNodeInfo.DeviceMetrics is { } nodeDbMetrics)
            {
                if (nodeDbMetrics.HasBatteryLevel) nodeInfo.BatteryValue = nodeDbMetrics.BatteryLevel;
                if (nodeDbMetrics.HasVoltage && nodeDbMetrics.Voltage > 0f) nodeInfo.BatteryVoltage = nodeDbMetrics.Voltage;
            }

            if (protoNodeInfo.User?.HwModel is HardwareModel hw && hw != HardwareModel.Unset)
                nodeInfo.HardwareModel = hw.ToString();

            if (_nodeKeyService != null && protoNodeInfo.User?.PublicKey.Length > 0)
            {
                var pubKey = protoNodeInfo.User.PublicKey.ToByteArray();
                _nodeKeyService.CheckAndUpdate(
                    protoNodeInfo.Num,
                    protoNodeInfo.User.ShortName ?? "",
                    protoNodeInfo.User.LongName ?? "",
                    pubKey,
                    _pskMismatchAction);
                RetryPendingPkiForNode(protoNodeInfo.Num, pubKey);
            }

            nodeInfo.PkiKeyKnown  = _nodeKeyService?.GetPublicKey(protoNodeInfo.Num) != null;
            nodeInfo.IsFavorite   = protoNodeInfo.IsFavorite;
            nodeInfo.IsIgnored    = protoNodeInfo.IsIgnored;
            nodeInfo.IsMuted      = protoNodeInfo.IsMuted;
            nodeInfo.DeviceChannel = protoNodeInfo.Channel;
            nodeInfo.IsUnmessagable = user is { HasIsUnmessagable: true, IsUnmessagable: true };
            nodeInfo.SignsPackets = protoNodeInfo.HasXeddsaSigned;
            nodeInfo.KeyVerified  = protoNodeInfo.IsKeyManuallyVerified;
            nodeInfo.IsViaMqtt    = protoNodeInfo.ViaMqtt;
            // hops_away is optional: unset (older firmware / never heard) must stay "unknown", not become 0 hops.
            nodeInfo.HopsToReach  = protoNodeInfo.HasHopsAway ? (int)protoNodeInfo.HopsAway : null;
            // Only firmware 2.8+ fills this bit; on older firmware false would be
            // indistinguishable from "not supported", so leave it null there.
            if (FirmwareCaps.AtLeast(GetFirmwareVersion(), 2, 8))
                nodeInfo.HeardOnCurrentLora = protoNodeInfo.HeardOnCurrentLora;
            if (hasRealUser)
                nodeInfo.Role = user!.Role.ToString();
            else if (stored != null)
                ApplyStoredIdentity(nodeInfo, stored);   // names, hardware, role from an earlier session

            // Update DeviceInfo if this is our own node. my_info carries no names — they only exist in this
            // NodeDB row (or a live User packet of our own node, which rarely reaches the phone API). Only the
            // hardware model was copied here, so BuildOwnUser fell back to "!id"/"ddc8" and every peer we
            // asked for user info saw us without a name.
            if (protoNodeInfo.Num == _myNodeId && _myDeviceInfo != null)
            {
                lock (_dataLock)
                {
                    if (!string.IsNullOrEmpty(nodeInfo.HardwareModel))
                        _myDeviceInfo.HardwareModel = nodeInfo.HardwareModel;
                    if (user?.HwModel is HardwareModel ownHw && ownHw != HardwareModel.Unset)
                        _myHwModel = ownHw;
                    if (hasRealUser)
                    {
                        _myDeviceInfo.ShortName = user!.ShortName;
                        _myDeviceInfo.LongName  = user.LongName;
                    }
                }
            }

            bool shouldFireEvent;
            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(protoNodeInfo.Num, out var existing))
                {
                    // Names only from a real user — or from the stored identity while the entry still carries
                    // a placeholder. A row without (real) user never wipes a known name.
                    bool applyNames = hasRealUser
                        || (stored != null && ModelNodeInfo.IsPlaceholderName(existing.Name, existing.NodeId));
                    MergeNodeInfo_NoLock(existing, nodeInfo, hasUser: applyNames, deviceFlags: true);
                    nodeInfo = existing;
                }
                else
                {
                    _knownNodes[protoNodeInfo.Num] = nodeInfo;
                }
                ApplyPendingPosition_NoLock(nodeInfo);
                shouldFireEvent = !_isInitializing;
            }

            // Live NodeDB rows with real names are remembered one by one; the init burst is stored in one
            // transaction after "Init complete" (see InitializeAsync).
            if (hasRealUser && !_isInitializing)
                RememberIdentity(nodeInfo);

            if (_debugSerial)
            {
                Logger.Info($"HandleNodeInfo: Node {nodeInfo.Id} stored, total nodes={_knownNodes.Count}, shouldFireEvent={shouldFireEvent}");
            }

            // Nur Events feuern wenn NICHT initialisierend (außerhalb des Locks!)
            if (shouldFireEvent)
            {
                NodeInfoReceived?.Invoke(this, nodeInfo);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Error handling node info: {ex.Message}");
        }
    }

    private void HandleNodeInfoPacket(MeshPacket packet, Data data)
    {
        try
        {
            var user = User.Parser.ParseFrom(data.Payload);

            // Identity gate, as for the device's NodeDB rows (see HandleNodeInfo / AdmitIdentity). A move is
            // only accepted when the new number is the CRC of the presented key, so a NodeInfo broadcast
            // cannot claim another node's history by copying its public key.
            var packetKey = user.PublicKey.Length > 0 ? user.PublicKey.ToByteArray() : null;
            if (!AdmitIdentity(packet.From, packetKey, user.LongName)) return;

            if (_nodeKeyService != null && user.PublicKey.Length > 0)
            {
                var pubKey = user.PublicKey.ToByteArray();
                _nodeKeyService.CheckAndUpdate(
                    packet.From,
                    user.ShortName ?? "",
                    user.LongName ?? "",
                    pubKey,
                    _pskMismatchAction);
                RetryPendingPkiForNode(packet.From, pubKey);
            }

            // Protobuf strings are never null: an empty long name falls back to the short name, and a user
            // without any name must not overwrite a known one (merge below only applies names when real).
            bool hasRealUser = !string.IsNullOrEmpty(user.LongName) || !string.IsNullOrEmpty(user.ShortName);
            var nodeInfo = new ModelNodeInfo
            {
                NodeId = packet.From,
                Id = $"!{packet.From:x8}",
                Name = !string.IsNullOrEmpty(user.LongName) ? user.LongName
                     : !string.IsNullOrEmpty(user.ShortName) ? user.ShortName
                     : ModelNodeInfo.DefaultName(packet.From),
                ShortName = user.ShortName ?? "",
                LongName = user.LongName ?? "",
                Snr = packet.RxSnr != 0f ? packet.RxSnr.ToString("F1") : "-",
                SnrValue = packet.RxSnr != 0f && IsDirectRx(packet) ? packet.RxSnr : null,
                Rssi = packet.RxRssi != 0 ? packet.RxRssi.ToString() : "-",
                LastSeen = FormatLastSeen(PacketHeardAt(packet)),
                LastSeenDateTime = PacketHeardAt(packet),
                HardwareModel = user.HwModel != HardwareModel.Unset ? user.HwModel.ToString() : "",
                PkiKeyKnown = _nodeKeyService?.GetPublicKey(packet.From) != null,
                Role = user.Role.ToString(),
                IsUnmessagable = user.HasIsUnmessagable && user.IsUnmessagable,
            };

            // Update DeviceInfo if this is our own node
            if (packet.From == _myNodeId && _myDeviceInfo != null)
            {
                lock (_dataLock)
                {
                    if (user.HwModel != HardwareModel.Unset)
                    {
                        _myDeviceInfo.HardwareModel = user.HwModel.ToString();
                        _myHwModel = user.HwModel;
                    }
                    _myDeviceInfo.ShortName = user.ShortName ?? "";
                    _myDeviceInfo.LongName = user.LongName ?? "";
                    Logger.Info($"Updated own DeviceInfo: HW={_myDeviceInfo.HardwareModel}, Name={_myDeviceInfo.LongName}");
                }
            }

            bool shouldFireEvent;
            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(packet.From, out var existing))
                {
                    // RF NodeInfo = User proto only: no position, no device flags
                    MergeNodeInfo_NoLock(existing, nodeInfo, hasUser: hasRealUser, deviceFlags: false);
                    nodeInfo = existing;
                }
                else
                {
                    _knownNodes[packet.From] = nodeInfo;
                }
                ApplyPendingPosition_NoLock(nodeInfo);
                shouldFireEvent = !_isInitializing;
            }

            if (hasRealUser && !_isInitializing)
                RememberIdentity(nodeInfo);

            if (_debugSerial)
            {
                Logger.Info($"HandleNodeInfoPacket: Node {nodeInfo.Id} stored, total nodes={_knownNodes.Count}, shouldFireEvent={shouldFireEvent}");
            }

            // Nur Events feuern wenn NICHT initialisierend (außerhalb des Locks!)
            if (shouldFireEvent)
            {
                NodeInfoReceived?.Invoke(this, nodeInfo);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Error handling node info packet: {ex.Message}");
        }
    }

    /// <summary>
    /// Merge an incoming NodeInfo snapshot into the EXISTING entry instead of replacing
    /// it. Replacing wiped everything the snapshot didn't carry — most visibly the
    /// position: RF NodeInfo broadcasts (User proto) never contain one, and the device's
    /// NodeDB may have evicted it, so every broadcast/reconnect silently dropped known
    /// coordinates from the node list ("positions keep disappearing" bug). Keeping the
    /// instance also preserves live-maintained fields (DirectNeighborAt/Snr, ViaMqtt…).
    /// Must be called while holding _dataLock.
    /// </summary>
    private static void MergeNodeInfo_NoLock(ModelNodeInfo target, ModelNodeInfo incoming,
        bool hasUser, bool deviceFlags)
    {
        if (hasUser)
        {
            target.ShortName = incoming.ShortName;
            target.LongName  = incoming.LongName;
            target.Name      = incoming.Name;
            if (!string.IsNullOrEmpty(incoming.Role)) target.Role = incoming.Role;
            target.IsUnmessagable = incoming.IsUnmessagable;   // part of the User, like the names
        }
        if (!string.IsNullOrEmpty(incoming.HardwareModel))
            target.HardwareModel = incoming.HardwareModel;

        // Position: only ever overwrite with a REAL new position, never back to null
        if (incoming.Latitude.HasValue && incoming.Longitude.HasValue)
        {
            target.Latitude  = incoming.Latitude;
            target.Longitude = incoming.Longitude;
            target.Altitude  = incoming.Altitude;
            if (incoming.PositionPrecisionBits is int pb) target.PositionPrecisionBits = pb;
        }

        // Battery: only a snapshot that carries metrics updates it. A User packet (no metrics) used to reset
        // the column to "-" until the next telemetry arrived.
        if (incoming.BatteryValue.HasValue)   target.BatteryValue   = incoming.BatteryValue;
        if (incoming.BatteryVoltage.HasValue) target.BatteryVoltage = incoming.BatteryVoltage;
        if (incoming.Snr  is not (null or "-")) target.Snr  = incoming.Snr;
        if (incoming.Rssi is not (null or "-")) target.Rssi = incoming.Rssi;
        if (incoming.SnrValue.HasValue) target.SnrValue = incoming.SnrValue;

        // Last seen: never travel back in time (device NodeDB timestamps can be stale)
        if (incoming.LastSeenDateTime > target.LastSeenDateTime)
        {
            target.LastSeenDateTime = incoming.LastSeenDateTime;
            target.LastSeen         = incoming.LastSeen;
        }

        target.PkiKeyKnown = incoming.PkiKeyKnown;

        // Device-NodeDB snapshots carry authoritative flags; RF User packets don't
        // set them (defaults would reset favorites / hop info).
        if (deviceFlags)
        {
            target.IsFavorite  = incoming.IsFavorite;
            target.IsIgnored   = incoming.IsIgnored;
            target.IsMuted     = incoming.IsMuted;
            if (incoming.DeviceChannel.HasValue) target.DeviceChannel = incoming.DeviceChannel;
            // A signer stays one (as in the Android app): a signed packet seen live must not be forgotten
            // because the device's row has not caught up yet.
            target.SignsPackets = target.SignsPackets || incoming.SignsPackets;
            target.KeyVerified = incoming.KeyVerified;   // the device owns this flag and drops it with the key
            target.IsViaMqtt   = incoming.IsViaMqtt;
            if (incoming.HopsToReach.HasValue)   // a snapshot without hop info must not erase a live hop count
                target.HopsToReach = incoming.HopsToReach;
            if (incoming.HeardOnCurrentLora.HasValue)
                target.HeardOnCurrentLora = incoming.HeardOnCurrentLora;
        }
    }

    /// <summary>Identity snapshot of a node for the local node_identity store.</summary>
    private static TelemetryDatabaseService.NodeIdentity IdentityOf(ModelNodeInfo n) =>
        new(n.NodeId, n.ShortName ?? string.Empty,
            !string.IsNullOrEmpty(n.LongName) ? n.LongName : n.Name,
            n.HardwareModel ?? string.Empty, n.Role ?? string.Empty);

    /// <summary>Fill names (and hardware/role where still unknown) from a stored identity.</summary>
    private static void ApplyStoredIdentity(ModelNodeInfo n, TelemetryDatabaseService.NodeIdentity st)
    {
        if (!string.IsNullOrEmpty(st.ShortName)) n.ShortName = st.ShortName;
        var longName = !string.IsNullOrEmpty(st.LongName) ? st.LongName : st.ShortName;
        if (!string.IsNullOrEmpty(longName)) { n.LongName = longName; n.Name = longName; }
        if (string.IsNullOrEmpty(n.HardwareModel) && !string.IsNullOrEmpty(st.HwModel)) n.HardwareModel = st.HwModel;
        if (string.IsNullOrEmpty(n.Role) && !string.IsNullOrEmpty(st.Role)) n.Role = st.Role;
    }

    /// <summary>Remember a node's real names/hardware/role in the session cache and in telemetry.db, so a later
    /// NodeDB row without user — or the next connection — can name it again. Placeholders are never stored.</summary>
    private void RememberIdentity(ModelNodeInfo n)
    {
        if (ModelNodeInfo.IsPlaceholderName(n.Name, n.NodeId)) return;
        var id = IdentityOf(n);
        lock (_dataLock) { _identityCache[n.NodeId] = id; }
        try { _db?.UpsertNodeIdentity(id); }
        catch (Exception ex) { Logger.Error($"Node identity store failed for !{n.NodeId:x8}: {ex.Message}"); }
    }

    // Apply a buffered position to a node that just became known. Must be called
    // while holding _dataLock. Applied before the NodeInfoReceived event fires so
    // the position rides along and the node shows on the map immediately.
    private void ApplyPendingPosition_NoLock(ModelNodeInfo node)
    {
        if (!_pendingPositions.TryGetValue(node.NodeId, out var p)) return;
        _pendingPositions.Remove(node.NodeId);
        if (DateTime.Now - p.AddedAt > PendingPositionTtl) return; // too stale

        node.Latitude    = p.Latitude;
        node.Longitude   = p.Longitude;
        node.Altitude    = p.Altitude;
        node.GroundSpeed = p.GroundSpeed;
        node.GroundTrack = p.GroundTrack;
        if (p.PrecisionBits > 0) node.PositionPrecisionBits = p.PrecisionBits;
        if (p.Rssi != 0) node.Rssi = p.Rssi.ToString();
        if (p.Snr != 0f)
        {
            node.Snr = p.Snr.ToString("F1");
            if (p.Direct) node.SnrValue = p.Snr; // colors/indicators: direct RX only
        }
        Logger.Debug($"  Applied buffered position to now-known node !{node.NodeId:x8}: lat={p.Latitude:F6}, lon={p.Longitude:F6}");
    }

    private void HandlePositionPacket(MeshPacket packet, Data data)
    {
        try
        {
            var position = Position.Parser.ParseFrom(data.Payload);

            ModelNodeInfo? nodeToFire = null;
            bool shouldFireEvent;
            bool bufferedUnknownPos = false;
            bool hasGpsFix = position.LatitudeI != 0 || position.LongitudeI != 0;

            // Decode ground_track: proto stores degrees * 100000, convert to 0–360°
            float? groundTrack = position.GroundTrack > 0 ? position.GroundTrack / 100000f : null;
            float? groundSpeed = position.GroundSpeed > 0 ? (float)position.GroundSpeed : null;

            Logger.Debug($"Position packet from !{packet.From:x8}: LatI={position.LatitudeI}, LonI={position.LongitudeI}, Alt={position.Altitude}, Speed={groundSpeed}, Track={groundTrack}");

            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(packet.From, out var nodeInfo))
                {
                    if (hasGpsFix)
                    {
                        nodeInfo.Latitude    = position.LatitudeI / 1e7;
                        nodeInfo.Longitude   = position.LongitudeI / 1e7;
                        nodeInfo.Altitude    = position.Altitude;
                        nodeInfo.GroundSpeed = groundSpeed;
                        nodeInfo.GroundTrack = groundTrack;
                        if (position.PrecisionBits > 0)
                            nodeInfo.PositionPrecisionBits = (int)position.PrecisionBits;
                        Logger.Debug($"  Position updated: lat={nodeInfo.Latitude:F6}, lon={nodeInfo.Longitude:F6}");
                    }
                    else
                    {
                        Logger.Debug($"  Position ignored (LatI=LonI=0, no GPS fix)");
                    }
                    nodeInfo.LastSeen = FormatLastSeen(PacketHeardAt(packet));
                    nodeInfo.LastSeenDateTime = PacketHeardAt(packet);
                    if (packet.RxRssi != 0) nodeInfo.Rssi = packet.RxRssi.ToString();
                    if (packet.RxSnr != 0f)
                    {
                        nodeInfo.Snr = packet.RxSnr.ToString("F1");
                        if (IsDirectRx(packet)) nodeInfo.SnrValue = packet.RxSnr;
                    }
                    nodeToFire = nodeInfo;
                    shouldFireEvent = !_isInitializing;
                }
                else
                {
                    if (hasGpsFix)
                    {
                        // Buffer the position until we learn who this node is.
                        if (_pendingPositions.Count >= MaxPendingPositions && !_pendingPositions.ContainsKey(packet.From))
                        {
                            var oldest = _pendingPositions.OrderBy(kv => kv.Value.AddedAt).First().Key;
                            _pendingPositions.Remove(oldest);
                        }
                        _pendingPositions[packet.From] = new PendingPosition
                        {
                            Latitude    = position.LatitudeI / 1e7,
                            Longitude   = position.LongitudeI / 1e7,
                            Altitude    = position.Altitude,
                            GroundSpeed = groundSpeed,
                            GroundTrack = groundTrack,
                            Rssi          = packet.RxRssi,
                            Snr           = packet.RxSnr,
                            Direct        = IsDirectRx(packet),
                            PrecisionBits = (int)position.PrecisionBits,
                            AddedAt       = DateTime.Now
                        };
                        bufferedUnknownPos = true;
                        Logger.Debug($"  Node !{packet.From:x8} unknown — position buffered until NodeInfo arrives ({_pendingPositions.Count} pending)");
                    }
                    else
                    {
                        Logger.Debug($"  Node !{packet.From:x8} unknown, position ignored (no GPS fix)");
                    }
                    shouldFireEvent = false;
                }
            }

            // Write position to DB (CSV logging stays in MainWindow via NodeInfoReceived). The track point is
            // filed under the time our node heard it, so a backlog after connecting keeps its real times.
            long heardUnix = new DateTimeOffset(PacketHeardAt(packet)).ToUnixTimeSeconds();
            if (position.PrecisionBits > 0 && (position.LatitudeI != 0 || position.LongitudeI != 0))
                _db?.UpsertPositionPrecision(packet.From, (int)position.PrecisionBits);
            if (hasGpsFix && nodeToFire != null)
            {
                _db?.InsertNodePosition(
                    nodeToFire.NodeId,
                    nodeToFire.Latitude!.Value,
                    nodeToFire.Longitude!.Value,
                    nodeToFire.Altitude,
                    groundSpeed,
                    groundTrack,
                    heardUnix);
            }
            else if (bufferedUnknownPos)
            {
                // Persist the unknown node's position too, so its track isn't lost.
                _db?.InsertNodePosition(
                    packet.From,
                    position.LatitudeI / 1e7,
                    position.LongitudeI / 1e7,
                    position.Altitude,
                    groundSpeed,
                    groundTrack,
                    heardUnix);
            }

            // Nur Events feuern wenn NICHT initialisierend (außerhalb des Locks!)
            if (shouldFireEvent && nodeToFire != null)
            {
                NodeInfoReceived?.Invoke(this, nodeToFire);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Error handling position packet: {ex.Message}");
        }
    }

    private void HandleTelemetryPacket(MeshPacket packet, Data data)
    {
        try
        {
            ModelNodeInfo? nodeToFire = null;
            bool shouldFireEvent;
            float batteryPercent = 0f, voltage = 0f;

            // Parse telemetry payload
            Telemetry? telemetry = null;
            try { telemetry = Telemetry.Parser.ParseFrom(data.Payload); }
            catch { /* ignore parse errors for unknown variants */ }

            // Every reading is filed under the time OUR NODE heard the packet (rx_time; for the readings our own
            // node hands the client, the time it took them) — not the moment the client processes it. A backlog
            // delivered after connecting used to land in the charts as one spike at the connect time.
            var heardUtc = PacketHeardAt(packet).ToUniversalTime();

            if (telemetry?.DeviceMetrics is { } dm)
            {
                batteryPercent = dm.BatteryLevel;
                voltage        = dm.Voltage;

                _db?.InsertDeviceTelemetry(
                    nodeId:          packet.From,
                    timestamp:       heardUtc,
                    batteryPercent:  dm.HasBatteryLevel ? dm.BatteryLevel : -1f,   // 0 % is a reading, absent is not
                    voltage:         dm.Voltage,
                    channelUtil:     dm.ChannelUtilization,
                    airTxUtil:       dm.AirUtilTx,
                    uptimeSeconds:   dm.UptimeSeconds);
            }

            // Sensor readings: one row per Telemetry variant in the shared sensor table (the registry in
            // EnvironmentMetricInfo owns the columns). Air quality, power, health and host metrics were
            // requested and classified but never stored — neither from the mesh nor from our own node.
            Dictionary<string, double>? sensorValues = telemetry?.VariantCase switch
            {
                Telemetry.VariantOneofCase.EnvironmentMetrics => EnvironmentMetricInfo.Extract(telemetry.EnvironmentMetrics),
                // Soil/water probes (proto 2.8) count as environment data by decision.
                Telemetry.VariantOneofCase.SoilWaterMetrics   => EnvironmentMetricInfo.ExtractSoilWater(telemetry.SoilWaterMetrics),
                Telemetry.VariantOneofCase.AirQualityMetrics  => EnvironmentMetricInfo.ExtractAirQuality(telemetry.AirQualityMetrics),
                Telemetry.VariantOneofCase.PowerMetrics       => EnvironmentMetricInfo.ExtractPower(telemetry.PowerMetrics),
                Telemetry.VariantOneofCase.HealthMetrics      => EnvironmentMetricInfo.ExtractHealth(telemetry.HealthMetrics),
                Telemetry.VariantOneofCase.HostMetrics        => EnvironmentMetricInfo.ExtractHost(telemetry.HostMetrics),
                _ => null,
            };
            if (telemetry?.EnvironmentMetrics is { } supply)
                foreach (var kv in EnvironmentMetricInfo.ExtractSensorPower(supply))
                    (sensorValues ??= new())[kv.Key] = kv.Value;
            if (sensorValues is { Count: > 0 })
                _db?.InsertEnvironmentTelemetry(packet.From, heardUtc, sensorValues);

            // LocalStats (newer firmware): noise floor, RX/TX counters, relay stats
            if (telemetry?.LocalStats is { } ls)
            {
                _db?.InsertLocalStats(packet.From, heardUtc, ls);
                // Our own radio reported: the "Funk" LED has new numbers (every 15 minutes).
                if (_myNodeId != 0 && packet.From == _myNodeId)
                    OwnLocalStatsReceived?.Invoke(this, EventArgs.Empty);
                Logger.Debug($"LocalStats from !{packet.From:x8}: noise={ls.NoiseFloor} dBm, " +
                    $"rx={ls.NumPacketsRx} (bad {ls.NumPacketsRxBad}, dupe {ls.NumRxDupe}), " +
                    $"tx={ls.NumPacketsTx} (relay {ls.NumTxRelay})");
            }

            lock (_dataLock)
            {
                if (_knownNodes.TryGetValue(packet.From, out var nodeInfo))
                {
                    nodeInfo.LastSeen = FormatLastSeen(PacketHeardAt(packet));
                    nodeInfo.LastSeenDateTime = PacketHeardAt(packet);
                    if (packet.RxRssi != 0) nodeInfo.Rssi = packet.RxRssi.ToString();
                    if (packet.RxSnr != 0f)
                    {
                        nodeInfo.Snr = packet.RxSnr.ToString("F1");
                        if (IsDirectRx(packet)) nodeInfo.SnrValue = packet.RxSnr;
                    }
                    // Live-update battery and voltage from telemetry payload. battery_level is optional: present
                    // with 0 is a real empty battery, absent means "no reading" and leaves the old value alone.
                    if (telemetry?.DeviceMetrics is { HasBatteryLevel: true } || batteryPercent > 0)
                        nodeInfo.BatteryValue = batteryPercent;
                    if (voltage > 0f)
                        nodeInfo.BatteryVoltage = voltage;

                    // Live-update environment telemetry
                    if (telemetry?.EnvironmentMetrics is { } em2)
                    {
                        // presence, not value: 0.0 °C is a temperature
                        if (em2.HasTemperature) nodeInfo.Temperature = em2.Temperature;
                        if (em2.HasRelativeHumidity) nodeInfo.RelativeHumidity = em2.RelativeHumidity;
                        if (em2.HasBarometricPressure) nodeInfo.BarometricPressure = em2.BarometricPressure;
                    }

                    nodeToFire = nodeInfo;
                    shouldFireEvent = !_isInitializing;
                }
                else
                {
                    shouldFireEvent = false;
                }
            }

            // Nur Events feuern wenn NICHT initialisierend (außerhalb des Locks!)
            if (shouldFireEvent && nodeToFire != null)
            {
                NodeInfoReceived?.Invoke(this, nodeToFire);
                if (telemetry?.DeviceMetrics is { HasBatteryLevel: true } || batteryPercent > 0 || voltage > 0)
                    DeviceTelemetryReceived?.Invoke(this, (packet.From, batteryPercent, voltage));
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Error handling telemetry packet: {ex.Message}");
        }
    }

    private void HandleChannel(Channel channel)
    {
        try
        {
            // DEBUG: Log channel name details
            if (channel.Settings != null && !string.IsNullOrEmpty(channel.Settings.Name))
            {
                var rawName = channel.Settings.Name;
                var nameBytes = System.Text.Encoding.UTF8.GetBytes(rawName);
                string hexDump = BitConverter.ToString(nameBytes).Replace("-", " ");
                Logger.Debug($"Channel auto-received: Index={channel.Index}, Role={channel.Role}");
                Logger.Debug($"  Name length={rawName.Length}, Bytes=[{hexDump}]");

                var charInfo = string.Join(" ", rawName.Select((c, i) => $"[{i}]={((int)c):X2}"));
                Logger.Debug($"  Chars={charInfo}");
            }
            else
            {
                Logger.Debug($"Channel auto-received: Index={channel.Index}, Role={channel.Role}, Name=empty");
            }

            bool shouldFireEvent;
            lock (_dataLock)
            {
                var existing = _tempChannels.FirstOrDefault(c => c.Index == channel.Index);
                if (existing != null)
                {
                    _tempChannels.Remove(existing);
                }
                _tempChannels.Add(channel);
                shouldFireEvent = !_isInitializing;
            }

            if (shouldFireEvent)
            {
                if (channel.Role == ChannelRole.Disabled)
                {
                    Logger.Debug($"  Channel {channel.Index} is DISABLED, not firing event");
                }
                else
                {
                    var channelName = channel.Settings?.Name ?? "";

                    // Fallback: Use ModemPreset name for PRIMARY channel without name
                    if (string.IsNullOrWhiteSpace(channelName) && channel.Role == ChannelRole.Primary && _currentLoRaConfig != null)
                    {
                        channelName = _currentLoRaConfig.ModemPreset.ToString().Replace("_", " ");
                        Logger.Debug($"  Using preset name for primary channel: '{channelName}'");
                    }
                    else if (string.IsNullOrWhiteSpace(channelName))
                    {
                        channelName = $"Channel {channel.Index}";
                    }

                    Logger.Debug($"  Firing ChannelInfoReceived event: Index={channel.Index}, Name='{channelName}', Role={channel.Role}");

                    var channelInfo = new ChannelInfo
                    {
                        Index             = channel.Index,
                        Name              = channelName,
                        Role              = channel.Role.ToString(),
                        Psk               = channel.Settings?.Psk != null && channel.Settings.Psk.Length > 0
                            ? Convert.ToBase64String(channel.Settings.Psk.ToByteArray()) : "",
                        Uplink            = channel.Settings?.UplinkEnabled ?? false,
                        Downlink          = channel.Settings?.DownlinkEnabled ?? false,
                        PositionPrecision = channel.Settings?.ModuleSettings?.PositionPrecision ?? 0,
                        UseAead           = channel.Settings?.UseAead ?? false
                    };
                    ChannelInfoReceived?.Invoke(this, channelInfo);
                }
            }
            else
            {
                Logger.Debug($"  Channel {channel.Index} stored during init, event will fire later");
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Channel handling failed: {ex.Message}");
        }
    }

    public async Task<uint> SendTextMessageAsync(string text, uint destinationId = 0xFFFFFFFF, uint channel = 0, uint replyId = 0)
    {
        try
        {
            // Direct message: hand our node the recipient's identity + key first (see EnsureLocalContactForDmAsync)
            await EnsureLocalContactForDmAsync(destinationId);

            uint packetId = (uint)Random.Shared.Next(1, int.MaxValue); // never 0
            var meshPacket = new MeshPacket
            {
                From = _myNodeId,
                To = destinationId,
                Channel = channel,
                Decoded = new Data
                {
                    Portnum = (PortNum)1, // TEXT_MESSAGE_APP
                    Payload = ByteString.CopyFromUtf8(text),
                    ReplyId = replyId
                },
                Id = packetId,
                // Request an ACK for every text message, matching the Meshtastic Android app, so the
                // UI can confirm delivery (or flag failure + offer resend). A DM is ACKed by the
                // recipient; a broadcast gets an implicit ACK when a neighbour rebroadcasts.
                WantAck = true,
                HopLimit = OutgoingHopLimit(),
                HopStart = 0
            };

            var toRadio = new ToRadio
            {
                Packet = meshPacket
            };

            await SendToRadioAsync(toRadio);
            RaiseLocalPacketSent(meshPacket);
            return packetId;
        }
        catch (Exception ex)
        {
            Logger.Error($"Error sending text message: {ex.Message}");
            throw;
        }
    }

    /// <summary>The copy of a sent packet that phone apps get to see (see <see cref="LocalPacketSent"/>): the
    /// original is left untouched. from = our node (the Android app files packets from its own node as sent
    /// messages), rx_time = now, pki_encrypted so a PKI DM lands in the phone's end-to-end conversation
    /// (Android maps that flag to its PKC channel slot on receive).</summary>
    public static MeshPacket LocalEcho(MeshPacket sent, uint myNodeId, bool pki, DateTime now)
    {
        var echo = sent.Clone();
        echo.From = myNodeId;
        echo.RxTime = (uint)new DateTimeOffset(now.ToUniversalTime()).ToUnixTimeSeconds();
        echo.PkiEncrypted = pki;
        return echo;
    }

    private void RaiseLocalPacketSent(MeshPacket sent)
    {
        if (LocalPacketSent is not { } handlers) return;
        bool dm = sent.To != 0 && sent.To != 0xFFFFFFFF;
        bool pki = dm && _nodeKeyService?.GetPublicKey(sent.To) != null;
        try { handlers.Invoke(this, LocalEcho(sent, _myNodeId, pki, DateTime.Now)); }
        catch (Exception ex) { Logger.Error($"LocalPacketSent handler failed: {ex.Message}"); }
    }

    private async Task EnsureSessionKeyAsync()
    {
        if (_sessionPasskey.Length > 0) return;

        // Request session key via SESSIONKEY_CONFIG (value 8)
        Logger.Debug("Requesting session key...");
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)8 };
        await SendAdminMessageAsync(adminMsg);

        // Wait for session key response
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(200);
            if (_sessionPasskey.Length > 0)
            {
                Logger.Debug("Session key received");
                return;
            }
        }
        Logger.Warn("No session key received after timeout, proceeding anyway");
    }

    public async Task SetChannelAsync(int channelIndex, string name, byte[] psk, bool secondary = true, bool uplinkEnabled = false, bool downlinkEnabled = false)
    {
        try
        {
            await EnsureSessionKeyAsync();
            // Clamp to the firmware's 11-byte limit — a longer name makes the device
            // reject the whole write (nanopb decode failure), it does not truncate itself.
            var clampedName = ChannelEdit.ClampName(name);
            if (clampedName != name)
                Logger.Warn($"Channel name '{name}' exceeds {ChannelEdit.MaxNameBytes} UTF-8 bytes, truncated to '{clampedName}'");
            var channel = new Channel
            {
                Index = channelIndex,
                Settings = new ChannelSettings
                {
                    Name = clampedName,
                    Psk = ByteString.CopyFrom(psk),
                    UplinkEnabled = uplinkEnabled,
                    DownlinkEnabled = downlinkEnabled
                },
                Role = secondary ? ChannelRole.Secondary : ChannelRole.Primary
            };
            var setChannel = new AdminMessage { SetChannel = channel };
            await SendAdminMessageAsync(setChannel);

            Logger.Info($"Channel {channelIndex} ('{clampedName}') set successfully");
        }
        catch (Exception ex)
        {
            Logger.Error($"Error setting channel: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Deletes a channel by shifting subsequent channels up and disabling the last slot.
    /// This matches the Meshtastic Python reference implementation.
    /// </summary>
    public async Task DeleteChannelAsync(int channelIndex)
    {
        try
        {
            await EnsureSessionKeyAsync();
            // Get current channels sorted by index
            List<Channel> channels;
            lock (_dataLock)
            {
                channels = _tempChannels.OrderBy(c => c.Index).ToList();
            }

            // Find the highest used index
            int maxUsedIndex = channels.Where(c => c.Role != ChannelRole.Disabled).Max(c => c.Index);

            // Shift channels: move each subsequent channel one index down
            for (int i = channelIndex; i < maxUsedIndex; i++)
            {
                var nextChannel = channels.FirstOrDefault(c => c.Index == i + 1);
                if (nextChannel != null && nextChannel.Role != ChannelRole.Disabled)
                {
                    var shifted = new Channel
                    {
                        Index = i,
                        Settings = nextChannel.Settings?.Clone() ?? new ChannelSettings(),
                        Role = nextChannel.Role
                    };
                    var msg = new AdminMessage { SetChannel = shifted };
                    await SendAdminMessageAsync(msg);
                    await Task.Delay(300);
                    Logger.Info($"  Shifted channel {i + 1} -> {i} ('{shifted.Settings.Name}')");
                }
            }

            // Disable the last slot
            var disabledChannel = new Channel
            {
                Index = maxUsedIndex,
                Settings = new ChannelSettings(),
                Role = ChannelRole.Disabled
            };
            var disableMsg = new AdminMessage { SetChannel = disabledChannel };
            await SendAdminMessageAsync(disableMsg);
            Logger.Info($"  Disabled channel slot {maxUsedIndex}");

            Logger.Info($"Channel {channelIndex} deleted successfully (shifted {maxUsedIndex - channelIndex} channels)");
        }
        catch (Exception ex)
        {
            Logger.Error($"Error deleting channel: {ex.Message}");
            throw;
        }
    }

    public async Task RefreshChannelAsync(int channelIndex)
    {
        await RequestChannelAsync(channelIndex);
    }

    public async Task RefreshAllChannelsAsync()
    {
        for (int i = 0; i < 8; i++)
        {
            await RequestChannelAsync(i);
            await Task.Delay(300);
        }
    }

    /// <summary>Send an admin message to our own node. <paramref name="wantAck"/> asks for a routing ACK/NAK
    /// (verbs PhoneAPI consumes itself — display mirroring — answer only then); <paramref name="packetId"/>
    /// lets a caller subscribe for that answer BEFORE the packet leaves, a local reply arrives within
    /// milliseconds. Returns the packet id.</summary>
    private async Task<uint> SendAdminMessageAsync(AdminMessage adminMsg, bool wantAck = false, uint packetId = 0)
    {
        // Include session passkey for write operations (required by firmware)
        if (_sessionPasskey.Length > 0)
        {
            adminMsg.SessionPasskey = ByteString.CopyFrom(_sessionPasskey);
        }

        var adminPayload = adminMsg.ToByteString();
        var meshPacket = new MeshPacket
        {
            From = _myNodeId,
            To = _myNodeId,
            Decoded = new Data
            {
                Portnum = (PortNum)6, // ADMIN_APP
                Payload = adminPayload,
                WantResponse = true
            },
            Id = packetId != 0 ? packetId : NewPacketId(),
            WantAck = wantAck,
        };

        var toRadio = new ToRadio { Packet = meshPacket };
        await SendToRadioAsync(toRadio);
        // Reading the configuration takes dozens of requests per connection: detail. A write, a commit, a
        // reboot is something the user did and stays in the normal log.
        Logger.Write(IsAdminRead(adminMsg.PayloadVariantCase) ? LogLevel.Debug : LogLevel.Info,
            $"[Admin] Sent {adminMsg.PayloadVariantCase} (local) " +
            $"pktId={meshPacket.Id:x8} passkey={(_sessionPasskey.Length > 0 ? "yes" : "NONE")} " +
            AdminPayloadForLog(adminMsg, _logSecrets));
        if (RestartDelaySeconds(adminMsg) is { } restartIn)
            LocalRestartExpected?.Invoke(this, restartIn);
        return meshPacket.Id;
    }

    /// <summary>How an admin message appears in the log. Configuration writes carry the Wi-Fi password, the
    /// MQTT password, channel keys and the node's private key, and logs get attached to bug reports. So the
    /// bytes of such a message are only logged when the user asked for it (debug setting "write keys and
    /// passwords to the log", <see cref="SetLogSecrets"/>); otherwise the log names the verb and the size.</summary>
    public static string AdminPayloadForLog(AdminMessage message, bool includeSecrets)
    {
        int length = message.CalculateSize();
        return !includeSecrets && AdminVerbCarriesSecrets(message.PayloadVariantCase)
            ? $"payload[{length}]=<not logged: may hold keys or passwords>"
            : $"payload[{length}]={Convert.ToHexString(message.ToByteArray()).ToLowerInvariant()}";
    }

    /// <summary>The firmware restarts this long after a settings commit, a NodeDB reset or a factory reset
    /// (DEFAULT_REBOOT_SECONDS in configuration.h).</summary>
    public const int FirmwareRebootSeconds = 7;

    /// <summary>We just told our own node to do something it follows with a restart. Argument: seconds until
    /// it goes down. A network connection does not notice the restart by itself (the socket stays half open),
    /// so the window drops and re-establishes the link when the time has come.</summary>
    public event EventHandler<int>? LocalRestartExpected;

    /// <summary>Seconds until our own node restarts after this admin message, or null when the message does
    /// not restart it. A negative reboot delay cancels a pending reboot.</summary>
    public static int? RestartDelaySeconds(AdminMessage message) => message.PayloadVariantCase switch
    {
        AdminMessage.PayloadVariantOneofCase.CommitEditSettings when message.CommitEditSettings => FirmwareRebootSeconds,
        AdminMessage.PayloadVariantOneofCase.RebootSeconds when message.RebootSeconds >= 0 => message.RebootSeconds,
        AdminMessage.PayloadVariantOneofCase.RebootOtaSeconds when message.RebootOtaSeconds >= 0 => message.RebootOtaSeconds,
        AdminMessage.PayloadVariantOneofCase.NodedbReset or
        AdminMessage.PayloadVariantOneofCase.FactoryResetDevice or
        AdminMessage.PayloadVariantOneofCase.FactoryResetConfig => FirmwareRebootSeconds,
        _ => null,
    };

    /// <summary>Admin verbs that only ask the device for something ("Get…Request").</summary>
    public static bool IsAdminRead(AdminMessage.PayloadVariantOneofCase verb)
    {
        string name = verb.ToString();
        return name.StartsWith("Get", StringComparison.Ordinal) && name.EndsWith("Request", StringComparison.Ordinal);
    }

    /// <summary>Admin verbs whose payload can hold a password, a channel key, a private key or the security
    /// number of a key verification.</summary>
    public static bool AdminVerbCarriesSecrets(AdminMessage.PayloadVariantOneofCase verb) => verb is
        AdminMessage.PayloadVariantOneofCase.SetConfig or
        AdminMessage.PayloadVariantOneofCase.SetModuleConfig or
        AdminMessage.PayloadVariantOneofCase.SetChannel or
        AdminMessage.PayloadVariantOneofCase.KeyVerification or
        // the device's answers hold the same values
        AdminMessage.PayloadVariantOneofCase.GetConfigResponse or
        AdminMessage.PayloadVariantOneofCase.GetModuleConfigResponse or
        AdminMessage.PayloadVariantOneofCase.GetChannelResponse;

    /// <summary>Data.bitfield bit 2 (is_automation): self-reported by the sending client, so advisory only.</summary>
    public const uint DataBitfieldAutomation = 1u << 2;

    /// <summary>A fresh non-zero packet id (0 means "no id" to the firmware: no ACK/NAK is ever sent for it).</summary>
    private static uint NewPacketId() => (uint)Random.Shared.Next(1, int.MaxValue);

    // ── Requests we sent ourselves, so a NAK for one can be shown instead of a silent wait ──
    private readonly Dictionary<uint, (uint Dest, string Kind, DateTime At)> _trackedRequests = new();
    private static readonly TimeSpan TrackedRequestLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Raised when the node or the mesh refused one of our own requests: with a routing NAK, or
    /// when the node did not take the packet at all (queueStatus, see HandleQueueStatus).
    /// Kind is "Traceroute", the <see cref="InfoRequestType"/> name, "Reaction", "Waypoint" or
    /// "StoreForwardHistory".</summary>
    public event EventHandler<(uint DestId, string Kind, Routing.Types.Error Error)>? RequestRefused;

    private void TrackRequest(uint packetId, uint dest, string kind)
    {
        lock (_trackedRequests)
        {
            var now = DateTime.UtcNow;
            foreach (var old in _trackedRequests.Where(kv => now - kv.Value.At > TrackedRequestLifetime).Select(kv => kv.Key).ToList())
                _trackedRequests.Remove(old);
            _trackedRequests[packetId] = (dest, kind, now);
        }
    }

    private (uint Dest, string Kind)? TakeTrackedRequest(uint packetId)
    {
        lock (_trackedRequests)
        {
            if (!_trackedRequests.Remove(packetId, out var r)) return null;
            return (r.Dest, r.Kind);
        }
    }

    /// <summary>Local admin message whose routing ACK/NAK we wait for; subscribes before sending.</summary>
    private async Task<MeshhessenClient.Models.AckOutcome> SendLocalAdminConfirmedAsync(AdminMessage adminMsg, TimeSpan timeout)
    {
        uint id = NewPacketId();
        var wait = WaitForAckOutcomeAsync(id, timeout);
        await SendAdminMessageAsync(adminMsg, wantAck: true, packetId: id);
        return await wait;
    }

    private async Task SendToRadioAsync(ToRadio toRadio)
    {
        byte[] protoData = toRadio.ToByteArray();

        // BLE sends raw protobufs, Serial needs framing
        byte[] dataToSend;
        if (_connectionService.Type == ConnectionType.Bluetooth)
        {
            // BLE: Send raw protobuf directly
            dataToSend = protoData;
            if (_debugSerial)
            {
                Logger.Info($"[BLE TX] ToRadio {dataToSend.Length} bytes (raw protobuf):\n    {ToHexString(dataToSend)}");
            }
        }
        else
        {
            // Serial/TCP: Add framing
            byte[] frame = new byte[4 + protoData.Length];
            frame[0] = PACKET_START_BYTE_1;
            frame[1] = PACKET_START_BYTE_2;
            frame[2] = (byte)(protoData.Length >> 8);
            frame[3] = (byte)(protoData.Length & 0xFF);
            Array.Copy(protoData, 0, frame, 4, protoData.Length);
            dataToSend = frame;

            if (_debugSerial)
            {
                Logger.Info($"[SERIAL TX] ToRadio {frame.Length} bytes (payload {protoData.Length}):\n    {ToHexString(frame)}");
            }
        }

        await _connectionService.WriteAsync(dataToSend);
    }

    /// <summary>Firmware <c>SPECIAL_NONCE_ONLY_CONFIG</c> (PhoneAPI.h, since 2.6.8): my_info, own NodeInfo,
    /// metadata, config, module config, channels and config_complete — but no other nodes.</summary>
    public const uint WantConfigOnlyNonce = 69420;

    private async Task RequestConfigAsync(uint? nonce = null)
    {
        var configId = nonce ?? (uint)Random.Shared.Next();
        NoteWantConfigSent(configId);   // config_complete has to echo it (IsCurrentConfigComplete)
        Logger.Info(nonce == WantConfigOnlyNonce
            ? $"Sending WantConfigId request (ID={configId}, config only — node list kept)..."
            : $"Sending WantConfigId request (ID={configId})...");

        var toRadio = new ToRadio
        {
            WantConfigId = configId
        };

        await SendToRadioAsync(toRadio);
        Logger.Debug("WantConfigId sent successfully");
    }

    /// <summary>Polls for config_complete every 100 ms, up to <paramref name="ticks"/> times. False on timeout
    /// or when a disconnect started meanwhile (callers check <c>_isDisconnecting</c>).</summary>
    private async Task<bool> WaitForConfigCompleteAsync(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            if (_isDisconnecting)
            {
                Logger.Info("Config wait aborted — disconnecting");
                return false;
            }
            // The device restarted and was asked again (HandleRebooted): the wait starts over.
            if (TakeConfigWaitRestart()) i = 0;

            bool isComplete;
            lock (_dataLock) { isComplete = _configComplete; }
            if (isComplete)
            {
                Logger.Debug($"Config_complete received after {i * 100}ms");
                return true;
            }
            await Task.Delay(100);
        }
        return false;
    }

    private async Task RequestChannelAsync(int channelIndex)
    {
        var adminMsg = new AdminMessage
        {
            GetChannelRequest = (uint)(channelIndex + 1) // Protocol uses 1-based indexing
        };

        var meshPacket = new MeshPacket
        {
            From = _myNodeId,
            To = _myNodeId, // Send to self for local requests
            Decoded = new Data
            {
                Portnum = (PortNum)6, // ADMIN_APP
                Payload = adminMsg.ToByteString(),
                WantResponse = true
            },
            Id = (uint)Random.Shared.Next()
        };

        var toRadio = new ToRadio
        {
            Packet = meshPacket
        };

        Logger.Debug($"  Requesting channel {channelIndex}...");
        await SendToRadioAsync(toRadio);
    }

    // ========== Config Request Methods ==========

    public async Task RequestOwnerAsync()
    {
        var adminMsg = new AdminMessage { GetOwnerRequest = true };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestDeviceConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = 0 }; // DEVICE = 0
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestPositionConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)1 }; // POSITION = 1
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestLoRaConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)5 }; // LORA = 5
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestMqttConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = 0 }; // MQTT = 0
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestTelemetryConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)5 }; // TELEMETRY = 5
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestBluetoothConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)6 }; // BLUETOOTH = 6
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestPowerConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)2 }; // POWER = 2
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestNetworkConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)3 }; // NETWORK = 3
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestDisplayConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)4 }; // DISPLAY = 4
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestSerialConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)1 }; // SERIAL = 1
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestExternalNotificationConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)2 }; // EXT_NOTIF = 2
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestStoreForwardConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)3 }; // STORE_FORWARD = 3
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestRangeTestConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)4 }; // RANGE_TEST = 4
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestStatusMessageConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)13 }; // STATUSMESSAGE = 13
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestMeshBeaconConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)16 }; // MESHBEACON = 16 (FW 2.8)
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestAudioConfigAsync() =>
        await SendAdminMessageAsync(new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)7 });  // AUDIO

    public async Task RequestRemoteHardwareConfigAsync() =>
        await SendAdminMessageAsync(new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)8 });  // REMOTEHARDWARE

    public async Task RequestAmbientLightingConfigAsync() =>
        await SendAdminMessageAsync(new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)10 }); // AMBIENTLIGHTING

    public async Task RequestDetectionSensorConfigAsync() =>
        await SendAdminMessageAsync(new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)11 }); // DETECTIONSENSOR

    public async Task RequestPaxcounterConfigAsync() =>
        await SendAdminMessageAsync(new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)12 }); // PAXCOUNTER

    public async Task RequestTakConfigAsync() =>
        await SendAdminMessageAsync(new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)15 }); // TAK (FW 2.8)

    public async Task SetAudioConfigAsync(AudioConfig config)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = new ModuleConfig { Audio = config } });
    }

    public async Task SetRemoteHardwareConfigAsync(RemoteHardwareConfig config)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = new ModuleConfig { RemoteHardware = config } });
    }

    public async Task SetAmbientLightingConfigAsync(AmbientLightingConfig config)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = new ModuleConfig { AmbientLighting = config } });
    }

    public async Task SetDetectionSensorConfigAsync(DetectionSensorConfig config)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = new ModuleConfig { DetectionSensor = config } });
    }

    public async Task SetPaxcounterConfigAsync(PaxcounterConfig config)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = new ModuleConfig { Paxcounter = config } });
    }

    public async Task SetTakConfigAsync(TAKConfig config)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = new ModuleConfig { Tak = config } });
    }

    /// <summary>Set the Mesh-Beacon module config (FW 2.8). Like statusmessage, the
    /// firmware applies it WITHOUT a reboot (explicit never-reboot list).</summary>
    public async Task SetMeshBeaconConfigAsync(MeshBeaconConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { MeshBeacon = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    /// <summary>Set the own free-text status. The firmware applies this WITHOUT a reboot
    /// (statusmessage is on its explicit never-reboot list) and broadcasts the new status.</summary>
    public async Task SetStatusMessageConfigAsync(StatusMessageConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { Statusmessage = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestCannedMessageConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)6 }; // CANNED_MSG = 6
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestNeighborInfoConfigAsync()
    {
        var adminMsg = new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)9 }; // NEIGHBOR_INFO = 9
        await SendAdminMessageAsync(adminMsg);
    }

    // ========== Config Set Methods ==========

    public async Task SetOwnerAsync(User user)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetOwner = user };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetDeviceConfigAsync(DeviceConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Device = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetPositionConfigAsync(PositionConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Position = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetFixedPositionAsync(double latDeg, double lonDeg, int altitudeM)
    {
        await EnsureSessionKeyAsync();
        var position = new Position
        {
            LatitudeI  = (int)(latDeg  * 1e7),
            LongitudeI = (int)(lonDeg  * 1e7),
            Altitude   = altitudeM,
            Time       = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        var adminMsg = new AdminMessage { SetFixedPosition = position };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetLoRaConfigAsync(LoRaConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Lora = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetMqttConfigAsync(MQTTConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { Mqtt = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetTelemetryConfigAsync(TelemetryConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { Telemetry = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetBluetoothConfigAsync(BluetoothConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Bluetooth = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetPowerConfigAsync(PowerConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Power = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetNetworkConfigAsync(NetworkConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Network = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetDisplayConfigAsync(DisplayConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Display = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestSecurityConfigAsync()
    {
        var adminMsg = new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)(uint)AdminMessage.Types.ConfigType.SecurityConfig };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetSecurityConfigAsync(SecurityConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetConfig = new Config { Security = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RequestChannelConfigAsync(int channelIndex)
    {
        await RequestChannelAsync(channelIndex);
    }

    public async Task UpdateChannelUplinkDownlinkAsync(Channel channel)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetChannel = channel };
        await SendAdminMessageAsync(adminMsg);

        // Keep the raw-channel cache coherent with what was just written
        lock (_dataLock)
        {
            var existing = _tempChannels.FirstOrDefault(c => c.Index == channel.Index);
            if (existing != null) _tempChannels.Remove(existing);
            _tempChannels.Add(channel.Clone());
        }
    }

    /// <summary>Firmware version string of the connected device (e.g. "2.7.15.abcdef"),
    /// or null before the device metadata arrived. Used for capability gating.</summary>
    public string? GetFirmwareVersion()
    {
        lock (_dataLock) { return _myDeviceInfo?.FirmwareVersion; }
    }

    // ── Link keepalive / liveness ─────────────────────────────────────────────
    // The firmware drops its client API after 15 min without a ToRadio from us (serial + TCP) and then
    // delivers nothing more while the port still looks open — observed as "no packets after ~2 h" when
    // the user stopped interacting. A 5-minute heartbeat keeps the API open; the watchdog turns the
    // firmware's queueStatus replies into a liveness probe and raises LinkStale when they stop.

    private readonly LinkWatchdog _linkWatchdog = new();
    private System.Threading.Timer? _heartbeatTimer;

    /// <summary>Raised (once per silence) when the device stopped talking although the transport is still
    /// connected. The main window reacts by re-establishing the connection.</summary>
    public event EventHandler<string>? LinkStale;

    public DateTime? LastFrameUtc => _linkWatchdog.LastFrameUtc;

    private void StartHeartbeat()
    {
        StopHeartbeat();
        _linkWatchdog.Reset();
        _linkWatchdog.OnFrameReceived(DateTime.UtcNow, false); // init traffic just arrived
        _heartbeatTimer = new System.Threading.Timer(async _ => await HeartbeatTickAsync(), null,
            LinkWatchdog.HeartbeatInterval, LinkWatchdog.HeartbeatInterval);
        Logger.Info($"[Heartbeat] started (every {LinkWatchdog.HeartbeatInterval.TotalMinutes:0} min)");
    }

    private void StopHeartbeat()
    {
        var t = System.Threading.Interlocked.Exchange(ref _heartbeatTimer, null);
        t?.Dispose();
    }

    private async Task HeartbeatTickAsync()
    {
        if (_isDisconnecting || !_connectionService.IsConnected) return;
        var now = DateTime.UtcNow;
        if (_linkWatchdog.CheckStale(now))
        {
            var why = _linkWatchdog.Describe(now);
            Logger.Warn($"[Heartbeat] Link stale: {why}");
            LinkStale?.Invoke(this, why);
            return;
        }
        try
        {
            await SendHeartbeatAsync();
        }
        catch (Exception ex)
        {
            Logger.Error($"[Heartbeat] send failed: {ex.Message}");
        }
    }

    /// <summary>Plain keepalive (nonce 0). Nonce 1 would make the firmware broadcast a NodeInfo on the mesh — never use it here.</summary>
    public async Task SendHeartbeatAsync()
    {
        await SendToRadioAsync(new ToRadio { Heartbeat = new Heartbeat() });
        _linkWatchdog.OnHeartbeatSent(DateTime.UtcNow);
        if (_debugDevice) Logger.Info($"[Heartbeat] sent ({_linkWatchdog.Describe(DateTime.UtcNow)})");
    }

    private Meshtastic.Protobufs.DisplayInfo? _myDisplayInfo;
    private DeviceMetadata? _myMetadata;
    private HardwareModel _myHwModel = HardwareModel.Unset;
    private string _myPioEnv = "";

    /// <summary>Display panel of the connected device (FW 2.8 metadata), or null when the
    /// device has none / reports none. Gates the display-mirror button.</summary>
    public Meshtastic.Protobufs.DisplayInfo? GetDisplayInfo()
    {
        lock (_dataLock) { return _myDisplayInfo; }
    }

    /// <summary>Stores the device metadata (from the handshake or the admin response) and updates the
    /// derived DeviceInfo. The DeviceMetadata of the handshake has no node id, so DeviceInfo is created
    /// here if my_info has not been seen yet (it is completed by my_info later).</summary>
    private void ApplyDeviceMetadata(DeviceMetadata meta, bool fireEvent)
    {
        Logger.Info($"DeviceMetadata: FW={meta.FirmwareVersion}, HW={meta.HwModel}, wifi={meta.HasWifi}, bt={meta.HasBluetooth}" +
            (meta.Display != null ? $", Display={meta.Display.Width}x{meta.Display.Height} {meta.Display.Format}" : "") +
            (meta.BootloaderVersion != 0 ? $", bootloader=0x{meta.BootloaderVersion:X6}" : "") +
            (string.IsNullOrEmpty(meta.BleAddress) ? "" : $", ble={meta.BleAddress}"));
        DeviceInfo? info;
        lock (_dataLock)
        {
            _myDisplayInfo = meta.Display; // null = no display / pre-2.8 firmware
            _myMetadata = meta;
            if (meta.HwModel != HardwareModel.Unset)
                _myHwModel = meta.HwModel;
            _myDeviceInfo ??= new DeviceInfo { NodeId = _myNodeId };
            if (!string.IsNullOrEmpty(meta.FirmwareVersion))
                _myDeviceInfo.FirmwareVersion = meta.FirmwareVersion;
            if (meta.HwModel != HardwareModel.Unset)
                _myDeviceInfo.HardwareModel = meta.HwModel.ToString();
            info = _myDeviceInfo;
        }
        if (fireEvent)
            DeviceInfoReceived?.Invoke(this, info);
    }

    // ── Firmware update support ──────────────────────────────────────────────

    /// <summary>Full device metadata (hw model, firmware, radio capabilities), or null before it arrived.</summary>
    public DeviceMetadata? GetDeviceMetadata()
    {
        lock (_dataLock) { return _myMetadata; }
    }

    /// <summary>Hardware model of the connected device (from metadata, else from our own NodeInfo).</summary>
    public HardwareModel GetMyHardwareModel()
    {
        lock (_dataLock) { return _myHwModel; }
    }

    /// <summary>PlatformIO environment the firmware was built for (MyNodeInfo.pio_env, FW ≥ 2.5), or "".</summary>
    public string GetMyPioEnv()
    {
        lock (_dataLock) { return _myPioEnv; }
    }

    /// <summary>ESP32 only: ask the firmware to reboot into the OTA loader. mode 1 = BLE, 2 = WiFi.
    /// The loader later refuses any image whose SHA-256 differs from <paramref name="sha256"/>.
    /// The firmware answers with a ClientNotification ("Rebooting to … OTA" or a reason it cannot).</summary>
    public async Task SendOtaRequestAsync(int mode, byte[] sha256)
    {
        if (sha256.Length != 32) throw new ArgumentException("SHA-256 must be 32 bytes", nameof(sha256));
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage
        {
            OtaRequest = new AdminMessage.Types.OTAEvent
            {
                RebootOtaMode = (OTAMode)mode,
                OtaHash = ByteString.CopyFrom(sha256)
            }
        };
        await SendAdminMessageAsync(adminMsg);
        Logger.Info($"[OTA] ota_request sent (mode={(OTAMode)mode}, hash={Convert.ToHexString(sha256).ToLowerInvariant()})");
    }

    /// <summary>nRF52/RP2040: reboot into the USB (UF2 mass-storage / serial) bootloader. Not for BLE DFU —
    /// that is triggered through the device's DFU GATT service.</summary>
    public async Task EnterDfuModeAsync()
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { EnterDfuModeRequest = true });
        Logger.Info("[DFU] enter_dfu_mode_request sent");
    }

    /// <summary>Config section as received during the initial handshake (or null). Decoded from the
    /// Virtual-Node snapshot frames, so it reflects the device state at connect time plus any re-sent configs.</summary>
    public Config? GetSnapshotConfig(Config.PayloadVariantOneofCase section)
    {
        byte[]? frame;
        lock (_snapLock) { _snapConfigs.TryGetValue((int)section, out frame); }
        return frame == null ? null : DecodeSnapshotFrame(frame)?.Config;
    }

    /// <summary>JSON dump of everything the device told us at connect time (configs, module configs,
    /// channels incl. PSKs, owner, own position) — a restore point before a firmware update, and what a
    /// replacement device is set up from. It holds the node's private key: treat the file as sensitive.
    /// <paramref name="ringtone"/> and <paramref name="cannedMessages"/> are not part of the handshake;
    /// <see cref="BuildConfigBackupJsonAsync"/> asks the node for them.</summary>
    public string BuildConfigBackupJson(string? ringtone = null, string? cannedMessages = null)
    {
        var formatter = new JsonFormatter(JsonFormatter.Settings.Default.WithFormatDefaultValues(true));
        var configs = new List<string>();
        var modules = new List<string>();
        var channels = new List<string>();
        string? myInfo = null, metadata = null, owner = null, position = null;
        lock (_snapLock)
        {
            foreach (var f in _snapConfigs.Values)
                if (DecodeSnapshotFrame(f)?.Config is { } c) configs.Add(formatter.Format(c));
            foreach (var f in _snapModuleConfigs.Values)
                if (DecodeSnapshotFrame(f)?.ModuleConfig is { } m) modules.Add(formatter.Format(m));
            foreach (var kv in _snapChannels.OrderBy(k => k.Key))
                if (DecodeSnapshotFrame(kv.Value)?.Channel is { } ch) channels.Add(formatter.Format(ch));
            if (_snapMyInfo != null && DecodeSnapshotFrame(_snapMyInfo)?.MyInfo is { } mi) myInfo = formatter.Format(mi);
            if (_snapMetadata != null && DecodeSnapshotFrame(_snapMetadata)?.Metadata is { } md) metadata = formatter.Format(md);
            var ownNode = _snapNodes.TryGetValue(_myNodeId, out var ownFrame) ? DecodeSnapshotFrame(ownFrame)?.NodeInfo : null;
            if (ownNode?.User is { } user)
                owner = formatter.Format(user);
            // The coordinates of a fixed position live in the node database, not in the position config:
            // without them a restored node knows that its position is fixed, but not where.
            if (ownNode?.Position is { } pos && (pos.LatitudeI != 0 || pos.LongitudeI != 0))
                position = formatter.Format(new Position { LatitudeI = pos.LatitudeI, LongitudeI = pos.LongitudeI, Altitude = pos.Altitude });
        }
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append($"  \"exportedAt\": \"{DateTime.UtcNow:O}\",\n");
        sb.Append($"  \"nodeId\": \"!{_myNodeId:x8}\",\n");
        sb.Append($"  \"firmwareVersion\": \"{GetFirmwareVersion() ?? ""}\",\n");
        sb.Append($"  \"myInfo\": {myInfo ?? "null"},\n");
        sb.Append($"  \"metadata\": {metadata ?? "null"},\n");
        sb.Append($"  \"owner\": {owner ?? "null"},\n");
        sb.Append($"  \"position\": {position ?? "null"},\n");
        sb.Append($"  \"ringtone\": {(ringtone == null ? "null" : System.Text.Json.JsonSerializer.Serialize(ringtone))},\n");
        sb.Append($"  \"cannedMessages\": {(cannedMessages == null ? "null" : System.Text.Json.JsonSerializer.Serialize(cannedMessages))},\n");
        sb.Append("  \"config\": [\n    ").Append(string.Join(",\n    ", configs)).Append("\n  ],\n");
        sb.Append("  \"moduleConfig\": [\n    ").Append(string.Join(",\n    ", modules)).Append("\n  ],\n");
        sb.Append("  \"channels\": [\n    ").Append(string.Join(",\n    ", channels)).Append("\n  ]\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    /// <summary>
    /// Writes a parsed backup back to the connected device inside one begin/commit edit transaction so
    /// the node reboots at most once. Order: owner → configs → module configs → channels → ringtone and
    /// canned messages → fixed position → security → commit.
    /// <para>The security section (private key, admin keys) is only written when
    /// <paramref name="includeSecurity"/>. On another device that is a full restore: the device takes over
    /// the identity of the node the backup came from, and since firmware 2.8.3 its node number too, because
    /// the number is derived from the key. Security goes last and with its matching public key, so the
    /// identity moves at the reboot after the commit and not in the middle of the transaction: every admin
    /// message after such a move would be addressed to a number the device no longer answers to.</para>
    /// <para><paramref name="includeFixedPosition"/> = false leaves the coordinates out. The caller does that
    /// when the number is about to move: the firmware drops its own node entry, and the position with it,
    /// when it takes the new identity, so the position has to be written after the reboot.</para>
    /// </summary>
    public async Task RestoreConfigBackupAsync(ConfigBackup backup, bool includeSecurity, IProgress<string>? progress = null,
        bool includeFixedPosition = true)
    {
        await EnsureSessionKeyAsync();
        var security = includeSecurity ? backup.Security : null;
        bool fixedPosition = includeFixedPosition && backup.WantsFixedPosition;
        int total = backup.Configs.Count(c => c.PayloadVariantCase is not (Config.PayloadVariantOneofCase.Sessionkey or Config.PayloadVariantOneofCase.Security))
                    + backup.ModuleConfigs.Count + backup.Channels.Count + (backup.Owner != null ? 1 : 0)
                    + (backup.Ringtone != null ? 1 : 0) + (backup.CannedMessages != null ? 1 : 0)
                    + (fixedPosition ? 1 : 0) + (security != null ? 1 : 0);
        int done = 0;
        void Step(string what) => progress?.Report($"{++done}/{total} {what}");

        await SendAdminMessageAsync(new AdminMessage { BeginEditSettings = true });
        await Task.Delay(200);

        if (backup.Owner != null)
        {
            Step("owner");
            await SendAdminMessageAsync(new AdminMessage { SetOwner = backup.Owner.Clone() });
            await Task.Delay(300);
        }
        foreach (var cfg in backup.Configs)
        {
            if (cfg.PayloadVariantCase == Config.PayloadVariantOneofCase.Sessionkey) continue; // device-local
            if (cfg.PayloadVariantCase == Config.PayloadVariantOneofCase.Security) continue;   // last, see below
            Step(cfg.PayloadVariantCase.ToString());
            await SendAdminMessageAsync(new AdminMessage { SetConfig = cfg.Clone() });
            await Task.Delay(300);
        }
        foreach (var mod in backup.ModuleConfigs)
        {
            Step(mod.PayloadVariantCase.ToString());
            await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = mod.Clone() });
            await Task.Delay(300);
        }
        foreach (var ch in backup.Channels.OrderBy(c => c.Index))
        {
            Step($"channel {ch.Index}");
            var copy = ch.Clone();
            if (copy.Settings != null) copy.Settings.Name = ChannelEdit.ClampName(copy.Settings.Name);
            await SendAdminMessageAsync(new AdminMessage { SetChannel = copy });
            await Task.Delay(300);
        }
        if (backup.Ringtone != null)
        {
            Step("ringtone");
            await SendAdminMessageAsync(new AdminMessage { SetRingtoneMessage = backup.Ringtone });
            await Task.Delay(300);
        }
        if (backup.CannedMessages != null)
        {
            Step("canned messages");
            await SendAdminMessageAsync(new AdminMessage { SetCannedMessageModuleMessages = backup.CannedMessages });
            await Task.Delay(300);
        }
        if (fixedPosition)
        {
            Step("fixed position");
            var at = backup.Position!;
            await SendAdminMessageAsync(new AdminMessage
            {
                SetFixedPosition = new Position
                {
                    LatitudeI = at.LatitudeI, LongitudeI = at.LongitudeI, Altitude = at.Altitude,
                    Time = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                }
            });
            await Task.Delay(300);
        }
        if (security != null)
        {
            Step("Security");
            var sec = security.Clone();
            // Private and public key always travel as a pair that fits. Firmware 2.8 keeps a public key it
            // is handed; older firmware derives it itself and comes to the same value.
            if (KeyText.PublicKeyFor(backup.PrivateKey) is { } pub)
                sec.PublicKey = ByteString.CopyFrom(pub);
            await SendAdminMessageAsync(new AdminMessage { SetConfig = new Config { Security = sec } });
            await Task.Delay(300);
        }
        else if (backup.HasSecurity)
        {
            Logger.Info("[Restore] Security config skipped (keys stay on the device)");
        }

        await SendAdminMessageAsync(new AdminMessage { CommitEditSettings = true });
        Logger.Info($"[Restore] {done} sections written from backup of !{backup.NodeIdHex} ({backup.FirmwareVersion}), " +
                    $"security {(security != null ? "included" : "left out")}; device commits (may reboot)");
    }

    private static FromRadio? DecodeSnapshotFrame(byte[] frame)
    {
        try
        {
            if (frame.Length < 4) return null;
            return FromRadio.Parser.ParseFrom(frame, 4, frame.Length - 4);
        }
        catch (Exception ex)
        {
            Logger.Warn($"[FW] Snapshot frame decode failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Start/stop continuous display mirroring (FW 2.8, local connection only).
    /// Unlike most admin bool verbs, false is meaningful here — the oneof is always sent.</summary>
    /// <remarks>Sent with want_ack: PhoneAPI consumes the verb itself (FW 2.8.3) and answers with a routing
    /// ACK or a NAK — BAD_REQUEST before the handshake finished, NOT_AUTHORIZED on a locked device,
    /// NO_RESPONSE when every mirror slot is taken. A locked build drops an unauthorized request silently and
    /// older firmware never answers: both come back as a timeout (<see cref="MeshhessenClient.Models.AckOutcome.TimedOut"/>).</remarks>
    public async Task<MeshhessenClient.Models.AckOutcome> SetDisplayMirrorAsync(bool enabled, TimeSpan? ackTimeout = null)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetDisplayMirror = enabled };
        var outcome = await SendLocalAdminConfirmedAsync(adminMsg, ackTimeout ?? TimeSpan.FromSeconds(4));
        Logger.Info($"[DisplayMirror] set_display_mirror({enabled}) → {outcome}");
        return outcome;
    }

    /// <summary>Request a single framebuffer frame (no AdminMessage response — the frame
    /// arrives as FromRadio.display_frame chunks; ACK/NAK as for <see cref="SetDisplayMirrorAsync"/>).</summary>
    public async Task<MeshhessenClient.Models.AckOutcome> RequestDisplayFrameAsync(TimeSpan? ackTimeout = null)
    {
        var adminMsg = new AdminMessage { GetDisplayFrameRequest = true };
        return await SendLocalAdminConfirmedAsync(adminMsg, ackTimeout ?? TimeSpan.FromSeconds(4));
    }

    // Firmware input_broker_event codes (src/input/InputBroker.h) used for remote control of the device UI.
    public const uint InputSelect = 10, InputSelectLong = 11, InputUp = 17, InputDown = 18, InputLeft = 19,
                      InputRight = 20, InputBack = 27, InputUserPress = 28, InputAnyKey = 0xFF;

    /// <summary>Builds AdminMessage.send_input_event: a navigation code, a typed character
    /// (<see cref="InputAnyKey"/> + <paramref name="kbChar"/>) or a touch (<see cref="InputUserPress"/> /
    /// <see cref="InputSelect"/> with panel coordinates).</summary>
    public static AdminMessage BuildInputEvent(uint eventCode, uint kbChar = 0, uint touchX = 0, uint touchY = 0) =>
        new()
        {
            SendInputEvent = new AdminMessage.Types.InputEvent
            {
                EventCode = eventCode, KbChar = kbChar, TouchX = touchX, TouchY = touchY,
            }
        };

    /// <summary>Remote input for the connected device's own UI (keys, typed text, taps). BaseUI feeds it to its
    /// InputBroker, the colour UI (MUI) to its virtual LVGL devices; the device wakes up for it.</summary>
    public async Task SendInputEventAsync(uint eventCode, uint kbChar = 0, uint touchX = 0, uint touchY = 0)
    {
        await SendAdminMessageAsync(BuildInputEvent(eventCode, kbChar, touchX, touchY));
    }

    /// <summary>Raw channel proto as last reported by the device (deep clone), or null if
    /// unknown. set_channel replaces the whole channel on the device, so partial edits must
    /// start from this proto to preserve the fields they do not touch (name, PSK, id — #69).</summary>
    public Channel? GetRawChannel(int index)
    {
        lock (_dataLock)
        {
            return _tempChannels.FirstOrDefault(c => c.Index == index)?.Clone();
        }
    }

    public async Task SetSerialConfigAsync(SerialConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { Serial = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetExternalNotificationConfigAsync(ExternalNotificationConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { ExternalNotification = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetStoreForwardConfigAsync(StoreForwardConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { StoreForward = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetRangeTestConfigAsync(RangeTestConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { RangeTest = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetCannedMessageConfigAsync(CannedMessageConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { CannedMessage = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task SetNeighborInfoConfigAsync(NeighborInfoConfig config)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetModuleConfig = new ModuleConfig { NeighborInfo = config } };
        await SendAdminMessageAsync(adminMsg);
    }

    /// <summary>
    /// Sends an MqttClientProxyMessage to the radio (broker→device direction).
    /// Called by MqttProxyService when a message arrives from the MQTT broker.
    /// </summary>
    public async Task SendMqttProxyMessageAsync(MqttClientProxyMessage msg)
    {
        var toRadio = new ToRadio { MqttClientProxyMessage = msg };
        await SendToRadioAsync(toRadio);
    }

    public async Task BeginEditSettingsAsync()
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { BeginEditSettings = true };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task CommitEditSettingsAsync()
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { CommitEditSettings = true };
        await SendAdminMessageAsync(adminMsg);
    }

    public async Task RebootAsync(int delaySecs = 3)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { RebootSeconds = delaySecs };
        await SendAdminMessageAsync(adminMsg);
    }

    /// <summary>
    /// Tells the device to reset its node database and reboot.
    /// <paramref name="keepFavorites"/> maps directly to the <c>nodedb_reset</c> bool
    /// (firmware: <c>resetNodes(keepFavorites)</c>) — true keeps favorited nodes, false wipes them.
    /// Note: CLIENT_BASE / ROUTER / ROUTER_LATE roles always keep favorites regardless.
    /// </summary>
    public async Task ResetNodeDbAsync(bool keepFavorites = true)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { NodedbReset = keepFavorites };
        await SendAdminMessageAsync(adminMsg);
    }

    /// <summary>
    /// Clears this client's in-memory node database and notifies the UI via
    /// <see cref="NodeDbCleared"/>. Does not touch the device or persisted message/telemetry
    /// history — pair with <see cref="ResetNodeDbAsync"/> for a device-side reset.
    /// </summary>
    public void ClearKnownNodes()
    {
        lock (_dataLock) { _knownNodes.Clear(); }
        Logger.Info("[NodeDB] Internal known-node cache cleared");
        NodeDbCleared?.Invoke(this, EventArgs.Empty);
    }

    public async Task AddFavoriteNodeAsync(uint nodeId)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { SetFavoriteNode = nodeId }; // field 39
        await SendAdminMessageAsync(adminMsg);
        Logger.Info($"SetFavoriteNode sent for node !{nodeId:x8}");
    }

    public async Task RemoveFavoriteNodeAsync(uint nodeId)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { RemoveFavoriteNode = nodeId }; // field 40
        await SendAdminMessageAsync(adminMsg);
        Logger.Info($"RemoveFavoriteNode sent for node !{nodeId:x8}");
    }

    /// <summary>Deletes a node from the DEVICE's NodeDB (admin remove_by_nodenum, the Android app's "Remove
    /// node") and from this client's own node store (#103). The node reappears as soon as it is heard again;
    /// telemetry history and messages are kept.</summary>
    public async Task RemoveNodeFromDeviceAsync(uint nodeId)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = new AdminMessage { RemoveByNodenum = nodeId }; // field 38
        await SendAdminMessageAsync(adminMsg);
        lock (_dataLock) { _knownNodes.Remove(nodeId); }
        try { _db?.DeleteNodeIdentity(nodeId); } catch { /* non-critical */ }
        Logger.Info($"RemoveByNodenum sent for node !{nodeId:x8}");
    }

    /// <summary>Marks a node ignored on the device (admin set_ignored_node / remove_ignored_node, the Android
    /// app's "Ignore", #104): the firmware drops every packet from it at the router, so neither messages nor
    /// updates reach any connected app; the NodeDB keeps the row (protected like a favourite).</summary>
    public async Task SetNodeIgnoredAsync(uint nodeId, bool ignored)
    {
        await EnsureSessionKeyAsync();
        var adminMsg = ignored
            ? new AdminMessage { SetIgnoredNode = nodeId }      // field 47
            : new AdminMessage { RemoveIgnoredNode = nodeId };  // field 48
        await SendAdminMessageAsync(adminMsg);
        ModelNodeInfo? changed = null;
        lock (_dataLock)
        {
            if (_knownNodes.TryGetValue(nodeId, out var n)) { n.IsIgnored = ignored; changed = n; }
        }
        if (changed != null) NodeInfoReceived?.Invoke(this, changed);
        Logger.Info($"{(ignored ? "SetIgnoredNode" : "RemoveIgnoredNode")} sent for node !{nodeId:x8}");
    }

    // ===== Remote Admin =====

    /// <summary>Sends an admin request to a remote node and waits for the response (or timeout).</summary>
    public async Task<AdminMessage?> SendRemoteAdminRequestAsync(uint destNodeId, AdminMessage adminMsg, int timeoutMs = 30000) =>
        (await SendRemoteAdminRequestDetailedAsync(destNodeId, adminMsg, timeoutMs)).Message;

    /// <summary>Sends an admin request to a remote node and says how it ended: the answer, a refusal with its
    /// routing error, or nothing within the timeout. The answer must carry the id of this request and be the
    /// kind that was asked for (see <c>CompleteRemoteAdminRequest</c>).</summary>
    public async Task<RemoteAdminReply> SendRemoteAdminRequestDetailedAsync(uint destNodeId, AdminMessage adminMsg, int timeoutMs = 30000)
    {
        var tcs = new TaskCompletionSource<AdminMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reqId = (uint)Random.Shared.Next(1, int.MaxValue);
        lock (_dataLock)
        {
            LastRemoteAdminError = null;
            RegisterRemoteRequest(reqId, destNodeId, adminMsg, tcs);
            if (_remoteSessionKeys.TryGetValue(destNodeId, out var key) && key.Length > 0)
                adminMsg.SessionPasskey = ByteString.CopyFrom(key);
        }
        var reqPayload = adminMsg.ToByteString();
        // WantAck + HopLimit are mandatory here: the firmware only backfills the default hop
        // limit for phone packets when want_ack is set (Router.cpp, sendLocal). Without them the
        // admin packet leaves the node with hop_limit=0 and never gets relayed — remote admin
        // then only works for direct RF neighbors, not over multi-hop/MQTT paths.
        var meshPacket = new MeshPacket
        {
            From = _myNodeId,
            To = destNodeId,
            Decoded = new Data { Portnum = (PortNum)6, Payload = reqPayload, WantResponse = true },
            Id = reqId,
            WantAck = true,
            HopLimit = OutgoingHopLimit(),
            HopStart = OutgoingHopLimit(),
            Priority = MeshPacket.Types.Priority.Reliable,
        };
        ApplyRemoteAdminPki(meshPacket, destNodeId);
        try { await SendToRadioAsync(new ToRadio { Packet = meshPacket }); }
        catch { ForgetRemoteRequest(reqId); throw; }   // a send that throws leaves nothing waiting
        Logger.Debug($"[RemoteAdmin] Request {adminMsg.PayloadVariantCase} → !{destNodeId:x8} " +
            $"pktId={meshPacket.Id:x8} pki={(meshPacket.PkiEncrypted ? "yes" : "no")} " +
            $"passkey={(adminMsg.SessionPasskey is { Length: > 0 } ? "yes" : "NONE")} " +
            $"{AdminPayloadForLog(adminMsg, _logSecrets)} (timeout {timeoutMs}ms)");

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
        var (nak, cancelled) = ForgetRemoteRequest(reqId);

        if (completed != tcs.Task)
        {
            Logger.Warn($"[RemoteAdmin] Timeout waiting for response from !{destNodeId:x8}");
            return new RemoteAdminReply(null, null);
        }
        var result = tcs.Task.Result;
        if (result != null) return new RemoteAdminReply(result, null);
        if (nak != null)
            Logger.Warn($"[RemoteAdmin] Request {reqId:x8} rejected: {nak}");
        return new RemoteAdminReply(null, nak, Cancelled: nak == null && cancelled);
    }

    /// <summary>
    /// Marks a remote-admin packet for PKI encryption when we know the target's public key —
    /// same as the Android app (PKC_CHANNEL_INDEX). The firmware would auto-upgrade to PKI
    /// anyway if its NodeDB has the key, but with the explicit flag it NAKs loudly
    /// (PKI_FAILED / PKI_SEND_FAIL_PUBLIC_KEY) instead of silently falling back to channel
    /// encryption, which the target's AdminModule would reject. Supplying the key also makes
    /// the firmware verify it against its NodeDB, surfacing stale-key mismatches.
    /// </summary>
    private void ApplyRemoteAdminPki(MeshPacket p, uint destNodeId)
    {
        if (_nodeKeyService?.GetPublicKey(destNodeId) is not { } b64) return;
        try
        {
            var keyBytes = Convert.FromBase64String(b64);
            if (keyBytes.Length != 32) return;
            p.PkiEncrypted = true;
            p.PublicKey = ByteString.CopyFrom(keyBytes);
        }
        catch { /* malformed cached key — leave it to the firmware's own key lookup */ }
    }

    /// <summary>
    /// Injects a node into the remote node's NodeDB via AdminMessage.add_contact
    /// (firmware 2.6+; older firmware silently ignores the unknown field).
    /// Used before set_favorite_node so the target actually knows the node.
    /// </summary>
    /// <returns>The packet id to wait for with <see cref="WaitForAckAsync"/>, or null when the contact was NOT
    /// sent because we hold no public key for it — like the Android app refuses: the firmware copies the user
    /// into the target's NodeDB unconditionally, and before 2.7 an empty key erased the one the target held
    /// (PKI_SEND_FAIL on its next DM). Ask the node for its user info first.</returns>
    public async Task<uint?> SendRemoteAddContactAsync(uint destNodeId, uint contactNodeId)
    {
        var contact = BuildSharedContact(contactNodeId);
        if (contact == null)
        {
            Logger.Warn($"[RemoteAdmin] add_contact !{contactNodeId:x8} → !{destNodeId:x8} NOT sent: no public key known");
            return null;
        }
        uint pktId = await SendRemoteAdminWriteAsync(destNodeId, new AdminMessage { AddContact = contact });
        Logger.Info($"[RemoteAdmin] add_contact !{contactNodeId:x8} ({contact.User.ShortName}) → !{destNodeId:x8} pktId={pktId:x8}");
        return pktId;
    }

    /// <summary>A node's identity as a SharedContact for add_contact, or null when we hold no 32-byte public key
    /// for it (a keyless contact must never be sent — see the callers). Names: live node list → local
    /// identity store → key store → placeholder: a node the device has evicted is exactly the one worth
    /// pushing, and its names are still known locally.</summary>
    private SharedContact? BuildSharedContact(uint contactNodeId)
    {
        ModelNodeInfo? info;
        TelemetryDatabaseService.NodeIdentity? stored;
        lock (_dataLock)
        {
            _knownNodes.TryGetValue(contactNodeId, out info);
            _identityCache.TryGetValue(contactNodeId, out stored);
        }
        var keyEntry = _nodeKeyService?.GetEntry(contactNodeId);

        string longName = info?.LongName is { Length: > 0 } l1 ? l1
                        : info?.Name is { Length: > 0 } n1 && !ModelNodeInfo.IsPlaceholderName(n1, contactNodeId) ? n1
                        : stored?.LongName is { Length: > 0 } l2 ? l2
                        : keyEntry?.LongName is { Length: > 0 } l3 ? l3
                        : ModelNodeInfo.DefaultName(contactNodeId);
        string shortName = info?.ShortName is { Length: > 0 } s1 ? s1
                         : stored?.ShortName is { Length: > 0 } s2 ? s2
                         : keyEntry?.ShortName is { Length: > 0 } s3 ? s3
                         : $"{contactNodeId & 0xFFFF:x4}";
        var user = new User { Id = $"!{contactNodeId:x8}", LongName = longName, ShortName = shortName };
        string? hwName = info?.HardwareModel is { Length: > 0 } h1 ? h1 : stored?.HwModel;
        if (hwName is { Length: > 0 } hw && Enum.TryParse<HardwareModel>(hw, ignoreCase: true, out var hwEnum))
            user.HwModel = hwEnum;
        if (keyEntry?.PublicKeyBase64 is { Length: > 0 } pkB64)
        {
            try { user.PublicKey = ByteString.CopyFrom(Convert.FromBase64String(pkB64)); }
            catch { /* malformed CSV entry — treated as "no key" */ }
        }
        if (user.PublicKey.Length != 32) return null;
        return new SharedContact { NodeNum = contactNodeId, User = user };
    }

    // Once per node and 10 minutes is plenty: the push only matters when the device lost the key (guarded by _dataLock)
    private readonly Dictionary<uint, DateTime> _localContactPushed = new();
    private static readonly TimeSpan LocalContactPushInterval = TimeSpan.FromMinutes(10);

    /// <summary>Before a direct message: make sure OUR node holds the recipient's identity and public key. The
    /// Android app does this before every DM ("clients may hold a larger node database with public keys than
    /// the radio holds" — firmware NodeDB::addFromContact). Without it a DM to a node the device evicted goes
    /// out channel-encrypted on the primary channel, readable by everyone there, or fails with PKI_SEND_FAIL.
    /// Firmware ≥ 2.7.12 takes add_contact; older firmware gets Android's legacy fallback and favourites the
    /// node so it is not evicted. Best effort, never blocks the message.</summary>
    private async Task EnsureLocalContactForDmAsync(uint destinationId)
    {
        if (destinationId == 0 || destinationId == 0xFFFFFFFF || destinationId == _myNodeId || _myNodeId == 0) return;
        lock (_dataLock)
        {
            if (_localContactPushed.TryGetValue(destinationId, out var last) && DateTime.UtcNow - last < LocalContactPushInterval)
                return;
            _localContactPushed[destinationId] = DateTime.UtcNow;
        }
        try
        {
            if (FirmwareCaps.Parse(GetFirmwareVersion()) is { } fw && fw >= new Version(2, 7, 12))
            {
                var contact = BuildSharedContact(destinationId);
                if (contact == null)
                {
                    Logger.Info($"[DM] no public key known for !{destinationId:x8} — nothing to push to our node (it decides: PKI if it holds the key, else channel)");
                    return;
                }
                await SendAdminMessageAsync(new AdminMessage { AddContact = contact });
                Logger.Info($"[DM] add_contact !{destinationId:x8} ({contact.User.ShortName}) pushed to our node before the DM");
                await Task.Delay(100);   // ToRadio is handled in order; a breath for the NodeDB write before the DM is encrypted
            }
            else
            {
                bool favorite;
                lock (_dataLock) { favorite = _knownNodes.TryGetValue(destinationId, out var n) && n.IsFavorite; }
                if (!favorite)
                {
                    await AddFavoriteNodeAsync(destinationId);
                    Logger.Info($"[DM] firmware < 2.7.12: favourited !{destinationId:x8} on our node (legacy eviction guard, as Android does)");
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"[DM] local contact push for !{destinationId:x8} failed: {ex.Message}");
        }
    }

    /// <summary>Sends an admin write to a remote node (fire-and-forget after obtaining session key). Returns the
    /// packet id so callers that need the outcome can <see cref="WaitForAckAsync"/> it.</summary>
    public async Task<uint> SendRemoteAdminWriteAsync(uint destNodeId, AdminMessage adminMsg, uint packetId = 0)
    {
        byte[]? key;
        lock (_dataLock) { _remoteSessionKeys.TryGetValue(destNodeId, out key); }
        if (key != null && key.Length > 0)
            adminMsg.SessionPasskey = ByteString.CopyFrom(key);

        var payload = adminMsg.ToByteString();
        // Same as SendRemoteAdminRequestAsync: want_ack=true makes the firmware backfill the
        // default hop limit and retransmit; without it writes die after hop 0.
        var meshPacket = new MeshPacket
        {
            From = _myNodeId,
            To = destNodeId,
            Decoded = new Data { Portnum = (PortNum)6, Payload = payload, WantResponse = false },
            Id = packetId != 0 ? packetId : NewPacketId(),
            WantAck = true,
            HopLimit = OutgoingHopLimit(),
            HopStart = OutgoingHopLimit(),
            Priority = MeshPacket.Types.Priority.Reliable,
        };
        ApplyRemoteAdminPki(meshPacket, destNodeId);
        await SendToRadioAsync(new ToRadio { Packet = meshPacket });
        Logger.Debug($"[RemoteAdmin] Write {adminMsg.PayloadVariantCase} → !{destNodeId:x8} " +
            $"pktId={meshPacket.Id:x8} pki={(meshPacket.PkiEncrypted ? "yes" : "no")} " +
            $"passkey={(key is { Length: > 0 } ? "yes" : "NONE")} " +
            AdminPayloadForLog(adminMsg, _logSecrets));
        return meshPacket.Id;
    }

    /// <summary>Admin write to a remote node that waits for the TARGET's routing answer: acknowledged, refused
    /// with a reason, or nothing within <paramref name="timeout"/>. Subscribes before the packet leaves — a
    /// refusal from our own node (PKI_FAILED, NO_ROUTE) arrives within milliseconds. Since FW 2.8.3 a write the
    /// target refuses (ADMIN_PUBLIC_KEY_UNAUTHORIZED, NOT_AUTHORIZED, ADMIN_BAD_SESSION_KEY) comes back as that
    /// NAK; older firmware acknowledges it like an accepted one, so an ack from pre-2.8.3 firmware only proves
    /// the packet arrived.</summary>
    public async Task<MeshhessenClient.Models.AckOutcome> SendRemoteAdminWriteConfirmedAsync(
        uint destNodeId, AdminMessage adminMsg, TimeSpan timeout) =>
        await await SendRemoteAdminWriteTrackedAsync(destNodeId, adminMsg, timeout);

    /// <summary>Like <see cref="SendRemoteAdminWriteConfirmedAsync"/>, but returns as soon as the packet is
    /// handed to the radio; the inner task completes with the target's answer. Lets a batch of writes go out
    /// at its usual pace and be judged together afterwards.</summary>
    public async Task<Task<MeshhessenClient.Models.AckOutcome>> SendRemoteAdminWriteTrackedAsync(
        uint destNodeId, AdminMessage adminMsg, TimeSpan timeout)
    {
        uint id = NewPacketId();
        var wait = WaitForAckOutcomeAsync(id, timeout, destNodeId);
        await SendRemoteAdminWriteAsync(destNodeId, adminMsg, id);
        return wait;
    }

    /// <summary>Wait for the routing ACK/NAK of one of our packets: true = acknowledged, false = NAK, null =
    /// nothing within <paramref name="timeout"/>. With <paramref name="fromNode"/> set, only an ack from
    /// that node counts: the firmware mints an implicit ack from OUR node as soon as any relay repeats the
    /// packet, which says nothing about the target — and a MAX_RETRANSMIT after such a relay ack is ignored,
    /// the packet is already travelling. The Android app sequences remote favourites this way —
    /// set_favorite_node only after add_contact was acknowledged, since the target ignores favourites for
    /// nodes it does not hold.</summary>
    public async Task<bool?> WaitForAckAsync(uint packetId, TimeSpan timeout, uint fromNode = 0) =>
        (await WaitForAckOutcomeAsync(packetId, timeout, fromNode)).Acked;

    /// <summary><see cref="WaitForAckAsync"/> with the NAK's routing error, so the UI can say WHY a packet was
    /// refused. The handler is subscribed before the first await: call it before sending when the answer can
    /// come from our own node.</summary>
    public async Task<MeshhessenClient.Models.AckOutcome> WaitForAckOutcomeAsync(uint packetId, TimeSpan timeout, uint fromNode = 0)
    {
        var tcs = new TaskCompletionSource<MeshhessenClient.Models.AckOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool relayed = false;
        void Handler(object? s, MeshhessenClient.Models.DeliveryUpdate e)
        {
            if (e.PacketId != packetId) return;
            if (e.IsAck)
            {
                if (fromNode == 0 || e.FromId == fromNode)
                    tcs.TrySetResult(new MeshhessenClient.Models.AckOutcome(true, Routing.Types.Error.None));
                else relayed = true;
            }
            else if (!(relayed && e.Error == Routing.Types.Error.MaxRetransmit))
                tcs.TrySetResult(new MeshhessenClient.Models.AckOutcome(false, e.Error));
        }
        MessageDeliveryUpdated += Handler;
        try
        {
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
            return done == tcs.Task ? tcs.Task.Result : new MeshhessenClient.Models.AckOutcome(null, Routing.Types.Error.None);
        }
        finally
        {
            MessageDeliveryUpdated -= Handler;
        }
    }

    public void ClearRemoteSessionKey(uint destNodeId)
    {
        lock (_dataLock) { _remoteSessionKeys.Remove(destNodeId); _remoteSessionSeen.Remove(destNodeId); }
    }

    public void Disconnect()
    {
        Logger.Info("MeshtasticProtocolService: Disconnecting...");
        StopHeartbeat();

        bool alreadyDisconnecting;
        lock (_dataLock)
        {
            alreadyDisconnecting = _isDisconnecting;
            _isDisconnecting = true;
            _isInitializing = false;
        }

        if (!alreadyDisconnecting)
            SendDisconnectBestEffort();

        // Event-Handler bleibt registriert - _isDisconnecting verhindert Verarbeitung
        Logger.Info("MeshtasticProtocolService: Disconnect complete");
    }

    /// <summary>Tells the firmware that this API session is over (<c>ToRadio.disconnect</c>, as the Python CLI
    /// and the Android app do). Without it the node keeps the session open until its 15-minute idle timeout —
    /// and nRF52 firmware before 2.8.0 keeps Bluetooth switched off for exactly that long after a USB-serial
    /// session (PowerFSM <c>serialEnter()</c> → <c>setBluetoothEnable(false)</c>, fixed by firmware PR #10349).
    /// Best effort and bounded: the transport may already be dead.</summary>
    private void SendDisconnectBestEffort()
    {
        if (!_connectionService.IsConnected) return;
        try
        {
            // Off the calling thread: Disconnect() is synchronous and may run on the UI thread — never block
            // on a continuation that would need that same thread. On a thread of its own rather than the
            // pool: this wait is bounded, and a pool whose threads are all busy (shutdown, a caller that is
            // itself a blocked pool thread) would let the 1.5 s pass before the send even starts. The
            // message would then never reach the device before the transport closes.
            var send = Task.Factory.StartNew(() => SendToRadioAsync(new ToRadio { Disconnect = true }),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
            if (send.Wait(TimeSpan.FromMilliseconds(1500)))
                Logger.Info("Sent ToRadio.disconnect (session closed on the device)");
            else
                Logger.Warn("ToRadio.disconnect not confirmed within 1.5 s — continuing teardown");
        }
        catch (Exception ex)
        {
            Logger.Error($"ToRadio.disconnect failed: {(ex as AggregateException)?.InnerException?.Message ?? ex.Message}");
        }
    }

    private void HandleConfig(Config config)
    {
        switch (config.PayloadVariantCase)
        {
            case Config.PayloadVariantOneofCase.Lora:
                Logger.Info($"LoRa: {config.Lora.Region}, {config.Lora.ModemPreset}");

                bool shouldFireEvent;
                lock (_dataLock)
                {
                    _currentLoRaConfig = config.Lora;
                    shouldFireEvent = !_isInitializing;
                }

                if (shouldFireEvent)
                {
                    LoRaConfigReceived?.Invoke(this, config.Lora);
                }
                break;
        }
    }

    private void HandleAdminMessage(MeshPacket packet, Data data)
    {
        try
        {
            AdminMessage adminMsg;
            try
            {
                adminMsg = AdminMessage.Parser.ParseFrom(data.Payload);
            }
            catch (InvalidProtocolBufferException)
            {
                // Unreadable: the bytes are the only clue, but they may be a damaged configuration answer.
                Logger.Warn($"Admin message from !{packet.From:x8} could not be parsed ({data.Payload.Length} bytes" +
                                 (_logSecrets ? $": {Convert.ToHexString(data.Payload.ToByteArray()).ToLowerInvariant()})" : ", content not logged)"));
                throw;
            }
            // Answers to configuration requests carry the same secrets as the writes: the Wi-Fi password, channel
            // keys, the private key. Every answer used to be dumped here as hex, always.
            Logger.Debug($"Admin message: {adminMsg.PayloadVariantCase} (from=!{packet.From:x8}) {AdminPayloadForLog(adminMsg, _logSecrets)}");

            // Remote admin response — route to waiting TCS and return
            if (packet.From != _myNodeId && packet.From != 0)
            {
                CompleteRemoteAdminRequest(packet, data, adminMsg);
                return;
            }

            // Store session passkey from every admin response (required for write operations)
            if (adminMsg.SessionPasskey != null && adminMsg.SessionPasskey.Length > 0)
            {
                _sessionPasskey = adminMsg.SessionPasskey.ToByteArray();
                Logger.Debug($"  Session passkey updated ({_sessionPasskey.Length} bytes)");
            }
            CompleteLocalAdminRequest(adminMsg);

            switch (adminMsg.PayloadVariantCase)
            {
                case AdminMessage.PayloadVariantOneofCase.GetChannelResponse:
                    var channel = adminMsg.GetChannelResponse;
                    var channelName = ExtractChannelName(channel);
                    Logger.Debug($"  Channel response: Index={channel.Index}, Role={channel.Role}, Name='{channelName}'");

                    bool shouldFireChannelEvent;
                    lock (_dataLock)
                    {
                        var existing = _tempChannels.FirstOrDefault(c => c.Index == channel.Index);
                        if (existing != null)
                        {
                            _tempChannels.Remove(existing);
                        }
                        _tempChannels.Add(channel);
                        _receivedChannelResponses.Add(channel.Index);
                        shouldFireChannelEvent = !_isInitializing;
                    }

                    if (shouldFireChannelEvent)
                    {
                        var channelInfo = new ChannelInfo
                        {
                            Index             = channel.Index,
                            Name              = channelName,
                            Role              = channel.Role.ToString(),
                            Psk               = channel.Settings?.Psk != null && channel.Settings.Psk.Length > 0
                                ? Convert.ToBase64String(channel.Settings.Psk.ToByteArray()) : "",
                            Uplink            = channel.Settings?.UplinkEnabled ?? false,
                            Downlink          = channel.Settings?.DownlinkEnabled ?? false,
                            PositionPrecision = channel.Settings?.ModuleSettings?.PositionPrecision ?? 0,
                            UseAead           = channel.Settings?.UseAead ?? false
                        };
                        ChannelInfoReceived?.Invoke(this, channelInfo);
                    }
                    break;

                case AdminMessage.PayloadVariantOneofCase.GetOwnerResponse:
                    Logger.Debug($"  Owner response received");
                    OwnerReceived?.Invoke(this, adminMsg.GetOwnerResponse);
                    break;

                case AdminMessage.PayloadVariantOneofCase.GetConfigResponse:
                    var config = adminMsg.GetConfigResponse;
                    Logger.Debug($"  Config response type: {config.PayloadVariantCase}");

                    switch (config.PayloadVariantCase)
                    {
                        case Config.PayloadVariantOneofCase.Lora:
                            bool shouldFireLoRaEvent;
                            lock (_dataLock)
                            {
                                _currentLoRaConfig = config.Lora;
                                shouldFireLoRaEvent = !_isInitializing;
                            }
                            if (shouldFireLoRaEvent)
                                LoRaConfigReceived?.Invoke(this, config.Lora);
                            break;

                        case Config.PayloadVariantOneofCase.Device:
                            DeviceConfigReceived?.Invoke(this, config.Device);
                            break;

                        case Config.PayloadVariantOneofCase.Position:
                            PositionConfigReceived?.Invoke(this, config.Position);
                            break;

                        case Config.PayloadVariantOneofCase.Bluetooth:
                            BluetoothConfigReceived?.Invoke(this, config.Bluetooth);
                            break;

                        case Config.PayloadVariantOneofCase.Power:
                            PowerConfigReceived?.Invoke(this, config.Power);
                            break;

                        case Config.PayloadVariantOneofCase.Network:
                            NetworkConfigReceived?.Invoke(this, config.Network);
                            break;

                        case Config.PayloadVariantOneofCase.Display:
                            DisplayConfigReceived?.Invoke(this, config.Display);
                            break;

                        case Config.PayloadVariantOneofCase.Security:
                            var sec = config.Security;
                            if (sec.PrivateKey != null && sec.PrivateKey.Length == 32)
                            {
                                _pkiDecrypt.SetPrivateKey(sec.PrivateKey.ToByteArray());
                                Logger.Info("PKI private key loaded — client-side decryption active");
                                RetryAllPendingWithKnownKeys();
                            }
                            else
                            {
                                Logger.Warn("SecurityConfig received but private key missing/invalid");
                            }
                            if (sec.PublicKey != null && sec.PublicKey.Length == 32)
                                _myPublicKey = sec.PublicKey.ToByteArray();
                            else
                                _myPublicKey = _pkiDecrypt.GetOwnPublicKey(); // derive if device didn't send it
                            Logger.Info($"[PKI] Own public key {(_myPublicKey is { Length: 32 } ? "available" : "MISSING")} for NodeInfo advertisement");
                            SecurityConfigReceived?.Invoke(this, sec);
                            break;
                    }
                    break;

                case AdminMessage.PayloadVariantOneofCase.GetDeviceMetadataResponse:
                    ApplyDeviceMetadata(adminMsg.GetDeviceMetadataResponse, fireEvent: true);
                    break;

                case AdminMessage.PayloadVariantOneofCase.GetModuleConfigResponse:
                    var moduleConfig = adminMsg.GetModuleConfigResponse;
                    Logger.Debug($"  ModuleConfig response type: {moduleConfig.PayloadVariantCase}");

                    switch (moduleConfig.PayloadVariantCase)
                    {
                        case ModuleConfig.PayloadVariantOneofCase.Mqtt:
                            MqttConfigReceived?.Invoke(this, moduleConfig.Mqtt);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.Telemetry:
                            TelemetryConfigReceived?.Invoke(this, moduleConfig.Telemetry);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.Serial:
                            SerialConfigReceived?.Invoke(this, moduleConfig.Serial);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.ExternalNotification:
                            ExternalNotificationConfigReceived?.Invoke(this, moduleConfig.ExternalNotification);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.StoreForward:
                            StoreForwardConfigReceived?.Invoke(this, moduleConfig.StoreForward);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.Statusmessage:
                            StatusMessageConfigReceived?.Invoke(this, moduleConfig.Statusmessage);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.MeshBeacon:
                            MeshBeaconConfigReceived?.Invoke(this, moduleConfig.MeshBeacon);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.Audio:
                            AudioConfigReceived?.Invoke(this, moduleConfig.Audio);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.RemoteHardware:
                            RemoteHardwareConfigReceived?.Invoke(this, moduleConfig.RemoteHardware);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.AmbientLighting:
                            AmbientLightingConfigReceived?.Invoke(this, moduleConfig.AmbientLighting);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.DetectionSensor:
                            DetectionSensorConfigReceived?.Invoke(this, moduleConfig.DetectionSensor);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.Paxcounter:
                            PaxcounterConfigReceived?.Invoke(this, moduleConfig.Paxcounter);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.Tak:
                            TakConfigReceived?.Invoke(this, moduleConfig.Tak);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.RangeTest:
                            RangeTestConfigReceived?.Invoke(this, moduleConfig.RangeTest);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.CannedMessage:
                            CannedMessageConfigReceived?.Invoke(this, moduleConfig.CannedMessage);
                            break;

                        case ModuleConfig.PayloadVariantOneofCase.NeighborInfo:
                            NeighborInfoConfigReceived?.Invoke(this, moduleConfig.NeighborInfo);
                            break;
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Admin message failed: {ex.Message}");
        }
    }

    public void SetDebugSerial(bool enabled)
    {
        bool changed = _debugSerial != enabled;
        _debugSerial = enabled;
        if (enabled || changed) Logger.Info($"Serial debug {(enabled ? "enabled" : "disabled")}");
        // A raw dump holds whatever crosses the link, the configuration download included. Say so in the
        // file itself: whoever receives this log later should know what is in it.
        if (enabled && changed)
            Logger.Info("[LOG] Raw frame dump is ON: from here on this log contains keys and passwords of the device configuration.");
    }

    /// <summary>Debug setting "write keys and passwords to the log": admin messages are logged in full.</summary>
    public void SetLogSecrets(bool enabled)
    {
        bool changed = _logSecrets != enabled;
        _logSecrets = enabled;
        if (enabled && changed)
            Logger.Info("[LOG] Logging of keys and passwords is ON: admin messages are written in full. Do not pass this log on.");
        else if (changed)
            Logger.Info("[LOG] Logging of keys and passwords is off: configuration writes are logged by kind and size only.");
    }

    public void SetDebugDevice(bool enabled)
    {
        bool deviceChanged = _debugDevice != enabled;
        _debugDevice = enabled;
        if (enabled || deviceChanged) Logger.Info($"Device debug logging {(enabled ? "enabled" : "disabled")}");
    }

    // Meshtastic Critical Error Codes (from protobufs CriticalErrorCode enum)
    private static readonly Dictionary<string, string> CriticalErrors = new()
    {
        { "TxWatchdog", "Sende-Watchdog ausgelöst: LoRa-Sendevorgang nicht abgeschlossen (laut Firmware ein Softwarefehler)" },   // i18n-ok: goes to the log only
        { "SleepEnterWait", "Software-Bug beim Einschlafen erkannt" },
        { "NoRadio", "Kein LoRa-Radio gefunden" },
        { "UBloxInitFailed", "UBlox GPS Initialisierung fehlgeschlagen" },
        { "NoAXP192", "Power-Management-Chip fehlt oder defekt" },
        { "InvalidRadioSetting", "Ungültige Radio-Einstellung, Kommunikation undefiniert" },   // i18n-ok: goes to the log only
        { "TransmitFailed", "Funkchip hat einen Sendevorgang nicht bestätigt (laut Firmware ein Hardwarefehler)" },   // i18n-ok: goes to the log only
        { "Brownout", "CPU-Spannung unter Minimum gefallen" },
        { "SX1262Failure", "SX1262 Radio Selbsttest fehlgeschlagen" },
        { "RadioSpiBug", "SPI-Fehler beim Senden" },
        { "FlashCorruptionRecoverable", "Flash-Korruption erkannt (repariert)" },
        { "FlashCorruptionUnrecoverable", "Flash-Korruption erkannt (NICHT reparierbar, Neukonfiguration nötig)" },   // i18n-ok: goes to the log only
    };

    /// <summary>
    /// Prüft Device-Debug-Zeilen auf kritische Fehlermeldungen und loggt sie immer.
    /// </summary>
    private void CheckForCriticalErrors(string line)
    {
        // Device meldet kritische Fehler als z.B. "CRITICAL ERROR" oder "fault" Zeilen
        bool isCritical = line.Contains("CRITICAL", StringComparison.OrdinalIgnoreCase)
                       || line.Contains("FAULT", StringComparison.OrdinalIgnoreCase)
                       || line.Contains("ASSERT", StringComparison.OrdinalIgnoreCase)
                       || line.Contains("PANIC", StringComparison.OrdinalIgnoreCase)
                       || line.Contains("Brownout", StringComparison.OrdinalIgnoreCase)
                       || line.Contains("reboot", StringComparison.OrdinalIgnoreCase);

        if (isCritical)
        {
            Logger.Error($"[DEVICE CRITICAL] {line}");

            // Bekannte Error Codes prüfen
            foreach (var kvp in CriticalErrors)
            {
                if (line.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.Error($"  >> Meshtastic Error: {kvp.Value}");
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Extrahiert den Channel-Namen sicher aus einem Channel-Objekt.
    /// Verwendet manuelles Tag-3-Parsing als Workaround für korrupte Protobuf-Namen.
    /// </summary>
    private string ExtractChannelName(Channel channel)
    {
        string channelName = "";

        try
        {
            // The parsed Settings.Name is authoritative (official protobufs). The previous raw-byte scan for
            // tag 0x1A took the first such byte anywhere in the encoded settings — for an UNNAMED channel
            // (no name field) that was a byte inside the PSK (field 2 precedes the name), producing a garbage
            // tab name and skipping the preset fallback below.
            if (channel.Settings != null && !string.IsNullOrEmpty(channel.Settings.Name))
            {
                var rawName = channel.Settings.Name;
                bool isValid = true;
                foreach (char c in rawName)
                {
                    if (c < 32 && c != '\n' && c != '\r' && c != '\t')
                    {
                        isValid = false;
                        break;
                    }
                }
                if (isValid && !rawName.Contains('\uFFFD'))
                {
                    channelName = rawName.Trim();
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"  ERROR parsing channel name: {ex.Message}");
        }

        // Fallback: Verwende Preset-Name für PRIMARY Channel ohne Namen
        if (string.IsNullOrEmpty(channelName) && channel.Role == ChannelRole.Primary && _currentLoRaConfig != null)
        {
            channelName = _currentLoRaConfig.ModemPreset.ToString().Replace("_", " ");
        }

        if (string.IsNullOrEmpty(channelName))
        {
            channelName = $"Channel {channel.Index}";
        }

        return channelName;
    }

    /// <summary>
    /// Entfernt ANSI escape sequences (z.B. \x1B[34m, \x1B[0m) aus einem String.
    /// </summary>
    private static string StripAnsiCodes(string input)
    {
        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] == '\x1B' && i + 1 < input.Length && input[i + 1] == '[')
            {
                // Skip bis zum Terminierungszeichen (Buchstabe)
                i += 2;
                while (i < input.Length && !char.IsLetter(input[i]))
                {
                    i++;
                }
                // Das Terminierungszeichen selbst wird auch übersprungen
                continue;
            }
            sb.Append(input[i]);
        }
        return sb.ToString().Trim();
    }

    /// <summary>When a packet was heard: its rx_time when plausible, else now. rx_time is stamped by OUR radio
    /// when it received the packet (Router.cpp) — it is a receive time, not a send time: a copy that arrives
    /// late via MQTT or as a store-and-forward replay carries the time of that arrival. The firmware's NodeDB does the
    /// same (<c>last_heard = mp.rx_time</c>), so "last seen" is the real contact time, not the moment the client
    /// happened to process the packet — after a connect a burst of relayed packets stamped almost every node with
    /// the connect time (#97). Radios without a valid clock stamp 0 or 1970; a clock ahead of ours is capped.</summary>
    internal static DateTime PacketHeardAt(MeshPacket packet, DateTime? now = null)
    {
        var n = now ?? DateTime.Now;
        if (packet.RxTime == 0) return n;
        DateTime t;
        try { t = DateTimeOffset.FromUnixTimeSeconds(packet.RxTime).LocalDateTime; }
        catch { return n; }
        if (t.Year < 2020) return n;
        return t > n.AddMinutes(5) ? n : t;
    }

    /// <summary>The packet's rx_time when <see cref="PacketHeardAt"/> would trust it, otherwise 0.
    /// Display may still fall back to now; a hide must not, or a reconnect replay with a missing
    /// clock looks newer than the hide and brings every chat back.</summary>
    internal static long PlausibleRxUnix(MeshPacket packet, DateTime? now = null)
    {
        if (packet.RxTime == 0) return 0;
        DateTime t;
        try { t = DateTimeOffset.FromUnixTimeSeconds(packet.RxTime).LocalDateTime; }
        catch { return 0; }
        if (t.Year < 2020) return 0;
        var n = now ?? DateTime.Now;
        return t > n.AddMinutes(5) ? 0 : packet.RxTime;
    }

    private static string FormatLastSeen(DateTime dt)
    {
        var today = DateTime.Today;
        if (dt.Date == today)
            return dt.ToString("HH:mm:ss");
        if (dt.Date == today.AddDays(-1))
            return $"{System.Windows.Application.Current?.Resources["StrTimeYesterday"] as string ?? "StrTimeYesterday"} {dt:HH:mm}";
        return dt.ToString("dd.MM. HH:mm");
    }

    private static string ToHexString(byte[] data)
    {
        if (data == null || data.Length == 0)
            return "";

        var sb = new StringBuilder(data.Length * 3);
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0 && i % 16 == 0)
                sb.Append("\n    ");
            else if (i > 0)
                sb.Append(" ");
            sb.Append(data[i].ToString("X2"));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Broadcasts a Waypoint to the mesh (channel 0).
    /// </summary>
    public async Task<bool> SendWaypointAsync(TelemetryDatabaseService.WaypointEntry wp)
    {
        if (_myNodeId == 0) return false;
        // Locked to another node: every receiver drops the packet, so it is not sent (Waypoints.cs).
        if (!CanModifyWaypoint(wp))
        {
            Logger.Warn($"Waypoint {wp.Id} not sent: it is locked to another node");
            return false;
        }
        try
        {
            var waypointProto = new Waypoint
            {
                Id          = wp.Id,
                LatitudeI   = (int)(wp.Latitude  * 1e7),
                LongitudeI  = (int)(wp.Longitude * 1e7),
                Name        = wp.Name,
                Description = wp.Description ?? string.Empty,
                Icon        = wp.Icon,
                Expire      = wp.Expire ?? 0,
                LockedTo    = wp.LockedTo ?? 0,   // was dropped: re-sending a locked waypoint unlocked it for everybody
            };

            var meshPacket = new MeshPacket
            {
                From = _myNodeId,
                To   = 0xFFFFFFFF, // broadcast
                Decoded = new Data
                {
                    Portnum = (PortNum)8, // WAYPOINT_APP
                    Payload = waypointProto.ToByteString(),
                },
                Id       = NewPacketId(),
                HopLimit = OutgoingHopLimit(),
                Channel  = 0,
            };
            // The firmware takes one waypoint from the client every ten seconds; a refusal is reported.
            TrackRequest(meshPacket.Id, 0xFFFFFFFF, "Waypoint");
            await SendToRadioAsync(new ToRadio { Packet = meshPacket });
            Logger.Info($"Waypoint sent: id={wp.Id}, name={wp.Name}");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"SendWaypointAsync failed: {ex.Message}");
            return false;
        }
    }

    // SendTimeSyncAsync: MeshtasticProtocolService.TimeSync.cs (set_time_only, the POSITION packet only for old firmware)
}

/// <summary>Args for <see cref="MeshtasticProtocolService.PkiMessageDecrypted"/>:
/// a DM that was shown encrypted has now been decrypted; update it in place.</summary>
public class PkiLateDecryptedEventArgs : EventArgs
{
    public MeshhessenClient.Models.MessageItem Item { get; init; } = null!;
    public string Text { get; init; } = string.Empty;
    public uint FromId { get; init; }
    public uint PacketId { get; init; }
}
