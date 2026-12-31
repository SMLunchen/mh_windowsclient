using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;

namespace MeshhessenClient;

/// <summary>Reading: one section after the other is asked for through the target and shown. A section that
/// does not answer is named in the status line and never written.</summary>
public partial class NodeConfigWindow
{
    /// <summary>Sections that did not answer, by the name of their page.</summary>
    public IReadOnlyList<string> MissingSections => _missingSections;
    private readonly List<string> _missingSections = new();

    /// <summary>The pages in the order they are read.</summary>
    private static readonly string[] PageOrder =
    {
        "User", "Device", "Lora", "Position", "Power", "Network", "Display", "Bluetooth", "Security",
        "Mqtt", "Telemetry", "NeighborInfo", "StoreForward", "ExtNotif", "CannedMsg", "RangeTest", "Serial",
        "Audio", "RemoteHardware", "AmbientLighting", "DetectionSensor", "Paxcounter",
        // Mesh Beacon, TAK and traffic management exist only from firmware 2.8: no time limit is burnt on
        // older devices, the pages say so instead.
        "MeshBeacon", "Tak", "TrafficManagement", "Channels",
    };

    private Dictionary<string, Func<System.Threading.Tasks.Task<bool>>>? _pageLoaders;

    /// <summary>How each page is read: one request and its answer, then the page is shown. The time limits
    /// come from the target: seconds for our own node, the remote administration timeout for a remote one.</summary>
    private Dictionary<string, Func<System.Threading.Tasks.Task<bool>>> PageLoaders() => _pageLoaders ??= new()
    {
        ["User"] = async () => Got(await _target.GetOwnerAsync(_target.SectionTimeout), ShowOwner),
        ["Device"] = () => Cfg(CfgType.DeviceConfig, c => c.Device, ShowDevice),
        ["Lora"] = () => Cfg(CfgType.LoraConfig, c => c.Lora, ShowLora),
        ["Position"] = () => Cfg(CfgType.PositionConfig, c => c.Position, ShowPosition),
        ["Power"] = () => Cfg(CfgType.PowerConfig, c => c.Power, ShowPower),
        ["Network"] = () => Cfg(CfgType.NetworkConfig, c => c.Network, ShowNetwork),
        ["Display"] = () => Cfg(CfgType.DisplayConfig, c => c.Display, ShowDisplay),
        ["Bluetooth"] = () => Cfg(CfgType.BluetoothConfig, c => c.Bluetooth, ShowBluetooth),
        ["Security"] = () => Cfg(CfgType.SecurityConfig, c => c.Security, ShowSecurity),
        ["Mqtt"] = () => Mod(ModType.MqttConfig, m => m.Mqtt, ShowMqtt),
        ["Telemetry"] = () => Mod(ModType.TelemetryConfig, m => m.Telemetry, ShowTelemetry),
        ["NeighborInfo"] = () => Mod(ModType.NeighborinfoConfig, m => m.NeighborInfo, ShowNeighborInfo),
        ["StoreForward"] = () => Mod(ModType.StoreforwardConfig, m => m.StoreForward, ShowStoreForward),
        // Ringtone and canned messages are separate questions; a node without the module stays silent
        ["ExtNotif"] = async () =>
        {
            if (!await Mod(ModType.ExtnotifConfig, m => m.ExternalNotification, ShowExtNotif)) return false;
            await LoadRingtoneAsync();
            return true;
        },
        ["CannedMsg"] = async () =>
        {
            if (!await Mod(ModType.CannedmsgConfig, m => m.CannedMessage, ShowCannedMsg)) return false;
            await LoadCannedMessagesAsync();
            return true;
        },
        ["RangeTest"] = () => Mod(ModType.RangetestConfig, m => m.RangeTest, ShowRangeTest),
        ["Serial"] = () => Mod(ModType.SerialConfig, m => m.Serial, ShowSerial),
        ["Audio"] = () => Mod(ModType.AudioConfig, m => m.Audio, ShowAudio),
        ["RemoteHardware"] = () => Mod(ModType.RemotehardwareConfig, m => m.RemoteHardware, ShowRemoteHardware),
        ["AmbientLighting"] = () => Mod(ModType.AmbientlightingConfig, m => m.AmbientLighting, ShowAmbientLighting),
        ["DetectionSensor"] = () => Mod(ModType.DetectionsensorConfig, m => m.DetectionSensor, ShowDetectionSensor),
        ["Paxcounter"] = () => Mod(ModType.PaxcounterConfig, m => m.Paxcounter, ShowPaxcounter),
        ["MeshBeacon"] = () => Mod(ModType.MeshbeaconConfig, m => m.MeshBeacon, ShowMeshBeacon),
        ["Tak"] = () => Mod(ModType.TakConfig, m => m.Tak, ShowTak),
        ["TrafficManagement"] = () => Mod(ModType.TrafficmanagementConfig, m => m.TrafficManagement, ShowTrafficManagement),
        ["Channels"] = LoadChannelsAsync,
    };

