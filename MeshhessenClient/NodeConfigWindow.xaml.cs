using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using Theme = MeshhessenClient.Services.Theme;   // Meshtastic.Protobufs has a Theme too

namespace MeshhessenClient;

/// <summary>
/// The settings of a node, page by page. Reading and writing go through <see cref="INodeConfigTarget"/>:
/// our own node (<see cref="LocalNodeConfigTarget"/>) or a remote one (<see cref="RemoteNodeConfigTarget"/>).
/// The parts: this file (navigation, helpers, small UI events),
/// <c>NodeConfigWindow.Load.cs</c> (reading the sections and filling the form),
/// <c>NodeConfigWindow.Pages.cs</c> (the state of each page, reading page by page, following the connection),
/// <c>NodeConfigWindow.Save.cs</c> (checking the form, building the sections, writing what changed) and
/// <c>NodeConfigWindow.Actions.cs</c> (restart, switch off, factory reset, what the target can do).
/// </summary>
public partial class NodeConfigWindow : Window
{
    /// <summary>Replaced for our own node when the client reconnects (<see cref="RebindProtocolService"/>).</summary>
    private INodeConfigTarget _target;
    private Func<(double lat, double lon)?>? _mapCenterProvider;
    private Func<(double lat, double lon)?>? _myPosProvider;
    private Func<Mapsui.Tiling.Layers.TileLayer>? _tileLayerFactory;

    // What the node reported: the base every section of a save is built from (clone, then the form values)
    private User?                      _loadedOwner;
    private DeviceConfig?              _loadedDevice;
    private PositionConfig?            _loadedPosition;
    private LoRaConfig?                _loadedLora;
    private PowerConfig?               _loadedPower;
    private NetworkConfig?             _loadedNetwork;
    private DisplayConfig?             _loadedDisplay;
    private MQTTConfig?                _loadedMqtt;
    private TelemetryConfig?           _loadedTelemetry;
    private BluetoothConfig?           _loadedBluetooth;
    private NeighborInfoConfig?        _loadedNeighborInfo;
    private StoreForwardConfig?        _loadedStoreForward;
    private ExternalNotificationConfig? _loadedExtNotif;
    private CannedMessageConfig?       _loadedCannedMsg;
    private RangeTestConfig?           _loadedRangeTest;
    private SerialConfig?              _loadedSerial;
    private SecurityConfig?            _loadedSecurity;
    private MeshBeaconConfig?          _loadedMeshBeacon;
    private AudioConfig?               _loadedAudio;
    private RemoteHardwareConfig?      _loadedRemoteHw;
    private AmbientLightingConfig?     _loadedAmbient;
    private DetectionSensorConfig?     _loadedDetection;
    private PaxcounterConfig?          _loadedPaxcounter;
    private TAKConfig?                 _loadedTak;
    private ModuleConfig.Types.TrafficManagementConfig? _loadedTraffic;
    private string?                    _loadedRingtone;
    private string?                    _loadedCannedMessages;
    private (int LatI, int LonI, int Alt)? _loadedFixedPosition;
    private readonly Channel?[] _loadedChannels = new Channel?[8];

    /// <summary>The text every box was filled with. A box that still shows it was not touched, and its value
    /// is the loaded one, whatever the text would parse to.</summary>
    private readonly Dictionary<TextBox, string> _shown = new();

    private bool _loadingDone;
    private bool _closed;   // stops the reading of further sections

    // Map Tag → content panel
    private Dictionary<string, FrameworkElement> _panels = new();

    /// <summary>The window for our own node.</summary>
    public NodeConfigWindow(MeshtasticProtocolService protocolService, Func<(double lat, double lon)?>? mapCenterProvider = null, Func<(double lat, double lon)?>? myPosProvider = null, Func<Mapsui.Tiling.Layers.TileLayer>? tileLayerFactory = null)
        : this(new LocalNodeConfigTarget(protocolService), mapCenterProvider, myPosProvider, tileLayerFactory)
    {
    }

