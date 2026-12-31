using MeshhessenClient.Models;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// A remote node behind a <see cref="RemoteAdminSession"/>, for the node settings window. Reads are the
/// session's gets (the answer that belongs to the request, or the reason there is none); writes go out with
/// a fresh session passkey and come back as what the target answered: acknowledged, refused with the
/// routing error, no answer, or not sent at all.
///
/// What the firmware does for a remote admin (read in <c>AdminModule.cpp</c>, firmware 2.8.3):
/// every get is answered without a passkey (<c>messageIsRequest</c>), every set, begin, commit and action
/// needs it (line 242). <c>get_ringtone</c>, <c>get_canned_message_module_messages</c> and
/// <c>get_device_connection_status</c> are answered remotely as locally. The security section comes
/// without the private key (1539), the Wi-Fi and the MQTT password as the word "sekrit" (1512, 1585), which
/// the node takes back as "unchanged" (<c>writeSecret</c>). A security write without a private key keeps the
/// key pair (1207). <c>FromRadio.region_presets</c> exists for the own node only: <see cref="RegionPresets"/>
/// is null here and the window falls back to <see cref="RemoteLoraRules"/>.
/// </summary>
public sealed class RemoteNodeConfigTarget : INodeConfigTarget
{
    private readonly RemoteAdminSession _session;
    private NodeReadFailure? _lastReadFailure;
    /// <summary>The fixed position this target wrote and the node acknowledged: the client's node list
    /// learns it only when the node sends its position the next time.</summary>
    private (int LatitudeI, int LongitudeI, int AltitudeM)? _writtenFixedPosition;

    public RemoteNodeConfigTarget(RemoteAdminSession session, string? displayName = null)
    {
        _session = session;
        DisplayName = displayName;
    }

    /// <summary>The session below: the passkey, the request matching and the operation gate are shared
    /// with the remote administration window that opened the settings window.</summary>
    public RemoteAdminSession Session => _session;

    /// <summary>The name of the node as the node list shows it, for the title of the window.</summary>
    public string? DisplayName { get; }

    public bool IsLocal => false;
    public uint NodeNum => _session.TargetNodeId;
    public string? FirmwareVersion => _session.FirmwareVersion;
    public DeviceMetadata? Metadata => _session.Metadata;
    public LoRaRegionPresetMap? RegionPresets => null;
    public bool IsConnected => _session.IsConnected;
    public NodeReadFailure? LastReadFailure => _lastReadFailure;

    /// <summary>The fixed coordinates of a remote node are not in its position section: they are taken
    /// from what the client's node list knows about it, as the Android app does.</summary>
    public (int LatitudeI, int LongitudeI, int AltitudeM)? KnownPosition
    {
        get
        {
            if (_writtenFixedPosition is { } written) return written;
            try
            {
                if (_session.Service.GetKnownNodes().TryGetValue(NodeNum, out var node) &&
                    node.Latitude is double lat && node.Longitude is double lon && (lat != 0 || lon != 0))
                    return (SettingsNumber.DegreesE7(lat), SettingsNumber.DegreesE7(lon), node.Altitude ?? 0);
            }
            catch { /* the node list of a connection that is gone */ }
            return null;
        }
    }

    public byte[]? AdminPublicKey
    {
        get
        {
            try { return _session.Service.GetOwnPublicKey(); }
            catch { return null; }
        }
    }

    // ── Time limits: the user's remote administration timeout, not the seconds of a cable ──

    private TimeSpan RequestTimeout => TimeSpan.FromMilliseconds(Math.Max(1000, _session.RequestTimeoutMs));
    public TimeSpan SectionTimeout => RequestTimeout;
    public TimeSpan ChannelTimeout => RequestTimeout;
    public TimeSpan ExtraTimeout => RequestTimeout;

    // ── Reads ────────────────────────────────────────────────────────────────

    private T? Taken<T>(RemoteRead<T> read, TimeSpan timeout) where T : class
    {
        _lastReadFailure = read.Ok
            ? null
            : new NodeReadFailure(read.Failure == RemoteFailure.None ? RemoteFailure.Timeout : read.Failure, read.Error, read.Detail,
                (int)Math.Round(timeout.TotalSeconds));
        return read.Ok ? read.Value : null;
    }

