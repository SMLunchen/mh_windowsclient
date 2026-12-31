using System.IO;
using System.Globalization;

namespace MeshhessenClient.Services;

public enum PskMismatchAction { Warn = 0, Overwrite = 1, Ask = 2 }

// Init-only properties with defaults instead of a 44-parameter positional record:
// construction via object initializer (named, order-independent), `with` still works,
// and the defaults live here once – no duplicated default block at the call sites.
/// <summary>Colour scheme of the client (#130).</summary>
public static class ThemeModes
{
    public const string Light = "light";
    public const string Dark = "dark";
    public const string System = "system";

    /// <summary>The stored choice, or what the old "Dark Mode" switch meant: checked was dark, unchecked
    /// left the choice to Windows (the client never forced light at start).</summary>
    public static string Resolve(string? mode, bool legacyDarkMode) =>
        ColorSchemes.ByKey(mode)?.Key ?? (legacyDarkMode ? Dark : System);

    /// <summary>What an older client version, which only knows its "Dark Mode" switch, makes of a scheme.</summary>
    public static bool IsDark(string mode) => ColorSchemes.ByKey(mode)?.Dark == true;
}

public record AppSettings
{
    /// <summary>Written for older client versions, which only know this switch. Read <see cref="Theme"/>.</summary>
    public bool DarkMode { get; init; } = false;
    /// <summary>Colour scheme as stored: a key of <see cref="ColorSchemes.All"/> ("light", "dark", "system"
    /// for follow Windows, or one of the designs), or empty in a file written before the choice existed (#130).</summary>
    public string ThemeMode { get; init; } = string.Empty;
    /// <summary>The colour scheme that applies, one of the <see cref="ThemeModes"/> constants.</summary>
    public string Theme => ThemeModes.Resolve(ThemeMode, DarkMode);
    /// <summary>Text size of the whole client in percent, one of <see cref="UiScales.Steps"/>.</summary>
    public int UiScalePercent { get; init; } = UiScales.Default;
    public string StationName { get; init; } = string.Empty;
    public bool ShowEncryptedMessages { get; init; } = false;
    public double MyLatitude { get; init; } = 50.9;
    public double MyLongitude { get; init; } = 9.5;
    // Where "here" comes from (#107): "client" = the position set on the map above,
    // "node" = the connected node's own position while it has one, else the client position.
    public string OwnPositionSource { get; init; } = "client";
    public string LastComPort { get; init; } = string.Empty;
    public string LastTcpHost { get; init; } = "192.168.1.1";   // Last TCP/WiFi hostname or IP
    public int LastTcpPort { get; init; } = 4403;               // Last TCP/WiFi port
    // Network nodes (#113): addresses a connection succeeded to, newest first, and the ones the user named.
    public List<MeshhessenClient.Models.TcpEndpoint> TcpRecentHosts { get; init; } = new();
    public List<MeshhessenClient.Models.TcpEndpoint> TcpFavoriteHosts { get; init; } = new();
    // MeshStick assistant (Tools): TCP API port of the local meshtasticd service and the GitHub repo
    // whose releases carry the Windows MSI (the Meshhessen fork builds it until upstream ships one)
    public int MeshStickApiPort { get; init; } = 4403;
    public string MeshStickMirrorRepo { get; init; } = "SMLunchen/mh_firmware";
    public string MapSource { get; init; } = "osm";             // "osm", "osmtopo", "osmdark"
    public string OSMTileUrl { get; init; } = "https://tile.meshhessenclient.de/osm/{z}/{x}/{y}.png";
    public string OSMTopoTileUrl { get; init; } = "https://tile.meshhessenclient.de/opentopo/{z}/{x}/{y}.png";
    public string OSMDarkTileUrl { get; init; } = "https://tile.meshhessenclient.de/dark/{z}/{x}/{y}.png";
    public Dictionary<uint, string> NodeColors { get; init; } = new();   // NodeId -> Color (hex)
    public Dictionary<uint, string> NodeNotes { get; init; } = new();    // NodeId -> Note text
    public bool LogVerbose { get; init; } = false;             // Debug: write detail lines (per packet, node, step) at once
    public bool DebugMessages { get; init; } = false;
    public bool DebugSerial { get; init; } = false;
    public bool DebugLogSecrets { get; init; } = false;        // Debug: write admin messages in full (keys, passwords) to the log
    public bool DebugDevice { get; init; } = false;
    public bool DebugBluetooth { get; init; } = false;
    public bool DebugBleNodeLog { get; init; } = false;        // Debug: mirror the node's own log via the BLE LOGRADIO characteristic
    public bool BleGentleMode { get; init; } = false;          // Bluetooth: Balanced connection interval from the start (slower download, less radio load)
    public int FunkEchoScopeTtl { get; init; } = 45;           // Lagebild: seconds a heard packet stays on the situation map (30–60)
    public int FunkEchoScopeBrightness { get; init; } = 25;    // Lagebild: base-map brightness in percent (20–100), nodes/lines stay full phosphor
    public bool FunkEchoScopeRouters { get; init; } = true;    // Lagebild: routers/repeaters with a known position as permanent markers
    public bool AlertBellSound { get; init; } = true;           // Play sound on alert bell character
    public bool MessageToasts { get; init; } = true;            // Windows toast notification on new incoming message
    public string DmStyle { get; init; } = "window";           // Direct messages: "window" (separate) or "inline" (WhatsApp-style)
    // Inline sidebar chats the user hid. Partner node id -> unix seconds of the hide.
    // A later message (heard after this) or opening the person again drops the entry.
    public Dictionary<uint, long> HiddenDmPartners { get; init; } = new();
    // Muted conversations (see MuteList): channel name / DM partner node id -> unix seconds the mute ends,
    // 0 = until switched on again. A muted conversation raises no toast, no sound and no DM popup.
    public Dictionary<string, long> MutedChannels { get; init; } = new();
    public Dictionary<uint, long> MutedDmPartners { get; init; } = new();
    public bool DmAutoPopup { get; init; } = true;             // Auto-open DM window on incoming message
    public bool FunkEchoEnabled { get; init; } = true;         // Funk-Echo: show incoming-request pulse/journal
    public string FunkEchoTone { get; init; } = "casual";      // Funk-Echo message style: "casual" or "factual"
    public bool FunkEchoToasts { get; init; } = false;         // Windows toast on incoming requests
    public bool FunkEchoQuiet { get; init; } = false;          // quiet mode: no pulse/flyout/toast (badge + journal keep running)
    public bool ObservatoryOnlineSource { get; init; } = false; // Mesh Observatory: also load the node file of map.meshhessen.de (Hesse only); OFF unless the user switches it on
    public int ObservatoryWindowDays { get; init; } = 7;       // Mesh Observatory: how far back links count (1, 7, 30 or 90 days)
    public int ObservatoryHopLimit { get; init; } = 3;         // Mesh Observatory: hop limit the load of a node and the failure simulation are computed with (3 to 7)
    public bool RadiationInSievert { get; init; } = false;     // display radiation as µSv/h (1 µSv/h = 100 µR/h); storage stays µR/h
    public string Language { get; init; } = "de";              // UI language: "de" or "en"
    public bool EnableLocationLogging { get; init; } = false;   // Log GPS positions to locationlogs/
    public Dictionary<uint, bool> PinnedNodes { get; init; } = new();     // NodeId -> pinned
    public Dictionary<uint, bool> FavoriteNodes { get; init; } = new();   // NodeId -> favorite (synced with device)
    public int TelemetryRetentionDays { get; init; } = 90;      // 0=unlimited, 30/90/365
    public PskMismatchAction NodeKeyMismatchAction { get; init; } = PskMismatchAction.Overwrite;
    public int SignalWeatherWindowHours { get; init; } = 6;     // Short analysis window for weather detection
    public int SignalAntennaWindowDays { get; init; } = 7;      // Long analysis window for antenna trend
    public int PositionHistoryHours { get; init; } = 24;        // Position history on map (0=unlimited)
    public bool AutoTimeSyncOnConnect { get; init; } = true;    // Send time sync packet after connection init
    public int TimeSyncDriftThresholdSeconds { get; init; } = 300;  // Trigger time sync above N seconds drift
    public string MapMode { get; init; } = "offline";          // "offline", "online-own", "online-custom", "online-osm"
    public bool EnableMessageDb { get; init; } = true;         // Persist messages in SQLite DB
    public int MessageDbRetentionDays { get; init; } = 90;     // 0=unlimited, 30/90/365
    public string LastConnectionType { get; init; } = "Serial"; // "Serial", "Bluetooth", "Tcp"
    public string LastBtDevice { get; init; } = string.Empty;  // Last used Bluetooth device name
    public int RemoteAdminTimeoutSeconds { get; init; } = 30;  // Remote admin request timeout (seconds)
    public bool VirtualNodeEnabled { get; init; } = false;     // Enable Virtual Node TCP proxy server
    public int VirtualNodePort { get; init; } = 4404;          // TCP port for Virtual Node
    public bool VirtualNodeBlockAdmin { get; init; } = false;  // Block admin commands from Virtual Node clients
    public bool AutoConnectOnStart { get; init; } = false;     // Connect to the last used device on startup (#99)
    public int  NodeFilterLastSeenMinutes { get; init; } = 0;  // Nodes tab "Seen" filter, 0 = off (#96)
    public bool NodeFilterHideMqtt { get; init; } = false;     // Nodes tab "Hide MQTT" (#96)
    public bool NodeFilterOnlyFavorites { get; init; } = false; // Nodes tab "Only favourites" (#96)
    public bool NodeFilterOnlyDirect { get; init; } = false;   // Nodes tab "Only direct" (#96)
    public bool NodeFilterShowIgnored { get; init; } = false;  // Nodes tab "Show ignored" (#104); ignored nodes are hidden by default
    public Dictionary<uint, string> NodeStationNames { get; init; } = new();  // NodeId -> per-node station name
    public bool FancyNodeList { get; init; } = false;          // Tile view instead of table in Nodes tab
    public bool FancyNodeListColorful { get; init; } = true;   // Color tiles by signal quality
    public bool KioskModeEnabled { get; init; } = false;       // Kiosk/training mode: lockable UI
    public string KioskPasswordHash { get; init; } = string.Empty;  // PBKDF2 "salt:hash" (base64); empty = none
    public string KioskLockedFeatures { get; init; } = string.Empty; // CSV of feature keys hidden while locked
    public string MapRenderMode { get; init; } = "raster";     // "raster" (Mapsui) or "vector" (MapLibre/WebView2)
    public string VectorStyleOsmUrl { get; init; } = "https://vectortile.meshhessenclient.de/styles/osm.json";
    public string VectorStyleTopoUrl { get; init; } = "https://vectortile.meshhessenclient.de/styles/opentopo.json";
    public string VectorStyleDarkUrl { get; init; } = "https://vectortile.meshhessenclient.de/styles/dark.json";
    public string MapOverlays { get; init; } = string.Empty;   // CSV of active vector overlay keys (MapOverlayRegistry)
    public bool MapLegendVisible { get; init; } = true;        // legend of the map shown (its button stays down)
    public bool Terrain3D { get; init; } = false;              // 3D terrain + hillshading on the vector map (raster-dem)
    public bool MapPrecisionCircles { get; init; } = false;    // map layer: circle of the area a node with a blurred position may be in (opt-in)

