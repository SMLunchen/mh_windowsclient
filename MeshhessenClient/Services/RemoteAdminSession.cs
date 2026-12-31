using MeshhessenClient.Models;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>Why a remote read or write did not go through.</summary>
public enum RemoteFailure
{
    None,
    /// <summary>Nothing came within the timeout.</summary>
    Timeout,
    /// <summary>The target, a relay or our own node refused; the routing error says why.</summary>
    Refused,
    /// <summary>The client is not connected to its own node (any more).</summary>
    NotConnected,
    /// <summary>The packet could not be handed to our own node; the detail holds the message.</summary>
    SendFailed,
}

/// <summary>The answer to a remote read, or why there is none.</summary>
public readonly record struct RemoteRead<T>(T? Value, RemoteFailure Failure,
    Routing.Types.Error Error = Routing.Types.Error.None, string? Detail = null) where T : class
{
    public bool Ok => Failure == RemoteFailure.None && Value != null;

    public RemoteRead<TOther> As<TOther>(TOther? value) where TOther : class =>
        new(value, value == null && Failure == RemoteFailure.None ? RemoteFailure.Timeout : Failure, Error, Detail);
}

public enum RemoteSessionState
{
    /// <summary>The passkey we hold is young enough, nothing was sent.</summary>
    Fresh,
    /// <summary>A new answer of the target came in, with its current passkey.</summary>
    Renewed,
    /// <summary>The request for a passkey failed, <see cref="RemoteSessionResult.Failure"/> says how.</summary>
    Failed,
}

public readonly record struct RemoteSessionResult(RemoteSessionState State,
    RemoteFailure Failure = RemoteFailure.None, Routing.Types.Error Error = Routing.Types.Error.None, string? Detail = null)
{
    public bool Ok => State is RemoteSessionState.Fresh or RemoteSessionState.Renewed;
}

public enum RemoteWriteState
{
    /// <summary>Nothing was sent (the step was never reached).</summary>
    None,
    /// <summary>The target acknowledged the write.</summary>
    Acknowledged,
    /// <summary>The target, a relay or our own node refused it; the routing error says why.</summary>
    Refused,
    /// <summary>Sent, but no answer came from the target within the timeout.</summary>
    NoAnswer,
    /// <summary>Not sent: no session passkey could be fetched (<see cref="RemoteWriteResult.Session"/>).</summary>
    NoSession,
    /// <summary>Not sent: the client is not connected to its own node (any more).</summary>
    NotConnected,
    /// <summary>The packet could not be handed to our own node; the detail holds the message.</summary>
    SendFailed,
}

/// <summary>What is known about one remote write.</summary>
public readonly record struct RemoteWriteResult(RemoteWriteState State,
    Routing.Types.Error Error = Routing.Types.Error.None, RemoteSessionResult Session = default, string? Detail = null)
{
    public bool IsAcknowledged => State == RemoteWriteState.Acknowledged;

    public static RemoteWriteResult From(AckOutcome outcome) =>
        outcome.IsAck ? new(RemoteWriteState.Acknowledged)
        : outcome.IsNak ? new(RemoteWriteState.Refused, outcome.Error)
        : new(RemoteWriteState.NoAnswer);
}

/// <summary>One write of a remote save: the name of its part (a string key) and the complete message.</summary>
public sealed record RemoteWrite(string Label, AdminMessage Message);

public enum RemoteSaveStage
{
    /// <summary>The list was empty: no begin, no commit, nothing sent.</summary>
    NothingToWrite,
    /// <summary>Not connected to our own node, nothing sent.</summary>
    NotConnected,
    /// <summary>No session passkey could be fetched, nothing was written.</summary>
    SessionFailed,
    /// <summary>The target refused begin_edit_settings, nothing was written.</summary>
    BeginRefused,
    /// <summary>The target did not answer begin_edit_settings, nothing else was sent.</summary>
    BeginUnanswered,
    /// <summary>Begin, every write and the commit went out; the results say what the target answered.</summary>
    Written,
    /// <summary>The connection went away before the commit was sent. Firmware from 2.8 saves what arrived of
    /// an edit that is never committed after 60 s, without a restart (<c>expireStaleEditTransaction</c>);
    /// older firmware keeps it in memory only, until its next restart.</summary>
    Interrupted,
    /// <summary>A packet could not be handed to our own node; the detail holds the message.</summary>
    SendFailed,
}