    public async Task<User?> GetOwnerAsync(TimeSpan timeout) => Taken(await _session.GetOwnerAsync(timeout), timeout);

    public async Task<Config?> GetConfigAsync(AdminMessage.Types.ConfigType type, TimeSpan timeout) =>
        Taken(await _session.GetConfigAsync(type, timeout), timeout);

    public async Task<ModuleConfig?> GetModuleConfigAsync(AdminMessage.Types.ModuleConfigType type, TimeSpan timeout) =>
        Taken(await _session.GetModuleConfigAsync(type, timeout), timeout);

    public async Task<Channel?> GetChannelAsync(int index, TimeSpan timeout) =>
        Taken(await _session.GetChannelAsync(index, timeout), timeout);

    public async Task<string?> GetRingtoneAsync(TimeSpan timeout) => Taken(await _session.GetRingtoneAsync(timeout), timeout);

    public async Task<string?> GetCannedMessagesAsync(TimeSpan timeout) =>
        Taken(await _session.GetCannedMessagesAsync(timeout), timeout);

    public async Task<DeviceConnectionStatus?> GetConnectionStatusAsync(TimeSpan timeout) =>
        Taken(await _session.GetConnectionStatusAsync(timeout), timeout);

    // ── Writes ───────────────────────────────────────────────────────────────

    /// <summary>What the session knows about a write, in the terms of the settings window.</summary>
    public static ConfigWriteResult Map(RemoteWriteResult result)
    {
        var status = result.State switch
        {
            RemoteWriteState.Acknowledged => ConfigWriteStatus.Acknowledged,
            RemoteWriteState.Refused => ConfigWriteStatus.Refused,
            RemoteWriteState.NoAnswer => ConfigWriteStatus.NoAnswer,
            _ => ConfigWriteStatus.NotSent,
        };
        string? reason = result.State == RemoteWriteState.Refused ? RoutingErrorText.Describe(result.Error) : result.Detail;
        return new ConfigWriteResult(status, reason) { Remote = result };
    }

    /// <summary>A part of a save: the passkey must be young enough for everything that follows.</summary>
    private async Task<ConfigWriteResult> Save(AdminMessage message) =>
        Map(await _session.SendActionAsync(message, maxPasskeyAge: MeshtasticProtocolService.RemoteSessionMaxAgeForSave));

    private async Task<ConfigWriteResult> Single(AdminMessage message) => Map(await _session.SendActionAsync(message));

    public Task<ConfigWriteResult> BeginEditAsync() => Save(new AdminMessage { BeginEditSettings = true });
    public Task<ConfigWriteResult> CommitEditAsync() => Save(new AdminMessage { CommitEditSettings = true });
    public Task<ConfigWriteResult> SetOwnerAsync(User owner) => Save(new AdminMessage { SetOwner = owner });

    public Task<ConfigWriteResult> SetConfigAsync(Config config)
    {
        // The private key of a node never travels over the air: the target blanks it in what it sends, and a
        // security write without it keeps the key pair. Should one ever sit in the message (a section taken
        // from our own node, a mistake above), it is taken out here.
        if (config.PayloadVariantCase == Config.PayloadVariantOneofCase.Security && config.Security.PrivateKey.Length > 0)
        {
            Logger.Warn($"[RemoteAdmin] security section for !{NodeNum:x8} carried a private key: removed before sending");
            config = config.Clone();
            config.Security.PrivateKey = Google.Protobuf.ByteString.Empty;
        }
        return Save(new AdminMessage { SetConfig = config });
    }

    public Task<ConfigWriteResult> SetModuleConfigAsync(ModuleConfig config) => Save(new AdminMessage { SetModuleConfig = config });
    public Task<ConfigWriteResult> SetChannelAsync(Channel channel) => Save(new AdminMessage { SetChannel = channel });
    public Task<ConfigWriteResult> SetRingtoneAsync(string rtttl) => Save(new AdminMessage { SetRingtoneMessage = rtttl ?? string.Empty });

