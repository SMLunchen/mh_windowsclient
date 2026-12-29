using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// Questions to our own node that have exactly one answer: the state of its network and MQTT connection, its
/// ringtone, its canned messages. Asked with a time limit, because a build without the module in question
/// simply never answers.
/// </summary>
public partial class MeshtasticProtocolService
{
    private readonly Dictionary<AdminMessage.PayloadVariantOneofCase, TaskCompletionSource<AdminMessage>> _pendingLocalAdmin = new();

    /// <summary>Hands an admin answer of our own node to whoever waits for that kind of answer.</summary>
    private void CompleteLocalAdminRequest(AdminMessage answer)
    {
        TaskCompletionSource<AdminMessage>? waiting;
        lock (_pendingLocalAdmin) { _pendingLocalAdmin.TryGetValue(answer.PayloadVariantCase, out waiting); }
        waiting?.TrySetResult(answer);
    }

    /// <summary>Sends <paramref name="request"/> to our own node and waits for the answer of kind
    /// <paramref name="answerCase"/>. Null when none came in time.</summary>
    private async Task<AdminMessage?> RequestLocalAdminAsync(
        AdminMessage request, AdminMessage.PayloadVariantOneofCase answerCase, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<AdminMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pendingLocalAdmin)
        {
            if (_pendingLocalAdmin.TryGetValue(answerCase, out var earlier)) earlier.TrySetCanceled();
            _pendingLocalAdmin[answerCase] = tcs;
        }
        try
        {
            await SendAdminMessageAsync(request);
            var first = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
            if (first != tcs.Task || tcs.Task.IsCanceled) return null;
            return await tcs.Task;
        }
        finally
        {
            lock (_pendingLocalAdmin)
            {
                if (_pendingLocalAdmin.TryGetValue(answerCase, out var current) && ReferenceEquals(current, tcs))
                    _pendingLocalAdmin.Remove(answerCase);
            }
        }
    }

    /// <summary>What the node itself says about its Wi-Fi, Ethernet and MQTT connection
    /// (<c>get_device_connection_status</c>). This is the only place where a node that talks to the broker
    /// by itself tells whether that connection stands.</summary>
    public async Task<DeviceConnectionStatus?> GetDeviceConnectionStatusAsync(TimeSpan? timeout = null)
    {
        var answer = await RequestLocalAdminAsync(
            new AdminMessage { GetDeviceConnectionStatusRequest = true },
            AdminMessage.PayloadVariantOneofCase.GetDeviceConnectionStatusResponse,
            timeout ?? TimeSpan.FromSeconds(4));
        return answer?.GetDeviceConnectionStatusResponse;
    }

    /// <summary>The ringtone (RTTTL) of the external notification module; null when the node does not answer.</summary>
    public async Task<string?> GetRingtoneAsync(TimeSpan? timeout = null)
    {
        var answer = await RequestLocalAdminAsync(
            new AdminMessage { GetRingtoneRequest = true },
            AdminMessage.PayloadVariantOneofCase.GetRingtoneResponse,
            timeout ?? TimeSpan.FromSeconds(3));
        return answer?.GetRingtoneResponse;
    }

    /// <summary>The canned messages, separated by "|"; null when the node does not answer.</summary>
    public async Task<string?> GetCannedMessagesAsync(TimeSpan? timeout = null)
    {
        var answer = await RequestLocalAdminAsync(
            new AdminMessage { GetCannedMessageModuleMessagesRequest = true },
            AdminMessage.PayloadVariantOneofCase.GetCannedMessageModuleMessagesResponse,
            timeout ?? TimeSpan.FromSeconds(3));
        return answer?.GetCannedMessageModuleMessagesResponse;
    }

    /// <summary>The backup of <see cref="BuildConfigBackupJson"/> plus what the handshake does not carry:
    /// ringtone and canned messages are asked for first. A node that does not answer costs the time limit
    /// and leaves the entry out.</summary>
    public async Task<string> BuildConfigBackupJsonAsync()
    {
        string? ringtone = null, canned = null;
        try { ringtone = await GetRingtoneAsync(); }
        catch (Exception ex) { Logger.Warn($"[Backup] ringtone not read: {ex.Message}"); }
        try { canned = await GetCannedMessagesAsync(); }
        catch (Exception ex) { Logger.Warn($"[Backup] canned messages not read: {ex.Message}"); }
        return BuildConfigBackupJson(ringtone, canned);
    }

    /// <summary>Our own position as the node reported it during the handshake, or null. For a node with a
    /// fixed position this is that position.</summary>
    public Position? GetOwnSnapshotPosition()
    {
        byte[]? frame;
        lock (_snapLock) { _snapNodes.TryGetValue(_myNodeId, out frame); }
        var position = frame == null ? null : DecodeSnapshotFrame(frame)?.NodeInfo?.Position;
        return position is { } p && (p.LatitudeI != 0 || p.LongitudeI != 0) ? p : null;
    }

    /// <summary>The node's own public key, or null: from the security answer, else from the handshake.</summary>
    public byte[]? GetOwnPublicKey()
    {
        if (_myPublicKey is { Length: 32 } key) return (byte[])key.Clone();
        return GetSnapshotConfig(Config.PayloadVariantOneofCase.Security)?.Security?.PublicKey is { Length: 32 } snap
            ? snap.ToByteArray() : null;
    }

    /// <summary>Sets the fixed position from the integer coordinates of the protocol (degrees × 1e7), as a
    /// backup holds them: no detour over floating point, so the node gets back exactly what it had.</summary>
    public async Task SetFixedPositionE7Async(int latitudeI, int longitudeI, int altitudeM)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage
        {
            SetFixedPosition = new Position
            {
                LatitudeI = latitudeI, LongitudeI = longitudeI, Altitude = altitudeM,
                Time = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            }
        });
    }
}
