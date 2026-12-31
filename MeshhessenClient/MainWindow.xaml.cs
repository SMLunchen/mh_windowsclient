using System.Collections.ObjectModel;
using System.IO;
using System.IO.Ports;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Styles;
using Mapsui.Projections;
using Mapsui.Tiling.Layers;
using Mapsui.Extensions;
using BruTile;
using BruTile.Predefined;
using NetTopologySuite.Geometries;
using Mapsui.Nts;

namespace MeshhessenClient;

public enum ConnectionStatus
{
    Disconnected,
    Connecting,
    Initializing,
    Ready,
    Disconnecting,
    Error
}

public partial class MainWindow : Window
{
    private IConnectionService? _connectionService;
    private MeshtasticProtocolService _protocolService;
    private Services.ConnectionType _currentConnectionType = Services.ConnectionType.Serial;

    private ObservableCollection<MessageItem> _messages = new();
    private List<MessageItem> _allMessages = new(); // Ungefilterte Liste aller Nachrichten
    private ObservableCollection<Models.NodeInfo> _nodes = new();
    private List<Models.NodeInfo> _allNodes = new(); // Ungefilterte Liste aller Nodes
    private ObservableCollection<ChannelInfo> _channels = new();
    private ObservableCollection<Models.BluetoothDeviceInfo> _bluetoothDevices = new();
    private int _activeChannelIndex = 0;
    private bool _showEncryptedMessages = false;
    private ChannelInfo? _messageChannelFilter = null;
    // The old channel-filter ComboBox is hidden — the sidebar (ConversationList) is now the
    // authoritative selector. This guard stops the ComboBox's programmatic repopulation from
    // firing MessageChannelFilter_Changed and clobbering the sidebar's channel filter.
    private bool _suppressChannelFilterCombo = false;
    private bool _channelsInitialized = false;   // one-time: sidebar auto-selects the primary channel
    private bool _initialScrollDone = false;      // gates lazy-load so the startup scroll-to-bottom isn't hijacked
    private DirectMessagesWindow? _dmWindow = null;
    private bool _dmUnreadPulseActive;

    // Inline (WhatsApp-style) DM state — used when Settings.DmStyle == "inline".
    private readonly ObservableCollection<DmSidebarItem> _dmSidebarItems = new();
    private readonly Dictionary<uint, DmSidebarItem> _dmByPartner = new();
    // Partner -> unix time of the hide, kept until that chat is opened, so every message
    // heard after the hide (the ones that brought the row back) can be highlighted.
    private readonly Dictionary<uint, long> _dmNewSince = new();
    private readonly Dictionary<uint, CancellationTokenSource> _dmHighlightFade = new();
    private static readonly TimeSpan DmFreshHighlightDuration = TimeSpan.FromSeconds(6);
    private uint _currentDmPartner = 0;   // 0 = a channel is open; else the open DM partner node id
    private bool DmInline => _currentSettings.DmStyle == "inline";
    private uint _myNodeId = 0;
    private string _activeStationName = string.Empty;
    private bool _kioskLocked = false;   // kiosk/training mode: true = features hidden
    private bool _settingsDirty = false;         // unsaved changes in the Settings tab
    private bool _suppressDirtyTracking = false;  // true while programmatically loading settings
    private string? _nodeSortColumn = null;

    // Fancy tile view
    // Context-menu target node, captured when the menu OPENS (tile or list row).
    // The node list re-sorts continuously as updates arrive, which can clear
    // SelectedItem while a menu is open — resolving at menu-item click time then
    // silently did nothing, so the captured reference takes priority.
    private Models.NodeInfo? _tileContextNode;
    private System.Windows.Threading.DispatcherTimer? _tileSortFilterTimer;
    private bool _tileSortFilterPending;
    private int _tileColumnCount = 3;
    private Models.NodeInfo? SelectedNodeForMenu =>
        _tileContextNode ?? (NodesListView?.SelectedItem as Models.NodeInfo);

    // Neighbour lines
    private MemoryLayer? _neighborLinesLayer;
    private readonly List<IFeature> _neighborLineFeatures = new();
    private bool _showNeighborLines        = false;
    private bool _neighborAllLinks         = false;   // also RF links between OTHER stations (neighbor info, traceroute)
    private bool _neighborColorByAge       = false;   // false = SNR, true = age
    private bool _neighborPermanent        = false;   // true = ignore 24 h cutoff

    // Node-list advanced filters
    private int  _nodeFilterLastSeenMinutes = 0;
    private bool _nodeFilterHideMqtt        = false;
    private bool _nodeFilterOnlyFavorites   = false;
    private bool _nodeFilterOnlyDirect      = false;   // only direct RF neighbours by our own memory (NodeInfo.Link)
    private bool _nodeFilterShowIgnored     = false;   // ignored nodes (#104) are hidden unless this is on
    private bool _nodeSortAscending = true;
    private LoRaConfig? _currentLoRaConfig;

    // Karte
    private Mapsui.Map? _map;
    // Vektor-Karte (MapLibre GL JS in WebView2)
    private Services.VectorTileCacheService? _vectorTileCache;
    private bool _vectorMapInitStarted = false;  // CoreWebView2 init/navigation kicked off
    private bool _vectorMapReady = false;        // map.html loaded, JS API callable
    private (double Lon, double Lat, int Zoom)? _pendingVectorCenter;  // "Show on map" fired before the vector map was ready
    private MemoryLayer? _nodeLayer;
    private MemoryLayer? _myPosLayer;
    private readonly List<IFeature> _nodeFeatures = new();
    private readonly List<IFeature> _myPosFeatures = new();
    private readonly Dictionary<uint, MPoint> _nodePinPositions = new();
    /// <summary>The spot each node's pin stands on; nodes on the same spot share one pin (Models.NodeStacks).</summary>
    private readonly Dictionary<uint, Models.NodeStacks.Place> _nodePlace = new();
    private readonly Dictionary<uint, MPoint> _waypointPinPositions = new();
    private readonly Dictionary<uint, MemoryLayer> _pathLayers = new();
    // Placeholder until LoadSettings() runs in the constructor; all record defaults apply
    private AppSettings _currentSettings = new();
    private NodeInfo? _mapContextMenuNode;
    private uint? _alertNodeId;  // Stores the node ID for "Show on Map" button

    // Message DB
    private Services.MessageDbManager? _messageDbManager;

    // Traceroute + Reactions
    private readonly Dictionary<uint, TracerouteWindow> _tracerouteWindows = new();
    // Keyed by layerKey: "live_{destId:x8}" for live routes, filename for loaded routes
    private readonly Dictionary<string, MemoryLayer> _tracerouteLayers = new();
    private readonly Dictionary<string, string> _tracerouteNames = new();  // layerKey → display name
    private readonly Dictionary<string, Mapsui.Styles.Color> _tracerouteColors = new(); // layerKey → color
    private int _tracerouteColorIndex = 0;

    // Segment midpoints for click detection (T3)
    private record SegmentHitTarget(MPoint Midpoint, uint FromId, uint ToId, float? CurrentSnr, TraceSegmentKind Kind)
    {
        public bool IsMqtt => Kind is TraceSegmentKind.MqttSuspected or TraceSegmentKind.MqttConfirmed;
    }
    private readonly Dictionary<string, List<SegmentHitTarget>> _tracerouteSegmentHits = new();
    private System.Windows.Point _mapMouseDownPos; // For drag vs click detection

    // Waypoints map layer (W1+W2)
    private MemoryLayer? _waypointLayer;
    private readonly List<TelemetryDatabaseService.WaypointEntry> _waypoints = new();

    // Palette: avoids Blue (my node), Red/custom (other nodes), Orange (common node color)
    private static readonly Mapsui.Styles.Color[] TracerouteColorPalette =
    {
        new(  0, 191, 255, 255), // Deep Sky Blue
        new(174, 234,   0, 255), // Lime
        new(245,   0,  87, 255), // HotPink
        new(170,   0, 255, 255), // Purple
        new(255, 214,   0, 255), // Yellow
        new(  0, 230, 118, 255), // SpringGreen
        new( 29, 233, 182, 255), // Teal
        new(255, 171,  64, 255), // Amber
    };
    // Map from packet-ID → MessageItem (for attaching reactions)
    private readonly Dictionary<uint, MessageItem> _messageById = new();
    // Currently pending reply (set by context menu "Reply")
    private MessageItem? _replyToMessage;

    // Telemetry DB
    private TelemetryDatabaseService? _db;

    // Signal Analysis Background Timer
    private System.Threading.Timer? _analysisTimer;

    // Time Sync
    private System.Threading.Timer? _timeSyncTimer;

    // Node Public Key CSV
    private NodeKeyService? _nodeKeyService;

    // MQTT Proxy
    private MqttProxyService? _mqttProxyService;
    private Services.TelemetryPollingService? _pollingService;

    // Virtual Node
    private Services.VirtualNodeService? _virtualNodeService;

    // Reconnect state
    private ConnectionParameters? _lastConnectionParams;
    private Services.ConnectionType _lastConnectionType;
    private bool _intentionalDisconnect = false;
    private bool _isReconnecting = false;

    // Easter Eggs
    private System.Threading.Timer? _midnightTimer;
    private bool _midnightFiredToday = false;
    private int _logoClickCount = 0;
    private DateTime _lastLogoClick = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();

        // Set version from assembly: title, status bar and Info tab all show the full version incl.
        // revision (e.g. v1.7.3.5). Title/footer used to drop the 4th part, which hid the hotfix
        // level users were asked to report (issue #87).
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        var fullVersionStr = version != null
            ? "v" + version.ToString(version.Revision > 0 ? 4 : 3)
            : "";
        Title = $"Meshhessen Client {fullVersionStr}";
        AboutVersionText.Text = fullVersionStr;
        FooterVersionText.Text = fullVersionStr;