    public Task<ConfigWriteResult> SetCannedMessagesAsync(string messages) =>
        Save(new AdminMessage { SetCannedMessageModuleMessages = messages ?? string.Empty });

    public async Task<ConfigWriteResult> SetFixedPositionAsync(int latitudeI, int longitudeI, int altitudeM)
    {
        var result = await Save(new AdminMessage
        {
            SetFixedPosition = new Position
            {
                LatitudeI = latitudeI, LongitudeI = longitudeI, Altitude = altitudeM,
                Time = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            },
        });
        if (result.Status == ConfigWriteStatus.Acknowledged) _writtenFixedPosition = (latitudeI, longitudeI, altitudeM);
        return result;
    }

    public async Task<ConfigWriteResult> RemoveFixedPositionAsync()
    {
        var result = await Save(new AdminMessage { RemoveFixedPosition = true });
        if (!result.Failed) _writtenFixedPosition = null;
        return result;
    }

    public Task<ConfigWriteResult> RebootAsync(int seconds) => Single(new AdminMessage { RebootSeconds = seconds });
    public Task<ConfigWriteResult> ShutdownAsync(int seconds) => Single(new AdminMessage { ShutdownSeconds = seconds });
    public Task<ConfigWriteResult> FactoryResetConfigAsync() => Single(new AdminMessage { FactoryResetConfig = 1 });
    public Task<ConfigWriteResult> FactoryResetDeviceAsync() => Single(new AdminMessage { FactoryResetDevice = 1 });
    public Task<ConfigWriteResult> ResetNodeDbAsync(bool keepFavorites) => Single(new AdminMessage { NodedbReset = keepFavorites });
}

/// <summary>
/// Does a remote node restart after a section was written on its own (no begin, no commit)? Read from
/// <c>AdminModule::handleSetConfig</c>, <c>handleSetModuleConfig</c>, <c>handleSetChannel</c> and the module
/// handlers of firmware 2.8.3; for firmware before 2.8 a "no" becomes "maybe". Inside begin and commit the
/// node always restarts (the commit saves and restarts).
/// </summary>
public static class RemoteRestartRule
{
    public static RemoteReboot For(SettingsSection section, string? firmwareVersion)
    {
        bool known = FirmwareCaps.AtLeast(firmwareVersion, 2, 8);
        RemoteReboot Quiet() => known ? RemoteReboot.Never : RemoteReboot.Maybe;
        switch (section.Built)
        {
            case User:
                return RemoteReboot.Always;
            case Channel:
            case Position:                                  // set_fixed_position / remove_fixed_position
            case Google.Protobuf.WellKnownTypes.StringValue: // ringtone, canned messages
                return Quiet();
            case Config.Types.DeviceConfig device:
                return section.Loaded is Config.Types.DeviceConfig was && device.Role == was.Role &&
                       device.RebroadcastMode == was.RebroadcastMode && device.ButtonGpio == was.ButtonGpio &&
                       device.BuzzerGpio == was.BuzzerGpio
                    ? Quiet() : RemoteReboot.Always;
            case Config.Types.PowerConfig power:
                // "really just the adc override is the only thing that can change without a reboot"
                if (section.Loaded is not Config.Types.PowerConfig before) return RemoteReboot.Always;
                var same = power.Clone();
                same.AdcMultiplierOverride = before.AdcMultiplierOverride;
                return SettingsSection.SameBytes(same, before) ? Quiet() : RemoteReboot.Always;
            case Config.Types.DisplayConfig display:
                return section.Loaded is Config.Types.DisplayConfig shown && display.ScreenOnSecs == shown.ScreenOnSecs &&
                       display.FlipScreen == shown.FlipScreen && display.Oled == shown.Oled && display.Displaymode == shown.Displaymode
                    ? Quiet() : RemoteReboot.Always;
            case Config.Types.LoRaConfig:
                return Quiet();                             // applied to the radio at once
            case ModuleConfig.Types.MeshBeaconConfig:
                return Quiet();
            default:
                return RemoteReboot.Always;                 // position, network, Bluetooth, security, every other module
        }
    }
}