    /// <summary>The window for any node that can be read and written through <paramref name="target"/>.</summary>
    public NodeConfigWindow(INodeConfigTarget target, Func<(double lat, double lon)?>? mapCenterProvider = null, Func<(double lat, double lon)?>? myPosProvider = null, Func<Mapsui.Tiling.Layers.TileLayer>? tileLayerFactory = null)
    {
        InitializeComponent();
        Dialog = DefaultDialog;
        MeshhessenClient.Models.ModemPresetInfo.MarkDeprecated(LoraPresetComboBox, Loc("StrDeprecated"));
        // Owned, modeless window: closing it would otherwise minimize the main window (issue #53).
        Closing += (_, _) => { try { Owner?.Activate(); } catch { } };
        _target = target;
        Closed += (_, _) => _closed = true;
        _mapCenterProvider = mapCenterProvider;
        _myPosProvider = myPosProvider;
        _tileLayerFactory = tileLayerFactory;

        _panels = new Dictionary<string, FrameworkElement>
        {
            ["User"]        = PanelUser,
            ["Device"]      = PanelDevice,
            ["Lora"]        = PanelLora,
            ["Position"]    = PanelPosition,
            ["Power"]       = PanelPower,
            ["Network"]     = PanelNetwork,
            ["Display"]     = PanelDisplay,
            ["Bluetooth"]   = PanelBluetooth,
            ["Mqtt"]        = PanelMqtt,
            ["Telemetry"]   = PanelTelemetry,
            ["NeighborInfo"] = PanelNeighborInfo,
            ["StoreForward"] = PanelStoreForward,
            ["ExtNotif"]    = PanelExtNotif,
            ["CannedMsg"]   = PanelCannedMsg,
            ["RangeTest"]   = PanelRangeTest,
            ["Serial"]      = PanelSerial,
            ["MeshBeacon"]  = PanelMeshBeacon,
            ["Audio"]           = PanelAudio,
            ["RemoteHardware"]  = PanelRemoteHardware,
            ["AmbientLighting"] = PanelAmbientLighting,
            ["DetectionSensor"] = PanelDetectionSensor,
            ["Paxcounter"]      = PanelPaxcounter,
            ["Tak"]             = PanelTak,
            ["TrafficManagement"] = PanelTrafficManagement,
            ["Security"]    = PanelSecurity,
            ["Channels"]    = PanelChannels,
        };

        InitPrecisionComboBoxes();
        InitStaticLists();
        ApplyRemoteAppearance();
        AttachSession();
        Activated += Window_Activated;

        Loaded += (s, e) =>
        {
            // Select first real item (User)
            foreach (ListBoxItem item in NavList.Items)
                if (item.Tag is string) { NavList.SelectedItem = item; break; }
            _navReady = true;

            if (PageByPage)
            {
                // A remote node: nothing is asked for until a page is opened. The page that is shown first
                // waits for its "read now", so opening the window puts no packet on the mesh.
                ApplyTargetCapabilities();
                UpdateStatus(Loc("StrRnStatusOpen"));
                UpdateControls();
            }
            else
            {
                LoadTask = RequestAllConfigsAsync();
            }
        };
    }

    /// <summary>Completes when every section was asked for (answered or not).</summary>
    public System.Threading.Tasks.Task LoadTask { get; private set; } = System.Threading.Tasks.Task.CompletedTask;

