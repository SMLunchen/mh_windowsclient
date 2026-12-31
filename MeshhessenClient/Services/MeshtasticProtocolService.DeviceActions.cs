using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// What the node settings window does to our own node beyond writing sections: restart, switch off, the two
/// factory resets, taking the fixed position away again, ringtone and canned messages, and the traffic
/// management module of firmware 2.8. Verbs and arguments as <c>AdminModule::handleReceivedProtobuf</c>
/// reads them (firmware 2.8.3).
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>Switches the node off after <paramref name="delaySecs"/> seconds (<c>shutdown_seconds</c>).
    /// A negative value cancels a pending shutdown. Whether the device can be switched on again by hand is
    /// in <c>DeviceMetadata.canShutdown</c>.</summary>
    public async Task ShutdownAsync(int delaySecs = 3)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { ShutdownSeconds = delaySecs });
    }

    /// <summary><c>factory_reset_config</c>: owner, configuration, module configuration, channels and the
    /// node database go back to the defaults; the node keeps its key pair and its Bluetooth pairings
    /// (<c>NodeDB::factoryReset(false)</c>) and restarts. The firmware ignores the number.</summary>
    public async Task FactoryResetConfigAsync()
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { FactoryResetConfig = 1 });
    }

    /// <summary><c>factory_reset_device</c>: like <see cref="FactoryResetConfigAsync"/>, and the key pair and
    /// the Bluetooth pairings go too (<c>NodeDB::factoryReset(true)</c>). The node comes back with a new key,
    /// and since firmware 2.8.3 with a new node number. The firmware ignores the number.</summary>
    public async Task FactoryResetDeviceAsync()
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { FactoryResetDevice = 1 });
    }

    /// <summary><c>remove_fixed_position</c>: clears the stored position and the fixed-position flag.</summary>
    public async Task RemoveFixedPositionAsync()
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { RemoveFixedPosition = true });
    }

    /// <summary>Writes the ringtone (RTTTL) of the external notification module, at most 230 bytes.</summary>
    public async Task SetRingtoneAsync(string rtttl)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetRingtoneMessage = rtttl ?? string.Empty });
    }

    /// <summary>Writes the canned messages, separated by "|", at most 200 bytes.</summary>
    public async Task SetCannedMessagesAsync(string messages)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetCannedMessageModuleMessages = messages ?? string.Empty });
    }

    /// <summary>The traffic management module (firmware 2.8), or null when the node does not answer: older
    /// firmware and builds without the module stay silent.</summary>
    public async Task<ModuleConfig.Types.TrafficManagementConfig?> GetTrafficManagementConfigAsync(TimeSpan? timeout = null)
    {
        var answer = await RequestLocalAdminAsync(
            new AdminMessage { GetModuleConfigRequest = AdminMessage.Types.ModuleConfigType.TrafficmanagementConfig },
            AdminMessage.PayloadVariantOneofCase.GetModuleConfigResponse,
            timeout ?? TimeSpan.FromSeconds(4));
        // any module answer completes the wait: a late answer to an earlier question is not ours
        return answer?.GetModuleConfigResponse?.PayloadVariantCase == ModuleConfig.PayloadVariantOneofCase.TrafficManagement
            ? answer.GetModuleConfigResponse.TrafficManagement
            : null;
    }

    public async Task SetTrafficManagementConfigAsync(ModuleConfig.Types.TrafficManagementConfig config)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(new AdminMessage { SetModuleConfig = new ModuleConfig { TrafficManagement = config } });
    }

    // ── one question, one answer: what the node settings window reads through its target ──

    /// <summary>Like <see cref="RequestLocalAdminAsync"/>, but an answer of the right kind that is not the
    /// one asked for (a late answer to an earlier question that ran into its time limit) is passed over
    /// instead of being taken. The request is sent once.</summary>
    private async Task<AdminMessage?> RequestLocalAdminMatchingAsync(AdminMessage request,
        AdminMessage.PayloadVariantOneofCase answerCase, Func<AdminMessage, bool> matches, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        bool sent = false;
        while (true)
        {
            var tcs = new TaskCompletionSource<AdminMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_pendingLocalAdmin)
            {
                if (_pendingLocalAdmin.TryGetValue(answerCase, out var earlier)) earlier.TrySetCanceled();
                _pendingLocalAdmin[answerCase] = tcs;
            }
            try
            {
                if (!sent) { await SendAdminMessageAsync(request); sent = true; }
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero) return null;
                var first = await Task.WhenAny(tcs.Task, Task.Delay(remaining));
                if (first != tcs.Task || tcs.Task.IsCanceled) return null;
                var answer = await tcs.Task;
                if (matches(answer)) return answer;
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
    }

    /// <summary>The owner record of our own node, or null when it does not answer in time.</summary>
    public async Task<User?> GetOwnerAsync(TimeSpan timeout) =>
        (await RequestLocalAdminMatchingAsync(new AdminMessage { GetOwnerRequest = true },
            AdminMessage.PayloadVariantOneofCase.GetOwnerResponse, _ => true, timeout))?.GetOwnerResponse;

    /// <summary>One Config section of our own node, or null when it does not answer in time.</summary>
    public async Task<Config?> GetConfigSectionAsync(AdminMessage.Types.ConfigType type, TimeSpan timeout)
    {
        var wanted = ConfigCaseOf(type);
        var answer = await RequestLocalAdminMatchingAsync(new AdminMessage { GetConfigRequest = type },
            AdminMessage.PayloadVariantOneofCase.GetConfigResponse,
            a => a.GetConfigResponse?.PayloadVariantCase == wanted, timeout);
        return answer?.GetConfigResponse;
    }

    /// <summary>One ModuleConfig section of our own node, or null when it does not answer in time (a build
    /// without the module stays silent).</summary>
    public async Task<ModuleConfig?> GetModuleConfigSectionAsync(AdminMessage.Types.ModuleConfigType type, TimeSpan timeout)
    {
        var wanted = ModuleCaseOf(type);
        var answer = await RequestLocalAdminMatchingAsync(new AdminMessage { GetModuleConfigRequest = type },
            AdminMessage.PayloadVariantOneofCase.GetModuleConfigResponse,
            a => a.GetModuleConfigResponse?.PayloadVariantCase == wanted, timeout);
        return answer?.GetModuleConfigResponse;
    }

    /// <summary>One channel of our own node as the node holds it; when it does not answer, the channel of
    /// the handshake.</summary>
    public async Task<Channel?> GetChannelAsync(int index, TimeSpan timeout)
    {
        var answer = await RequestLocalAdminMatchingAsync(new AdminMessage { GetChannelRequest = (uint)(index + 1) },
            AdminMessage.PayloadVariantOneofCase.GetChannelResponse,
            a => a.GetChannelResponse?.Index == index, timeout);
        return answer?.GetChannelResponse?.Clone() ?? GetRawChannel(index);
    }

    /// <summary>Sends a write to our own node, with the session key the firmware asks for.</summary>
    public async Task SendLocalAdminWriteAsync(AdminMessage message)
    {
        await EnsureSessionKeyAsync();
        await SendAdminMessageAsync(message);
    }

    /// <summary>Which Config variant answers a request for <paramref name="type"/>.</summary>
    public static Config.PayloadVariantOneofCase ConfigCaseOf(AdminMessage.Types.ConfigType type) => type switch
    {
        AdminMessage.Types.ConfigType.DeviceConfig => Config.PayloadVariantOneofCase.Device,
        AdminMessage.Types.ConfigType.PositionConfig => Config.PayloadVariantOneofCase.Position,
        AdminMessage.Types.ConfigType.PowerConfig => Config.PayloadVariantOneofCase.Power,
        AdminMessage.Types.ConfigType.NetworkConfig => Config.PayloadVariantOneofCase.Network,
        AdminMessage.Types.ConfigType.DisplayConfig => Config.PayloadVariantOneofCase.Display,
        AdminMessage.Types.ConfigType.LoraConfig => Config.PayloadVariantOneofCase.Lora,
        AdminMessage.Types.ConfigType.BluetoothConfig => Config.PayloadVariantOneofCase.Bluetooth,
        AdminMessage.Types.ConfigType.SecurityConfig => Config.PayloadVariantOneofCase.Security,
        AdminMessage.Types.ConfigType.SessionkeyConfig => Config.PayloadVariantOneofCase.Sessionkey,
        AdminMessage.Types.ConfigType.DeviceuiConfig => Config.PayloadVariantOneofCase.DeviceUi,
        _ => Config.PayloadVariantOneofCase.None,
    };

    /// <summary>Which ModuleConfig variant answers a request for <paramref name="type"/>.</summary>
    public static ModuleConfig.PayloadVariantOneofCase ModuleCaseOf(AdminMessage.Types.ModuleConfigType type) => type switch
    {
        AdminMessage.Types.ModuleConfigType.MqttConfig => ModuleConfig.PayloadVariantOneofCase.Mqtt,
        AdminMessage.Types.ModuleConfigType.SerialConfig => ModuleConfig.PayloadVariantOneofCase.Serial,
        AdminMessage.Types.ModuleConfigType.ExtnotifConfig => ModuleConfig.PayloadVariantOneofCase.ExternalNotification,
        AdminMessage.Types.ModuleConfigType.StoreforwardConfig => ModuleConfig.PayloadVariantOneofCase.StoreForward,
        AdminMessage.Types.ModuleConfigType.RangetestConfig => ModuleConfig.PayloadVariantOneofCase.RangeTest,
        AdminMessage.Types.ModuleConfigType.TelemetryConfig => ModuleConfig.PayloadVariantOneofCase.Telemetry,
        AdminMessage.Types.ModuleConfigType.CannedmsgConfig => ModuleConfig.PayloadVariantOneofCase.CannedMessage,
        AdminMessage.Types.ModuleConfigType.AudioConfig => ModuleConfig.PayloadVariantOneofCase.Audio,
        AdminMessage.Types.ModuleConfigType.RemotehardwareConfig => ModuleConfig.PayloadVariantOneofCase.RemoteHardware,
        AdminMessage.Types.ModuleConfigType.NeighborinfoConfig => ModuleConfig.PayloadVariantOneofCase.NeighborInfo,
        AdminMessage.Types.ModuleConfigType.AmbientlightingConfig => ModuleConfig.PayloadVariantOneofCase.AmbientLighting,
        AdminMessage.Types.ModuleConfigType.DetectionsensorConfig => ModuleConfig.PayloadVariantOneofCase.DetectionSensor,
        AdminMessage.Types.ModuleConfigType.PaxcounterConfig => ModuleConfig.PayloadVariantOneofCase.Paxcounter,
        AdminMessage.Types.ModuleConfigType.StatusmessageConfig => ModuleConfig.PayloadVariantOneofCase.Statusmessage,
        AdminMessage.Types.ModuleConfigType.TrafficmanagementConfig => ModuleConfig.PayloadVariantOneofCase.TrafficManagement,
        AdminMessage.Types.ModuleConfigType.TakConfig => ModuleConfig.PayloadVariantOneofCase.Tak,
        AdminMessage.Types.ModuleConfigType.MeshbeaconConfig => ModuleConfig.PayloadVariantOneofCase.MeshBeacon,
        _ => ModuleConfig.PayloadVariantOneofCase.None,
    };

    private LoRaRegionPresetMap? _regionPresets;

    /// <summary>Keeps the map of legal presets per region the node sent in the handshake.</summary>
    private void RememberRegionPresets(LoRaRegionPresetMap map)
    {
        lock (_dataLock) { _regionPresets = map?.Clone(); }
    }

    /// <summary>Which modem presets each region allows, as the connected node says
    /// (<c>FromRadio.region_presets</c>, firmware 2.8), or null when it sent no such map.</summary>
    public LoRaRegionPresetMap? GetRegionPresets()
    {
        lock (_dataLock) { return _regionPresets?.Clone(); }
    }
}
