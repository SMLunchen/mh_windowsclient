using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Google.Protobuf;
using Mapsui.Tiling.Layers;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;
using AckOutcome = MeshhessenClient.Models.AckOutcome;
using RoutingErrorText = MeshhessenClient.Models.RoutingErrorText;
using Theme = MeshhessenClient.Services.Theme;   // Meshtastic.Protobufs has a Theme too

namespace MeshhessenClient;

public partial class RemoteAdminWindow : Window
{
    private readonly MeshtasticProtocolService _svc;
    private readonly ModelNodeInfo _targetNode;
    private readonly Func<(double lat, double lon)?>? _mapCenterProvider;
    private readonly Func<TileLayer>? _tileLayerFactory;
    private int _timeoutMs;
    private bool _isFavorite;
    private bool _uiReady;
    private bool _lazyMode;
    private string? _remoteFirmwareVersion;
    private readonly HashSet<string> _loadedSections = new();

    // Loaded config state
    private User? _loadedOwner;
    private DeviceConfig? _loadedDevice;
    private PositionConfig? _loadedPosition;
    private LoRaConfig? _loadedLora;
    private BluetoothConfig? _loadedBt;
    private NetworkConfig? _loadedNetwork;
    private DisplayConfig? _loadedDisplay;
    private SecurityConfig? _loadedSecurity;
    private MeshBeaconConfig? _loadedMeshBeacon;
    private readonly Channel?[] _loadedChannels = new Channel?[8];

    // Fixed-position coords as shown when the section was loaded (Android: only setFixedPosition if changed).
    private double _loadedFixedLat;
    private double _loadedFixedLon;
    private int _loadedFixedAlt;
    private bool _loadedFixedHadCoords;

    public RemoteAdminWindow(
        MeshtasticProtocolService svc,
        ModelNodeInfo targetNode,
        int timeoutMs = 30000,
        bool isFavorite = false,
        Func<(double lat, double lon)?>? mapCenterProvider = null,
        Func<TileLayer>? tileLayerFactory = null)
    {
        InitializeComponent();
        MeshhessenClient.Models.ModemPresetInfo.MarkDeprecated(LoraPresetCombo, Loc("StrDeprecated"));
        _svc = svc;
        _targetNode = targetNode;
        _timeoutMs = timeoutMs;
        _isFavorite = isFavorite;
        _mapCenterProvider = mapCenterProvider;
        _tileLayerFactory = tileLayerFactory;

        NodeNameLabel.Text = targetNode.Name;
        NodeIdLabel.Text = targetNode.Id;
        TimeoutBox.Text = (timeoutMs / 1000).ToString();
        _uiReady = true;
        UpdateFavoriteButton();
        PopulateFavoriteNodeCombo();

        Loaded += async (_, _) => await ConnectAndLoadAsync();

        // Win32 quirk (same as TelemetryWindow): when the ACTIVE owned window is
        // destroyed, Windows may activate-and-minimize past the owner — activating
        // the owner BEFORE destruction keeps the main window in front (issue #53).
        Closing += (_, _) => { try { Owner?.Activate(); } catch { } };
    }

