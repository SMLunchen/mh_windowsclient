using System.Net;
using System.Net.Sockets;
using Google.Protobuf;
using Meshtastic.Protobufs;
using SysChannel = System.Threading.Channels.Channel;
using SysChannelOptions = System.Threading.Channels.BoundedChannelOptions;
using SysChannelFullMode = System.Threading.Channels.BoundedChannelFullMode;
using SysChannelT = System.Threading.Channels.Channel<byte[]>;

namespace MeshhessenClient.Services;

public class VirtualNodeService : IDisposable
{
    private const byte START1 = 0x94;
    private const byte START2 = 0xC3;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private int _nextClientId = 1;

    private readonly Dictionary<string, VnClient> _clients = new();
    private readonly object _clientsLock = new();

    // Config replay comes from the ProtocolService's transport-agnostic snapshot
    // (see _snapshotProvider), NOT from frames cached live here — that way replay
    // works for serial/BLE/TCP and for clients that connect long after init.

    // Queue for sending to physical node (max 100, drops oldest on overflow)
    private readonly SysChannelT _toPhysicalQueue = SysChannel.CreateBounded<byte[]>(
        new SysChannelOptions(100) { FullMode = SysChannelFullMode.DropOldest });

    private readonly IConnectionService _physicalConnection;
    private readonly Func<VirtualNodeSnapshot?>? _snapshotProvider;
    private Task? _sendTask;

    public int Port { get; set; } = 4404;
    public bool BlockAdminCommands { get; set; } = false;
    public bool IsRunning { get; private set; }

    public event EventHandler<int>? ClientCountChanged;
    public event EventHandler<string>? LogMessage;
    // Fires with FromRadio bytes when a VN client sends a MeshPacket, so the main app can display it
    public event EventHandler<byte[]>? ClientPacketReceived;

    public VirtualNodeService(IConnectionService physicalConnection, Func<VirtualNodeSnapshot?>? snapshotProvider = null)
    {
        _physicalConnection = physicalConnection;
        _snapshotProvider = snapshotProvider;
    }

    public async Task StartAsync()
    {
        if (IsRunning) return;
        _cts = new CancellationTokenSource();

        try
        {
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            IsRunning = true;
            Log($"Listening on port {Port}");
            _sendTask = ProcessSendQueueAsync(_cts.Token);
            _ = AcceptClientsAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            IsRunning = false;
            _cts.Cancel();
            Log($"Start failed: {ex.Message}");
            throw;
        }

        await Task.CompletedTask;
    }

    public void Stop()
    {
        if (!IsRunning) return;
        _cts?.Cancel();
        _listener?.Stop();
        IsRunning = false;

        lock (_clientsLock)
        {
            foreach (var c in _clients.Values) c.Dispose();
            _clients.Clear();
        }
        ClientCountChanged?.Invoke(this, 0);
        Log("Stopped");
    }

    // Called by MeshtasticProtocolService with each complete raw frame from the
    // physical node. Used only for LIVE broadcast to already-connected clients;
    // config replay to newly-connecting clients comes from the snapshot provider.
    public void OnRawFrameFromPhysical(byte[] frame)
    {
        try
        {
            var payload = new byte[frame.Length - 4];
            Array.Copy(frame, 4, payload, 0, payload.Length);
            var fromRadio = FromRadio.Parser.ParseFrom(payload);

            // Don't forward ConfigComplete — we send our own during replay
            if (fromRadio.PayloadVariantCase == FromRadio.PayloadVariantOneofCase.ConfigCompleteId)
                return;
        }
        catch { /* ignore parse errors, still broadcast raw bytes */ }

        BroadcastToClients(frame);
    }

    /// <summary>Replays a packet this client sent (text, reaction) to every connected app, framed like a
    /// FromRadio from the device (#100). The firmware only echoes a client's own packet back to other
    /// phones when it is addressed to the node itself, so without this a phone never sees what was typed
    /// on the PC. Packets from a phone are already mirrored to the other phones in HandleClientMessageAsync.</summary>
    public void OnLocalPacketSent(MeshPacket packet)
    {
        if (!IsRunning) return;
        try
        {
            BroadcastToClients(BuildFrame(new FromRadio { Packet = packet }.ToByteArray()));
        }
        catch (Exception ex)
        {
            Log($"local echo failed: {ex.Message}");
        }
    }

