using MeshhessenClient.Models;
using Meshtastic.Protobufs;
using NoticeType = Meshtastic.Protobufs.ClientNotification.Types.NotificationType;
using VerifyMessage = Meshtastic.Protobufs.KeyVerificationAdmin.Types.MessageType;

namespace MeshhessenClient.Services;

/// <summary>
/// Manual key verification (firmware KeyVerificationModule): the client drives the device's handshake with
/// AdminMessage.key_verification addressed to our own node and follows it through the notifications the
/// device sends back. The device does all the cryptography; nothing but the admin messages leaves the client.
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>A step of a key verification, ours or one another node started with us.</summary>
    public event EventHandler<KeyVerificationEvent>? KeyVerificationReceived;

    /// <summary>Maps a device notification to a handshake step; null when it is not part of one.</summary>
    public static KeyVerificationEvent? ToKeyVerificationEvent(ClientNotification cn)
    {
        switch (cn.PayloadVariantCase)
        {
            case ClientNotification.PayloadVariantOneofCase.KeyVerificationNumberInform:
            {
                var inform = cn.KeyVerificationNumberInform;
                return new KeyVerificationEvent(KeyVerificationStep.NumberInform, inform.Nonce,
                    inform.RemoteLongname ?? string.Empty, inform.SecurityNumber, false, null);
            }
            case ClientNotification.PayloadVariantOneofCase.KeyVerificationNumberRequest:
            {
                var request = cn.KeyVerificationNumberRequest;
                return new KeyVerificationEvent(KeyVerificationStep.NumberRequest, request.Nonce,
                    request.RemoteLongname ?? string.Empty, 0, true, null);
            }
            case ClientNotification.PayloadVariantOneofCase.KeyVerificationFinal:
            {
                var final = cn.KeyVerificationFinal;
                // The dedicated field wins once a firmware fills it. Otherwise only the responding side's
                // text carries this session's code: the initiating side formats its notice from a buffer
                // it never refreshed, so that text must not be trusted there.
                string? code = KeyVerificationCode.IsCode(final.VerificationCharacters)
                    ? final.VerificationCharacters
                    : final.IsSender ? null : KeyVerificationCode.FromNoticeText(cn.Message);
                return new KeyVerificationEvent(KeyVerificationStep.Final, final.Nonce,
                    final.RemoteLongname ?? string.Empty, 0, final.IsSender, code);
            }
        }
        return cn.Type == NoticeType.KeyVerificationLicensedUnavailable
            ? new KeyVerificationEvent(KeyVerificationStep.Unavailable, 0, string.Empty, 0, false, null)
            : null;
    }

    /// <summary>Raises <see cref="KeyVerificationReceived"/> for a handshake notification. Returns true when
    /// the dialog owns it, so it is not shown a second time as a generic device notice.</summary>
    private bool RouteKeyVerification(ClientNotification cn)
    {
        var step = ToKeyVerificationEvent(cn);
        if (step == null) return false;
        KeyVerificationReceived?.Invoke(this, step);
        return step.Step != KeyVerificationStep.Unavailable;
    }

    /// <summary>Asks our node to start a verification with <paramref name="remoteNode"/>. The device answers
    /// nothing by itself; the next sign of life is <see cref="KeyVerificationStep.NumberRequest"/> once the
    /// other node replied over the mesh.</summary>
    public Task StartKeyVerificationAsync(uint remoteNode) =>
        SendKeyVerificationAsync(new KeyVerificationAdmin
        {
            MessageType = VerifyMessage.InitiateVerification,
            RemoteNodenum = remoteNode,
        });

    /// <summary>Hands the security number the other node shows to our node. A wrong number is dropped
    /// silently by the firmware, the session stays open for another try.</summary>
    public Task ProvideSecurityNumberAsync(ulong nonce, uint securityNumber) =>
        SendKeyVerificationAsync(new KeyVerificationAdmin
        {
            MessageType = VerifyMessage.ProvideSecurityNumber,
            Nonce = nonce,
            SecurityNumber = securityNumber,
        });

    /// <summary>The user's verdict on the code comparison: accept marks the node's key as manually verified
    /// on the device, reject (also the cancel path at any point) ends the session.</summary>
    public Task FinishKeyVerificationAsync(ulong nonce, bool accept) =>
        SendKeyVerificationAsync(new KeyVerificationAdmin
        {
            MessageType = accept ? VerifyMessage.DoVerify : VerifyMessage.DoNotVerify,
            Nonce = nonce,
        });

    private async Task SendKeyVerificationAsync(KeyVerificationAdmin request)
    {
        Logger.WriteLine($"[KeyVerify] > {request.MessageType} remote=!{request.RemoteNodenum:x8}");
        await SendAdminMessageAsync(new AdminMessage { KeyVerification = request });
    }

    /// <summary>The verification code for a session we started, computed from the keys this client knows.
    /// Null when one of them is missing.</summary>
    public string? ComputeOutgoingVerificationCode(uint remoteNode, ulong nonce, uint securityNumber)
    {
        byte[]? remoteKey = null;
        try
        {
            var b64 = _nodeKeyService?.GetPublicKey(remoteNode);
            if (!string.IsNullOrEmpty(b64)) remoteKey = Convert.FromBase64String(b64);
        }
        catch (FormatException) { /* a damaged entry counts as unknown */ }
        return KeyVerificationCode.ForInitiator(securityNumber, nonce, _myNodeId, remoteNode, _myPublicKey, remoteKey);
    }

    /// <summary>Marks a node as manually verified right after the user accepted. The device keeps the flag
    /// and delivers it with its node list on the next connect.</summary>
    public void MarkKeyVerified(uint nodeId)
    {
        lock (_dataLock)
        {
            if (_knownNodes.TryGetValue(nodeId, out var node)) node.KeyVerified = true;
        }
    }
}