    /// <summary>Our own node: every page is read when the window opens. Sequential: one request, its
    /// answer, then the next; slow boards (Heltec) drop requests that arrive in a burst.</summary>
    private async System.Threading.Tasks.Task RequestAllConfigsAsync()
    {
        try
        {
            _loadingDone = false;
            _missingSections.Clear();
            UpdateControls();
            ApplyTargetCapabilities();

            var pages = PageOrder.Where(PageIsLoaded).ToList();
            for (int i = 0; i < pages.Count; i++)
            {
                if (_closed) return;
                UpdateStatus(Loc("StrNcLoadingProgress", i.ToString(), pages.Count.ToString()));
                if (!await ReadPageCoreAsync(pages[i])) _missingSections.Add(PageName(pages[i]));
            }
            if (_closed) return;

            _loadingDone = true;
            UpdateStatus(_missingSections.Count > 0
                ? Loc("StrNcLoadingTimeout", string.Join(", ", _missingSections))
                : Loc("StrNcConfigLoaded"));
            UpdateControls();
        }
        catch (Exception ex)
        {
            UpdateStatus(Loc("StrNcLoadError", ex.Message));
        }
    }

    /// <summary>The eight channels. Our own node: every index is asked, a row that does not answer is left
    /// out. A remote node: the first channel that does not answer ends the reading (the rest would run into
    /// the same time limit), the rows read so far stay, and "try again" goes on where it stopped.</summary>
    private async System.Threading.Tasks.Task<bool> LoadChannelsAsync()
    {
        bool complete = true;
        for (int i = 0; i < 8; i++)
        {
            if (_closed) return false;
            if (PageByPage && _loadedChannels[i] != null) continue;
            Channel? channel = null;
            try { channel = await _target.GetChannelAsync(i, _target.ChannelTimeout); }
            catch (Exception ex) { Logger.Warn($"NodeConfigWindow: channel {i} not read: {ex.Message}"); }
            if (channel != null) { ShowChannel(channel); continue; }
            complete = false;
            if (PageByPage) break;
        }
        FillBeaconOfferChannels(keepChoice: true);
        return PageByPage ? complete : _loadedChannels[0] != null;
    }

    private static bool Got<T>(T? value, Action<T> show) where T : class
    {
        if (value == null) return false;
        show(value);
        return true;
    }

    private async System.Threading.Tasks.Task<bool> Cfg<T>(CfgType type, Func<Config, T?> pick, Action<T> show) where T : class
    {
        var config = await _target.GetConfigAsync(type, _target.SectionTimeout);
        return Got(config == null ? null : pick(config), show);
    }

    private async System.Threading.Tasks.Task<bool> Mod<T>(ModType type, Func<ModuleConfig, T?> pick, Action<T> show) where T : class
    {
        var config = await _target.GetModuleConfigAsync(type, _target.SectionTimeout);
        return Got(config == null ? null : pick(config), show);
    }

    /// <summary>The name of a page as the navigation shows it.</summary>
    private string PageName(string page) => page switch
    {
        "User" => Loc("StrNcNavUser"),
        "Device" => Loc("StrNcNavDevice"),
        "Lora" => Loc("StrNcNavLora"),
        "Position" => Loc("StrNcNavPosition"),
        "Power" => Loc("StrNcNavPower"),
        "Network" => Loc("StrNcNavNetwork"),
        "Display" => Loc("StrNcNavDisplay"),
        "Bluetooth" => Loc("StrNcNavBluetooth"),
        "Security" => Loc("StrNcNavSecurity"),
        "Mqtt" => Loc("StrNcNavMqtt"),
        "Telemetry" => Loc("StrNcNavTelemetry"),
        "NeighborInfo" => Loc("StrNcNavNeighborInfo"),
        "StoreForward" => Loc("StrNcNavStoreForward"),
        "ExtNotif" => Loc("StrNcNavExtNotif"),
        "CannedMsg" => Loc("StrNcNavCannedMsg"),
        "RangeTest" => Loc("StrNcNavRangeTest"),
        "Serial" => Loc("StrNcNavSerial"),
        "MeshBeacon" => Loc("StrNcNavMeshBeacon"),
        "Audio" => Loc("StrNcNavAudio"),
        "RemoteHardware" => Loc("StrNcNavRemoteHw"),
        "AmbientLighting" => Loc("StrNcNavAmbient"),
        "DetectionSensor" => Loc("StrNcNavDetection"),
        "Paxcounter" => Loc("StrNcNavPaxcounter"),
        "Tak" => Loc("StrNcNavTak"),
        "TrafficManagement" => Loc("StrNcNavTrafficManagement"),
        "Channels" => Loc("StrNcNavChannels"),
        _ => page,
    };

    // ========== Showing a section (also after a save, with what was written) ==========

    private void ShowOwner(User user)
    {
        _loadedOwner = user;
        Fill(LongNameTextBox, user.LongName);
        Fill(ShortNameTextBox, user.ShortName);
        IsLicensedCheckBox.IsChecked     = user.IsLicensed;
        IsUnmessagableCheckBox.IsChecked = user.IsUnmessagable;
        UpdateHamPanel();
    }

