using System.Globalization;
using Google.Protobuf;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>A Store &amp; Forward server the client knows: a node that announced itself with a heartbeat or
/// answered a request.</summary>
/// <param name="NodeId">The server node.</param>
/// <param name="Channel">Channel index its announcement was decoded on.</param>
/// <param name="LastHeardUtc">When it was last heard as a server.</param>
public sealed record StoreForwardServer(uint NodeId, uint Channel, DateTime LastHeardUtc);

/// <summary>Outcome of <see cref="MeshtasticProtocolService.RequestStoreForwardHistoryAsync"/>.</summary>
public enum StoreForwardRequestResult
{
    /// <summary>The request was handed to the node.</summary>
    Sent,
    /// <summary>No node connected (or the connection is closing).</summary>
    NotConnected,
    /// <summary>No server named and none heard in the last days.</summary>
    NoServerKnown,
    /// <summary>Automatic request only: Store &amp; Forward is switched off on our node.</summary>
    ModuleOff,
    /// <summary>Automatic request only: our own node is a server; it hands its history over by itself.</summary>
    OwnNodeIsServer,
    /// <summary>Automatic request only: our primary channel is the public default channel, on which a server
    /// refuses history ("S&amp;F not permitted on the public channel").</summary>
    PublicChannel,
    /// <summary>Automatic request only: the last request is only minutes old.</summary>
    TooSoon,
    /// <summary>Sending failed.</summary>
    Failed,
}

/// <summary>
/// Store &amp; Forward history. The client showed texts a server replayed, but never asked a server for its
/// history: after a night offline nothing came unless somebody else triggered it.
/// <para>What the firmware does (StoreForwardModule.cpp): a server answers CLIENT_HISTORY from ANOTHER node
/// with ROUTER_HISTORY (how many messages follow) and then replays the texts one by one; it uses the window
/// (minutes) of the request and keeps its own mark of what each client already got. A request that comes
/// from the node itself is ignored (<c>!isFromUs</c>), so a request addressed to our own node, as the
/// Android app sends it, asks nobody. The request therefore goes to the server: the node heard with a
/// heartbeat, or the one the user names.</para>
/// </summary>
public partial class MeshtasticProtocolService
{
    private readonly object _sfLock = new();
    private StoreForwardServer? _sfServer;       // guarded by _sfLock
    private bool _sfServerLoaded;                // the stored server was looked up for this session
    private DateTime _sfServerStoredUtc;         // last time the server was written to the database

    /// <summary>Android's defaults when the module configuration names none (HistoryManagerImpl).</summary>
    public const uint DefaultHistoryWindowMinutes = 60 * 24;
    public const uint DefaultHistoryMaxMessages = 100;

    /// <summary>The automatic request after connecting is skipped when the last request is younger: a link
    /// that reconnects every few minutes must not ask the server each time.</summary>
    public static readonly TimeSpan StoreForwardAutoRequestGap = TimeSpan.FromMinutes(10);

    /// <summary>How long a server heard earlier is still asked without having been heard again.</summary>
    public static readonly TimeSpan StoreForwardServerMemory = TimeSpan.FromDays(7);