    // ========== Navigation ==========

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not ListBoxItem item || item.Tag is not string tag) return;

        foreach (var panel in _panels.Values)
            panel.Visibility = Visibility.Collapsed;

        if (_panels.TryGetValue(tag, out var selected))
            selected.Visibility = Visibility.Visible;

        if (!PageByPage) return;
        UpdateBanner();
        // a page of a remote node is read when the user opens it (not the one the window selects itself)
        if (_navReady)
        {
            _pageWanted = tag;
            _ = ReadWantedPageAsync();
        }
    }

    private void SelectPanel(string tag)
    {
        foreach (var entry in NavList.Items)
            if (entry is ListBoxItem item && item.Tag as string == tag) { NavList.SelectedItem = item; item.BringIntoView(); return; }
    }

    private ListBoxItem? NavItem(string tag) =>
        NavList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag as string == tag);

    // ========== Helpers ==========

    // Small delay between write commands in the Save path
    private static System.Threading.Tasks.Task Delay() =>
        System.Threading.Tasks.Task.Delay(300);

    private string Loc(string key, params string[] args)
    {
        var raw = (string?)Application.Current.TryFindResource(key) ?? key;
        for (int i = 0; i < args.Length; i++)
            raw = raw.Replace($"{{{i}}}", args[i]);
        return raw;
    }

    private void UpdateStatus(string text)
    {
        if (Dispatcher.CheckAccess()) StatusText.Text = text;
        else Dispatcher.BeginInvoke(() => StatusText.Text = text);
    }

    /// <summary>Fills a box and remembers the text, see <see cref="_shown"/>.</summary>
    private void Fill(TextBox box, string? text)
    {
        box.Text = text ?? string.Empty;
        _shown[box] = box.Text;
    }

    private bool Untouched(TextBox box) => _shown.TryGetValue(box, out var shown) && shown == box.Text;

    /// <summary>The word for the firmware's "never" (INT32_MAX seconds).</summary>
    private string NeverWord => Loc("StrNcNever");

    private string Duration(uint seconds) => DurationText.Format(seconds, NeverWord);

    private static string Number(uint value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>GPIO boxes are empty for "not set" (0).</summary>
    private static string Pin(uint value) => value > 0 ? Number(value) : string.Empty;

    // ========== ComboBox helpers ==========

    private static void SelectComboBoxByTag(ComboBox cb, int tag, bool keepIfNotFound = false) =>
        Helpers.ComboTags.Select(cb, tag, keepIfNotFound);

    private static int GetComboBoxTag(ComboBox cb)
    {
        if (cb.SelectedItem is ComboBoxItem item)
        {
            if (item.Tag is string s && int.TryParse(s, out int v)) return v;
            if (item.Tag is int n) return n;
        }
        return 0;
    }

    // ========== Precision ComboBox helpers ==========

    private static readonly (string LabelKey, string Distance, uint Value)[] PrecisionOptions =
    {
        ("StrNcPrecNone", "",       0),
        ("",              "~23km",  10),
        ("",              "~11km",  11),
        ("",              "~5.7km", 12),
        ("",              "~2.9km", 13),
        ("",              "~1.4km", 14),
        ("",              "~720m",  15),
        ("",              "~360m",  16),
        ("",              "~180m",  17),
        ("",              "~90m",   18),
        ("",              "~45m",   19),
        ("StrNcPrecExact","",       32),
    };

    private string PrecisionLabel(int index)
    {
        var (key, dist, _) = PrecisionOptions[index];
        if (!string.IsNullOrEmpty(key)) return Loc(key);
        return dist;
    }

    private (CheckBox Up, CheckBox Dn, ComboBox Prec, TextBlock Role, TextBlock Name, Grid Row) ChannelRow(int index) => index switch
    {
        0 => (Ch0Uplink, Ch0Downlink, Ch0Precision, Ch0Role, Ch0Name, ChRow0),
        1 => (Ch1Uplink, Ch1Downlink, Ch1Precision, Ch1Role, Ch1Name, ChRow1),
        2 => (Ch2Uplink, Ch2Downlink, Ch2Precision, Ch2Role, Ch2Name, ChRow2),
        3 => (Ch3Uplink, Ch3Downlink, Ch3Precision, Ch3Role, Ch3Name, ChRow3),
        4 => (Ch4Uplink, Ch4Downlink, Ch4Precision, Ch4Role, Ch4Name, ChRow4),
        5 => (Ch5Uplink, Ch5Downlink, Ch5Precision, Ch5Role, Ch5Name, ChRow5),
        6 => (Ch6Uplink, Ch6Downlink, Ch6Precision, Ch6Role, Ch6Name, ChRow6),
        _ => (Ch7Uplink, Ch7Downlink, Ch7Precision, Ch7Role, Ch7Name, ChRow7),
    };

    private void InitPrecisionComboBoxes()
    {
        for (int ch = 0; ch < 8; ch++)
        {
            var cb = ChannelRow(ch).Prec;
            cb.Items.Clear();
            for (int i = 0; i < PrecisionOptions.Length; i++)
            {
                var (_, _, value) = PrecisionOptions[i];
                cb.Items.Add(new ComboBoxItem { Content = PrecisionLabel(i), Tag = value.ToString() });
            }
            cb.SelectedIndex = 0;
        }
        InitMapReportComboBoxes();
    }

    /// <summary>The map report takes 12 to 15 bits and nothing else: the firmware replaces any other value by
    /// 14 without a word, so the list offers exactly what it accepts.</summary>
    private void InitMapReportComboBoxes()
    {
        MqttMapReportPrecisionComboBox.Items.Clear();
        for (int i = 0; i < PrecisionOptions.Length; i++)
        {
            uint value = PrecisionOptions[i].Value;
            if (value < MapReportRules.MinPrecision || value > MapReportRules.MaxPrecision) continue;
            MqttMapReportPrecisionComboBox.Items.Add(new ComboBoxItem { Content = PrecisionLabel(i), Tag = value.ToString() });
        }
        SelectComboBoxByTag(MqttMapReportPrecisionComboBox, (int)MapReportRules.DefaultPrecision);

        MqttMapIntervalComboBox.Items.Clear();
        foreach (uint secs in MapReportRules.IntervalChoices)
            MqttMapIntervalComboBox.Items.Add(new ComboBoxItem { Content = Duration(secs), Tag = secs.ToString() });
        MqttMapIntervalComboBox.SelectedIndex = 0;
        UpdateMapConsentPanel();
    }

    private void MqttMapReporting_Changed(object sender, RoutedEventArgs e) => UpdateMapConsentPanel();

    /// <summary>The consent block belongs to "map reporting": shown with it, and it says so when the tick
    /// that actually makes the node publish is missing.</summary>
    private void UpdateMapConsentPanel()
    {
        if (MqttMapConsentPanel == null) return;
        bool reporting = MqttMapReportingCheckBox.IsChecked == true;
        MqttMapConsentPanel.Visibility = reporting ? Visibility.Visible : Visibility.Collapsed;
        MqttMapConsentMissingText.Visibility =
            MapReportRules.ConsentMissing(reporting, MqttMapConsentCheckBox.IsChecked == true) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ========== UI events ==========

    private void WifiPskToggle_Checked(object sender, RoutedEventArgs e)
    {
        // Reveal: hide mask, show real TextBox
        WifiPskMaskBox.Visibility = Visibility.Collapsed;
        WifiPskBox.Visibility     = Visibility.Visible;
        WifiPskBox.Focus();
        WifiPskToggle.ToolTip = Application.Current.TryFindResource("StrNcHidePassword");
    }

    private void WifiPskToggle_Unchecked(object sender, RoutedEventArgs e)
    {
        UpdateWifiPskMask();
        WifiPskBox.Visibility     = Visibility.Collapsed;
        WifiPskMaskBox.Visibility = Visibility.Visible;
        WifiPskToggle.ToolTip = Application.Current.TryFindResource("StrNcShowPassword");
    }

    /// <summary>The mask over the password box: bullets when the node holds a password, the hint otherwise.</summary>
    private void UpdateWifiPskMask()
    {
        bool has = WifiPskBox.Text.Length > 0;
        WifiPskMaskBox.Text      = has ? new string('●', Math.Min(WifiPskBox.Text.Length, 16)) : Loc("StrNcWifiPskHint");
        WifiPskMaskBox.FontStyle = has ? FontStyles.Normal : FontStyles.Italic;
        if (has)
            WifiPskMaskBox.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
        else
            WifiPskMaskBox.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, Theme.TextMuted);
    }

    private void SecPrivKeyToggle_Checked(object sender, RoutedEventArgs e)
    {
        SecPrivKeyMaskBox.Visibility = Visibility.Collapsed;
        SecPrivKeyBox.Visibility     = Visibility.Visible;
        SecPrivKeyBox.Focus();
        SecPrivKeyToggle.ToolTip = Application.Current.TryFindResource("StrNcHidePassword");
    }

    private void SecPrivKeyToggle_Unchecked(object sender, RoutedEventArgs e)
    {
        SecPrivKeyBox.Visibility     = Visibility.Collapsed;
        SecPrivKeyMaskBox.Visibility = Visibility.Visible;
        SecPrivKeyToggle.ToolTip = Application.Current.TryFindResource("StrNcShowPassword");
    }

    /// <summary>Licensed operation is switched on with a call sign (<c>set_ham_mode</c>) where the target
    /// takes it: our own node, when it is not licensed yet and its LoRa section is read (the message carries
    /// TX power and override frequency).</summary>
    private bool HamModeOffered =>
        _target is { IsLocal: true, TakesHamMode: true } && _loadedOwner is { IsLicensed: false } && _loadedLora != null;

    private void IsLicensed_Changed(object sender, RoutedEventArgs e)
    {
        UpdateHamPanel();
        UpdatePresetLegality();   // the hint about regions for licensed operators depends on the tick
    }

    private void UpdateHamPanel()
    {
        if (HamCallSignPanel == null || IsLicensedCheckBox == null) return;
        HamCallSignPanel.Visibility = IsLicensedCheckBox.IsChecked == true && HamModeOffered ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LoraUsePresetCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        bool preset = LoraUsePresetCheckBox.IsChecked == true;
        LoraPresetComboBox.IsEnabled = preset;
        if (LoraManualPanel != null)
            LoraManualPanel.Visibility = preset ? Visibility.Collapsed : Visibility.Visible;
        UpdatePresetLegality();
    }

    private void LoraRegionOrPreset_Changed(object sender, SelectionChangedEventArgs e) => UpdatePresetLegality();

    private void AddressModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Ipv4Panel != null)
            Ipv4Panel.Visibility = GetComboBoxTag(AddressModeComboBox) == 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FixedPositionCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (FixedPositionPanel != null)
        {
            FixedPositionPanel.Visibility = FixedPositionCheckBox.IsChecked == true
                ? Visibility.Visible : Visibility.Collapsed;
            if (FixedPositionCheckBox.IsChecked == true)
                RefreshMapCenterHint();
        }
    }

    private void RefreshMapCenterHint()
    {
        if (_mapCenterProvider == null || MapCenterCoordRun == null) return;
        var pos = _mapCenterProvider();
        MapCenterCoordRun.Text = pos.HasValue
            ? $"{pos.Value.lat:F5}, {pos.Value.lon:F5}"
            : "–";
    }

    private void PickFromMap_Click(object sender, RoutedEventArgs e)
    {
        // Get initial center: prefer current fixed-pos values, fall back to mapCenterProvider
        double initLat = 50.5, initLon = 9.0;
        if (SettingsNumber.TryDecimal(FixedLatTextBox.Text, out double parsedLat) &&
            SettingsNumber.TryDecimal(FixedLonTextBox.Text, out double parsedLon) &&
            parsedLat != 0 && parsedLon != 0)
        {
            initLat = parsedLat;
            initLon = parsedLon;
        }
        else if (!_target.IsLocal && _target.KnownPosition is { } known)
        {
            // a remote node: start where that node is known to be, not at the view of the main map
            initLat = known.LatitudeI / 1e7;
            initLon = known.LongitudeI / 1e7;
        }
        else if (_mapCenterProvider != null)
        {
            var center = _mapCenterProvider();
            if (center.HasValue) { initLat = center.Value.lat; initLon = center.Value.lon; }
        }

        var picker = new MapPickerWindow(initLat, initLon, _tileLayerFactory) { Owner = this };
        if (picker.ShowDialog() == true && picker.SelectedPosition.HasValue)
        {
            FixedLatTextBox.Text = picker.SelectedPosition.Value.lat.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
            FixedLonTextBox.Text = picker.SelectedPosition.Value.lon.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
            RefreshMapCenterHint();
        }
    }

    private void UseCurrentPosition_Click(object sender, RoutedEventArgs e)
    {
        var pos = _myPosProvider?.Invoke();
        if (pos == null || (pos.Value.lat == 0 && pos.Value.lon == 0))
        {
            MessageBox.Show(Loc("StrNcNoOwnPosition"), Loc("StrNcUseCurrentPos"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        FixedLatTextBox.Text = pos.Value.lat.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        FixedLonTextBox.Text = pos.Value.lon.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        RefreshMapCenterHint();
    }

    private void BtModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BtFixedPinTextBox != null)
            BtFixedPinTextBox.IsEnabled = GetComboBoxTag(BtModeComboBox) == 1;
    }

    private void TzFromWindows_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            TzdefTextBox.Text = WindowsToPosixTz(TimeZoneInfo.Local);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc("StrErrorDetail", ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string WindowsToPosixTz(TimeZoneInfo tz)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["W. Europe Standard Time"]        = "CET-1CEST,M3.5.0,M10.5.0/3",
            ["Central Europe Standard Time"]   = "CET-1CEST,M3.5.0,M10.5.0/3",
            ["Central European Standard Time"] = "CET-1CEST,M3.5.0,M10.5.0/3",
            ["Romance Standard Time"]          = "CET-1CEST,M3.5.0,M10.5.0/3",
            ["GTB Standard Time"]              = "EET-2EEST,M3.5.0/3,M10.5.0/4",
            ["FLE Standard Time"]              = "EET-2EEST,M3.5.0/3,M10.5.0/4",
            ["E. Europe Standard Time"]        = "EET-2EEST,M3.5.0/3,M10.5.0/4",
            ["GMT Standard Time"]              = "GMT0BST,M3.5.0/1,M10.5.0",
            ["UTC"]                            = "UTC0",
            ["Eastern Standard Time"]          = "EST5EDT,M3.2.0,M11.1.0",
            ["Central Standard Time"]          = "CST6CDT,M3.2.0,M11.1.0",
            ["Mountain Standard Time"]         = "MST7MDT,M3.2.0,M11.1.0",
            ["Pacific Standard Time"]          = "PST8PDT,M3.2.0,M11.1.0",
            ["Tokyo Standard Time"]            = "JST-9",
            ["China Standard Time"]            = "CST-8",
            ["AUS Eastern Standard Time"]      = "AEST-10AEDT,M10.1.0,M4.1.0/3",
        };
        if (map.TryGetValue(tz.Id, out var posix)) return posix;
        var offsetHours = -(int)tz.BaseUtcOffset.TotalHours;
        var offsetStr = offsetHours == 0 ? "0" : $"{offsetHours:+0;-0}";
        return tz.SupportsDaylightSavingTime ? $"STD{offsetStr}DST" : $"STD{offsetStr}";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
