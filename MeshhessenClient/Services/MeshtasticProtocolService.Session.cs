using Meshtastic.Protobufs;
using MeshhessenClient.Models;

namespace MeshhessenClient.Services;

/// <summary>
/// Session-level frames of the phone API the client used to ignore: which want_config a config_complete
/// answers, a node that restarted while the link stayed up, the node's own log records on serial and TCP,
/// a packet the node refused when it was handed over, and what MyNodeInfo says about the firmware build.
/// </summary>
public partial class MeshtasticProtocolService
{
    // ── want_config / config_complete ────────────────────────────────────────

    private uint _expectedConfigNonce;        // nonce of the want_config sent last, 0 = none in this session
    private int _rebootReRequests;            // want_config repeats after FromRadio.rebooted in this handshake
    private volatile bool _restartConfigWait; // the wait for config_complete starts over (new request went out)
    private const int MaxRebootReRequests = 3;

    /// <summary>Called at the start of every handshake (InitializeAsync).</summary>
    private void ResetSessionTracking()
    {
        System.Threading.Volatile.Write(ref _expectedConfigNonce, 0);
        _rebootReRequests = 0;
        _restartConfigWait = false;
        lock (_dataLock) { _firmwareBuild = null; }
        lock (_sfLock) { _sfServer = null; _sfServerLoaded = false; }
    }

    private void NoteWantConfigSent(uint nonce) => System.Threading.Volatile.Write(ref _expectedConfigNonce, nonce);

    /// <summary>True when the wait for config_complete has to start over, and takes the mark back.</summary>
    private bool TakeConfigWaitRestart()
    {
        if (!_restartConfigWait) return false;
        _restartConfigWait = false;
        return true;
    }

    /// <summary>Is this config_complete the answer to the want_config we sent last? The firmware echoes the
    /// nonce. One that carries another number belongs to a download that was started before (a handshake
    /// repeated while the device was still streaming the first): taking it as "done" ended the wait with half
    /// a configuration. Before any request of ours there is nothing to compare with.</summary>
    private bool IsCurrentConfigComplete(uint id)
    {
        uint expected = System.Threading.Volatile.Read(ref _expectedConfigNonce);
        if (expected == 0 || id == expected) return true;
        Logger.Warn($"config_complete_id {id} does not answer our want_config {expected}: ignored (stale download)");
        return false;
    }

    // ── FromRadio.rebooted ───────────────────────────────────────────────────

    /// <summary>The node told us it has just started (FromRadio.rebooted, serial links). Raised whenever
    /// the frame arrives, also during the handshake.</summary>
    public event EventHandler? DeviceRebooted;

    /// <summary>
    /// The node restarted while the link stayed open (a serial port behind a USB bridge does not notice).
    /// It has forgotten this session. During the handshake the request is sent again, as the Android app does
    /// (the device was still booting when the first one arrived, e.g. after the reset a port open causes on
    /// many ESP32 boards): before, the client waited 15 seconds and went on with nothing. After the handshake
    /// the link is reported stale, which makes the main window drop it and reconnect through the same path as
    /// a silent link.
    /// </summary>
    private void HandleRebooted()
    {
        bool initializing;
        lock (_dataLock) { initializing = _isInitializing; }
        uint nonce = System.Threading.Volatile.Read(ref _expectedConfigNonce);
        if (_isDisconnecting) return;

        try { DeviceRebooted?.Invoke(this, EventArgs.Empty); }
        catch (Exception ex) { Logger.Error($"DeviceRebooted handler failed: {ex.Message}"); }

        if (nonce == 0)
        {
            // Nothing asked yet: the boot message of a device that restarted when the port was opened.
            Logger.Info("Device reports a restart (before our config request, nothing to repeat)");
            return;
        }

        if (initializing)
        {
            if (++_rebootReRequests > MaxRebootReRequests)
            {
                Logger.Warn("Device reports a restart again during the handshake: not repeating the config request any more");
                return;
            }
            Logger.Warn("Device restarted during the handshake: sending the config request again");
            _restartConfigWait = true;
            uint? again = nonce == WantConfigOnlyNonce ? WantConfigOnlyNonce : null;
            _ = Task.Run(async () =>
            {
                try { await RequestConfigAsync(again); }
                catch (Exception ex) { Logger.Error($"Config request after device restart failed: {ex.Message}"); }
            });
            return;
        }

        Logger.Warn("Device restarted while connected (FromRadio.rebooted): the session is gone, reconnecting");
        LinkStale?.Invoke(this, "device restarted (FromRadio.rebooted)");
    }