    // ── Environment data on the map (opt-in) ──────────────────────────────────
    public bool ShowEnvironmentData { get; init; } = false;    // master switch (Settings); unlocks the map controls
    public string EnvBoxMode { get; init; } = "always";        // value boxes: "off" | "always" | "hover"
    public bool EnvShowHeatmap { get; init; } = false;         // heatmap overlay (vector map only)
    public string EnvMetric { get; init; } = "temperature";    // metric for the heatmap (EnvironmentMetricInfo key)
    public string EnvDisabledNodes { get; init; } = string.Empty; // CSV of node ids excluded from boxes+heatmap

    // Main window placement in WPF device-independent pixels. NaN means "never saved".
    // WindowMaximized is the state at close; a minimized window is stored as its restored rectangle.
    public double WindowLeft { get; init; } = double.NaN;
    public double WindowTop { get; init; } = double.NaN;
    public double WindowWidth { get; init; } = double.NaN;
    public double WindowHeight { get; init; } = double.NaN;
    public bool WindowMaximized { get; init; } = false;

    // Funk-Echo journal window. Same rules as the main window (Echo prefix).
    public double EchoWindowLeft { get; init; } = double.NaN;
    public double EchoWindowTop { get; init; } = double.NaN;
    public double EchoWindowWidth { get; init; } = double.NaN;
    public double EchoWindowHeight { get; init; } = double.NaN;
    public bool EchoWindowMaximized { get; init; } = false;
    public bool EchoWindowOpen { get; init; } = false;

    // Map tab torn out into its own window.
    public double MapWindowLeft { get; init; } = double.NaN;
    public double MapWindowTop { get; init; } = double.NaN;
    public double MapWindowWidth { get; init; } = double.NaN;
    public double MapWindowHeight { get; init; } = double.NaN;
    public bool MapWindowMaximized { get; init; } = false;
    public bool MapWindowOpen { get; init; } = false;
}

public static class SettingsService
{
    public const string IniFileName = "meshhessen-client.ini";

    /// <summary>The folder of the settings file. The program folder; tests point it somewhere else.</summary>
    public static string? DirectoryOverride { get; set; }

    public static string IniFilePath => Path.Combine(DirectoryOverride ?? AppDomain.CurrentDomain.BaseDirectory, IniFileName);