    private void TimeoutBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_uiReady) return;
        if (int.TryParse(TimeoutBox.Text, out int secs))
            _timeoutMs = Math.Clamp(secs, 5, 300) * 1000;
    }

    private string Loc(string key) =>
        Application.Current.TryFindResource(key) as string ?? key;

    private void UpdateFavoriteButton()
    {
        FavoriteButton.SetResourceReference(Control.ForegroundProperty, _isFavorite ? Theme.LedWarn : Theme.TextMuted);
        FavoriteButton.ToolTip = _isFavorite
            ? Loc("StrUnfavorite")
            : Loc("StrFavorite");
    }

    /// <param name="dotKey">Colour key of the status lamp (Theme.Led…).</param>
    private void SetStatus(string textKey, string dotKey = Theme.LedOff)
    {
        Dispatcher.Invoke(() =>
        {
            StatusLabel.Text = Loc(textKey);
            StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dotKey);
        });
    }

    private void SetStatusStep(string name, int step, int total)
    {
        Dispatcher.Invoke(() =>
        {
            StatusLabel.Text = $"{name} ({step}/{total})";
            StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, Theme.LedInfo);
        });
    }

    // ===== Connect + Load =====

    private async Task ConnectAndLoadAsync()
    {
        SetStatus("StrRemoteAdminConnecting");
        _loadedSections.Clear();

        // Step 1: Request device metadata (checks connectivity and admin permission)
        var metaResp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId,
            new AdminMessage { GetDeviceMetadataRequest = true },
            _timeoutMs);

        if (metaResp == null)
        {
            // Distinguish a NAK (we know *why* it failed) from a plain timeout.
            var nak = _svc.LastRemoteAdminError;
            SetStatus(nak != null ? "StrRemoteAdminRejected" : "StrRemoteAdminTimeout", Theme.LedAlert);
            Dispatcher.Invoke(() =>
            {
                string msg;
                if (nak != null)
                {
                    msg = string.Format(Loc("StrRemoteAdminNakMsg"), nak.ToString());
                    if (nak == Routing.Types.Error.AdminPublicKeyUnauthorized)
                        msg += "\n\n" + Loc("StrRemoteAdminNakKeyHint");
                    else if (nak is Routing.Types.Error.PkiFailed or Routing.Types.Error.PkiUnknownPubkey)
                        msg += "\n\n" + Loc("StrRemoteAdminNakPkiHint");
                    else if (nak is Routing.Types.Error.MaxRetransmit or Routing.Types.Error.NoRoute)
                        msg += "\n\n" + Loc("StrRemoteAdminNakRadioHint");
                }
                else
                {
                    msg = Loc("StrRemoteAdminTimeoutMsg");
                }
                MessageBox.Show(
                    msg,
                    Loc("StrRemoteAdminTitle"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            });
            return;
        }

        if (metaResp.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetDeviceMetadataResponse)
        {
            var meta = metaResp.GetDeviceMetadataResponse;
            _remoteFirmwareVersion = meta.FirmwareVersion;
            Dispatcher.Invoke(() =>
            {
                FirmwareLabel.Text = meta.FirmwareVersion ?? "-";
                HardwareLabel.Text = meta.HwModel != HardwareModel.Unset ? meta.HwModel.ToString() : "-";
                HopsLabel.Text = _targetNode.Snr != "-" ? _targetNode.Snr : "-";
            });
        }

        // Step 2: Get session key
        await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId,
            new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)8 }, // 8 = SESSIONKEY_CONFIG
            _timeoutMs);

        // Enable tabs so user can navigate
        Dispatcher.Invoke(() => MainTabs.IsEnabled = true);

        // Step 3: Ask user — load everything now, or page by page?
        var loadAll = Dispatcher.Invoke(() =>
            MessageBox.Show(
                Loc("StrRaLoadAllQuestion"),
                Loc("StrRemoteAdminTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) == MessageBoxResult.Yes);

        if (loadAll)
        {
            _lazyMode = false;
            SetStatus("StrRemoteAdminLoading", Theme.LedInfo);
            await LoadAllConfigsAsync();
        }
        else
        {
            _lazyMode = true;
            // Load only the currently visible tab
            await LoadCurrentTabAsync();
        }

        SetStatus("StrRemoteAdminConnected", Theme.LedOk);
        Dispatcher.Invoke(() =>
        {
            SaveButton.IsEnabled = true;
            RefreshButton.IsEnabled = true;
            ReloadTabButton.IsEnabled = true;
        });
    }

    // ===== Lazy tab loading =====

    private async Task LoadCurrentTabAsync()
    {
        var tabIndex = Dispatcher.Invoke(() => MainTabs.SelectedIndex);
        await LoadTabByIndexAsync(tabIndex, force: false);
    }

    private async Task LoadTabByIndexAsync(int tabIndex, bool force = false)
    {
        var section = GetTabSection(tabIndex);
        if (section == null) return; // Control tab — nothing to load
        if (!force && _loadedSections.Contains(section)) return; // Already loaded

        SetStatus("StrRemoteAdminLoading", Theme.LedInfo);

        switch (section)
        {
            case "owner":     await LoadOwnerSectionAsync(); break;
            case "device":    await LoadDeviceSectionAsync(); break;
            case "position":  await LoadPositionSectionAsync(); break;
            case "lora":      await LoadLoraSectionAsync(); break;
            case "bluetooth": await LoadBluetoothSectionAsync(); break;
            case "network":   await LoadNetworkSectionAsync(); break;
            case "display":   await LoadDisplaySectionAsync(); break;
            case "channels":
                Dispatcher.Invoke(() => ChannelsPanel.Children.Clear());
                await LoadChannelsSectionAsync();
                break;
            case "security":  await LoadSecuritySectionAsync(); break;
            case "meshbeacon": await LoadMeshBeaconSectionAsync(); break;
        }

        _loadedSections.Add(section);
        SetStatus("StrRemoteAdminConnected", Theme.LedOk);
    }

    private static string? GetTabSection(int tabIndex) => tabIndex switch
    {
        0 => "owner",
        1 => "device",
        2 => "position",
        3 => "lora",
        4 => "bluetooth",
        5 => "network",
        6 => "display",
        7 => "channels",
        8 => "security",
        9 => "meshbeacon",
        _ => null // Control tab (10)
    };

    private async void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_lazyMode || !MainTabs.IsEnabled) return;
        await LoadTabByIndexAsync(MainTabs.SelectedIndex, force: false);
    }

    // ===== Full load (all sections sequentially) =====

    private async Task LoadAllConfigsAsync()
    {
        const int total = 17; // 9 config sections + 8 channels

        SetStatusStep(Loc("StrRaTabOwner"), 1, total);
        await LoadOwnerSectionAsync(); _loadedSections.Add("owner");
        await Task.Delay(200);

        SetStatusStep(Loc("StrRaTabDevice"), 2, total);
        await LoadDeviceSectionAsync(); _loadedSections.Add("device");
        await Task.Delay(200);

        SetStatusStep(Loc("StrRaTabPosition"), 3, total);
        await LoadPositionSectionAsync(); _loadedSections.Add("position");
        await Task.Delay(200);

        SetStatusStep(Loc("StrRaTabLora"), 4, total);
        await LoadLoraSectionAsync(); _loadedSections.Add("lora");
        await Task.Delay(200);

        SetStatusStep(Loc("StrRaTabBluetooth"), 5, total);
        await LoadBluetoothSectionAsync(); _loadedSections.Add("bluetooth");
        await Task.Delay(200);

        SetStatusStep(Loc("StrRaTabNetwork"), 6, total);
        await LoadNetworkSectionAsync(); _loadedSections.Add("network");
        await Task.Delay(200);

        SetStatusStep(Loc("StrRaTabDisplay"), 7, total);
        await LoadDisplaySectionAsync(); _loadedSections.Add("display");
        await Task.Delay(200);

        SetStatusStep(Loc("StrRaTabSecurity"), 8, total);
        await LoadSecuritySectionAsync(); _loadedSections.Add("security");
        await Task.Delay(200);

        // Channels 0–7
        Dispatcher.Invoke(() => ChannelsPanel.Children.Clear());
        for (int i = 0; i < 8; i++)
        {
            SetStatusStep($"{Loc("StrRaTabChannels")} {i}", 9 + i, total);
            await LoadSingleChannelAsync(i);
            await Task.Delay(180);
        }
        _loadedSections.Add("channels");

        // Mesh Beacon (FW 2.8) — after the channels, so the offer-channel picker is filled
        SetStatusStep(Loc("StrRaTabMeshBeacon"), total, total);
        await LoadMeshBeaconSectionAsync(); _loadedSections.Add("meshbeacon");
    }

    // ===== Individual section loaders =====

    private async Task LoadOwnerSectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId, new AdminMessage { GetOwnerRequest = true }, _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetOwnerResponse)
        {
            _loadedOwner = resp.GetOwnerResponse;
            Dispatcher.Invoke(() => ApplyOwner(_loadedOwner));
        }
    }

    private async Task LoadDeviceSectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId, new AdminMessage { GetConfigRequest = 0 }, _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigResponse &&
            resp.GetConfigResponse.PayloadVariantCase == Config.PayloadVariantOneofCase.Device)
        {
            _loadedDevice = resp.GetConfigResponse.Device;
            Dispatcher.Invoke(() => ApplyDeviceConfig(_loadedDevice));
        }
    }

    private async Task LoadPositionSectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId, new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)1 }, _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigResponse &&
            resp.GetConfigResponse.PayloadVariantCase == Config.PayloadVariantOneofCase.Position)
        {
            _loadedPosition = resp.GetConfigResponse.Position;
            Dispatcher.Invoke(() => ApplyPositionConfig(_loadedPosition));
        }

        // Same as Android: coords come from the node position (NodeDB), not from PositionConfig.
        // If we don't have them yet, request a POSITION reply (CLI: --request-position) and refresh.
        bool missingCoords = (_targetNode.Latitude is null or 0.0) && (_targetNode.Longitude is null or 0.0);
        if (missingCoords)
        {
            try
            {
                await _svc.RequestNodeInfoAsync(_targetNode.NodeId, MeshtasticProtocolService.InfoRequestType.Position);
                var deadline = DateTime.UtcNow.AddMilliseconds(Math.Min(_timeoutMs, 15000));
                while (DateTime.UtcNow < deadline)
                {
                    if (_targetNode.Latitude is double lat && _targetNode.Longitude is double lon &&
                        (lat != 0 || lon != 0))
                        break;
                    await Task.Delay(250);
                }
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"[RemoteAdmin] Position request failed: {ex.Message}");
            }

            if (_loadedPosition != null)
                Dispatcher.Invoke(() => ApplyFixedCoordsFromNode());
        }
    }

    private async Task LoadLoraSectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId, new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)5 }, _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigResponse &&
            resp.GetConfigResponse.PayloadVariantCase == Config.PayloadVariantOneofCase.Lora)
        {
            _loadedLora = resp.GetConfigResponse.Lora;
            Dispatcher.Invoke(() => ApplyLoraConfig(_loadedLora));
        }
    }

    private async Task LoadBluetoothSectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId, new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)6 }, _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigResponse &&
            resp.GetConfigResponse.PayloadVariantCase == Config.PayloadVariantOneofCase.Bluetooth)
        {
            _loadedBt = resp.GetConfigResponse.Bluetooth;
            Dispatcher.Invoke(() => ApplyBluetoothConfig(_loadedBt));
        }
    }

    private async Task LoadNetworkSectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId, new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)3 }, _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigResponse &&
            resp.GetConfigResponse.PayloadVariantCase == Config.PayloadVariantOneofCase.Network)
        {
            _loadedNetwork = resp.GetConfigResponse.Network;
            Dispatcher.Invoke(() => ApplyNetworkConfig(_loadedNetwork));
        }
    }

    private async Task LoadDisplaySectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId, new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)4 }, _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigResponse &&
            resp.GetConfigResponse.PayloadVariantCase == Config.PayloadVariantOneofCase.Display)
        {
            _loadedDisplay = resp.GetConfigResponse.Display;
            Dispatcher.Invoke(() => ApplyDisplayConfig(_loadedDisplay));
        }
    }

    private async Task LoadSecuritySectionAsync()
    {
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId,
            new AdminMessage { GetConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ConfigType)(uint)AdminMessage.Types.ConfigType.SecurityConfig },
            _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigResponse &&
            resp.GetConfigResponse.PayloadVariantCase == Config.PayloadVariantOneofCase.Security)
        {
            _loadedSecurity = resp.GetConfigResponse.Security;
            Dispatcher.Invoke(() => ApplySecurityConfig(_loadedSecurity));
        }
    }

    private async Task LoadMeshBeaconSectionAsync()
    {
        // Module exists only from firmware 2.8 — skip the round trip on older targets.
        if (!FirmwareCaps.AtLeast(_remoteFirmwareVersion, 2, 8))
        {
            Dispatcher.Invoke(() => RaMbUnsupportedText.Visibility = Visibility.Visible);
            return;
        }
        var resp = await _svc.SendRemoteAdminRequestAsync(
            _targetNode.NodeId,
            new AdminMessage { GetModuleConfigRequest = (global::Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType)16 }, // MESHBEACON
            _timeoutMs);
        if (resp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetModuleConfigResponse &&
            resp.GetModuleConfigResponse.PayloadVariantCase == ModuleConfig.PayloadVariantOneofCase.MeshBeacon)
        {
            _loadedMeshBeacon = resp.GetModuleConfigResponse.MeshBeacon;
            Dispatcher.Invoke(() => ApplyMeshBeaconConfig(_loadedMeshBeacon));
        }
    }

    private void ApplyMeshBeaconConfig(MeshBeaconConfig c)
    {
        RaMbUnsupportedText.Visibility = Visibility.Collapsed;
        RaMbListen.IsChecked      = (c.Flags & 1) != 0;
        RaMbBroadcast.IsChecked   = (c.Flags & 2) != 0;
        RaMbLegacySplit.IsChecked = (c.Flags & 4) != 0;
        RaMbMessage.Text  = c.BroadcastMessage ?? "";
        RaMbInterval.Text = (c.BroadcastIntervalSecs > 0 ? c.BroadcastIntervalSecs : 3600).ToString();
        RaMbOfferSlot.Text = c.HasBroadcastOfferFrequencySlot ? c.BroadcastOfferFrequencySlot.ToString() : string.Empty;
        SelectComboByTag(RaMbOfferPresetCombo, c.HasBroadcastOfferPreset ? (int)c.BroadcastOfferPreset : -1);

        // Offer channel: "unchanged" keeps whatever is set (channels tab may not be
        // loaded); explicit picks come from the remote channel table once loaded.
        RaMbOfferChannelCombo.Items.Clear();
        string current = string.IsNullOrEmpty(c.BroadcastOfferChannel?.Name)
            ? Loc("StrNcMbOfferChannelNone")
            : c.BroadcastOfferChannel!.Name;
        RaMbOfferChannelCombo.Items.Add(new ComboBoxItem
        {
            Content = string.Format(Loc("StrRaMbOfferUnchanged"), current), Tag = -2
        });
        RaMbOfferChannelCombo.Items.Add(new ComboBoxItem { Content = Loc("StrNcMbOfferChannelNone"), Tag = -1 });
        for (int i = 0; i < 8; i++)
        {
            var ch = _loadedChannels[i];
            if (ch == null || ch.Role == ChannelRole.Disabled) continue;
            var name = string.IsNullOrEmpty(ch.Settings?.Name) ? string.Format(Loc("StrChannelNumbered"), i) : ch.Settings!.Name;
            RaMbOfferChannelCombo.Items.Add(new ComboBoxItem { Content = $"{i}: {name}", Tag = i });
        }
        RaMbOfferChannelCombo.SelectedIndex = 0;
    }

    private async Task LoadChannelsSectionAsync()
    {
        for (int i = 0; i < 8; i++)
        {
            await LoadSingleChannelAsync(i);
            await Task.Delay(180);
        }
    }

    private async Task LoadSingleChannelAsync(int index)
    {
        // Try twice — remote channel responses can be lossy.
        // NOTE: ch.Index in the response is often 0 (firmware default) even for non-zero
        // channels, so we do NOT validate it against the requested index — we simply trust
        // that the response belongs to the channel we just asked for.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var chResp = await _svc.SendRemoteAdminRequestAsync(
                _targetNode.NodeId,
                new AdminMessage { GetChannelRequest = (uint)(index + 1) }, // Protocol is 1-based: 1 = ch0, 2 = ch1 …
                _timeoutMs);

            if (chResp?.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetChannelResponse)
            {
                var ch = chResp.GetChannelResponse;
                _loadedChannels[index] = ch;
                Dispatcher.Invoke(() => AddOrUpdateChannelRow(index, ch));
                return;
            }

            if (attempt == 0) await Task.Delay(400);
        }
        // Still failed — insert placeholder row so user can retry
        Dispatcher.Invoke(() => AddOrUpdateChannelRow(index, null));
    }

    // ===== Apply config to UI =====

    private void ApplyOwner(User u)
    {
        OwnerShortName.Text = u.ShortName ?? "";
        OwnerLongName.Text  = u.LongName  ?? "";
        OwnerLicensed.IsChecked = u.IsLicensed;
    }

    private void ApplyDeviceConfig(DeviceConfig d)
    {
        SelectComboByTag(DeviceRoleCombo, (int)d.Role);
        DeviceNodeInfoInterval.Text = d.NodeInfoBroadcastSecs.ToString();
    }

    private void ApplyPositionConfig(PositionConfig p)
    {
        SelectComboByTag(PosGpsMode, (int)p.GpsMode);
        EnsureBroadcastIntervalItems();
        SelectBroadcastIntervalSecs(p.PositionBroadcastSecs);
        PosBroadcastSmart.IsChecked = p.PositionBroadcastSmartEnabled;
        PosGpsUpdateInterval.Text = p.GpsUpdateInterval.ToString();
        PosFixedEnabled.IsChecked = p.FixedPosition;
        // Android: lat/lon/alt come from the NodeDB entry for this node, not from PositionConfig.
        ApplyFixedCoordsFromNode();
    }

    private void ApplyFixedCoordsFromNode()
    {
        if (_targetNode.Latitude is double lat && _targetNode.Longitude is double lon &&
            (lat != 0 || lon != 0))
        {
            // Proto stores 1e-7° → up to 7 decimal places (matches Android UI).
            PosFixedLat.Text = lat.ToString("0.#######", CultureInfo.InvariantCulture);
            PosFixedLon.Text = lon.ToString("0.#######", CultureInfo.InvariantCulture);
            _loadedFixedLat = lat;
            _loadedFixedLon = lon;
            _loadedFixedHadCoords = true;
        }
        else
        {
            _loadedFixedHadCoords = false;
        }

        if (_targetNode.Altitude is int alt)
        {
            PosFixedAlt.Text = alt.ToString(CultureInfo.InvariantCulture);
            _loadedFixedAlt = alt;
        }
        else if (string.IsNullOrWhiteSpace(PosFixedAlt.Text))
        {
            PosFixedAlt.Text = "0";
            _loadedFixedAlt = 0;
        }
    }

    private void ApplyLoraConfig(LoRaConfig l)
    {
        SelectComboByTag(LoraRegionCombo, (int)l.Region);
        SelectComboByTag(LoraPresetCombo, (int)l.ModemPreset);
        LoraHopLimit.Text  = l.HopLimit.ToString();
        LoraTxPower.Text   = l.TxPower.ToString();
        LoraTxEnabled.IsChecked = l.TxEnabled;
    }

    private void ApplyBluetoothConfig(BluetoothConfig b)
    {
        BtEnabled.IsChecked = b.Enabled;
        SelectComboByTag(BtModeCombo, (int)b.Mode);
        BtPin.Text = b.FixedPin.ToString();
    }

    private void ApplyNetworkConfig(NetworkConfig n)
    {
        WifiEnabled.IsChecked  = n.WifiEnabled;
        WifiSsid.Text          = n.WifiSsid ?? "";
        WifiPsk.Password       = n.WifiPsk  ?? "";
        EthEnabled.IsChecked   = n.EthEnabled;
        NtpServer.Text         = n.NtpServer ?? "";
    }

    private void ApplyDisplayConfig(DisplayConfig d)
    {
        DisplayTimeout.Text  = d.ScreenOnSecs.ToString();
        DisplayFlipScreen.IsChecked = d.FlipScreen;
        SelectComboByTag(DisplayUnitsCombo, (int)d.Units);
        SelectComboByTag(OledTypeCombo, (int)d.Oled);
    }

    private void ApplySecurityConfig(SecurityConfig s)
    {
        // FIX: display keys as base64 (same format as Meshtastic app), not hex
        SecPublicKey.Text = s.PublicKey != null && s.PublicKey.Length > 0
            ? Convert.ToBase64String(s.PublicKey.ToByteArray())
            : string.Empty;

        var keys = s.AdminKey.ToList();
        SecAdminKey1.Text = keys.Count > 0 ? Convert.ToBase64String(keys[0].ToByteArray()) : string.Empty;
        SecAdminKey2.Text = keys.Count > 1 ? Convert.ToBase64String(keys[1].ToByteArray()) : string.Empty;
        SecAdminKey3.Text = keys.Count > 2 ? Convert.ToBase64String(keys[2].ToByteArray()) : string.Empty;

        SecAdminChannelEnabled.IsChecked = s.AdminChannelEnabled;
        SecIsManaged.IsChecked           = s.IsManaged;
        SecSerialEnabled.IsChecked       = s.SerialEnabled;
        SecDebugLogEnabled.IsChecked     = s.DebugLogApiEnabled;
        SelectComboByTag(SecSignaturePolicyCombo, (int)s.PacketSignaturePolicy);
    }

    private void PopulateFavoriteNodeCombo()
    {
        FavoriteNodeCombo.Items.Clear();
        var nodes = _svc.GetKnownNodes()
            .Where(kv => kv.Key != _targetNode.NodeId)
            .OrderBy(kv => kv.Value.Name);
        foreach (var kv in nodes)
            FavoriteNodeCombo.Items.Add(new ComboBoxItem
            {
                Tag     = kv.Key,
                Content = $"{kv.Value.Name}  (!{kv.Key:x8})"
            });
        if (FavoriteNodeCombo.Items.Count > 0)
            FavoriteNodeCombo.SelectedIndex = 0;
    }

    private void AddOrUpdateChannelRow(int index, Channel? ch)
    {
        // Remove old row for this index if present
        var old = ChannelsPanel.Children.OfType<Border>()
            .FirstOrDefault(b => b.Tag is int t && t == index);
        if (old != null) ChannelsPanel.Children.Remove(old);

        var border = new Border
        {
            Tag = index,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 6, 0, 6),
            Margin  = new Thickness(0, 0, 0, 2)
        };
        border.SetResourceReference(Border.BorderBrushProperty, Theme.Border);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });

        void AddCell(int col, string text, bool bold = false, string? fgKey = null)
        {
            var tb = new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            };
            if (fgKey != null) tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
        }

        if (ch == null)
        {
            AddCell(0, index.ToString(), true, Theme.Alert);
            AddCell(1, "—", fgKey: Theme.Alert);
            AddCell(2, Loc("StrRemoteAdminChannelFailed"), fgKey: Theme.Alert);
            AddCell(3, "", fgKey: Theme.Alert);
        }
        else
        {
            var name = ch.Settings?.Name ?? "";
            var psk  = ch.Settings?.Psk != null ? Convert.ToBase64String(ch.Settings.Psk.ToByteArray()) : "";
            var role = ch.Role.ToString();
            AddCell(0, index.ToString(), true);
            AddCell(1, role);
            AddCell(2, name);
            AddCell(3, psk.Length > 0 ? $"PSK: {psk[..Math.Min(16, psk.Length)]}…" : Loc("StrRaNoPsk"));
        }

        // Per-channel reload button
        var reloadBtn = new Button
        {
            Content = "⟳",
            Width = 24,
            Height = 22,
            FontSize = 13,
            Padding = new Thickness(0),
            ToolTip = Loc("StrRemoteAdminChannelReload"),
            Tag = index,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        reloadBtn.Click += async (_, _) => await ReloadSingleChannelAsync(index);
        Grid.SetColumn(reloadBtn, 4);
        grid.Children.Add(reloadBtn);

        border.Child = grid;

        // Insert at correct position (by index order)
        int insertPos = ChannelsPanel.Children.Count;
        for (int i = 0; i < ChannelsPanel.Children.Count; i++)
        {
            if (ChannelsPanel.Children[i] is Border b && b.Tag is int t && t > index)
            {
                insertPos = i;
                break;
            }
        }
        ChannelsPanel.Children.Insert(insertPos, border);
    }

    private async Task ReloadSingleChannelAsync(int index)
    {
        SetStatus("StrRemoteAdminLoading", Theme.LedInfo);
        await LoadSingleChannelAsync(index);
        SetStatus("StrRemoteAdminConnected", Theme.LedOk);
    }

    // ===== Save =====

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_loadedMeshBeacon != null && Utf8Text.ByteCount(RaMbMessage.Text.Trim()) > 60)
        {
            MessageBox.Show(Loc("StrNcMbMessageTooLong"), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Name limits are UTF-8 BYTES on the wire; the TARGET node's firmware decides:
        // 2.8 clamps long names to 24 bytes, older firmware allowed 39.
        if (_loadedOwner != null)
        {
            int longMax = FirmwareCaps.AtLeast(_remoteFirmwareVersion, 2, 8)
                ? Utf8Text.LongNameMaxBytes : Utf8Text.LongNameMaxBytesLegacy;
            if (Utf8Text.ByteCount(OwnerLongName.Text.Trim()) > longMax)
            {
                MessageBox.Show(string.Format(Loc("StrLongNameTooLong"), longMax),
                    Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (Utf8Text.ByteCount(OwnerShortName.Text.Trim()) > Utf8Text.ShortNameMaxBytes)
            {
                MessageBox.Show(Loc("StrShortNameTooLong"),
                    Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        SaveButton.IsEnabled = false;
        SetStatus("StrRemoteAdminSaving", Theme.LedWarn);

        try
        {
            // Every write is tracked: the target answers each with a routing ACK or — since FW 2.8.3 — a NAK
            // that names why it refused. Before, the window reported "saved" as soon as the packets were out.
            // The transaction start is waited for, so a refusal (no admin key, expired session) ends the save
            // before anything else is sent.
            var begin = await BeginEditConfirmedAsync();
            if (begin.IsNak)
            {
                ReportRefusedWrite("StrRaWriteBegin", begin.Error);
                return;
            }
            var batch = new List<PendingWrite>();
            await Task.Delay(300);

            // Owner
            if (_loadedOwner != null)
            {
                var newOwner = _loadedOwner.Clone();
                newOwner.ShortName  = OwnerShortName.Text.Trim();
                newOwner.LongName   = OwnerLongName.Text.Trim();
                newOwner.IsLicensed = OwnerLicensed.IsChecked == true;
                await QueueWriteAsync(batch, "StrRaTabOwner", new AdminMessage { SetOwner = newOwner });
            }

            // Device config
            if (_loadedDevice != null)
            {
                var d = _loadedDevice.Clone();
                d.Role = (Role)(GetComboTag(DeviceRoleCombo) ?? 0);
                if (uint.TryParse(DeviceNodeInfoInterval.Text, out var ni)) d.NodeInfoBroadcastSecs = ni;
                await QueueWriteAsync(batch, "StrRaTabDevice", new AdminMessage { SetConfig = new Config { Device = d } });
            }

            // Position config — mirrors Meshtastic Android RadioConfig:
            // setConfig(position) always; setFixedPosition only when coords changed;
            // removeFixedPosition when turning fixed off.
            if (_loadedPosition != null)
            {
                var p = _loadedPosition.Clone();
                p.GpsMode = (GpsMode)(GetComboTag(PosGpsMode) ?? 1);
                if (GetComboTag(PosBroadcastInterval) is int broadcastSecs)
                    p.PositionBroadcastSecs = (uint)broadcastSecs;
                p.PositionBroadcastSmartEnabled = PosBroadcastSmart.IsChecked == true;
                p.GpsUpdateInterval = uint.TryParse(PosGpsUpdateInterval.Text, out var gu) ? gu : 0;
                bool fixedEnabled = PosFixedEnabled.IsChecked == true;
                bool wasFixed = _loadedPosition.FixedPosition;
                p.FixedPosition = fixedEnabled;
                await QueueWriteAsync(batch, "StrRaTabPosition", new AdminMessage { SetConfig = new Config { Position = p } });

                if (fixedEnabled &&
                    TryParseCoord(PosFixedLat.Text, out var lat) &&
                    TryParseCoord(PosFixedLon.Text, out var lon))
                {
                    int alt = ParseAltitude(PosFixedAlt.Text);
                    bool coordsChanged = !_loadedFixedHadCoords
                        || Math.Abs(lat - _loadedFixedLat) > 1e-7
                        || Math.Abs(lon - _loadedFixedLon) > 1e-7
                        || alt != _loadedFixedAlt
                        || !wasFixed;

                    if (coordsChanged)
                    {
                        await QueueWriteAsync(batch, "StrRaTabPosition",
                            new AdminMessage { SetFixedPosition = new Position
                            {
                                LatitudeI  = (int)(lat * 1e7),
                                LongitudeI = (int)(lon * 1e7),
                                Altitude   = alt,
                                Time       = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                            }});
                        // Android MeshService.handleReceivedPosition after setFixedPosition
                        _targetNode.Latitude  = lat;
                        _targetNode.Longitude = lon;
                        _targetNode.Altitude  = alt;
                    }
                }
                else if (!fixedEnabled && wasFixed)
                {
                    await QueueWriteAsync(batch, "StrRaTabPosition", new AdminMessage { RemoveFixedPosition = true });
                }
            }

            // LoRa config
            if (_loadedLora != null)
            {
                var l = _loadedLora.Clone();
                l.Region      = (Region)(GetComboTag(LoraRegionCombo) ?? 0);
                l.ModemPreset = (ModemPreset)(GetComboTag(LoraPresetCombo) ?? 0);
                if (uint.TryParse(LoraHopLimit.Text, out var hl)) l.HopLimit = hl;
                if (int.TryParse(LoraTxPower.Text, out var tp))   l.TxPower  = tp;
                l.TxEnabled = LoraTxEnabled.IsChecked == true;
                await QueueWriteAsync(batch, "StrRaTabLora", new AdminMessage { SetConfig = new Config { Lora = l } });
            }

            // Bluetooth config
            if (_loadedBt != null)
            {
                var b = _loadedBt.Clone();
                b.Enabled = BtEnabled.IsChecked == true;
                b.Mode    = (global::Meshtastic.Protobufs.Config.Types.BluetoothConfig.Types.PairingMode)(uint)(GetComboTag(BtModeCombo) ?? 0);
                if (uint.TryParse(BtPin.Text, out var pin)) b.FixedPin = pin;
                await QueueWriteAsync(batch, "StrRaTabBluetooth", new AdminMessage { SetConfig = new Config { Bluetooth = b } });
            }

            // Network config
            if (_loadedNetwork != null)
            {
                var n = _loadedNetwork.Clone();
                n.WifiEnabled = WifiEnabled.IsChecked == true;
                n.WifiSsid    = WifiSsid.Text.Trim();
                n.WifiPsk     = WifiPsk.Password;
                n.EthEnabled  = EthEnabled.IsChecked == true;
                n.NtpServer   = NtpServer.Text.Trim();
                await QueueWriteAsync(batch, "StrRaTabNetwork", new AdminMessage { SetConfig = new Config { Network = n } });
            }

            // Display config
            if (_loadedDisplay != null)
            {
                var d = _loadedDisplay.Clone();
                if (uint.TryParse(DisplayTimeout.Text, out var dto)) d.ScreenOnSecs = dto;
                d.FlipScreen = DisplayFlipScreen.IsChecked == true;
                d.Units    = (global::Meshtastic.Protobufs.Config.Types.DisplayConfig.Types.DisplayUnits)(uint)(GetComboTag(DisplayUnitsCombo) ?? 0);
                d.Oled     = (global::Meshtastic.Protobufs.Config.Types.DisplayConfig.Types.OledType)(uint)(GetComboTag(OledTypeCombo) ?? 0);
                await QueueWriteAsync(batch, "StrRaTabDisplay", new AdminMessage { SetConfig = new Config { Display = d } });
            }

            // Security config
            if (_loadedSecurity != null)
            {
                var s = _loadedSecurity.Clone();
                s.AdminChannelEnabled = SecAdminChannelEnabled.IsChecked == true;
                s.IsManaged           = SecIsManaged.IsChecked           == true;
                s.SerialEnabled       = SecSerialEnabled.IsChecked       == true;
                s.DebugLogApiEnabled  = SecDebugLogEnabled.IsChecked     == true;
                // Signing policy (FW 2.8): default Compatible; enforcement is firmware-side
                s.PacketSignaturePolicy =
                    (global::Meshtastic.Protobufs.Config.Types.SecurityConfig.Types.PacketSignaturePolicy)(GetComboTag(SecSignaturePolicyCombo) ?? 0);

                // Rebuild admin keys from the three text boxes
                s.AdminKey.Clear();
                foreach (var box in new[] { SecAdminKey1.Text.Trim(), SecAdminKey2.Text.Trim(), SecAdminKey3.Text.Trim() })
                {
                    if (string.IsNullOrEmpty(box)) continue;
                    try { s.AdminKey.Add(Google.Protobuf.ByteString.CopyFrom(Convert.FromBase64String(box))); }
                    catch { /* skip malformed key */ }
                }

                await QueueWriteAsync(batch, "StrRaTabSecurity", new AdminMessage { SetConfig = new Config { Security = s } });
            }

            // Mesh Beacon (FW 2.8) — clone-and-update; broadcast_targets stay untouched
            if (_loadedMeshBeacon != null)
            {
                var mb = _loadedMeshBeacon.Clone();
                uint mbFlags = 0;
                if (RaMbListen.IsChecked == true)      mbFlags |= 1;
                if (RaMbBroadcast.IsChecked == true)   mbFlags |= 2;
                if (RaMbLegacySplit.IsChecked == true) mbFlags |= 4;
                mb.Flags = mbFlags;
                mb.BroadcastMessage = Utf8Text.Clamp(RaMbMessage.Text.Trim(), 60);
                mb.BroadcastIntervalSecs = uint.TryParse(RaMbInterval.Text, out var mbi) ? Math.Max(3600u, mbi) : 3600u;

                int presetTag = GetComboTag(RaMbOfferPresetCombo) ?? -1;
                if (presetTag >= 0) mb.BroadcastOfferPreset = (ModemPreset)presetTag;
                else mb.ClearBroadcastOfferPreset();

                if (uint.TryParse(RaMbOfferSlot.Text, out var mbSlot) && mbSlot > 0)
                    mb.BroadcastOfferFrequencySlot = mbSlot;
                else
                    mb.ClearBroadcastOfferFrequencySlot();

                int chTag = RaMbOfferChannelCombo.SelectedItem is ComboBoxItem mbCi && mbCi.Tag is int mbT ? mbT : -2;
                if (chTag >= 0 && _loadedChannels[chTag]?.Settings is { } mbOffer)
                    mb.BroadcastOfferChannel = new ChannelSettings { Name = mbOffer.Name, Psk = mbOffer.Psk };
                else if (chTag == -1)
                    mb.BroadcastOfferChannel = null;
                // chTag == -2 → "unverändert": the clone keeps the current offer

                await QueueWriteAsync(batch, "StrRaTabMeshBeacon",
                    new AdminMessage { SetModuleConfig = new ModuleConfig { MeshBeacon = mb } });
            }

            await QueueWriteAsync(batch, "StrRaWriteCommit", new AdminMessage { CommitEditSettings = true }, paceMs: 0);

            await ReportBatchAsync(batch);
        }
        catch (Exception ex)
        {
            SetStatus("StrRemoteAdminError", Theme.LedAlert);
            Dispatcher.Invoke(() => MessageBox.Show(
                $"{Loc("StrRemoteAdminErrorMsg")}\n{ex.Message}", Loc("StrRemoteAdminTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error));
        }
        finally
        {
            Dispatcher.Invoke(() => SaveButton.IsEnabled = true);
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false;
        ReloadTabButton.IsEnabled = false;
        SaveButton.IsEnabled = false;
        MainTabs.IsEnabled = false;
        _svc.ClearRemoteSessionKey(_targetNode.NodeId);
        await ConnectAndLoadAsync();
    }

    private async void ReloadTabButton_Click(object sender, RoutedEventArgs e)
    {
        ReloadTabButton.IsEnabled = false;
        var tabIndex = MainTabs.SelectedIndex;
        // Remove from loaded set to force reload
        var section = GetTabSection(tabIndex);
        if (section != null) _loadedSections.Remove(section);
        await LoadTabByIndexAsync(tabIndex, force: true);
        ReloadTabButton.IsEnabled = true;
    }

    // ===== Write confirmation =====

    /// <summary>One tracked write of a save: which part it was and the target's pending answer.</summary>
    private sealed record PendingWrite(string LabelKey, Task<AckOutcome> Outcome);

    /// <summary>How long the target gets to answer a write — at least 20 s, a relayed answer takes its time.</summary>
    private TimeSpan WriteAckTimeout => TimeSpan.FromMilliseconds(Math.Max(_timeoutMs, 20000));

    /// <summary>Send one write of a save batch at the usual pace and remember its pending answer.</summary>
    private async Task QueueWriteAsync(List<PendingWrite> batch, string labelKey, AdminMessage msg, int paceMs = 200)
    {
        var outcome = await _svc.SendRemoteAdminWriteTrackedAsync(_targetNode.NodeId, msg, WriteAckTimeout);
        batch.Add(new PendingWrite(labelKey, outcome));
        if (paceMs > 0) await Task.Delay(paceMs);
    }

    /// <summary>begin_edit_settings, waited for. An expired session key (the target keeps one for 300 s — easily
    /// exceeded while editing) is renewed once: before FW 2.8.3 such a save was acknowledged and silently
    /// dropped.</summary>
    private async Task<AckOutcome> BeginEditConfirmedAsync()
    {
        var timeout = TimeSpan.FromSeconds(Math.Min(15, WriteAckTimeout.TotalSeconds));
        var outcome = await _svc.SendRemoteAdminWriteConfirmedAsync(_targetNode.NodeId,
            new AdminMessage { BeginEditSettings = true }, timeout);
        if (outcome.IsNak && outcome.Error == Routing.Types.Error.AdminBadSessionKey)
        {
            Services.Logger.Warn("[RemoteAdmin] session key refused — fetching a fresh one and retrying");
            _svc.ClearRemoteSessionKey(_targetNode.NodeId);
            var meta = await _svc.SendRemoteAdminRequestAsync(_targetNode.NodeId,
                new AdminMessage { GetDeviceMetadataRequest = true }, _timeoutMs);
            if (meta != null)
                outcome = await _svc.SendRemoteAdminWriteConfirmedAsync(_targetNode.NodeId,
                    new AdminMessage { BeginEditSettings = true }, timeout);
        }
        return outcome;
    }

    /// <summary>Reason line for a refused write, with the hint that fits the error.</summary>
    private string RefusalText(Routing.Types.Error error)
    {
        var text = RoutingErrorText.Describe(error);
        if (error is Routing.Types.Error.PkiFailed or Routing.Types.Error.PkiUnknownPubkey)
            text += "\n" + Loc("StrRemoteAdminNakPkiHint");
        return text;
    }

    private void ReportRefusedWrite(string labelKey, Routing.Types.Error error)
    {
        SetStatus("StrRemoteAdminRejected", Theme.LedAlert);
        Dispatcher.Invoke(() => MessageBox.Show(
            string.Format(Loc("StrRaWriteRefused"), Loc(labelKey), RefusalText(error)),
            Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Warning));
    }

    /// <summary>Wait for the answers of a save batch and say what the target did with it: everything
    /// confirmed, parts refused (with the reason), or parts unanswered.</summary>
    private async Task ReportBatchAsync(List<PendingWrite> batch)
    {
        SetStatus("StrRaWaitingAck", Theme.LedWarn);
        var outcomes = await Task.WhenAll(batch.Select(w => w.Outcome));
        var refused = batch.Zip(outcomes).Where(x => x.Second.IsNak).ToList();
        var silent  = batch.Zip(outcomes).Where(x => x.Second.TimedOut).Select(x => Loc(x.First.LabelKey)).Distinct().ToList();
        Services.Logger.Warn($"[RemoteAdmin] save: {outcomes.Count(o => o.IsAck)} acked, {refused.Count} refused, " +
            $"{outcomes.Count(o => o.TimedOut)} unanswered of {batch.Count}");

        if (refused.Count > 0)
        {
            SetStatus("StrRemoteAdminRejected", Theme.LedAlert);
            var lines = refused.Select(x => $"• {Loc(x.First.LabelKey)}: {RefusalText(x.Second.Error)}").Distinct();
            Dispatcher.Invoke(() => MessageBox.Show(
                string.Format(Loc("StrRaSaveRefused"), string.Join("\n", lines)),
                Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Warning));
            return;
        }
        if (silent.Count > 0)
        {
            SetStatus("StrRaSaveUnconfirmed", Theme.LedWarn);
            Dispatcher.Invoke(() => MessageBox.Show(
                string.Format(Loc("StrRaSaveUnconfirmedMsg"), string.Join(", ", silent)),
                Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Warning));
            return;
        }

        SetStatus("StrRemoteAdminSaved", Theme.LedOk);
        // An ACK from firmware before 2.8.3 only proves arrival: it acknowledged refused writes as well.
        var msg = Loc("StrRaSaveConfirmedMsg");
        if (!FirmwareCaps.NaksRefusedAdminWrites(_remoteFirmwareVersion))
            msg += "\n\n" + Loc("StrRaSaveLegacyNote");
        Dispatcher.Invoke(() => MessageBox.Show(msg, Loc("StrRemoteAdminTitle"),
            MessageBoxButton.OK, MessageBoxImage.Information));
    }

    /// <summary>A single write outside a save (reboot, shutdown, NodeDB reset, favourite): show the sent
    /// state at once, then what the target answered. Returns true when it was acknowledged.</summary>
    private async Task<bool> ConfirmSingleWriteAsync(string labelKey, string dotKey, AdminMessage msg)
    {
        SetStatus(labelKey, dotKey);
        AckOutcome outcome;
        try
        {
            outcome = await _svc.SendRemoteAdminWriteConfirmedAsync(_targetNode.NodeId, msg, WriteAckTimeout);
        }
        catch (Exception ex)
        {
            SetStatus("StrRemoteAdminError", Theme.LedAlert);
            MessageBox.Show($"{Loc("StrRemoteAdminErrorMsg")}\n{ex.Message}", Loc("StrRemoteAdminTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        if (outcome.IsNak)
        {
            ReportRefusedWrite(labelKey, outcome.Error);
            return false;
        }
        Dispatcher.Invoke(() =>
        {
            StatusLabel.Text = $"{Loc(labelKey)} – {Loc(outcome.IsAck ? "StrRaAckConfirmed" : "StrRaAckNone")}";
        });
        return outcome.IsAck;
    }

    // ===== Control tab =====

    private async void RebootButton_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Loc("StrRemoteAdminRebootConfirm"), Loc("StrRemoteAdminTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await ConfirmSingleWriteAsync("StrRemoteAdminRebooting", Theme.LedWarn, new AdminMessage { RebootSeconds = 3 });
    }

    private async void ShutdownButton_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Loc("StrRemoteAdminShutdownConfirm"), Loc("StrRemoteAdminTitle"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await ConfirmSingleWriteAsync("StrRemoteAdminShutdown", Theme.LedOff, new AdminMessage { ShutdownSeconds = 3 });
    }

    private async void NodeDbResetButton_Click(object sender, RoutedEventArgs e)
    {
        // Remote node: the "reset our internal DB" option doesn't apply.
        var dlg = new NodeDbResetDialog(showInternalOption: false) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        // nodedb_reset value == keepFavorites → wipe favorites means sending false.
        await ConfirmSingleWriteAsync("StrRaNodeDbResetSent", Theme.LedWarn, new AdminMessage { NodedbReset = !dlg.WipeFavorites });
    }

    // ===== Favorite button =====

    private async void FavoriteButton_Click(object sender, RoutedEventArgs e)
    {
        _isFavorite = !_isFavorite;
        UpdateFavoriteButton();
        try
        {
            if (_isFavorite)
                await _svc.AddFavoriteNodeAsync(_targetNode.NodeId);
            else
                await _svc.RemoveFavoriteNodeAsync(_targetNode.NodeId);
        }
        catch (Exception ex)
        {
            // Revert UI state on failure
            _isFavorite = !_isFavorite;
            UpdateFavoriteButton();
            MessageBox.Show(
                $"{Loc("StrRemoteAdminErrorMsg")}\n{ex.Message}",
                Loc("StrRemoteAdminTitle"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void AddFavoriteNode_Click(object sender, RoutedEventArgs e)
    {
        if (FavoriteNodeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not uint nodeId) return;
        // Sequenced like the Android app: the contact goes out only with a public key (an empty one could
        // overwrite the key the target holds — older firmware persisted it), set_favorite_node only after the
        // target acknowledged add_contact (the firmware ignores favourites for nodes it does not hold), and
        // the result is the real ACK/NAK instead of a fixed 750 ms pause and an unconditional "done".
        var ackTimeout = TimeSpan.FromSeconds(30);
        uint? contactPkt = await _svc.SendRemoteAddContactAsync(_targetNode.NodeId, nodeId);
        if (contactPkt == null)
        {
            MessageBox.Show(string.Format(Loc("StrRaFavoriteNoKey"), item.Content),
                Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        // Only the target's own ack counts — the implicit ack our node mints when a relay repeats the
        // packet says nothing about whether the target holds the contact yet.
        var contactAck = await _svc.WaitForAckOutcomeAsync(contactPkt.Value, ackTimeout, _targetNode.NodeId);
        if (!contactAck.IsAck)
        {
            MessageBox.Show(string.Format(Loc("StrRaFavoriteAckFailed"), item.Content, AckFailureText(contactAck)),
                Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var favAck = await _svc.SendRemoteAdminWriteConfirmedAsync(_targetNode.NodeId,
            new AdminMessage { SetFavoriteNode = nodeId }, ackTimeout); // field 39
        if (favAck.IsAck)
            MessageBox.Show(string.Format(Loc("StrRaFavoritesAdded"), item.Content),
                Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(string.Format(Loc("StrRaFavoriteAckFailed"), item.Content, AckFailureText(favAck)),
                Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Why a write did not get its acknowledgement: the NAK's reason, or "no answer".</summary>
    private string AckFailureText(AckOutcome outcome) =>
        outcome.IsNak ? RoutingErrorText.Describe(outcome.Error) : Loc("StrRaAckNone");

    private async void RemoveFavoriteNode_Click(object sender, RoutedEventArgs e)
    {
        if (FavoriteNodeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not uint nodeId) return;
        var outcome = await _svc.SendRemoteAdminWriteConfirmedAsync(_targetNode.NodeId,
            new AdminMessage { RemoveFavoriteNode = nodeId }, TimeSpan.FromSeconds(30));
        if (outcome.IsAck)
            MessageBox.Show(
                string.Format(Loc("StrRaFavoritesRemoved"), item.Content),
                Loc("StrRemoteAdminTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(string.Format(Loc("StrRaFavoriteRemoveFailed"), item.Content, AckFailureText(outcome)),
                Loc("StrRemoteAdminTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    // ===== Helpers =====

    private static void SelectComboByTag(ComboBox combo, int tagValue)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (item.Tag is string ts && int.TryParse(ts, out int tv) && tv == tagValue)
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static int? GetComboTag(ComboBox combo)
    {
        if (combo.SelectedItem is ComboBoxItem item && item.Tag is string ts &&
            int.TryParse(ts, out int v))
            return v;
        return null;
    }

    /// <summary>Populate 3–24 h choices (Tag = seconds). Keeps a one-off item if the node
    /// already has a non-hour value so we don't silently rewrite it on save.</summary>
    private void EnsureBroadcastIntervalItems()
    {
        if (PosBroadcastInterval.Items.Count > 0) return;
        for (int h = 3; h <= 24; h++)
        {
            PosBroadcastInterval.Items.Add(new ComboBoxItem
            {
                Tag = (h * 3600).ToString(),
                Content = string.Format(Loc("StrRaPosBroadcastIntervalHours"), h)
            });
        }
    }

    private void SelectBroadcastIntervalSecs(uint secs)
    {
        EnsureBroadcastIntervalItems();

        // Drop any previous "current custom" entry (not a clean 3–24 h option).
        for (int i = PosBroadcastInterval.Items.Count - 1; i >= 0; i--)
        {
            if (PosBroadcastInterval.Items[i] is ComboBoxItem { Tag: string ts } item &&
                int.TryParse(ts, out int tagSecs) &&
                (tagSecs < 3 * 3600 || tagSecs > 24 * 3600 || tagSecs % 3600 != 0))
            {
                PosBroadcastInterval.Items.RemoveAt(i);
            }
        }

        foreach (ComboBoxItem item in PosBroadcastInterval.Items)
        {
            if (item.Tag is string ts && int.TryParse(ts, out int tagSecs) && tagSecs == (int)secs)
            {
                PosBroadcastInterval.SelectedItem = item;
                return;
            }
        }

        // Non-standard value from the node — keep it selectable until the user picks hours.
        var custom = new ComboBoxItem
        {
            Tag = secs.ToString(),
            Content = string.Format(Loc("StrRaPosBroadcastIntervalCustom"), secs)
        };
        PosBroadcastInterval.Items.Insert(0, custom);
        PosBroadcastInterval.SelectedItem = custom;
    }

    /// <summary>Parse lat/lon accepting invariant (dot) or current-culture (comma) decimals.</summary>
    private static bool TryParseCoord(string text, out double value)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }

    private static int ParseAltitude(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var alt) ||
            int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out alt))
            return alt;
        return 0;
    }

    private void PosPickFromMap_Click(object sender, RoutedEventArgs e)
    {
        double initLat = 50.5, initLon = 9.0;
        if (TryParseCoord(PosFixedLat.Text, out var parsedLat) &&
            TryParseCoord(PosFixedLon.Text, out var parsedLon) &&
            (parsedLat != 0 || parsedLon != 0))
        {
            initLat = parsedLat;
            initLon = parsedLon;
        }
        else if (_mapCenterProvider?.Invoke() is { } center)
        {
            initLat = center.lat;
            initLon = center.lon;
        }

        var picker = new MapPickerWindow(initLat, initLon, _tileLayerFactory) { Owner = this };
        if (picker.ShowDialog() == true && picker.SelectedPosition.HasValue)
        {
            var (lat, lon) = picker.SelectedPosition.Value;
            PosFixedLat.Text = lat.ToString("0.#######", CultureInfo.InvariantCulture);
            PosFixedLon.Text = lon.ToString("0.#######", CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(PosFixedAlt.Text))
                PosFixedAlt.Text = "0";
            PosFixedEnabled.IsChecked = true;
        }
    }

}