public sealed record RemoteSaveResult(
    RemoteSaveStage Stage,
    RemoteSessionResult Session,
    RemoteWriteResult Begin,
    IReadOnlyList<(RemoteWrite Write, RemoteWriteResult Result)> Writes,
    RemoteWriteResult Commit,
    string? Detail = null);

/// <summary>
/// Remote administration of ONE target node, below any window: the session passkey with its age and renewal,
/// reads that return the message or the reason there is none, writes that return what the target answered,
/// and a save of several sections inside begin/commit. Nothing here throws for a lost connection or a
/// refused packet: every operation returns its outcome.
///
/// The protocol service is replaced on every connect of the client; <see cref="Rebind"/> moves the session
/// to the new one and <see cref="NotifyDisconnected"/> parks it. Both end everything that still waits, and
/// operations started before return <see cref="RemoteFailure.NotConnected"/>.
/// </summary>
public sealed class RemoteAdminSession
{
    private MeshtasticProtocolService _svc;
    private CancellationTokenSource _cts = new();
    private bool _connected = true;
    /// <summary>A passkey that arrived before this moment may be from before a restart of the target.</summary>
    private DateTime _distrustPasskeysSeenBefore = DateTime.MinValue;

    /// <summary>How long after a write that restarts the target a passkey may still come from before the
    /// restart: the firmware restarts some seconds after the write (3 for a reboot, 7 after a save), and the
    /// write itself may have needed a few tries to get there.</summary>
    public static readonly TimeSpan RestartWindow = TimeSpan.FromSeconds(60);

    public RemoteAdminSession(MeshtasticProtocolService service, uint targetNodeId, int requestTimeoutMs = 30000)
    {
        _svc = service;
        TargetNodeId = targetNodeId;
        RequestTimeoutMs = requestTimeoutMs;
    }

    public uint TargetNodeId { get; }

    /// <summary>The protocol service of the current connection.</summary>
    public MeshtasticProtocolService Service => _svc;

    /// <summary>False between <see cref="NotifyDisconnected"/> and the next <see cref="Rebind"/>.</summary>
    public bool IsConnected => _connected;

    /// <summary>Counts up with every <see cref="Rebind"/> and <see cref="NotifyDisconnected"/>: what was read
    /// under an older number belongs to a connection that is gone.</summary>
    public int Generation { get; private set; }

    /// <summary>How long a read waits for its answer.</summary>
    public int RequestTimeoutMs { get; set; }

    /// <summary>The shortest time a write waits for the target's answer, whatever the read timeout is: a
    /// relayed answer takes its time.</summary>
    public TimeSpan MinAckTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>How long a write waits for the target's answer: the read timeout, at least <see cref="MinAckTimeout"/>.</summary>
    public TimeSpan AckTimeout => TimeSpan.FromMilliseconds(Math.Max(RequestTimeoutMs, MinAckTimeout.TotalMilliseconds));

    /// <summary>The target's metadata from the last <see cref="GetMetadataAsync"/> (firmware version,
    /// hardware, whether it can be shut down).</summary>
    public DeviceMetadata? Metadata { get; private set; }

    public string? FirmwareVersion => Metadata?.FirmwareVersion;

    /// <summary>Time since the last answer that carried the target's passkey; null when we hold none.</summary>
    public TimeSpan? PasskeyAge => _svc.GetRemoteSessionAge(TargetNodeId);