    // ── FromRadio.log_record ─────────────────────────────────────────────────

    /// <summary>One line of the node's own log as the client writes it: "[NODE] LEVEL source: message", the
    /// same shape the Bluetooth log characteristic produces.</summary>
    public static string FormatNodeLogLine(LogRecord rec)
    {
        var level = rec.Level switch
        {
            LogRecord.Types.Level.Critical => "CRIT",
            LogRecord.Types.Level.Error    => "ERROR",
            LogRecord.Types.Level.Warning  => "WARN",
            LogRecord.Types.Level.Info     => "INFO",
            LogRecord.Types.Level.Debug    => "DEBUG",
            LogRecord.Types.Level.Trace    => "TRACE",
            _                              => "LOG",
        };
        var source = string.IsNullOrEmpty(rec.Source) ? "" : $" {rec.Source}";
        return $"[NODE] {level}{source}: {(rec.Message ?? string.Empty).TrimEnd('\r', '\n')}";
    }

    /// <summary>
    /// A log record of the node on serial or TCP. Once a client has done the handshake, the firmware stops
    /// printing its log as text and sends it as protobuf records instead (when the node's "debug log over API"
    /// is on). The text lines went to the device log, the records went nowhere: "device debug" showed the
    /// boot and then nothing. Now a record is treated like a text line: critical errors always, the line
    /// itself when device debug logging is on.
    /// </summary>
    private void HandleLogRecord(LogRecord rec)
    {
        string message = (rec.Message ?? string.Empty).TrimEnd('\r', '\n');
        if (message.Length == 0) return;
        string clean = StripAnsiCodes(message);
        CheckForCriticalErrors(clean);
        lock (_recentDeviceLines)
        {
            _recentDeviceLines.Enqueue(clean);
            while (_recentDeviceLines.Count > 15) _recentDeviceLines.Dequeue();
        }
        if (_debugDevice)
            Logger.Info(FormatNodeLogLine(rec));
    }

    // ── FromRadio.queueStatus ────────────────────────────────────────────────

    /// <summary>Firmware ErrorCode "no error, but the caller frees the packet" (MeshTypes.h): a packet for
    /// the node itself, or one that never goes on LoRa by design. Not a refusal.</summary>
    public const int QueueErrnoShouldRelease = 35;
    private const int QueueErrnoUnknown = 32;      // could not be queued (TX queue full)
    private const int QueueErrnoNoInterfaces = 33; // no radio
    private const int QueueErrnoDisabled = 34;     // TX switched off, region unset, transparent mode

    /// <summary>
    /// Why the node refused a packet when it was handed over, or null when it took it. <c>QueueStatus.res</c>
    /// is the firmware's internal ErrorCode of the send call, with routing errors mixed in (Router::send
    /// returns both), and the two share the numbers 32 to 35. A rate limit is NOT reported here: PhoneAPI
    /// answers a rate-limited packet with res 0 and a routing NAK RATE_LIMIT_EXCEEDED for its id, which the
    /// routing handler picks up. What does arrive here and nowhere else: the transmitter is switched off or
    /// has no region (the firmware drops the packet without a NAK), and a full transmit queue.
    /// </summary>
    public static Routing.Types.Error? QueueRefusalReason(QueueStatus qs, LoRaConfig? lora)
    {
        if (qs.MeshPacketId == 0 || qs.Res == 0 || qs.Res == QueueErrnoShouldRelease) return null;
        switch (qs.Res)
        {
            case QueueErrnoNoInterfaces:
                return Routing.Types.Error.NoInterface;
            case QueueErrnoDisabled:
                // The same number is PKI_FAILED when encoding failed; that one comes with a NAK of its own.
                bool radioOff = lora == null || !lora.TxEnabled || lora.Region == Region.Unset || lora.TransparentMode;
                return radioOff ? Routing.Types.Error.NoInterface : Routing.Types.Error.PkiFailed;
            case QueueErrnoUnknown:
                // Queue full: "too much at once, wait a moment" is what the user has to know.
                return qs.Free == 0 ? Routing.Types.Error.RateLimitExceeded : Routing.Types.Error.BadRequest;
            default:
                return Enum.IsDefined(typeof(Routing.Types.Error), qs.Res)
                    ? (Routing.Types.Error)qs.Res
                    : Routing.Types.Error.BadRequest;
        }
    }

