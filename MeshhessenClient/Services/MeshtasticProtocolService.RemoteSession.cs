using Google.Protobuf;
using MeshhessenClient.Models;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>How a remote admin read ended: the answer, a refusal with its reason, or nothing.</summary>
public readonly record struct RemoteAdminReply(AdminMessage? Message, Routing.Types.Error? Error, bool Cancelled = false)
{
    public bool IsAnswer => Message != null;
    public bool IsRefused => Message == null && Error != null;
    public bool TimedOut => Message == null && Error == null && !Cancelled;
}

/// <summary>
/// Remote administration on the wire: which answer belongs to which request, and how old the session passkey
/// of a target is. The operations on top of this live in <see cref="RemoteAdminSession"/>.
///
/// Passkey rules of the firmware (<c>AdminModule::setPassKey</c> / <c>checkPassKey</c>): every answer to a
/// get carries the passkey; a new one is made when the current one is older than 150 s, otherwise the same
/// one is handed out again WITHOUT restarting its clock; a write is accepted for 300 s after the key was
/// made. So the moment a key was made cannot be seen from outside: a key that arrives may already be up to
/// 150 s old (made for an earlier answer, also one to another admin or to this client before a reconnect).
/// What IS certain: a key that arrived at time t is good until t + 150 s. The client therefore counts from
/// the last answer that carried the key and renews well before those 150 s are over.
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>What the firmware guarantees for a passkey after an answer that carried it.</summary>
    public static readonly TimeSpan RemoteSessionGuaranteed = TimeSpan.FromSeconds(150);

    /// <summary>Oldest passkey a single action (reboot, shutdown, favourite …) goes out with.</summary>
    public static readonly TimeSpan RemoteSessionMaxAge = TimeSpan.FromSeconds(120);

    /// <summary>Oldest passkey a save starts with: begin, every section and the commit must all arrive within
    /// what is left.</summary>
    public static readonly TimeSpan RemoteSessionMaxAgeForSave = TimeSpan.FromSeconds(60);

    /// <summary>The clock the passkey age is measured with (tests move it).</summary>
    public Func<DateTime> RemoteAdminClock { get; set; } = () => DateTime.UtcNow;

    // all guarded by _dataLock
    private readonly Dictionary<uint, DateTime> _remoteSessionSeen = new();
    private readonly Dictionary<uint, AdminMessage> _remoteRequestSent = new();
    private readonly Dictionary<uint, Routing.Types.Error> _remoteNakByReqId = new();
    private readonly HashSet<uint> _remoteCancelled = new();

    /// <summary>Remembers a request that waits for its answer. Call with <c>_dataLock</c> held.</summary>
    private void RegisterRemoteRequest(uint reqId, uint destNodeId, AdminMessage request, TaskCompletionSource<AdminMessage> tcs)
    {
        _pendingRemoteByReqId[reqId] = (destNodeId, tcs);
        _remoteRequestSent[reqId] = request;
    }

    /// <summary>Forgets a request (answered, refused, timed out, or its send threw) and hands back the reason
    /// of a refusal and whether it was withdrawn.</summary>
    private (Routing.Types.Error? Nak, bool Cancelled) ForgetRemoteRequest(uint reqId)
    {
        lock (_dataLock)
        {
            _pendingRemoteByReqId.Remove(reqId);
            _remoteRequestSent.Remove(reqId);
            Routing.Types.Error? nak = _remoteNakByReqId.Remove(reqId, out var error) ? error : null;
            return (nak, _remoteCancelled.Remove(reqId));
        }
    }

    /// <summary>How many remote admin requests wait for an answer (for tests and diagnosis).</summary>
    public int PendingRemoteAdminRequests
    {
        get { lock (_dataLock) { return _pendingRemoteByReqId.Count; } }
    }

    /// <summary>True for the variants the firmware sends as an answer (<c>AdminModule::messageIsResponse</c>:
    /// every <c>get_…_response</c>).</summary>
    public static bool IsRemoteAdminAnswer(AdminMessage message) =>
        message.PayloadVariantCase.ToString().EndsWith("Response", StringComparison.Ordinal);

    /// <summary>Does <paramref name="answer"/> answer <paramref name="request"/>? The firmware answers
    /// <c>get_x_request</c> with <c>get_x_response</c>; for a configuration section the section inside must be
    /// the one that was asked for.</summary>
    public static bool AnswersRemoteRequest(AdminMessage request, AdminMessage answer)
    {
        if (!IsRemoteAdminAnswer(answer)) return false;
        string asked = request.PayloadVariantCase.ToString();
        if (!asked.EndsWith("Request", StringComparison.Ordinal)) return true;   // not a get we know: any answer
        if (answer.PayloadVariantCase.ToString() != asked[..^"Request".Length] + "Response") return false;

        return answer.PayloadVariantCase switch
        {
            AdminMessage.PayloadVariantOneofCase.GetConfigResponse =>
                SectionMatches(request.GetConfigRequest.ToString(), answer.GetConfigResponse.PayloadVariantCase.ToString(),
                    Enum.GetNames<Config.PayloadVariantOneofCase>()),
            AdminMessage.PayloadVariantOneofCase.GetModuleConfigResponse =>
                SectionMatches(request.GetModuleConfigRequest.ToString(), answer.GetModuleConfigResponse.PayloadVariantCase.ToString(),
                    Enum.GetNames<ModuleConfig.PayloadVariantOneofCase>()),
            _ => true,
        };
    }

    /// <summary>"LoraConfig" asked, "Lora" answered. A type this client cannot name a section for (a number,
    /// or a name without a section of that name) and an answer without a section pass: the request id
    /// already ties the two together.</summary>
    private static bool SectionMatches(string askedType, string answeredSection, string[] sections)
    {
        string asked = RemoteSectionName(askedType);
        string got = RemoteSectionName(answeredSection);
        if (got == "none" || !sections.Any(s => RemoteSectionName(s) == asked)) return true;
        return asked == got;
    }

    /// <summary>The name of the section a ConfigType / ModuleConfigType asks for, in the spelling of the
    /// answer's section ("LoraConfig" and "Lora" both give "lora").</summary>
    public static string RemoteSectionName(string name)
    {
        string s = name.Replace("_", string.Empty).ToLowerInvariant();
        if (s.EndsWith("config", StringComparison.Ordinal)) s = s[..^"config".Length];
        return s switch
        {
            "extnotif" => "externalnotification",
            "cannedmsg" => "cannedmessage",
            _ => s,
        };
    }

    /// <summary>An admin packet from another node came in. It completes a waiting request only when it is an
    /// answer, carries the id of that request, comes from the node the request went to and is the kind of
    /// answer that was asked for. Everything else is logged and dropped: a late answer to a request that
    /// timed out, an answer nobody asked for, an admin request or write that node sent to us. Only an answer
    /// that passed sets the session passkey of that node.</summary>
    private void CompleteRemoteAdminRequest(MeshPacket packet, Data data, AdminMessage adminMsg)
    {
        TaskCompletionSource<AdminMessage>? tcs = null;
        string? dropped = null;
        lock (_dataLock)
        {
            if (!IsRemoteAdminAnswer(adminMsg))
                dropped = "not an answer";
            else if (data.RequestId == 0 || !_pendingRemoteByReqId.TryGetValue(data.RequestId, out var pending))
                dropped = "no request with that id is waiting (late or unasked)";
            else if (pending.NodeId != packet.From)
                dropped = $"the request went to !{pending.NodeId:x8}";
            else if (_remoteRequestSent.TryGetValue(data.RequestId, out var request) && !AnswersRemoteRequest(request, adminMsg))
                dropped = $"not the answer to {request.PayloadVariantCase}";
            else
            {
                if (adminMsg.SessionPasskey is { Length: > 0 } passkey)
                {
                    _remoteSessionKeys[packet.From] = passkey.ToByteArray();
                    _remoteSessionSeen[packet.From] = RemoteAdminClock();
                }
                _pendingRemoteByReqId.Remove(data.RequestId);
                _remoteRequestSent.Remove(data.RequestId);
                tcs = pending.Tcs;
            }
        }
        if (dropped != null)
            Logger.Info($"[RemoteAdmin] {adminMsg.PayloadVariantCase} from !{packet.From:x8} for request {data.RequestId:x8} dropped: {dropped}");
        else
            tcs!.TrySetResult(adminMsg);
    }

    /// <summary>Ends every request that waits for <paramref name="destNodeId"/> (0: for any node) at once,
    /// without an answer: the connection they went out on is gone.</summary>
    public int CancelRemoteAdminRequests(uint destNodeId = 0)
    {
        var ended = new List<TaskCompletionSource<AdminMessage>>();
        lock (_dataLock)
        {
            foreach (var (reqId, pending) in _pendingRemoteByReqId.ToList())
            {
                if (destNodeId != 0 && pending.NodeId != destNodeId) continue;
                _pendingRemoteByReqId.Remove(reqId);
                _remoteRequestSent.Remove(reqId);
                _remoteCancelled.Add(reqId);
                ended.Add(pending.Tcs);
            }
        }
        foreach (var tcs in ended) tcs.TrySetResult(null!);
        return ended.Count;
    }

    /// <summary>Time since the last answer of <paramref name="destNodeId"/> that carried its session passkey,
    /// or null when we hold none.</summary>
    public TimeSpan? GetRemoteSessionAge(uint destNodeId)
    {
        lock (_dataLock)
        {
            if (!_remoteSessionKeys.TryGetValue(destNodeId, out var key) || key.Length == 0) return null;
            return _remoteSessionSeen.TryGetValue(destNodeId, out var seen) ? RemoteAdminClock() - seen : TimeSpan.MaxValue;
        }
    }

    /// <summary>The add_contact message for <paramref name="contactNodeId"/>, or null when we hold no public
    /// key for it (a contact without a key must never be sent, see <see cref="SendRemoteAddContactAsync"/>).</summary>
    public AdminMessage? BuildAddContactMessage(uint contactNodeId) =>
        BuildSharedContact(contactNodeId) is { } contact ? new AdminMessage { AddContact = contact } : null;

    /// <summary>Like <see cref="SendRemoteAdminWriteTrackedAsync(uint, AdminMessage, TimeSpan)"/>, but the wait
    /// for the target's answer ends at once when <paramref name="cancel"/> fires (the connection is gone), and
    /// a send that throws leaves no listener behind.</summary>
    public async Task<Task<AckOutcome>> SendRemoteAdminWriteTrackedAsync(
        uint destNodeId, AdminMessage adminMsg, TimeSpan timeout, CancellationToken cancel)
    {
        uint id = NewPacketId();
        var tcs = new TaskCompletionSource<AckOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool relayed = false;
        void Handler(object? s, DeliveryUpdate e)
        {
            if (e.PacketId != id) return;
            if (e.IsAck)
            {
                // only the target's own answer counts, not the implicit ack our node mints for a relay
                if (e.FromId == destNodeId) tcs.TrySetResult(new AckOutcome(true, Routing.Types.Error.None));
                else relayed = true;
            }
            else if (!(relayed && e.Error == Routing.Types.Error.MaxRetransmit))
                tcs.TrySetResult(new AckOutcome(false, e.Error));
        }

        async Task<AckOutcome> Wait()
        {
            try
            {
                var done = await Task.WhenAny(tcs.Task, Task.Delay(timeout, cancel));
                return done == tcs.Task ? tcs.Task.Result : new AckOutcome(null, Routing.Types.Error.None);
            }
            finally
            {
                MessageDeliveryUpdated -= Handler;
            }
        }

        MessageDeliveryUpdated += Handler;
        try
        {
            await SendRemoteAdminWriteAsync(destNodeId, adminMsg, id);
        }
        catch
        {
            MessageDeliveryUpdated -= Handler;
            throw;
        }
        return Wait();
    }
}