    /// <summary>The client connected again: continue on the new protocol service. Everything that waited on
    /// the old one ends, the passkey is forgotten (reads need none, the next write fetches one).</summary>
    public void Rebind(MeshtasticProtocolService service)
    {
        EndPending();
        _svc = service;
        _svc.ClearRemoteSessionKey(TargetNodeId);
        _connected = true;
        RaiseConnectionChanged();
    }

    /// <summary>The client lost its own node: end what waits, refuse what comes until <see cref="Rebind"/>.</summary>
    public void NotifyDisconnected()
    {
        EndPending();
        _connected = false;
        RaiseConnectionChanged();
    }

    /// <summary>Raised after <see cref="Rebind"/> and <see cref="NotifyDisconnected"/>, on the thread that
    /// called them: every window on this session then knows that what it read belongs to a connection that
    /// is gone. Nothing is sent from here.</summary>
    public event Action? ConnectionChanged;

    private void RaiseConnectionChanged()
    {
        try { ConnectionChanged?.Invoke(); }
        catch (Exception ex) { Logger.Warn($"[RemoteAdmin] a window could not follow the connection change: {ex.Message}"); }
    }

    /// <summary>Raised when a window has written settings to the target (<see cref="NotifyWritten"/>), with
    /// that window: every other window on this session then holds values that may be outdated.</summary>
    public event Action<object>? WrittenBy;

    /// <summary>A window says that it wrote settings to the target (acknowledged or not: the packets went
    /// out). Sends nothing.</summary>
    public void NotifyWritten(object source)
    {
        try { WrittenBy?.Invoke(source); }
        catch (Exception ex) { Logger.Warn($"[RemoteAdmin] a window could not follow a write: {ex.Message}"); }
    }

    // ── One operation at a time ──────────────────────────────────────────────

    private int _busy;

    /// <summary>True while one window on this session reads, saves or sends an action.</summary>
    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    /// <summary>Raised when an operation starts and when it ends.</summary>
    public event Action? BusyChanged;