    /// <summary>Reads and writes of the file, replaceable in tests (a file that cannot be read or written).</summary>
    public static Func<string, string[]> ReadLines { get; set; } = File.ReadAllLines;
    public static Action<string, IEnumerable<string>> WriteLines { get; set; } = File.WriteAllLines;

    /// <summary>The settings file exists but could not be read: what went wrong, and where the copy lies
    /// that was kept of it (null when not even a copy could be made).</summary>
    public sealed record LoadProblem(string Message, string? BackupPath);

    /// <summary>Set by <see cref="Load"/> when the file was there and could not be read; null after a good load.</summary>
    public static LoadProblem? LastLoadProblem { get; private set; }

    /// <summary>Why the last <see cref="Save"/> failed; null after a good save.</summary>
    public static string? LastSaveError { get; private set; }

    /// <summary>A save failed. Most saves happen on the side (a window moved, a filter changed) with no
    /// caller that could show anything: the main window listens here.</summary>
    public static event Action<string>? SaveFailed;

    private static readonly object FileLock = new();

    // The file on disk was unreadable and no copy could be made: the next save has to move it aside first.
    private static bool _unreadableFileStillInPlace;

    /// <summary>Marks a file whose node notes are written with escapes (<see cref="EncodeNote"/>). A file
    /// without the mark comes from a version that wrote notes as they were: read as they are.</summary>
    private const string NotesEncodingKey = "NotesEncoding";

    /// <summary>Keys written only under a condition (a window placement that was never captured) or read
    /// from older files. When they are not written they are meant to be gone, unlike a key this version
    /// does not know at all.</summary>
    private static readonly string[] ConditionalKeys =
    {
        "TileServerUrl",
        "WindowLeft", "WindowTop", "WindowWidth", "WindowHeight", "WindowMaximized",
        "EchoWindowLeft", "EchoWindowTop", "EchoWindowWidth", "EchoWindowHeight", "EchoWindowMaximized",
        "MapWindowLeft", "MapWindowTop", "MapWindowWidth", "MapWindowHeight", "MapWindowMaximized",
    };

    /// <summary>Prefixes of the per-node and list entries. An entry that is not written was removed by the user.</summary>
    private static readonly string[] ListPrefixes =
    {
        "NodeColor_", "NodeNote_", "PinnedNode_", "FavoriteNode_", "HiddenDm_", "NodeStationName_",
        "TcpRecent_", "TcpFavorite_", "MuteChannel_", "MuteDm_",
    };

    /// <summary>Line breaks and backslashes of a note as escapes, so the note stays one line of the file.</summary>
    public static string EncodeNote(string? note) =>
        (note ?? string.Empty).Replace("\\", "\\\\").Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");

    /// <summary>The reverse of <see cref="EncodeNote"/>. An escape it does not know stays as it is.</summary>
    public static string DecodeNote(string? stored)
    {
        if (string.IsNullOrEmpty(stored) || !stored.Contains('\\')) return stored ?? string.Empty;
        var text = new System.Text.StringBuilder(stored.Length);
        for (int i = 0; i < stored.Length; i++)
        {
            char c = stored[i];
            if (c == '\\' && i + 1 < stored.Length && stored[i + 1] is 'n' or '\\')
            {
                text.Append(stored[++i] == 'n' ? Environment.NewLine : "\\");
                continue;
            }
            text.Append(c);
        }
        return text.ToString();
    }

    /// <summary>The "key=value" lines of a settings file; section headers, comments and empty lines are skipped.</summary>
    private static Dictionary<string, string> ParseLines(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("[") || trimmed.StartsWith(";") || string.IsNullOrEmpty(trimmed))
                continue;