    /// <summary>Pause between the end of the handshake and the automatic history request.</summary>
    public TimeSpan StoreForwardAutoDelay { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>A Store &amp; Forward server was heard for the first time in this session (or another one
    /// took its place).</summary>
    public event EventHandler<StoreForwardServer>? StoreForwardServerHeard;

    /// <summary>A server answered a history request: it will replay this many messages of the last
    /// <c>WindowMinutes</c> minutes. 0 messages = nothing new.</summary>
    public event EventHandler<(uint ServerId, uint Messages, uint WindowMinutes)>? StoreForwardHistoryAnnounced;

    private static bool IsStoreForwardServerMessage(StoreAndForward.Types.RequestResponse rr) => rr is
        StoreAndForward.Types.RequestResponse.RouterHeartbeat or
        StoreAndForward.Types.RequestResponse.RouterHistory or
        StoreAndForward.Types.RequestResponse.RouterStats or
        StoreAndForward.Types.RequestResponse.RouterPong or
        StoreAndForward.Types.RequestResponse.RouterPing or
        StoreAndForward.Types.RequestResponse.RouterBusy or
        StoreAndForward.Types.RequestResponse.RouterError;

    private string SfKey(string what) => $"sf_{what}:{_myNodeId:x8}";

    private static DateTime? ParseUnixUtc(string? text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long unix) && unix > 0
            ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime : null;

    private static string UnixText(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Every Store &amp; Forward packet passes here before the replay handling. A heartbeat, a history
    /// summary or another answer of a server tells us who the server is (the replayed texts do not: they
    /// travel under the number of their original author). A history summary also ends the wait: from that
    /// moment on the history up to now counts as fetched.
    /// </summary>
    private void NoteStoreForwardPacket(MeshPacket packet, StoreAndForward sf)
    {
        if (packet.From == 0 || _myNodeId == 0 || packet.From == _myNodeId) return;
        if (!IsStoreForwardServerMessage(sf.Rr)) return;

        var now = DateTime.UtcNow;
        var server = new StoreForwardServer(packet.From, packet.Channel <= 7 ? packet.Channel : 0, now);
        bool isNewServer, store;
        lock (_sfLock)
        {
            isNewServer = _sfServer?.NodeId != server.NodeId;
            _sfServer = server;
            _sfServerLoaded = true;
            store = isNewServer || now - _sfServerStoredUtc > TimeSpan.FromMinutes(10);
            if (store) _sfServerStoredUtc = now;
        }
        if (store)
        {
            try { _db?.SetMetaValue(SfKey("server"), $"{server.NodeId}|{server.Channel}|{UnixText(now)}"); }
            catch (Exception ex) { Logger.Error($"[S&F] could not store the server: {ex.Message}"); }
        }
        if (isNewServer)
        {
            Logger.Info($"[S&F] server !{server.NodeId:x8} heard ({sf.Rr}, channel {server.Channel})");
            try { StoreForwardServerHeard?.Invoke(this, server); }
            catch (Exception ex) { Logger.Error($"StoreForwardServerHeard handler failed: {ex.Message}"); }
        }

        if (sf.Rr == StoreAndForward.Types.RequestResponse.RouterHistory
            && sf.VariantCase == StoreAndForward.VariantOneofCase.History)
        {
            // The server reports its window in milliseconds (StoreForwardModule::historySend).
            uint windowMinutes = sf.History.Window / 60000;
            Logger.Info($"[S&F] server !{packet.From:x8} replays {sf.History.HistoryMessages} message(s) " +
                        $"of the last {windowMinutes} min");
            try
            {
                _db?.SetMetaValue(SfKey("last_history"), UnixText(now));
                _db?.SetMetaValue(SfKey("marker") + $":{packet.From:x8}", sf.History.LastRequest.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception ex) { Logger.Error($"[S&F] could not store the history mark: {ex.Message}"); }
            try { StoreForwardHistoryAnnounced?.Invoke(this, (packet.From, sf.History.HistoryMessages, windowMinutes)); }
            catch (Exception ex) { Logger.Error($"StoreForwardHistoryAnnounced handler failed: {ex.Message}"); }
        }
        else if (sf.Rr is StoreAndForward.Types.RequestResponse.RouterBusy or StoreAndForward.Types.RequestResponse.RouterError)
        {
            Logger.Warn($"[S&F] server !{packet.From:x8} answered {sf.Rr}");
        }
    }

    /// <summary>The server the next history request goes to: the one heard in this session, else the one
    /// remembered for this node when it was heard within <see cref="StoreForwardServerMemory"/>. Null = none.</summary>
    public StoreForwardServer? GetStoreForwardServer()
    {
        lock (_sfLock)
        {
            if (_sfServer != null || _sfServerLoaded) return _sfServer;
        }
        StoreForwardServer? stored = null;
        if (_myNodeId != 0)
        {
            try
            {
                var parts = (_db?.GetMetaValue(SfKey("server")) ?? "").Split('|');
                if (parts.Length == 3 && uint.TryParse(parts[0], out uint id) && id != 0 && uint.TryParse(parts[1], out uint ch)
                    && ParseUnixUtc(parts[2]) is { } heard && DateTime.UtcNow - heard <= StoreForwardServerMemory)
                    stored = new StoreForwardServer(id, ch <= 7 ? ch : 0, heard);
            }
            catch (Exception ex) { Logger.Error($"[S&F] could not read the stored server: {ex.Message}"); }
        }
        lock (_sfLock)
        {
            if (_sfServer == null && _myNodeId != 0)
            {
                _sfServer = stored;
                _sfServerLoaded = true;
            }
            return _sfServer;
        }
    }

    /// <summary>When this node last asked a server for history (UTC), or null.</summary>
    public DateTime? GetLastStoreForwardRequestUtc()
    {
        if (_myNodeId == 0) return null;
        try { return ParseUnixUtc(_db?.GetMetaValue(SfKey("last_request"))); }
        catch { return null; }
    }

    /// <summary>When a server last answered a history request of this node (UTC), or null.</summary>
    public DateTime? GetLastStoreForwardHistoryUtc()
    {
        if (_myNodeId == 0) return null;
        try { return ParseUnixUtc(_db?.GetMetaValue(SfKey("last_history"))); }
        catch { return null; }
    }

    /// <summary>The request as it goes on the wire: CLIENT_HISTORY with the window in minutes, the number
    /// of messages wanted and the server's mark from its last summary (the firmware keeps that mark itself
    /// and uses only the window; the other two are sent as the Android app sends them).</summary>
    public static StoreAndForward BuildStoreForwardHistoryRequest(uint windowMinutes, uint maxMessages, uint lastRequestMark) => new()
    {
        Rr = StoreAndForward.Types.RequestResponse.ClientHistory,
        History = new StoreAndForward.Types.History
        {
            Window = windowMinutes,
            HistoryMessages = maxMessages,
            LastRequest = lastRequestMark,
        },
    };

    /// <summary>Window to ask for, in minutes: the time since a server last delivered its history (plus a
    /// little overlap, duplicates are dropped), at least ten minutes, at most the configured window of the
    /// module or a day. Never asked before: the full window.</summary>
    public static uint HistoryWindowMinutes(DateTime? lastHistoryUtc, uint configuredWindowMinutes, DateTime nowUtc)
    {
        uint cap = configuredWindowMinutes > 0 ? configuredWindowMinutes : DefaultHistoryWindowMinutes;
        if (lastHistoryUtc is not { } last || last > nowUtc) return cap;
        double since = Math.Ceiling((nowUtc - last).TotalMinutes) + 5;
        return (uint)Math.Clamp(since, (double)Math.Min(10u, cap), (double)cap);
    }

    /// <summary>The public default channel in the firmware's sense (Channels::isDefaultChannel): the
    /// well-known default key and no name of its own.</summary>
    public static bool IsPublicDefaultChannel(Channel? channel, LoRaConfig? lora)
    {
        var psk = channel?.Settings?.Psk;
        if (psk == null || psk.Length != 1 || psk[0] != 1) return false;
        string name = channel!.Settings.Name ?? string.Empty;
        return name.Length == 0
            || (lora != null && string.Equals(name, lora.ModemPreset.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Asks a Store &amp; Forward server for the messages this node missed ("ask for history now").
    /// <paramref name="serverNodeId"/> 0 = the server heard last. The server answers with a summary
    /// (<see cref="StoreForwardHistoryAnnounced"/>) and replays the texts, which arrive as ordinary messages;
    /// one that is already in the chat is not shown twice. A request the node or the mesh refuses is reported
    /// through <see cref="RequestRefused"/> with the kind "StoreForwardHistory".
    /// </summary>
    public Task<StoreForwardRequestResult> RequestStoreForwardHistoryAsync(uint serverNodeId = 0) =>
        RequestStoreForwardHistoryAsync(serverNodeId, automatic: false);

    private async Task<StoreForwardRequestResult> RequestStoreForwardHistoryAsync(uint serverNodeId, bool automatic)
    {
        if (_myNodeId == 0 || _isDisconnecting) return StoreForwardRequestResult.NotConnected;

        var config = SnapshotModuleConfig(ModuleConfig.PayloadVariantOneofCase.StoreForward)?.StoreForward;
        var now = DateTime.UtcNow;
        if (automatic)
        {
            if (config is not { Enabled: true }) return StoreForwardRequestResult.ModuleOff;
            var role = GetSnapshotConfig(Config.PayloadVariantOneofCase.Device)?.Device?.Role;
            if (config.IsServer || role is Role.Router or Role.RouterLate) return StoreForwardRequestResult.OwnNodeIsServer;
            if (GetLastStoreForwardRequestUtc() is { } lastAsked && lastAsked <= now && now - lastAsked < StoreForwardAutoRequestGap)
                return StoreForwardRequestResult.TooSoon;
        }

        uint channel = 0;
        if (serverNodeId == 0)
        {
            if (GetStoreForwardServer() is not { } known) return StoreForwardRequestResult.NoServerKnown;
            serverNodeId = known.NodeId;
            channel = known.Channel;
        }
        else
        {
            lock (_pendingPkiLock) { if (_lastGoodChannel.TryGetValue(serverNodeId, out var good)) channel = good; }
        }
        if (serverNodeId == _myNodeId) return StoreForwardRequestResult.OwnNodeIsServer;

        if (automatic)
        {
            Channel? primary;
            LoRaConfig? lora;
            lock (_dataLock)
            {
                primary = _tempChannels.FirstOrDefault(c => c.Role == ChannelRole.Primary);
                lora = _currentLoRaConfig;
            }
            if (IsPublicDefaultChannel(primary, lora)) return StoreForwardRequestResult.PublicChannel;
        }

        uint mark = 0;
        try { uint.TryParse(_db?.GetMetaValue(SfKey("marker") + $":{serverNodeId:x8}"), out mark); } catch { /* optional */ }
        uint window = HistoryWindowMinutes(GetLastStoreForwardHistoryUtc(), config?.HistoryReturnWindow ?? 0, now);
        uint max = config is { HistoryReturnMax: > 0 } ? config.HistoryReturnMax : DefaultHistoryMaxMessages;

        try
        {
            var packet = new MeshPacket
            {
                From = _myNodeId,
                To = serverNodeId,
                Channel = channel,
                Decoded = new Data
                {
                    Portnum = PortNum.StoreForwardApp,
                    Payload = BuildStoreForwardHistoryRequest(window, max, mark).ToByteString(),
                },
                Id = NewPacketId(),
                // The answer is the history itself; the ack tells us the server got the request at all.
                WantAck = true,
                HopLimit = OutgoingHopLimit(),
            };
            // Asked for by the user: a refusal is reported. The automatic request after connecting stays
            // quiet (a server out of reach would raise a notice at every connect); its NAK is in the log.
            if (!automatic) TrackRequest(packet.Id, serverNodeId, "StoreForwardHistory");
            await SendToRadioAsync(new ToRadio { Packet = packet });
            try { _db?.SetMetaValue(SfKey("last_request"), UnixText(now)); }
            catch (Exception ex) { Logger.Error($"[S&F] could not store the request time: {ex.Message}"); }
            Logger.Info($"[S&F] history request sent to !{serverNodeId:x8} (window {window} min, up to {max} messages, " +
                        $"channel {channel}{(automatic ? ", after connecting" : "")})");
            return StoreForwardRequestResult.Sent;
        }
        catch (Exception ex)
        {
            Logger.Error($"[S&F] history request to !{serverNodeId:x8} failed: {ex.Message}");
            return StoreForwardRequestResult.Failed;
        }
    }

    /// <summary>After the handshake: ask the known server for history when Store &amp; Forward is on at our
    /// node. Runs on its own, a little later, so it does not get into the way of the first requests.</summary>
    private void ScheduleStoreForwardHistoryRequest()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                if (StoreForwardAutoDelay > TimeSpan.Zero) await Task.Delay(StoreForwardAutoDelay);
                if (_isDisconnecting) return;
                var result = await RequestStoreForwardHistoryAsync(0, automatic: true);
                if (result != StoreForwardRequestResult.Sent)
                    Logger.Debug($"[S&F] no history request after connecting: {result}");
            }
            catch (Exception ex)
            {
                Logger.Error($"[S&F] automatic history request failed: {ex.Message}");
            }
        });
    }
}