    /// <summary>Takes the session for one operation (a read, a save, an action). False when another one is
    /// running: the remote administration window and the settings window opened from it share this gate, so
    /// the two never send at the same time and never wait for each other's answers.</summary>
    public bool TryBeginOperation()
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
        RaiseBusyChanged();
        return true;
    }

    public void EndOperation()
    {
        Volatile.Write(ref _busy, 0);
        RaiseBusyChanged();
    }

    private void RaiseBusyChanged()
    {
        try { BusyChanged?.Invoke(); }
        catch (Exception ex) { Logger.Warn($"[RemoteAdmin] a window could not follow the operation gate: {ex.Message}"); }
    }

    /// <summary>Drops the passkey, so the next write fetches a new one.</summary>
    public void ForgetPasskey() => _svc.ClearRemoteSessionKey(TargetNodeId);

    private void EndPending()
    {
        Generation++;
        var old = _cts;
        _cts = new CancellationTokenSource();
        try { old.Cancel(); } catch { /* listeners of a dead connection */ }
        try { _svc.CancelRemoteAdminRequests(TargetNodeId); } catch { /* best effort */ }
        try { _svc.ClearRemoteSessionKey(TargetNodeId); } catch { /* best effort */ }
    }

    // ── Reads ────────────────────────────────────────────────────────────────

    /// <summary>Any admin get: the answer that belongs to it, or why there is none.</summary>
    /// <param name="timeout">How long to wait; default <see cref="RequestTimeoutMs"/>.</param>
    public async Task<RemoteRead<AdminMessage>> RequestAsync(AdminMessage request, TimeSpan? timeout = null)
    {
        if (!_connected) return new(null, RemoteFailure.NotConnected);
        var svc = _svc;
        var token = _cts.Token;
        RemoteAdminReply reply;
        try
        {
            int waitMs = timeout is { } t && t > TimeSpan.Zero ? (int)Math.Min(t.TotalMilliseconds, int.MaxValue) : RequestTimeoutMs;
            reply = await svc.SendRemoteAdminRequestDetailedAsync(TargetNodeId, request, waitMs);
        }
        catch (Exception ex)
        {
            Logger.Warn($"[RemoteAdmin] {request.PayloadVariantCase} to !{TargetNodeId:x8} could not be sent: {ex.Message}");
            return new(null, token.IsCancellationRequested ? RemoteFailure.NotConnected : RemoteFailure.SendFailed, Detail: ex.Message);
        }
        if (token.IsCancellationRequested || reply.Cancelled) return new(null, RemoteFailure.NotConnected);
        if (reply.IsAnswer) return new(reply.Message, RemoteFailure.None);
        return reply.IsRefused
            ? new(null, RemoteFailure.Refused, reply.Error!.Value)
            : new(null, RemoteFailure.Timeout);
    }

    public async Task<RemoteRead<DeviceMetadata>> GetMetadataAsync()
    {
        var read = await RequestAsync(new AdminMessage { GetDeviceMetadataRequest = true });
        var meta = read.Value?.GetDeviceMetadataResponse;
        if (meta != null) Metadata = meta;
        return read.As(meta);
    }

    public async Task<RemoteRead<User>> GetOwnerAsync(TimeSpan? timeout = null)
    {
        var read = await RequestAsync(new AdminMessage { GetOwnerRequest = true }, timeout);
        return read.As(read.Value?.GetOwnerResponse);
    }

    /// <summary>One Config section (device, position, power, network, display, LoRa, Bluetooth, security).</summary>
    public async Task<RemoteRead<Config>> GetConfigAsync(AdminMessage.Types.ConfigType type, TimeSpan? timeout = null)
    {
        var read = await RequestAsync(new AdminMessage { GetConfigRequest = type }, timeout);
        return read.As(read.Value?.GetConfigResponse);
    }

    /// <summary>One ModuleConfig section (MQTT, serial, telemetry, Mesh Beacon …).</summary>
    public async Task<RemoteRead<ModuleConfig>> GetModuleConfigAsync(AdminMessage.Types.ModuleConfigType type, TimeSpan? timeout = null)
    {
        var read = await RequestAsync(new AdminMessage { GetModuleConfigRequest = type }, timeout);
        return read.As(read.Value?.GetModuleConfigResponse);
    }

    /// <summary>Channel <paramref name="index"/> (0 to 7). The request counts from 1 on the wire.</summary>
    public async Task<RemoteRead<Channel>> GetChannelAsync(int index, TimeSpan? timeout = null)
    {
        var read = await RequestAsync(new AdminMessage { GetChannelRequest = (uint)(index + 1) }, timeout);
        return read.As(read.Value?.GetChannelResponse);
    }

    // The three gets below are answered by the target for a remote request as for a local one
    // (AdminModule.cpp: all three are in messageIsRequest, so they need no passkey; ringtone and canned
    // messages go through handleAdminMessageForModule of their module). A build without the module answers
    // with a plain acknowledgement instead, which ends here as "no answer in time".

    /// <summary>The ringtone (RTTTL) of the external notification module.</summary>
    public async Task<RemoteRead<string>> GetRingtoneAsync(TimeSpan? timeout = null)
    {
        var read = await RequestAsync(new AdminMessage { GetRingtoneRequest = true }, timeout);
        return read.As(read.Value?.GetRingtoneResponse);
    }

    /// <summary>The canned messages, as the target stores them ("a|b|c").</summary>
    public async Task<RemoteRead<string>> GetCannedMessagesAsync(TimeSpan? timeout = null)
    {
        var read = await RequestAsync(new AdminMessage { GetCannedMessageModuleMessagesRequest = true }, timeout);
        return read.As(read.Value?.GetCannedMessageModuleMessagesResponse);
    }

    /// <summary>What the target says about its own Wi-Fi, Ethernet and MQTT connection.</summary>
    public async Task<RemoteRead<DeviceConnectionStatus>> GetConnectionStatusAsync(TimeSpan? timeout = null)
    {
        var read = await RequestAsync(new AdminMessage { GetDeviceConnectionStatusRequest = true }, timeout);
        return read.As(read.Value?.GetDeviceConnectionStatusResponse);
    }

    // ── Session passkey ──────────────────────────────────────────────────────

    /// <summary>Makes sure the passkey is younger than <paramref name="maxAge"/> (default
    /// <see cref="MeshtasticProtocolService.RemoteSessionMaxAge"/>): asks the target for its session key
    /// section when it is not, or when <paramref name="force"/> is set. A target that answers without a
    /// passkey (firmware before 2.5 has none) counts as renewed.</summary>
    public async Task<RemoteSessionResult> EnsureSessionAsync(TimeSpan? maxAge = null, bool force = false)
    {
        if (!_connected) return new(RemoteSessionState.Failed, RemoteFailure.NotConnected);
        var limit = maxAge ?? MeshtasticProtocolService.RemoteSessionMaxAge;
        var age = PasskeyAge;
        // A restart gives the target a new passkey. One that we got before the target can have restarted is
        // asked for again before every write: if the target is still up, it is the same and still good for
        // the write that follows at once; if it has restarted, it is the new one.
        bool beforeRestart = age is { } seenAgo && seenAgo != TimeSpan.MaxValue &&
                             _svc.RemoteAdminClock() - seenAgo < _distrustPasskeysSeenBefore;
        if (!force && !beforeRestart && age is { } a && a < limit) return new(RemoteSessionState.Fresh);

        Logger.Info($"[RemoteAdmin] session passkey for !{TargetNodeId:x8} " +
            (age is { } old && old != TimeSpan.MaxValue ? $"is {old.TotalSeconds:0} s old" : "is missing") +
            " — asking for a fresh one");
        var read = await RequestAsync(new AdminMessage { GetConfigRequest = (AdminMessage.Types.ConfigType)8 });   // SESSIONKEY_CONFIG
        return read.Failure == RemoteFailure.None
            ? new(RemoteSessionState.Renewed)
            : new(RemoteSessionState.Failed, read.Failure, read.Error, read.Detail);
    }

    // ── Writes ───────────────────────────────────────────────────────────────

    /// <summary>A single write (set, begin, commit, reboot, shutdown, reset, favourite): renews the passkey
    /// first when it is too old, waits for the target's answer, and when the target still calls the key bad
    /// (firmware from 2.8.3 says so) renews once more and sends again. Firmware before 2.8.3 acknowledges a
    /// write with a stale key and drops it, which is why the key is renewed BEFORE.</summary>
    public async Task<RemoteWriteResult> SendActionAsync(AdminMessage message, TimeSpan? ackTimeout = null, TimeSpan? maxPasskeyAge = null)
    {
        var session = await EnsureSessionAsync(maxPasskeyAge);
        if (!session.Ok) return NoSession(session);

        var result = await WriteAsync(message, ackTimeout ?? AckTimeout);
        if (result.State == RemoteWriteState.Refused && result.Error == Routing.Types.Error.AdminBadSessionKey)
        {
            Logger.Warn($"[RemoteAdmin] !{TargetNodeId:x8} refused the session passkey — fetching a fresh one and sending again");
            session = await EnsureSessionAsync(maxPasskeyAge, force: true);
            if (!session.Ok) return NoSession(session);
            result = await WriteAsync(message, ackTimeout ?? AckTimeout);
        }
        return result with { Session = session };
    }

    public Task<RemoteWriteResult> SetOwnerAsync(User owner) => SendActionAsync(new AdminMessage { SetOwner = owner });
    public Task<RemoteWriteResult> SetConfigAsync(Config config) => SendActionAsync(new AdminMessage { SetConfig = config });
    public Task<RemoteWriteResult> SetModuleConfigAsync(ModuleConfig config) => SendActionAsync(new AdminMessage { SetModuleConfig = config });
    public Task<RemoteWriteResult> SetChannelAsync(Channel channel) => SendActionAsync(new AdminMessage { SetChannel = channel });
    public Task<RemoteWriteResult> BeginEditAsync() => SendActionAsync(new AdminMessage { BeginEditSettings = true });
    public Task<RemoteWriteResult> CommitEditAsync() => SendActionAsync(new AdminMessage { CommitEditSettings = true });

    /// <summary>Puts a node into the target's node list (add_contact). Null when we hold no public key for
    /// that node: a contact without a key is never sent.</summary>
    public async Task<RemoteWriteResult?> AddContactAsync(uint contactNodeId, TimeSpan? ackTimeout = null)
    {
        var message = _svc.BuildAddContactMessage(contactNodeId);
        if (message == null)
        {
            Logger.Warn($"[RemoteAdmin] add_contact !{contactNodeId:x8} → !{TargetNodeId:x8} NOT sent: no public key known");
            return null;
        }
        return await SendActionAsync(message, ackTimeout);
    }

    /// <summary>Writes after which the target restarts, or may: a reboot, a shutdown, the resets, a commit,
    /// and a section written on its own (the firmware restarts for most of them).</summary>
    private static bool MayRestartTarget(AdminMessage message) => message.PayloadVariantCase is
        AdminMessage.PayloadVariantOneofCase.RebootSeconds or AdminMessage.PayloadVariantOneofCase.ShutdownSeconds or
        AdminMessage.PayloadVariantOneofCase.NodedbReset or AdminMessage.PayloadVariantOneofCase.FactoryResetConfig or
        AdminMessage.PayloadVariantOneofCase.FactoryResetDevice or AdminMessage.PayloadVariantOneofCase.CommitEditSettings or
        AdminMessage.PayloadVariantOneofCase.SetOwner or AdminMessage.PayloadVariantOneofCase.SetConfig or
        AdminMessage.PayloadVariantOneofCase.SetModuleConfig;

    private static RemoteWriteResult NoSession(RemoteSessionResult session) =>
        session.Failure == RemoteFailure.NotConnected
            ? new(RemoteWriteState.NotConnected, Session: session)
            : new(RemoteWriteState.NoSession, session.Error, session, session.Detail);

    /// <summary>One packet with the passkey we hold, and the target's answer to it.</summary>
    private async Task<RemoteWriteResult> WriteAsync(AdminMessage message, TimeSpan ackTimeout)
    {
        var pending = await StartWriteAsync(message, ackTimeout);
        return pending.Sent == null ? pending.Failed : await FinishAsync(pending.Sent, pending.Token);
    }

    private async Task<(Task<AckOutcome>? Sent, RemoteWriteResult Failed, CancellationToken Token)> StartWriteAsync(
        AdminMessage message, TimeSpan ackTimeout)
    {
        var token = _cts.Token;
        if (!_connected) return (null, new(RemoteWriteState.NotConnected), token);
        try
        {
            var sent = await _svc.SendRemoteAdminWriteTrackedAsync(TargetNodeId, message.Clone(), ackTimeout, token);
            if (MayRestartTarget(message)) _distrustPasskeysSeenBefore = _svc.RemoteAdminClock() + RestartWindow;
            return (sent, default, token);
        }
        catch (Exception ex)
        {
            Logger.Warn($"[RemoteAdmin] {message.PayloadVariantCase} to !{TargetNodeId:x8} could not be sent: {ex.Message}");
            return (null, token.IsCancellationRequested
                ? new(RemoteWriteState.NotConnected)
                : new(RemoteWriteState.SendFailed, Detail: ex.Message), token);
        }
    }

    private static async Task<RemoteWriteResult> FinishAsync(Task<AckOutcome> sent, CancellationToken token)
    {
        var outcome = await sent;
        return outcome.TimedOut && token.IsCancellationRequested
            ? new(RemoteWriteState.NotConnected)
            : RemoteWriteResult.From(outcome);
    }

    /// <summary>Writes a list of complete section messages inside begin/commit, the way the Android app
    /// installs several sections at once. An empty list sends nothing at all: a commit makes the target save
    /// and restart (firmware <c>AdminModule</c>, commit_edit_settings). The passkey is renewed first when it
    /// is older than <see cref="MeshtasticProtocolService.RemoteSessionMaxAgeForSave"/>. The begin is waited
    /// for: refused or unanswered, nothing else is sent. The writes then go out at a steady pace and are
    /// judged together after the commit.</summary>
    public async Task<RemoteSaveResult> SaveAsync(IReadOnlyList<RemoteWrite> writes, int paceMs = 200)
    {
        var none = new List<(RemoteWrite, RemoteWriteResult)>();
        var fresh = new RemoteSessionResult(RemoteSessionState.Fresh);
        if (writes.Count == 0)
            return new(RemoteSaveStage.NothingToWrite, fresh, default, none, default);
        if (!_connected)
            return new(RemoteSaveStage.NotConnected, fresh, default, none, default);

        var begin = await SendActionAsync(new AdminMessage { BeginEditSettings = true },
            maxPasskeyAge: MeshtasticProtocolService.RemoteSessionMaxAgeForSave);
        var session = begin.Session;
        switch (begin.State)
        {
            case RemoteWriteState.Acknowledged: break;
            case RemoteWriteState.NoSession: return new(RemoteSaveStage.SessionFailed, session, begin, none, default, begin.Detail);
            case RemoteWriteState.NotConnected: return new(RemoteSaveStage.NotConnected, session, begin, none, default);
            case RemoteWriteState.SendFailed: return new(RemoteSaveStage.SendFailed, session, begin, none, default, begin.Detail);
            case RemoteWriteState.Refused: return new(RemoteSaveStage.BeginRefused, session, begin, none, default);
            default: return new(RemoteSaveStage.BeginUnanswered, session, begin, none, default);
        }

        var sent = new List<(RemoteWrite Write, Task<AckOutcome> Outcome, CancellationToken Token)>();
        async Task<IReadOnlyList<(RemoteWrite, RemoteWriteResult)>> Collect()
        {
            var results = new List<(RemoteWrite, RemoteWriteResult)>();
            foreach (var (write, outcome, token) in sent)
                results.Add((write, await FinishAsync(outcome, token)));
            return results;
        }

        if (paceMs > 0) await Task.Delay(paceMs);
        foreach (var write in writes)
        {
            var pending = await StartWriteAsync(write.Message, AckTimeout);
            if (pending.Sent == null)
            {
                Logger.Warn($"[RemoteAdmin] save to !{TargetNodeId:x8} stopped after {sent.Count} of {writes.Count} parts, no commit sent");
                var stage = pending.Failed.State == RemoteWriteState.SendFailed ? RemoteSaveStage.SendFailed : RemoteSaveStage.Interrupted;
                return new(stage, session, begin, await Collect(), default, pending.Failed.Detail);
            }
            sent.Add((write, pending.Sent, pending.Token));
            if (paceMs > 0) await Task.Delay(paceMs);
        }

        var commit = await StartWriteAsync(new AdminMessage { CommitEditSettings = true }, AckTimeout);
        if (commit.Sent == null)
        {
            var stage = commit.Failed.State == RemoteWriteState.SendFailed ? RemoteSaveStage.SendFailed : RemoteSaveStage.Interrupted;
            return new(stage, session, begin, await Collect(), commit.Failed, commit.Failed.Detail);
        }
        var written = await Collect();
        var commitResult = await FinishAsync(commit.Sent, commit.Token);
        Logger.Info($"[RemoteAdmin] save to !{TargetNodeId:x8}: {written.Count(w => w.Item2.IsAcknowledged)} of {written.Count} parts acknowledged, " +
            $"{written.Count(w => w.Item2.State == RemoteWriteState.Refused)} refused, commit: {commitResult.State}");
        return new(RemoteSaveStage.Written, session, begin, written, commitResult);
    }
}