    private async Task AcceptClientsAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var tcpClient = await _listener!.AcceptTcpClientAsync(ct);
                var clientId = $"vn-{_nextClientId++}";
                var client = new VnClient(clientId, tcpClient);

                lock (_clientsLock)
                    _clients[clientId] = client;

                var remoteIp = ((IPEndPoint?)tcpClient.Client.RemoteEndPoint)?.Address.ToString() ?? "?";
                Log($"Client {clientId} connected from {remoteIp}");
                NotifyClientCount();
                _ = HandleClientAsync(client, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                Log($"Accept error: {ex.Message}");
        }
    }

    private async Task HandleClientAsync(VnClient client, CancellationToken ct)
    {
        try
        {
            var stream = client.TcpClient.GetStream();
            var buffer = new byte[4096];
            var frameBuffer = new List<byte>(1024);

            while (!ct.IsCancellationRequested && client.TcpClient.Connected)
            {
                int bytesRead;
                try { bytesRead = await stream.ReadAsync(buffer, ct); }
                catch { break; }
                if (bytesRead == 0) break;

                frameBuffer.AddRange(buffer.AsSpan(0, bytesRead).ToArray());
                await ProcessClientFramesAsync(client, frameBuffer, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch { }
        finally
        {
            RemoveClient(client.Id);
        }
    }

    private async Task ProcessClientFramesAsync(VnClient client, List<byte> buf, CancellationToken ct)
    {
        while (buf.Count >= 4)
        {
            // Find frame start
            int start = -1;
            for (int i = 0; i < buf.Count - 1; i++)
            {
                if (buf[i] == START1 && buf[i + 1] == START2) { start = i; break; }
            }
            if (start == -1) { buf.Clear(); return; }
            if (start > 0) buf.RemoveRange(0, start);
            if (buf.Count < 4) return;

            int len = (buf[2] << 8) | buf[3];
            if (len == 0 || len > 512) { buf.RemoveRange(0, 2); continue; }
            if (buf.Count < 4 + len) return;

            var payload = buf.GetRange(4, len).ToArray();
            buf.RemoveRange(0, 4 + len);

            await HandleClientMessageAsync(client, payload, ct);
        }
    }

    private async Task HandleClientMessageAsync(VnClient client, byte[] payload, CancellationToken ct)
    {
        try
        {
            var toRadio = ToRadio.Parser.ParseFrom(payload);

            switch (toRadio.PayloadVariantCase)
            {
                case ToRadio.PayloadVariantOneofCase.WantConfigId:
                    // Rate-limit repeated WantConfigId from same client (same ID within 5s = ignore)
                    if (client.IsDuplicateConfigRequest(toRadio.WantConfigId))
                    {
                        Log($"Client {client.Id}: duplicate WantConfigId {toRadio.WantConfigId}, ignoring");
                        return;
                    }
                    await SendConfigReplayAsync(client, toRadio.WantConfigId, ct);
                    return;

                case ToRadio.PayloadVariantOneofCase.Disconnect:
                    return;

                case ToRadio.PayloadVariantOneofCase.Heartbeat:
                    // Respond locally with a minimal QueueStatus so the app doesn't time out
                    var qs = new FromRadio { QueueStatus = new QueueStatus { Res = 0, Free = 16, Maxlen = 32 } };
                    await client.SendAsync(BuildFrame(qs.ToByteArray()), ct);
                    return;

                case ToRadio.PayloadVariantOneofCase.Packet:
                    if (BlockAdminCommands && toRadio.Packet.Decoded != null)
                    {
                        var portnum = (PortNum)toRadio.Packet.Decoded.Portnum;
                        if (portnum == PortNum.AdminApp)
                        {
                            Log($"Client {client.Id}: blocked admin command");
                            return;
                        }
                    }
                    // Inject into main app so sent messages appear there too
                    try
                    {
                        var fromRadioBytes = new FromRadio { Packet = toRadio.Packet }.ToByteArray();
                        ClientPacketReceived?.Invoke(this, fromRadioBytes);
                        // Broadcast to all other VN clients so they also see the message
                        BroadcastToClientsExcept(client.Id, BuildFrame(fromRadioBytes));
                    }
                    catch { }
                    break;
            }

            // Forward to physical node via queue
            await _toPhysicalQueue.Writer.WriteAsync(BuildFrame(payload), ct);
        }
        catch (Exception ex)
        {
            Log($"Client {client.Id} message error: {ex.Message}");
        }
    }

    // Meshtastic phone apps (Android/iOS) run a TWO-STAGE want_config handshake with two
    // fixed "special" nonces the firmware branches on (PhoneAPI.h). We must branch the same way:
    //   69420 (ONLY_CONFIG) → stage 1: my_info, metadata, config, module config, channels — NO nodes.
    //   69421 (ONLY_NODES)  → stage 2: node infos ONLY — NO my_info/metadata/config/channels.
    // Answering BOTH with a full dump (incl. my_info) makes the app's handleMyInfo reset its
    // handshake state during stage 2, so the stage-2 config_complete is rejected, the app never
    // reaches "connected", and it loops/gives up. Any OTHER nonce → single-stage full dump
    // (older/generic clients that expect everything at once).
    private const uint WANT_CONFIG_ONLY_CONFIG = 69420;
    private const uint WANT_CONFIG_ONLY_NODES  = 69421;

    private async Task SendConfigReplayAsync(VnClient client, uint wantConfigId, CancellationToken ct)
    {
        try
        {
            // Pull the full device state from the ProtocolService snapshot at the
            // moment the client asks — transport-agnostic and independent of when
            // the Virtual Node was started.
            var snap = _snapshotProvider?.Invoke();

            async Task Send(byte[]? frame)
            {
                if (frame == null) return;
                await client.SendAsync(frame, ct);
                await Task.Delay(10, ct);
            }

            string stage;
            if (snap == null)
            {
                stage = "empty";
            }
            else if (wantConfigId == WANT_CONFIG_ONLY_NODES)
            {
                // Stage 2 — nodes ONLY. Sending my_info/metadata/config here would reset the
                // phone app's handshake back to stage 1 and make it reject config_complete.
                stage = "stage2/nodes";
                foreach (var ni in snap.Nodes) await Send(ni);
            }
            else
            {
                // Stage 1 (69420) or a single-stage/generic request: the config bundle.
                // Order mirrors a real device: my_info, metadata, configs, module configs, channels.
                stage = wantConfigId == WANT_CONFIG_ONLY_CONFIG ? "stage1/config" : "full";
                await Send(snap.MyInfo);
                await Send(snap.Metadata);
                foreach (var cfg in snap.Configs) await Send(cfg);
                foreach (var mod in snap.ModuleConfigs) await Send(mod);
                foreach (var ch in snap.Channels) await Send(ch);
                // Only a generic single-stage client gets nodes in the same response; a phone app's
                // stage 1 (69420) must NOT include (other) node infos — those come in stage 2.
                if (wantConfigId != WANT_CONFIG_ONLY_CONFIG)
                    foreach (var ni in snap.Nodes) await Send(ni);
            }

            // Always echo the client's own wantConfigId — the physical node's ID is irrelevant here
            var cc = new FromRadio { ConfigCompleteId = wantConfigId };
            await client.SendAsync(BuildFrame(cc.ToByteArray()), ct);

            int chCount = snap?.Channels.Count ?? 0;
            int nodeCount = snap?.Nodes.Count ?? 0;
            Log($"Client {client.Id}: config replay done (nonce={wantConfigId}, {stage}; snapshot has {chCount} ch, {nodeCount} nodes)");
            if (snap is not { IsReady: true })
                Log($"Client {client.Id}: WARNING device config snapshot not ready — snapshot has {chCount} ch / {nodeCount} nodes. " +
                    "Reconnect the physical device so the Virtual Node can capture its full config.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log($"Client {client.Id} replay error: {ex.Message}");
        }
    }

    private async Task ProcessSendQueueAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var frame in _toPhysicalQueue.Reader.ReadAllAsync(ct))
            {
                try
                {
                    await _physicalConnection.WriteAsync(frame);
                    await Task.Delay(10, ct);
                }
                catch (Exception ex)
                {
                    Log($"Forward to physical node failed: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void BroadcastToClients(byte[] frame)
    {
        List<VnClient> snapshot;
        lock (_clientsLock)
            snapshot = [.. _clients.Values];

        foreach (var client in snapshot)
            _ = client.SendAsync(frame, CancellationToken.None);
    }

    private void BroadcastToClientsExcept(string excludeId, byte[] frame)
    {
        List<VnClient> snapshot;
        lock (_clientsLock)
            snapshot = _clients.Values.Where(c => c.Id != excludeId).ToList();

        foreach (var client in snapshot)
            _ = client.SendAsync(frame, CancellationToken.None);
    }

    private void RemoveClient(string id)
    {
        lock (_clientsLock)
        {
            if (_clients.TryGetValue(id, out var c))
            {
                c.Dispose();
                _clients.Remove(id);
            }
        }
        Log($"Client {id} disconnected");
        NotifyClientCount();
    }

    private void NotifyClientCount()
    {
        int count;
        lock (_clientsLock) count = _clients.Count;
        ClientCountChanged?.Invoke(this, count);
    }

    public List<(string Id, string Ip)> GetConnectedClients()
    {
        lock (_clientsLock)
            return _clients.Values.Select(c => (c.Id, c.RemoteIp)).ToList();
    }

    private static byte[] BuildFrame(byte[] payload)
    {
        var frame = new byte[4 + payload.Length];
        frame[0] = START1;
        frame[1] = START2;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    private void Log(string msg)
    {
        Logger.WriteLine($"[VirtualNode] {msg}");
        LogMessage?.Invoke(this, msg);
    }

    public void Dispose() => Stop();

    private sealed class VnClient : IDisposable
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private uint _lastConfigId;
        private DateTime _lastConfigAt = DateTime.MinValue;

        public string Id { get; }
        public TcpClient TcpClient { get; }
        public string RemoteIp { get; }

        public VnClient(string id, TcpClient tcpClient)
        {
            Id = id;
            TcpClient = tcpClient;
            RemoteIp = ((IPEndPoint?)tcpClient.Client.RemoteEndPoint)?.Address.ToString() ?? "?";
        }

        public bool IsDuplicateConfigRequest(uint configId)
        {
            var now = DateTime.UtcNow;
            if (configId == _lastConfigId && (now - _lastConfigAt).TotalSeconds < 5)
                return true;
            _lastConfigId = configId;
            _lastConfigAt = now;
            return false;
        }

        public async Task SendAsync(byte[] frame, CancellationToken ct)
        {
            if (!TcpClient.Connected) return;
            await _sendLock.WaitAsync(ct);
            try
            {
                await TcpClient.GetStream().WriteAsync(frame, ct);
            }
            catch { }
            finally
            {
                _sendLock.Release();
            }
        }

        public void Dispose()
        {
            try { TcpClient.Close(); } catch { }
        }
    }
}

/// <summary>
/// Immutable snapshot of a physical device's config/node set, framed (0x94 0xC3 +
/// length) and ready for Virtual Node replay. Produced by MeshtasticProtocolService
/// (transport-agnostic: serial, BLE and TCP) and consumed by VirtualNodeService, so
/// a client connecting at any time — including long after init or when the Virtual
/// Node is enabled late — receives the complete state.
/// </summary>
public sealed class VirtualNodeSnapshot
{
    public byte[]? MyInfo { get; init; }
    public byte[]? Metadata { get; init; }
    public IReadOnlyList<byte[]> Configs { get; init; } = System.Array.Empty<byte[]>();
    public IReadOnlyList<byte[]> ModuleConfigs { get; init; } = System.Array.Empty<byte[]>();
    public IReadOnlyList<byte[]> Channels { get; init; } = System.Array.Empty<byte[]>();
    public IReadOnlyList<byte[]> Nodes { get; init; } = System.Array.Empty<byte[]>();
    public bool IsReady { get; init; }
}