        // Toast click → bring the app to the front (previously clicking did nothing)
        Services.ToastService.Initialize(
            () => Dispatcher.BeginInvoke(() =>
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Show();
                Activate();
                Topmost = true;  // brief topmost pulse reliably steals focus from the shell
                Topmost = false;
            }),
            TryFindResource("StrToastSummaryTitle") as string ?? "{0}"); // i18n-ok: the text comes from StrToastSummaryTitle, the fallback only keeps the format valid

        Loaded += (_, _) => _ = CheckForUpdateAsync();
        _midnightTimer = new System.Threading.Timer(_ => CheckMidnight(), null,
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));

        // Initialize with Serial connection (default)
        _connectionService = new SerialConnectionService();
        _protocolService = new MeshtasticProtocolService(_connectionService);

        // App-wide telemetry polling scheduler (plan managed in the dashboard window)
        _pollingService = new Services.TelemetryPollingService();
        _pollingService.AttachProtocol(_protocolService);

        MessageListView.ItemsSource = _messages;
        NodesListView.ItemsSource = _nodes;
        ChannelsListView.ItemsSource = _channels;
        ConversationList.ItemsSource = _channels;   // WhatsApp-style left sidebar (channels)
        DmList.ItemsSource = _dmSidebarItems;        // inline DM conversations (WhatsApp mode)
        BluetoothDeviceComboBox.ItemsSource = _bluetoothDevices;

        _connectionService.ConnectionStateChanged += OnConnectionStateChanged;
        _protocolService.MessageReceived += OnMessageReceived;
        _protocolService.MessageDeliveryUpdated += OnMessageDeliveryUpdated;
        _protocolService.PkiMessageDecrypted += OnPkiMessageDecrypted;
        _protocolService.NodeInfoReceived += OnNodeInfoReceived;
        _protocolService.NodeDbCleared += OnNodeDbCleared;
        _protocolService.ChannelInfoReceived += OnChannelInfoReceived;
        _protocolService.LoRaConfigReceived += OnLoRaConfigReceived;
        _protocolService.DeviceInfoReceived += OnDeviceInfoReceived;
        _protocolService.PacketCountChanged += OnPacketCountChanged;
        _protocolService.TracerouteReceived += OnTracerouteReceived;
        _protocolService.ReactionReceived += OnReactionReceived;
        _protocolService.RequestEchoReceived += OnRequestEchoReceived;
        _protocolService.PacketObserved += OnPacketObserved;   // live situation map (Funk-Echo window)
        _protocolService.NodeStatusReceived  += OnNodeStatusReceived;
        _protocolService.StatusMessageConfigReceived += OnStatusMessageConfigReceived;
        _protocolService.LinkStale += OnLinkStale;
        _protocolService.DeviceTelemetryReceived += OnDeviceTelemetryReceived;
        _protocolService.MqttConfigReceived += OnMqttConfigReceived;
        WireSharedProtocolEvents();   // time drift, waypoints, device notices, identity moves — see there

        _mqttProxyService = new MqttProxyService(_protocolService);
        _mqttProxyService.StatusChanged += (s, msg) => Dispatcher.Invoke(() => UpdateStatusBar(msg));

        // LoadRegions / LoadModemPresets removed – now displayed as read-only TextBlocks in Settings right column

        // Context menu opening for dynamic pin label
        NodesListView.ContextMenuOpening += NodesListView_ContextMenuOpening;

        // Logger Event abonnieren für Debug-Fenster
        Services.Logger.LogMessageReceived += OnLogMessageReceived;
        _logFlushTimer.Tick += (_, _) => FlushPendingLogLines();
        _logFlushTimer.Start();
        // Lines that arrived while another tab was open: show the newest ones when the Debug tab comes up.
        DebugLogTextBox.IsVisibleChanged += (_, _) =>
        {
            if (DebugLogTextBox.IsVisible && AutoScrollLogCheckBox?.IsChecked != false)
                Dispatcher.BeginInvoke(() => DebugLogTextBox.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Loaded);
        };

        // Checkbox für verschlüsselte Nachrichten
        ShowEncryptedMessagesCheckBox.Checked += (s, e) => ShowEncryptedMessagesChanged(true);
        ShowEncryptedMessagesCheckBox.Unchecked += (s, e) => ShowEncryptedMessagesChanged(false);

        // Overlay-Checkboxen aus der Registry erzeugen (vor LoadSettings, das die Zustände setzt)
        BuildOverlayPanels();

        // Einstellungen laden (VOR RefreshPorts, damit LastComPort bekannt ist)
        LoadSettings();
        InitMessageSearch();          // MainWindow.Search.cs
        InitStoreForwardButton();     // MainWindow.MessageExtras.cs
        InitSettingsFeedback();       // MainWindow.SettingsFeedback.cs: failed saves and an unreadable file are shown

        // Path of the log file in the status bar. After LoadSettings: the language is set there, before it
        // the text came out in German whatever the chosen language.
        var logPath = Services.Logger.GetLogFilePath();
        if (!string.IsNullOrEmpty(logPath))
        {
            UpdateStatusBar(string.Format(Loc("StrLogFilePath"), logPath));
        }

        // Dirty-Tracking der Einstellungen verdrahten, sobald der Settings-Tab-Content
        // im Visual Tree ist (TabControl realisiert Tab-Inhalte erst bei Auswahl).
        bool dirtyWired = false;
        MainTabs.SelectionChanged += (_, _) =>
        {
            if (!dirtyWired && ReferenceEquals(MainTabs.SelectedItem, TabItemSettings))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    WireSettingsDirtyTracking();
                    SetSettingsDirty(false);
                }), System.Windows.Threading.DispatcherPriority.Loaded);
                dirtyWired = true;
            }
        };

        // Telemetry DB initialisieren
        try
        {
            var dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "telemetry.db");
            _db = new TelemetryDatabaseService(dbPath);
            _db.Latitude  = OwnLat;
            _db.Longitude = OwnLon;
            _db.RunRetentionCleanup(_currentSettings.TelemetryRetentionDays);
            _db.DeleteOldNodePositions(_currentSettings.PositionHistoryHours);
            _protocolService.SetDatabase(_db);
            ApplyTimeDriftThreshold();   // also in WireSharedProtocolEvents: every connect creates a new service
            Services.Logger.Info($"TelemetryDB initialized: {dbPath}");
            // Populate global status LEDs and waypoints from DB at startup
            Dispatcher.BeginInvoke(LoadWaypointsFromDb);
            // Populate global status LEDs from DB history immediately on startup (no connection required)
            Task.Run(RefreshSignalAnalysis);
            // Mesh Observatory: resume the periodic download of the map's node file if the user switched it on
            Dispatcher.BeginInvoke(StartObservatoryImportIfEnabled);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"TelemetryDB init failed: {ex.Message}");
        }

        // NodeKey CSV Service
        try
        {
            var csvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "node_keys.csv");
            _nodeKeyService = new NodeKeyService(csvPath);
            _nodeKeyService.KeyMismatchDetected += OnNodeKeyMismatch;
            _protocolService.SetNodeKeyService(_nodeKeyService);
            _protocolService.SetPskMismatchAction(_currentSettings.NodeKeyMismatchAction);
            Services.Logger.Info($"NodeKeyService initialized: {csvPath}");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"NodeKeyService init failed: {ex.Message}");
        }

        RefreshPorts();

        // Karte initialisieren
        InitializeMap();

        // Echo and the torn-out map are owned windows, so they close with the app.
        // Reopen them once the main window is on screen, if they were open at the last exit.
        Dispatcher.BeginInvoke(RestoreOpenChildWindows, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        // Tile-Migration nach dem Laden des Fensters prüfen
        this.Loaded += async (s, e) => await CheckAndRunTileMigration();
        this.Loaded += async (s, e) => await TryAutoConnectAsync();   // #99, MainWindow.AutoConnect.cs
    }

    private async Task CheckAndRunTileMigration()
    {
        var tileDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "maptiles");

        if (Services.TileMigrationService.IsMigrationNeeded(tileDir))
        {
            var count = Services.TileMigrationService.CountTilesToMigrate(tileDir);
            Services.Logger.Info($"[Startup] Tile migration needed: {count} files");

            var migrationWin = new MigrationProgressWindow { Owner = this };
            migrationWin.Show();

            await migrationWin.RunMigrationAsync(tileDir);

            // Karte neu laden nach Migration
            Services.Logger.Info("[Startup] Reloading map after migration");
            InitializeMap();
            UpdateMapTileStatus();
        }
    }

    private void LoadSettings()
    {
        _suppressDirtyTracking = true;
        try
        {
            var settings = SettingsService.Load();
            SelectThemeMode(settings.Theme);
            SelectUiScale(settings.UiScalePercent);
            LoadMapLegendState(settings.MapLegendVisible);
            StationNameTextBox.Text = settings.StationName;
            RefreshActiveStationName();
            ShowEncryptedMessagesCheckBox.IsChecked = settings.ShowEncryptedMessages;
            _showEncryptedMessages = settings.ShowEncryptedMessages;
            LogVerboseCheckBox.IsChecked = settings.LogVerbose;
            Services.Logger.Verbose = settings.LogVerbose;
            DebugMessagesCheckBox.IsChecked = settings.DebugMessages;
            DebugSerialCheckBox.IsChecked = settings.DebugSerial;
            DebugLogSecretsCheckBox.IsChecked = settings.DebugLogSecrets;
            DebugDeviceCheckBox.IsChecked = settings.DebugDevice;
            DebugBluetoothCheckBox.IsChecked = settings.DebugBluetooth;
            DebugBleNodeLogCheckBox.IsChecked = settings.DebugBleNodeLog;
            BleGentleModeCheckBox.IsChecked = settings.BleGentleMode;
            AlertBellSoundCheckBox.IsChecked = settings.AlertBellSound;
            MessageToastsCheckBox.IsChecked = settings.MessageToasts;
            FunkEchoCheckBox.IsChecked = settings.FunkEchoEnabled;
            foreach (System.Windows.Controls.ComboBoxItem item in FunkEchoToneComboBox.Items)
                if (item.Tag as string == settings.FunkEchoTone) { FunkEchoToneComboBox.SelectedItem = item; break; }
            if (FunkEchoToneComboBox.SelectedItem == null) FunkEchoToneComboBox.SelectedIndex = 0;
            FunkEchoToastsCheckBox.IsChecked = settings.FunkEchoToasts;
            if (FunkEchoQuietMenuItem != null) FunkEchoQuietMenuItem.IsChecked = settings.FunkEchoQuiet;
            ApplyFunkEchoVisibility();
            RadiationSievertCheckBox.IsChecked = settings.RadiationInSievert;
            Services.EnvironmentMetricInfo.DisplayRadiationInSievert = settings.RadiationInSievert;
            DmInlineCheckBox.IsChecked = settings.DmStyle == "inline";
            OwnPositionFromNodeCheckBox.IsChecked = settings.OwnPositionSource == "node";
            if (DmAutoPopupCheckBox != null)
                DmAutoPopupCheckBox.IsChecked = settings.DmAutoPopup;
            EnableLocationLoggingCheckBox.IsChecked = settings.EnableLocationLogging;
            ShowEnvironmentDataCheckBox.IsChecked = settings.ShowEnvironmentData;

            // Language ComboBox
            foreach (System.Windows.Controls.ComboBoxItem item in LanguageComboBox.Items)
            {
                if ((item.Tag as string) == settings.Language)
                {
                    LanguageComboBox.SelectedItem = item;
                    break;
                }
            }
            ApplyLanguage(settings.Language);

            _currentSettings = settings;
            _settingsLoadedOnce = true;   // from here on a control that stores itself may save (MaySaveSetting)
            LoadMutes(settings);          // MainWindow.Mute.cs
            if (PrecisionCirclesCheckBox != null) PrecisionCirclesCheckBox.IsChecked = settings.MapPrecisionCircles;
            ApplyDmStyle();
            _protocolService.SetDebugSerial(settings.DebugSerial);
            _protocolService.SetLogSecrets(settings.DebugLogSecrets);
            _protocolService.SetDebugDevice(settings.DebugDevice);
            BluetoothConnectionService.SetDebugEnabled(settings.DebugBluetooth);
            Services.Logger.Verbose = settings.LogVerbose;
            ApplyBleNodeLogSetting(settings.DebugBleNodeLog);
            ApplyBleGentleModeSetting(settings.BleGentleMode);

            // Load TCP settings
            RefreshTcpHostChoices(settings);      // MainWindow.TcpHosts.cs — before the text, the list must not clear it
            TcpHostBox.Text = settings.LastTcpHost;
            TcpPortTextBox.Text = settings.LastTcpPort.ToString();

            // Load Tile Server URLs
            TileDownloaderService.OSMTileUrl = settings.OSMTileUrl;
            TileDownloaderService.OSMTopoTileUrl = settings.OSMTopoTileUrl;
            TileDownloaderService.OSMDarkTileUrl = settings.OSMDarkTileUrl;

            // Display URL for current map source
            TileServerUrlTextBox.Text = settings.MapSource switch
            {
                "osm" => settings.OSMTileUrl,
                "osmtopo" => settings.OSMTopoTileUrl,
                "osmdark" => settings.OSMDarkTileUrl,
                _ => settings.OSMTileUrl
            };

            // Load Map Source
            bool foundMapSource = false;
            foreach (System.Windows.Controls.ComboBoxItem item in MapSourceComboBox.Items)
            {
                if ((item.Tag as string) == settings.MapSource)
                {
                    MapSourceComboBox.SelectedItem = item;
                    foundMapSource = true;
                    break;
                }
            }
            // Fallback to first item (OSM Standard) if not found
            if (!foundMapSource && MapSourceComboBox.Items.Count > 0)
            {
                MapSourceComboBox.SelectedIndex = 0;
            }

            // Load Map Mode
            MapModeOfflineRadio.IsChecked      = settings.MapMode is not ("online-own" or "online-osm" or "online-custom");
            MapModeOnlineOwnRadio.IsChecked    = settings.MapMode == "online-own";
            MapModeOnlineCustomRadio.IsChecked = settings.MapMode == "online-custom";
            MapModeOnlineOsmRadio.IsChecked    = settings.MapMode == "online-osm";

            // Load Map Render Mode (raster/vector)
            MapRenderRasterRadio.IsChecked = settings.MapRenderMode != "vector";
            MapRenderVectorRadio.IsChecked = settings.MapRenderMode == "vector";

            // Load overlay states into both checkbox panels (settings + map popup)
            SyncOverlayCheckboxes();
            VectorStyleUrlTextBox.Text = settings.MapSource switch
            {
                "osmtopo" => settings.VectorStyleTopoUrl,
                "osmdark" => settings.VectorStyleDarkUrl,
                _ => settings.VectorStyleOsmUrl
            };

            ApplyMapModeUi(settings.MapMode);

            ApplyThemeMode(settings.Theme);

            // Retention ComboBox
            foreach (System.Windows.Controls.ComboBoxItem item in TelemetryRetentionComboBox.Items)
            {
                if (item.Tag is string tagStr && int.TryParse(tagStr, out var tagVal) && tagVal == settings.TelemetryRetentionDays)
                {
                    TelemetryRetentionComboBox.SelectedItem = item;
                    break;
                }
            }

            // PSK Mismatch RadioButtons
            PskWarnRadio.IsChecked      = settings.NodeKeyMismatchAction == Services.PskMismatchAction.Warn;
            PskOverwriteRadio.IsChecked = settings.NodeKeyMismatchAction == Services.PskMismatchAction.Overwrite;
            PskAskRadio.IsChecked       = settings.NodeKeyMismatchAction == Services.PskMismatchAction.Ask;

            // Signal Analysis Windows
            WeatherHoursBox.Text = settings.SignalWeatherWindowHours.ToString();
            AntennaDaysBox.Text  = settings.SignalAntennaWindowDays.ToString();

            // Position History
            foreach (System.Windows.Controls.ComboBoxItem item in PositionHistoryComboBox.Items)
            {
                if (item.Tag is string tag && tag == settings.PositionHistoryHours.ToString())
                {
                    PositionHistoryComboBox.SelectedItem = item;
                    break;
                }
            }

            // Time Sync
            if (AutoTimeSyncCheckBox != null) AutoTimeSyncCheckBox.IsChecked = settings.AutoTimeSyncOnConnect;
            if (TimeSyncDriftBox != null) TimeSyncDriftBox.Text = settings.TimeSyncDriftThresholdSeconds.ToString();

            // Remote Admin
            if (RemoteAdminTimeoutTextBox != null) RemoteAdminTimeoutTextBox.Text = settings.RemoteAdminTimeoutSeconds.ToString();

            // Fancy Node List
            if (FancyNodeListCheckBox != null)         FancyNodeListCheckBox.IsChecked         = settings.FancyNodeList;
            // The signal-colour checkbox of the Nodes tab drives two flags (table and tiles); both come
            // back from the one stored value, and the checkbox shows it.
            Models.NodeInfo.FancyColorful = settings.FancyNodeListColorful;
            Models.NodeInfo.ShowSignalColors = settings.FancyNodeListColorful;
            if (SnrColorCheckBox != null) SnrColorCheckBox.IsChecked = settings.FancyNodeListColorful;
            ApplyFancyNodeListSetting(settings.FancyNodeList);

            // Kiosk / Training mode
            if (KioskEnableCheckBox != null) KioskEnableCheckBox.IsChecked = settings.KioskModeEnabled;
            ApplyKioskCheckboxes(settings.KioskLockedFeatures);
            // Kiosk stations always start locked (survives restart)
            if (settings.KioskModeEnabled && !string.IsNullOrEmpty(settings.KioskPasswordHash))
                ApplyKioskLock(true);
            else
                UpdateKioskLockButton();

            // Virtual Node — port and admin flag BEFORE the enable checkbox: its Checked handler saves the
            // settings and read the port from the still-empty box (fallback 4404), so a configured 4405 was
            // written back as 4404 on every start (#95). The handler is also muted while loading now.
            if (VirtualNodePortBox != null) VirtualNodePortBox.Text = settings.VirtualNodePort.ToString();
            if (VirtualNodeBlockAdminCheckBox != null) VirtualNodeBlockAdminCheckBox.IsChecked = settings.VirtualNodeBlockAdmin;
            if (VirtualNodeEnableCheckBox != null) VirtualNodeEnableCheckBox.IsChecked = settings.VirtualNodeEnabled;
            RefreshVirtualNodeStatus();

            // Nodes-tab filters (#96): restored here, written back by NodeAdvancedFilter_Changed (muted while loading)
            _nodeFilterLastSeenMinutes = settings.NodeFilterLastSeenMinutes;
            _nodeFilterHideMqtt        = settings.NodeFilterHideMqtt;
            _nodeFilterOnlyFavorites   = settings.NodeFilterOnlyFavorites;
            _nodeFilterOnlyDirect      = settings.NodeFilterOnlyDirect;
            _nodeFilterShowIgnored     = settings.NodeFilterShowIgnored;
            if (NodeLastSeenFilterComboBox != null)
                foreach (System.Windows.Controls.ComboBoxItem item in NodeLastSeenFilterComboBox.Items)
                    if (item.Tag is string mt && int.TryParse(mt, out var mins) && mins == settings.NodeFilterLastSeenMinutes)
                    { NodeLastSeenFilterComboBox.SelectedItem = item; break; }
            if (HideMqttNodesCheckBox != null)       HideMqttNodesCheckBox.IsChecked       = settings.NodeFilterHideMqtt;
            if (OnlyFavoritesFilterCheckBox != null) OnlyFavoritesFilterCheckBox.IsChecked = settings.NodeFilterOnlyFavorites;
            if (OnlyDirectNodesCheckBox != null)     OnlyDirectNodesCheckBox.IsChecked     = settings.NodeFilterOnlyDirect;
            if (ShowIgnoredNodesCheckBox != null)    ShowIgnoredNodesCheckBox.IsChecked    = settings.NodeFilterShowIgnored;

            // Auto-connect on start (#99)
            if (AutoConnectCheckBox != null) AutoConnectCheckBox.IsChecked = settings.AutoConnectOnStart;

            // Message DB
            EnableMessageDbCheckBox.IsChecked = settings.EnableMessageDb;
            foreach (System.Windows.Controls.ComboBoxItem item in MessageDbRetentionComboBox.Items)
            {
                if (item.Tag is string tagStr && int.TryParse(tagStr, out var tagVal) && tagVal == settings.MessageDbRetentionDays)
                {
                    MessageDbRetentionComboBox.SelectedItem = item;
                    break;
                }
            }

            // Restore last connection type
            switch (settings.LastConnectionType)
            {
                case "Bluetooth": BluetoothRadioButton.IsChecked = true; break;
                case "Tcp":       WifiRadioButton.IsChecked = true; break;
                default:          SerialRadioButton.IsChecked = true; break;
            }

            // Initialize message DB manager if enabled
            if (settings.EnableMessageDb)
            {
                var msgDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "messages");
                if (_messageDbManager == null)
                    _messageDbManager = new Services.MessageDbManager(msgDir);
                // Apply retention on startup
                if (settings.MessageDbRetentionDays > 0)
                    Task.Run(() => _messageDbManager.ApplyRetention(settings.MessageDbRetentionDays));
            }
            else
            {
                _messageDbManager?.Dispose();
                _messageDbManager = null;
            }

            RestoreMainWindowPlacement(settings);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR loading settings: {ex.Message}");
            _showEncryptedMessages = false;
        }
        finally
        {
            _suppressDirtyTracking = false;
            SetSettingsDirty(false);
        }
    }

    /// <summary>Apply the saved rectangle, then maximized. Off-screen rectangles stay at the XAML default.</summary>
    private void RestoreMainWindowPlacement(AppSettings settings) =>
        WindowPlacement.Apply(this, settings.WindowLeft, settings.WindowTop, settings.WindowWidth, settings.WindowHeight, settings.WindowMaximized);

    /// <summary>Called from the first OnClosing, before the window is hidden.
    /// Owned windows are still open here, so this is the moment that remembers
    /// whether Echo and the map window should come back on the next start.</summary>
    private void SaveWindowPlacement()
    {
        bool echoOpen = _funkEchoWindow is { IsLoaded: true };
        bool mapOpen = _mapFloat is { IsLoaded: true };
        try
        {
            if (WindowPlacement.TryCapture(this, out var b))
            {
                _currentSettings = _currentSettings with
                {
                    WindowLeft = b.Left,
                    WindowTop = b.Top,
                    WindowWidth = b.Width,
                    WindowHeight = b.Height,
                    WindowMaximized = b.Maximized,
                    EchoWindowOpen = echoOpen,
                    MapWindowOpen = mapOpen,
                };
            }
            else
            {
                _currentSettings = _currentSettings with
                {
                    EchoWindowOpen = echoOpen,
                    MapWindowOpen = mapOpen,
                };
            }
            SettingsService.Save(_currentSettings);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Window placement save failed: {ex.Message}");
        }
    }

    private void RestoreOpenChildWindows()
    {
        try
        {
            if (_currentSettings.MapWindowOpen)
                OpenMapWindow(activate: false);
            if (_currentSettings.EchoWindowOpen && _db != null)
                ShowFunkEchoWindow(activate: false);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Restoring child windows failed: {ex.Message}");
        }
    }

    private void RememberPlacement(Window window, Func<AppSettings, WindowPlacement.Snapshot, AppSettings> merge)
    {
        try
        {
            if (!WindowPlacement.TryCapture(window, out var snap)) return;
            _currentSettings = merge(_currentSettings, snap);
            SettingsService.Save(_currentSettings);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Window placement save failed: {ex.Message}");
        }
    }

    // ── Settings "unsaved changes" tracking ────────────────────────────────────

    // Controls that store themselves the moment they change must not light the "unsaved changes"
    // mark; every other control of the tab is stored by the button and counts as unsaved until then.
    // The rule for a new control: it either saves in its own handler and is listed here, or it does
    // neither. ClearChannelAgeComboBox is no setting at all (it belongs to the "clear" buttons).
    private static readonly HashSet<string> _dirtyExemptControls = new()
    {
        "LanguageComboBox", "MapModeOfflineRadio", "MapModeOnlineOwnRadio",
        "MapModeOnlineCustomRadio", "MapModeOnlineOsmRadio",
        "ThemeModeComboBox", "UiScaleComboBox", "FancyNodeListCheckBox",
        "OwnPositionFromNodeCheckBox", "MapRenderRasterRadio", "MapRenderVectorRadio",
        "MapSourceComboBox", "DmInlineCheckBox", "ShowEncryptedMessagesCheckBox",
        "ClearChannelAgeComboBox",
    };

    /// <summary>The overlay checkboxes of the Map page are built in code and store themselves.</summary>
    private bool StoresItself(FrameworkElement control) =>
        _dirtyExemptControls.Contains(control.Name)
        || ReferenceEquals(LogicalTreeHelper.GetParent(control), VectorOverlaysPanel);

    /// <summary>Attaches change handlers to every input control in the Settings tab.
    /// Walks the LOGICAL tree: the settings are spread over pages and only one page is shown at a time;
    /// the controls of a hidden page have no visual tree yet and a visual walk would miss them.</summary>
    private void WireSettingsDirtyTracking()
    {
        if (TabItemSettings?.Content is not DependencyObject root) return;
        foreach (var ctrl in EnumerateLogicalTree(root))
        {
            switch (ctrl)
            {
                case System.Windows.Controls.Primitives.ToggleButton tb   // CheckBox + RadioButton
                    when !StoresItself(tb):
                    tb.Checked   += (_, _) => MarkSettingsDirty(tb);
                    tb.Unchecked += (_, _) => MarkSettingsDirty(tb);
                    break;
                case System.Windows.Controls.TextBox txt:
                    txt.TextChanged += (_, _) => MarkSettingsDirty(txt);
                    break;
                case System.Windows.Controls.PasswordBox pw:
                    pw.PasswordChanged += (_, _) => MarkSettingsDirty(pw);
                    break;
                case System.Windows.Controls.ComboBox cb
                    when !StoresItself(cb):
                    cb.SelectionChanged += (_, _) => MarkSettingsDirty(cb);
                    break;
            }
        }
    }

    private static IEnumerable<DependencyObject> EnumerateLogicalTree(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in EnumerateLogicalTree(child))
                yield return descendant;
        }
    }

    // ── Settings pages ─────────────────────────────────────────────────────────

    /// <summary>The settings pages by the Tag of their navigation entry.</summary>
    private IEnumerable<(string Name, FrameworkElement? Panel)> SettingsPages()
    {
        yield return ("General",       SettingsPageGeneral);
        yield return ("Notifications", SettingsPageNotifications);
        yield return ("Map",           SettingsPageMap);
        yield return ("Messages",      SettingsPageMessages);
        yield return ("Data",          SettingsPageData);
        yield return ("Kiosk",         SettingsPageKiosk);
        yield return ("Debug",         SettingsPageDebug);
    }

    private void SettingsNav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SettingsNavList?.SelectedItem is ListBoxItem { Tag: string page })
            ShowSettingsPage(page);
    }

    /// <summary>Shows one settings page and hides the others. Safe to call while the window is still
    /// loading its XAML (the navigation list exists before the pages do).</summary>
    private void ShowSettingsPage(string page)
    {
        var pages = SettingsPages().ToList();
        if (pages.Any(p => p.Panel == null) || pages.All(p => p.Name != page)) return;
        foreach (var (name, panel) in pages)
            panel!.Visibility = name == page ? Visibility.Visible : Visibility.Collapsed;
        SettingsScrollViewer?.ScrollToTop();
    }

    /// <summary>Applies at once, so it is stored at once (not while LoadSettings sets the box).</summary>
    private void ShowEncryptedMessagesChanged(bool show)
    {
        _showEncryptedMessages = show;
        if (!MaySaveSetting || _currentSettings.ShowEncryptedMessages == show) return;
        _currentSettings = _currentSettings with { ShowEncryptedMessages = show };
        SettingsService.Save(_currentSettings);
    }

    // The controls of the Settings tab that were changed and not stored yet.
    private readonly HashSet<object> _unsavedSettingsControls = new();

    private void MarkSettingsDirty(object control)
    {
        if (_suppressDirtyTracking) return;
        _unsavedSettingsControls.Add(control);
        SetSettingsDirty(true);
    }

    /// <summary>One control was stored on its own (the kiosk password by its button): it is no longer
    /// unsaved, the others stay as they are.</summary>
    private void SettingsControlStored(object control)
    {
        _unsavedSettingsControls.Remove(control);
        if (_unsavedSettingsControls.Count == 0) SetSettingsDirty(false);
    }

    private void SetSettingsDirty(bool dirty)
    {
        _settingsDirty = dirty;
        if (!dirty) _unsavedSettingsControls.Clear();
        if (SettingsUnsavedIndicator != null)
            SettingsUnsavedIndicator.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        if (SaveSettingsButton != null)
            SaveSettingsButton.FontWeight = dirty ? FontWeights.Bold : FontWeights.Normal;
    }


    // Log view of the Debug tab. Lines are collected here by the logging threads and written to the text box
    // a few times per second. Before, every single line went through the dispatcher on its own and, past
    // 10,000 lines, copied and split the whole text of the box: a busy log (configuration download, hex
    // dump) kept the UI thread busy with megabytes of string work per second.
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _pendingLogLines = new();
    private readonly System.Windows.Threading.DispatcherTimer _logFlushTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int _debugLogLineCount;
    private const int DebugLogMaxLines = 12000;     // trim when the box holds more than this …
    private const int DebugLogTrimTo = 10000;       // … down to this many
    private const int DebugLogHardLimit = 40000;    // also while auto-scroll is off, so a paused view stays bounded

    private void OnLogMessageReceived(object? sender, string logMessage) => _pendingLogLines.Enqueue(logMessage);

    private void FlushPendingLogLines()
    {
        if (_pendingLogLines.IsEmpty || DebugLogTextBox == null) return;

        var batch = new System.Text.StringBuilder();
        int added = 0;
        while (added < 3000 && _pendingLogLines.TryDequeue(out var line))
        {
            batch.Append(line).Append(Environment.NewLine);
            added++;
        }
        DebugLogTextBox.AppendText(batch.ToString());
        _debugLogLineCount += added;

        // Only follow the tail (and trim, which resets scroll) while auto-scroll is on, so the user can
        // scroll up and read without being yanked back down.
        bool follow = AutoScrollLogCheckBox?.IsChecked != false;
        if ((follow && _debugLogLineCount > DebugLogMaxLines) || _debugLogLineCount > DebugLogHardLimit)
        {
            // Trim FIRST: reassigning .Text resets the scroll position, so it must happen before ScrollToEnd.
            DebugLogTextBox.Text = Services.LogViewText.KeepLastLines(DebugLogTextBox.Text, _debugLogLineCount, DebugLogTrimTo);
            _debugLogLineCount = DebugLogTrimTo;
        }
        if (follow) DebugLogTextBox.ScrollToEnd();
    }

    /// <summary>WhatsApp-style left sidebar: selecting a channel filters the chat to that channel,
    /// clears its unread badge, and points the send box at it. Replaces the old channel-filter
    /// ComboBox (now hidden and mirrored by this list). Channel and DM selection are mutually
    /// exclusive.</summary>
    private void ConversationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConversationList.SelectedItem is not ChannelInfo ch) return;

        _currentDmPartner = 0;                 // a channel is now open, not a DM
        if (DmList.SelectedItem != null) DmList.SelectedItem = null;

        _messageChannelFilter = ch;
        ch.Unread = 0; // opening the conversation marks it read

        // Rebuild the visible chat to only this channel's messages (in time order, without DMs).
        RebuildVisibleMessages();

        // Sending now targets the sidebar-selected channel.
        _activeChannelIndex = ch.Index;

        // Open at the newest message (bottom), like a chat.
        ScrollMessagesToBottom();
    }

    /// <summary>Inline DM selected in the sidebar → show that conversation in the right-hand chat.</summary>
    private void DmList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DmList.SelectedItem is not DmSidebarItem dm) return;

        _currentDmPartner = dm.PartnerId;      // a DM is now open
        _messageChannelFilter = null;
        if (ConversationList.SelectedItem != null) ConversationList.SelectedItem = null;
        dm.Unread = 0;

        // Rebuild the visible chat to only this DM's messages (both directions, in time order).
        RebuildVisibleMessages();
        BeginFreshHighlightFade(dm.PartnerId);
        ScrollMessagesToBottom();
    }

    /// <summary>Direct message = unicast involving us (same rule as the live receive path).
    /// Incoming must be addressed to us; outgoing to a peer. Overheard unicast between
    /// third parties stays a channel message by design.</summary>
    private bool IsDmMessage(MessageItem msg) =>
        msg.ToId != 0 && msg.ToId != 0xFFFFFFFF && (msg.IsOwnMessage || msg.ToId == MyNodeIdOrLive);

    /// <summary>_myNodeId is set from the DeviceInfo event, which fires only after the init burst's node events —
    /// text messages can arrive before that. Fall back to the protocol service's id, so a DM in that window is
    /// not filed (and persisted) as a primary-channel message.</summary>
    private uint MyNodeIdOrLive => _myNodeId != 0 ? _myNodeId : (_protocolService?.GetMyNodeId() ?? 0);

    /// <summary>True if <paramref name="msg"/> is a direct message between us and <paramref name="partner"/>.</summary>
    private bool IsDmWithPartner(MessageItem msg, uint partner)
    {
        bool isDm = msg.ToId != 0 && msg.ToId != 0xFFFFFFFF;
        if (!isDm) return false;
        return (msg.FromId == partner && msg.ToId == _myNodeId)
            || (msg.FromId == _myNodeId && msg.ToId == partner);
    }

    private DmSidebarItem GetOrCreateDmItem(uint partnerId, string name, string colorHex)
    {
        // A placeholder ("!hex", "Node-…", "Meshtastic abcd", "Unknown") may create the entry but never
        // replace a real name — the node list can regress to a placeholder for a while (NodeDB row
        // without user after a reconnect) and the sidebar must not follow it.
        bool placeholder = Models.NodeInfo.IsPlaceholderName(name, partnerId);
        if (!_dmByPartner.TryGetValue(partnerId, out var dm))
        {
            dm = new DmSidebarItem(partnerId, placeholder ? Models.NodeInfo.DefaultName(partnerId) : name)
            {
                ColorHex = colorHex
            };
            _dmByPartner[partnerId] = dm;
            _dmSidebarItems.Add(dm);
        }
        else if (!placeholder && name != dm.Name)
        {
            dm.Name = name;
        }
        return dm;
    }

    /// <summary>
    /// A hidden sidebar chat stays hidden unless <paramref name="rxUnix"/> is a real radio
    /// rx_time strictly after the hide. Zero means the clock was missing or reset (reconnect
    /// replay); that must not clear the hide. The same rule applies to the database restore
    /// on restart, which passes the stored unix time.
    /// </summary>
    private bool ShouldShowDmSidebar(uint partnerId, long rxUnix)
    {
        if (!_currentSettings.HiddenDmPartners.TryGetValue(partnerId, out var hiddenAt))
            return true;
        if (rxUnix <= 0 || rxUnix <= hiddenAt)
            return false;
        // Remember the hide time until the chat is opened. Later messages in the same
        // burst are newer than this and get the same highlight.
        _dmNewSince[partnerId] = hiddenAt;
        _currentSettings.HiddenDmPartners.Remove(partnerId);
        try { SettingsService.Save(_currentSettings); } catch { }
        return true;
    }

    /// <summary>Mark a DM whose radio time is after the hide which brought this chat back.</summary>
    private void NoteUnhiddenMessage(uint partnerId, MessageItem msg)
    {
        if (!_dmNewSince.TryGetValue(partnerId, out var since)) return;
        if (msg.RxUnix <= 0 || msg.RxUnix <= since) return;
        msg.HighlightFresh = true;
    }

    /// <summary>The green ring stays for <see cref="DmFreshHighlightDuration"/> after the chat is opened, then drops off.</summary>
    private void BeginFreshHighlightFade(uint partnerId)
    {
        _dmNewSince.Remove(partnerId);
        bool any = false;
        foreach (var msg in _allMessages)
            if (msg.HighlightFresh && IsDmWithPartner(msg, partnerId)) { any = true; break; }
        if (!any) return;

        if (_dmHighlightFade.TryGetValue(partnerId, out var previous))
        {
            previous.Cancel();
            previous.Dispose();
        }
        var cts = new CancellationTokenSource();
        _dmHighlightFade[partnerId] = cts;
        _ = FadeFreshHighlightAsync(partnerId, cts.Token);
    }

    private async Task FadeFreshHighlightAsync(uint partnerId, CancellationToken token)
    {
        try { await Task.Delay(DmFreshHighlightDuration, token); }
        catch (OperationCanceledException) { return; }

        await Dispatcher.InvokeAsync(() =>
        {
            if (token.IsCancellationRequested) return;
            foreach (var msg in _allMessages)
                if (msg.HighlightFresh && IsDmWithPartner(msg, partnerId))
                    msg.HighlightFresh = false;
            if (_dmHighlightFade.TryGetValue(partnerId, out var cts) && cts.Token == token)
            {
                _dmHighlightFade.Remove(partnerId);
                cts.Dispose();
            }
        });
    }

    private void UnhideDmSidebar(uint partnerId)
    {
        if (!_currentSettings.HiddenDmPartners.Remove(partnerId)) return;
        try { SettingsService.Save(_currentSettings); } catch { }
    }

    /// <summary>Show/hide the inline DM section per the DmStyle setting. In window mode the inline
    /// selection is cleared (DMs go back to the separate window). When inline, the top DM button
    /// / popup checkbox are hidden (DMs live in the sidebar).</summary>
    private void ApplyDmStyle()
    {
        bool inline = DmInline;
        var vis = inline ? Visibility.Visible : Visibility.Collapsed;
        if (DmSectionHeader != null) DmSectionHeader.Visibility = vis;
        if (DmList != null) DmList.Visibility = vis;
        if (DmWindowControlsPanel != null)
            DmWindowControlsPanel.Visibility = inline ? Visibility.Collapsed : Visibility.Visible;
        if (inline)
        {
            StopDmUnreadPulse();
            if (DmUnreadBadge != null) DmUnreadBadge.Visibility = Visibility.Collapsed;
        }
        else
        {
            UpdateDmUnreadUi(_dmWindow?.TotalUnreadCount ?? 0);
        }
        if (!inline && _currentDmPartner != 0)
        {
            // Leaving inline mode while a DM was open → fall back to a channel view.
            DmList.SelectedItem = null;
            _currentDmPartner = 0;
            if (ConversationList.SelectedItem == null)
                ConversationList.SelectedItem = _channels.FirstOrDefault(c => IsPrimaryRole(c.Role)) ?? _channels.FirstOrDefault();
        }
    }

    private void DmInline_Changed(object sender, RoutedEventArgs e)
    {
        // While the settings are being loaded this fires before _currentSettings holds them: saving here
        // wrote a file of defaults over the user's settings at every start with inline DMs.
        if (_suppressDirtyTracking) return;
        _currentSettings = _currentSettings with { DmStyle = DmInlineCheckBox.IsChecked == true ? "inline" : "window" };
        ApplyDmStyle();
        try { Services.SettingsService.Save(_currentSettings); } catch { }
    }

    private void DmAutoPopup_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressDirtyTracking) return;
        bool auto = DmAutoPopupCheckBox?.IsChecked != false;
        _currentSettings = _currentSettings with { DmAutoPopup = auto };
        if (_dmWindow != null)
            _dmWindow.AutoPopup = auto;
        try { Services.SettingsService.Save(_currentSettings); } catch { }
        // Turning auto-popup off while unread exist → start pulse; turning on → stop pulse.
        UpdateDmUnreadUi(_dmWindow?.TotalUnreadCount ?? 0);
    }

    /// <summary>Create or reuse the DM window with auto-popup + unread badge wiring.</summary>
    private DirectMessagesWindow EnsureDmWindow()
    {
        if (_dmWindow == null)
        {
            _dmWindow = new DirectMessagesWindow(_protocolService, _myNodeId);
            _dmWindow.SetMessageDbManager(_messageDbManager);
            _dmWindow.AutoPopup = _currentSettings.DmAutoPopup;
            WireDmWindowMute(_dmWindow);   // MainWindow.Mute.cs
            _dmWindow.UnreadCountChanged += count =>
                Dispatcher.BeginInvoke(() => UpdateDmUnreadUi(count));
        }
        else
        {
            _dmWindow.AutoPopup = _currentSettings.DmAutoPopup;
        }
        return _dmWindow;
    }

    private void UpdateDmUnreadUi(int unreadCount)
    {
        if (DmUnreadBadge == null || OpenDmWindowButton == null) return;

        if (unreadCount > 0)
        {
            DmUnreadBadgeText.Text = unreadCount > 99 ? "99+" : unreadCount.ToString();
            DmUnreadBadge.Visibility = Visibility.Visible;
            if (_currentSettings.DmAutoPopup)
                StopDmUnreadPulse();
            else
                StartDmUnreadPulse();
        }
        else
        {
            DmUnreadBadge.Visibility = Visibility.Collapsed;
            DmUnreadBadgeText.Text = "0";
            StopDmUnreadPulse();
            OpenDmWindowButton.FontWeight = FontWeights.Normal;
        }
    }

    private void StartDmUnreadPulse()
    {
        if (DmPulseGlow == null || _dmUnreadPulseActive) return;
        _dmUnreadPulseActive = true;

        // Fade the solid red glow behind the button (Opacity is reliable; ColorAnimation
        // on brushes / ModernWPF button Background is not).
        var anim = new DoubleAnimation
        {
            From = 0.15,
            To = 0.85,
            Duration = TimeSpan.FromSeconds(1.5),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        DmPulseGlow.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private void StopDmUnreadPulse()
    {
        _dmUnreadPulseActive = false;
        if (DmPulseGlow == null) return;
        DmPulseGlow.BeginAnimation(UIElement.OpacityProperty, null);
        DmPulseGlow.Opacity = 0;
    }

    private void RefreshPorts()
    {
        var ports = SerialPort.GetPortNames();
        PortComboBox.ItemsSource = ports;
        if (ports.Length > 0)
        {
            // Try to select last used port
            if (!string.IsNullOrEmpty(_currentSettings.LastComPort) && ports.Contains(_currentSettings.LastComPort))
            {
                PortComboBox.SelectedItem = _currentSettings.LastComPort;
            }
            else
            {
                PortComboBox.SelectedIndex = 0;
            }
        }
    }

    private void RefreshPorts_Click(object sender, RoutedEventArgs e)
    {
        RefreshPorts();
        UpdateStatusBar(Loc("StrPortsRefreshed"));
    }

    private void ConnectionTypeRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton radioButton) return;

        // Panels might not be initialized yet during startup
        if (SerialConnectionPanel == null || BluetoothConnectionPanel == null || TcpConnectionPanel == null)
            return;

        // Hide all connection panels
        SerialConnectionPanel.Visibility = Visibility.Collapsed;
        BluetoothConnectionPanel.Visibility = Visibility.Collapsed;
        TcpConnectionPanel.Visibility = Visibility.Collapsed;

        // Show selected panel and update connection type
        switch (radioButton.Tag as string)
        {
            case "Serial":
                SerialConnectionPanel.Visibility = Visibility.Visible;
                _currentConnectionType = Services.ConnectionType.Serial;
                break;
            case "Bluetooth":
                BluetoothConnectionPanel.Visibility = Visibility.Visible;
                _currentConnectionType = Services.ConnectionType.Bluetooth;
                break;
            case "Tcp":
                TcpConnectionPanel.Visibility = Visibility.Visible;
                _currentConnectionType = Services.ConnectionType.Tcp;
                break;
        }
    }

    private async void ScanBluetooth_Click(object sender, RoutedEventArgs e) => await ScanBluetoothAsync(interactive: true);

    /// <summary>Fill the Bluetooth device list (paired first, then unpaired) and pre-select the last used
    /// device. <paramref name="interactive"/> false (auto-connect at startup) skips the "nothing found" box.</summary>
    private async Task ScanBluetoothAsync(bool interactive)
    {
        try
        {
            ScanBluetoothButton.IsEnabled = false;
            UpdateStatusBar(Loc("StrBtScanning"));

            _bluetoothDevices.Clear();

            // Search for both paired and unpaired BLE devices
            Services.Logger.Info("[BLE] Starting device discovery...");

            // First, get paired devices
            Services.Logger.Debug("[BLE] Searching for paired devices...");
            var pairedSelector = Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
            var pairedDevices = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(pairedSelector);
            Services.Logger.Info($"[BLE] Found {pairedDevices.Count} paired devices");

            foreach (var deviceInfo in pairedDevices)
            {
                Services.Logger.Debug($"[BLE] Paired device: {deviceInfo.Name} (ID: {deviceInfo.Id})");
                await TryAddBluetoothDevice(deviceInfo);
            }

            // Then, search for nearby unpaired devices
            Services.Logger.Debug("[BLE] Searching for unpaired devices...");
            var unpairedSelector = Windows.Devices.Bluetooth.BluetoothLEDevice.GetDeviceSelectorFromPairingState(false);
            var unpairedDevices = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(unpairedSelector);
            Services.Logger.Info($"[BLE] Found {unpairedDevices.Count} unpaired devices");

            foreach (var deviceInfo in unpairedDevices)
            {
                Services.Logger.Debug($"[BLE] Unpaired device: {deviceInfo.Name} (ID: {deviceInfo.Id})");
                await TryAddBluetoothDevice(deviceInfo);
            }

            Services.Logger.Info($"[BLE] Total devices added to list: {_bluetoothDevices.Count}");
            UpdateStatusBar(string.Format(Loc("StrBtFoundCount"), _bluetoothDevices.Count));

            // Pre-select last used BT device
            if (!string.IsNullOrEmpty(_currentSettings.LastBtDevice))
            {
                var match = _bluetoothDevices.FirstOrDefault(d => d.Name == _currentSettings.LastBtDevice);
                if (match != null) BluetoothDeviceComboBox.SelectedItem = match;
            }

            if (_bluetoothDevices.Count == 0 && interactive)
            {
                MessageBox.Show(Loc("StrBtNoneFound"), Loc("StrSettingsSavedTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[BLE] ERROR scanning Bluetooth: {ex.Message}");
            Services.Logger.Error($"[BLE] Stack trace: {ex.StackTrace}");
            MessageBox.Show(string.Format(Loc("StrBtScanFailed"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ScanBluetoothButton.IsEnabled = true;
        }
    }

    private async Task TryAddBluetoothDevice(Windows.Devices.Enumeration.DeviceInformation deviceInfo)
    {
        try
        {
            if (string.IsNullOrEmpty(deviceInfo.Name))
            {
                Services.Logger.Debug($"[BLE] Skipping device with empty name (ID: {deviceInfo.Id})");
                return;
            }

            // Try to get the actual BLE device to extract the Bluetooth address
            var bleDevice = await Windows.Devices.Bluetooth.BluetoothLEDevice.FromIdAsync(deviceInfo.Id);
            if (bleDevice != null)
            {
                var address = bleDevice.BluetoothAddress;
                Services.Logger.Debug($"[BLE] Device '{deviceInfo.Name}' has address: {address:X}");

                // Check if already in list (avoid duplicates)
                if (!_bluetoothDevices.Any(d => d.Address == address))
                {
                    _bluetoothDevices.Add(new Models.BluetoothDeviceInfo
                    {
                        Name = deviceInfo.Name,
                        Address = address
                    });
                    Services.Logger.Debug($"[BLE] Added device '{deviceInfo.Name}' to list");
                }
                else
                {
                    Services.Logger.Debug($"[BLE] Device '{deviceInfo.Name}' already in list, skipping");
                }

                bleDevice.Dispose();
            }
            else
            {
                Services.Logger.Warn($"[BLE] Could not get BluetoothLEDevice for {deviceInfo.Name}");
            }
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[BLE] Error adding device {deviceInfo.Name}: {ex.Message}");
        }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_connectionService?.IsConnected == true)
        {
            try
            {
                _intentionalDisconnect = true;
                _isReconnecting = false;
                ConnectButton.IsEnabled = false;
                UpdateStatusBar(Loc("StrDisconnecting"));
                SetConnectionStatus(ConnectionStatus.Disconnecting);

                // Disconnect im Hintergrund, nicht auf UI-Thread blockieren.
                // Zeitlich begrenzen: falls das Schließen eines hängenden/Nicht-Node-Ports
                // ausnahmsweise doch blockiert, gibt die UI trotzdem wieder frei.
                var disconnectTask = Task.Run(() =>
                {
                    _protocolService.Disconnect();
                    System.Threading.Thread.Sleep(200);
                    _connectionService?.Disconnect();
                });
                if (await Task.WhenAny(disconnectTask, Task.Delay(8000)) != disconnectTask)
                    Services.Logger.Warn("[SERIAL] Disconnect took longer than 8s — freeing the UI anyway (teardown continues in background)");

                ConnectButton.Content = Loc("StrConnect");
                UpdateStatusBar(Loc("StrDisconnectedMsg"));
                SetConnectionStatus(ConnectionStatus.Disconnected);
                _myNodeId = 0;
                StationNameEditButton.Visibility = Visibility.Collapsed;
                RefreshActiveStationName();
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Disconnect error: {ex.Message}");
                UpdateStatusBar(Loc("StrDisconnectError"));
                SetConnectionStatus(ConnectionStatus.Error);
            }
            finally
            {
                ConnectButton.IsEnabled = true;
            }
        }
        else
        {
            // Create connection parameters based on selected connection type
            ConnectionParameters? connectionParams = null;
            string displayName = string.Empty;

            switch (_currentConnectionType)
            {
                case Services.ConnectionType.Serial:
                    var selectedPort = PortComboBox.SelectedItem as string;
                    if (string.IsNullOrEmpty(selectedPort))
                    {
                        MessageBox.Show(Loc("StrSelectComPort"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    connectionParams = new SerialConnectionParameters
                    {
                        PortName = selectedPort,
                        BaudRate = 115200
                    };
                    displayName = selectedPort;
                    break;

                case Services.ConnectionType.Bluetooth:
                    var selectedDevice = BluetoothDeviceComboBox.SelectedItem as Models.BluetoothDeviceInfo;
                    if (selectedDevice == null)
                    {
                        MessageBox.Show(Loc("StrSelectBtDevice"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    connectionParams = new BluetoothConnectionParameters
                    {
                        DeviceAddress = selectedDevice.Address,
                        DeviceName = selectedDevice.Name
                    };
                    displayName = selectedDevice.Name;
                    break;

                case Services.ConnectionType.Tcp:
                    var host = TcpHostBox.Text.Trim();
                    if (string.IsNullOrEmpty(host))
                    {
                        MessageBox.Show(Loc("StrEnterTcpHost"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (!int.TryParse(TcpPortTextBox.Text, out var port) || port <= 0 || port > 65535)
                    {
                        MessageBox.Show(Loc("StrEnterTcpPort"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    connectionParams = new TcpConnectionParameters
                    {
                        Hostname = host,
                        Port = port
                    };
                    displayName = $"{host}:{port}";
                    break;
            }

            if (connectionParams == null) return;

            try
            {
                _intentionalDisconnect = false;
                _isReconnecting = false;
                _bleDropMonitor.Reset();
                _lastConnectionParams = connectionParams;
                _lastConnectionType = _currentConnectionType;

                ConnectButton.IsEnabled = false;
                UpdateStatusBar(string.Format(Loc("StrConnectingTo"), displayName));
                SetConnectionStatus(ConnectionStatus.Connecting);

                // Create new connection service based on type
                _connectionService?.Dispose();
                _connectionService = _currentConnectionType switch
                {
                    Services.ConnectionType.Serial => new SerialConnectionService(),
                    Services.ConnectionType.Bluetooth => new BluetoothConnectionService(),
                    Services.ConnectionType.Tcp => new TcpConnectionService(),
                    _ => throw new InvalidOperationException($"Unknown connection type: {_currentConnectionType}")
                };

                // Create new protocol service with the new connection
                // (Protocol service subscribes to DataReceived in its constructor)
                _linkEvidence = null;   // new node objects on this connection → reload our link memory for them
                _protocolService = new MeshtasticProtocolService(_connectionService);
                _pollingService?.AttachProtocol(_protocolService);
                _protocolService.MessageReceived += OnMessageReceived;
                _protocolService.MessageDeliveryUpdated += OnMessageDeliveryUpdated;
                _protocolService.PkiMessageDecrypted += OnPkiMessageDecrypted;
                _protocolService.NodeInfoReceived += OnNodeInfoReceived;
                _protocolService.NodeDbCleared += OnNodeDbCleared;
                _protocolService.ChannelInfoReceived += OnChannelInfoReceived;
                _protocolService.LoRaConfigReceived += OnLoRaConfigReceived;
                _protocolService.DeviceInfoReceived += OnDeviceInfoReceived;
                _protocolService.PacketCountChanged += OnPacketCountChanged;
                _protocolService.TracerouteReceived += OnTracerouteReceived;
                _protocolService.ReactionReceived += OnReactionReceived;
                _protocolService.RequestEchoReceived += OnRequestEchoReceived;
        _protocolService.PacketObserved += OnPacketObserved;   // live situation map (Funk-Echo window)
        _protocolService.NodeStatusReceived  += OnNodeStatusReceived;
        _protocolService.StatusMessageConfigReceived += OnStatusMessageConfigReceived;
        _protocolService.LinkStale += OnLinkStale;
                _protocolService.DeviceTelemetryReceived += OnDeviceTelemetryReceived;
                _protocolService.MqttConfigReceived += OnMqttConfigReceived;
                WireSharedProtocolEvents();
                if (_db != null) _protocolService.SetDatabase(_db);
                if (_nodeKeyService != null) _protocolService.SetNodeKeyService(_nodeKeyService);
                _protocolService.SetPskMismatchAction(_currentSettings.NodeKeyMismatchAction);
                // Re-apply debug flags: a fresh service instance defaults them to off,
                // so serial/device debug would otherwise never take effect on the
                // connection that actually matters.
                _protocolService.SetDebugSerial(_currentSettings.DebugSerial);
                _protocolService.SetLogSecrets(_currentSettings.DebugLogSecrets);
                _protocolService.SetDebugDevice(_currentSettings.DebugDevice);
                _dmWindow?.UpdateProtocolService(_protocolService);
                PrepareVirtualNode();

                // Recreate proxy with new protocol service
                _mqttProxyService?.Dispose();
                _mqttProxyService = new MqttProxyService(_protocolService);
                _mqttProxyService.StatusChanged += (s, msg) => Dispatcher.Invoke(() => UpdateStatusBar(msg));

                // Wire up connection state changed
                _connectionService.ConnectionStateChanged += OnConnectionStateChanged;

                // MeshStick: a stopped local meshtasticd service is started before the TCP connect
                if (_currentConnectionType == Services.ConnectionType.Tcp)
                    await EnsureLocalDaemonAsync(connectionParams);

                // Connect
                await _connectionService.ConnectAsync(connectionParams);

                // Save last used connection settings
                _currentSettings = _currentSettings with { LastConnectionType = _currentConnectionType.ToString() };
                if (_currentConnectionType == Services.ConnectionType.Serial)
                {
                    _currentSettings = _currentSettings with { LastComPort = displayName };
                }
                else if (_currentConnectionType == Services.ConnectionType.Tcp)
                {
                    var tcpParams = (TcpConnectionParameters)connectionParams;
                    _currentSettings = _currentSettings with
                    {
                        LastTcpHost = tcpParams.Hostname,
                        LastTcpPort = tcpParams.Port
                    };
                    RememberTcpEndpoint(tcpParams.Hostname, tcpParams.Port);   // saved with the settings below
                }
                else if (_currentConnectionType == Services.ConnectionType.Bluetooth)
                {
                    _currentSettings = _currentSettings with { LastBtDevice = displayName };
                }
                SettingsService.Save(_currentSettings);

                // GUI sofort als "Verbunden" anzeigen
                ConnectButton.Content = Loc("StrDisconnect");
                ConnectButton.IsEnabled = true;
                UpdateStatusBar(string.Format(Loc("StrConnectedInit"), displayName));
                SetConnectionStatus(ConnectionStatus.Initializing);

                // Initialisierung im Hintergrund starten (nicht blockieren!)
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _protocolService.InitializeAsync();
                        NotifyBleInitComplete();   // config + node list loaded → release the fast BLE interval
                        await ApplyPendingRestorePositionAsync();   // MainWindow.FirmwareUpdate.cs
                        if (_currentSettings.AutoTimeSyncOnConnect)
                            await _protocolService.SendTimeSyncAsync();
                        StartTimeSyncTimer();
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (!(_connectionService?.IsConnected == true)) return;
                            UpdateStatusBar(string.Format(Loc("StrConnectedReady"), displayName));
                            SetConnectionStatus(ConnectionStatus.Ready);
                            NodeConfigButton.IsEnabled = true;
                            RemoteAdminButton.IsEnabled = true;
                            StartVirtualNodeIfEnabled();
                        });
                    }
                    catch (Exception initEx)
                    {
                        Services.Logger.Error($"Initialization error: {initEx.Message}");
                        Dispatcher.BeginInvoke(() =>
                        {
                            UpdateStatusBar(string.Format(Loc("StrConnectedInitError"), displayName));
                            SetConnectionStatus(ConnectionStatus.Error);
                        });
                    }
                });
            }
            catch (Exception ex)
            {
                // Translate common socket errors to user-friendly localized messages
                var userMsg = ex.Message;
                if (ex is System.Net.Sockets.SocketException se && se.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionRefused
                    || ex.InnerException is System.Net.Sockets.SocketException se2 && se2.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionRefused)
                    userMsg = Loc("StrErrConnectionRefused");
                UpdateStatusBar(Loc("StrConnectionFailed"));
                SetConnectionStatus(ConnectionStatus.Error);
                ConnectButton.IsEnabled = true;

                // BLE: the stored Windows bond no longer fits the node (service table without the Meshtastic
                // service, keys refused) — typical after a firmware update, factory reset or an OTA loader under
                // the same address. Only the user decides whether to remove it; the client never unpairs on its own.
                if (connectionParams is BluetoothConnectionParameters btParams && ex is Services.BleStaleBondException stale)
                {
                    if (await AskUnpairAsync(stale.Evidence, null) && await UnpairWithStatusAsync(btParams.DeviceAddress))
                    {
                        await Task.Delay(1500);
                        Connect_Click(sender, e); // second attempt pairs afresh (Windows may ask for the PIN)
                    }
                    return;
                }
                // BLE: node off, out of range or rebooting — nothing wrong with the pairing, just try again later.
                if (ex is Services.BleUnreachableException)
                {
                    MessageBox.Show(this, Loc("StrBleUnreachable"), Loc("StrConnectionFailed"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                MessageBox.Show(string.Format(Loc("StrConnectFailed"), userMsg), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void PortComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        await SendMessage();
    }

    // Text formatting toolbar (channel input) — wraps the selection in Meshtastic markers.
    private void FormatBold_Click(object sender, RoutedEventArgs e)   => Helpers.TextFormattingHelper.Wrap(MessageTextBox, "**", "**");
    private void FormatItalic_Click(object sender, RoutedEventArgs e) => Helpers.TextFormattingHelper.Wrap(MessageTextBox, "*", "*");
    private void FormatStrike_Click(object sender, RoutedEventArgs e) => Helpers.TextFormattingHelper.Wrap(MessageTextBox, "~~", "~~");
    private void FormatMono_Click(object sender, RoutedEventArgs e)   => Helpers.TextFormattingHelper.Wrap(MessageTextBox, "`", "`");
    private void FormatLink_Click(object sender, RoutedEventArgs e)   => Helpers.TextFormattingHelper.InsertLink(MessageTextBox, Loc("StrFormatLinkLabel"));

    private async void AlertBell_Click(object sender, RoutedEventArgs e)
    {
        if (!_connectionService.IsConnected)
        {
            MessageBox.Show(Loc("StrNotConnected"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var result = MessageBox.Show(
            string.Format(Loc("StrAlertConfirmText"), "\n"),
            Loc("StrAlertConfirmTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes)
            return;

        try
        {
            AlertBellButton.IsEnabled = false;

            // Send Alert Bell - use EMOJI ?? (as used by other clients)
            string alertMessage;
            var additionalText = MessageTextBox.Text.Trim();

            if (!string.IsNullOrEmpty(additionalText))
            {
                // ASCII BEL (triggers the firmware bell) + bell emoji + user text
                alertMessage = Helpers.EmojiPalette.AlertPrefix + additionalText;
                MessageTextBox.Clear();
            }
            else
            {
                // ASCII BEL + bell emoji + standard text (compatible with other Meshtastic clients)
                alertMessage = Helpers.EmojiPalette.AlertPrefix + "Alert Bell Character!";
            }

            // Debug log with hex dump (only if debug messages enabled)
            if (_currentSettings.DebugMessages)
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(alertMessage);
                var hexDump = string.Join(" ", bytes.Select(b => $"{b:X2}"));
                Services.Logger.Info($"[MSG DEBUG] Sending Alert Bell {bytes.Length} bytes: {hexDump}");
                Services.Logger.Info($"[MSG DEBUG] Text: '{alertMessage}'");
            }

            uint sentId = await _protocolService.SendTextMessageAsync(alertMessage, 0xFFFFFFFF, (uint)_activeChannelIndex);

            // Show our own alert in the chat too (strip the 0x07 control char for display, keep 🔔)
            var activeChannel = _channels.FirstOrDefault(c => c.Index == _activeChannelIndex);
            var channelName = activeChannel?.Name ?? $"Kanal {_activeChannelIndex}"; // i18n-ok: fallback name is part of the key of the channel history file, must not follow the language
            var displayText = alertMessage.Replace(Helpers.EmojiPalette.BellChar, "").Trim();

            var sentMessage = new MessageItem
            {
                Id = sentId,
                Time = DateTime.Now.ToString("HH:mm"),
                From = Loc("StrMe"),
                FromId = _myNodeId,
                Message = displayText,
                Channel = _activeChannelIndex.ToString(),
                ChannelName = channelName,
                IsViaMqtt = false,
                IsOwnMessage = true,
                HasAlertBell = true,
            };
            _allMessages.Add(sentMessage);
            if (sentId != 0) _messageById[sentId] = sentMessage;
            MessageItem.InsertByTime(_messages, sentMessage);
            MessageListView.ScrollIntoView(sentMessage);

            if (_messageDbManager != null)
            {
                var dbChanName = channelName;
                var dbChanIdx  = _activeChannelIndex;
                var dbMsg      = sentMessage;
                Task.Run(() => _messageDbManager.InsertChannelMessage(dbChanIdx, dbChanName, dbMsg));
            }
            Services.MessageLogger.LogChannelMessage(_activeChannelIndex, channelName, Loc("StrMe"), displayText, false);

            UpdateStatusBar(Loc("StrAlertSent"));
        }
        catch (Exception ex)
        {
            MessageBox.Show(string.Format(Loc("StrAlertSendError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            AlertBellButton.IsEnabled = true;
        }
    }

    private async void MessageTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // "@" autocomplete open: arrows / Enter / Tab / Escape belong to it (#93, MainWindow.Compose.cs)
        if (HandleMentionKey(e)) return;
        // Enter sends; Shift+Enter falls through to AcceptsReturn and inserts a line break (#72)
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            await SendMessage();
        }
    }

    private async Task SendMessage()
    {
        var message = MessageTextBox.Text.Trim();
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        // One packet holds 233 bytes of encoded Data, not 200 characters: umlauts take 2 bytes, Hebrew and
        // Cyrillic 2 per letter, emoji 4 and more — the old character cap let a 400-byte text through to a
        // TooLarge NAK from our own node (#98). A direct message and an AEAD channel have 8 bytes less
        // (TextMessageBudget). The counter under the box shows the budget while typing.
        uint replyIdForBudget = _replyToMessage?.Id ?? 0;
        bool authTag = ComposeHasAuthTag;
        if (!Models.TextMessageBudget.Fits(message, replyIdForBudget, authTag))
        {
            System.Media.SystemSounds.Beep.Play();
            UpdateStatusBar(string.Format(Loc("StrMsgTooLong"),
                Models.TextMessageBudget.BytesOf(message), Models.TextMessageBudget.MaxTextBytes(replyIdForBudget, authTag)));
            return;
        }

        if (!_connectionService.IsConnected)
        {
            MessageBox.Show(Loc("StrNotConnected"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Inline DM open → send a direct message to that partner instead of a channel broadcast.
        if (DmInline && _currentDmPartner != 0)
        {
            await SendInlineDmAsync(_currentDmPartner, message);
            return;
        }

        var replyTarget = _replyToMessage;
        var activeChannel = _channels.FirstOrDefault(c => c.Index == _activeChannelIndex);
        var channelName = activeChannel?.Name ?? $"Kanal {_activeChannelIndex}"; // i18n-ok: fallback name is part of the key of the channel history file, must not follow the language

        // Show the bubble immediately with a "Sending…" status, then hand it to the radio. The
        // status advances to Sent → Delivered (ACK) / Failed (NAK, error, or timeout → resend).
        var sentMessage = new MessageItem
        {
            Time = DateTime.Now.ToString("HH:mm"),
            From = Loc("StrMe"),
            FromId = _myNodeId,
            Message = message,
            Channel = _activeChannelIndex.ToString(),
            ChannelIndex = (uint)_activeChannelIndex,
            ChannelName = channelName,
            ToId = 0xFFFFFFFF, // broadcast on a channel
            IsViaMqtt = false,
            IsOwnMessage = true,
            Status = SendState.Sending,
            ReplyId = replyTarget?.Id ?? 0,
            ReplyFromName = replyTarget?.From ?? string.Empty,
            ReplyPreview = replyTarget?.Message?.Length > 60 ? replyTarget.Message[..60] + "…" : replyTarget?.Message ?? string.Empty
        };
        _allMessages.Add(sentMessage);
        MessageItem.InsertByTime(_messages, sentMessage);
        MessageListView.ScrollIntoView(sentMessage);

        // Clear reply state + input
        _replyToMessage = null;
        ReplyIndicatorPanel.Visibility = Visibility.Collapsed;
        MessageTextBox.Clear();

        await SendMessageItemAsync(sentMessage, message, 0xFFFFFFFF, (uint)_activeChannelIndex,
            sentMessage.ReplyId, channelName, persist: true);
        UpdateStatusBar(string.Format(Loc("StrMsgSentChannel"), _activeChannelIndex));
    }

    // Grace period before an un-ACKed message is flagged Failed. Matches the Meshtastic
    // Android/iOS SEND_ACK_TIMEOUT (5 min) — generous, well past the radio's retransmit window.
    private static readonly TimeSpan SendAckTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Core send path (also used by the resend button): hands the message to the radio and
    /// tracks its delivery status (Sending → Sent → Delivered on ACK / Failed on NAK, error or
    /// timeout). Every text is sent with want_ack, so a DM ACK or a broadcast implicit-ACK confirms it.</summary>
    private async Task SendMessageItemAsync(MessageItem item, string text, uint destId, uint channel,
                                            uint replyId, string channelName, bool persist)
    {
        item.Status = SendState.Sending;
        SendButton.IsEnabled = false;
        try
        {
            uint sentId = await _protocolService.SendTextMessageAsync(text, destId, channel, replyId);
            item.Id = sentId;
            if (sentId != 0) _messageById[sentId] = item;
            item.Status = SendState.Sent;
            _ = AwaitDeliveryAsync(item, sentId);

            if (persist && _messageDbManager != null)
            {
                var dbChanName = channelName; var dbChanIdx = (int)channel; var dbMsg = item;
                Task.Run(() => _messageDbManager.InsertChannelMessage(dbChanIdx, dbChanName, dbMsg));
            }
            Services.MessageLogger.LogChannelMessage((int)channel, channelName, Loc("StrMe"), text, false);
        }
        catch (Exception ex)
        {
            item.Status = SendState.Failed;
            Services.Logger.Error($"Send failed: {ex.Message}");
        }
        finally
        {
            SendButton.IsEnabled = true;
        }
    }

    /// <summary>A sent message stays "Sent"/"Sending" until its ACK flips it to Delivered or Relayed (or a
    /// NAK to Failed). If nothing arrives within <see cref="SendAckTimeout"/>, flag it Failed for resend.
    /// A relayed message keeps its grey double check — it did reach the mesh.</summary>
    private async Task AwaitDeliveryAsync(MessageItem item, uint packetId)
    {
        await Task.Delay(SendAckTimeout);
        if (item.Id == packetId && item.Status is SendState.Sending or SendState.Sent)
            item.Status = SendState.Failed;
    }

    private void OnMessageDeliveryUpdated(object? sender, DeliveryUpdate e)
    {
        _dmWindow?.ApplyDelivery(e);   // the separate DM window keeps its own id → bubble map (#98)
        Dispatcher.BeginInvoke(() =>
        {
            // The bubble decides (MessageItem.ApplyDelivery): a receipt from the addressed node → Delivered
            // (final), the firmware's implicit ack for a relay's rebroadcast → Relayed, MAX_RETRANSMIT after
            // that is ignored, other NAKs → Failed with the reason. The forged-ack proof stays flag-only
            // (‼ + red), it never changes the outcome. An id superseded by a resend stays mapped here so a
            // late event still finds its bubble — ApplyDelivery ignores it because the item carries the new id.
            if (_messageById.TryGetValue(e.PacketId, out var msg))
                msg.ApplyDelivery(e);
        });
    }

    /// <summary>Resend a previously failed own message (reuses its bubble, new packet id).</summary>
    private async void ResendMessage(MessageItem? item)
    {
        if (item is null || !item.IsOwnMessage || string.IsNullOrEmpty(item.Message)) return;
        bool isDm = item.ToId != 0 && item.ToId != 0xFFFFFFFF;
        uint dest = isDm ? item.ToId : 0xFFFFFFFF;
        uint channel = isDm ? 0u : item.ChannelIndex;
        await SendMessageItemAsync(item, item.Message, dest, channel, item.ReplyId, item.ChannelName, persist: false);
    }

    private void ResendButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is MessageItem msg) ResendMessage(msg);
    }

    /// <summary>Send an inline (WhatsApp-style) direct message to <paramref name="partnerId"/> and
    /// show it in the right-hand chat with delivery status.</summary>
    private async Task SendInlineDmAsync(uint partnerId, string text)
    {
        var replyTarget = _replyToMessage;
        _dmByPartner.TryGetValue(partnerId, out var dmItem);
        var dmName = dmItem?.Name ?? $"!{partnerId:x8}";

        var msg = new MessageItem
        {
            Time = DateTime.Now.ToString("HH:mm"),
            From = Loc("StrMe"),
            FromId = _myNodeId,
            ToId = partnerId,
            Message = text,
            IsOwnMessage = true,
            Status = SendState.Sending,
            ChannelName = dmName,
            // Our node encrypts a DM with PKI whenever it holds the recipient's key (we push it before each DM)
            IsPki = _allNodes.FirstOrDefault(n => n.NodeId == partnerId)?.PkiKeyKnown == true ? 1 : 0,
            ReplyId = replyTarget?.Id ?? 0,
            ReplyFromName = replyTarget?.From ?? string.Empty,
            ReplyPreview = replyTarget?.Message?.Length > 60 ? replyTarget.Message[..60] + "…" : replyTarget?.Message ?? string.Empty
        };
        _allMessages.Add(msg);
        if (dmItem != null) { dmItem.LastActivity = DateTime.Now; SortDmSidebar(); }
        if (_currentDmPartner == partnerId)
        {
            MessageItem.InsertByTime(_messages, msg);
            MessageListView.ScrollIntoView(msg);
        }

        _replyToMessage = null;
        ReplyIndicatorPanel.Visibility = Visibility.Collapsed;
        MessageTextBox.Clear();

        // channel 0 for a DM; not persisted to the channel DB.
        await SendMessageItemAsync(msg, text, partnerId, 0, msg.ReplyId, dmName, persist: false);

        // Persist the outgoing DM under its partner in dm.db (the channel DB is wrong for it, hence
        // persist:false above) — before, only the separate DM window stored what it sent.
        if (_messageDbManager != null && msg.Status != SendState.Failed)
        {
            var persisted = msg;
            Task.Run(() => _messageDbManager.InsertDmMessage(partnerId, persisted));
        }
    }

    private const string MeshHessenPsk = "+uTMEaOR7hkqaXv+DROOEd5BhvAIQY/CZ/Hr4soZcOU=";
    private const string MeshHessenName = "Mesh Hessen";

    /// <summary>The Mesh-Hessen channel is on the node when a channel has its key AND its name: the name is
    /// part of the channel hash, so the same key under another name does not talk to the mesh.</summary>
    private bool HasMeshHessenChannel() => _channels.Any(c => c.Psk == MeshHessenPsk && c.Name == MeshHessenName);

    private void ChannelsListView_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Select the right-clicked row — WPF ListViews don't select on right-click, so
        // "Copy PSK" could silently copy the PSK of a previously selected channel.
        if (e.OriginalSource is DependencyObject d)
        {
            var container = ItemsControl.ContainerFromElement(ChannelsListView, d) as ListViewItem;
            if (container?.Content is Models.ChannelInfo clicked)
                ChannelsListView.SelectedItem = clicked;
        }
    }

    private void ChannelContextMenu_CopyPsk_Click(object sender, RoutedEventArgs e)
    {
        if (ChannelsListView.SelectedItem is Models.ChannelInfo channel)
            CopyChannelKey(channel);
    }

    /// <summary>Copy button in the key column of the channel list (Tag = the row's channel).</summary>
    private void ChannelCopyPsk_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Models.ChannelInfo channel)
            CopyChannelKey(channel);
    }

    private void CopyChannelKey(Models.ChannelInfo channel)
    {
        if (string.IsNullOrEmpty(channel.Psk)) return;
        try
        {
            Clipboard.SetText(channel.Psk);
            UpdateStatusBar(string.Format(Loc("StrChKeyCopied"), channel.Name));
        }
        catch (Exception ex)
        {
            // The clipboard is a shared Windows resource; another program can hold it for a moment.
            Services.Logger.Warn($"Copying the channel key failed: {ex.Message}");
        }
    }

    private async void AddChannel_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddChannelWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            try
            {
                // The dialog hands over the bytes to write: a chosen "no encryption" is one byte 0, never an
                // empty key by accident (which on a secondary channel would mean the key of the primary).
                var pskBytes = dialog.Psk;
                if (NodeHasChannel(dialog.ChannelName, pskBytes))
                {
                    MessageBox.Show(Loc("StrMwChExists"), Loc("StrHint"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                int freeIndex = FindFirstFreeChannelIndex();
                if (freeIndex < 0)
                {
                    MessageBox.Show(Loc("StrChNoFreeSlot"), Loc("StrError"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                await _protocolService.SetChannelAsync(freeIndex, dialog.ChannelName, pskBytes, secondary: true,
                    uplinkEnabled: dialog.Uplink, downlinkEnabled: dialog.Downlink);

                await Task.Delay(1000);
                await _protocolService.RefreshChannelAsync(freeIndex);

                UpdateMeshHessenButtonState();
                Services.Logger.Info($"Channel '{dialog.ChannelName}' added at index {freeIndex}");
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(Loc("StrChAddError"), ex.Message), Loc("StrError"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void DeleteChannel_Click(object sender, RoutedEventArgs e)
    {
        if (ChannelsListView.SelectedItem is not ChannelInfo selectedChannel)
        {
            MessageBox.Show(Loc("StrChSelectFirst"), Loc("StrHint"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (selectedChannel.Index == 0)
        {
            MessageBox.Show(Loc("StrChPrimaryNoDelete"), Loc("StrHint"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var result = MessageBox.Show(
            string.Format(Loc("StrDeleteChannelConfirm"), selectedChannel.Name, selectedChannel.Index),
            Loc("StrDeleteChannel"), MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes) return;

        try
        {
            await _protocolService.DeleteChannelAsync(selectedChannel.Index);

            // Refresh all channels from device (indices shifted)
            _channels.Clear();
            await Task.Delay(500);
            await _protocolService.RefreshAllChannelsAsync();

            UpdateMeshHessenButtonState();
            Services.Logger.Info($"Channel '{selectedChannel.Name}' (Index {selectedChannel.Index}) deleted");
        }
        catch (Exception ex)
        {
            MessageBox.Show(string.Format(Loc("StrChDeleteError"), ex.Message), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BrowseChannels_Click(object sender, RoutedEventArgs e)
    {
        // The browser marks what the device already has, so the duplicate is visible before choosing.
        // A channel is name plus key: two list entries that share a key are two channels.
        var browser = new ChannelBrowserWindow(_channels.Select(c => (c.Name, c.Psk))) { Owner = this };
        if (browser.ShowDialog() == true && browser.SelectedChannel != null)
        {
            try
            {
                var entry = browser.SelectedChannel;
                var pskBytes = Convert.FromBase64String(entry.Psk);

                // Refused, never cut: a cut name is another channel (the name is part of the channel hash)
                if (!ChannelEdit.NameFits(entry.Name))
                {
                    MessageBox.Show(Loc("StrChannelNameTooLong"), Loc("StrError"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (CsvChannelEntry.IsOnDevice(entry, _channels.Select(c => (c.Name, c.Psk))))
                {
                    MessageBox.Show(Loc("StrMwChExists"), Loc("StrHint"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                int freeIndex = FindFirstFreeChannelIndex();
                if (freeIndex < 0)
                {
                    MessageBox.Show(Loc("StrChNoFreeSlot"), Loc("StrError"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                bool mqttEnabled = entry.MqttEnabled.Equals("true", StringComparison.OrdinalIgnoreCase);

                await _protocolService.SetChannelAsync(freeIndex, entry.Name, pskBytes,
                    secondary: true, uplinkEnabled: mqttEnabled, downlinkEnabled: mqttEnabled);

                await Task.Delay(1000);
                await _protocolService.RefreshChannelAsync(freeIndex);

                UpdateMeshHessenButtonState();
                Services.Logger.Info($"Channel '{entry.Name}' from list added at index {freeIndex}");
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(Loc("StrChAddError"), ex.Message), Loc("StrError"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void AddMeshHessenChannel_Click(object sender, RoutedEventArgs e)
    {
        if (_connectionService?.IsConnected != true || _protocolService == null)
        {
            MessageBox.Show(Loc("StrFwErrNotConnected"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            Loc("StrMhConfirmText"),
            Loc("StrMhConfirmTitle"), MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        MeshHessenButton.IsEnabled = false;
        try
        {
            await ApplyMeshHessenProfileAsync();
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[MeshHessen] Apply error: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrMhWriteError"), ex.Message), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            UpdateMeshHessenButtonState();
        }
    }

    /// <summary>
    /// Writes the Mesh-Hessen profile reboot-safely and staged, then verifies by read-back and
    /// automatically pulls in whatever is still missing on a second pass.
    /// Each pass wraps all writes in a single BeginEdit/CommitEdit transaction so the device applies
    /// everything and reboots exactly ONCE (at commit) — this avoids the mid-sequence reboot that
    /// otherwise dropped the channel write. The LoRa config is written twice (once before and once
    /// after the channel): the first write triggers the firmware's region-change coercion
    /// (EU868 has a duty-cycle limit → it force-sets ignore_mqtt=true); the second write leaves the
    /// region unchanged, so the coercion is skipped and our ignore_mqtt=false + ok_to_mqtt=true stick.
    /// See meshhessen-client-lite/docs/findings/ignore-mqtt-eu868-coercion.md.
    /// </summary>
    private async Task ApplyMeshHessenProfileAsync()
    {
        var r = await ApplyMeshHessenProfileCoreAsync();
        if (r.Error != null)
        {
            MessageBox.Show(r.Error, "Mesh-Hessen", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        UpdateStatusBar(Loc(r.Ok ? "StrMhStatusOk" : "StrMhStatusDiff"));
        MessageBox.Show(
            r.Report + (r.Ok ? "" : Loc("StrMhResultStillDiff")),
            Loc("StrMhResultTitle"), MessageBoxButton.OK,
            r.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    /// <summary>The profile write without any dialogs — shared by the Channels tab button and the MeshStick wizard.</summary>
    private async Task<MeshHessenApplyResult> ApplyMeshHessenProfileCoreAsync()
    {
        if (_connectionService?.IsConnected != true || _protocolService == null)
            return new MeshHessenApplyResult(false, "", Loc("StrFwErrNotConnected"));
        if (_channels.All(c => c.Psk != MeshHessenPsk) && FindFirstFreeChannelIndex() < 0)
            return new MeshHessenApplyResult(false, "", Loc("StrMhNoFreeSlot"));

        // Up to two passes: write → reboot → reconnect → read back → and if something is still
        // missing (e.g. the firmware coerced a value), pull exactly that in on a second pass.
        (bool AllOk, string Text) result = (false, "");
        const int maxPasses = 2;
        for (int pass = 1; pass <= maxPasses; pass++)
        {
            // Build the target from the freshly-read config each pass (fields we don't own stay put).
            var lora = _currentLoRaConfig?.Clone() ?? new LoRaConfig();
            lora.Region         = Region.Eu868;
            lora.UsePreset      = true;
            lora.ModemPreset    = ModemPreset.ShortSlow;
            lora.HopLimit       = 7;
            lora.TxEnabled      = true;
            lora.ConfigOkToMqtt = true;   // ok_to_mqtt  -> 1
            lora.IgnoreMqtt     = false;  // ignore_mqtt -> 0

            bool channelMissing = _channels.All(c => c.Psk != MeshHessenPsk);
            int channelIndex = channelMissing ? FindFirstFreeChannelIndex() : -1;

            UpdateStatusBar(Loc(pass == 1
                ? "StrMhStatusWriting"
                : "StrMhStatusPulling"));
            await WriteMeshHessenTransactionAsync(lora, channelMissing && channelIndex >= 0, channelIndex);

            UpdateStatusBar(Loc("StrMhStatusRebooting"));
            bool reconnected = await WaitForReconnectAndInitAsync();
            if (!reconnected)
            {
                return new MeshHessenApplyResult(false, "", Loc("StrMhReconnectFailed"));
            }

            // Wait for the re-init to repopulate the LoRa config + channels, then read back + verify.
            for (int i = 0; i < 40 && (_currentLoRaConfig == null || _channels.Count == 0); i++)
                await Task.Delay(500);
            await Task.Delay(1500);

            result = VerifyMeshHessenProfile();
            if (result.AllOk) break;

            Services.Logger.Warn($"[MeshHessen] Pass {pass}/{maxPasses}: profile still incomplete" +
                (pass < maxPasses ? " — pulling in the missing settings" : " — giving up"));
        }

        return new MeshHessenApplyResult(result.AllOk, result.Text);
    }

    /// <summary>One staged write of the Mesh-Hessen profile, wrapped in a single edit transaction so
    /// the device reboots only once at commit. LoRa is written twice (before and after the channel)
    /// to beat the EU868 ignore_mqtt coercion; the channel is written only when requested.</summary>
    private async Task WriteMeshHessenTransactionAsync(LoRaConfig lora, bool writeChannel, int channelIndex)
    {
        var svc = _protocolService!;
        static async Task Settle() => await Task.Delay(500);

        await svc.BeginEditSettingsAsync(); await Settle();

        // Stage 1 — Modem-Preset + Region (a region change triggers the ignore_mqtt coercion).
        await svc.SetLoRaConfigAsync(lora); await Settle();

        // Stage 2 — Kanaleinstellungen: Mesh-Hessen als Sekundärkanal, Uplink+Downlink für vollen MQTT-Relay.
        if (writeChannel)
        {
            var pskBytes = Convert.FromBase64String(MeshHessenPsk);
            await svc.SetChannelAsync(channelIndex, MeshHessenName, pskBytes,
                secondary: true, uplinkEnabled: true, downlinkEnabled: true);
            await Settle();
        }

        // Stage 3 — MQTT + Max-Hops: identischer LoRa-Write. Region jetzt unverändert → keine Coercion →
        // ignore_mqtt=false + ok_to_mqtt=true + hop=7 bleiben stehen.
        await svc.SetLoRaConfigAsync(lora); await Settle();

        // Commit — Gerät wendet alles an und startet EINMAL neu.
        await svc.CommitEditSettingsAsync();
        Services.Logger.Info("[MeshHessen] transaction committed (preset/region → channel → mqtt+hops); device reboots once");
    }

    /// <summary>Wait for a reboot-induced disconnect and the following auto-reconnect. Returns true
    /// once reconnected (or if no reboot happened and the link stayed up). Tick = 500 ms.</summary>
    private async Task<bool> WaitForReconnectAndInitAsync(int graceTicks = 40, int reconnectTicks = 180)
    {
        // Phase 1: detect the reboot (connection drops) within a grace window. If it never drops
        // (e.g. region was already EU868 → no reboot), the link stayed up → nothing to wait for.
        bool sawDisconnect = false;
        for (int i = 0; i < graceTicks; i++)
        {
            if (_connectionService?.IsConnected != true) { sawDisconnect = true; break; }
            await Task.Delay(500);
        }
        if (!sawDisconnect) return true;

        // Phase 2: wait for the auto-reconnect to bring the link back up.
        for (int i = 0; i < reconnectTicks; i++)
        {
            if (_connectionService?.IsConnected == true) return true;
            await Task.Delay(500);
        }
        return false;
    }

    /// <summary>Read-back verification of the applied Mesh-Hessen profile against the freshly
    /// re-read device config/channels. Returns a per-item ✓/✗ report.</summary>
    private (bool AllOk, string Text) VerifyMeshHessenProfile()
    {
        var sb = new System.Text.StringBuilder();
        bool ok = true;
        void Check(string label, bool cond) { sb.AppendLine($"  {(cond ? "✓" : "✗")} {label}"); ok &= cond; }

        sb.AppendLine(Loc("StrMhVerifyHeader"));
        var l = _currentLoRaConfig;
        if (l == null)
        {
            sb.AppendLine(Loc("StrMhVerifyNoLora"));
            ok = false;
        }
        else
        {
            Check(string.Format(Loc("StrMhVerifyRegion"), l.Region), l.Region == Region.Eu868);
            Check(string.Format(Loc("StrMhVerifyPreset"), l.ModemPreset, l.UsePreset), l.ModemPreset == ModemPreset.ShortSlow && l.UsePreset);
            Check(string.Format(Loc("StrMhVerifyHop"), l.HopLimit), l.HopLimit == 7);
            Check(string.Format(Loc("StrMhVerifyOkToMqtt"), l.ConfigOkToMqtt), l.ConfigOkToMqtt);
            Check(string.Format(Loc("StrMhVerifyIgnoreMqtt"), l.IgnoreMqtt), !l.IgnoreMqtt);
        }
        Check(Loc("StrMhVerifyChannel"), HasMeshHessenChannel());

        sb.AppendLine(Loc(ok ? "StrMhVerifyAllSet" : "StrMhVerifyDiff"));
        return (ok, sb.ToString());
    }

    private int FindFirstFreeChannelIndex()
    {
        var usedIndices = _channels
            .Where(c => !c.Role.Equals("DISABLED", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Index)
            .ToHashSet();
        for (int i = 1; i < 8; i++)
        {
            if (!usedIndices.Contains(i))
                return i;
        }
        return -1;
    }

    private void UpdateMeshHessenButtonState()
    {
        if (MeshHessenButton == null) return;

        // Enabled while connected AND the full Mesh-Hessen profile is not yet satisfied — so the
        // button can also be used to fix a partial state (e.g. channel present but ignore_mqtt still
        // coerced to true). Disabled only when everything is already in the target state.
        bool connected  = _connectionService?.IsConnected == true;
        bool channelOk  = HasMeshHessenChannel();
        var l = _currentLoRaConfig;
        bool loraOk = l != null
                      && l.Region == Region.Eu868
                      && l.ModemPreset == ModemPreset.ShortSlow && l.UsePreset
                      && l.HopLimit == 7
                      && l.ConfigOkToMqtt
                      && !l.IgnoreMqtt;

        MeshHessenButton.IsEnabled = connected && !(channelOk && loraOk);
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // The URL box belongs to the map style that is selected. An emptied box means "the built-in
            // address of THIS style" (it used to become the OSM standard address whatever the style), and
            // the built-in address is not written to the file as the user's choice (SettingsService.Save).
            var builtIn = new AppSettings();
            var osmUrl = _currentSettings.OSMTileUrl;
            var osmTopoUrl = _currentSettings.OSMTopoTileUrl;
            var osmDarkUrl = _currentSettings.OSMDarkTileUrl;
            string typedTileUrl = TileServerUrlTextBox.Text.Trim();
            switch (_currentSettings.MapSource)
            {
                case "osmtopo":
                    osmTopoUrl = typedTileUrl.Length > 0 ? typedTileUrl : builtIn.OSMTopoTileUrl;
                    break;
                case "osmdark":
                    osmDarkUrl = typedTileUrl.Length > 0 ? typedTileUrl : builtIn.OSMDarkTileUrl;
                    break;
                default:
                    osmUrl = typedTileUrl.Length > 0 ? typedTileUrl : builtIn.OSMTileUrl;
                    break;
            }

            // Vector style URL for the current map source (custom vector server), by the same rule
            var vectorOsmUrl = _currentSettings.VectorStyleOsmUrl;
            var vectorTopoUrl = _currentSettings.VectorStyleTopoUrl;
            var vectorDarkUrl = _currentSettings.VectorStyleDarkUrl;
            string typedStyleUrl = VectorStyleUrlTextBox.Text.Trim();
            switch (_currentSettings.MapSource)
            {
                case "osmtopo": vectorTopoUrl = typedStyleUrl.Length > 0 ? typedStyleUrl : builtIn.VectorStyleTopoUrl; break;
                case "osmdark": vectorDarkUrl = typedStyleUrl.Length > 0 ? typedStyleUrl : builtIn.VectorStyleDarkUrl; break;
                default:        vectorOsmUrl  = typedStyleUrl.Length > 0 ? typedStyleUrl : builtIn.VectorStyleOsmUrl; break;
            }

            // Number boxes: what is stored is what the box shows afterwards, and a corrected value is named.
            var shownNumbers = new List<(TextBox Box, int Stored)>();
            var corrections = new List<string>();
            int weatherHours = StoredNumber(WeatherHoursBox, "StrSignalWeatherHours", 1, 720, 6, shownNumbers, corrections);
            int antennaDays = StoredNumber(AntennaDaysBox, "StrSignalAntennasDays", 1, 365, 7, shownNumbers, corrections);
            // 0 switches the drift check off; any other value below one minute would fire on ordinary jitter
            int driftSeconds = StoredNumber(TimeSyncDriftBox, "StrTimeSyncDriftLabel", ClientSettingNumber.TimeSyncDriftMin,
                ClientSettingNumber.TimeSyncDriftMax, 300, shownNumbers, corrections, zeroMeansOff: true);
            int adminTimeout = StoredNumber(RemoteAdminTimeoutTextBox, "StrRemoteAdminTimeoutLabel", 5, 120, 30, shownNumbers, corrections);
            int vnodePort = StoredNumber(VirtualNodePortBox, "StrVirtualNodePort", 1, 65535, _currentSettings.VirtualNodePort, shownNumbers, corrections);

            // Kiosk: a password typed into the box is stored by this button too (it marks the tab as
            // unsaved like every other box), and kiosk mode is never left switched on without a password.
            string kioskHash = _currentSettings.KioskPasswordHash;
            bool kioskPasswordTyped = !string.IsNullOrEmpty(KioskPasswordBox?.Password);
            if (kioskPasswordTyped) kioskHash = KioskHashPassword(KioskPasswordBox!.Password);
            bool kioskWanted = KioskEnableCheckBox?.IsChecked == true;
            bool kioskRefused = kioskWanted && string.IsNullOrEmpty(kioskHash);

            // `with` copies every field of _currentSettings and only overrides the ones the
            // settings UI edits – new AppSettings fields are preserved automatically instead of
            // silently resetting to default (the failure mode the old full re-list invited).
            var settings = _currentSettings with
            {
                DarkMode = Services.ThemeModes.IsDark(SelectedThemeMode),
                ThemeMode = SelectedThemeMode,
                UiScalePercent = SelectedUiScale,
                StationName = StationNameTextBox.Text,
                ShowEncryptedMessages = ShowEncryptedMessagesCheckBox.IsChecked == true,
                OSMTileUrl = osmUrl,
                OSMTopoTileUrl = osmTopoUrl,
                OSMDarkTileUrl = osmDarkUrl,
                LogVerbose = LogVerboseCheckBox.IsChecked == true,
                DebugMessages = DebugMessagesCheckBox.IsChecked == true,
                DebugSerial = DebugSerialCheckBox.IsChecked == true,
                DebugLogSecrets = DebugLogSecretsCheckBox.IsChecked == true,
                DebugDevice = DebugDeviceCheckBox.IsChecked == true,
                DebugBluetooth = DebugBluetoothCheckBox.IsChecked == true,
                DebugBleNodeLog = DebugBleNodeLogCheckBox.IsChecked == true,
                BleGentleMode = BleGentleModeCheckBox.IsChecked == true,
                AlertBellSound = AlertBellSoundCheckBox.IsChecked == true,
                MessageToasts = MessageToastsCheckBox.IsChecked == true,
                FunkEchoEnabled = FunkEchoCheckBox.IsChecked == true,
                FunkEchoTone = (FunkEchoToneComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? "casual",
                FunkEchoToasts = FunkEchoToastsCheckBox.IsChecked == true,
                RadiationInSievert = RadiationSievertCheckBox.IsChecked == true,
                DmStyle = DmInlineCheckBox.IsChecked == true ? "inline" : "window",
                DmAutoPopup = DmAutoPopupCheckBox?.IsChecked != false,
                Language = (LanguageComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? "de",
                EnableLocationLogging = EnableLocationLoggingCheckBox.IsChecked == true,
                ShowEnvironmentData = ShowEnvironmentDataCheckBox.IsChecked == true,
                TelemetryRetentionDays = int.TryParse((TelemetryRetentionComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string, out var ret) ? ret : 90,
                NodeKeyMismatchAction = PskWarnRadio.IsChecked == true ? Services.PskMismatchAction.Warn
                                      : PskAskRadio.IsChecked  == true ? Services.PskMismatchAction.Ask
                                      : Services.PskMismatchAction.Overwrite,
                SignalWeatherWindowHours = weatherHours,
                SignalAntennaWindowDays = antennaDays,
                PositionHistoryHours = int.TryParse((PositionHistoryComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string, out var phh) ? phh : 24,
                AutoTimeSyncOnConnect = AutoTimeSyncCheckBox?.IsChecked == true,
                TimeSyncDriftThresholdSeconds = driftSeconds,
                EnableMessageDb = EnableMessageDbCheckBox.IsChecked == true,
                MessageDbRetentionDays = int.TryParse((MessageDbRetentionComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string, out var mdr) ? mdr : 90,
                RemoteAdminTimeoutSeconds = adminTimeout,
                VirtualNodeEnabled = VirtualNodeEnableCheckBox?.IsChecked == true,
                VirtualNodePort = vnodePort,
                AutoConnectOnStart = AutoConnectCheckBox?.IsChecked == true,
                VirtualNodeBlockAdmin = VirtualNodeBlockAdminCheckBox?.IsChecked == true,
                FancyNodeList = FancyNodeListCheckBox?.IsChecked == true,
                FancyNodeListColorful = Models.NodeInfo.FancyColorful,
                KioskModeEnabled = kioskWanted && !kioskRefused,
                KioskPasswordHash = kioskHash,
                KioskLockedFeatures = CollectKioskLockedFeatures(),
                VectorStyleOsmUrl = vectorOsmUrl,
                VectorStyleTopoUrl = vectorTopoUrl,
                VectorStyleDarkUrl = vectorDarkUrl
                // unchanged fields (MyLatitude/Longitude, LastComPort, MapSource/Mode, NodeColors,
                // NodeNotes, PinnedNodes, FavoriteNodes, NodeStationNames, LastConnectionType,
                // LastBtDevice, KioskPasswordHash, MapRenderMode, MapOverlays) carry over via `with`.
            };
            _currentSettings = settings;
            // Said when the file could not be written; the settings still apply for this session.
            bool written = SaveSettingsOrTell(settings);
            ApplyTimeDriftThreshold();
            ApplyVirtualNodeSettings();
            ApplyFunkEchoVisibility();
            Services.EnvironmentMetricInfo.DisplayRadiationInSievert = settings.RadiationInSievert;

            // Enable/disable message DB manager
            if (settings.EnableMessageDb && _messageDbManager == null)
            {
                var msgDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "messages");
                _messageDbManager = new Services.MessageDbManager(msgDir);
                if (settings.MessageDbRetentionDays > 0)
                    Task.Run(() => _messageDbManager.ApplyRetention(settings.MessageDbRetentionDays));
            }
            else if (!settings.EnableMessageDb && _messageDbManager != null)
            {
                _messageDbManager.Dispose();
                _messageDbManager = null;
            }

            // Propagate manager change to open DM window
            _dmWindow?.SetMessageDbManager(_messageDbManager);

            _protocolService.SetPskMismatchAction(settings.NodeKeyMismatchAction);
            RefreshActiveStationName();
            _showEncryptedMessages = settings.ShowEncryptedMessages;
            TileDownloaderService.OSMTileUrl = settings.OSMTileUrl;
            TileDownloaderService.OSMTopoTileUrl = settings.OSMTopoTileUrl;
            TileDownloaderService.OSMDarkTileUrl = settings.OSMDarkTileUrl;
            _protocolService.SetDebugSerial(settings.DebugSerial);
            _protocolService.SetLogSecrets(settings.DebugLogSecrets);
            _protocolService.SetDebugDevice(settings.DebugDevice);
            BluetoothConnectionService.SetDebugEnabled(settings.DebugBluetooth);
            Services.Logger.Verbose = settings.LogVerbose;
            ApplyBleNodeLogSetting(settings.DebugBleNodeLog);
            ApplyBleGentleModeSetting(settings.BleGentleMode);
            UpdateKioskLockButton();
            ApplyEnvironmentUi();

            // The tab shows what was stored: corrected numbers, the address that applies, an emptied
            // password box, and the kiosk switch as it really is.
            bool wasSuppressed = _suppressDirtyTracking;
            _suppressDirtyTracking = true;
            try
            {
                ShowStoredNumbers(shownNumbers);
                TileServerUrlTextBox.Text = GetUrlForSource(settings.MapSource);
                VectorStyleUrlTextBox.Text = settings.MapSource switch
                {
                    "osmtopo" => settings.VectorStyleTopoUrl,
                    "osmdark" => settings.VectorStyleDarkUrl,
                    _ => settings.VectorStyleOsmUrl
                };
                if (kioskPasswordTyped) KioskPasswordBox!.Clear();
                if (kioskRefused && KioskEnableCheckBox != null) KioskEnableCheckBox.IsChecked = false;
            }
            finally { _suppressDirtyTracking = wasSuppressed; }

            if (!written) return;                    // the tab stays marked as unsaved
            SetSettingsDirty(false);

            var report = new System.Text.StringBuilder(Loc("StrSettingsSaved"));
            if (corrections.Count > 0)
                report.AppendLine().AppendLine().AppendLine(Loc("StrMwSettingsCorrected")).Append(string.Join(Environment.NewLine, corrections));
            if (kioskRefused)
                report.AppendLine().AppendLine().Append(Loc("StrMwKioskNeedsPassword"));
            MessageBox.Show(report.ToString(), Loc("StrSettingsSavedTitle"), MessageBoxButton.OK,
                corrections.Count > 0 || kioskRefused ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(string.Format(Loc("StrNcSaveError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private readonly Services.BleDropMonitor _bleDropMonitor = new();

    private void OnConnectionStateChanged(object? sender, bool isConnected)
    {
        // Stop the protocol layer right here, on the caller's thread, before anything else: the transport is
        // gone, but InitializeAsync may still be in its config/NodeDB wait and would otherwise finish on the
        // dead link — "Init complete: 78 nodes", 78 node events and a heartbeat timer, all for a connection
        // that no longer exists and in parallel with the reconnect (bug report 2026-11-15).
        if (!isConnected && ReferenceEquals(sender, _connectionService))
        {
            try { _protocolService?.Disconnect(); }
            catch (Exception ex) { Services.Logger.Error($"Protocol disconnect after link loss failed: {ex.Message}"); }
        }

        // Async Update - blockiert nicht den UI Thread
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                // Only handle disconnection here - connection status is managed by Connect_Click
                if (!isConnected)
                {
                    // Stop MQTT proxy on disconnect
                    if (_mqttProxyService != null)
                        _ = _mqttProxyService.StopAsync();

                    // Stop Virtual Node on disconnect
                    StopVirtualNode();

                    // Child windows that follow the protocol service: the link is gone (MainWindow.ProtocolFollowers.cs)
                    NotifyProtocolLinkLost();

                    // Stop analysis timer on disconnect
                    _analysisTimer?.Dispose();
                    _analysisTimer = null;
                    foreach (var led in new[] { GlobalWeatherLed, GlobalAntennaLed, GlobalNeighborLed, GlobalPathLed, GlobalRadioLed, GlobalMeshHealthLed })
                        led.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, Theme.LedOff);
                    GlobalMeshHealthText.Text = "–";

                    _channelsInitialized = false;
                    _initialScrollDone = false;
                    DisplayMirrorSection.Visibility = Visibility.Collapsed;
                    OpenMirrorButton.Visibility = Visibility.Collapsed;
                    HideOwnBatteryIndicator();
                    CloseDeviceNotice();
                    _messages.Clear();
                    _allMessages.Clear();
                    _messageById.Clear();
                    _historyExhausted.Clear();
                    _historyCursors.Clear();
                    // The inline DM sidebar mirrors the (now cleared) message list — drop it too, or its
                    // entries stay behind with nothing in them. Ready → LoadMessagesFromDbAsync rebuilds
                    // it from dm.db together with the channel history.
                    _dmSidebarItems.Clear();
                    _dmByPartner.Clear();
                    _currentDmPartner = 0;
                    if (DmList.SelectedItem != null) DmList.SelectedItem = null;
                    // Keep the node list (and map pins) while an auto-reconnect is pending: the reconnect carries
                    // it over and requests config only. It is cleared when the reconnect gives up, or when the
                    // node turns out to be a different one (NodeDbCleared from the protocol service).
                    bool reconnectPending = !_intentionalDisconnect && _lastConnectionParams != null;
                    if (!reconnectPending)
                    {
                        _nodes.Clear();
                        _allNodes.Clear();
                    }
                    _channels.Clear();
                    _currentLoRaConfig = null;
                    NodeConfigButton.IsEnabled = false;
                    RemoteAdminButton.IsEnabled = false;
                    UpdateMeshHessenButtonState();
                    PacketCountText.Text = string.Format(Loc("StrPacketCount"), 0);

                    if (!_intentionalDisconnect && !_isReconnecting && _lastConnectionParams != null)
                    {
                        // Unexpected disconnect (e.g. node reboot) – try to reconnect
                        _isReconnecting = true;
                        SetStatusLamp(Theme.LedWarn);
                        StatusText.Text = Loc("StrConnectionLost");
                        ConnectButton.Content = Loc("StrDisconnect");
                        if (_lastConnectionType == Services.ConnectionType.Bluetooth)
                            NoteUnexpectedBleDrop();
                        _ = TryReconnectAsync();
                    }
                    else if (!_isReconnecting)
                    {
                        SetStatusLamp(Theme.LedOff);
                        StatusText.Text = Loc("StrDisconnected");
                        ConnectButton.Content = Loc("StrConnect");
                        ConnectButton.IsEnabled = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Error updating connection state in UI: {ex.Message}");
            }
        });
    }

    /// <summary>Windows reported the Bluetooth link gone without the client asking for it (radio path lost, node
    /// rebooted, node switched BLE off …). A few of those in a row is not something the client can repair by
    /// reconnecting — tell the user the usual causes, once per session. The hardware and firmware labels on the
    /// Info tab survive the disconnect, so they are the source here.</summary>
    private void NoteUnexpectedBleDrop()
    {
        var now = DateTime.UtcNow;
        if (!_bleDropMonitor.RecordDrop(now)) return;

        int drops = _bleDropMonitor.DropsInWindow(now);
        string hw = HardwareModelText.Text, fw = FirmwareVersionText.Text;
        bool serialKillsBle = Services.BleDropMonitor.IsSerialKillsBleFirmware(hw, fw);
        Services.Logger.Warn($"[BLE] {drops} unexpected drops within {Services.BleDropMonitor.Window.TotalMinutes:0} min " +
                                  $"(hw={hw}, fw={fw}, nRF52+FW<2.8={serialKillsBle}) — showing hint");
        var text = serialKillsBle
            ? string.Format(Loc("StrBleDropStormNrf52Old"), drops, hw, fw)
            : string.Format(Loc("StrBleDropStormGeneric"), drops);
        // The dropped link is still _connectionService here (the reconnect creates a new one later), so its
        // connect-time signal reading is the one that describes this radio path.
        if ((_connectionService as Services.BluetoothConnectionService)?.ConnectRssiDbm is int rssi)
        {
            var quality = rssi >= -70 ? Loc("StrBleRssiGood") : rssi >= -85 ? Loc("StrBleRssiFair") : Loc("StrBleRssiWeak");
            text += "\n\n" + string.Format(Loc("StrBleDropStormRssi"), rssi, quality);
            Services.Logger.Info($"[BLE] Signal at last connect: {rssi} dBm");
        }
        ShowDropStormHint(text);   // MainWindow.Ble.cs — offers the gentle Bluetooth mode when it is still off
    }

    /// <summary>Debug option "node log over Bluetooth": applies to the live BLE link and to future ones.</summary>
    private void ApplyBleNodeLogSetting(bool enabled)
    {
        BluetoothConnectionService.NodeLogDefault = enabled;
        (_connectionService as BluetoothConnectionService)?.SetNodeLogEnabled(enabled);
    }

    private static bool IsPrimaryRole(string? role) =>
        string.Equals(role, "PRIMARY", StringComparison.OrdinalIgnoreCase);

    /// <param name="keepNodeList">False after a firmware update: the node may have reset its NodeDB, so the
    /// carried-over list could be stale — download everything instead.</param>
    private async Task TryReconnectAsync(bool keepNodeList = true)
    {
        Services.Logger.Info("[RECONNECT] Starting auto-reconnect...");

        // Same node, same link: keep the node list and ask for config + channels only (want_config_id 69420).
        // The full node-list download after every reconnect was where a weak Bluetooth path dropped most often.
        Services.ReconnectCarryOver? carry = null;
        var previous = _protocolService;
        if (keepNodeList && previous != null && previous.GetMyNodeId() != 0)
        {
            var nodes = previous.GetKnownNodes().Values.ToList();
            if (nodes.Count > 0) carry = new Services.ReconnectCarryOver(previous.GetMyNodeId(), nodes);
        }

        // Wait for the device to reboot (ESP32 typically takes ~3-5 seconds). A link that keeps dropping gets
        // a longer breather, so the loop itself stops being the storm.
        int recentDrops = _lastConnectionType == Services.ConnectionType.Bluetooth
            ? _bleDropMonitor.DropsInWindow(DateTime.UtcNow) : 0;
        var initialDelay = Services.ReconnectBackoff.InitialDelay(recentDrops);
        if (initialDelay > Services.ReconnectBackoff.BaseInitialDelay)
            Services.Logger.Warn($"[RECONNECT] {recentDrops} drops in the last {Services.BleDropMonitor.Window.TotalMinutes:0} min — " +
                                      $"waiting {initialDelay.TotalSeconds:0} s before the first attempt");
        await Task.Delay(initialDelay);

        int attempt = 0;
        const int maxAttempts = Services.ReconnectBackoff.MaxAttempts;
        // Bluetooth: a verdict "pairing looks stale" is only acted on with the user's consent, asked once per loop
        // and only after it came up twice (a single one right after a node reboot is not worth a dialog).
        int staleVerdicts = 0;
        bool unpairAsked = false;

        while (!_intentionalDisconnect && attempt < maxAttempts)
        {
            attempt++;
            Services.Logger.Info($"[RECONNECT] Attempt {attempt}/{maxAttempts}...");
            Dispatcher.BeginInvoke(() =>
            {
                UpdateStatusBar(string.Format(Loc("StrReconnectingAttempt"), attempt, maxAttempts));
                SetConnectionStatus(ConnectionStatus.Connecting);
            });

            try
            {
                // Create fresh services
                _connectionService?.Dispose();
                _connectionService = _lastConnectionType switch
                {
                    Services.ConnectionType.Serial => new SerialConnectionService(),
                    Services.ConnectionType.Bluetooth => new BluetoothConnectionService(),
                    Services.ConnectionType.Tcp => new TcpConnectionService(),
                    _ => throw new InvalidOperationException()
                };

                _linkEvidence = null;   // new node objects on this connection → reload our link memory for them
                _protocolService = new MeshtasticProtocolService(_connectionService);
                _pollingService?.AttachProtocol(_protocolService);
                _protocolService.MessageReceived += OnMessageReceived;
                _protocolService.MessageDeliveryUpdated += OnMessageDeliveryUpdated;
                _protocolService.PkiMessageDecrypted += OnPkiMessageDecrypted;
                _protocolService.NodeInfoReceived += OnNodeInfoReceived;
                _protocolService.NodeDbCleared += OnNodeDbCleared;
                _protocolService.ChannelInfoReceived += OnChannelInfoReceived;
                _protocolService.LoRaConfigReceived += OnLoRaConfigReceived;
                _protocolService.DeviceInfoReceived += OnDeviceInfoReceived;
                _protocolService.PacketCountChanged += OnPacketCountChanged;
                _protocolService.TracerouteReceived += OnTracerouteReceived;
                _protocolService.ReactionReceived += OnReactionReceived;
                _protocolService.RequestEchoReceived += OnRequestEchoReceived;
        _protocolService.PacketObserved += OnPacketObserved;   // live situation map (Funk-Echo window)
        _protocolService.NodeStatusReceived  += OnNodeStatusReceived;
        _protocolService.StatusMessageConfigReceived += OnStatusMessageConfigReceived;
        _protocolService.LinkStale += OnLinkStale;
                _protocolService.DeviceTelemetryReceived += OnDeviceTelemetryReceived;
                _protocolService.MqttConfigReceived += OnMqttConfigReceived;
                WireSharedProtocolEvents();
                if (_db != null) _protocolService.SetDatabase(_db);
                if (_nodeKeyService != null) _protocolService.SetNodeKeyService(_nodeKeyService);
                _protocolService.SetPskMismatchAction(_currentSettings.NodeKeyMismatchAction);
                _protocolService.SetDebugSerial(_currentSettings.DebugSerial);
                _protocolService.SetLogSecrets(_currentSettings.DebugLogSecrets);
                _protocolService.SetDebugDevice(_currentSettings.DebugDevice);
                PrepareVirtualNode();

                // Recreate proxy with new protocol service
                _mqttProxyService?.Dispose();
                _mqttProxyService = new MqttProxyService(_protocolService);
                _mqttProxyService.StatusChanged += (s, msg) => Dispatcher.Invoke(() => UpdateStatusBar(msg));

                _connectionService.ConnectionStateChanged += OnConnectionStateChanged;

                // MeshStick: the daemon ends its process on a node reboot — bring the service back first
                if (_lastConnectionType == Services.ConnectionType.Tcp)
                    await EnsureLocalDaemonAsync(_lastConnectionParams);

                await _connectionService.ConnectAsync(_lastConnectionParams!);

                // Reconnect successful
                _isReconnecting = false;
                Services.Logger.Info("[RECONNECT] Reconnected successfully.");

                Dispatcher.BeginInvoke(() =>
                {
                    if (!(_connectionService?.IsConnected == true)) return;
                    ConnectButton.Content = Loc("StrDisconnect");
                    ConnectButton.IsEnabled = true;
                    UpdateStatusBar(Loc("StrConnectedInitSimple"));
                    SetConnectionStatus(ConnectionStatus.Initializing);
                    _dmWindow?.UpdateProtocolService(_protocolService);
                });

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _protocolService.InitializeAsync(carry);
                        NotifyBleInitComplete();   // same as in Connect_Click — both paths must release the fast interval
                        await ApplyPendingRestorePositionAsync();   // MainWindow.FirmwareUpdate.cs
                        if (_currentSettings.AutoTimeSyncOnConnect)
                            await _protocolService.SendTimeSyncAsync();
                        StartTimeSyncTimer();
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (!(_connectionService?.IsConnected == true)) return;
                            UpdateStatusBar(Loc("StrConnectedReadySimple"));
                            SetConnectionStatus(ConnectionStatus.Ready);
                            NodeConfigButton.IsEnabled = true;
                            RemoteAdminButton.IsEnabled = true;
                            StartVirtualNodeIfEnabled();
                        });
                    }
                    catch (Exception initEx)
                    {
                        Services.Logger.Error($"[RECONNECT] Init error: {initEx.Message}");
                    }
                });
                return;
            }
            catch (Exception ex)
            {
                var retryIn = Services.ReconnectBackoff.RetryDelay(attempt);
                Services.Logger.Warn($"[RECONNECT] Attempt {attempt} failed: {ex.Message}" +
                                          (attempt < maxAttempts ? $" — next try in {retryIn.TotalSeconds:0} s" : ""));
                if (ex is Services.BleStaleBondException stale && _lastConnectionParams is BluetoothConnectionParameters bt)
                {
                    staleVerdicts++;
                    if (staleVerdicts >= 2 && !unpairAsked)
                    {
                        unpairAsked = true;
                        if (await AskUnpairAsync(stale.Evidence, attempt))
                            await UnpairWithStatusAsync(bt.DeviceAddress);   // next attempt pairs afresh
                        else
                            Services.Logger.Info("[RECONNECT] User kept the pairing — continuing to retry");
                    }
                }
                if (attempt < maxAttempts)
                    await Task.Delay(retryIn);
            }
        }

        // All attempts exhausted
        _isReconnecting = false;
        Services.Logger.Error("[RECONNECT] All reconnect attempts failed.");
        // The node list was kept for the carry-over; without a link it is stale now.
        OnNodeDbCleared(this, EventArgs.Empty);
        Dispatcher.BeginInvoke(() =>
        {
            SetStatusLamp(Theme.LedOff);
            StatusText.Text = Loc("StrDisconnected");
            ConnectButton.Content = Loc("StrConnect");
            ConnectButton.IsEnabled = true;
            UpdateStatusBar(Loc("StrConnectionLostMsg"));
            SetConnectionStatus(ConnectionStatus.Disconnected);
        });
    }

    // A previously-encrypted DM was decrypted after its sender's key arrived —
    // update the already-shown message in place (bubble + persisted copy).
    private void OnPkiMessageDecrypted(object? sender, Services.PkiLateDecryptedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            e.Item.Message = e.Text;
            e.Item.IsEncrypted = false;
            // The partner of an incoming DM is the sender.
            _messageDbManager?.UpdateDmMessage(e.PacketId, e.Text);
            if (_currentSettings.DebugMessages)
                Services.Logger.Info($"[MSG DEBUG] Late-decrypted DM pkt=!{e.PacketId:x8} from !{e.FromId:x8}");
        });
    }

    /// <summary>A Store &amp; Forward replay of a message an earlier session already filed (the live
    /// duplicate within one session is dropped by the protocol service).</summary>
    private bool IsReplayAlreadyStored(MessageItem message)
    {
        if (!message.IsStoreForwardReplay || message.Id == 0 || _messageDbManager == null) return false;
        if (IsDmMessage(message))
            return _messageDbManager.ContainsDmMessage(message.FromId, message.Id);
        return uint.TryParse(message.Channel, out uint index)
            && _messageDbManager.ContainsChannelMessage((int)index, ResolveChannelName(index), message.FromId, message.Id);
    }

    private void OnMessageReceived(object? sender, MessageItem message)
    {
        // Async Update - blockiert nicht den UI Thread
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (IsReplayAlreadyStored(message))
                {
                    Services.Logger.Info($"[MSG] Store & Forward replay of !{message.FromId:x8} id {message.Id:x8} is already in the history");
                    return;
                }

                if (_currentSettings.DebugMessages)
                {
                    var msgPreview = message.Message != null && message.Message.Length > 0
                        ? message.Message.Substring(0, Math.Min(50, message.Message.Length))
                        : "";
                    Services.Logger.Info($"[MSG DEBUG] Received message: From={message.From} (ID=!{message.FromId:x8}), To=!{message.ToId:x8}, Channel={message.Channel}, Encrypted={message.IsEncrypted}, MQTT={message.IsViaMqtt}, Text={msgPreview}...");
                }

                // Check for Alert Bell - both ASCII (0x07) and Emoji (??)
                bool hasAlertBell = !string.IsNullOrEmpty(message.Message) &&
                                   (message.Message.Contains('\u0007') || message.Message.Contains(Helpers.EmojiPalette.Bell));

                if (hasAlertBell)
                {
                    message.HasAlertBell = true;

                    // Debug log (only if debug messages enabled)
                    if (_currentSettings.DebugMessages)
                    {
                        Services.Logger.Info($"[MSG DEBUG] Detected alert bell from {message.From} (ID: !{message.FromId:x8})");
                        var bytes = System.Text.Encoding.UTF8.GetBytes(message.Message);
                        var hexDump = string.Join(" ", bytes.Take(50).Select(b => $"{b:X2}"));
                        Services.Logger.Info($"[MSG DEBUG] Original raw bytes (first 50): {hexDump}");
                        Services.Logger.Info($"[MSG DEBUG] Original text length: {message.Message.Length}");
                        Services.Logger.Info($"[MSG DEBUG] Original text: '{message.Message}'");
                    }

                    // Remove both ASCII bell character and bell emoji for display
                    message.Message = message.Message.Replace("\u0007", "").Replace(Helpers.EmojiPalette.Bell, "");

                    // Trim whitespace
                    message.Message = message.Message.Trim();

                    if (_currentSettings.DebugMessages)
                    {
                        Services.Logger.Info($"[MSG DEBUG] After removing bell: '{message.Message}' (length: {message.Message.Length})");
                    }

                    if (_currentSettings.AlertBellSound)
                    {
                        PlayAlertSound();
                    }

                    // Show visual alert animation
                    ShowAlertBellAnimation();

                    // Show alert notification with "Show on Map" button
                    ShowAlertNotification(message.From, message.FromId);
                }

                // (To≠broadcast alone is wrong: overheard packets to other nodes were treated as DMs.)
                bool isDirectMessage = IsDmMessage(message);
                if (!message.IsOwnMessage && Models.Mention.MentionsNode(message.Message, _myNodeId))
                    message.MentionsMe = true;   // #93: badge + own toast title below

                // A muted conversation raises no toast, no sound and no DM popup; its unread counter still
                // counts. An alert (bell) comes through whatever the mute says.
                bool muted = !hasAlertBell && IsMessageMuted(message, isDirectMessage);

                // Windows toast for new incoming messages (toggleable in settings), only while the
                // app is not in the foreground — so it doesn't pop while the user is already reading.
                if (_currentSettings.MessageToasts && !muted && !message.IsOwnMessage && !IsActive
                    && !message.IsEncrypted
                    && !string.IsNullOrWhiteSpace(message.Message)
                    // History replay (reconnect backlog, store-and-forward) must not fire
                    // per-message toasts — only genuinely fresh messages notify.
                    && message.SortTime > DateTime.Now.AddMinutes(-3))
                {
                    var toastTitle = message.MentionsMe
                        ? string.Format(Loc("StrMentionedYou"), message.From)
                        : isDirectMessage
                        ? message.From
                        : (string.IsNullOrEmpty(message.ChannelName) ? message.From : $"{message.From} · {message.ChannelName}");
                    Services.ToastService.ShowMessage(toastTitle, message.Message);
                }

                if (isDirectMessage)
                {
                    // Inline (WhatsApp-style) mode: show the DM in the main overview instead of a window.
                    if (DmInline)
                    {
                        uint partner = message.FromId;
                        // Hide only drops the sidebar row. A packet whose radio rx_time is after the
                        // hide shows the row again. A reconnect replay with no usable rx_time (or an
                        // older one) must not: storing it with "now" would look new on the next load
                        // and would also refill a chat the user deleted.
                        // A node without a valid clock stamps nothing. Such a packet cannot be proven older
                        // than the hide, so unless the history already holds it (a true replay) it counts
                        // as heard now: dropping it would lose a new message for good.
                        if (message.RxUnix <= 0
                            && !(_messageDbManager?.ContainsDmMessage(message.FromId, message.Id) ?? false))
                            message.RxUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        bool show = ShouldShowDmSidebar(partner, message.RxUnix);
                        if (!show)
                            return;
                        DmSidebarItem? dmItem = GetOrCreateDmItem(partner, message.From, message.SenderColorHex);
                        // Footer shows the partner, not the name of channel index 0 ("LongFast"): a DM rides on
                        // index 0 whether it was PKI- or channel-encrypted — the lock glyph (IsPki) tells which.
                        message.ChannelName = dmItem?.Name ?? message.From;
                        if (dmItem != null)
                        {
                            dmItem.LastActivity = DateTime.Now;
                            SortDmSidebar();
                        }
                        _allMessages.Add(message);
                        NoteUnhiddenMessage(partner, message);
                        if (message.Id != 0) _messageById[message.Id] = message;
                        // Persist like the DM window does (dm.db, keyed by partner) — inline DMs were never
                        // stored, so every reconnect/restart showed an empty conversation. A not-yet-
                        // decryptable PKI DM keeps its ciphertext; the late-decrypt handler updates the row.
                        if (_messageDbManager != null)
                        {
                            var pid = partner;
                            var persisted = message;
                            Task.Run(() => _messageDbManager.InsertDmMessage(pid, persisted));
                        }
                        if (dmItem != null && _currentDmPartner == partner)
                        {
                            MessageItem.InsertByTime(_messages, message);
                            MessageListView.ScrollIntoView(message);
                            dmItem.Unread = 0;
                        }
                        else if (dmItem != null)
                        {
                            dmItem.Unread++;
                        }
                        return;
                    }

                    if (_currentSettings.DebugMessages)
                    {
                        Services.Logger.Info($"[MSG DEBUG] Message is DM, routing to DM window");
                    }

                    // Leite an DM-Fenster weiter (Auto-Popup / Badge steuert DirectMessagesWindow)
                    EnsureDmWindow().AddOrUpdateMessage(message);
                    return; // Nicht in Hauptnachrichten anzeigen
                }

                // Filter verschlüsselte Nachrichten wenn Checkbox deaktiviert
                if (message.IsEncrypted && !_showEncryptedMessages)
                {
                    if (_currentSettings.DebugMessages)
                    {
                        Services.Logger.Info($"[MSG DEBUG] Message filtered: Encrypted and ShowEncrypted=false");
                    }
                    return; // Nicht anzeigen
                }

                // Setze ChannelName + ChannelIndex basierend auf Channel Index (einheitlich
                // aufgelöst wie beim Backlog, damit die Anzeige konsistent ist).
                if (uint.TryParse(message.Channel, out uint channelIndex))
                {
                    message.ChannelIndex = channelIndex;
                    message.ChannelName = ResolveChannelName(channelIndex);
                }
                else
                {
                    message.ChannelName = message.Channel;
                }

                // Mark own messages for right-aligned bubble
                if (_myNodeId != 0 && message.FromId == _myNodeId)
                    message.IsOwnMessage = true;

                // Load sender color and note from settings
                var senderNode = _allNodes.FirstOrDefault(n => n.NodeId == message.FromId);
                if (senderNode != null)
                {
                    message.SenderShortName = senderNode.ShortName;
                    message.SenderColorHex = senderNode.ColorHex;
                    message.SenderNote = senderNode.Note;
                }

                // Populate reply preview from original message
                if (message.ReplyId != 0 && _messageById.TryGetValue(message.ReplyId, out var origMsg))
                {
                    message.ReplyFromName = origMsg.From;
                    message.ReplyPreview = origMsg.Message?.Length > 60 ? origMsg.Message[..60] + "…" : origMsg.Message ?? string.Empty;
                }

                // Speichere in ungefilterte Liste und ID-Lookup
                _allMessages.Add(message);
                if (message.Id != 0)
                    _messageById[message.Id] = message;

                // Persistiere in Nachrichten-DB
                if (_messageDbManager != null && uint.TryParse(message.Channel, out uint dbChanIdx))
                    Task.Run(() => _messageDbManager.InsertChannelMessage((int)dbChanIdx, message.ChannelName, message));

                // Log die Kanal-Nachricht
                if (uint.TryParse(message.Channel, out uint logChannelIndex))
                {
                    Services.MessageLogger.LogChannelMessage((int)logChannelIndex, message.ChannelName, message.From, message.Message, message.IsViaMqtt, message.SenderNote);
                }

                // Prüfe ob Nachricht den aktuellen Filter passiert
                bool passesFilter = true;
                if (_messageChannelFilter != null && _messageChannelFilter.Index != 999)
                {
                    if (uint.TryParse(message.Channel, out uint msgChannelIndex))
                    {
                        passesFilter = (msgChannelIndex == _messageChannelFilter.Index);
                        if (_currentSettings.DebugMessages && !passesFilter)
                        {
                            Services.Logger.Info($"[MSG DEBUG] Message filtered by channel: msgChannel={msgChannelIndex}, filterChannel={_messageChannelFilter.Index}");
                        }
                    }
                }

                // While an inline DM conversation is open, the visible list shows that DM —
                // a channel message must not render into it (the stale channel filter still
                // matched, so e.g. a public-channel post by the DM partner appeared inside
                // the DM until the next view rebuild). It stays in _allMessages/DB and shows
                // up when the channel view is reopened; meanwhile the sidebar badge counts it.
                if (DmInline && _currentDmPartner != 0)
                    passesFilter = false;

                if (_currentSettings.DebugMessages)
                {
                    Services.Logger.Info($"[MSG DEBUG] Message passes filter: {passesFilter}, adding to display");
                }

                // Füge zu sichtbarer Liste hinzu wenn Filter passt
                if (passesFilter)
                {
                    MessageItem.InsertByTime(_messages, message);
                    MessageListView.ScrollIntoView(message);
                }
                else if (!message.IsOwnMessage && uint.TryParse(message.Channel, out uint unreadCh))
                {
                    // Message for a channel that isn't currently open → bump its sidebar unread badge.
                    var chan = _channels.FirstOrDefault(c => c.Index == unreadCh);
                    if (chan != null) chan.Unread++;
                }
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Error adding message to UI: {ex.Message}");
            }
        });
    }

    private void OnNodeInfoReceived(object? sender, Models.NodeInfo node)
    {
        // Async Update - blockiert nicht den UI Thread
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                // Calculate distance if coordinates are available
                if (node.Latitude.HasValue && node.Longitude.HasValue)
                {
                    var distance = CalculateDistance(
                        OwnLat,
                        OwnLon,
                        node.Latitude.Value,
                        node.Longitude.Value
                    );
                    node.Distance = FormatDistance(distance);
                }

                // Load color and note from settings
                if (_currentSettings.NodeColors.TryGetValue(node.NodeId, out var color))
                {
                    node.ColorHex = color;
                }
                if (_currentSettings.NodeNotes.TryGetValue(node.NodeId, out var note))
                {
                    node.Note = note;
                }

                // Retroactively resolve any "Unknown"/placeholder chat messages from
                // this node now that we know its name.
                UpdateMessagesForNode(node);

                // Our own node moved, or just became known, while "here" follows it (#107). Deferred:
                // the node is filed into the list further down.
                if (node.NodeId == MyNodeIdOrLive)
                    NoteTcpNodeName(node.Name);   // label the address in the host list with the node behind it
                if (_currentSettings.OwnPositionSource == "node" && node.NodeId == MyNodeIdOrLive)
                    Dispatcher.BeginInvoke(() => RefreshOwnPositionDependents(),
                        System.Windows.Threading.DispatcherPriority.Background);

                // Apply pinned and favorite state (local settings take precedence; proto value also accepted)
                node.IsPinned    = _currentSettings.PinnedNodes.ContainsKey(node.NodeId);
                node.IsFavorite  = _currentSettings.FavoriteNodes.ContainsKey(node.NodeId) || node.IsFavorite;
                // Sync device-reported favorites into local settings cache
                if (node.IsFavorite)
                    _currentSettings.FavoriteNodes[node.NodeId] = true;

                // Log location if enabled
                if (_currentSettings.EnableLocationLogging)
                {
                    LocationLogger.Log(node);
                }

                // Merge what OUR database remembers about the link (direct/RF/MQTT contacts, "hears us"):
                // the device NodeDB only knows the last packet, and its rows rotate out.
                ApplyLinkEvidence(node);

                // Header: battery of the node we are connected to
                if (node.NodeId != 0 && node.NodeId == MyNodeIdOrLive)
                    UpdateOwnBatteryIndicator(node);

                // Update in _allNodes
                var existingInAll = _allNodes.FirstOrDefault(n => n.Id == node.Id);
                if (existingInAll != null)
                {
                    _allNodes.Remove(existingInAll);
                }
                _allNodes.Add(node);

                // Apply sorting and filtering
                ApplyNodeSortAndFilter();

                // Update map pin
                UpdateNodePin(node);

                // Environment overlay reflects new telemetry/positions (debounced)
                ScheduleEnvRefresh();
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Error updating node in UI: {ex.Message}");
            }
        });
    }

    /// <summary>Port-36 status broadcast: the service already updated its node object —
    /// persist the status locally (it only arrives live, every ~12 h) and refresh the list.</summary>
    private void OnNodeStatusReceived(object? sender, (uint NodeId, string Status) e)
    {
        Task.Run(() =>
        {
            try { _db?.UpsertNodeStatus(e.NodeId, e.Status); }
            catch (Exception ex) { Services.Logger.Error($"[NodeStatus] DB upsert failed: {ex.Message}"); }
        });
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var node = _allNodes.FirstOrDefault(n => n.NodeId == e.NodeId);
                if (node == null) return;
                node.Status = e.Status;   // list may hold a different instance than the service
                ApplyNodeSortAndFilter();
            }
            catch (Exception ex) { Services.Logger.Error($"Error updating node status in UI: {ex.Message}"); }
        });
    }

    /// <summary>Internal node DB was cleared (user-triggered) — drop the UI node list and map pins.</summary>
    private void OnNodeDbCleared(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                _nodes.Clear();
                _allNodes.Clear();
                _linkEvidence = null;   // reload our link memory for the fresh node objects
                ApplyNodeSortAndFilterCore();
                ClearAllNodePinsFromMap();
                Services.Logger.Info("[Nodes] Internal node DB cleared — UI list and map pins reset");
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Error clearing node UI: {ex.Message}");
            }
        });
    }

    private void OnChannelInfoReceived(object? sender, ChannelInfo channel)
    {
        // Async Update - blockiert nicht den UI Thread
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var existing = _channels.FirstOrDefault(c => c.Index == channel.Index);
                if (existing != null)
                    _channels.Remove(existing);

                // Disabled-Kanäle nicht in die Liste aufnehmen
                if (channel.Role.Equals("DISABLED", StringComparison.OrdinalIgnoreCase))
                    return;

                // Sortiert einfügen nach Channel-Index
                int insertAt = 0;
                for (int i = 0; i < _channels.Count; i++)
                {
                    if (_channels[i].Index < channel.Index)
                        insertAt = i + 1;
                    else
                        break;
                }
                _channels.Insert(insertAt, channel);

                // A newly-arrived channel lets messages shown as "Kanal N" resolve to the real name.
                RefreshChannelNames();

                // Once channels are present, open the primary channel in the sidebar by default.
                if (_channels.Count > 0 && !_channelsInitialized)
                {
                    _channelsInitialized = true;
                    // Role arrives as "Primary" (enum ToString), the old literal "PRIMARY" never matched and the
                    // first channel to arrive was selected instead — not necessarily the primary one.
                    var primaryChannel = _channels.FirstOrDefault(c => IsPrimaryRole(c.Role));
                    if (ConversationList.SelectedItem == null)
                        ConversationList.SelectedItem = primaryChannel ?? _channels.FirstOrDefault();
                }

                // Update Message Filter ComboBox
                UpdateMessageFilterComboBox();

                UpdateStatusBar(string.Format(Loc("StrChannelReceived"), channel.Index, channel.Name));
                UpdateMeshHessenButtonState();
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Error updating channel in UI: {ex.Message}");
            }
        });
    }

    private void OnDeviceInfoReceived(object? sender, Models.DeviceInfo deviceInfo)
    {
        // Async Update - blockiert nicht den UI Thread
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                Services.Logger.Info($"OnDeviceInfoReceived: NodeId={deviceInfo.NodeIdHex}");

                // Speichere eigene Node-ID für DM-Fenster
                _myNodeId = deviceInfo.NodeId;
                // @mentions (#93): the bubble renderer shows "@Name" for "@!id" and highlights our own node
                Converters.MessageDocumentConverter.MyNodeId = _myNodeId;
                Converters.MessageDocumentConverter.ResolveNodeName ??= id =>
                    _allNodes.FirstOrDefault(n => n.NodeId == id) is { } mentioned
                    && !Models.NodeInfo.IsPlaceholderName(mentioned.Name, id) ? mentioned.Name : null;
                OwnNodeIdText.Text = $"!{_myNodeId:x8}";
                StationNameEditButton.Visibility = Visibility.Visible;

                // Re-evaluate IsOwnMessage for messages already loaded from DB
                // (DB load can race ahead of DeviceInfo, leaving IsOwnMessage=false for own messages)
                // IsOwnMessage raises PropertyChanged so the bubble switches side immediately.
                foreach (var m in _allMessages.Where(m => !m.IsOwnMessage && m.FromId == _myNodeId))
                    m.IsOwnMessage = true;

                // Set hardware model and firmware version
                HardwareModelText.Text = deviceInfo.HardwareModel;
                FirmwareVersionText.Text = deviceInfo.FirmwareVersion;
                Services.Logger.Info($"  Hardware: {deviceInfo.HardwareModel}");
                Services.Logger.Info($"  Firmware: {deviceInfo.FirmwareVersion}");

                // Ensure our own node is present in the list so it can be pinned/favorited.
                // Some firmwares omit self from the NodeDB; create a minimal entry that
                // the real NodeInfo (if it arrives) will replace via Id-based dedup.
                if (!_allNodes.Any(n => n.NodeId == deviceInfo.NodeId))
                {
                    OnNodeInfoReceived(this, new Models.NodeInfo
                    {
                        NodeId        = deviceInfo.NodeId,
                        Id            = deviceInfo.NodeIdHex,
                        ShortName     = deviceInfo.ShortName,
                        LongName      = deviceInfo.LongName,
                        Name          = string.IsNullOrEmpty(deviceInfo.LongName)
                                            ? (string.IsNullOrEmpty(deviceInfo.ShortName) ? deviceInfo.NodeIdHex : deviceInfo.ShortName)
                                            : deviceInfo.LongName,
                        HardwareModel = deviceInfo.HardwareModel,
                        LastSeen      = Loc("StrMe"),
                        LastSeenDateTime = DateTime.Now,
                        HopsToReach   = 0,
                    });
                }

                // Suche die eigene NodeInfo in der Node-Liste
                var myNode = _nodes.FirstOrDefault(n => n.NodeId == deviceInfo.NodeId);
                if (myNode != null)
                {
                    NodeInfoLongNameText.Text = myNode.Name;
                    NodeInfoShortNameText.Text = myNode.ShortName ?? "";
                    Services.Logger.Debug($"  Set device name: {myNode.Name}");
                    RefreshActiveStationName();
                }
                else
                {
                    // Normal right after connecting: the node list fills a moment later and the delayed
                    // look-up below sets the name. Not a warning.
                    Services.Logger.Debug($"  Own node not found in node list yet (have {_nodes.Count} nodes)");
                    // Warte kurz und probiere nochmal (Node könnte noch nicht da sein)
                    Task.Delay(500).ContinueWith(_ =>
                    {
                        Dispatcher.BeginInvoke(() =>
                        {
                            var node = _nodes.FirstOrDefault(n => n.NodeId == deviceInfo.NodeId);
                            if (node != null)
                            {
                                NodeInfoLongNameText.Text = node.Name;
                                NodeInfoShortNameText.Text = node.ShortName ?? "";
                                Services.Logger.Debug($"  Set device name (delayed): {node.Name}");
                            }
                            RefreshActiveStationName();
                        });
                    });
                }

                // OwnNodeIdText is already set above; no need to overwrite the main status bar

                // Display-mirror tool (FW 2.8): only for devices that report a panel.
                // DeviceInfoReceived re-fires when the metadata response arrives.
                var mirrorVisibility = _protocolService.GetDisplayInfo() != null
                    ? Visibility.Visible : Visibility.Collapsed;
                DisplayMirrorSection.Visibility = mirrorVisibility;
                OpenMirrorButton.Visibility = mirrorVisibility;   // header button next to the dashboard

                // Battery of our own node from its NodeDB row (live telemetry keeps it current)
                if (_allNodes.FirstOrDefault(n => n.NodeId == deviceInfo.NodeId) is { } ownNode)
                    UpdateOwnBatteryIndicator(ownNode);
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"ERROR updating DeviceInfo in UI: {ex.Message}");
            }
        });
    }

    private DisplayMirrorWindow? _mirrorWindow;

    private void DisplayMirrorBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_connectionService.IsConnected)
        {
            UpdateStatusBar(Loc("StrNodeStatusNotConnected"));
            return;
        }
        // One mirror at a time: the device keeps a single subscription per connection, and a second window
        // closing would disarm the stream under the first.
        if (_mirrorWindow != null)
        {
            if (_mirrorWindow.WindowState == WindowState.Minimized) _mirrorWindow.WindowState = WindowState.Normal;
            _mirrorWindow.Activate();
            return;
        }
        _mirrorWindow = new DisplayMirrorWindow(_protocolService) { Owner = this };
        _mirrorWindow.Closed += (_, _) => _mirrorWindow = null;
        _mirrorWindow.Show();
    }

    private void OnLoRaConfigReceived(object? sender, LoRaConfig loraConfig)
    {
        // Async Update - blockiert nicht den UI Thread
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                _currentLoRaConfig = loraConfig;
                Services.Logger.Debug($"OnLoRaConfigReceived: Region={loraConfig.Region}, Preset={loraConfig.ModemPreset}");

                // The path LED measures link SNRs against the decoding limit of this mesh's modem
                // settings, the radio LED the transmit airtime against the region's duty cycle.
                if (_db != null)
                {
                    _db.SnrLimitDb       = Services.LoRaAirtime.SnrLimitDb(loraConfig);
                    _db.DutyCyclePercent = Services.LoRaAirtime.DutyCyclePercent(loraConfig);
                    // Other radio settings than last time on this node: its recordings from before
                    // describe another radio environment, the LED analyses start anew.
                    _db.NoteRadioSettings(Services.LoRaAirtime.RadioSettingsSignature(loraConfig));
                }
                // Every SNR colour in the client rates the reserve above the same limit.
                ApplySnrLimit(Services.LoRaAirtime.SnrLimitDb(loraConfig));
                Services.LoRaAirtime.ConnectedFrequencyMhz = Services.LoRaAirtime.CenterFrequencyMhz(loraConfig);

                // Display in Settings right column (read-only)
                var regionName = loraConfig.Region.ToString();
                var presetName = loraConfig.ModemPreset.ToString();
                NodeInfoRegionText.Text = regionName;
                NodeInfoPresetText.Text = presetName;
                UpdateStatusBar(string.Format(Loc("StrLoraConfigStatus"), regionName, presetName));
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"ERROR updating LoRa config in UI: {ex.Message}");
            }
        });
    }

    private void OnMqttConfigReceived(object? sender, MQTTConfig mqttConfig)
    {
        if (_mqttProxyService == null) return;
        if (!mqttConfig.Enabled || !mqttConfig.ProxyToClientEnabled) return;

        Services.Logger.Debug($"OnMqttConfigReceived: proxy={mqttConfig.ProxyToClientEnabled}, broker={mqttConfig.Address}");
        _ = _mqttProxyService.StartAsync(mqttConfig, _myNodeId);
    }

    // -- Virtual Node ----------------------------------------------------------

    // Phase 1: called right after new MeshtasticProtocolService is created so that
    // RawFrameReceived is wired before InitializeAsync runs – this way the VN cache
    // fills naturally during init and needs no separate populate step.
    private void PrepareVirtualNode()
    {
        if (!_currentSettings.VirtualNodeEnabled) return;

        // Tear down any previous instance
        if (_virtualNodeService != null)
        {
            _virtualNodeService.Stop();
            _virtualNodeService.Dispose();
            _virtualNodeService = null;
        }
        // Unsubscribe in case it was left wired to the old protocol service
        // (safe no-op if already unsubscribed)
        try { _protocolService.RawFrameReceived -= OnVnRawFrame; } catch { }
        try { _protocolService.LocalPacketSent  -= OnVnLocalPacket; } catch { }

        _virtualNodeService = new Services.VirtualNodeService(
            _connectionService!,
            () => _protocolService?.GetVirtualNodeSnapshot())
        {
            Port = _currentSettings.VirtualNodePort,
            // Kiosk lock enforces admin blocking regardless of the VNode setting
            BlockAdminCommands = _currentSettings.VirtualNodeBlockAdmin || _kioskLocked
        };
        _virtualNodeService.ClientCountChanged += (_, _) => Dispatcher.BeginInvoke(RefreshVirtualNodeStatus);
        _virtualNodeService.LogMessage += (_, msg) => Services.Logger.Info($"[VN] {msg}");
        _virtualNodeService.ClientPacketReceived += OnVnClientPacket;
        _protocolService.RawFrameReceived += OnVnRawFrame;
        _protocolService.LocalPacketSent  += OnVnLocalPacket;   // #100: replay PC-sent messages to the phones
    }

    // Phase 2: called after Ready – starts the TCP listener
    private void StartVirtualNodeIfEnabled()
    {
        if (!_currentSettings.VirtualNodeEnabled) return;
        if (_connectionService?.IsConnected != true) return;
        if (_virtualNodeService?.IsRunning == true) return;

        // If PrepareVirtualNode was never called (e.g. VN was enabled after connect)
        // create the service now – cache will be partially filled but that is acceptable
        if (_virtualNodeService == null)
            PrepareVirtualNode();

        _ = Task.Run(async () =>
        {
            try
            {
                await _virtualNodeService!.StartAsync();
                Dispatcher.BeginInvoke(() =>
                {
                    RefreshVirtualNodeStatus();
                    // If the device config snapshot isn't captured yet, a connecting
                    // app would receive an empty node list. Say so plainly and point
                    // at the remedy (reconnect once the device has initialised).
                    var snap = _protocolService?.GetVirtualNodeSnapshot();
                    if (snap is not { IsReady: true })
                        UpdateStatusBar(Loc("StrVnSnapshotMissing"));
                });
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Virtual Node start failed: {ex.Message}");
                Dispatcher.BeginInvoke(RefreshVirtualNodeStatus);
            }
        });
    }

    private void StopVirtualNode()
    {
        if (_protocolService != null)
        {
            _protocolService.RawFrameReceived -= OnVnRawFrame;
            _protocolService.LocalPacketSent  -= OnVnLocalPacket;
        }
        if (_virtualNodeService != null)
            _virtualNodeService.ClientPacketReceived -= OnVnClientPacket;
        _virtualNodeService?.Stop();
        _virtualNodeService?.Dispose();
        _virtualNodeService = null;
        Dispatcher.BeginInvoke(RefreshVirtualNodeStatus);
    }

    private void OnVnRawFrame(object? sender, byte[] frame)
        => _virtualNodeService?.OnRawFrameFromPhysical(frame);

    private void OnVnLocalPacket(object? sender, Meshtastic.Protobufs.MeshPacket packet)
        => _virtualNodeService?.OnLocalPacketSent(packet);

    private void OnVnClientPacket(object? sender, byte[] fromRadioBytes)
        => _protocolService?.ProcessExternalPacket(fromRadioBytes);

    private void ApplyVirtualNodeSettings()
    {
        // While the kiosk lock is on, admin commands of Virtual Node clients stay blocked whatever the
        // plain setting says: a settings save or a Virtual Node control must not lift the block.
        if (_virtualNodeService != null)
            _virtualNodeService.BlockAdminCommands = EffectiveVirtualNodeBlockAdmin;

        if (_currentSettings.VirtualNodeEnabled && _connectionService?.IsConnected == true)
        {
            // Restart if port changed or not running yet
            bool portChanged = _virtualNodeService?.Port != _currentSettings.VirtualNodePort;
            if (!(_virtualNodeService?.IsRunning == true) || portChanged)
            {
                StopVirtualNode();
                StartVirtualNodeIfEnabled();
            }
        }
        else if (!_currentSettings.VirtualNodeEnabled)
        {
            StopVirtualNode();
        }
        RefreshVirtualNodeStatus();
    }

    private void VirtualNodeSettings_Changed(object sender, RoutedEventArgs e)
    {
        // Immediate apply without full settings save (save happens via SaveSettings_Click).
        // Not while LoadSettings populates the controls: the Checked event fired before the port box had
        // its value and wrote the fallback port into the INI on every start (#95).
        if (_suppressDirtyTracking) return;
        var enabled = VirtualNodeEnableCheckBox?.IsChecked == true;
        var blockAdmin = VirtualNodeBlockAdminCheckBox?.IsChecked == true;
        int port = int.TryParse(VirtualNodePortBox?.Text, out var p) ? Math.Clamp(p, 1, 65535) : _currentSettings.VirtualNodePort;

        _currentSettings = _currentSettings with
        {
            VirtualNodeEnabled = enabled,
            VirtualNodePort = port,
            VirtualNodeBlockAdmin = blockAdmin
        };
        SettingsService.Save(_currentSettings);
        ApplyVirtualNodeSettings();
    }

    private void RefreshVirtualNodeStatus()
    {
        if (VirtualNodeStatusText == null) return;
        var running = _virtualNodeService?.IsRunning == true;
        VirtualNodeStatusText.Text = running ? Loc("StrVirtualNodeRunning") : Loc("StrVirtualNodeStopped");
        VirtualNodeStatusText.SetResourceReference(TextBlock.ForegroundProperty, running ? Theme.Ok : Theme.TextMuted);

        var clients = _virtualNodeService?.GetConnectedClients() ?? [];
        VirtualNodeClientCountText.Text = clients.Count.ToString();
        VirtualNodeClientListText.Text = clients.Count > 0
            ? string.Join("\n", clients.Select(c => $"{c.Id}  {c.Ip}"))
            : Loc("StrVirtualNodeNoClients");
    }

    // -------------------------------------------------------------------------

    private void OnPacketCountChanged(object? sender, int count)
    {
        // Async Update - blockiert nicht den UI Thread
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                PacketCountText.Text = string.Format(Loc("StrPacketCount"), count);
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"ERROR updating packet count in UI: {ex.Message}");
            }
        });
    }

    // -- Neighbour lines ----------------------------------------------------------

    private void DrawNeighborLines()
    {
        PushNeighborLinesToVectorMap();
        if (_neighborLinesLayer == null) return;

        _neighborLineFeatures.Clear();

        if (_showNeighborLines && _myNodeId != 0)
        {
            var myNode = _allNodes.FirstOrDefault(n => n.NodeId == _myNodeId);
            double myLat = myNode?.Latitude  ?? OwnLat;
            double myLon = myNode?.Longitude ?? OwnLon;

            if (myLat != 0 || myLon != 0)
            {
                var myPos  = SphericalMercator.FromLonLat(myLon, myLat);
                var cutoff = _neighborPermanent ? DateTime.MinValue : DateTime.Now - Models.NodeInfo.RfMemory;

                // Collect segments first so we can draw outlines before colors
                var segments = new List<(NetTopologySuite.Geometries.LineString line, Mapsui.Styles.Color color)>();

                foreach (var node in _allNodes)
                {
                    if (node.NodeId == _myNodeId) continue;
                    var (heardAt, heardSnr) = NeighborLineEvidence(node);
                    if (!heardAt.HasValue || heardAt < cutoff) continue;
                    if (!node.Latitude.HasValue || !node.Longitude.HasValue) continue;

                    Mapsui.Styles.Color color;
                    if (_neighborColorByAge)
                    {
                        color = NeighborColorByAge(heardAt);
                    }
                    else
                    {
                        if (!heardSnr.HasValue) continue;
                        color = NeighborColorBySnr(heardSnr);
                    }

                    var nPos = SphericalMercator.FromLonLat(node.Longitude.Value, node.Latitude.Value);
                    var line = new NetTopologySuite.Geometries.LineString(new[]
                    {
                        new NetTopologySuite.Geometries.Coordinate(myPos.x, myPos.y),
                        new NetTopologySuite.Geometries.Coordinate(nPos.x,  nPos.y)
                    });
                    segments.Add((line, color));
                }

                // All RF links we know between OTHER stations (neighbour-info replies/broadcasts, traceroute
                // legs): the backbone around us, same SNR colours as our own links.
                if (_neighborAllLinks)
                {
                    foreach (var (lat0, lon0, lat1, lon1, color) in MeshRfLinkSegments(cutoff))
                    {
                        var p0 = SphericalMercator.FromLonLat(lon0, lat0);
                        var p1 = SphericalMercator.FromLonLat(lon1, lat1);
                        segments.Add((new NetTopologySuite.Geometries.LineString(new[]
                        {
                            new NetTopologySuite.Geometries.Coordinate(p0.x, p0.y),
                            new NetTopologySuite.Geometries.Coordinate(p1.x, p1.y)
                        }), color));
                    }
                }

                // Pass 1: dark outlines (behind color lines)
                var outline = Theme.Map(DataColors.MapLineCasing);
                foreach (var (line, _) in segments)
                {
                    var gf = new GeometryFeature { Geometry = line };
                    gf.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(outline, 4.5) });
                    _neighborLineFeatures.Add(gf);
                }

                // Pass 2: colored lines on top
                foreach (var (line, color) in segments)
                {
                    var gf = new GeometryFeature { Geometry = line };
                    gf.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(color, 2.5) });
                    _neighborLineFeatures.Add(gf);
                }
            }
        }

        _neighborLinesLayer.DataHasChanged();
        MapControl?.Refresh();
    }

    private static Mapsui.Styles.Color LerpColor(Mapsui.Styles.Color a, Mapsui.Styles.Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Mapsui.Styles.Color(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t),
            (int)(a.A + (b.A - a.A) * t));
    }

    // SNR gradient: -20 dB ? red  –  0 dB ? yellow  –  +10 dB ? green
    private static Mapsui.Styles.Color NeighborColorBySnr(float? snr)
    {
        if (!snr.HasValue) return Theme.Map(DataColors.NeighborSnrNone);
        float t = Math.Clamp((snr.Value + 20f) / 30f, 0f, 1f);
        var red    = Theme.Map(DataColors.NeighborSnrBad);
        var yellow = Theme.Map(DataColors.NeighborSnrMiddle);
        var green  = Theme.Map(DataColors.NeighborSnrGood);
        return t < 0.5f
            ? LerpColor(red, yellow, t * 2f)
            : LerpColor(yellow, green, (t - 0.5f) * 2f);
    }

    // Age gradient: 0 min ? cyan  –  24 h ? gray
    private static Mapsui.Styles.Color NeighborColorByAge(DateTime? seenAt)
    {
        if (!seenAt.HasValue) return Theme.Map(DataColors.NeighborAgeNone);
        float t = Math.Clamp((float)(DateTime.Now - seenAt.Value).TotalMinutes / (24f * 60f), 0f, 1f);
        var fresh = Theme.Map(DataColors.NeighborAgeFresh);  // cyan
        var old   = Theme.Map(DataColors.NeighborAgeOld);    // deep purple (distinct from hop-gray)
        return LerpColor(fresh, old, t);
    }

    /// <summary>RF links between two located nodes other than ours, from the local link table (neighbour-info
    /// reports and traceroute legs): both ends as lat/lon plus the SNR colour. One segment per pair; the table
    /// holds the newest observation first, so the first row wins.</summary>
    private List<(double Lat0, double Lon0, double Lat1, double Lon1, Mapsui.Styles.Color Color)> MeshRfLinkSegments(DateTime cutoff)
    {
        var result = new List<(double, double, double, double, Mapsui.Styles.Color)>();
        if (_db == null) return result;
        int days = cutoff == DateTime.MinValue ? 30 : 1;
        List<(uint Observer, uint Neighbor, float Snr)> rows;
        try { rows = _db.GetRfLinkSnrRows(days); }
        catch (Exception ex) { Services.Logger.Error($"[Map] rf_links query failed: {ex.Message}"); return result; }

        var byId = new Dictionary<uint, NodeInfo>();
        foreach (var n in _allNodes)
            if (n.Latitude.HasValue && n.Longitude.HasValue) byId[n.NodeId] = n;

        var seen = new HashSet<(uint, uint)>();
        foreach (var (observer, neighbor, snr) in rows)
        {
            if (observer == _myNodeId || neighbor == _myNodeId || observer == neighbor) continue;
            var key = observer < neighbor ? (observer, neighbor) : (neighbor, observer);
            if (!seen.Add(key)) continue;
            if (!byId.TryGetValue(observer, out var a) || !byId.TryGetValue(neighbor, out var b)) continue;
            result.Add((a.Latitude!.Value, a.Longitude!.Value, b.Latitude!.Value, b.Longitude!.Value, NeighborColorBySnr(snr)));
        }
        return result;
    }

    private void NeighborAllLinks_Changed(object sender, RoutedEventArgs e)
    {
        _neighborAllLinks = NeighborAllLinksCheckBox.IsChecked == true;
        DrawNeighborLines();
    }

    private void NeighborLines_Changed(object sender, RoutedEventArgs e)
    {
        _showNeighborLines = NeighborLinesCheckBox.IsChecked == true;
        NeighborLinesOptions.Visibility = _showNeighborLines ? Visibility.Visible : Visibility.Collapsed;
        DrawNeighborLines();
        UpdateMapLegend();      // the legend explains their colours
    }

    private void NeighborPermanent_Changed(object sender, RoutedEventArgs e)
    {
        if (NeighborPermanentCheckBox == null) return;
        _neighborPermanent = NeighborPermanentCheckBox.IsChecked == true;
        DrawNeighborLines();
    }

    private void NeighborColorMode_Changed(object sender, RoutedEventArgs e)
    {
        if (NeighborColorAgeRadio == null || MapLegendBorder == null)
            return;
        _neighborColorByAge = NeighborColorAgeRadio.IsChecked == true;
        DrawNeighborLines();
        UpdateMapLegend();
    }

    // -- Node-list advanced filters --------------------------------------------

    // -- Fancy Node List ---------------------------------------------------

    private void TileViewGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        int cols = Math.Max(1, (int)(e.NewSize.Width / 295));
        if (cols != _tileColumnCount)
        {
            _tileColumnCount = cols;
            if (IsTileViewActive) ApplyNodeSortAndFilterCore();
        }
    }

    private void ApplyFancyNodeListSetting(bool fancy)
    {
        if (TileViewGrid == null || NodesListView == null) return;
        TileViewGrid.Visibility  = fancy ? Visibility.Visible : Visibility.Collapsed;
        NodesListView.Visibility = fancy ? Visibility.Collapsed : Visibility.Visible;
        if (TileSortPanel != null)
            TileSortPanel.Visibility = fancy ? Visibility.Visible : Visibility.Collapsed;
        if (fancy) ApplyNodeSortAndFilterCore();
    }

    private void FancyNodeList_Changed(object sender, RoutedEventArgs e)
    {
        if (FancyNodeListCheckBox == null) return;
        bool fancy = FancyNodeListCheckBox.IsChecked == true;
        ApplyFancyNodeListSetting(fancy);
        // Applies at once, so it is stored at once (not while LoadSettings sets the box).
        if (!MaySaveSetting || _currentSettings.FancyNodeList == fancy) return;
        _currentSettings = _currentSettings with { FancyNodeList = fancy };
        SettingsService.Save(_currentSettings);
    }

    private void TileSort_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (TileSortComboBox == null) return;
        var tag = (TileSortComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? "Name_asc";
        var parts = tag.Split('_');
        _nodeSortColumn    = parts[0] == "None" ? null : parts[0];
        _nodeSortAscending = parts.Length < 2 || parts[1] == "asc";
        UpdateNodeSortIndicator();     // the list view shares this sort state
        ApplyNodeSortAndFilterCore(); // immediate — user action
    }

    private void TileNode_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _tileContextNode = (sender as FrameworkElement)?.DataContext as Models.NodeInfo;

        // Update dynamic Favorite / Pin headers in the tile context menu
        if (_tileContextNode is not Models.NodeInfo n) return;
        var cm = (sender as FrameworkElement)?.ContextMenu;
        if (cm == null) return;
        bool isOwn = n.NodeId == _myNodeId;
        foreach (var item in cm.Items.OfType<System.Windows.Controls.MenuItem>())
        {
            // Time sync only makes sense for our own node
            if (item.Name == "TileTimeSyncMenuItem")
            {
                item.Visibility = isOwn ? Visibility.Visible : Visibility.Collapsed;
                continue;
            }
            if (item.Name == "TileVerifyKeyMenuItem")
            {
                item.Visibility = isOwn ? Visibility.Collapsed : Visibility.Visible;
                continue;
            }
            if (item.Header is string h)
            {
                if (h == Loc("StrFavorite") || h == Loc("StrUnfavorite"))
                    item.Header = n.IsFavorite ? Loc("StrUnfavorite") : Loc("StrFavorite");
                else if (h == Loc("StrPin") || h == Loc("StrUnpin"))
                    item.Header = n.IsPinned ? Loc("StrUnpin") : Loc("StrPin");
                else if (h == Loc("StrNodeIgnore") || h == Loc("StrNodeUnignore"))
                {
                    item.Header     = n.IsIgnored ? Loc("StrNodeUnignore") : Loc("StrNodeIgnore");
                    item.Visibility = isOwn ? Visibility.Collapsed : Visibility.Visible;
                }
                else if (h == Loc("StrNodeDelete"))
                    item.Visibility = isOwn ? Visibility.Collapsed : Visibility.Visible;
                else if (h == Loc("StrRemoteAdmin"))
                    item.Visibility = IsKioskFeatureLocked("RemoteAdmin") ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }

    private void RequestInfo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string tag) return;
        if (SelectedNodeForMenu is not NodeInfo node) return;
        SendInfoRequest(node, tag, mi.Header as string);
    }

    private void SendInfoRequest(NodeInfo node, string tag, string? label)
        => SendInfoRequest(node.NodeId, node.Name, tag, label);

    // Requesting info only needs the node ID — so this works for still-unknown nodes too
    // (a DM partner we have never received a NodeInfo for). Requesting info is exactly how
    // we get to know such a node.
    // channel: send on this channel index instead of the automatic choice (issue #114, MainWindow.RequestChannel.cs).
    private async void SendInfoRequest(uint nodeId, string nodeName, string tag, string? label, ChannelInfo? channel = null)
        => await SendInfoRequestAsync(nodeId, nodeName, tag, label, channel);

    /// <summary>Open telemetry windows: a refused request is passed on to the window that asked (OnRequestRefused).</summary>
    private readonly List<TelemetryWindow> _telemetryWindows = new();

    /// <summary>Sends the request and says whether it went out. <paramref name="ownNodeTelemetry"/>: the telemetry
    /// window may also ask our own node for a Telemetry variant. The firmware answers that to the client without
    /// sending anything on the air; the menus keep offering only the neighbour table for the own node.</summary>
    private async Task<bool> SendInfoRequestAsync(uint nodeId, string nodeName, string tag, string? label,
        ChannelInfo? channel = null, bool ownNodeTelemetry = false)
    {
        if (_connectionService?.IsConnected != true) return false;
        if (!Enum.TryParse<Services.MeshtasticProtocolService.InfoRequestType>(tag, out var type)) return false;
        bool telemetry = type is Services.MeshtasticProtocolService.InfoRequestType.DeviceMetrics
            or Services.MeshtasticProtocolService.InfoRequestType.EnvironmentMetrics
            or Services.MeshtasticProtocolService.InfoRequestType.AirQualityMetrics
            or Services.MeshtasticProtocolService.InfoRequestType.PowerMetrics
            or Services.MeshtasticProtocolService.InfoRequestType.LocalStats
            or Services.MeshtasticProtocolService.InfoRequestType.HostMetrics;
        // Our own node answers nothing but a neighbour-info request (its neighbour table, like Android asks for it)
        // and, for the telemetry window, a telemetry request.
        if (nodeId == 0) return false;
        if (nodeId == _myNodeId && type != Services.MeshtasticProtocolService.InfoRequestType.NeighborInfo
            && !(ownNodeTelemetry && telemetry)) return false;
        try
        {
            await _protocolService.RequestNodeInfoAsync(nodeId, type, channel == null ? null : (uint)channel.Index);
            string who = string.IsNullOrEmpty(nodeName) ? $"!{nodeId:x8}" : nodeName;
            UpdateStatusBar(channel == null
                ? string.Format(Loc("StrInfoRequestSent"), label ?? tag, who)
                : string.Format(Loc("StrInfoRequestSentOnChannel"), label ?? tag, who, channel.Name));
            return true;
        }
        catch
        {
            UpdateStatusBar(Loc("StrInfoRequestFailed"));
            return false;
        }
    }

    private static readonly (string key, string tag)[] InfoRequestMenuEntries =
    {
        ("StrReqUserInfo",      "UserInfo"),
        ("StrReqPosition",      "Position"),
        ("StrReqDeviceMetrics", "DeviceMetrics"),
        ("StrReqEnvMetrics",    "EnvironmentMetrics"),
        ("StrReqAirQuality",    "AirQualityMetrics"),
        ("StrReqPowerMetrics",  "PowerMetrics"),
        ("StrReqLocalStats",    "LocalStats"),
        ("StrReqHostMetrics",   "HostMetrics"),
        ("StrReqPax",           "PaxCounter"),
        ("StrReqNeighborInfo",  "NeighborInfo"),
    };

    private void TileFavorite_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Models.NodeInfo node) return;
        _tileContextNode = node;
        ToggleFavoriteInternal(node);
        e.Handled = true;
    }

    /// <summary>The connected node told us its modem settings: every SNR colour rates the reserve above
    /// their decoding limit, so rows that are on screen are drawn again when the limit changed.</summary>
    private void ApplySnrLimit(float limitDb)
    {
        if (Math.Abs(Models.SignalRating.SnrLimitDb - limitDb) < 0.01f) return;
        Models.SignalRating.SnrLimitDb = limitDb;
        NodesListView?.Items.Refresh();
        if (IsTileViewActive && NodeTileView != null)
            ApplyNodeSortAndFilterCore();
    }

    private void SnrColor_Changed(object sender, RoutedEventArgs e)
    {
        if (SnrColorCheckBox == null || NodesListView == null) return;
        bool on = SnrColorCheckBox.IsChecked == true;
        Models.NodeInfo.ShowSignalColors = on;
        Models.NodeInfo.FancyColorful    = on;  // Kachelfarbe folgt derselben Checkbox
        NodesListView.Items.Refresh();
        if (IsTileViewActive && NodeTileView != null)
            ApplyNodeSortAndFilterCore();

        // Stored when it changes (it used to wait for a later "Save settings" on another tab).
        // Not while LoadSettings sets the box.
        if (!MaySaveSetting || _currentSettings.FancyNodeListColorful == on) return;
        _currentSettings = _currentSettings with { FancyNodeListColorful = on };
        SettingsService.Save(_currentSettings);
    }

    private void NodeAdvancedFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (NodeLastSeenFilterComboBox == null || HideMqttNodesCheckBox == null || OnlyFavoritesFilterCheckBox == null)
            return;
        _nodeFilterLastSeenMinutes =
            int.TryParse((NodeLastSeenFilterComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)
                         ?.Tag as string, out var m) ? m : 0;
        _nodeFilterHideMqtt      = HideMqttNodesCheckBox.IsChecked == true;
        _nodeFilterOnlyFavorites = OnlyFavoritesFilterCheckBox.IsChecked == true;
        _nodeFilterOnlyDirect    = OnlyDirectNodesCheckBox?.IsChecked == true;
        _nodeFilterShowIgnored   = ShowIgnoredNodesCheckBox?.IsChecked == true;
        ApplyNodeSortAndFilterCore();

        // Keep the filters across restarts (#96) — not while LoadSettings is applying them.
        if (_suppressDirtyTracking) return;
        _currentSettings = _currentSettings with
        {
            NodeFilterLastSeenMinutes = _nodeFilterLastSeenMinutes,
            NodeFilterHideMqtt        = _nodeFilterHideMqtt,
            NodeFilterOnlyFavorites   = _nodeFilterOnlyFavorites,
            NodeFilterOnlyDirect      = _nodeFilterOnlyDirect,
            NodeFilterShowIgnored     = _nodeFilterShowIgnored,
        };
        try { SettingsService.Save(_currentSettings); } catch (Exception ex) { Services.Logger.Error($"[Settings] node filter save: {ex.Message}"); }
    }

    // ========== Message Context Menu Handlers ==========

    private NodeInfo? GetNodeFromSelectedMessage()
    {
        if (MessageListView.SelectedItem is not MessageItem msg) return null;
        return _allNodes.FirstOrDefault(n => n.NodeId == msg.FromId);
    }

    private void MessageContextMenu_CopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (MessageListView.SelectedItem is MessageItem msg)
        {
            try { System.Windows.Clipboard.SetText(msg.Message ?? string.Empty); }
            catch { }
        }
    }

    private void MessageContextMenu_SendDm_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node == null) { MessageBox.Show(Loc("StrNodeNotFound"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (node.NodeId == _myNodeId) { MessageBox.Show(Loc("StrNoDmToSelf"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        OpenDmToNode(node);
    }

    private void MessageContextMenu_NodeInfo_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node == null) { MessageBox.Show(Loc("StrNodeNotFound"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        ShowNodeInfoDialog(node);
    }

    // "Info anfordern"-Untermenü im Chat-Kontextmenü — löst den Ziel-Node aus der
    // rechtsgeklickten Nachricht auf und nutzt dieselbe Sende-Logik wie die Node-Liste.
    private void MessageContextMenu_RequestInfo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string tag) return;
        // Prefer the known NodeInfo, but fall back to the message's sender ID so info can be
        // requested even for a node we don't know yet.
        var node = GetNodeFromSelectedMessage();
        if (node != null) { SendInfoRequest(node.NodeId, node.Name, tag, mi.Header as string); return; }
        if (MessageListView.SelectedItem is MessageItem msg && msg.FromId != 0 && msg.FromId != _myNodeId)
            SendInfoRequest(msg.FromId, msg.From, tag, mi.Header as string);
        else
            MessageBox.Show(Loc("StrNodeNotFound"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ===== DM chat-list (sidebar) context menu — operates on the partner's node ID =====

    private static Models.DmSidebarItem? DmItemFromSender(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is Models.DmSidebarItem direct)
            return direct;

        DependencyObject? node = sender as DependencyObject;
        while (node != null)
        {
            if (node is ContextMenu menu
                && menu.PlacementTarget is FrameworkElement target
                && target.DataContext is Models.DmSidebarItem placed)
                return placed;
            node = LogicalTreeHelper.GetParent(node);
        }
        return null;
    }

    private void DmContext_RequestInfo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string tag) return;
        if (DmItemFromSender(sender) is not Models.DmSidebarItem dm) return;
        SendInfoRequest(dm.PartnerId, dm.Name, tag, mi.Header as string);
    }

    private void DmContext_NodeInfo_Click(object sender, RoutedEventArgs e)
    {
        if (DmItemFromSender(sender) is not Models.DmSidebarItem dm) return;
        var node = _allNodes.FirstOrDefault(n => n.NodeId == dm.PartnerId);
        if (node != null) { ShowNodeInfoDialog(node); return; }
        // Node not known yet — offer to request its user info so it becomes known.
        if (MessageBox.Show(Loc("StrDmNodeUnknownAskRequest"), Loc("StrHint"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            SendInfoRequest(dm.PartnerId, dm.Name, "UserInfo", Loc("StrReqUserInfo"));
    }

    private void DmContext_ShowOnMap_Click(object sender, RoutedEventArgs e)
    {
        if (DmItemFromSender(sender) is not Models.DmSidebarItem dm) return;
        var node = _allNodes.FirstOrDefault(n => n.NodeId == dm.PartnerId);
        if (node == null || !node.Latitude.HasValue || !node.Longitude.HasValue)
        {
            MessageBox.Show(Loc("StrNodePositionUnknown"), Loc("StrSettingsSavedTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        MainTabs.SelectedIndex = 3;
        CenterMapOnNode(node.Latitude.Value, node.Longitude.Value);
    }

    /// <summary>Remove one inline DM from the sidebar only. The messages stay in the list and in dm.db.</summary>
    private void DmContext_HideChat_Click(object sender, RoutedEventArgs e)
    {
        if (DmItemFromSender(sender) is not DmSidebarItem dm) return;

        bool wasOpen = _currentDmPartner == dm.PartnerId;
        _dmSidebarItems.Remove(dm);
        _dmByPartner.Remove(dm.PartnerId);
        _currentSettings.HiddenDmPartners[dm.PartnerId] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        try { SettingsService.Save(_currentSettings); } catch { }

        if (wasOpen) CloseDmIfCurrent();
    }

    /// <summary>Remove one inline DM from the sidebar and from the local history.
    /// A later packet whose radio rx_time is after this moment may start a fresh chat.
    /// Other conversations are left alone.</summary>
    private void DmContext_DeleteChat_Click(object sender, RoutedEventArgs e)
    {
        if (DmItemFromSender(sender) is not DmSidebarItem dm) return;

        uint partner = dm.PartnerId;
        bool wasOpen = _currentDmPartner == partner;
        _dmSidebarItems.Remove(dm);
        _dmByPartner.Remove(partner);
        _dmNewSince.Remove(partner);
        if (_dmHighlightFade.TryGetValue(partner, out var fade))
        {
            fade.Cancel();
            fade.Dispose();
            _dmHighlightFade.Remove(partner);
        }

        uint me = MyNodeIdOrLive;
        for (int i = _allMessages.Count - 1; i >= 0; i--)
        {
            var m = _allMessages[i];
            if (!IsDmWith(m, partner, me)) continue;
            _allMessages.RemoveAt(i);
            if (m.Id != 0) _messageById.Remove(m.Id);
        }

        _messageDbManager?.ClearDmConversation(partner);
        DeleteDmLogFiles(partner);

        // Same gate as hide: a reconnect replay of the old packets must not recreate the row
        // or write them back. A packet with a later radio rx_time clears this and starts fresh.
        _currentSettings.HiddenDmPartners[partner] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        try { SettingsService.Save(_currentSettings); } catch { }

        if (wasOpen) CloseDmIfCurrent();
    }

    private static bool IsDmWith(MessageItem msg, uint partner, uint me)
    {
        if (msg.ToId == 0 || msg.ToId == 0xFFFFFFFF) return false;
        if (me != 0)
            return (msg.FromId == partner && msg.ToId == me) || (msg.FromId == me && msg.ToId == partner);
        return msg.FromId == partner || msg.ToId == partner;
    }

    private static void DeleteDmLogFiles(uint partnerId)
    {
        try
        {
            var dir = MessageLogger.GetLogDirectory();
            if (!Directory.Exists(dir)) return;
            foreach (var path in Directory.EnumerateFiles(dir, $"DM_{partnerId:X8}_*.log"))
            {
                try { File.Delete(path); }
                catch { }
            }
        }
        catch { }
    }

    private void CloseDmIfCurrent()
    {
        _currentDmPartner = 0;
        var channel = _channels.FirstOrDefault(c => IsPrimaryRole(c.Role)) ?? _channels.FirstOrDefault();
        if (channel != null)
            ConversationList.SelectedItem = channel;
        else
            _messages.Clear();
    }

    private void MessageContextMenu_ShowOnMap_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node == null || !node.Latitude.HasValue || !node.Longitude.HasValue)
        {
            MessageBox.Show(Loc("StrNodePositionUnknown"), Loc("StrSettingsSavedTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        MainTabs.SelectedIndex = 3;
        CenterMapOnNode(node.Latitude.Value, node.Longitude.Value);
    }

    private void MessageContextMenu_SetColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem menuItem && menuItem.Tag is string color)
        {
            var node = GetNodeFromSelectedMessage();
            if (node != null) SetNodeColorInternal(node, color);
        }
    }

    /// <summary>Fills a "set colour" submenu of the XAML menus when it is first shown (Loaded) or opened.
    /// <c>Tag</c> names whose colour is set: "node" = the node of the list or tile, "msg" = the sender of
    /// the selected message.</summary>
    private void NodeColorMenu_Fill(object sender, RoutedEventArgs e)
    {
        // SubmenuOpened bubbles up from the entries below; only the submenu itself is meant.
        if (sender is not MenuItem menu || !ReferenceEquals(e.OriginalSource, menu)) return;
        if (menu.Items.OfType<MenuItem>().Any(item => item.Tag is string)) return;   // filled already
        RoutedEventHandler onPick = SetNodeColor_Click;
        if ((menu.Tag as string) == "msg") onPick = MessageContextMenu_SetColor_Click;
        AddNodeColorItems(menu, onPick);
    }

    /// <summary>Puts the colours a node can be given (<see cref="DataColors.NodePalette"/>) in front of what a
    /// "set colour" submenu already holds. Each entry shows its name in its colour and carries the colour
    /// text as <c>Tag</c>, which is what the click handlers read.</summary>
    private static void AddNodeColorItems(MenuItem menu, RoutedEventHandler onPick)
    {
        int at = 0;
        foreach (var (labelKey, hex) in DataColors.NodePalette)
        {
            var label = new TextBlock
            {
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(DataColors.FromText(hex)),
            };
            label.SetResourceReference(TextBlock.TextProperty, labelKey);
            var item = new MenuItem { Header = label, Tag = hex };
            item.Click += onPick;
            menu.Items.Insert(at++, item);
        }
    }

    private void MessageContextMenu_RemoveColor_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node != null) RemoveNodeColorInternal(node);
    }

    private void MessageContextMenu_EditNote_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node != null) EditNodeNoteInternal(node);
    }

    private void MessagesListView_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Select the right-clicked row (not the previously selected one)
        if (e.OriginalSource is DependencyObject d)
        {
            var container = ItemsControl.ContainerFromElement(MessageListView, d) as ListViewItem;
            if (container?.Content is MessageItem clickedMsg)
                MessageListView.SelectedItem = clickedMsg;
        }

        var node = GetNodeFromSelectedMessage();
        bool hasNode = node != null;

        // Node-specific items: hide when sender is unknown
        PinMsgMenuItem.Visibility = hasNode ? Visibility.Visible : Visibility.Collapsed;
        // "Info anfordern" only needs the sender ID → keep it available even for unknown nodes
        // (that is precisely how you make an unknown node known). Hide only for own messages.
        var selMsg = MessageListView.SelectedItem as MessageItem;
        bool canRequestInfo = selMsg != null && selMsg.FromId != 0 && selMsg.FromId != _myNodeId;
        MsgRequestInfoMenuItem.Visibility = canRequestInfo ? Visibility.Visible : Visibility.Collapsed;
        MsgRequestInfoChannelMenuItem.Visibility = MsgRequestInfoMenuItem.Visibility;

        if (hasNode)
        {
            PinMsgMenuItem.Header = node!.IsPinned ? Loc("StrUnpin") : Loc("StrPin");
            bool pathActive = _pathLayers.ContainsKey(node.NodeId);
            ShowPathMsgMenuItem.Visibility = pathActive ? Visibility.Collapsed : Visibility.Visible;
            HidePathMsgMenuItem.Visibility = pathActive ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            ShowPathMsgMenuItem.Visibility = Visibility.Collapsed;
            HidePathMsgMenuItem.Visibility = Visibility.Collapsed;
        }
    }

    private void MessageContextMenu_Pin_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node != null) PinNodeInternal(node);
    }

    private void MessageContextMenu_ShowPath_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node != null) ShowPathForNode(node);
    }

    private void MessageContextMenu_HidePath_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node == null) return;
        HidePathForNode(node);
        HidePathMsgMenuItem.Visibility = Visibility.Collapsed;
    }

    // ========== Language ==========

    private void ApplyLanguage(string lang)
    {
        try
        {
            var source = $"Resources/Strings.{lang}.xaml";
            var dict = new ResourceDictionary
            {
                Source = new Uri(source, UriKind.Relative)
            };

            var dicts = Application.Current.Resources.MergedDictionaries;
            // Find existing Strings.*.xaml and replace it, or insert at 0
            var existing = dicts.FirstOrDefault(d => d.Source?.OriginalString?.Contains("Strings.") == true);
            if (existing != null)
            {
                var idx = dicts.IndexOf(existing);
                dicts[idx] = dict;
            }
            else
            {
                dicts.Insert(0, dict);
            }
            UpdateMapLegend();      // its texts are built in code
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ApplyLanguage error ({lang}): {ex.Message}");
        }
    }

    private static string Loc(string key) =>
        Application.Current?.Resources[key] as string ?? key;

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageComboBox.SelectedItem is not System.Windows.Controls.ComboBoxItem item) return;
        var lang = item.Tag as string ?? "de";
        ApplyLanguage(lang);
        // Don't persist while LoadSettings() is populating controls – at that point
        // _currentSettings is still the placeholder and saving it would clobber the INI.
        if (_suppressDirtyTracking) return;
        // Save immediately so language persists without hitting "Speichern"
        _currentSettings = _currentSettings with { Language = lang };
        SettingsService.Save(_currentSettings);
    }

    // ========== Node Config + Remote Admin ==========

    private void RemoteAdmin_Click(object sender, RoutedEventArgs e)
    {
        // Show node selector from favorites list
        var favorites = _allNodes.Where(n => n.IsFavorite).ToList();
        if (favorites.Count == 0)
        {
            MessageBox.Show(Loc("StrRemoteAdminNoFavorites"), Loc("StrRemoteAdminTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Simple selection dialog using a standard ListBox in a window
        var dialog = new Window
        {
            Title           = Loc("StrRemoteAdminSelectNode"),
            Width           = 380,
            Height          = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner           = this,
            ResizeMode      = ResizeMode.NoResize
        };
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text       = Loc("StrRemoteAdminSelectNode"),
            FontWeight = FontWeights.SemiBold,
            Margin     = new Thickness(0, 0, 0, 10)
        });
        var listBox = new ListBox { Height = 180 };
        foreach (var n in favorites)
            listBox.Items.Add(new ListBoxItem { Content = $"{n.Name} ({n.Id})", Tag = n });
        listBox.SelectedIndex = 0;
        stack.Children.Add(listBox);
        var btnRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var okBtn = new System.Windows.Controls.Button { Content = Loc("StrOk"), Width = 80, Margin = new Thickness(0, 0, 8, 0),
            IsDefault = true };
        var cancelBtn = new System.Windows.Controls.Button { Content = Loc("StrCancel"), Width = 80, IsCancel = true };
        btnRow.Children.Add(okBtn);
        btnRow.Children.Add(cancelBtn);
        stack.Children.Add(btnRow);
        dialog.Content = stack;
        bool confirmed = false;
        okBtn.Click    += (_, _) => { confirmed = true; dialog.Close(); };
        cancelBtn.Click += (_, _) => dialog.Close();
        dialog.ShowDialog();

        if (!confirmed || listBox.SelectedItem is not ListBoxItem { Tag: NodeInfo selected }) return;

        var timeout = _currentSettings.RemoteAdminTimeoutSeconds * 1000;
        var win = new RemoteAdminWindow(
            _protocolService, selected, timeout, selected.IsFavorite,
            GetMapCenter, BuildTileLayer) { Owner = this };
        // Every connect creates a new protocol service: the window is handed it, and is told when the link
        // to our own node drops, instead of talking into a service that no longer has a connection.
        FollowProtocolService(win, win.RebindProtocolService, win.NotifyDisconnected);
        win.Show();
        win.Activate();
    }

    private void NodeConfig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var win = new NodeConfigWindow(_protocolService, GetMapCenter, GetMyPosition, BuildTileLayer)
            {
                Owner = this,
                MqttProxyConnected = () => _mqttProxyService?.IsBrokerConnected == true,
            };
            // A save ends with the node restarting and the client connecting anew, on a new protocol
            // service: the open window is handed it and offers to read again, instead of failing on the
            // second save with the old one.
            FollowProtocolService(win, win.RebindProtocolService, win.NotifyDisconnected);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR opening NodeConfigWindow: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrNodeConfigOpenError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private (double lat, double lon)? GetMapCenter()
    {
        try
        {
            if (MapControl?.Map == null) return null;
            var vp = MapControl.Map.Navigator.Viewport;
            var (lon, lat) = Mapsui.Projections.SphericalMercator.ToLonLat(vp.CenterX, vp.CenterY);
            return (lat, lon);
        }
        catch { return null; }
    }

    private (double lat, double lon)? GetMyPosition()
    {
        if (OwnLat != 0 || OwnLon != 0)
            return (OwnLat, OwnLon);
        return null;
    }

    private Mapsui.Tiling.Layers.TileLayer BuildTileLayer()
    {
        var tileDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "maptiles");
        var sourceFolder = _currentSettings.MapSource;
        var schema = new BruTile.Predefined.GlobalSphericalMercator(BruTile.YAxis.TMS, 0, 18, "OSM");
        BruTile.ITileProvider tileProvider = _currentSettings.MapMode switch
        {
            "online-osm" => new Services.CachingHttpTileProvider(tileDir, "osm_online",
                "https://tile.openstreetmap.org/{z}/{x}/{y}.png", useHttpCacheHeaders: true),
            "online-own" => new Services.CachingHttpTileProvider(tileDir, sourceFolder,
                GetMeshhessenUrlForSource(sourceFolder), useHttpCacheHeaders: false),
            "online-custom" => new Services.CachingHttpTileProvider(tileDir, sourceFolder,
                GetUrlForSource(sourceFolder), useHttpCacheHeaders: false),
            _ => new Services.LocalFileTileProvider(tileDir, sourceFolder)
        };
        return new Mapsui.Tiling.Layers.TileLayer(new BruTile.TileSource(tileProvider, schema)) { Name = "OSM" };
    }

    // ========== Node Pinning ==========

    private void NodesListView_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _tileContextNode = null;

        // Capture the right-clicked row as the menu target. Selecting it is not enough:
        // the list re-sorts on incoming node updates, which can clear SelectedItem while
        // the menu is still open — menu items resolving the selection at click time then
        // silently did nothing ("Node Info"/"Telemetrie" sometimes not opening).
        if (e.OriginalSource is DependencyObject d)
        {
            var container = ItemsControl.ContainerFromElement(NodesListView, d) as ListViewItem;
            if (container?.Content is NodeInfo clickedNode)
            {
                NodesListView.SelectedItem = clickedNode;
                _tileContextNode = clickedNode; // survives list rebuilds (object reference)
            }
        }

        if (SelectedNodeForMenu is NodeInfo node)
        {
            PinNodeMenuItem.Header      = node.IsPinned    ? Loc("StrUnpin")       : Loc("StrPin");
            FavoriteNodeMenuItem.Header = node.IsFavorite  ? Loc("StrUnfavorite")  : Loc("StrFavorite");
            bool ownNode = node.NodeId == _myNodeId;
            IgnoreNodeMenuItem.Header     = node.IsIgnored ? Loc("StrNodeUnignore") : Loc("StrNodeIgnore");
            IgnoreNodeMenuItem.Visibility = ownNode ? Visibility.Collapsed : Visibility.Visible;
            DeleteNodeMenuItem.Visibility = ownNode ? Visibility.Collapsed : Visibility.Visible;
            bool pathActive = _pathLayers.ContainsKey(node.NodeId);
            ShowPathNodeMenuItem.Visibility = pathActive ? Visibility.Collapsed : Visibility.Visible;
            HidePathMenuItem.Visibility = pathActive ? Visibility.Visible : Visibility.Collapsed;
            // Time sync only for our own node
            TimeSyncNodeMenuItem.Visibility = node.NodeId == _myNodeId ? Visibility.Visible : Visibility.Collapsed;
            VerifyKeyNodeMenuItem.Visibility = ownNode ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void PinNodeInternal(NodeInfo node)
    {
        node.IsPinned = !node.IsPinned;

        var existing = _allNodes.FirstOrDefault(n => n.NodeId == node.NodeId);
        if (existing != null) existing.IsPinned = node.IsPinned;

        if (node.IsPinned)
            _currentSettings.PinnedNodes[node.NodeId] = true;
        else
            _currentSettings.PinnedNodes.Remove(node.NodeId);
        SettingsService.Save(_currentSettings);

        ApplyNodeSortAndFilterCore();
        Services.Logger.Info($"Node {node.Name} ({node.Id}) {(node.IsPinned ? "pinned" : "unpinned")}");
    }

    private void ToggleFavoriteInternal(NodeInfo node)
    {
        node.IsFavorite = !node.IsFavorite;

        var existing = _allNodes.FirstOrDefault(n => n.NodeId == node.NodeId);
        if (existing != null) existing.IsFavorite = node.IsFavorite;

        if (node.IsFavorite)
            _currentSettings.FavoriteNodes[node.NodeId] = true;
        else
            _currentSettings.FavoriteNodes.Remove(node.NodeId);
        SettingsService.Save(_currentSettings);

        if (_protocolService != null)
        {
            _ = node.IsFavorite
                ? _protocolService.AddFavoriteNodeAsync(node.NodeId)
                : _protocolService.RemoveFavoriteNodeAsync(node.NodeId);
        }

        ApplyNodeSortAndFilterCore();
        Services.Logger.Info($"Node {node.Name} ({node.Id}) {(node.IsFavorite ? "favorited" : "unfavorited")}");
    }

    private void NodeContextMenu_Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNodeForMenu is NodeInfo node)
            ToggleFavoriteInternal(node);
    }

    private void NodeContextMenu_Pin_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNodeForMenu is not NodeInfo node) return;
        PinNodeInternal(node);
    }

    // ========== Path Display ==========

    private void NodeContextMenu_ShowPath_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNodeForMenu is not NodeInfo node) return;
        ShowPathForNode(node);
    }

    private void NodeContextMenu_HidePath_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNodeForMenu is not NodeInfo node) return;
        HidePathForNode(node);
        HidePathMenuItem.Visibility = Visibility.Collapsed;
    }

    private void ShowPathForNode(NodeInfo node)
    {
        // Prefer DB; fall back to CSV if DB empty
        var dbEntries = _db?.GetNodePositionHistory(node.NodeId, _currentSettings.PositionHistoryHours)
                        ?? new List<Services.TelemetryDatabaseService.NodePositionEntry>();

        List<(double Lat, double Lon, double? Alt, float? Track, float? Speed, DateTime Time)> points;
        if (dbEntries.Count >= 2)
        {
            points = dbEntries.Select(e => (e.Lat, e.Lon, e.Alt, e.Track, e.Speed,
                DateTimeOffset.FromUnixTimeSeconds(e.Timestamp).LocalDateTime)).ToList();
        }
        else
        {
            // Fall back to CSV
            var csvEntries = LocationLogger.ReadLog(node.NodeId);
            if (csvEntries.Count < 2)
            {
                MessageBox.Show(Loc("StrPathTooFewPoints"),
                    Loc("StrSettingsSavedTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            points = csvEntries.Select(e => (e.Latitude, e.Longitude, e.Altitude, e.GroundTrack, e.GroundSpeed, e.Timestamp)).ToList();
        }

        try
        {
            // Remove existing path layer
            if (_pathLayers.TryGetValue(node.NodeId, out var oldLayer))
            {
                _map?.Layers.Remove(oldLayer);
                _pathLayers.Remove(node.NodeId);
            }

            // Base color from node color or default red
            Mapsui.Styles.Color baseColor = Theme.Map(DataColors.MapPinDefault);
            if (!string.IsNullOrEmpty(node.ColorHex))
            {
                try
                {
                    var wpfColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(node.ColorHex);
                    baseColor = new Mapsui.Styles.Color(wpfColor.R, wpfColor.G, wpfColor.B);
                }
                catch { }
            }

            var features = new List<IFeature>();
            int n = points.Count;

            // World coords
            var coords = points
                .Select(p => SphericalMercator.FromLonLat(p.Lon, p.Lat))
                .Select(c => new MPoint(c.x, c.y))
                .ToList();

            // Gradient segments: oldest = low alpha, newest = full alpha
            for (int i = 0; i < n - 1; i++)
            {
                double t = n > 2 ? (double)i / (n - 2) : 1.0;
                int alpha = (int)(80 + t * 175);  // 80 (oldest) → 255 (newest)
                var segColor = new Mapsui.Styles.Color(baseColor.R, baseColor.G, baseColor.B, alpha);
                var segCoords = new[] { new Coordinate(coords[i].X, coords[i].Y), new Coordinate(coords[i + 1].X, coords[i + 1].Y) };
                var segLine = new GeometryFeature(new NetTopologySuite.Geometries.LineString(segCoords));
                segLine.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(segColor, 3), Fill = null });
                features.Add(segLine);
            }

            // Arrow markers with direction, max 30 evenly distributed
            const int MaxArrows = 30;
            var arrowIndices = n <= MaxArrows
                ? Enumerable.Range(0, n).ToList()
                : Enumerable.Range(0, MaxArrows).Select(i => i * (n - 1) / (MaxArrows - 1)).Distinct().ToList();

            foreach (int i in arrowIndices)
            {
                var pt = points[i];
                double t = n > 1 ? (double)i / (n - 1) : 1.0;
                int alpha = (int)(80 + t * 175);
                var arrowColor = new Mapsui.Styles.Color(baseColor.R, baseColor.G, baseColor.B, alpha);

                // Bearing: use GroundTrack if available, else calculate from next point
                double rotation = 0;
                if (pt.Track.HasValue)
                {
                    rotation = pt.Track.Value;
                }
                else if (i < n - 1)
                {
                    var next = points[i + 1];
                    rotation = BearingDeg(pt.Lat, pt.Lon, next.Lat, next.Lon);
                }
                else if (i > 0)
                {
                    var prev = points[i - 1];
                    rotation = BearingDeg(prev.Lat, prev.Lon, pt.Lat, pt.Lon);
                }

                string speedStr = pt.Speed.HasValue ? $"\n{pt.Speed.Value * 3.6:F0} km/h" : "";
                string trackStr = pt.Track.HasValue ? $"  {pt.Track.Value:F0}°" : "";
                string tooltip  = $"{pt.Time:dd.MM. HH:mm}{speedStr}{trackStr}";
                if (pt.Alt.HasValue) tooltip += $"\n{pt.Alt.Value:F0} m";

                var arrow = new PointFeature(coords[i]);
                arrow.Styles.Add(new SymbolStyle
                {
                    SymbolType    = SymbolType.Triangle,
                    Fill          = new Mapsui.Styles.Brush(arrowColor),
                    Outline       = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 1),
                    SymbolScale   = 0.3,
                    SymbolRotation = rotation
                });
                arrow["tooltip"] = tooltip;
                features.Add(arrow);
            }

            var pathLayer = new MemoryLayer($"Path_{node.NodeId}") { Features = features, Style = null };
            _pathLayers[node.NodeId] = pathLayer;
            _map?.Layers.Add(pathLayer);

            // Vector map: gradient path segments (oldest transparent -> newest opaque) + direction arrows
            var vecFeatures = new List<object>();
            for (int i = 0; i < n - 1; i++)
            {
                double t = n > 2 ? (double)i / (n - 2) : 1.0;
                int alpha = (int)(80 + t * 175);
                var segColor = new Mapsui.Styles.Color(baseColor.R, baseColor.G, baseColor.B, alpha);
                vecFeatures.Add(LineFeature(points[i].Lon, points[i].Lat, points[i + 1].Lon, points[i + 1].Lat,
                    new { color = CssColor(segColor), width = 3 }));
            }
            foreach (int i in arrowIndices)
            {
                var pt = points[i];
                double t = n > 1 ? (double)i / (n - 1) : 1.0;
                int alpha = (int)(80 + t * 175);
                double rotation = 0;
                if (pt.Track.HasValue) rotation = pt.Track.Value;
                else if (i < n - 1) rotation = BearingDeg(pt.Lat, pt.Lon, points[i + 1].Lat, points[i + 1].Lon);
                else if (i > 0) rotation = BearingDeg(points[i - 1].Lat, points[i - 1].Lon, pt.Lat, pt.Lon);
                vecFeatures.Add(PointFeatureGeo(pt.Lon, pt.Lat, new
                {
                    bearing = Math.Round(rotation, 1),
                    iconSize = 0.6,
                    color = CssColor(new Mapsui.Styles.Color(baseColor.R, baseColor.G, baseColor.B, alpha))
                }));
            }
            PushVectorLines($"path_{node.NodeId:x8}", FeatureCollection(vecFeatures));

            // Zoom to fit
            MainTabs.SelectedIndex = 3;
            var minX = coords.Min(c => c.X); var maxX = coords.Max(c => c.X);
            var minY = coords.Min(c => c.Y); var maxY = coords.Max(c => c.Y);
            var paddedSize = Math.Max(Math.Max(maxX - minX, maxY - minY) * 1.3, 1000.0);
            _map?.Navigator.CenterOnAndZoomTo(new MPoint((minX + maxX) / 2, (minY + maxY) / 2),
                Math.Max(paddedSize / 800.0, 10.0));
            MapControl.Refresh();

            if (UseVectorMap)
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                double w = points.Min(p => p.Lon), e2 = points.Max(p => p.Lon);
                double s2 = points.Min(p => p.Lat), n2 = points.Max(p => p.Lat);
                ExecVectorScript($"fitBounds({w.ToString(ci)}, {s2.ToString(ci)}, {e2.ToString(ci)}, {n2.ToString(ci)})");
            }

            HidePathMenuItem.Visibility = Visibility.Visible;
            Services.Logger.Info($"Path layer for {node.Name}: {n} points (source: {(dbEntries.Count >= 2 ? "DB" : "CSV")})");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR showing path: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrPathShowError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static double BearingDeg(double lat1, double lon1, double lat2, double lon2)
    {
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var lat1R = lat1 * Math.PI / 180;
        var lat2R = lat2 * Math.PI / 180;
        var y = Math.Sin(dLon) * Math.Cos(lat2R);
        var x = Math.Cos(lat1R) * Math.Sin(lat2R) - Math.Sin(lat1R) * Math.Cos(lat2R) * Math.Cos(dLon);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    /// <summary>
    /// Builds a zigzag (lightning bolt) polyline between two Mercator points.
    /// Used to visualise MQTT hops in traceroutes (Visio Dial-in style).
    /// </summary>
    private static Coordinate[] BuildMqttZigzag(MPoint from, MPoint to, int peaks = 5)
    {
        double dx = to.X - from.X;
        double dy = to.Y - from.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) return new[] { new Coordinate(from.X, from.Y), new Coordinate(to.X, to.Y) };

        // Unit vector along segment and perpendicular normal
        double ux = dx / len, uy = dy / len;
        double nx = -uy,      ny =  ux;

        // Amplitude: 3% of segment length
        double amp = len * 0.03;

        // Build zigzag points: from → peaks alternating sides → to
        int totalPts = peaks * 2 + 2;
        var coords = new Coordinate[totalPts];
        coords[0] = new Coordinate(from.X, from.Y);

        for (int k = 0; k < peaks * 2; k++)
        {
            double t   = (k + 1.0) / (peaks * 2 + 1);
            double side = (k % 2 == 0) ? amp : -amp;
            double px  = from.X + ux * len * t + nx * side;
            double py  = from.Y + uy * len * t + ny * side;
            coords[k + 1] = new Coordinate(px, py);
        }
        coords[totalPts - 1] = new Coordinate(to.X, to.Y);
        return coords;
    }

    private void HidePathForNode(NodeInfo node)
    {
        RemoveVectorLines($"path_{node.NodeId:x8}");
        if (_pathLayers.TryGetValue(node.NodeId, out var layer))
        {
            _map?.Layers.Remove(layer);
            _pathLayers.Remove(node.NodeId);
            MapControl.Refresh();
            Services.Logger.Info($"Path layer removed for {node.Name}");
        }
    }

    private void ShowAlertNotification(string nodeName, uint nodeId)
    {
        try
        {
            Dispatcher.BeginInvoke(() =>
            {
                _alertNodeId = nodeId;

                // Update notification text
                AlertNotificationText.Text = string.Format(Loc("StrAlertFrom"), nodeName);

                // Check if we have position for this node
                var node = _nodes.FirstOrDefault(n => n.NodeId == nodeId);
                bool hasPosition = node != null && node.Latitude.HasValue && node.Longitude.HasValue;

                // Show "Show on Map" button only if we have the node's position
                ShowOnMapButton.Visibility = hasPosition ? Visibility.Visible : Visibility.Collapsed;

                // Show notification bar
                AlertNotificationBar.Visibility = Visibility.Visible;

                // Auto-hide after 30 seconds
                Task.Delay(30000).ContinueWith(_ =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (AlertNotificationBar.Visibility == Visibility.Visible)
                        {
                            AlertNotificationBar.Visibility = Visibility.Collapsed;
                        }
                    });
                });
            });
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Error showing alert notification: {ex.Message}");
        }
    }

    private void CloseAlertNotification_Click(object sender, RoutedEventArgs e)
    {
        AlertNotificationBar.Visibility = Visibility.Collapsed;
    }

    private void ShowOnMap_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_alertNodeId == null)
                return;

            var node = _nodes.FirstOrDefault(n => n.NodeId == _alertNodeId);
            if (node == null || !node.Latitude.HasValue || !node.Longitude.HasValue)
            {
                MessageBox.Show(Loc("StrNodePositionUnknown"), Loc("StrSettingsSavedTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Switch to Map tab
            MainTabs.SelectedIndex = 3; // Map is tab index 3 (0=Messages, 1=Nodes, 2=Channels, 3=Map, 4=Settings, ...)

            // Center whichever map is active (raster + vector) on the node position
            CenterMapOnNode(node.Latitude.Value, node.Longitude.Value);

            // Close notification
            AlertNotificationBar.Visibility = Visibility.Collapsed;

            Services.Logger.Info($"Jumped to map position of node {node.Name} (Lat: {node.Latitude}, Lon: {node.Longitude})");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Error showing node on map: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrNodePositionShowError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // -----------------------------------------------------------------------
    //  TRACEROUTE
    // -----------------------------------------------------------------------

    private void OpenTracerouteForNode(NodeInfo node)
    {
        if (!_tracerouteWindows.TryGetValue(node.NodeId, out var win) || !win.IsVisible)
        {
            win = new TracerouteWindow(_protocolService, node, _myNodeId) { Owner = this };
            win.PlotOnMapRequested += (_, result) => PlotTracerouteOnMap(result, node);
            win.ClearFromMapRequested += (_, nodeId) => ClearLiveTracerouteFromMap(nodeId);
            win.Closed += (_, _) => _tracerouteWindows.Remove(node.NodeId);
            _tracerouteWindows[node.NodeId] = win;
        }

        // Feed current node positions so window can compute distances
        var positions = new Dictionary<uint, (double Lat, double Lon)>();
        foreach (var n in _allNodes)
        {
            if (n.Latitude.HasValue && n.Longitude.HasValue)
                positions[n.NodeId] = (n.Latitude.Value, n.Longitude.Value);
        }
        (double Lat, double Lon)? myPos = null;
        if (OwnLat != 0 || OwnLon != 0)
            myPos = (OwnLat, OwnLon);

        win.SetKnownPositions(positions, myPos);
        win.Show();
        win.Activate();
    }

    private void OnTracerouteReceived(object? sender, TracerouteResult result)
    {
        Dispatcher.BeginInvoke(() =>
        {
            Services.Logger.Info($"Traceroute result for !{result.DestinationNodeId:x8}: {result.RouteForward.Count} forward hops");

            // Auto-save JSON snapshot on every received result so "Traceroute laden" always has data.
            var positions = new Dictionary<uint, (double Lat, double Lon)>();
            foreach (var n in _allNodes)
                if (n.Latitude.HasValue && n.Longitude.HasValue)
                    positions[n.NodeId] = (n.Latitude.Value, n.Longitude.Value);
            if (OwnLat != 0 || OwnLon != 0)
                positions[_myNodeId] = (OwnLat, OwnLon);

            var nodeNames = _allNodes.ToDictionary(n => n.NodeId, n => n.LongName);
            nodeNames[_myNodeId] = Loc("StrMe");

            string destName = nodeNames.TryGetValue(result.DestinationNodeId, out var dn)
                ? dn : $"!{result.DestinationNodeId:x8}";

            SaveTracerouteToFile(result, destName, positions, nodeNames);
        });
    }

    private void PlotTracerouteOnMap(TracerouteResult result, NodeInfo targetNode)
    {
        // Build positions from live nodes
        var positions = new Dictionary<uint, (double Lat, double Lon)>();
        foreach (var n in _allNodes)
            if (n.Latitude.HasValue && n.Longitude.HasValue)
                positions[n.NodeId] = (n.Latitude.Value, n.Longitude.Value);

        // My position: live node data or map settings fallback
        (double Lat, double Lon)? myPos = null;
        if (positions.TryGetValue(_myNodeId, out var np)) myPos = np;
        else if (OwnLat != 0 || OwnLon != 0)
            myPos = (OwnLat, OwnLon);
        if (myPos.HasValue) positions[_myNodeId] = myPos.Value;

        // Build node names from live data
        var nodeNames = _allNodes.ToDictionary(n => n.NodeId, n => n.LongName);
        nodeNames[_myNodeId] = Loc("StrMe");

        // Live routes get a stable key per destination (new measurement replaces old on map)
        string layerKey = $"live_{result.DestinationNodeId:x8}";
        string displayName = $"{targetNode.LongName} (live)";

        // Assign palette color (reuse existing live-key color so re-plots keep the same color)
        if (!_tracerouteColors.TryGetValue(layerKey, out var color))
        {
            color = TracerouteColorPalette[_tracerouteColorIndex % TracerouteColorPalette.Length];
            _tracerouteColorIndex++;
        }

        // Save snapshot before drawing (positions captured at this moment)
        SaveTracerouteToFile(result, targetNode.LongName, positions, nodeNames);

        DrawTracerouteLayer(result, displayName, positions, nodeNames, color, layerKey, zoomToFit: true);
    }

    /// <summary>
    /// Core drawing: builds and adds a MemoryLayer for a traceroute.
    /// layerKey uniquely identifies the layer (live or loaded-file-based).
    /// </summary>
    private void DrawTracerouteLayer(
        TracerouteResult result,
        string displayName,
        Dictionary<uint, (double Lat, double Lon)> positions,
        Dictionary<uint, string> nodeNames,
        Mapsui.Styles.Color color,
        string layerKey,
        bool zoomToFit = false)
    {
        // Remove existing layer with this exact key (e.g. previous live plot for same dest)
        if (_tracerouteLayers.TryGetValue(layerKey, out var oldLayer))
        {
            _map?.Layers.Remove(oldLayer);
            _tracerouteLayers.Remove(layerKey);
        }
        // Clear old segment hit targets for this layer (rebuilt below)
        _tracerouteSegmentHits[layerKey] = new List<SegmentHitTarget>();

        var orderedIds = new List<uint> { result.SourceNodeId == 0 ? _myNodeId : result.SourceNodeId };
        orderedIds.AddRange(result.RouteForward);
        orderedIds.Add(result.DestinationNodeId);

        var features = new List<IFeature>();
        MPoint? lastKnownPoint = null;

        for (int i = 0; i < orderedIds.Count - 1; i++)
        {
            uint fromId = orderedIds[i];
            uint toId   = orderedIds[i + 1];

            bool hasFrom = positions.TryGetValue(fromId, out var fromPos);
            bool hasTo   = positions.TryGetValue(toId,   out var toPos);
            // Per-SEGMENT honesty: the result's via_mqtt flag says how the REPLY reached us, nothing
            // about the forward hops. A raw SNR of 0 looks like a reception without radio and gets the
            // lightning line; −128 only means "no reading" and gets a neutral grey line.
            var segKind  = result.SnrTowards.Count > i ? TracerouteResult.SegmentKind(result.SnrTowards[i]) : TraceSegmentKind.Rf;
            bool isMqtt  = segKind == TraceSegmentKind.MqttSuspected;
            var lineColor = segKind == TraceSegmentKind.Unknown ? Theme.Map(DataColors.TraceUnknownHop) : color;

            if (hasFrom && hasTo)
            {
                var ptFrom = SphericalMercator.FromLonLat(fromPos.Lon, fromPos.Lat);
                var ptTo   = SphericalMercator.FromLonLat(toPos.Lon,   toPos.Lat);
                var mFrom  = new MPoint(ptFrom.x, ptFrom.y);
                var mTo    = new MPoint(ptTo.x,   ptTo.y);

                float? segSnr = (segKind == TraceSegmentKind.Rf && result.SnrTowards.Count > i) ? result.SnrTowards[i] / 4f : null;

                if (isMqtt)
                {
                    // ⚡ Zickzack-Blitzlinie für MQTT-Hops (statt gerader Linie)
                    var zigCoords = BuildMqttZigzag(mFrom, mTo);
                    var zigGeom = new NetTopologySuite.Geometries.LineString(zigCoords);

                    var zigBorder = new GeometryFeature(zigGeom);
                    zigBorder.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(Theme.Map(DataColors.TraceMqttCasing), 4.5), Fill = null });
                    features.Add(zigBorder);

                    var zigLine = new GeometryFeature(zigGeom);
                    zigLine.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(Theme.Map(DataColors.TraceMqttHop), 2.5), Fill = null });
                    features.Add(zigLine);
                    // Track midpoint for MQTT segments too (T3)
                    var midMqtt = new MPoint((ptFrom.x + ptTo.x) / 2, (ptFrom.y + ptTo.y) / 2);
                    _tracerouteSegmentHits[layerKey].Add(new SegmentHitTarget(midMqtt, fromId, toId, null, segKind));
                }
                else
                {
                    // Normale Linie
                    var segCoords = new[] { new Coordinate(ptFrom.x, ptFrom.y), new Coordinate(ptTo.x, ptTo.y) };
                    var line = new GeometryFeature(new NetTopologySuite.Geometries.LineString(segCoords));
                    line.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(lineColor, 2.5), Fill = null });
                    features.Add(line);

                    // Richtungspfeil auf Segmentmitte (T2)
                    var midX = (ptFrom.x + ptTo.x) / 2;
                    var midY = (ptFrom.y + ptTo.y) / 2;
                    var midPt = new MPoint(midX, midY);
                    // Atan2 gibt Winkel Ost=0 CCW; Mapsui-Rotation: 0=Norden CW → konvertieren
                    var bearing    = Math.Atan2(ptTo.y - ptFrom.y, ptTo.x - ptFrom.x) * 180 / Math.PI;
                    var mapRotation = (90 - bearing + 360) % 360;
                    var arrow = new PointFeature(midPt);
                    arrow.Styles.Add(new SymbolStyle
                    {
                        SymbolType     = SymbolType.Triangle,
                        Fill           = new Mapsui.Styles.Brush(color),
                        Outline        = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 1),
                        SymbolScale    = 0.25,
                        SymbolRotation = mapRotation
                    });
                    features.Add(arrow);
                    // Visible click indicator for T3 segment hit (small semi-transparent circle)
                    var clickDot = new PointFeature(midPt);
                    clickDot.Styles.Add(new SymbolStyle
                    {
                        SymbolType  = SymbolType.Ellipse,
                        Fill        = new Mapsui.Styles.Brush(new Mapsui.Styles.Color(color.R, color.G, color.B, 160)),
                        Outline     = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 1.2f),
                        SymbolScale = 0.35,
                    });
                    features.Add(clickDot);
                    // Track midpoint for click detection (T3)
                    _tracerouteSegmentHits[layerKey].Add(new SegmentHitTarget(midPt, fromId, toId, segSnr, segKind));
                }
                lastKnownPoint = mTo;
            }
            else if (hasFrom && !hasTo)
            {
                var ptFrom = SphericalMercator.FromLonLat(fromPos.Lon, fromPos.Lat);
                var start  = new MPoint(ptFrom.x, ptFrom.y);
                features.AddRange(MakeDashedLine(start, null, "?", color));
                lastKnownPoint = start;
            }
            else if (!hasFrom && hasTo)
            {
                var ptTo = SphericalMercator.FromLonLat(toPos.Lon, toPos.Lat);
                var end  = new MPoint(ptTo.x, ptTo.y);
                features.AddRange(MakeDashedLine(lastKnownPoint, end, "?", color));
                lastKnownPoint = end;
            }
            else
            {
                if (lastKnownPoint != null)
                    features.AddRange(MakeDashedLine(lastKnownPoint, null, "?", color));
            }
        }

        // Dots + labels for each hop with known position
        var dotColor = new Mapsui.Styles.Color(color.R, color.G, color.B, 200);
        var bgColor  = new Mapsui.Styles.Color(color.R, color.G, color.B, 160);
        foreach (var nodeId in orderedIds)
        {
            if (!positions.TryGetValue(nodeId, out var pos)) continue;
            var pt = SphericalMercator.FromLonLat(pos.Lon, pos.Lat);
            var mpt = new MPoint(pt.x, pt.y);

            string label = nodeId == _myNodeId ? Loc("StrMe") : $"!{nodeId:x4}";
            if (nodeNames.TryGetValue(nodeId, out var nm)) label = nm;

            var pin = new PointFeature(mpt);
            pin.Styles.Add(new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                Fill = new Mapsui.Styles.Brush(dotColor),
                Outline = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 1),
                SymbolScale = 0.2,
            });
            pin.Styles.Add(new LabelStyle
            {
                Text = label,
                ForeColor = Theme.Map(DataColors.MapLabelText),
                BackColor = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapLabelHalo)),
                HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Left,
                VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Center,
                Offset = new Offset(8, 0),
                Font = new Mapsui.Styles.Font { FontFamily = "Segoe UI Emoji", Size = 9 },
            });
            features.Add(pin);
        }

        var traceLayer = new MemoryLayer($"Traceroute_{layerKey}") { Features = features, Style = null };
        _tracerouteLayers[layerKey] = traceLayer;
        _tracerouteNames[layerKey] = displayName;
        _tracerouteColors[layerKey] = color;
        _map?.Layers.Add(traceLayer);
        UpdateTracerouteLegend();

        if (zoomToFit)
        {
            MainTabs.SelectedIndex = 3;
            var allPts = orderedIds
                .Where(id => positions.ContainsKey(id))
                .Select(id => { var p = SphericalMercator.FromLonLat(positions[id].Lon, positions[id].Lat); return new MPoint(p.x, p.y); })
                .ToList();

            if (allPts.Count >= 2)
            {
                double minX = allPts.Min(p => p.X), maxX = allPts.Max(p => p.X);
                double minY = allPts.Min(p => p.Y), maxY = allPts.Max(p => p.Y);
                var center = new MPoint((minX + maxX) / 2, (minY + maxY) / 2);
                double extent = Math.Max(maxX - minX, maxY - minY);
                _map?.Navigator.CenterOnAndZoomTo(center, Math.Max(extent * 1.4 / 800.0, 10.0));
            }
            else if (allPts.Count == 1)
                _map?.Navigator.CenterOnAndZoomTo(allPts[0], 10.0);

            // Vector map: fit to the route's lon/lat bounds
            if (UseVectorMap)
            {
                var geo = orderedIds.Where(id => positions.ContainsKey(id)).Select(id => positions[id]).ToList();
                if (geo.Count >= 1)
                {
                    var ci = System.Globalization.CultureInfo.InvariantCulture;
                    double w = geo.Min(p => p.Lon), e = geo.Max(p => p.Lon);
                    double s = geo.Min(p => p.Lat), n = geo.Max(p => p.Lat);
                    ExecVectorScript($"fitBounds({w.ToString(ci)}, {s.ToString(ci)}, {e.ToString(ci)}, {n.ToString(ci)})");
                }
            }

            Services.Logger.Info($"Traceroute plotted [{layerKey}] for {displayName}: {allPts.Count} known positions");
        }

        MapControl.Refresh();
        PushTracerouteToVectorMap(result, positions, nodeNames, color, layerKey);
    }

    /// <summary>Mirrors DrawTracerouteLayer() onto the vector map: colored segments with
    /// direction arrows, MQTT zigzag ("Blitz"), dashed unknown-route bridges with "?"
    /// markers, clickable midpoint dots and labeled hop dots.</summary>
    private void PushTracerouteToVectorMap(
        TracerouteResult result,
        Dictionary<uint, (double Lat, double Lon)> positions,
        Dictionary<uint, string> nodeNames,
        Mapsui.Styles.Color color,
        string layerKey)
    {
        try
        {
            var orderedIds = new List<uint> { result.SourceNodeId == 0 ? _myNodeId : result.SourceNodeId };
            orderedIds.AddRange(result.RouteForward);
            orderedIds.Add(result.DestinationNodeId);

            var features = new List<object>();
            var colorCss = CssColor(color);
            (double Lat, double Lon)? lastKnown = null;

            void AddUnknownMarker(double lon, double lat) =>
                features.Add(PointFeatureGeo(lon, lat, new { label = "?", radius = 4, color = CssColor(Theme.Map(DataColors.TraceUnknownLabelBack)) }));

            void AddDashedBridge((double Lat, double Lon) from, (double Lat, double Lon) to)
            {
                features.Add(LineFeature(from.Lon, from.Lat, to.Lon, to.Lat,
                    new { dash = 1, color = colorCss, width = 2.0 }));
                AddUnknownMarker(to.Lon, to.Lat);
            }

            for (int i = 0; i < orderedIds.Count - 1; i++)
            {
                uint fromId = orderedIds[i];
                uint toId = orderedIds[i + 1];
                bool hasFrom = positions.TryGetValue(fromId, out var fromPos);
                bool hasTo = positions.TryGetValue(toId, out var toPos);

                // Per-segment honesty (see raster variant): lightning only where the reading looks like
                // a reception without radio, grey where there is no reading at all.
                var segKind = result.SnrTowards.Count > i ? TracerouteResult.SegmentKind(result.SnrTowards[i]) : TraceSegmentKind.Rf;
                bool isMqtt = segKind == TraceSegmentKind.MqttSuspected;
                bool isUnknownSeg = segKind == TraceSegmentKind.Unknown;
                float? segSnr = (segKind == TraceSegmentKind.Rf && result.SnrTowards.Count > i) ? result.SnrTowards[i] / 4f : null;

                if (hasFrom && hasTo)
                {
                    if (isMqtt)
                    {
                        // Zigzag "Blitz" polyline like the raster map (built in Mercator, converted back)
                        var mFrom = SphericalMercator.FromLonLat(fromPos.Lon, fromPos.Lat);
                        var mTo = SphericalMercator.FromLonLat(toPos.Lon, toPos.Lat);
                        var zig = BuildMqttZigzag(new MPoint(mFrom.x, mFrom.y), new MPoint(mTo.x, mTo.y))
                            .Select(c => { var ll = SphericalMercator.ToLonLat(c.X, c.Y); return new[] { ll.lon, ll.lat }; })
                            .ToList();
                        features.Add(LineFeatureCoords(zig, new { outline = 1, color = CssColor(Theme.Map(DataColors.TraceMqttCasing)), width = 4.5 }));
                        features.Add(LineFeatureCoords(zig, new { color = DataColors.Hex(DataColors.TraceMqttHop), width = 2.5 }));
                    }
                    else
                    {
                        features.Add(LineFeature(fromPos.Lon, fromPos.Lat, toPos.Lon, toPos.Lat,
                            new { color = isUnknownSeg ? DataColors.Hex(DataColors.TraceUnknownHop) : colorCss, width = 2.5 }));
                    }

                    // Clickable midpoint dot -> SNR popup; direction arrow on RF segments
                    var midProps = new Dictionary<string, object?>
                    {
                        ["click"] = 1,
                        ["fromId"] = fromId,
                        ["toId"] = toId,
                        ["mqtt"] = isMqtt ? 1 : 0,
                        ["unknown"] = isUnknownSeg ? 1 : 0,
                        ["color"] = isMqtt ? CssColor(Theme.Map(DataColors.TraceMqttHopDot)) : CssColor(new Mapsui.Styles.Color(color.R, color.G, color.B, 160)),
                        ["radius"] = 6
                    };
                    if (segSnr.HasValue) midProps["snr"] = segSnr.Value;
                    if (!isMqtt)
                    {
                        midProps["bearing"] = Math.Round(BearingDeg(fromPos.Lat, fromPos.Lon, toPos.Lat, toPos.Lon), 1);
                        midProps["iconSize"] = 0.55;
                    }
                    features.Add(PointFeatureGeo((fromPos.Lon + toPos.Lon) / 2, (fromPos.Lat + toPos.Lat) / 2, midProps));
                    lastKnown = toPos;
                }
                else if (hasFrom && !hasTo)
                {
                    // Destination position unknown: "?" marker at the known end
                    AddUnknownMarker(fromPos.Lon, fromPos.Lat);
                    lastKnown = fromPos;
                }
                else if (!hasFrom && hasTo)
                {
                    // Bridge the unknown gap with a dashed line from the last known position
                    if (lastKnown.HasValue) AddDashedBridge(lastKnown.Value, toPos);
                    else AddUnknownMarker(toPos.Lon, toPos.Lat);
                    lastKnown = toPos;
                }
            }

            // Hop dots + labels
            var dotCss = CssColor(new Mapsui.Styles.Color(color.R, color.G, color.B, 200));
            foreach (var nodeId in orderedIds.Distinct())
            {
                if (!positions.TryGetValue(nodeId, out var pos)) continue;
                string label = nodeId == _myNodeId ? Loc("StrMe") : $"!{nodeId:x4}";
                if (nodeNames.TryGetValue(nodeId, out var nm)) label = nm;
                features.Add(PointFeatureGeo(pos.Lon, pos.Lat, new { color = dotCss, radius = 4, label }));
            }

            if (features.Count == 0) RemoveVectorLines(layerKey);
            else PushVectorLines(layerKey, FeatureCollection(features));
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[VectorMap] traceroute push error: {ex.Message}");
        }
    }

    private void SaveTracerouteToFile(
        TracerouteResult result,
        string destName,
        Dictionary<uint, (double Lat, double Lon)> positions,
        Dictionary<uint, string> nodeNames)
    {
        try
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "traceroutes");
            Directory.CreateDirectory(folder);

            // Collect all node IDs in this route
            var allIds = new HashSet<uint> { result.SourceNodeId == 0 ? _myNodeId : result.SourceNodeId, result.DestinationNodeId };
            foreach (var id in result.RouteForward) allIds.Add(id);
            foreach (var id in result.RouteBack)   allIds.Add(id);

            var saveData = new TracerouteSaveData
            {
                Result = result,
                DestinationName = destName,
                Nodes = allIds.Select(id => new TracerouteSaveData.NodeEntry
                {
                    NodeId = id,
                    Name   = nodeNames.TryGetValue(id, out var n) ? n : $"!{id:x8}",
                    Lat    = positions.TryGetValue(id, out var p) ? p.Lat : null,
                    Lon    = positions.TryGetValue(id, out var p2) ? p2.Lon : null,
                }).ToList(),
            };

            string ts = result.ReceivedAt.ToString("yyyyMMdd_HHmmss");
            string file = Path.Combine(folder, $"traceroute_!{result.DestinationNodeId:x8}_{ts}.json");
            string json = JsonSerializer.Serialize(saveData, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(file, json);
            Services.Logger.Info($"Traceroute saved: {Path.GetFileName(file)}");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Error saving traceroute: {ex.Message}");
        }
    }

    private void MapLoadTraceroute_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc("StrTrLoadTitle"),
            Filter = Loc("StrTrFileFilter"),
            InitialDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "traceroutes"),
            Multiselect = true,
        };

        if (dlg.ShowDialog() != true) return;

        foreach (var file in dlg.FileNames)
        {
            try
            {
                string json = File.ReadAllText(file);
                var saveData = JsonSerializer.Deserialize<TracerouteSaveData>(json);
                if (saveData?.Result == null) continue;

                // Use filename (without extension) as the unique layer key so multiple
                // saves for the same destination can coexist on the map.
                string layerKey = Path.GetFileNameWithoutExtension(file);
                string ts = saveData.Result.ReceivedAt.ToString("dd.MM HH:mm");
                string displayName = $"{saveData.DestinationName} ({ts})";

                var positions = saveData.GetPositionsDict();
                var nodeNames = saveData.GetNamesDict();

                // Each loaded file always gets its own fresh color from the palette
                var color = TracerouteColorPalette[_tracerouteColorIndex % TracerouteColorPalette.Length];
                _tracerouteColorIndex++;

                DrawTracerouteLayer(saveData.Result, displayName, positions, nodeNames, color, layerKey, zoomToFit: true);
                Services.Logger.Info($"Traceroute loaded: {Path.GetFileName(file)}");
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Error loading traceroute {Path.GetFileName(file)}: {ex.Message}");
                MessageBox.Show(string.Format(Loc("StrTrLoadError"), ex.Message), Loc("StrTrLoadTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void MapLoadTracerouteFromDb_Click(object sender, RoutedEventArgs e)
    {
        if (_db == null) { MessageBox.Show(Loc("StrDbUnavailable"), Loc("StrTrFromDbTitle"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        int days = 7;
        if (TracerouteAgeFilterCombo.SelectedItem is System.Windows.Controls.ComboBoxItem ci && int.TryParse(ci.Tag?.ToString(), out var d))
            days = d;

        var traceroutes = _db.GetRecentTracerouteResults(days);
        if (traceroutes.Count == 0) { MessageBox.Show(string.Format(Loc("StrTrNoneInDays"), days == 0 ? "8" : days.ToString()), Loc("StrTrFromDbTitle"), MessageBoxButton.OK, MessageBoxImage.Information); return; }

        // T5: node-pair deduplication (only keep newest per A↔B pair)
        bool dedupe = TracerouteDedupeCheckBox?.IsChecked == true;
        if (dedupe)
        {
            var seen = new HashSet<string>();
            var deduped = new List<Models.TracerouteResult>();
            foreach (var tr in traceroutes) // already ordered newest-first
            {
                uint a = Math.Min(tr.SourceNodeId, tr.DestinationNodeId);
                uint b = Math.Max(tr.SourceNodeId, tr.DestinationNodeId);
                string key = $"{a}_{b}";
                if (seen.Add(key)) deduped.Add(tr);
            }
            traceroutes = deduped;
        }

        // Build position + name lookup from known nodes
        var positions = _nodes
            .Where(n => n.Latitude.HasValue && n.Longitude.HasValue)
            .ToDictionary(n => n.NodeId, n => (Lat: n.Latitude!.Value, Lon: n.Longitude!.Value));
        var nodeNames = _nodes.ToDictionary(n => n.NodeId, n => string.IsNullOrEmpty(n.ShortName) ? $"!{n.NodeId:x4}" : n.ShortName);

        int drawn = 0;
        foreach (var tr in traceroutes)
        {
            string layerKey = $"db_{tr.RequestId}_{tr.SourceNodeId:x}_{tr.DestinationNodeId:x}";
            if (_tracerouteLayers.ContainsKey(layerKey)) continue; // already on map

            var color = TracerouteColorPalette[_tracerouteColorIndex % TracerouteColorPalette.Length];
            _tracerouteColorIndex++;
            string ts = tr.ReceivedAt.ToString("dd.MM HH:mm");
            string destName = nodeNames.TryGetValue(tr.DestinationNodeId, out var dn) ? dn : $"!{tr.DestinationNodeId:x4}";
            DrawTracerouteLayer(tr, $"{destName} ({ts})", positions, nodeNames, color, layerKey, zoomToFit: false);
            drawn++;
        }

        if (drawn == 0)
            MapStatusText.Text = Loc("StrTrAllOnMap");
        else
        {
            MainTabs.SelectedIndex = 3;
            MapStatusText.Text = string.Format(Loc("StrTrLoadedFromDb"), drawn, days);
        }
    }

    /// <summary>
    /// Simulates a dashed line between two map points (or a "?" marker if toPoint is null).
    /// Draws alternating short LineString segments using the traceroute's assigned color.
    /// </summary>
    private static List<IFeature> MakeDashedLine(MPoint? fromPoint, MPoint? toPoint, string unknownLabel, Mapsui.Styles.Color? color = null)
    {
        var result = new List<IFeature>();
        var dashColor = color ?? Theme.Map(DataColors.TraceFallback);

        if (fromPoint == null)
        {
            if (toPoint != null) result.Add(MakeUnknownMarker(toPoint, unknownLabel));
            return result;
        }

        if (toPoint == null)
        {
            // No destination: just put a "?" marker at the known end
            result.Add(MakeUnknownMarker(fromPoint, unknownLabel));
            return result;
        }

        // Draw dashed line: split into N segments, draw even ones, skip odd ones
        const int steps = 16; // 8 dashes + 8 gaps
        double dx = toPoint.X - fromPoint.X;
        double dy = toPoint.Y - fromPoint.Y;

        for (int s = 0; s < steps; s += 2) // only even = dash, skip odd = gap
        {
            double t0 = (double)s / steps;
            double t1 = (double)(s + 1) / steps;
            var p0 = new Coordinate(fromPoint.X + dx * t0, fromPoint.Y + dy * t0);
            var p1 = new Coordinate(fromPoint.X + dx * t1, fromPoint.Y + dy * t1);
            var seg = new GeometryFeature(new NetTopologySuite.Geometries.LineString(new[] { p0, p1 }));
            seg.Styles.Add(new VectorStyle { Line = new Mapsui.Styles.Pen(dashColor, 2.0), Fill = null });
            result.Add(seg);
        }

        // "?" marker at the destination end
        result.Add(MakeUnknownMarker(toPoint, unknownLabel));
        return result;
    }

    private void ClearTracerouteFromMap(string layerKey)
    {
        RemoveVectorLines(layerKey);
        if (_tracerouteLayers.TryGetValue(layerKey, out var layer))
        {
            _map?.Layers.Remove(layer);
            _tracerouteLayers.Remove(layerKey);
            _tracerouteNames.Remove(layerKey);
            _tracerouteSegmentHits.Remove(layerKey);
            // Keep color in _tracerouteColors so re-plotting reuses the same color
            MapControl.Refresh();
            UpdateTracerouteLegend();
            Services.Logger.Info($"Traceroute layer cleared: {layerKey}");
        }
    }

    /// <summary>Called by TracerouteWindow's ClearFromMapRequested (passes uint destId).</summary>
    private void ClearLiveTracerouteFromMap(uint destinationNodeId)
        => ClearTracerouteFromMap($"live_{destinationNodeId:x8}");

    private void ClearAllTraceroutes_Click(object sender, RoutedEventArgs e)
    {
        foreach (var key in _tracerouteLayers.Keys.ToList())
            ClearTracerouteFromMap(key);
    }

    // ── Node position triangulation from RF-link neighbors ────────────────────

    // Expert link-budget parameters remembered per node for this session (dialog prefills):
    // TX power (dBm), antenna gain (dBi), antenna height above ground (m), and whether
    // the node's position is EXACTLY known (overrides the reported precision_bits blur)
    private static readonly Dictionary<uint, (double Tx, double Ant, double H, bool Exact)> _expertTxCache = new();

    private static bool TryParseNum(string s, out double v) =>
        double.TryParse(s.Replace(',', '.'), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out v);

    // Exactly-known node positions picked by hand on the map (session cache)
    private static readonly Dictionary<uint, (double Lat, double Lon)> _exactPosCache = new();

    /// <summary>Expert-mode dialog: one row per node — the TARGET plus every anchor
    /// neighbor whose link gets analyzed — asking TX power (hardware preset,
    /// overridable), antenna gain (default 1 dBi), antenna height above ground
    /// (default 2.5 m, feeds the terrain/Fresnel analysis) and whether the position
    /// is EXACTLY known (ignores the reported precision_bits blur). The 📍 button
    /// opens a small modal MAP POPUP to mark/verify the position by hand — the dialog
    /// stays open; picked coordinates land in <paramref name="exactPos"/>.
    /// Null on cancel.</summary>
    private Dictionary<uint, (double Tx, double Ant, double H, bool Exact)>? AskExpertLinkBudgets(
        NodeInfo target, List<uint> anchorIds, Dictionary<uint, (double Lat, double Lon)> exactPos)
    {
        var ci = System.Globalization.CultureInfo.CurrentCulture;
        var nodeById = _allNodes.ToDictionary(n => n.NodeId, n => n);

        // Positions picked in earlier runs of this session prefill the dialog
        foreach (var id in anchorIds.Append(target.NodeId))
            if (_exactPosCache.TryGetValue(id, out var p))
                exactPos[id] = p;

        var dlg = new Window
        {
            Title = Loc("StrTriExpertTitle"),
            Width = 900,
            MinWidth = 760,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 760,
            Owner = this,
            ResizeMode = ResizeMode.CanResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var outer = new StackPanel { Margin = new Thickness(16) };
        outer.Children.Add(new TextBlock
        {
            Text = Loc("StrTriExpertIntro"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        });

        var rowsPanel = new StackPanel();
        var boxes = new Dictionary<uint, (TextBox Tx, TextBox Ant, TextBox H, CheckBox Exact, Action RefreshPick)>();

        static Grid MakeRowGrid()
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // name
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });  // TX
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });  // dBm
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });  // antenna
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });  // dBi
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });  // height
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });  // m
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });  // exact checkbox
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });  // pick button
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });  // watts
            return grid;
        }

        // Column header row
        var header = MakeRowGrid();
        void AddHeader(string resKey, int col, int span = 2)
        {
            var tb = new TextBlock { FontSize = 11, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis };
            tb.SetResourceReference(TextBlock.TextProperty, resKey);
            Grid.SetColumn(tb, col);
            Grid.SetColumnSpan(tb, span);
            header.Children.Add(tb);
        }
        AddHeader("StrTriExpertColTx", 1);
        AddHeader("StrTriExpertColAnt", 3);
        AddHeader("StrTriExpertColH", 5);
        AddHeader("StrTriExpertColExact", 7);
        rowsPanel.Children.Add(header);

        void AddRow(uint id, string name, string? hw, bool isTarget)
        {
            bool hasCached = _expertTxCache.TryGetValue(id, out var cached);
            double presetTx  = hasCached ? cached.Tx  : Services.TriangulationService.TxPresetDbm(hw);
            double presetAnt = hasCached ? cached.Ant : Services.TriangulationService.ReferenceAntennaDbi;
            double presetH   = hasCached ? cached.H   : Services.TriangulationService.DefaultAntennaHeightM;
            bool presetExact = hasCached && cached.Exact;

            var grid = MakeRowGrid();

            var nameText = new TextBlock
            {
                Text = $"{name}  ·  {(string.IsNullOrEmpty(hw) ? "?" : hw)}",
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = isTarget ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 8, 0),
            };
            Grid.SetColumn(nameText, 0);
            grid.Children.Add(nameText);

            // MinWidth 0 on all boxes: ModernWPF's TextBox style defaults to MinWidth 64,
            // which overflowed and clipped inside these fixed columns.
            var txBox = new TextBox { Text = presetTx.ToString("0.#", ci), MinWidth = 0 };
            Grid.SetColumn(txBox, 1);
            grid.Children.Add(txBox);
            var dbmLbl = new TextBlock { Text = "dBm", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), Opacity = 0.65 };
            Grid.SetColumn(dbmLbl, 2);
            grid.Children.Add(dbmLbl);

            var antBox = new TextBox { Text = presetAnt.ToString("0.#", ci), MinWidth = 0 };
            Grid.SetColumn(antBox, 3);
            grid.Children.Add(antBox);
            var dbiLbl = new TextBlock { Text = "dBi", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), Opacity = 0.65 };
            Grid.SetColumn(dbiLbl, 4);
            grid.Children.Add(dbiLbl);

            // Antenna height above ground — feeds the terrain/Fresnel path analysis
            var hBox = new TextBox { Text = presetH.ToString("0.#", ci), MinWidth = 0, ToolTip = Loc("StrTriExpertHeightTip") };
            Grid.SetColumn(hBox, 5);
            grid.Children.Add(hBox);
            var mLbl = new TextBlock { Text = Loc("StrTriExpertHeightUnit"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), Opacity = 0.65 };
            Grid.SetColumn(mLbl, 6);
            grid.Children.Add(mLbl);

            // "Position exactly known": overrides the reported precision_bits blur;
            // the 📍 button lets the user mark/verify the position in a small map popup.
            // MinWidth 0: ModernWPF's CheckBox style defaults to MinWidth 120, which
            // clipped the glyph box completely inside this narrow column.
            var exactCb = new CheckBox
            {
                IsChecked = presetExact || exactPos.ContainsKey(id),
                MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                ToolTip = Loc("StrTriExpertExactTip"),
            };
            Grid.SetColumn(exactCb, 7);
            grid.Children.Add(exactCb);

            var pickBtn = new Button
            {
                Content = "📍",
                FontSize = 12,
                Padding = new Thickness(2, 0, 2, 0),
                Margin = new Thickness(2, 0, 2, 0),
            };
            void RefreshPick()
            {
                bool has = exactPos.ContainsKey(id);
                pickBtn.ToolTip = has && exactPos.TryGetValue(id, out var pp)
                    ? $"{pp.Lat.ToString("0.00000", ci)}, {pp.Lon.ToString("0.00000", ci)}"
                    : Loc("StrTriExpertPickTip");
                pickBtn.FontWeight = has ? FontWeights.Bold : FontWeights.Normal;
                pickBtn.Opacity = has ? 1.0 : 0.7;
            }
            pickBtn.Click += (_, _) =>
            {
                // Reference marker = best currently known position of this node
                (double Lat, double Lon)? reference = exactPos.TryGetValue(id, out var cur) ? cur
                    : nodeById.TryGetValue(id, out var nn) && nn is { Latitude: not null, Longitude: not null }
                        ? (nn.Latitude.Value, nn.Longitude.Value)
                    : id == _myNodeId && (OwnLat != 0 || OwnLon != 0)
                        ? (OwnLat, OwnLon)
                    : null;
                var center = reference ?? (OwnLat, OwnLon);
                var pick = new MapPickWindow(CreateRasterTileSource(), center.Lat, center.Lon,
                    string.Format(Loc("StrTriPickHint"), name), reference) { Owner = dlg };
                if (pick.ShowDialog() == true)
                {
                    exactPos[id] = pick.Picked;
                    _exactPosCache[id] = pick.Picked;
                    exactCb.IsChecked = true;
                }
                RefreshPick();
            };
            exactCb.Unchecked += (_, _) =>
            {
                exactPos.Remove(id);
                _exactPosCache.Remove(id);
                RefreshPick();
            };
            Grid.SetColumn(pickBtn, 8);
            grid.Children.Add(pickBtn);
            RefreshPick();

            var wattsHint = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.55, FontSize = 11 };
            Grid.SetColumn(wattsHint, 9);
            grid.Children.Add(wattsHint);
            void UpdateWatts() => wattsHint.Text = TryParseNum(txBox.Text, out var d)
                ? string.Format(Loc("StrTriExpertWatts"), Services.TriangulationService.DbmToWatts(d).ToString("0.###", ci))
                : "";
            txBox.TextChanged += (_, _) => UpdateWatts();
            UpdateWatts();

            rowsPanel.Children.Add(grid);
            boxes[id] = (txBox, antBox, hBox, exactCb, RefreshPick);
        }

        // Target first (bold), then all anchor neighbors
        rowsPanel.Children.Add(new TextBlock { Text = Loc("StrTriExpertTarget"), FontSize = 11, Opacity = 0.65, Margin = new Thickness(0, 0, 0, 2) });
        AddRow(target.NodeId, target.Name, target.HardwareModel, isTarget: true);
        rowsPanel.Children.Add(new TextBlock { Text = Loc("StrTriExpertAnchors"), FontSize = 11, Opacity = 0.65, Margin = new Thickness(0, 10, 0, 2) });
        foreach (var id in anchorIds)
        {
            nodeById.TryGetValue(id, out var n);
            string name = id == _myNodeId ? Loc("StrMe") : n?.Name ?? $"!{id:x8}";
            AddRow(id, name, n?.HardwareModel, isTarget: false);
        }

        outer.Children.Add(new ScrollViewer
        {
            Content = rowsPanel,
            MaxHeight = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        outer.Children.Add(new TextBlock
        {
            Text = Loc("StrTriExpertHint"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Opacity = 0.65,
            Margin = new Thickness(0, 10, 0, 0),
        });

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };
        var ok = new Button { Content = Loc("StrOk"), Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Loc("StrCancel"), Width = 95, IsCancel = true };
        ok.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
        btnRow.Children.Add(ok);
        btnRow.Children.Add(cancel);
        outer.Children.Add(btnRow);
        dlg.Content = outer;

        if (dlg.ShowDialog() != true) return null;

        var result = new Dictionary<uint, (double Tx, double Ant, double H, bool Exact)>();
        foreach (var (id, (txBox, antBox, hBox, exactCb, _)) in boxes)
        {
            double tx = TryParseNum(txBox.Text, out var t) ? Math.Clamp(t, 0, 40)
                : Services.TriangulationService.ReferenceTxDbm;
            double ant = TryParseNum(antBox.Text, out var a2) ? Math.Clamp(a2, -10, 20)
                : Services.TriangulationService.ReferenceAntennaDbi;
            double hgt = TryParseNum(hBox.Text, out var h2) ? Math.Clamp(h2, 0, 200)
                : Services.TriangulationService.DefaultAntennaHeightM;
            bool exact = exactCb.IsChecked == true;
            result[id] = (tx, ant, hgt, exact);
            _expertTxCache[id] = (tx, ant, hgt, exact);
            if (!exact) exactPos.Remove(id); // unchecked at OK time → no position override
        }
        return result;
    }

    /// <summary>Estimates a node's position from its RF-link neighbors (rf_links) and
    /// plots anchor circles + the estimated position on both maps. The layer registers
    /// under the traceroute legend, so it is removable like any remote traceroute.
    /// <paramref name="expertMode"/>: asks for TX power/antenna gain of the target AND
    /// every anchor neighbor — applied as link-budget deltas to the model reference
    /// (22 dBm + 1 dBi each end), direction-aware per link.</summary>
    private async void TriangulateNodeOnMap(NodeInfo targetNode, bool expertMode = false)
    {
        if (_db == null) return;
        try
        {
            var names = _allNodes.ToDictionary(n => n.NodeId, n => n.Name);
            var partners = _db.GetRfNeighbors(targetNode.NodeId, 0, names);

            // Position + per-node position error (precision_bits truncation → km radius)
            var posById = new Dictionary<uint, (double Lat, double Lon, double ErrKm)>();
            foreach (var n in _allNodes)
                if (n.Latitude.HasValue && n.Longitude.HasValue)
                    posById[n.NodeId] = (n.Latitude.Value, n.Longitude.Value,
                        Services.TriangulationService.PrecisionBitsToKm(n.PositionPrecisionBits ?? 32));
            if (!posById.ContainsKey(_myNodeId) &&
                (OwnLat != 0 || OwnLon != 0))
                posById[_myNodeId] = (OwnLat, OwnLon, 0);

            // Self-calibrate the path-loss model from links whose BOTH ends have GPS —
            // but let the user choose: early link data is survivorship-biased (only
            // working links get recorded), so the fit can be worse than the default.
            var cal = ComputePathLossCalibration(posById);
            if (cal.IsFitted)
            {
                // Recommend the fitted model only when it explains the data (R²) AND the
                // raw fit stayed inside physical bounds — a clamped fit (e.g. n stuck at
                // 1.8) is degenerate and produces absurd circles. The ENTER default
                // follows the recommendation, so a casual confirm picks the sane model.
                bool recommendFitted = cal.R2 >= 0.2 && !cal.Clamped;
                string recommendation =
                    (cal.Clamped ? Loc("StrTriModelClamped") + " " : "") +
                    Loc(recommendFitted ? "StrTriModelRecFitted" : "StrTriModelRecDefault");
                var choice = MessageBox.Show(
                    string.Format(Loc("StrTriModelMsg"),
                        cal.Samples, cal.P1Km.ToString("0.0"), cal.Exponent.ToString("0.00"),
                        cal.R2.ToString("0.00"), cal.SigmaDb.ToString("0.0"), recommendation),
                    Loc("StrTriTitle"),
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
                    recommendFitted ? MessageBoxResult.Yes : MessageBoxResult.No);
                if (choice == MessageBoxResult.Cancel) return;
                if (choice == MessageBoxResult.No)
                    cal = Services.TriangulationService.Calibration.Default;
            }

            // Anchors: positioned partners with signal evidence. SNR → pseudo-RSSI via the
            // anchor's measured noise floor (LocalStats) or −105 dBm default; for our own
            // node the directly measured RSSI wins.
            double? targetNfRaw = _db.GetLatestLocalStats(targetNode.NodeId)?.NoiseFloor;
            double targetNf = targetNfRaw ?? -105;

            // Pass 1: usable partners (position + any signal evidence). Signal values are
            // TRIMMED MEDIANS over the measurement history of the last 30 days (packet_rx
            // for our own receptions, rf_link_obs for traceroute/NeighborInfo evidence) —
            // not whatever single value was measured last; fallback to the rf_links
            // snapshot where no history exists yet.
            const int medianDays = 30;
            var usable = new List<(uint Id, string Name,
                (double Lat, double Lon, double ErrKm) Pos, float? SnrIn, float? SnrOut, int? OwnRssi)>();
            foreach (var p in partners)
            {
                if (!posById.TryGetValue(p.NeighborId, out var pos)) continue;

                float? snrIn = (float?)Services.TriangulationService.TrimmedMedian(
                    _db.GetRfLinkSnrSamples(targetNode.NodeId, p.NeighborId, _myNodeId, medianDays)) ?? p.SnrIn;
                float? snrOut = (float?)Services.TriangulationService.TrimmedMedian(
                    _db.GetRfLinkSnrSamples(p.NeighborId, targetNode.NodeId, _myNodeId, medianDays)) ?? p.SnrOut;

                int? ownRssi = null;
                if (p.NeighborId == _myNodeId)
                {
                    ownRssi = Services.TriangulationService.TrimmedMedian(
                        _db.GetDirectRssiSamples(targetNode.NodeId, medianDays)) is double med
                        ? (int)Math.Round(med) : null;
                    if (ownRssi == null)
                    {
                        var c = _db.GetDirectNeighborContact(targetNode.NodeId);
                        if (c.Rssi is int r && r != 0) ownRssi = r;
                    }
                }
                if (ownRssi == null && !snrIn.HasValue && !snrOut.HasValue) continue;
                usable.Add((p.NeighborId,
                    names.TryGetValue(p.NeighborId, out var nm) ? nm : $"!{p.NeighborId:x8}",
                    pos, snrIn, snrOut, ownRssi));
            }

            if (usable.Count < 2)
            {
                MessageBox.Show(Loc("StrTriTooFewMsg"), Loc("StrTriTitle"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Expert mode: ask for TX power + antenna gain + antenna height of the TARGET
            // and of EVERY anchor neighbor — the analyzed links run between them, so both
            // ends' budgets matter. "Position exakt" overrides the reported precision_bits
            // blur, optionally with hand-picked map coordinates (exactPos).
            // Defaults: reference values (identical to normal mode).
            var budgets = new Dictionary<uint, (double Tx, double Ant, double H, bool Exact)>();
            var exactPos = new Dictionary<uint, (double Lat, double Lon)>();
            if (expertMode)
            {
                var asked = AskExpertLinkBudgets(targetNode, usable.Select(u => u.Id).ToList(), exactPos);
                if (asked == null) return; // canceled
                budgets = asked;
            }
            (double Tx, double Ant, double H, bool Exact) BudgetOf(uint id) => budgets.TryGetValue(id, out var b)
                ? b
                : (Services.TriangulationService.ReferenceTxDbm,
                   Services.TriangulationService.ReferenceAntennaDbi,
                   Services.TriangulationService.DefaultAntennaHeightM,
                   false);
            var (tTx, tAnt, tHgt, _) = BudgetOf(targetNode.NodeId);

            // Pass 2: per-direction pseudo-RSSI, adjusted to the reference link budget.
            // SnrOut/own RSSI = the TARGET transmitted (target TX+ant, anchor rx-ant);
            // SnrIn = the ANCHOR transmitted (anchor TX+ant, target rx-ant).
            var anchors = new List<(double Lat, double Lon, double DistKm, double PosErrKm, string Name)>();
            var anchorHeights = new List<double>();  // antenna heights, parallel to anchors
            var anchorSigmaMul = new List<double>(); // evidence-quality σ multiplier, parallel
            var anchorEvid = new List<string>();     // evidence tag for the log, parallel
            foreach (var u in usable)
            {
                var (aTx, aAnt, aHgt, aExact) = BudgetOf(u.Id);
                var cands = new List<double>();
                double sigmaMul;
                string evid;
                if (u.OwnRssi is int r)
                {
                    // Directly measured RSSI — the sharpest evidence we have
                    cands.Add(Services.TriangulationService.AdjustedRssi(r, tTx, tAnt, aAnt));
                    sigmaMul = 1.0;
                    evid = "rssi";
                }
                else
                {
                    // SNR-derived pseudo-RSSI is soft evidence: SNR saturates on strong
                    // links and the noise-floor conversion may rest on the −105 default.
                    // Such circles get a wider σ, so one lying single-direction link can
                    // no longer veto the correct side of a mirror ambiguity.
                    var anchorNfRaw = _db.GetLatestLocalStats(u.Id)?.NoiseFloor;
                    bool nfDefaulted = false;
                    if (u.SnrOut.HasValue)
                    {
                        cands.Add(Services.TriangulationService.AdjustedRssi(
                            u.SnrOut.Value + (anchorNfRaw ?? -105), tTx, tAnt, aAnt));
                        nfDefaulted |= anchorNfRaw == null;
                    }
                    if (u.SnrIn.HasValue)
                    {
                        cands.Add(Services.TriangulationService.AdjustedRssi(
                            u.SnrIn.Value + targetNf, aTx, aAnt, tAnt));
                        nfDefaulted |= targetNfRaw == null;
                    }
                    bool both = u.SnrOut.HasValue && u.SnrIn.HasValue;
                    sigmaMul = both ? 1.3 : 1.7;
                    evid = both ? "snr2" : "snr1";
                    if (nfDefaulted) { sigmaMul += 0.3; evid += "+nf?"; }
                }
                if (cands.Count == 0) continue;

                // "Position exakt": hand-picked coordinates replace the reported ones,
                // and the precision_bits dead zone collapses to a point.
                var (aLat, aLon, aErr) = exactPos.TryGetValue(u.Id, out var xp)
                    ? (xp.Lat, xp.Lon, 0.0)
                    : (u.Pos.Lat, u.Pos.Lon, aExact ? 0.0 : u.Pos.ErrKm);
                anchors.Add((aLat, aLon,
                    Services.TriangulationService.SignalDistanceKm(cands.Average(), cal),
                    aErr, u.Name));
                anchorHeights.Add(aHgt);
                anchorSigmaMul.Add(sigmaMul);
                anchorEvid.Add(evid);
            }

            if (anchors.Count < 2)
            {
                MessageBox.Show(Loc("StrTriTooFewMsg"), Loc("StrTriTitle"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // If the target itself reports a (possibly deliberately truncated) position,
            // use it as a prior: distance 0 with the truncation cell as dead zone — the
            // RF anchors then only refine WITHIN the reported cell. "Position exakt"
            // (optionally hand-picked) tightens the prior to a near-point.
            bool tExact = BudgetOf(targetNode.NodeId).Exact;
            bool tPicked = exactPos.TryGetValue(targetNode.NodeId, out var tXp);
            if (tPicked || (targetNode.Latitude.HasValue && targetNode.Longitude.HasValue))
            {
                var (pLat, pLon) = tPicked
                    ? (tXp.Lat, tXp.Lon)
                    : (targetNode.Latitude!.Value, targetNode.Longitude!.Value);
                double targetErr = tExact ? 0 : Services.TriangulationService.PrecisionBitsToKm(
                    targetNode.PositionPrecisionBits ?? 32);
                anchors.Add((pLat, pLon, 0,
                    tExact ? 0.05 : Math.Max(targetErr, 0.2), Loc("StrTriReportedPos")));
                anchorHeights.Add(0); // prior is no RF link — terrain analysis skips it
                anchorSigmaMul.Add(1.0);
                anchorEvid.Add("prior");
            }

            double bandFactor = Services.TriangulationService.DistanceFactor(cal);
            var anchorList = anchors.Select((a, i) => new Services.TriangulationService.Anchor(
                a.Lat, a.Lon, a.DistKm, a.PosErrKm,
                // The reported-position prior (DistKm 0) is hard information: the node
                // IS inside that cell — RF guesses only refine within/near it.
                WeightScale: a.DistKm < 0.05 ? 5 : 1,
                // 1-σ of the distance estimate from the model's dB spread, scaled by the
                // evidence quality: residuals are normalized by it, so wide/soft circles
                // are allowed to miss proportionally.
                SigmaKm: a.DistKm < 0.05 ? 0 : (bandFactor - 1) * a.DistKm * anchorSigmaMul[i])).ToList();

            // Terrain model (DEM): load the height grid over the search region and let
            // the estimator penalize candidate cells whose paths to the anchors are
            // terrain-obstructed (Fresnel/knife-edge; antenna heights from the expert
            // dialog, default 2.5 m above ground). Degrades silently to the flat model
            // when no terrain data is available (offline without cache, out of coverage).
            Services.TriangulationService.TerrainContext? terrain = null;
            try
            {
                Services.TerrainService.Instance.OfflineMode = _currentSettings.MapMode == "offline";
                var bounds = Services.TriangulationService.SearchBounds(anchorList);
                var grid = await Services.TerrainService.Instance.LoadGridAsync(
                    bounds.MinLat, bounds.MinLon, bounds.MaxLat, bounds.MaxLon);
                if (grid != null)
                    terrain = new Services.TriangulationService.TerrainContext
                    {
                        ElevationAt = grid.ElevationAt,
                        AnchorHeightM = anchorHeights.ToArray(),
                        TargetHeightM = tHgt,
                        Exponent = cal.Exponent,
                    };
            }
            catch (Exception tex)
            {
                Services.Logger.Warn($"[Triangulation] terrain unavailable: {tex.Message}");
            }

            var est = Services.TriangulationService.Estimate(anchorList, terrain);
            DrawTriangulationLayer(targetNode, anchors, est, bandFactor);
            Services.Logger.Info($"[Triangulation] !{targetNode.NodeId:x8}: {anchors.Count} anchors → " +
                $"est {est.Lat:F5},{est.Lon:F5} ±{est.UncertaintyKm:0.0}km" +
                $"{(est.HasAlternative ? $" ALT {est.AltLat:F5},{est.AltLon:F5}" : "")} " +
                $"(model: {(cal.IsFitted ? $"self-calibrated P1km={cal.P1Km:0.0}dBm n={cal.Exponent:0.00} σ={cal.SigmaDb:0.0}dB R²={cal.R2:0.00} from {cal.Samples} links" : "default")}; " +
                $"terrain: {(terrain != null ? "DEM active" : "flat (no data)")}; " +
                $"{(expertMode ? $"expert budgets: {string.Join(", ", budgets.Select(b => $"!{b.Key:x8}={b.Value.Tx:0.#}dBm/{b.Value.Ant:0.#}dBi/{b.Value.H:0.#}m{(b.Value.Exact ? "/exact" : "")}{(exactPos.ContainsKey(b.Key) ? "/picked" : "")}"))}; " : "")}" +
                $"circles: {string.Join(", ", anchors.Select((a, i) => $"{a.Name}={a.DistKm:0.0}km[{anchorEvid[i]}]"))})");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[Triangulation] failed: {ex.Message}");
        }
    }

    /// <summary>Fits the path-loss model from rf_links whose both endpoints have a GPS
    /// position (last 30 days): each gives a (true distance, pseudo-RSSI) ground-truth
    /// pair. Falls back to the desk default when the data is too thin (see
    /// <see cref="Services.TriangulationService.FitCalibration"/>).</summary>
    private Services.TriangulationService.Calibration ComputePathLossCalibration(
        Dictionary<uint, (double Lat, double Lon, double ErrKm)> posById)
    {
        try
        {
            var samples = new List<(double DistKm, double Rssi)>();
            var noiseCache = new Dictionary<uint, double>();
            double NoiseOf(uint id)
            {
                if (!noiseCache.TryGetValue(id, out var nf))
                    noiseCache[id] = nf = _db!.GetLatestLocalStats(id)?.NoiseFloor ?? -105;
                return nf;
            }

            foreach (var (observer, neighbor, snr) in _db!.GetRfLinkSnrRows(30))
            {
                if (!posById.TryGetValue(observer, out var a) ||
                    !posById.TryGetValue(neighbor, out var b)) continue;
                // Truncated positions make unusable ground truth — calibrate on precise ones only
                if (a.ErrKm > 0.5 || b.ErrKm > 0.5) continue;
                double kx = 111.320 * Math.Cos(((a.Lat + b.Lat) / 2) * Math.PI / 180.0);
                double dx = (b.Lon - a.Lon) * kx, dy = (b.Lat - a.Lat) * 110.574;
                double distKm = Math.Sqrt(dx * dx + dy * dy);
                samples.Add((distKm, snr + NoiseOf(observer)));
            }

            return Services.TriangulationService.FitCalibration(samples);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[Triangulation] calibration failed: {ex.Message}");
            return Services.TriangulationService.Calibration.Default;
        }
    }

    private void DrawTriangulationLayer(NodeInfo target,
        List<(double Lat, double Lon, double DistKm, double PosErrKm, string Name)> anchors,
        Services.TriangulationService.EstimateResult est,
        double bandFactor)
    {
        double estLat = est.Lat, estLon = est.Lon;
        string layerKey = $"tri_{target.NodeId:x8}";
        string displayName = $"📍 {target.Name} ({Loc("StrTriLegend")})";

        if (_tracerouteLayers.TryGetValue(layerKey, out var old))
        {
            _map?.Layers.Remove(old);
            _tracerouteLayers.Remove(layerKey);
        }
        if (!_tracerouteColors.TryGetValue(layerKey, out var color))
        {
            color = TracerouteColorPalette[_tracerouteColorIndex % TracerouteColorPalette.Length];
            _tracerouteColorIndex++;
        }

        var features = new List<IFeature>();
        var vec = new List<object>();
        var ringColor = new Mapsui.Styles.Color(color.R, color.G, color.B, 170);
        var bandColor = new Mapsui.Styles.Color(color.R, color.G, color.B, 80);
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;

        // Circle around (lat,lon) with radius in km; Mercator metres stretch by 1/cos(lat)
        (Coordinate[] Coords, List<double[]> Geo) Circle(double lat, double lon, double radKm)
        {
            double radM = radKm * 1000.0 / Math.Cos(lat * Math.PI / 180.0);
            var c = SphericalMercator.FromLonLat(lon, lat);
            var coords = new Coordinate[65];
            var geo = new List<double[]>(65);
            for (int i = 0; i <= 64; i++)
            {
                double ang = i * 2 * Math.PI / 64;
                double px = c.x + radM * Math.Cos(ang), py = c.y + radM * Math.Sin(ang);
                coords[i] = new Coordinate(px, py);
                var ll = SphericalMercator.ToLonLat(px, py);
                geo.Add(new[] { ll.lon, ll.lat });
                minX = Math.Min(minX, px); maxX = Math.Max(maxX, px);
                minY = Math.Min(minY, py); maxY = Math.Max(maxY, py);
            }
            return (coords, geo);
        }

        foreach (var a in anchors)
        {
            bool isPrior = a.DistKm < 0.05; // target's own reported position cell

            if (!isPrior)
            {
                var (coords, geo) = Circle(a.Lat, a.Lon, a.DistKm);
                var ring = new GeometryFeature(new NetTopologySuite.Geometries.LineString(coords));
                ring.Styles.Add(new VectorStyle
                {
                    Line = new Mapsui.Styles.Pen(ringColor, 1.6) { PenStyle = PenStyle.Dash },
                    Fill = null,
                });
                features.Add(ring);
                vec.Add(LineFeatureCoords(geo, new { color = CssColor(ringColor), width = 1.6, dash = 1 }));
            }

            // Uncertainty band: model spread plus the anchor's own position error
            // (for the reported-position prior this IS the truncation cell)
            double bandKm = isPrior
                ? a.PosErrKm
                : a.DistKm * bandFactor + a.PosErrKm;
            if (bandKm > 0.05)
            {
                var (bandCoords, bandGeo) = Circle(a.Lat, a.Lon, bandKm);
                var band = new GeometryFeature(new NetTopologySuite.Geometries.LineString(bandCoords));
                band.Styles.Add(new VectorStyle
                {
                    Line = new Mapsui.Styles.Pen(bandColor, 1.0) { PenStyle = PenStyle.Dot },
                    Fill = null,
                });
                features.Add(band);
                vec.Add(LineFeatureCoords(bandGeo, new { color = CssColor(bandColor), width = 1.0, dash = 1 }));
            }

            // Label at the top of the main circle (or the cell for the prior)
            string lblText = isPrior
                ? $"{a.Name}: ±{a.PosErrKm:0.#} km"
                : $"{a.Name}: {a.DistKm:0.#} km" + (a.PosErrKm >= 0.5 ? $" (±{a.PosErrKm:0.#})" : "");
            double lblRadKm = isPrior ? a.PosErrKm : a.DistKm;
            double radMMain = lblRadKm * 1000.0 / Math.Cos(a.Lat * Math.PI / 180.0);
            var cm = SphericalMercator.FromLonLat(a.Lon, a.Lat);
            var lbl = new PointFeature(new MPoint(cm.x, cm.y + radMMain));
            lbl.Styles.Add(new LabelStyle
            {
                Text = lblText,
                ForeColor = new Mapsui.Styles.Color(color.R, color.G, color.B, 255),
                BackColor = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapLabelHalo)),
                Font = new Mapsui.Styles.Font { FontFamily = "Segoe UI", Size = 9 },
                HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
                VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Bottom,
            });
            features.Add(lbl);
            var top = SphericalMercator.ToLonLat(cm.x, cm.y + radMMain);
            vec.Add(PointFeatureGeo(top.lon, top.lat,
                new { color = CssColor(ringColor), radius = 2, label = lblText }));
        }

        // ── Target visuals — deliberately distinct from the HF anchor circles ──
        // Anchors: thin dashed/dotted rings in the layer color. Target: SOLID, thicker
        // outline with fill for the uncertainty region, and a TRIANGLE marker for the
        // estimate so it can't be confused with node pins or anchor circles.

        // Uncertainty region around the estimate (from the cost-landscape scan) — with
        // one-sided anchor geometry this grows large and shows how little the data pins
        // the position down.
        {
            var (uCoords, uGeo) = Circle(estLat, estLon, est.UncertaintyKm);
            var uPoly = new GeometryFeature(new NetTopologySuite.Geometries.Polygon(
                new NetTopologySuite.Geometries.LinearRing(uCoords)));
            uPoly.Styles.Add(new VectorStyle
            {
                Line = new Mapsui.Styles.Pen(new Mapsui.Styles.Color(color.R, color.G, color.B, 230), 2.6),
                Fill = new Mapsui.Styles.Brush(new Mapsui.Styles.Color(color.R, color.G, color.B, 28)),
            });
            features.Add(uPoly);
            // Vector map: filled polygon + solid outline (anchors are dashed → distinct)
            vec.Add(PolygonFeatureGeo(uGeo,
                new { fill = CssColor(new Mapsui.Styles.Color(color.R, color.G, color.B, 255)), fillOpacity = 0.11 }));
            vec.Add(LineFeatureCoords(uGeo,
                new { color = CssColor(new Mapsui.Styles.Color(color.R, color.G, color.B, 230)), width = 2.6 }));
        }

        // Estimated position: large triangle + white halo + bold label
        var e = SphericalMercator.FromLonLat(estLon, estLat);
        var estMarker = new PointFeature(new MPoint(e.x, e.y));
        estMarker.Styles.Add(new SymbolStyle
        {
            SymbolType = SymbolType.Triangle,
            Fill = new Mapsui.Styles.Brush(new Mapsui.Styles.Color(color.R, color.G, color.B, 255)),
            Outline = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 2.5),
            SymbolScale = 1.0,
        });
        string estLabel = $"📍 ~{target.Name} (±{est.UncertaintyKm:0.#} km)";
        estMarker.Styles.Add(new LabelStyle
        {
            Text = estLabel,
            ForeColor = Theme.Map(DataColors.MapLabelText),
            BackColor = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapLabelHaloStrong)),
            Font = new Mapsui.Styles.Font { FontFamily = "Segoe UI Emoji", Size = 11, Bold = true },
            HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
            VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Top,
            Offset = new Offset(0, 16),
        });
        features.Add(estMarker);
        // Vector map: the tintable SDF arrow icon pointing north = triangle marker
        vec.Add(PointFeatureGeo(estLon, estLat, new
        {
            color = CssColor(new Mapsui.Styles.Color(color.R, color.G, color.B, 255)),
            bearing = 0.0,
            iconSize = 1.25,
            label = estLabel,
        }));

        // Ambiguous solution? Show the alternative candidate too (smaller triangle,
        // semi-transparent)
        if (est.HasAlternative)
        {
            var ae = SphericalMercator.FromLonLat(est.AltLon!.Value, est.AltLat!.Value);
            minX = Math.Min(minX, ae.x); maxX = Math.Max(maxX, ae.x);
            minY = Math.Min(minY, ae.y); maxY = Math.Max(maxY, ae.y);
            var altMarker = new PointFeature(new MPoint(ae.x, ae.y));
            altMarker.Styles.Add(new SymbolStyle
            {
                SymbolType = SymbolType.Triangle,
                Fill = new Mapsui.Styles.Brush(new Mapsui.Styles.Color(color.R, color.G, color.B, 150)),
                Outline = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 1.5),
                SymbolScale = 0.7,
            });
            string altLabel = $"📍 {target.Name}? ({Loc("StrTriAltLabel")})";
            altMarker.Styles.Add(new LabelStyle
            {
                Text = altLabel,
                ForeColor = Theme.Map(DataColors.MapLabelTextSoft),
                BackColor = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapLabelHalo)),
                Font = new Mapsui.Styles.Font { FontFamily = "Segoe UI Emoji", Size = 9 },
                HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
                VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Top,
                Offset = new Offset(0, 12),
            });
            features.Add(altMarker);
            vec.Add(PointFeatureGeo(est.AltLon.Value, est.AltLat.Value, new
            {
                color = CssColor(new Mapsui.Styles.Color(color.R, color.G, color.B, 150)),
                bearing = 0.0,
                iconSize = 0.8,
                label = altLabel,
            }));
        }

        var layer = new MemoryLayer($"Triangulation_{layerKey}") { Features = features, Style = null };
        _tracerouteLayers[layerKey] = layer;
        _tracerouteNames[layerKey] = displayName;
        _tracerouteColors[layerKey] = color;
        _map?.Layers.Add(layer);
        UpdateTracerouteLegend();
        PushVectorLines(layerKey, FeatureCollection(vec));

        // Switch to the map tab and fit the circles into view
        MainTabs.SelectedIndex = 3;
        var center = new MPoint((minX + maxX) / 2, (minY + maxY) / 2);
        double extent = Math.Max(maxX - minX, maxY - minY);
        _map?.Navigator.CenterOnAndZoomTo(center, Math.Max(extent * 1.3 / 800.0, 10.0));
        if (UseVectorMap)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sw = SphericalMercator.ToLonLat(minX, minY);
            var ne = SphericalMercator.ToLonLat(maxX, maxY);
            ExecVectorScript($"fitBounds({sw.lon.ToString(ci)}, {sw.lat.ToString(ci)}, {ne.lon.ToString(ci)}, {ne.lat.ToString(ci)})");
        }
        MapControl.Refresh();
    }

    private void MapLegendClose_Click(object sender, RoutedEventArgs e)
    {
        MapLegendBtn.IsChecked = false;     // releases the button; MapLegendBtn_Toggled hides the legend
    }

    private void UpdateTracerouteLegend()
    {
        // The traceroutes on the map: here in the Traceroutes popup with a button to remove each; the
        // legend names their colours (UpdateMapLegend).
        TracerouteLegendItems.Items.Clear();
        bool any = _tracerouteLayers.Count > 0;
        TracerouteNoneText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        TracerouteClearAllBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        UpdateMapLegend();
        if (!any) return;

        foreach (var kv in _tracerouteLayers)
        {
            string layerKey = kv.Key;
            string name = _tracerouteNames.TryGetValue(layerKey, out var n) ? n : layerKey;
            bool isLive = layerKey.StartsWith("live_");

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };

            // Colored dot matching the traceroute line color
            var mc = _tracerouteColors.TryGetValue(layerKey, out var tc)
                ? DataColors.FromMap(tc)
                : DataColors.TraceFallback;
            row.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10,
                Fill = new SolidColorBrush(mc),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });

            // Live indicator
            if (isLive)
                row.Children.Add(new TextBlock
                {
                    Text = "📡",
                    FontSize = 10,
                    Margin = new Thickness(0, 0, 3, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });

            // Display name (includes timestamp for loaded routes)
            var nameText = new TextBlock
            {
                Text = name,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 160,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            nameText.SetResourceReference(TextBlock.ForegroundProperty, Theme.Text);
            row.Children.Add(nameText);

            // Clear button
            var clearBtn = new Button
            {
                Content = "✕",
                FontSize = 10,
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(8, 0, 0, 0),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = Loc("StrTrLegendRemoveTip"),
            };
            clearBtn.SetResourceReference(Control.BackgroundProperty, Theme.AlertSoft);
            clearBtn.SetResourceReference(Control.ForegroundProperty, Theme.Text);
            string capturedKey = layerKey;
            clearBtn.Click += (_, _) => ClearTracerouteFromMap(capturedKey);
            row.Children.Add(clearBtn);

            TracerouteLegendItems.Items.Add(row);
        }
    }

    private static PointFeature MakeUnknownMarker(MPoint pos, string label)
    {
        var f = new PointFeature(pos);
        f.Styles.Add(new SymbolStyle
        {
            SymbolType = SymbolType.Ellipse,
            Fill = new Mapsui.Styles.Brush(Theme.Map(DataColors.TraceUnknownMarkerFill)),
            Outline = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 1),
            SymbolScale = 0.35,
        });
        f.Styles.Add(new LabelStyle
        {
            Text = label,
            ForeColor = Theme.Map(DataColors.TraceUnknownLabelText),
            BackColor = new Mapsui.Styles.Brush(Theme.Map(DataColors.TraceUnknownLabelBack)),
            HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
            VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Center,
            Font = new Mapsui.Styles.Font { FontFamily = "Segoe UI Emoji", Size = 9 },
        });
        return f;
    }

    // -----------------------------------------------------------------------
    //  TELEMETRY
    // -----------------------------------------------------------------------

    private void OnDeviceTelemetryReceived(object? sender, (uint NodeId, float BatteryPercent, float Voltage) e)
    {
        // Already handled in HandleTelemetryPacket via NodeInfoReceived – no extra UI update needed here.
        // This event is available for future consumers (e.g. live tile updates).
    }

    private void OnTimeDriftDetected(object? sender, int driftSeconds)
    {
        if (_currentSettings.TimeSyncDriftThresholdSeconds <= 0) return;   // 0 = no drift check
        Services.Logger.Info($"Auto time sync triggered (drift={driftSeconds}s)");
        _ = _protocolService.SendTimeSyncAsync();
    }

    private void StartTimeSyncTimer()
    {
        _timeSyncTimer?.Dispose();
        _timeSyncTimer = new System.Threading.Timer(async _ =>
        {
            if (_connectionService?.IsConnected == true)
            {
                Services.Logger.Info("Scheduled 12h time sync");
                await _protocolService.SendTimeSyncAsync();
            }
        }, null, TimeSpan.FromHours(12), TimeSpan.FromHours(12));
    }

    private void OnWaypointReceived(object? sender, TelemetryDatabaseService.WaypointEntry wp)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var existing = _waypoints.FirstOrDefault(w => w.Id == wp.Id);
            if (existing != null) _waypoints.Remove(existing);
            _waypoints.Add(wp);
            RefreshWaypointLayer();
        });
    }

    private void OnWaypointDeleted(uint id)
    {
        var existing = _waypoints.FirstOrDefault(w => w.Id == id);
        if (existing == null) return;
        _waypoints.Remove(existing);
        _db?.DeleteWaypoint(id);
        RefreshWaypointLayer();
    }

    private void RefreshWaypointLayer()
    {
        PushWaypointsToVectorMap();
        if (_map == null) return;

        if (_waypointLayer != null)
            _map.Layers.Remove(_waypointLayer);

        var features = new List<IFeature>();
        foreach (var wp in _waypoints)
        {
            var pt = SphericalMercator.FromLonLat(wp.Longitude, wp.Latitude);
            var mpt = new MPoint(pt.x, pt.y);

            // Icon: use emoji char if available, else ??
            string iconText = wp.Icon > 0 ? char.ConvertFromUtf32((int)wp.Icon) : "📍";

            var pin = new PointFeature(mpt);
            pin.Styles.Add(new SymbolStyle
            {
                SymbolType  = SymbolType.Ellipse,
                Fill        = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapWaypointFill)),
                Outline     = new Mapsui.Styles.Pen(Theme.Map(DataColors.MapPinOutline), 1.5f),
                SymbolScale = 0.55,
            });
            pin.Styles.Add(new LabelStyle
            {
                Text                = $"{iconText} {wp.Name}",
                ForeColor           = Theme.Map(DataColors.MapLabelText),
                BackColor           = new Mapsui.Styles.Brush(Theme.Map(DataColors.MapLabelHalo)),
                HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Left,
                VerticalAlignment   = LabelStyle.VerticalAlignmentEnum.Center,
                Offset              = new Offset(10, 0),
                Font                = new Mapsui.Styles.Font { FontFamily = "Segoe UI Emoji", Size = 11 },
            });
            features.Add(pin);
        }

        _waypointLayer = new MemoryLayer("Waypoints") { Features = features, Style = null };
        _map.Layers.Add(_waypointLayer);

        // Populate waypoint pin positions for hit testing
        _waypointPinPositions.Clear();
        foreach (var wp in _waypoints)
        {
            var pt = SphericalMercator.FromLonLat(wp.Longitude, wp.Latitude);
            _waypointPinPositions[wp.Id] = new MPoint(pt.x, pt.y);
        }

        MapControl.Refresh();
    }

    private void LoadWaypointsFromDb()
    {
        if (_db == null) return;
        var wps = _db.GetAllWaypoints(excludeExpired: true);
        _waypoints.Clear();
        _waypoints.AddRange(wps);
        RefreshWaypointLayer();
        Services.Logger.Info($"Loaded {wps.Count} waypoints from DB.");
    }

    private async void CreateWaypointAt(double lat, double lon)
    {
        var dlg = new WaypointCreateDialog(lat, lon) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        uint expireUnix = dlg.ExpireHours > 0
            ? (uint)DateTimeOffset.UtcNow.AddHours(dlg.ExpireHours).ToUnixTimeSeconds()
            : 0;

        var entry = new TelemetryDatabaseService.WaypointEntry(
            Id:          (uint)Random.Shared.Next(1, int.MaxValue),
            Name:        dlg.WaypointName,
            Description: dlg.WaypointDescription,
            Latitude:    lat,
            Longitude:   lon,
            Expire:      expireUnix > 0 ? expireUnix : null,
            LockedTo:    null,  // 0 = anyone can edit (don't lock to sender)
            Icon:        dlg.WaypointIcon,
            FromNode:    _myNodeId,
            ReceivedAt:  DateTime.Now);

        _db?.UpsertWaypoint(entry);
        _waypoints.Add(entry);
        RefreshWaypointLayer();

        if (dlg.SendToMesh && _connectionService?.IsConnected == true)
            await _protocolService.SendWaypointAsync(entry);

        MapStatusText.Text = dlg.SendToMesh
            ? string.Format(Loc("StrWpCreatedStatus"), entry.Name)
            : string.Format(Loc("StrWpCreatedLocalStatus"), entry.Name);
    }

    private async void TimeSyncManual_Click(object sender, RoutedEventArgs e)
    {
        if (_connectionService?.IsConnected != true) return;
        bool ok = await _protocolService.SendTimeSyncAsync();
        MapStatusText.Text = ok ? Loc("StrTimeSyncSent") : Loc("StrTimeSyncFailed");
    }

    private void OnNodeKeyMismatch(object? sender, Services.NodeKeyMismatchEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            var dlg = new NodeKeyMismatchDialog(e.NodeId, e.ShortName, e.OldKeyBase64, e.NewKeyBase64)
            {
                Owner = this
            };
            e.Accept = dlg.ShowDialog() == true;
        });
    }

    private int _analysisRunning;

    /// <summary>The connected node reported its LocalStats: show them now instead of at the next
    /// ten-minute tick. The first report comes within a minute after connecting.</summary>
    private void OnOwnLocalStatsReceived(object? sender, EventArgs e) => Task.Run(RefreshSignalAnalysis);

    private void RefreshSignalAnalysis()
    {
        if (_db == null) return;
        // One run at a time: the timer and a LocalStats report can fall together.
        if (System.Threading.Interlocked.Exchange(ref _analysisRunning, 1) == 1) return;
        try
        {
            var nodeNames = _allNodes.ToDictionary(n => n.NodeId, n => n.Name);
            int shortH = _currentSettings.SignalWeatherWindowHours;
            int longD  = _currentSettings.SignalAntennaWindowDays;

            // Global signal analysis (nodeId=0 → all nodes)
            var analysis = _db.GetSignalAnalysis(0, shortH, longD, nodeNames);
            // Global mesh health
            var health = _db.GetMeshHealthScore(longD);
            // Last known SNR / battery per node from DB (pre-populates LEDs even before live packets arrive)
            var dbSnr     = _db.GetLastSnrPerNode(longD);
            var dbBattery = _db.GetLastBatteryPerNode(longD);

            Dispatcher.Invoke(() =>
            {
                // Restore SnrValue / BatteryValue from DB for nodes that haven't received live data yet
                foreach (var node in _allNodes)
                {
                    if (node.SnrValue == null && dbSnr.TryGetValue(node.NodeId, out var snr))
                        node.SnrValue = snr;
                    if (node.BatteryValue == null && dbBattery.TryGetValue(node.NodeId, out var bat))
                        node.BatteryValue = bat;
                }

                // Global 4-LED signal status strip. The three signal LEDs speak about DIRECT neighbours
                // only; a grey LED says how many of them have enough data instead of showing "0 of 0".
                string NotEnough(int valid) => string.Format(Loc("StrLedNotEnoughData"), valid, analysis.TotalNeighbors);
                bool weatherNoData  = analysis.WeatherLed  == LedState.NoData;
                bool antennaNoData  = analysis.AntennaLed  == LedState.NoData;
                bool neighborNoData = analysis.NeighborLed == LedState.NoData;
                LedFill(GlobalWeatherLed, analysis.WeatherLed,
                    weatherNoData ? NotEnough(analysis.ShortValidNeighbors)
                    : string.Format(Loc("StrLedWeatherEffect"), analysis.DecliningNeighbors, analysis.ShortValidNeighbors));
                LedFill(GlobalAntennaLed, analysis.AntennaLed,
                    antennaNoData ? NotEnough(analysis.LongValidNeighbors)
                  : analysis.AntennaLed != LedState.Good
                        ? string.Format(Loc("StrLedAntennaDown"), analysis.MedianLongSlope) + "\n" + Services.MeshHealthText.AntennaCause(analysis, Loc)
                  : analysis.MedianLongSlope > -Services.MeshHealthThresholds.LongWarning ? string.Format(Loc("StrLedAntennaUp"), analysis.MedianLongSlope)
                  : Loc("StrLedAntennaFlat"));
                LedFill(GlobalNeighborLed, analysis.NeighborLed, Services.MeshHealthText.NeighbourLed(analysis, Loc));
                string NodeName(uint id) => id == _myNodeId ? Loc("StrMe")
                    : _allNodes.FirstOrDefault(n => n.NodeId == id)?.Name ?? $"!{id:x8}";
                string pathText = Services.MeshHealthText.Path(analysis, _db.SnrLimitDb, Loc, NodeName);
                LedFill(GlobalPathLed, analysis.PathLed, pathText);
                // The own radio as the firmware reports it: bad packets, noise floor, transmit airtime
                LedFill(GlobalRadioLed, analysis.RadioLed, Services.MeshHealthText.Radio(analysis.Radio, Loc));

                // Per-node trend dot in the node list: only for nodes with a short-term trend of their
                // own. Everything else loses a colour it may still carry from an earlier run.
                var trendDict = analysis.Trends.ToDictionary(t => t.NeighborId);
                foreach (var node in _allNodes)
                {
                    node.SignalTrendColor = trendDict.TryGetValue(node.NodeId, out var trend) && trend.ShortValid
                        ? (trend.ShortSlope < Services.MeshHealthThresholds.NeighborProblemSlope(shortH) ? DataColors.ScaleBad
                           : trend.ShortSlope < Services.MeshHealthThresholds.ShortFallingSlope(shortH) ? DataColors.ScaleMiddle : DataColors.ScaleVeryGood)
                        : string.Empty;
                }
                NodesListView.Items.Refresh();

                // -- Individuelle Trend-Pfeile pro Metrik -------------------------------
                int shortN = analysis.ShortValidNeighbors;
                SetTopArrow(GlobalWeatherArrow,
                    up:   !weatherNoData && analysis.DecliningNeighbors == 0,
                    down: !weatherNoData && analysis.DecliningNeighbors >= Math.Max(1, shortN * 0.25),
                    noData: weatherNoData,
                    upTip:   Loc("StrArrowWeatherUp"),
                    flatTip: string.Format(Loc("StrArrowWeatherFlat"), analysis.DecliningNeighbors, shortN),
                    downTip: string.Format(Loc("StrArrowWeatherDown"), analysis.DecliningNeighbors, shortN));

                float snrSlope = analysis.MedianLongSlope; // dB/day, median over the neighbours
                SetTopArrow(GlobalAntennaArrow,
                    up:   snrSlope > -Services.MeshHealthThresholds.LongWarning,
                    down: analysis.AntennaLed is LedState.Warning or LedState.Alert,
                    noData: antennaNoData,
                    upTip:   string.Format(Loc("StrArrowAntennaUp"), snrSlope, analysis.LongValidNeighbors),
                    flatTip: string.Format(Loc("StrArrowAntennaFlat"), snrSlope, analysis.LongValidNeighbors),
                    downTip: string.Format(Loc("StrArrowAntennaDown"), snrSlope, analysis.LongValidNeighbors));

                // The arrow follows the LED. A neighbour that fell silent colours the LED without any
                // SNR outlier; an arrow that only looked at the outlier pointed up next to a yellow LED.
                SetTopArrow(GlobalNeighborArrow,
                    up:   analysis.NeighborLed == LedState.Good,
                    down: analysis.NeighborLed is LedState.Warning or LedState.Alert,
                    noData: neighborNoData,
                    upTip:   Loc("StrArrowNeighborUp"),
                    flatTip: Loc("StrArrowNeighborFlat"),
                    downTip: Services.MeshHealthText.NeighbourArrowDown(analysis, Loc));

                SetTopArrow(GlobalPathArrow,
                    up:   analysis.PathLed == LedState.Good,
                    down: analysis.PathLed == LedState.Alert,
                    noData: analysis.PathLed == LedState.NoData,
                    upTip:   string.Format(Loc("StrArrowPathUp"), pathText),
                    flatTip: string.Format(Loc("StrArrowPathFlat"), pathText),
                    downTip: string.Format(Loc("StrArrowPathDown"), pathText));

                // Mesh Health: Empfangsrate-Pfeil. Day or night as the score saw it, so that arrow and
                // score name the same baseline.
                bool   rxIsDay = health.IsDay;
                float  rxBase  = rxIsDay ? health.DayRxPerHour : health.NightRxPerHour;
                string rxPeriod = rxIsDay ? Loc("StrTelDayLabel") : Loc("StrTelNightLabel");
                SetTopArrow(GlobalRxTrendArrow,
                    up:   health.RxScore >= Services.MeshHealthThresholds.RxTolerance,
                    down: health.RxScore <  Services.MeshHealthThresholds.RxLow,
                    noData: !health.RxKnown,
                    upTip:   string.Format(Loc("StrArrowRxUp"),   health.CurrentRxPerHour, (int)(health.RxScore * 100), rxPeriod, rxBase),
                    flatTip: string.Format(Loc("StrArrowRxFlat"), health.CurrentRxPerHour, (int)(health.RxScore * 100), rxPeriod, rxBase),
                    downTip: string.Format(Loc("StrArrowRxDown"), health.CurrentRxPerHour, (int)(health.RxScore * 100), rxPeriod, rxBase));

                // Mesh health in the status strip. Without any data there is no score: "–", not "100%".
                LedFill(GlobalMeshHealthLed, health.State, Services.MeshHealthText.Summary(health, Loc, NodeName));
                // A condition that outranks the score is marked next to it: the figure alone would hide it.
                GlobalMeshHealthText.Text = health.State == LedState.NoData ? "–"
                    : $"{health.Score:0}%" + (health.Issues.Count > 0 ? " ⚠" : string.Empty);
                // Next to it, small: how much of the value stands on data. Hidden when all six parts have some.
                bool partial = health.State != LedState.NoData && health.MissingParts.Count > 0;
                GlobalMeshHealthCoverage.Visibility = partial ? Visibility.Visible : Visibility.Collapsed;
                GlobalMeshHealthCoverage.Text = partial
                    ? string.Format(Loc("StrMeshCoverageShort"), Services.MeshHealthText.CoveragePercent(health)) : string.Empty;
            });
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[Analysis] RefreshSignalAnalysis error: {ex.Message}");
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _analysisRunning, 0);
        }
    }

    private static void SetTopArrow(TextBlock tb, bool up, bool down, bool noData,
        string upTip, string flatTip, string downTip)
    {
        if (noData) { tb.Text = ""; ToolTipService.SetToolTip(tb, null); return; }
        tb.Text = Services.MeshHealthText.TrendGlyph(up, down);
        tb.ClearValue(TextBlock.ForegroundProperty); // inherit theme color – LED provides the color indicator
        ToolTipService.SetToolTip(tb, up ? upTip : down ? downTip : flatTip);
    }

    private static void LedFill(System.Windows.Shapes.Ellipse led, LedState state, string tooltip)
    {
        led.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, state switch
        {
            LedState.Good    => Theme.LedOk,
            LedState.Warning => Theme.LedWarn,
            LedState.Alert   => Theme.LedAlert,
            _                => Theme.LedOff,
        });
        ToolTipService.SetToolTip(led, tooltip);
    }

    private void OpenTelemetryForNode(NodeInfo node)
    {
        if (_db == null) return;
        var nodeNames = _allNodes.ToDictionary(n => n.NodeId, n => n.Name);
        var win = new TelemetryWindow(node, _db, nodeNames, OwnLat, OwnLon,
            _currentSettings.SignalWeatherWindowHours, _currentSettings.SignalAntennaWindowDays)
        {
            Owner = this
        };
        win.TriangulateRequested += (_, n) => TriangulateNodeOnMap(n);
        win.TriangulateExpertRequested += (_, n) => TriangulateNodeOnMap(n, expertMode: true);
        win.LinkProfileRequested += (_, neighborId) => ShowLinkProfile(node, neighborId);
        // Request buttons of the tabs (#129). Our own node answers telemetry requests too, as in the Android app.
        win.RequestInfo = (tag, label) => SendInfoRequestAsync(node.NodeId, node.Name, tag, label, ownNodeTelemetry: true);
        _telemetryWindows.Add(win);
        win.Closed += (_, _) => _telemetryWindows.Remove(win);
        win.Show();
        win.Activate();
    }

    /// <summary>Opens the terrain/Fresnel elevation profile between a node and one of
    /// its RF neighbors (telemetry window context menu). Antenna heights come from the
    /// expert-dialog cache when the user entered them, else 2.5 m above ground.</summary>
    private void ShowLinkProfile(NodeInfo node, uint neighborId)
    {
        (double Lat, double Lon)? PosOf(uint id)
        {
            var ni = _allNodes.FirstOrDefault(x => x.NodeId == id);
            if (ni is { Latitude: not null, Longitude: not null })
                return (ni.Latitude.Value, ni.Longitude.Value);
            if (id == _myNodeId && (OwnLat != 0 || OwnLon != 0))
                return (OwnLat, OwnLon);
            return null;
        }
        var pA = PosOf(node.NodeId);
        var pB = PosOf(neighborId);
        if (pA == null || pB == null)
        {
            MessageBox.Show(Loc("StrLinkProfileNoPos"), Loc("StrLinkProfileTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        double HOf(uint id) => _expertTxCache.TryGetValue(id, out var b)
            ? b.H : Services.TriangulationService.DefaultAntennaHeightM;
        string nameB = neighborId == _myNodeId
            ? Loc("StrMe")
            : _allNodes.FirstOrDefault(x => x.NodeId == neighborId)?.Name ?? $"!{neighborId:x8}";

        Services.TerrainService.Instance.OfflineMode = _currentSettings.MapMode == "offline";
        new LinkProfileWindow(node.Name, pA.Value.Lat, pA.Value.Lon,
            nameB, pB.Value.Lat, pB.Value.Lon, HOf(node.NodeId), HOf(neighborId))
        { Owner = this }.Show();
    }

    private void NodeContextMenu_Telemetry_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNodeForMenu is not NodeInfo node) return;
        OpenTelemetryForNode(node);
    }

    private void OpenDashboardMain_Click(object sender, RoutedEventArgs e)
    {
        if (_db == null) return;
        var nodeNames = _allNodes.ToDictionary(n => n.NodeId, n => n.Name);
        var nodeShortNames = _allNodes
            .Where(n => !string.IsNullOrWhiteSpace(n.ShortName))
            .ToDictionary(n => n.NodeId, n => n.ShortName);
        var dash = new TelemetryDashboardWindow(_db, nodeNames, nodeShortNames);
        dash.Show();
        dash.Activate();
    }

    // Context menu handlers for traceroute
    private void NodeContextMenu_Traceroute_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNodeForMenu is not NodeInfo node) return;
        OpenTracerouteForNode(node);
    }

    private void MessageContextMenu_Traceroute_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node == null) return;
        OpenTracerouteForNode(node);
    }

    private void MessageContextMenu_Telemetry_Click(object sender, RoutedEventArgs e)
    {
        var node = GetNodeFromSelectedMessage();
        if (node == null || _db == null) return;
        OpenTelemetryForNode(node);
    }

    // -----------------------------------------------------------------------
    //  UPDATE CHECK
    // -----------------------------------------------------------------------

    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(6) };

    private async Task CheckForUpdateAsync()
    {
        try
        {
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MeshhessenClient");
            var json = await _httpClient.GetStringAsync(
                "https://api.github.com/repos/SMLunchen/mh_windowsclient/releases");

            var releases = JsonSerializer.Deserialize<JsonElement>(json);
            if (releases.GetArrayLength() == 0) return;

            var latest  = releases[0];
            var tagName = latest.GetProperty("tag_name").GetString();
            var htmlUrl = latest.GetProperty("html_url").GetString();
            if (string.IsNullOrEmpty(tagName) || string.IsNullOrEmpty(htmlUrl)) return;

            var current = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (!Version.TryParse(tagName.TrimStart('v'), out var remote)) return;

            if (remote > current)
            {
                Dispatcher.Invoke(() =>
                {
                    UpdateHintRun.Text = string.Format(Loc("StrUpdateAvailable"), tagName);
                    UpdateHintLink.NavigateUri = new Uri(htmlUrl);
                    UpdateBanner.Visibility = Visibility.Visible;
                    Services.Logger.Info($"Update available: {tagName} ? {htmlUrl}");
                });
            }
        }
        catch
        {
            // Offline or API unavailable – silently ignore
        }
    }

    private void UpdateHint_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { }
        e.Handled = true;
    }

    // -----------------------------------------------------------------------
    //  REACTIONS / TAP-BACKS
    // -----------------------------------------------------------------------

    // Resolve a node id to a display name for chat/reactions (falls back to hex id).
    private string ResolveNodeName(uint nodeId)
    {
        if (_myNodeId != 0 && nodeId == _myNodeId) return Loc("StrMe");
        var n = _allNodes.FirstOrDefault(x => x.NodeId == nodeId);
        return !string.IsNullOrEmpty(n?.Name) && n!.Name != "Unknown" ? n.Name : Models.NodeInfo.DefaultName(nodeId);
    }

    // Update already-displayed chat messages from a node once its NodeInfo arrives,
    // so an "Unknown" sender resolves to the real name in place.
    private void UpdateMessagesForNode(Models.NodeInfo node)
    {
        // A real node name replaces whatever the messages carry; a placeholder only fills in where the
        // message itself still shows one (never downgrade a sender name the node list has since lost).
        bool real = !Models.NodeInfo.IsPlaceholderName(node.Name, node.NodeId);
        string name = real ? node.Name : Models.NodeInfo.DefaultName(node.NodeId);
        int updated = 0;
        foreach (var m in _allMessages)
        {
            if (m.FromId != node.NodeId || m.IsOwnMessage) continue;
            if (m.From != name && (real || Models.NodeInfo.IsPlaceholderName(m.From, node.NodeId))) { m.From = name; updated++; }
            if (!string.IsNullOrEmpty(node.ShortName)) m.SenderShortName = node.ShortName;
            if (!string.IsNullOrEmpty(node.ColorHex)) m.SenderColorHex = node.ColorHex;
        }
        if (updated > 0)
            Services.Logger.Debug($"[Chat] Resolved {updated} message(s) from !{node.NodeId:x8} → \"{name}\" (viaMqtt={node.IsViaMqtt})");
        // The inline DM sidebar entry was named after the first message's sender — follow the node.
        if (real && _dmByPartner.TryGetValue(node.NodeId, out var dmItem) && dmItem.Name != name)
            dmItem.Name = name;
        _dmWindow?.UpdateSenderInfo(node.NodeId, name, node.ShortName ?? string.Empty, node.ColorHex ?? string.Empty);
    }

    private void OnReactionReceived(object? sender, (uint ReplyId, string Emoji, uint FromId) reaction)
    {
        Dispatcher.BeginInvoke(() =>
        {
            // Try to find the message by ID in _messageById
            if (_messageById.TryGetValue(reaction.ReplyId, out var msg))
            {
                msg.AddReaction(reaction.Emoji, reaction.FromId, ResolveNodeName(reaction.FromId));
                Services.Logger.Debug($"Reaction '{reaction.Emoji}' from !{reaction.FromId:x8} added to msg {reaction.ReplyId}");
            }
            else
            {
                Services.Logger.Debug($"Reaction '{reaction.Emoji}' for unknown msg ID {reaction.ReplyId}");
            }
        });
    }

    /// <summary>Tap-back reaction: the full emoji picker (quick reactions first, then the whole catalogue, #92).</summary>
    private void ShowEmojiPickerForMessage(MessageItem message, uint destinationId, uint channel)
    {
        Helpers.EmojiPickerPopup.Show(null, Loc, async emoji =>
        {
            try
            {
                await _protocolService.SendReactionAsync(emoji, message.Id, destinationId, channel);
                // Show our own reaction immediately
                message.AddReaction(emoji, _myNodeId, Loc("StrMe"));
                if (message.Id != 0) _messageById[message.Id] = message;
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"Error sending reaction: {ex.Message}");
            }
        });
    }

    private void MessageContextMenu_React_Click(object sender, RoutedEventArgs e)
    {
        if (MessageListView.SelectedItem is not MessageItem msg) return;
        if (msg.Id == 0)
        {
            MessageBox.Show(Loc("StrReactNoId"), Loc("StrSettingsSavedTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // DM (ToId is a specific node): react back to sender; channel broadcast: react to all on that channel
        bool isDm = msg.ToId != 0 && msg.ToId != 0xFFFFFFFF;
        uint dest = isDm ? msg.FromId : 0xFFFFFFFF;
        uint ch = uint.TryParse(msg.Channel, out var ci) ? ci : 0;
        ShowEmojiPickerForMessage(msg, dest, ch);
    }

    private void DmMessageContextMenu_React_Click(object sender, RoutedEventArgs e)
    {
        // Forwarded from DirectMessagesWindow - handled there via EmojiPickerRequested
    }

    /// <summary>Resolve a channel index to its display name from the current channel list,
    /// falling back to "Kanal N" when the channel isn't (yet) known.</summary>
    private string ResolveChannelName(uint index)
    {
        var ch = _channels.FirstOrDefault(c => c.Index == index);
        return !string.IsNullOrEmpty(ch?.Name) ? ch!.Name : $"Kanal {index}"; // i18n-ok: fallback name is part of the key of the channel history file, must not follow the language
    }

    /// <summary>Re-resolve channel display names for all messages from the current channel
    /// list. Backlog (DB) messages carry the name stored at receive time — often "Kanal N"
    /// if the channels hadn't arrived yet — and channels can arrive after messages are shown.</summary>
    private void RefreshChannelNames()
    {
        foreach (var m in _allMessages)
            if (!IsDmMessage(m) && uint.TryParse(m.Channel, out var idx))   // a DM's footer carries its partner, not "LongFast"
                m.ChannelName = ResolveChannelName(idx);
    }

    private void MessageContextMenu_Reply_Click(object sender, RoutedEventArgs e)
    {
        if (MessageListView.SelectedItem is not MessageItem msg) return;
        _replyToMessage = msg;

        if (IsDmMessage(msg))
        {
            // Replying to a direct message: stay in (or open) that DM conversation. DMs carry channel
            // index 0 too, so the channel switch below selected the primary channel and the "private"
            // reply went out in public (issue #90).
            uint partner = msg.IsOwnMessage ? msg.ToId : msg.FromId;
            if (_currentDmPartner != partner)
            {
                var partnerNode = _allNodes.FirstOrDefault(n => n.NodeId == partner);
                OpenInlineDm(partner, partnerNode?.Name ?? msg.From, partnerNode?.ColorHex ?? msg.SenderColorHex);
                _replyToMessage = msg;   // OpenInlineDm → DmList_SelectionChanged rebuilds the view, keep the target
            }
        }
        else if (uint.TryParse(msg.Channel, out var replyChanIdx))
        {
            // Switch the active channel to the one the message arrived on, so the reply goes out
            // on the right channel (channel messages carry an index 0-7 in msg.Channel). Selecting it
            // in the sidebar also points the send box there via ConversationList_SelectionChanged.
            var ch = _channels.FirstOrDefault(c => c.Index == replyChanIdx);
            if (ch != null)
            {
                _activeChannelIndex = ch.Index;
                if (!Equals(ConversationList.SelectedItem, ch)) ConversationList.SelectedItem = ch;
            }
        }

        var preview = msg.Message?.Length > 60 ? msg.Message[..60] + "…" : msg.Message ?? string.Empty;
        ReplyIndicatorText.Text = string.Format(Loc("StrReplyingTo"), msg.From, preview);
        ReplyIndicatorPanel.Visibility = Visibility.Visible;
        MessageTextBox.Focus();
        if (MainTabs.SelectedIndex != 0) MainTabs.SelectedIndex = 0;
    }

    private void CancelReply_Click(object sender, RoutedEventArgs e)
    {
        _replyToMessage = null;
        ReplyIndicatorPanel.Visibility = Visibility.Collapsed;
    }

    /// <summary>Click on the quote of a reply: jump to the quoted message (issue #89). If it lives in another
    /// conversation (a DM or a different channel) that one is opened first; a message that was never loaded
    /// (older than the history window) cannot be reached and says so in the status bar.</summary>
    private void ReplyQuote_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MessageItem reply || reply.ReplyId == 0) return;
        e.Handled = true;
        if (!_messageById.TryGetValue(reply.ReplyId, out var original))
        {
            UpdateStatusBar(Loc("StrReplyOriginNotLoaded"));
            return;
        }

        if (!_messages.Contains(original))
        {
            if (IsDmMessage(original))
            {
                uint partner = original.IsOwnMessage ? original.ToId : original.FromId;
                var partnerNode = _allNodes.FirstOrDefault(n => n.NodeId == partner);
                OpenInlineDm(partner, partnerNode?.Name ?? original.From, partnerNode?.ColorHex ?? original.SenderColorHex);
            }
            else if (uint.TryParse(original.Channel, out var idx) && _channels.FirstOrDefault(c => c.Index == idx) is { } ch)
            {
                ConversationList.SelectedItem = ch;
            }
        }

        // After a possible view rebuild: scroll + select so the eye lands on it
        Dispatcher.BeginInvoke(() =>
        {
            if (!_messages.Contains(original)) { UpdateStatusBar(Loc("StrReplyOriginNotLoaded")); return; }
            MessageListView.ScrollIntoView(original);
            MessageListView.SelectedItem = original;
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // -------------------------------------------
    // Easter Eggs
    // -------------------------------------------

    private void CheckMidnight()
    {
        var now = DateTime.Now;
        if (now.Hour == 0 && now.Minute == 0 && !_midnightFiredToday)
        {
            _midnightFiredToday = true;  // always lock out further checks this midnight
            if (_allNodes.Count > 0 && Random.Shared.Next(3) == 0)  // ~1 in 3 nights
                Dispatcher.BeginInvoke(ShowMidnightMesh);
        }
        else if (now.Hour != 0)
        {
            _midnightFiredToday = false;
        }
    }

    private void ShowMidnightMesh()
    {
        var myShortName = _allNodes.FirstOrDefault(n => n.NodeId == _myNodeId)?.ShortName
                          ?? "MH";

        var lines = new[]
        {
            "- - - - - - - - - - - - - - - - - - - -",
            string.Format(Loc("StrEggStationLine"), myShortName.ToUpper()),
            Loc("StrEggBody"),
            "- - - - - - - - - - - - - - - - - - - -"
        };
        var msg = new MessageItem
        {
            Time        = "00:00",
            From        = Loc("StrEggFrom"),
            Message     = string.Join("\n", lines),
            ChannelName = "SYSTEM",
            IsOwnMessage = false
        };
        _allMessages.Add(msg);
        _messages.Add(msg);

        // Scroll to bottom
        if (MessageListView.Items.Count > 0)
            MessageListView.ScrollIntoView(MessageListView.Items[^1]);
    }

    private void Logo_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var now = DateTime.Now;
        if ((now - _lastLogoClick).TotalSeconds > 3)
            _logoClickCount = 0;
        _lastLogoClick = now;
        _logoClickCount++;

        if (_logoClickCount >= 5)
        {
            _logoClickCount = 0;
            ShowLogoEasterEgg();
        }
    }

    private void ShowLogoEasterEgg()
    {
        var myShortName = _allNodes.FirstOrDefault(n => n.NodeId == _myNodeId)?.ShortName ?? "MH";
        // Classic ham radio CQ call: CQ CQ CQ DE [CALLSIGN] MESHHESSEN QTH HESSEN 73 SK
        var cwText = $"CQ DE {myShortName.ToUpper()} MESHHESSEN 73 SK";
        Task.Run(() => BeepMorse(cwText));
    }

    private static void BeepMorse(string text)
    {
        // PARIS convention: dot = 1200 / WPM ms → 60 ms = 20 WPM; standard 1:3:7 timing.
        const int Dot = 1200 / 20, Dash = 3 * Dot, ElemGap = Dot, LetterGap = 3 * Dot, WordGap = 7 * Dot;

        var table = new Dictionary<char, string>
        {
            {'A',".-"},  {'B',"-..."}, {'C',"-.-."}, {'D',"-.."}, {'E',"."},
            {'F',"..-."}, {'G',"--."}, {'H',"...."}, {'I',".."}, {'J',".---"},
            {'K',"-.-"}, {'L',".-.."}, {'M',"--"},  {'N',"-."},  {'O',"---"},
            {'P',".--."}, {'Q',"--.-"}, {'R',".-."}, {'S',"..."}, {'T',"-"},
            {'U',"..-"}, {'V',"...-"}, {'W',".--"}, {'X',"-..-"}, {'Y',"-.--"},
            {'Z',"--.."},
            {'0',"-----"}, {'1',".----"}, {'2',"..---"}, {'3',"...--"},
            {'4',"....-"}, {'5',"....."}, {'6',"-...."}, {'7',"--..."},
            {'8',"---.."}, {'9',"----."}
        };

        // Keying plan (tone?, ms). The gap before a letter is flushed lazily, so the
        // plan never starts or ends with silence and space runs collapse into one gap.
        var plan = new List<(bool Tone, int Ms)>();
        int pendingGap = 0;
        foreach (char c in text.ToUpperInvariant())
        {
            if (c == ' ') { if (plan.Count > 0) pendingGap = WordGap; continue; }
            if (!table.TryGetValue(c, out var code)) continue;

            if (pendingGap > 0) { plan.Add((false, pendingGap)); pendingGap = 0; }
            bool firstElem = true;
            foreach (char sym in code)
            {
                if (!firstElem) plan.Add((false, ElemGap));
                firstElem = false;
                plan.Add((true, sym == '.' ? Dot : Dash));
            }
            pendingGap = LetterGap;
        }
        if (plan.Count == 0) return;
        plan.Add((false, 100)); // tail: device close must not clip the last element

        // Render the WHOLE transmission into ONE WAV and play it in a single shot —
        // one SoundPlayer per dot/dash (previous version) added 10–50 ms of random
        // device-startup latency between symbols and wrecked the rhythm.
        const int Freq = 700, SampleRate = 44100, FadeMs = 8;
        int totalSamples = plan.Sum(p => SampleRate * p.Ms / 1000);

        using var ms = new System.IO.MemoryStream();
        using var bw = new System.IO.BinaryWriter(ms);

        // WAV-Header (PCM, Mono, 16-bit)
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + totalSamples * 2);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16); bw.Write((short)1); bw.Write((short)1);
        bw.Write(SampleRate); bw.Write(SampleRate * 2);
        bw.Write((short)2); bw.Write((short)16);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(totalSamples * 2);

        foreach (var (tone, msDur) in plan)
        {
            int n = SampleRate * msDur / 1000;
            if (!tone)
            {
                for (int i = 0; i < n; i++) bw.Write((short)0);
                continue;
            }
            int fade = Math.Min(SampleRate * FadeMs / 1000, n / 2); // Knack-Schutz
            for (int i = 0; i < n; i++)
            {
                double env = 1.0;
                if (i < fade)           env = (double)i / fade;
                else if (i >= n - fade) env = (double)(n - i) / fade;
                double sample = Math.Sin(2 * Math.PI * Freq * i / SampleRate) * env * 0.75;
                bw.Write((short)(sample * 32767));
            }
        }

        ms.Position = 0;
        using var player = new System.Media.SoundPlayer(ms);
        player.PlaySync();
    }
}