    private void ShowDevice(DeviceConfig config)
    {
        _loadedDevice = config;
        SelectComboBoxByTag(RoleComboBox, (int)config.Role);
        SelectComboBoxByTag(RebroadcastComboBox, (int)config.RebroadcastMode);
        Fill(NodeInfoIntervalTextBox, Duration(config.NodeInfoBroadcastSecs));
        Fill(TzdefTextBox, config.Tzdef);
        LedHeartbeatCheckBox.IsChecked  = config.LedHeartbeatDisabled;
        DoubleTapCheckBox.IsChecked     = config.DoubleTapAsButtonPress;
        DisableTripleClickCheckBox.IsChecked = config.DisableTripleClick;
        Fill(ButtonGpioTextBox, Pin(config.ButtonGpio));
        Fill(BuzzerGpioTextBox, Pin(config.BuzzerGpio));
        SelectComboBoxByTag(BuzzerModeComboBox, (int)config.BuzzerMode);
    }

    private void ShowPosition(PositionConfig config)
    {
        _loadedPosition = config;
        SelectComboBoxByTag(GpsModeComboBox, (int)config.GpsMode);
        FixedPositionCheckBox.IsChecked  = config.FixedPosition;
        FixedPositionPanel.Visibility    = config.FixedPosition ? Visibility.Visible : Visibility.Collapsed;
        // Lat/lon/alt live in the device's NodeDB entry, not in PositionConfig (same as the Android app and
        // our remote admin): the boxes are filled from what is known about the node.
        _loadedFixedPosition = _target.KnownPosition;
        if (_loadedFixedPosition is { } at)
        {
            Fill(FixedLatTextBox, (at.LatI / 1e7).ToString("0.#######", CultureInfo.InvariantCulture));
            Fill(FixedLonTextBox, (at.LonI / 1e7).ToString("0.#######", CultureInfo.InvariantCulture));
            Fill(FixedAltTextBox, at.Alt.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            // nothing known: the boxes count as untouched, so a node that already is fixed can be saved
            Fill(FixedLatTextBox, string.Empty);
            Fill(FixedLonTextBox, string.Empty);
            Fill(FixedAltTextBox, "0");
        }
        Fill(PosBroadcastSecsTextBox, Duration(config.PositionBroadcastSecs));
        SmartBroadcastCheckBox.IsChecked = config.PositionBroadcastSmartEnabled;
        Fill(MinDistanceTextBox, Number(config.BroadcastSmartMinimumDistance));
        Fill(MinIntervalSecsTextBox, Duration(config.BroadcastSmartMinimumIntervalSecs));
        Fill(GpsUpdateIntervalTextBox, Duration(config.GpsUpdateInterval));
        Fill(GpsRxGpioTextBox, Pin(config.RxGpio));
        Fill(GpsTxGpioTextBox, Pin(config.TxGpio));
        Fill(GpsEnGpioTextBox, Pin(config.GpsEnGpio));
        foreach (var box in PositionFlagsPanel.Children.OfType<CheckBox>())
            box.IsChecked = box.Tag is uint bit && (config.PositionFlags & bit) != 0;
    }

    private void ShowLora(LoRaConfig config)
    {
        _loadedLora = config;
        UpdateHamPanel();   // the call sign message carries TX power and override frequency of this section
        SelectComboBoxByTag(LoraRegionComboBox, (int)config.Region, keepIfNotFound: true);
        LoraUsePresetCheckBox.IsChecked = config.UsePreset;
        SelectComboBoxByTag(LoraPresetComboBox, (int)config.ModemPreset, keepIfNotFound: true);
        LoraPresetComboBox.IsEnabled    = config.UsePreset;
        LoraManualPanel.Visibility      = config.UsePreset ? Visibility.Collapsed : Visibility.Visible;
        Fill(LoraBandwidthTextBox, Number(config.Bandwidth));
        Fill(LoraSpreadFactorTextBox, Number(config.SpreadFactor));
        Fill(LoraCodingRateTextBox, Number(config.CodingRate));
        Fill(HopLimitTextBox, Number(config.HopLimit));
        TxEnabledCheckBox.IsChecked     = config.TxEnabled;
        Fill(TxPowerTextBox, config.TxPower.ToString(CultureInfo.InvariantCulture));
        Fill(LoraChannelNumTextBox, Number(config.ChannelNum));
        LoraOverrideDutyCycleCheckBox.IsChecked = config.OverrideDutyCycle;
        LoraSx126xRxBoostedCheckBox.IsChecked   = config.Sx126XRxBoostedGain;
        LoraIgnoreMqttCheckBox.IsChecked = config.IgnoreMqtt;
        LoraOkToMqttCheckBox.IsChecked   = config.ConfigOkToMqtt;
        // the shortest text that reads back as the same float: 869.4625 used to be shown as 869.463
        Fill(LoraOverrideFreqTextBox, config.OverrideFrequency != 0 ? SettingsNumber.Float(config.OverrideFrequency) : string.Empty);
        Fill(LoraFreqOffsetTextBox, config.FrequencyOffset != 0 ? SettingsNumber.Float(config.FrequencyOffset) : string.Empty);
        SelectComboBoxByTag(LoraFemLnaComboBox, (int)config.FemLnaMode);
        LoraPaFanDisabledCheckBox.IsChecked = config.PaFanDisabled;
        UpdatePresetLegality();
    }

    private void ShowPower(PowerConfig config)
    {
        _loadedPower = config;
        PowerSavingCheckBox.IsChecked = config.IsPowerSaving;
        Fill(ShutdownAfterSecsTextBox, Duration(config.OnBatteryShutdownAfterSecs));
        Fill(WaitBtSecsTextBox, Duration(config.WaitBluetoothSecs));
        Fill(SdsSecsTextBox, Duration(config.SdsSecs));
        Fill(LsSecsTextBox, Duration(config.LsSecs));
        Fill(MinWakeSecsTextBox, Duration(config.MinWakeSecs));
        Fill(AdcMultTextBox, config.AdcMultiplierOverride != 0 ? SettingsNumber.Float(config.AdcMultiplierOverride) : string.Empty);
        Fill(BatteryInaAddrTextBox, config.DeviceBatteryInaAddress > 0 ? $"0x{config.DeviceBatteryInaAddress:X2}" : string.Empty);
    }

    private void ShowNetwork(NetworkConfig config)
    {
        _loadedNetwork = config;
        WifiEnabledCheckBox.IsChecked = config.WifiEnabled;
        Fill(WifiSsidTextBox, config.WifiSsid);
        // our own node hands the password out; a remote node sends a placeholder that it takes back as
        // "unchanged" (writeSecret in AdminModule.cpp)
        Fill(WifiPskBox, config.WifiPsk);
        WifiPskToggle.IsChecked = false;
        UpdateWifiPskMask();
        Fill(NtpServerTextBox, config.NtpServer);
        EthEnabledCheckBox.IsChecked  = config.EthEnabled;
        SelectComboBoxByTag(AddressModeComboBox, (int)config.AddressMode);
        Ipv4Panel.Visibility = (int)config.AddressMode == 1 ? Visibility.Visible : Visibility.Collapsed;
        var ip = config.Ipv4Config;
        Fill(Ipv4IpTextBox, Ipv4Text.Format(ip?.Ip ?? 0));
        Fill(Ipv4GatewayTextBox, Ipv4Text.Format(ip?.Gateway ?? 0));
        Fill(Ipv4SubnetTextBox, Ipv4Text.Format(ip?.Subnet ?? 0));
        Fill(Ipv4DnsTextBox, Ipv4Text.Format(ip?.Dns ?? 0));
        Fill(RsyslogServerTextBox, config.RsyslogServer);
        UdpBroadcastCheckBox.IsChecked = (config.EnabledProtocols & 1) != 0;   // ProtocolFlags.UDP_BROADCAST
        Ipv6EnabledCheckBox.IsChecked  = config.Ipv6Enabled;
    }

    private void ShowDisplay(DisplayConfig config)
    {
        _loadedDisplay = config;
        Fill(ScreenOnSecsTextBox, Duration(config.ScreenOnSecs));
        Fill(AutoCarouselSecsTextBox, Duration(config.AutoScreenCarouselSecs));
        CompassNorthTopCheckBox.IsChecked = config.CompassNorthTop;
        FlipScreenCheckBox.IsChecked      = config.FlipScreen;
        HeadingBoldCheckBox.IsChecked     = config.HeadingBold;
        WakeOnTapCheckBox.IsChecked       = config.WakeOnTapOrMotion;
        Use12hClockCheckBox.IsChecked     = config.Use12HClock;
        UseLongNodeNameCheckBox.IsChecked = config.UseLongNodeName;
        MessageBubblesCheckBox.IsChecked  = config.EnableMessageBubbles;
        BearingsRadarCheckBox.IsChecked   = config.BearingsViewRadar;
        RadarFavoritesCheckBox.IsChecked  = config.RadarFavoritesOnly;
        SelectComboBoxByTag(DisplayUnitsComboBox, (int)config.Units);
        SelectComboBoxByTag(DisplayModeComboBox, (int)config.Displaymode);
        SelectComboBoxByTag(OledTypeComboBox, (int)config.Oled);
        SelectComboBoxByTag(CompassOrientationComboBox, (int)config.CompassOrientation);
    }

    private void ShowBluetooth(BluetoothConfig config)
    {
        _loadedBluetooth = config;
        BtEnabledCheckBox.IsChecked = config.Enabled;
        SelectComboBoxByTag(BtModeComboBox, (int)config.Mode);
        // six digits, leading zeros included: 012345 used to be shown as 12345
        Fill(BtFixedPinTextBox, config.FixedPin > 0 ? SettingsNumber.Pin(config.FixedPin) : string.Empty);
        BtFixedPinTextBox.IsEnabled = (int)config.Mode == 1;
    }

    private (bool Reporting, bool Consent, uint Precision, uint Interval) MapReportOf(MQTTConfig config) =>
        (config.MapReportingEnabled,
         config.MapReportSettings?.ShouldReportLocation == true,
         MapReportRules.EffectivePrecision(config.MapReportSettings?.PositionPrecision ?? 0),
         MapReportRules.EffectiveInterval(config.MapReportSettings?.PublishIntervalSecs ?? 0));

    private void ShowMqtt(MQTTConfig config)
    {
        _loadedMqtt = config;
        MqttEnabledCheckBox.IsChecked      = config.Enabled;
        Fill(MqttAddressTextBox, config.Address);
        Fill(MqttUsernameTextBox, config.Username);
        Fill(MqttPasswordBox, config.Password);
        MqttEncryptionCheckBox.IsChecked   = config.EncryptionEnabled;
        MqttJsonCheckBox.IsChecked         = config.JsonEnabled;
        MqttTlsCheckBox.IsChecked          = config.TlsEnabled;
        Fill(MqttRootTextBox, config.Root);
        MqttProxyCheckBox.IsChecked        = config.ProxyToClientEnabled;
        var map = MapReportOf(config);
        MqttMapReportingCheckBox.IsChecked = map.Reporting;
        MqttMapConsentCheckBox.IsChecked   = map.Consent;
        SelectComboBoxByTag(MqttMapReportPrecisionComboBox, (int)map.Precision);
        // An interval the list does not know is kept as an entry of its own
        if (!MapReportRules.IntervalChoices.Contains(map.Interval) &&
            !MqttMapIntervalComboBox.Items.OfType<ComboBoxItem>().Any(i => i.Tag as string == map.Interval.ToString()))
            MqttMapIntervalComboBox.Items.Add(new ComboBoxItem { Content = Duration(map.Interval), Tag = map.Interval.ToString() });
        SelectComboBoxByTag(MqttMapIntervalComboBox, (int)map.Interval);
        UpdateMapConsentPanel();
        MqttTestResultPanel.Visibility = Visibility.Collapsed;
    }

    private void ShowTelemetry(TelemetryConfig config)
    {
        _loadedTelemetry = config;
        DeviceTelemetryEnabledCheckBox.IsChecked = config.DeviceTelemetryEnabled;
        Fill(DeviceTelemetryIntervalTextBox, Duration(config.DeviceUpdateInterval));
        EnvironmentMeasurementCheckBox.IsChecked = config.EnvironmentMeasurementEnabled;
        Fill(EnvironmentIntervalTextBox, Duration(config.EnvironmentUpdateInterval));
        EnvironmentScreenCheckBox.IsChecked = config.EnvironmentScreenEnabled;
        FahrenheitCheckBox.IsChecked         = config.EnvironmentDisplayFahrenheit;
        AirQualityEnabledCheckBox.IsChecked  = config.AirQualityEnabled;
        Fill(AirQualityIntervalTextBox, Duration(config.AirQualityInterval));
        AirQualityScreenCheckBox.IsChecked   = config.AirQualityScreenEnabled;
        PowerMeasurementCheckBox.IsChecked   = config.PowerMeasurementEnabled;
        Fill(PowerIntervalTextBox, Duration(config.PowerUpdateInterval));
        PowerScreenCheckBox.IsChecked        = config.PowerScreenEnabled;
        HealthMeasurementCheckBox.IsChecked  = config.HealthMeasurementEnabled;
        Fill(HealthIntervalTextBox, Duration(config.HealthUpdateInterval));
        HealthScreenCheckBox.IsChecked       = config.HealthScreenEnabled;
    }

    private void ShowNeighborInfo(NeighborInfoConfig config)
    {
        _loadedNeighborInfo = config;
        NiEnabledCheckBox.IsChecked = config.Enabled;
        Fill(NiIntervalTextBox, Duration(config.UpdateInterval));
        NiTransmitLoraCheckBox.IsChecked = config.TransmitOverLora;
    }

    private void ShowStoreForward(StoreForwardConfig config)
    {
        _loadedStoreForward = config;
        SfEnabledCheckBox.IsChecked    = config.Enabled;
        SfIsServerCheckBox.IsChecked   = config.IsServer;
        SfHeartbeatCheckBox.IsChecked  = config.Heartbeat;
        Fill(SfRecordsTextBox, Number(config.Records));
        Fill(SfHistoryMaxTextBox, Number(config.HistoryReturnMax));
        Fill(SfHistoryWindowTextBox, Number(config.HistoryReturnWindow));
    }

    private void ShowExtNotif(ExternalNotificationConfig config)
    {
        _loadedExtNotif = config;
        EnEnabledCheckBox.IsChecked      = config.Enabled;
        Fill(EnOutputTextBox, Pin(config.Output));
        Fill(EnOutputVibraTextBox, Pin(config.OutputVibra));
        Fill(EnOutputBuzzerTextBox, Pin(config.OutputBuzzer));
        Fill(EnOutputMsTextBox, Number(config.OutputMs));
        EnActiveCheckBox.IsChecked       = config.Active;
        EnUsePwmCheckBox.IsChecked       = config.UsePwm;
        EnUseI2sCheckBox.IsChecked       = config.UseI2SAsBuzzer;
        EnAlertMessageCheckBox.IsChecked = config.AlertMessage;
        EnAlertMessageVibraCheckBox.IsChecked  = config.AlertMessageVibra;
        EnAlertMessageBuzzerCheckBox.IsChecked = config.AlertMessageBuzzer;
        EnAlertBellCheckBox.IsChecked    = config.AlertBell;
        EnAlertBellVibraCheckBox.IsChecked  = config.AlertBellVibra;
        EnAlertBellBuzzerCheckBox.IsChecked = config.AlertBellBuzzer;
        Fill(EnNagTimeoutTextBox, Duration(config.NagTimeout));
    }

    private async System.Threading.Tasks.Task LoadRingtoneAsync()
    {
        string? ringtone = null;
        try { ringtone = await _target.GetRingtoneAsync(_target.ExtraTimeout); }
        catch (Exception ex) { Logger.Warn($"NodeConfigWindow: ringtone not read: {ex.Message}"); }
        ShowRingtone(ringtone);
    }

    /// <summary>Null: the node did not answer, the box stays locked and nothing is written.</summary>
    private void ShowRingtone(string? ringtone)
    {
        _loadedRingtone = ringtone;
        Fill(EnRingtoneTextBox, ringtone ?? string.Empty);
        EnRingtoneTextBox.IsEnabled = ringtone != null;
        EnRingtoneStateText.Visibility = ringtone != null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowCannedMsg(CannedMessageConfig config)
    {
        _loadedCannedMsg = config;
        CmEnabledCheckBox.IsChecked        = config.Enabled;
        CmSendBellCheckBox.IsChecked       = config.SendBell;
        Fill(CmAllowInputSourceTextBox, config.AllowInputSource);
        CmRotary1CheckBox.IsChecked        = config.Rotary1Enabled;
        CmUpdown1CheckBox.IsChecked        = config.Updown1Enabled;
        Fill(CmPinATextBox, Pin(config.InputbrokerPinA));
        Fill(CmPinBTextBox, Pin(config.InputbrokerPinB));
        Fill(CmPinPressTextBox, Pin(config.InputbrokerPinPress));
        SelectComboBoxByTag(CmEventCwCombo, (int)config.InputbrokerEventCw);
        SelectComboBoxByTag(CmEventCcwCombo, (int)config.InputbrokerEventCcw);
        SelectComboBoxByTag(CmEventPressCombo, (int)config.InputbrokerEventPress);
    }

    private async System.Threading.Tasks.Task LoadCannedMessagesAsync()
    {
        string? messages = null;
        try { messages = await _target.GetCannedMessagesAsync(_target.ExtraTimeout); }
        catch (Exception ex) { Logger.Warn($"NodeConfigWindow: canned messages not read: {ex.Message}"); }
        ShowCannedMessages(messages);
    }

    /// <summary>The node keeps the messages in one text, separated by "|"; the box shows one per line.</summary>
    private void ShowCannedMessages(string? messages)
    {
        _loadedCannedMessages = messages;
        Fill(CmMessagesTextBox, messages == null ? string.Empty : CannedMessagesText.ToLines(messages));
        CmMessagesTextBox.IsEnabled = messages != null;
        CmMessagesStateText.Visibility = messages != null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowRangeTest(RangeTestConfig config)
    {
        _loadedRangeTest = config;
        RtEnabledCheckBox.IsChecked = config.Enabled;
        Fill(RtSenderTextBox, Duration(config.Sender));
        RtSaveCheckBox.IsChecked    = config.Save;
        RtClearOnRebootCheckBox.IsChecked = config.ClearOnReboot;
    }

    private void ShowSerial(SerialConfig config)
    {
        _loadedSerial = config;
        SerEnabledCheckBox.IsChecked = config.Enabled;
        SerEchoCheckBox.IsChecked    = config.Echo;
        Fill(SerRxdTextBox, Number(config.Rxd));
        Fill(SerTxdTextBox, Number(config.Txd));
        SelectComboBoxByTag(SerBaudComboBox, (int)config.Baud);
        Fill(SerTimeoutTextBox, Number(config.Timeout));
        SelectComboBoxByTag(SerModeComboBox, (int)config.Mode);
        SerOverrideConsoleCheckBox.IsChecked = config.OverrideConsoleSerialPort;
    }

    private void ShowSecurity(SecurityConfig config)
    {
        _loadedSecurity = config;
        // Public key: base64 display (read-only), same format as the Meshtastic app
        SecPublicKeyTextBox.Text = config.PublicKey != null && config.PublicKey.Length > 0
            ? Convert.ToBase64String(config.PublicKey.ToByteArray())
            : string.Empty;

        // Private key: stored in the box but masked; the toggle reveals it. Only our own node hands it out.
        SecPrivKeyBox.Text = config.PrivateKey != null && config.PrivateKey.Length > 0
            ? Convert.ToBase64String(config.PrivateKey.ToByteArray())
            : string.Empty;
        SecPrivKeyBox.IsReadOnly = !_target.IsLocal;
        if (!_target.IsLocal) SecPrivKeyBox.Text = string.Empty;   // never shown, never read, never written for a remote node
        SecPrivKeyToggle.IsChecked = false;
        SecPrivKeyMaskBox.Visibility = Visibility.Visible;
        SecPrivKeyBox.Visibility     = Visibility.Collapsed;

        var keys = config.AdminKey.ToList();
        Fill(SecAdminKey1TextBox, keys.Count > 0 ? Convert.ToBase64String(keys[0].ToByteArray()) : string.Empty);
        Fill(SecAdminKey2TextBox, keys.Count > 1 ? Convert.ToBase64String(keys[1].ToByteArray()) : string.Empty);
        Fill(SecAdminKey3TextBox, keys.Count > 2 ? Convert.ToBase64String(keys[2].ToByteArray()) : string.Empty);

        SecSerialEnabledCheckBox.IsChecked = config.SerialEnabled;
        SecDebugLogCheckBox.IsChecked      = config.DebugLogApiEnabled;
        SecIsManagedCheckBox.IsChecked     = config.IsManaged;
        SecAdminChannelCheckBox.IsChecked  = config.AdminChannelEnabled;
        SelectComboBoxByTag(SecSignaturePolicyCombo, (int)config.PacketSignaturePolicy);
    }

    private int _beaconOfferInitialIndex;

    private void ShowMeshBeacon(MeshBeaconConfig config)
    {
        _loadedMeshBeacon = config;
        MbListenCheckBox.IsChecked      = (config.Flags & 1) != 0; // FLAG_LISTEN_ENABLED
        MbBroadcastCheckBox.IsChecked   = (config.Flags & 2) != 0; // FLAG_BROADCAST_ENABLED
        MbLegacySplitCheckBox.IsChecked = (config.Flags & 4) != 0; // FLAG_LEGACY_SPLIT
        Fill(MbMessageTextBox, config.BroadcastMessage ?? "");
        // 0 is "the firmware's minimum of one hour"
        Fill(MbIntervalTextBox, Duration(config.BroadcastIntervalSecs > 0 ? config.BroadcastIntervalSecs : 3600));
        Fill(MbOfferSlotTextBox, config.HasBroadcastOfferFrequencySlot ? Number(config.BroadcastOfferFrequencySlot) : string.Empty);
        SelectComboBoxByTag(MbOfferPresetCombo, config.HasBroadcastOfferPreset ? (int)config.BroadcastOfferPreset : -1);
        FillBeaconOfferChannels();
    }

    /// <summary>The channel a beacon offers is picked from the node's own channels (name and key are copied
    /// from the channel on save: the message embeds them). Filled again once the channels are read.</summary>
    private void FillBeaconOfferChannels(bool keepChoice = false)
    {
        // channels that are read after the beacon page was edited do not take the user's choice away
        if (keepChoice && MbOfferChannelCombo.Items.Count > 0 && MbOfferChannelCombo.SelectedIndex != _beaconOfferInitialIndex) return;
        MbOfferChannelCombo.Items.Clear();
        MbOfferChannelCombo.Items.Add(new ComboBoxItem { Content = Loc("StrNcMbOfferChannelNone"), Tag = -1 });
        for (int i = 0; i < 8; i++)
        {
            var raw = _loadedChannels[i];
            if (raw == null || raw.Role == ChannelRole.Disabled) continue;
            var name = string.IsNullOrEmpty(raw.Settings?.Name) ? Loc("StrChannelNumbered", i.ToString()) : raw.Settings!.Name;
            MbOfferChannelCombo.Items.Add(new ComboBoxItem { Content = $"{i}: {name}", Tag = i });
        }
        string? offerName = _loadedMeshBeacon?.BroadcastOfferChannel?.Name;
        int selectIdx = 0;
        if (_loadedMeshBeacon?.BroadcastOfferChannel != null)
        {
            for (int i = 1; i < MbOfferChannelCombo.Items.Count; i++)
            {
                int chIdx = (int)((ComboBoxItem)MbOfferChannelCombo.Items[i]).Tag;
                if ((_loadedChannels[chIdx]?.Settings?.Name ?? "") == (offerName ?? "")) { selectIdx = i; break; }
            }
        }
        // An offer whose channel is not among the channels read (a remote node whose channel page was not
        // opened yet, or a channel that no longer exists) is shown under its own name and stays as it is,
        // instead of looking like "none".
        if (_loadedMeshBeacon?.BroadcastOfferChannel != null && selectIdx == 0)
        {
            MbOfferChannelCombo.Items.Add(new ComboBoxItem { Content = string.IsNullOrEmpty(offerName) ? "?" : offerName, Tag = -2 });
            selectIdx = MbOfferChannelCombo.Items.Count - 1;
        }
        MbOfferChannelCombo.SelectedIndex = selectIdx;
        _beaconOfferInitialIndex = selectIdx;
    }

    private void ShowAudio(AudioConfig config)
    {
        _loadedAudio = config;
        AuEnabledCheckBox.IsChecked = config.Codec2Enabled;
        SelectComboBoxByTag(AuBitrateCombo, (int)config.Bitrate);
        Fill(AuPttTextBox, Number(config.PttPin));
        Fill(AuI2sWsTextBox, Number(config.I2SWs));
        Fill(AuI2sSdTextBox, Number(config.I2SSd));
        Fill(AuI2sDinTextBox, Number(config.I2SDin));
        Fill(AuI2sSckTextBox, Number(config.I2SSck));
    }

    private void ShowRemoteHardware(RemoteHardwareConfig config)
    {
        _loadedRemoteHw = config;
        RhEnabledCheckBox.IsChecked       = config.Enabled;
        RhUndefinedPinsCheckBox.IsChecked = config.AllowUndefinedPinAccess;
    }

    private void ShowAmbientLighting(AmbientLightingConfig config)
    {
        _loadedAmbient = config;
        AlLedStateCheckBox.IsChecked = config.LedState;
        Fill(AlCurrentTextBox, Number(config.Current));
        Fill(AlRedTextBox, Number(config.Red));
        Fill(AlGreenTextBox, Number(config.Green));
        Fill(AlBlueTextBox, Number(config.Blue));
    }

    private void ShowDetectionSensor(DetectionSensorConfig config)
    {
        _loadedDetection = config;
        DsEnabledCheckBox.IsChecked = config.Enabled;
        Fill(DsNameTextBox, config.Name ?? "");
        Fill(DsPinTextBox, Number(config.MonitorPin));
        SelectComboBoxByTag(DsTriggerCombo, (int)config.DetectionTriggerType);
        DsPullupCheckBox.IsChecked  = config.UsePullup;
        DsBellCheckBox.IsChecked    = config.SendBell;
        Fill(DsMinBroadcastTextBox, Duration(config.MinimumBroadcastSecs));
        Fill(DsStateBroadcastTextBox, Duration(config.StateBroadcastSecs));
    }

    private void ShowPaxcounter(PaxcounterConfig config)
    {
        _loadedPaxcounter = config;
        PxEnabledCheckBox.IsChecked = config.Enabled;
        Fill(PxIntervalTextBox, Duration(config.PaxcounterUpdateInterval));
        Fill(PxWifiTextBox, config.WifiThreshold.ToString(CultureInfo.InvariantCulture));
        Fill(PxBleTextBox, config.BleThreshold.ToString(CultureInfo.InvariantCulture));
    }

    private void ShowTak(TAKConfig config)
    {
        _loadedTak = config;
        SelectComboBoxByTag(TakTeamCombo, (int)config.Team);
        SelectComboBoxByTag(TakRoleCombo, (int)config.Role);
    }

    private void ShowTrafficManagement(ModuleConfig.Types.TrafficManagementConfig config)
    {
        _loadedTraffic = config;
        Fill(TmPositionIntervalTextBox, Duration(config.PositionMinIntervalSecs));
        Fill(TmNodeinfoHopsTextBox, Number(config.NodeinfoDirectResponseMaxHops));
        Fill(TmRateWindowTextBox, Duration(config.RateLimitWindowSecs));
        Fill(TmRatePacketsTextBox, Number(config.RateLimitMaxPackets));
        Fill(TmUnknownThresholdTextBox, Number(config.UnknownPacketThreshold));
    }

    private void ShowChannel(Channel channel)
    {
        if (channel.Index < 0 || channel.Index >= 8) return;
        _loadedChannels[channel.Index] = channel;

        bool isActive = channel.Role != ChannelRole.Disabled;
        string given = channel.Settings?.Name ?? "";
        var row = ChannelRow(channel.Index);
        row.Role.Text = channel.Role.ToString();
        row.Name.Text = given.Length > 0 ? given : (isActive ? Loc("StrChannelNumbered", channel.Index.ToString()) : "—");
        row.Up.IsChecked = channel.Settings?.UplinkEnabled ?? false;
        row.Dn.IsChecked = channel.Settings?.DownlinkEnabled ?? false;
        SelectComboBoxByTag(row.Prec, (int)(channel.Settings?.ModuleSettings?.PositionPrecision ?? 0));
        // A disabled channel is not written: its row is shown, dimmed, and cannot be edited
        row.Row.Opacity = isActive ? 1.0 : 0.45;
        row.Up.IsEnabled = row.Dn.IsEnabled = row.Prec.IsEnabled = isActive;
    }
}

/// <summary>The canned messages as the node keeps them ("a|b|c") and as the box shows them (one per line).</summary>
public static class CannedMessagesText
{
    public static string ToLines(string? stored) =>
        string.Join(Environment.NewLine, (stored ?? string.Empty).Split('|'));

    /// <summary>One message per line; empty lines are dropped. A "|" inside a message would split it on
    /// the node, so it is not allowed (false).</summary>
    public static bool TryToStored(string? lines, out string stored)
    {
        var parts = (lines ?? string.Empty).Split('\n').Select(l => l.Trim().TrimEnd('\r').Trim()).Where(l => l.Length > 0).ToList();
        stored = string.Join("|", parts);
        return !parts.Any(p => p.Contains('|'));
    }
}