            var eq = trimmed.IndexOf('=');
            if (eq > 0)
                values[trimmed[..eq].Trim()] = trimmed[(eq + 1)..].Trim();
        }
        return values;
    }

    /// <summary>Keeps a copy of a settings file that cannot be read, next to it. Null when that fails too.</summary>
    private static string? KeepCopyOfUnreadableFile()
    {
        string backup = $"{IniFilePath}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
        try
        {
            File.Copy(IniFilePath, backup, overwrite: true);
            return backup;
        }
        catch (Exception ex)
        {
            Logger.Error($"Settings: no copy of the unreadable file could be made: {ex.Message}");
            return null;
        }
    }

    public static AppSettings Load()
    {
        var defaults = new AppSettings();  // all defaults defined on the record
        LastLoadProblem = null;

        try
        {
            if (!File.Exists(IniFilePath))
                return defaults;

            Dictionary<string, string> values;
            lock (FileLock) { values = ParseLines(ReadLines(IniFilePath)); }
            _unreadableFileStillInPlace = false;
            bool notesEncoded = values.TryGetValue(NotesEncodingKey, out var notesEncoding) && notesEncoding == "1";

            var lastComPort = values.TryGetValue("LastComPort", out var lcp) ? lcp : string.Empty;

            // Load node colors
            var nodeColors = new Dictionary<uint, string>();
            foreach (var key in values.Keys)
            {
                if (key.StartsWith("NodeColor_", StringComparison.OrdinalIgnoreCase))
                {
                    var nodeIdHex = key.Substring(10);
                    if (uint.TryParse(nodeIdHex, NumberStyles.HexNumber, null, out uint nodeId))
                    {
                        nodeColors[nodeId] = values[key];
                    }
                }
            }

            // Load node notes
            var nodeNotes = new Dictionary<uint, string>();
            foreach (var key in values.Keys)
            {
                if (key.StartsWith("NodeNote_", StringComparison.OrdinalIgnoreCase))
                {
                    var nodeIdHex = key.Substring(9);
                    if (uint.TryParse(nodeIdHex, NumberStyles.HexNumber, null, out uint nodeId))
                    {
                        nodeNotes[nodeId] = notesEncoded ? DecodeNote(values[key]) : values[key];
                    }
                }
            }

            // Load pinned nodes
            var pinnedNodes = new Dictionary<uint, bool>();
            foreach (var key in values.Keys)
            {
                if (key.StartsWith("PinnedNode_", StringComparison.OrdinalIgnoreCase))
                {
                    var nodeIdHex = key.Substring(11);
                    if (uint.TryParse(nodeIdHex, NumberStyles.HexNumber, null, out uint nodeId))
                    {
                        pinnedNodes[nodeId] = true;
                    }
                }
            }

            // Load favorite nodes
            var favoriteNodes = new Dictionary<uint, bool>();
            foreach (var key in values.Keys)
            {
                if (key.StartsWith("FavoriteNode_", StringComparison.OrdinalIgnoreCase))
                {
                    var nodeIdHex = key.Substring(13);
                    if (uint.TryParse(nodeIdHex, NumberStyles.HexNumber, null, out uint nodeId))
                    {
                        favoriteNodes[nodeId] = true;
                    }
                }
            }

            // Inline DM sidebar hides: HiddenDm_<nodeId hex>=<unix seconds>
            var hiddenDmPartners = new Dictionary<uint, long>();
            foreach (var key in values.Keys)
            {
                if (key.StartsWith("HiddenDm_", StringComparison.OrdinalIgnoreCase))
                {
                    var nodeIdHex = key.Substring(9);
                    if (uint.TryParse(nodeIdHex, NumberStyles.HexNumber, null, out uint nodeId)
                        && long.TryParse(values[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out long hiddenAt))
                    {
                        hiddenDmPartners[nodeId] = hiddenAt;
                    }
                }
            }

            // Muted conversations: MuteChannel_<hex of the UTF-8 channel name>=<until>, MuteDm_<nodeId hex>=<until>
            var mutedChannels = new Dictionary<string, long>(StringComparer.Ordinal);
            var mutedDmPartners = new Dictionary<uint, long>();
            foreach (var key in values.Keys)
            {
                if (!long.TryParse(values[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out long until) || until < 0)
                    continue;
                if (key.StartsWith("MuteChannel_", StringComparison.OrdinalIgnoreCase))
                {
                    try { mutedChannels[System.Text.Encoding.UTF8.GetString(Convert.FromHexString(key[12..]))] = until; }
                    catch (FormatException) { /* a damaged entry mutes nothing */ }
                }
                else if (key.StartsWith("MuteDm_", StringComparison.OrdinalIgnoreCase)
                         && uint.TryParse(key[7..], NumberStyles.HexNumber, null, out uint mutedNode))
                {
                    mutedDmPartners[mutedNode] = until;
                }
            }

            // Load per-node station names
            var nodeStationNames = new Dictionary<uint, string>();
            foreach (var key in values.Keys)
            {
                if (key.StartsWith("NodeStationName_", StringComparison.OrdinalIgnoreCase))
                {
                    var nodeIdHex = key.Substring(16);
                    if (uint.TryParse(nodeIdHex, NumberStyles.HexNumber, null, out uint nodeId))
                        nodeStationNames[nodeId] = values[key];
                }
            }

            // Migration: Convert old TileServerUrl to new format
            string osmUrl = defaults.OSMTileUrl;
            string osmTopoUrl = defaults.OSMTopoTileUrl;
            string osmDarkUrl = defaults.OSMDarkTileUrl;

            if (values.TryGetValue("TileServerUrl", out var oldTileServerUrl) && !string.IsNullOrWhiteSpace(oldTileServerUrl))
            {
                // Old format: just hostname without protocol
                // Convert to new format with https://
                osmUrl = $"https://{oldTileServerUrl}/osm/{{z}}/{{x}}/{{y}}.png";
                osmTopoUrl = $"https://{oldTileServerUrl}/opentopo/{{z}}/{{x}}/{{y}}.png";
                osmDarkUrl = $"https://{oldTileServerUrl}/dark/{{z}}/{{x}}/{{y}}.png";
            }

            // Load new individual URLs (override migration if present)
            if (values.TryGetValue("OSMTileUrl", out var osmUrlValue) && !string.IsNullOrWhiteSpace(osmUrlValue))
                osmUrl = osmUrlValue;
            if (values.TryGetValue("OSMTopoTileUrl", out var osmTopoUrlValue) && !string.IsNullOrWhiteSpace(osmTopoUrlValue))
                osmTopoUrl = osmTopoUrlValue;
            if (values.TryGetValue("OSMDarkTileUrl", out var osmDarkUrlValue) && !string.IsNullOrWhiteSpace(osmDarkUrlValue))
                osmDarkUrl = osmDarkUrlValue;

            return new AppSettings
            {
                DarkMode = values.TryGetValue("DarkMode", out var dm) && bool.TryParse(dm, out var dmBool) ? dmBool : defaults.DarkMode,
                ThemeMode = values.TryGetValue("ThemeMode", out var thm) ? thm : defaults.ThemeMode,
                UiScalePercent = values.TryGetValue("UiScalePercent", out var usp) && int.TryParse(usp, out var uspInt) ? UiScales.Normalize(uspInt) : defaults.UiScalePercent,
                StationName = values.TryGetValue("StationName", out var sn) ? sn : defaults.StationName,
                ShowEncryptedMessages = values.TryGetValue("ShowEncryptedMessages", out var se) && bool.TryParse(se, out var seBool) && seBool,
                MyLatitude = values.TryGetValue("MyLatitude", out var lat) && double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var latVal) ? latVal : defaults.MyLatitude,
                MyLongitude = values.TryGetValue("MyLongitude", out var lon) && double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lonVal) ? lonVal : defaults.MyLongitude,
                LastComPort = lastComPort,
                LastTcpHost = values.TryGetValue("LastTcpHost", out var tcpHost) ? tcpHost : defaults.LastTcpHost,
                TcpRecentHosts = ReadTcpEndpoints(values, "TcpRecent_"),
                TcpFavoriteHosts = ReadTcpEndpoints(values, "TcpFavorite_"),
                LastTcpPort = values.TryGetValue("LastTcpPort", out var tcpPort) && int.TryParse(tcpPort, out var tcpPortInt) ? tcpPortInt : defaults.LastTcpPort,
                MeshStickApiPort = values.TryGetValue("MeshStickApiPort", out var msPort) && int.TryParse(msPort, out var msPortInt) && msPortInt > 0 && msPortInt <= 65535 ? msPortInt : defaults.MeshStickApiPort,
                MeshStickMirrorRepo = values.TryGetValue("MeshStickMirrorRepo", out var msRepo) && !string.IsNullOrWhiteSpace(msRepo) ? msRepo.Trim() : defaults.MeshStickMirrorRepo,
                MapSource = values.TryGetValue("MapSource", out var mapSrc) ? mapSrc : defaults.MapSource,
                OSMTileUrl = osmUrl,
                OSMTopoTileUrl = osmTopoUrl,
                OSMDarkTileUrl = osmDarkUrl,
                NodeColors = nodeColors,
                NodeNotes = nodeNotes,
                LogVerbose = values.TryGetValue("LogVerbose", out var lvb) && bool.TryParse(lvb, out var lvbBool) && lvbBool,
                DebugMessages = values.TryGetValue("DebugMessages", out var dbg) && bool.TryParse(dbg, out var dbgBool) && dbgBool,
                DebugSerial = values.TryGetValue("DebugSerial", out var dbs) && bool.TryParse(dbs, out var dbsBool) && dbsBool,
                DebugLogSecrets = values.TryGetValue("DebugLogSecrets", out var dls) && bool.TryParse(dls, out var dlsBool) && dlsBool,
                DebugDevice = values.TryGetValue("DebugDevice", out var dbd) && bool.TryParse(dbd, out var dbdBool) && dbdBool,
                DebugBluetooth = values.TryGetValue("DebugBluetooth", out var dbb) && bool.TryParse(dbb, out var dbbBool) && dbbBool,
                DebugBleNodeLog = values.TryGetValue("DebugBleNodeLog", out var dbn) && bool.TryParse(dbn, out var dbnBool) && dbnBool,
                BleGentleMode = values.TryGetValue("BleGentleMode", out var bgm) && bool.TryParse(bgm, out var bgmBool) && bgmBool,
                FunkEchoScopeTtl = values.TryGetValue("FunkEchoScopeTtl", out var sttl) && int.TryParse(sttl, out var sttlInt) ? Math.Clamp(sttlInt, 30, 60) : 45,
                FunkEchoScopeBrightness = values.TryGetValue("FunkEchoScopeBrightness", out var sbr) && int.TryParse(sbr, out var sbrInt) ? Math.Clamp(sbrInt, 20, 100) : 25,
                FunkEchoScopeRouters = !(values.TryGetValue("FunkEchoScopeRouters", out var sro) && bool.TryParse(sro, out var sroBool)) || sroBool,
                AlertBellSound =!values.TryGetValue("AlertBellSound", out var abs) || !bool.TryParse(abs, out var absBool) || absBool,
                MessageToasts = !values.TryGetValue("MessageToasts", out var mtb) || !bool.TryParse(mtb, out var mtbBool) || mtbBool,
                DmStyle = values.TryGetValue("DmStyle", out var dmsv) ? dmsv : "window",
                OwnPositionSource = values.TryGetValue("OwnPositionSource", out var ops) && ops == "node" ? "node" : "client",
                HiddenDmPartners = hiddenDmPartners,
                MutedChannels = mutedChannels,
                MutedDmPartners = mutedDmPartners,
                DmAutoPopup = !values.TryGetValue("DmAutoPopup", out var dap) || !bool.TryParse(dap, out var dapBool) || dapBool,
                FunkEchoEnabled = !values.TryGetValue("FunkEchoEnabled", out var fee) || !bool.TryParse(fee, out var feeBool) || feeBool,
                FunkEchoTone = values.TryGetValue("FunkEchoTone", out var fet) && fet == "factual" ? "factual" : "casual",
                FunkEchoToasts = values.TryGetValue("FunkEchoToasts", out var fto) && bool.TryParse(fto, out var ftoBool) && ftoBool,
                FunkEchoQuiet = values.TryGetValue("FunkEchoQuiet", out var fq) && bool.TryParse(fq, out var fqBool) && fqBool,
                ObservatoryOnlineSource = values.TryGetValue("ObservatoryOnlineSource", out var oos) && bool.TryParse(oos, out var oosBool) && oosBool,
                ObservatoryWindowDays = values.TryGetValue("ObservatoryWindowDays", out var owd) && int.TryParse(owd, out var owdInt) && owdInt is 1 or 7 or 30 or 90 ? owdInt : defaults.ObservatoryWindowDays,
                ObservatoryHopLimit = values.TryGetValue("ObservatoryHopLimit", out var ohl) && int.TryParse(ohl, out var ohlInt) && ohlInt is >= 3 and <= 7 ? ohlInt : defaults.ObservatoryHopLimit,
                RadiationInSievert = values.TryGetValue("RadiationInSievert", out var ris) && bool.TryParse(ris, out var risBool) && risBool,
                Language = values.TryGetValue("Language", out var lang) && !string.IsNullOrEmpty(lang) ? lang : defaults.Language,
                EnableLocationLogging = values.TryGetValue("EnableLocationLogging", out var ell) && bool.TryParse(ell, out var ellBool) && ellBool,
                PinnedNodes = pinnedNodes,
                FavoriteNodes = favoriteNodes,
                TelemetryRetentionDays = values.TryGetValue("TelemetryRetentionDays", out var trd) && int.TryParse(trd, out var trdInt) ? trdInt : defaults.TelemetryRetentionDays,
                NodeKeyMismatchAction = values.TryGetValue("NodeKeyMismatchAction", out var pkm) && Enum.TryParse(pkm, out PskMismatchAction pkmVal) ? pkmVal : defaults.NodeKeyMismatchAction,
                SignalWeatherWindowHours = values.TryGetValue("SignalWeatherWindowHours", out var swh) && int.TryParse(swh, out var swhInt) ? swhInt : defaults.SignalWeatherWindowHours,
                SignalAntennaWindowDays = values.TryGetValue("SignalAntennaWindowDays", out var sad) && int.TryParse(sad, out var sadInt) ? sadInt : defaults.SignalAntennaWindowDays,
                PositionHistoryHours = values.TryGetValue("PositionHistoryHours", out var phh) && int.TryParse(phh, out var phhInt) ? phhInt : defaults.PositionHistoryHours,
                AutoTimeSyncOnConnect = !values.TryGetValue("AutoTimeSyncOnConnect", out var ats) || !bool.TryParse(ats, out var atsBool) || atsBool,
                TimeSyncDriftThresholdSeconds = values.TryGetValue("TimeSyncDriftThresholdSeconds", out var tsd) && int.TryParse(tsd, out var tsdInt) ? tsdInt : defaults.TimeSyncDriftThresholdSeconds,
                MapMode = values.TryGetValue("MapMode", out var mapMode) && !string.IsNullOrEmpty(mapMode) ? mapMode : defaults.MapMode,
                EnableMessageDb = values.TryGetValue("EnableMessageDb", out var emdb) && bool.TryParse(emdb, out var emdbBool) ? emdbBool : defaults.EnableMessageDb,
                MessageDbRetentionDays = values.TryGetValue("MessageDbRetentionDays", out var mdr) && int.TryParse(mdr, out var mdrInt) ? mdrInt : defaults.MessageDbRetentionDays,
                LastConnectionType = values.TryGetValue("LastConnectionType", out var lct) && !string.IsNullOrEmpty(lct) ? lct : defaults.LastConnectionType,
                LastBtDevice = values.TryGetValue("LastBtDevice", out var lbd) ? lbd : defaults.LastBtDevice,
                RemoteAdminTimeoutSeconds = values.TryGetValue("RemoteAdminTimeoutSeconds", out var rats) && int.TryParse(rats, out var ratsInt) ? ratsInt : defaults.RemoteAdminTimeoutSeconds,
                VirtualNodeEnabled = values.TryGetValue("VirtualNodeEnabled", out var vne) && bool.TryParse(vne, out var vneBool) && vneBool,
                VirtualNodePort = values.TryGetValue("VirtualNodePort", out var vnp) && int.TryParse(vnp, out var vnpInt) ? vnpInt : defaults.VirtualNodePort,
                VirtualNodeBlockAdmin = values.TryGetValue("VirtualNodeBlockAdmin", out var vnba) && bool.TryParse(vnba, out var vnbaBool) && vnbaBool,
                AutoConnectOnStart = values.TryGetValue("AutoConnectOnStart", out var acs) && bool.TryParse(acs, out var acsBool) && acsBool,
                NodeFilterLastSeenMinutes = values.TryGetValue("NodeFilterLastSeenMinutes", out var nfl) && int.TryParse(nfl, out var nflInt) ? nflInt : defaults.NodeFilterLastSeenMinutes,
                NodeFilterHideMqtt = values.TryGetValue("NodeFilterHideMqtt", out var nfm) && bool.TryParse(nfm, out var nfmBool) && nfmBool,
                NodeFilterOnlyFavorites = values.TryGetValue("NodeFilterOnlyFavorites", out var nff) && bool.TryParse(nff, out var nffBool) && nffBool,
                NodeFilterOnlyDirect = values.TryGetValue("NodeFilterOnlyDirect", out var nfd) && bool.TryParse(nfd, out var nfdBool) && nfdBool,
                NodeFilterShowIgnored = values.TryGetValue("NodeFilterShowIgnored", out var nfi) && bool.TryParse(nfi, out var nfiBool) && nfiBool,
                NodeStationNames = nodeStationNames,
                FancyNodeList = values.TryGetValue("FancyNodeList", out var fnl) && bool.TryParse(fnl, out var fnlBool) && fnlBool,
                FancyNodeListColorful = !values.TryGetValue("FancyNodeListColorful", out var fnc) || !bool.TryParse(fnc, out var fncBool) || fncBool,
                KioskModeEnabled = values.TryGetValue("KioskModeEnabled", out var kme) && bool.TryParse(kme, out var kmeBool) && kmeBool,
                KioskPasswordHash = values.TryGetValue("KioskPasswordHash", out var kph) ? kph : string.Empty,
                KioskLockedFeatures = values.TryGetValue("KioskLockedFeatures", out var klf) ? klf : string.Empty,
                MapRenderMode = values.TryGetValue("MapRenderMode", out var mrm) && !string.IsNullOrEmpty(mrm) ? mrm : defaults.MapRenderMode,
                VectorStyleOsmUrl = values.TryGetValue("VectorStyleOsmUrl", out var vso) && !string.IsNullOrWhiteSpace(vso) ? vso : defaults.VectorStyleOsmUrl,
                VectorStyleTopoUrl = values.TryGetValue("VectorStyleTopoUrl", out var vst) && !string.IsNullOrWhiteSpace(vst) ? vst : defaults.VectorStyleTopoUrl,
                VectorStyleDarkUrl = values.TryGetValue("VectorStyleDarkUrl", out var vsd) && !string.IsNullOrWhiteSpace(vsd) ? vsd : defaults.VectorStyleDarkUrl,
                MapOverlays = values.TryGetValue("MapOverlays", out var mov) ? mov : defaults.MapOverlays,
                MapLegendVisible = values.TryGetValue("MapLegendVisible", out var mlv) && bool.TryParse(mlv, out var mlvBool) ? mlvBool : defaults.MapLegendVisible,
                Terrain3D = values.TryGetValue("Terrain3D", out var t3d) && bool.TryParse(t3d, out var t3dBool) ? t3dBool : defaults.Terrain3D,
                MapPrecisionCircles = values.TryGetValue("MapPrecisionCircles", out var mpc) && bool.TryParse(mpc, out var mpcBool) && mpcBool,
                ShowEnvironmentData = values.TryGetValue("ShowEnvironmentData", out var sed) && bool.TryParse(sed, out var sedBool) && sedBool,
                EnvBoxMode = values.TryGetValue("EnvBoxMode", out var ebm) && !string.IsNullOrEmpty(ebm) ? ebm : defaults.EnvBoxMode,
                EnvShowHeatmap = values.TryGetValue("EnvShowHeatmap", out var esh) && bool.TryParse(esh, out var eshBool) && eshBool,
                EnvMetric = values.TryGetValue("EnvMetric", out var emk) && !string.IsNullOrEmpty(emk) ? emk : defaults.EnvMetric,
                EnvDisabledNodes = values.TryGetValue("EnvDisabledNodes", out var edn) ? edn : defaults.EnvDisabledNodes,
                WindowLeft = ReadFiniteDouble(values, "WindowLeft"),
                WindowTop = ReadFiniteDouble(values, "WindowTop"),
                WindowWidth = ReadFiniteDouble(values, "WindowWidth"),
                WindowHeight = ReadFiniteDouble(values, "WindowHeight"),
                WindowMaximized = values.TryGetValue("WindowMaximized", out var wmax) && bool.TryParse(wmax, out var wmaxBool) && wmaxBool,
                EchoWindowLeft = ReadFiniteDouble(values, "EchoWindowLeft"),
                EchoWindowTop = ReadFiniteDouble(values, "EchoWindowTop"),
                EchoWindowWidth = ReadFiniteDouble(values, "EchoWindowWidth"),
                EchoWindowHeight = ReadFiniteDouble(values, "EchoWindowHeight"),
                EchoWindowMaximized = values.TryGetValue("EchoWindowMaximized", out var emax) && bool.TryParse(emax, out var emaxBool) && emaxBool,
                EchoWindowOpen = values.TryGetValue("EchoWindowOpen", out var ewo) && bool.TryParse(ewo, out var ewoBool) && ewoBool,
                MapWindowLeft = ReadFiniteDouble(values, "MapWindowLeft"),
                MapWindowTop = ReadFiniteDouble(values, "MapWindowTop"),
                MapWindowWidth = ReadFiniteDouble(values, "MapWindowWidth"),
                MapWindowHeight = ReadFiniteDouble(values, "MapWindowHeight"),
                MapWindowMaximized = values.TryGetValue("MapWindowMaximized", out var mmap) && bool.TryParse(mmap, out var mmapBool) && mmapBool,
                MapWindowOpen = values.TryGetValue("MapWindowOpen", out var mwo) && bool.TryParse(mwo, out var mwoBool) && mwoBool
            };
        }
        catch (Exception ex)
        {
            // The file is there and could not be read. Defaults for this run, but the file must not be
            // lost to the next save: keep a copy, and say so (the main window shows LastLoadProblem).
            Logger.Error($"ERROR loading settings: {ex.Message}");
            string? backup = KeepCopyOfUnreadableFile();
            _unreadableFileStillInPlace = backup == null;
            LastLoadProblem = new LoadProblem(ex.Message, backup);
            return defaults;
        }
    }

    /// <summary>Numbered lines "<prefix><n>=host:port|name", in the order of their numbers.</summary>
    private static List<MeshhessenClient.Models.TcpEndpoint> ReadTcpEndpoints(Dictionary<string, string> values, string prefix)
    {
        var list = new List<MeshhessenClient.Models.TcpEndpoint>();
        var numbered = values.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(k[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .OrderBy(k => int.Parse(k[prefix.Length..], CultureInfo.InvariantCulture));
        foreach (var key in numbered)
            if (MeshhessenClient.Models.TcpEndpoint.Parse(values[key]) is { } endpoint && !list.Any(e => e.SameAddress(endpoint)))
                list.Add(endpoint);
        return list;
    }

    private static double ReadFiniteDouble(Dictionary<string, string> values, string key)
    {
        if (values.TryGetValue(key, out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value))
            return value;
        return double.NaN;
    }

    /// <summary>A value typed by the user must not break the line-based file.</summary>
    private static string OneLine(string value) => value.Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>A built-in address is not written as the user's choice: the file keeps the entry empty,
    /// and a later version with another built-in address is not pinned to the old one.</summary>
    private static string UnlessDefault(string value, string builtIn) =>
        string.Equals(value?.Trim(), builtIn, StringComparison.Ordinal) ? string.Empty : OneLine(value ?? string.Empty);

    /// <summary>Writes the settings. Returns false when that failed; the reason is in
    /// <see cref="LastSaveError"/> and goes to <see cref="SaveFailed"/>. The file is written next to the
    /// old one and then put in its place, so a crash or a full disk in the middle leaves the old file.
    /// Entries of the file this version does not know (written by a newer version) are kept.</summary>
    public static bool Save(AppSettings settings)
    {
        try
        {
            var ci = CultureInfo.InvariantCulture;
            var defaults = new AppSettings();
            var lines = new List<string>
            {
                "[App]",
                $"{NotesEncodingKey}=1",
                $"DarkMode={ThemeModes.IsDark(settings.Theme)}",
                $"ThemeMode={settings.Theme}",
                $"UiScalePercent={UiScales.Normalize(settings.UiScalePercent)}",
                $"StationName={OneLine(settings.StationName)}",
                $"ShowEncryptedMessages={settings.ShowEncryptedMessages}",
                $"MyLatitude={settings.MyLatitude.ToString("F7", ci)}",
                $"MyLongitude={settings.MyLongitude.ToString("F7", ci)}",
                $"LastComPort={settings.LastComPort}",
                $"LastTcpHost={settings.LastTcpHost}",
                $"LastTcpPort={settings.LastTcpPort}",
                $"MeshStickApiPort={settings.MeshStickApiPort}",
                $"MeshStickMirrorRepo={settings.MeshStickMirrorRepo}",
                $"MapSource={settings.MapSource}",
                $"OSMTileUrl={UnlessDefault(settings.OSMTileUrl, defaults.OSMTileUrl)}",
                $"OSMTopoTileUrl={UnlessDefault(settings.OSMTopoTileUrl, defaults.OSMTopoTileUrl)}",
                $"OSMDarkTileUrl={UnlessDefault(settings.OSMDarkTileUrl, defaults.OSMDarkTileUrl)}",
                $"LogVerbose={settings.LogVerbose}",
                $"DebugMessages={settings.DebugMessages}",
                $"DebugSerial={settings.DebugSerial}",
                $"DebugLogSecrets={settings.DebugLogSecrets}",
                $"DebugDevice={settings.DebugDevice}",
                $"DebugBluetooth={settings.DebugBluetooth}",
                $"DebugBleNodeLog={settings.DebugBleNodeLog}",
                $"BleGentleMode={settings.BleGentleMode}",
                $"FunkEchoScopeTtl={settings.FunkEchoScopeTtl}",
                $"FunkEchoScopeBrightness={settings.FunkEchoScopeBrightness}",
                $"FunkEchoScopeRouters={settings.FunkEchoScopeRouters}",
                $"AlertBellSound={settings.AlertBellSound}",
                $"MessageToasts={settings.MessageToasts}",
                $"DmStyle={settings.DmStyle}",
                $"OwnPositionSource={settings.OwnPositionSource}",
                $"DmAutoPopup={settings.DmAutoPopup}",
                $"FunkEchoEnabled={settings.FunkEchoEnabled}",
                $"FunkEchoTone={settings.FunkEchoTone}",
                $"FunkEchoToasts={settings.FunkEchoToasts}",
                $"FunkEchoQuiet={settings.FunkEchoQuiet}",
                $"ObservatoryOnlineSource={settings.ObservatoryOnlineSource}",
                $"ObservatoryWindowDays={settings.ObservatoryWindowDays}",
                $"ObservatoryHopLimit={settings.ObservatoryHopLimit}",
                $"RadiationInSievert={settings.RadiationInSievert}",
                $"Language={settings.Language}",
                $"EnableLocationLogging={settings.EnableLocationLogging}",
                $"TelemetryRetentionDays={settings.TelemetryRetentionDays}",
                $"NodeKeyMismatchAction={(int)settings.NodeKeyMismatchAction}",
                $"SignalWeatherWindowHours={settings.SignalWeatherWindowHours}",
                $"SignalAntennaWindowDays={settings.SignalAntennaWindowDays}",
                $"PositionHistoryHours={settings.PositionHistoryHours}",
                $"AutoTimeSyncOnConnect={settings.AutoTimeSyncOnConnect}",
                $"TimeSyncDriftThresholdSeconds={settings.TimeSyncDriftThresholdSeconds}",
                $"MapMode={settings.MapMode}",
                $"EnableMessageDb={settings.EnableMessageDb}",
                $"MessageDbRetentionDays={settings.MessageDbRetentionDays}",
                $"LastConnectionType={settings.LastConnectionType}",
                $"LastBtDevice={settings.LastBtDevice}",
                $"RemoteAdminTimeoutSeconds={settings.RemoteAdminTimeoutSeconds}",
                $"VirtualNodeEnabled={settings.VirtualNodeEnabled}",
                $"VirtualNodePort={settings.VirtualNodePort}",
                $"VirtualNodeBlockAdmin={settings.VirtualNodeBlockAdmin}",
                $"AutoConnectOnStart={settings.AutoConnectOnStart}",
                $"NodeFilterLastSeenMinutes={settings.NodeFilterLastSeenMinutes}",
                $"NodeFilterHideMqtt={settings.NodeFilterHideMqtt}",
                $"NodeFilterOnlyFavorites={settings.NodeFilterOnlyFavorites}",
                $"NodeFilterOnlyDirect={settings.NodeFilterOnlyDirect}",
                $"NodeFilterShowIgnored={settings.NodeFilterShowIgnored}",
                $"FancyNodeList={settings.FancyNodeList}",
                $"FancyNodeListColorful={settings.FancyNodeListColorful}",
                $"KioskModeEnabled={settings.KioskModeEnabled}",
                $"KioskPasswordHash={settings.KioskPasswordHash}",
                $"KioskLockedFeatures={settings.KioskLockedFeatures}",
                $"MapRenderMode={settings.MapRenderMode}",
                $"VectorStyleOsmUrl={UnlessDefault(settings.VectorStyleOsmUrl, defaults.VectorStyleOsmUrl)}",
                $"VectorStyleTopoUrl={UnlessDefault(settings.VectorStyleTopoUrl, defaults.VectorStyleTopoUrl)}",
                $"VectorStyleDarkUrl={UnlessDefault(settings.VectorStyleDarkUrl, defaults.VectorStyleDarkUrl)}",
                $"MapOverlays={settings.MapOverlays}",
                $"MapLegendVisible={settings.MapLegendVisible}",
                $"Terrain3D={settings.Terrain3D}",
                $"MapPrecisionCircles={settings.MapPrecisionCircles}",
                $"ShowEnvironmentData={settings.ShowEnvironmentData}",
                $"EnvBoxMode={settings.EnvBoxMode}",
                $"EnvShowHeatmap={settings.EnvShowHeatmap}",
                $"EnvMetric={settings.EnvMetric}",
                $"EnvDisabledNodes={settings.EnvDisabledNodes}"
            };

            void WritePlacement(string prefix, double left, double top, double width, double height, bool maximized)
            {
                if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(width) || !double.IsFinite(height))
                    return;
                lines.Add($"{prefix}Left={left.ToString("0.##", ci)}");
                lines.Add($"{prefix}Top={top.ToString("0.##", ci)}");
                lines.Add($"{prefix}Width={width.ToString("0.##", ci)}");
                lines.Add($"{prefix}Height={height.ToString("0.##", ci)}");
                lines.Add($"{prefix}Maximized={maximized}");
            }
            WritePlacement("Window", settings.WindowLeft, settings.WindowTop, settings.WindowWidth, settings.WindowHeight, settings.WindowMaximized);
            WritePlacement("EchoWindow", settings.EchoWindowLeft, settings.EchoWindowTop, settings.EchoWindowWidth, settings.EchoWindowHeight, settings.EchoWindowMaximized);
            WritePlacement("MapWindow", settings.MapWindowLeft, settings.MapWindowTop, settings.MapWindowWidth, settings.MapWindowHeight, settings.MapWindowMaximized);
            lines.Add($"EchoWindowOpen={settings.EchoWindowOpen}");
            lines.Add($"MapWindowOpen={settings.MapWindowOpen}");

            // Save node colors
            foreach (var kvp in settings.NodeColors)
            {
                lines.Add($"NodeColor_{kvp.Key:X8}={kvp.Value}");
            }

            // Save node notes
            foreach (var kvp in settings.NodeNotes)
            {
                lines.Add($"NodeNote_{kvp.Key:X8}={EncodeNote(kvp.Value)}");
            }

            // Save pinned nodes
            foreach (var kvp in settings.PinnedNodes.Where(p => p.Value))
            {
                lines.Add($"PinnedNode_{kvp.Key:X8}=true");
            }

            foreach (var kvp in settings.HiddenDmPartners)
                lines.Add($"HiddenDm_{kvp.Key:X8}={kvp.Value.ToString(CultureInfo.InvariantCulture)}");

            // Muted conversations. The channel name goes into the key as hex: a name may hold "=" or a blank.
            foreach (var kvp in settings.MutedChannels.Where(m => m.Value >= 0))
                lines.Add($"MuteChannel_{Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(kvp.Key))}={kvp.Value.ToString(CultureInfo.InvariantCulture)}");
            foreach (var kvp in settings.MutedDmPartners.Where(m => m.Value >= 0))
                lines.Add($"MuteDm_{kvp.Key:X8}={kvp.Value.ToString(CultureInfo.InvariantCulture)}");

            for (int i = 0; i < settings.TcpRecentHosts.Count; i++)
                lines.Add($"TcpRecent_{i.ToString(CultureInfo.InvariantCulture)}={OneLine(settings.TcpRecentHosts[i].Serialize())}");
            for (int i = 0; i < settings.TcpFavoriteHosts.Count; i++)
                lines.Add($"TcpFavorite_{i.ToString(CultureInfo.InvariantCulture)}={OneLine(settings.TcpFavoriteHosts[i].Serialize())}");

            // Save favorite nodes
            foreach (var kvp in settings.FavoriteNodes.Where(p => p.Value))
            {
                lines.Add($"FavoriteNode_{kvp.Key:X8}=true");
            }

            // Save per-node station names
            foreach (var kvp in settings.NodeStationNames.Where(p => !string.IsNullOrEmpty(p.Value)))
                lines.Add($"NodeStationName_{kvp.Key:X8}={OneLine(kvp.Value)}");

            lock (FileLock)
            {
                lines.AddRange(UnknownEntriesOfTheFile(lines));
                WriteAtomically(lines);
            }
            LastSaveError = null;
            Logger.Info($"Settings saved to {IniFilePath}");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"ERROR saving settings: {ex.Message}");
            LastSaveError = ex.Message;
            try { SaveFailed?.Invoke(ex.Message); }
            catch (Exception handlerError) { Logger.Error($"Settings: SaveFailed handler: {handlerError.Message}"); }
            return false;
        }
    }

    private static string KeyOf(string line)
    {
        int eq = line.IndexOf('=');
        return eq > 0 ? line[..eq].Trim() : string.Empty;
    }

    /// <summary>
    /// The entries of the file on disk that this version does not write: settings of a newer version, which
    /// an older one used to drop on its first save. Not kept: entries of the per-node lists (an entry that
    /// is not written was removed) and the keys this version writes only under a condition.
    /// A file that is there but cannot be read is not overwritten: it is moved aside first, and when even
    /// that fails the save fails.
    /// </summary>
    private static List<string> UnknownEntriesOfTheFile(List<string> lines)
    {
        var kept = new List<string>();
        if (!File.Exists(IniFilePath)) return kept;

        Dictionary<string, string> onDisk;
        try
        {
            if (_unreadableFileStillInPlace) throw new IOException("the settings file could not be read at start");
            onDisk = ParseLines(ReadLines(IniFilePath));
        }
        catch (Exception ex)
        {
            string aside = $"{IniFilePath}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
            try { File.Move(IniFilePath, aside, overwrite: true); }
            catch (Exception moveError)
            {
                throw new IOException($"the existing settings file cannot be read ({ex.Message}) and cannot be moved aside ({moveError.Message}); it is left untouched");
            }
            _unreadableFileStillInPlace = false;
            Logger.Warn($"Settings: the existing file could not be read ({ex.Message}); kept as {aside}");
            return kept;
        }

        var written = new HashSet<string>(lines.Select(KeyOf), StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in onDisk)
        {
            if (written.Contains(key)) continue;
            if (ConditionalKeys.Contains(key, StringComparer.OrdinalIgnoreCase)) continue;
            if (ListPrefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
            kept.Add($"{key}={value}");
        }
        return kept;
    }

    /// <summary>Writes the lines to a file next to the settings file and puts it in its place in one step.</summary>
    private static void WriteAtomically(List<string> lines)
    {
        string target = IniFilePath;
        string temp = target + ".tmp";
        try
        {
            WriteLines(temp, lines);
            // A virus scanner or an indexer may hold the old file for a moment: try a few times before
            // the save counts as failed.
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (!File.Exists(target)) { File.Move(temp, target); return; }
                    try { File.Replace(temp, target, null); }
                    catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
                    {
                        // File.Replace is not available on every file system (some network shares, FAT)
                        File.Move(temp, target, overwrite: true);
                    }
                    return;
                }
                catch (Exception ex) when (attempt < 3 && ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(40);
                }
            }
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* the leftover is harmless */ }
        }
    }
}