    /// <summary>The node answers every packet we hand it with a queueStatus that names the packet. The client
    /// only took it as a sign of life; a packet the node did not take was shown as sent. A refusal now ends
    /// the wait for that packet: the tracked request is reported as refused, and a message or a confirmed
    /// write gets its failure.</summary>
    private void HandleQueueStatus(QueueStatus qs)
    {
        LoRaConfig? lora;
        lock (_dataLock) { lora = _currentLoRaConfig; }
        if (QueueRefusalReason(qs, lora) is not { } reason) return;

        // Transmitter off but MQTT on: the firmware hands the packet to the broker before the radio turns
        // it down, so it may well arrive. Not a failure the user has to be told about.
        if (qs.Res == QueueErrnoDisabled && reason == Routing.Types.Error.NoInterface
            && SnapshotModuleConfig(ModuleConfig.PayloadVariantOneofCase.Mqtt)?.Mqtt is { Enabled: true })
        {
            Logger.Info($"[Queue] packet {qs.MeshPacketId:x8}: the radio does not transmit (res {qs.Res}); MQTT is on and may carry it");
            return;
        }

        Logger.Warn($"[Queue] the node did not take packet {qs.MeshPacketId:x8}: res {qs.Res} " +
                    $"(queue {qs.Free}/{qs.Maxlen} free) -> {reason}");
        if (TakeTrackedRequest(qs.MeshPacketId) is { } refused)
        {
            Logger.Warn($"[Request] {refused.Kind} to !{refused.Dest:x8} refused at the node: {reason}");
            RequestRefused?.Invoke(this, (refused.Dest, refused.Kind, reason));
        }
        MessageDeliveryUpdated?.Invoke(this, new DeliveryUpdate(qs.MeshPacketId, _myNodeId, reason, 0));
    }

    /// <summary>A module configuration section as the handshake delivered it (or a later re-send), or null.</summary>
    private ModuleConfig? SnapshotModuleConfig(ModuleConfig.PayloadVariantOneofCase section)
    {
        byte[]? frame;
        lock (_snapLock) { _snapModuleConfigs.TryGetValue((int)section, out frame); }
        return frame == null ? null : DecodeSnapshotFrame(frame)?.ModuleConfig;
    }

    // ── MyNodeInfo: firmware build ───────────────────────────────────────────

    private FirmwareBuildInfo? _firmwareBuild;   // guarded by _dataLock

    /// <summary>Raised with every my_info of the node: the oldest app version it talks to and its firmware
    /// edition. The window can warn when <see cref="FirmwareBuildInfo.RequiresNewerApp"/> is set.</summary>
    public event EventHandler<FirmwareBuildInfo>? FirmwareBuildInfoReceived;

    /// <summary>What the node's my_info said about its firmware build, or null before it arrived.</summary>
    public FirmwareBuildInfo? GetFirmwareBuildInfo()
    {
        lock (_dataLock) { return _firmwareBuild; }
    }

    private void NoteFirmwareBuild(MyNodeInfo info)
    {
        var build = new FirmwareBuildInfo(info.MinAppVersion, info.FirmwareEdition, info.PioEnv ?? string.Empty);
        lock (_dataLock) { _firmwareBuild = build; }
        if (build.RequiresNewerApp)
            Logger.Warn($"The node asks for app version {build.MinAppVersionText} or newer; this client speaks " +
                        $"{FirmwareBuildInfo.FormatAppVersion(FirmwareBuildInfo.ClientAppVersion)}");
        if (build.IsSpecialEdition)
            Logger.Info($"Firmware edition: {build.Edition}");
        try { FirmwareBuildInfoReceived?.Invoke(this, build); }
        catch (Exception ex) { Logger.Error($"FirmwareBuildInfoReceived handler failed: {ex.Message}"); }
    }
}
