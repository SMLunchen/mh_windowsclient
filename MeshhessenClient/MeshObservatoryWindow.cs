using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MeshhessenClient.Controls;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using MeshhessenClient.Services.Observatory;

namespace MeshhessenClient;

/// <summary>What the map of the observatory shows.</summary>
public enum ObservatoryLayer { Topology, Critical, Coverage, Planning }

/// <summary>What the main window knows and the observatory needs for one evaluation.</summary>
public sealed record ObservatoryContext(
    uint OwnNodeId, IReadOnlyList<GraphNodeInput> LiveNodes, int HopLimit, int ShortHours, int LongDays,
    Dictionary<uint, string> NodeNames, string Preset = "", double SensitivityDbm = double.NaN);

/// <summary>
/// Mesh Observatory, stage 1: one window for the state of the mesh as far as it was observed. Key figures,
/// the observed radio links on the map, a list "needs attention", and for a chosen node its links and
/// what its failure would cut off. Opens from the Mesh Health block of the main window.
/// The window computes nothing by itself: graph, structure and findings come from
/// <see cref="MeshGraph"/>, <see cref="GraphAnalysis"/> and <see cref="ObservatoryFindings"/>.
/// </summary>
public sealed class MeshObservatoryWindow : Window
{
    private static string Loc(string key) => Application.Current.TryFindResource(key) as string ?? key;
    private static string Fmt(string key, params object[] args)
    {
        try { return string.Format(Loc(key), args); } catch (FormatException) { return Loc(key); }
    }

    private readonly TelemetryDatabaseService _db;
    private readonly Func<ObservatoryContext> _context;
    private readonly Action<uint>? _openNodeInfo, _openTraceroute;
    /// <summary>Asks a node for its position over the radio; false = nothing was sent (not connected).</summary>
    private readonly Func<uint, bool>? _requestPosition;

    private readonly ObservatoryMapView _map = new();
    // The scroll bar of the theme lies over the content: keep the cards clear of it.
    private readonly StackPanel _findingsPanel = new() { Margin = new Thickness(0, 0, 14, 0) };
    private readonly StackPanel _selectionPanel = new() { Margin = new Thickness(0, 0, 14, 0) };
    private readonly UniformGrid _kpiGrid = new() { Rows = 1, Columns = 5, Margin = new Thickness(8, 0, 8, 8) };
    private readonly TextBlock _statusText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _onlineStatus = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly CheckBox _onlineCheck = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _fetchButton = new() { Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
    private readonly Button _clearButton = new() { Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), Visibility = Visibility.Collapsed };
    private bool _hasStoredMapData;
    private readonly ComboBox _windowCombo = new() { MinWidth = 110, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(2) };
    /// <summary>Runs only while a traceroute a finding offered is waiting for its answer.</summary>
    private readonly DispatcherTimer _pendingTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _refreshOnReturn;

    private MeshGraph? _graph;
    private GraphSummary? _summary;
    /// <summary>What each node carries, the heaviest first (see <see cref="NodeLoad"/>).</summary>
    private IReadOnlyList<NodeLoad> _loads = Array.Empty<NodeLoad>();
    /// <summary>The hop limit the user chose for the computation (3 to 7): what a node carries, and who
    /// falls out of reach in a failure simulation. Not our own node's setting, which says nothing about
    /// the other senders in the mesh.</summary>
    private int _hops = GraphAnalysis.DefaultHopLimit;
    private int HopLimit => _hops;
    private readonly ComboBox _hopCombo = new() { MinWidth = 62, VerticalAlignment = VerticalAlignment.Center };
    private ObservatoryContext? _ctx;
    private IReadOnlyList<GraphNodeInput> _inputNodes = Array.Empty<GraphNodeInput>();
    private IReadOnlyList<GraphLinkInput> _inputLinks = Array.Empty<GraphLinkInput>();

    // layers, coverage and planning
    private ObservatoryLayer _layer = ObservatoryLayer.Topology;
    private readonly Dictionary<ObservatoryLayer, ToggleButton> _layerButtons = new();
    private readonly Func<double, double, double, double, Task<Func<double, double, double?>?>> _terrainLoader;
    private Func<double, double, double?>? _terrain;
    private bool _terrainTried;
    private int _computeVersion;
    private PlannedNode? _plan;
    private double _planHeight = LinkPredictor.DefaultHeightM, _planGain = LinkPredictor.ReferenceGainDbi;   // a node set out in the open
    private string _planRole = "ROUTER";
    private bool _planDirectional;
    private double _planBeam = 60, _planOrientation;
    /// <summary>Forest around a planned site is looked up in the base map and counted. The user can switch
    /// that off (a clearing the map does not know, a mast that stands free).</summary>
    private bool _planForest = true;
    /// <summary>Buildings around a planned site are looked up in the base map and counted, like forest.
    /// Off for a site the map draws wrongly, or to see what the buildings cost.</summary>
    private bool _planBuilt = true;
    /// <summary>Transmit power and cable loss of a planned node, for the link budget.</summary>
    private double _planTx = LinkBudget.ReferenceTxDbm, _planCable;
    private LinkSettings Budget => new(_planTx, _planCable, _ctx?.SensitivityDbm ?? double.NaN, _ctx?.Preset ?? string.Empty);
    private string BudgetLine(LinkSettings b) => Fmt("StrObsBudget", b.Preset.Length > 0 ? b.Preset : Loc("StrObsBudgetRefPreset"), b.Sensitivity, b.TxPowerDbm, b.CableLossDb, LinkBudget.PlausibleMarginDb);
    private readonly Func<double, double, double, double, Task<Func<double, double, bool?>?>>? _forestLoader;
    private readonly Func<double, double, double, double, Task<PlanTerrain?>>? _planTerrainLoader;
    private readonly Func<double, double, double, double, Task<Func<double, double, byte?>?>>? _landUseLoader;
    private readonly Func<double, double, Task<BuildingMap?>>? _buildingLoader;
    private PlanTerrain? _fineTerrain;
    private (double, double, double, double)? _fineTerrainFor;

    /// <summary>The terrain a plan is computed with: the fine models for the given box where the tile
    /// server has them, the coarse grid of the whole area underneath. The existing mesh stays on the
    /// coarse grid: with blurred positions a finer one changes nothing there.</summary>
    private async Task<(Func<double, double, double?>? Elev, Func<double, double, double>? Canopy, PlanTerrain? Fine)> PlanTerrainAsync(
        double minLat, double minLon, double maxLat, double maxLon)
    {
        var coarse = await TerrainAsync();
        PlanTerrain? fine = null;
        var box = (Math.Round(minLat, 3), Math.Round(minLon, 3), Math.Round(maxLat, 3), Math.Round(maxLon, 3));
        if (_fineTerrainFor == box) fine = _fineTerrain;
        else if (_planTerrainLoader != null)
        {
            try { fine = await _planTerrainLoader(minLat, minLon, maxLat, maxLon); }
            catch (Exception ex) { Logger.Warn($"[Observatory] fine terrain not available: {ex.Message}"); }
            if (fine != null) { _fineTerrain = fine; _fineTerrainFor = box; }
        }
        if (fine == null) return (coarse, null, null);
        Func<double, double, double?> elev = coarse == null ? fine.Elevation : (lat, lon) => fine.Elevation(lat, lon) ?? coarse(lat, lon);
        return (elev, fine.Canopy, fine);
    }

    private TextBlock TerrainLine(PlanTerrain? fine, bool any) => Text(Loc(
        fine == null ? (any ? "StrObsTerrainCoarse" : "StrObsTerrainNone")
        : fine.Ground && fine.Copernicus ? "StrObsTerrainGroundAnd30" : fine.Ground ? "StrObsTerrainGround" : "StrObsTerrain30"), 11, Theme.TextFaint);

    /// <summary>Where forest is, for a bounding box. Null = switched off, or no data.</summary>
    private async Task<Func<double, double, bool?>?> ForestAsync(double minLat, double minLon, double maxLat, double maxLon)
    {
        if (!_planForest || _forestLoader == null) return null;
        try { return await _forestLoader(minLat, minLon, maxLat, maxLon); }
        catch (Exception ex) { Logger.Warn($"[Observatory] forest data not available: {ex.Message}"); return null; }
    }

    /// <summary>What the forest data say about one site, as a line for the result.</summary>
    private TextBlock? ForestLine(Func<double, double, bool?>? forest, double lat, double lon, double heightM)
    {
        if (!_planForest) return null;
        bool? inForest = forest?.Invoke(lat, lon);
        return inForest == null ? Text(Loc("StrObsPlanForestNoData"), 11.5, Theme.TextMuted)
             : inForest == false ? Text(Loc("StrObsPlanForestNone"), 11.5, Theme.TextMuted)
             : heightM >= LinkPredictor.ForestHeightM ? Text(Fmt("StrObsPlanForestAbove", LinkPredictor.ForestHeightM), 11.5, Theme.TextMuted)
             : Text(Fmt("StrObsPlanForestOn", LinkPredictor.ForestLossDbBelowCrowns, LinkPredictor.ForestHeightM), 11.5, Theme.Warn);
    }
    /// <summary>Where built-up area is, for a bounding box. Null = switched off, or no data.</summary>
    private async Task<Func<double, double, byte?>?> LandUseAsync(double minLat, double minLon, double maxLat, double maxLon)
    {
        if (!_planBuilt || _landUseLoader == null) return null;
        try { return await _landUseLoader(minLat, minLon, maxLat, maxLon); }
        catch (Exception ex) { Logger.Warn($"[Observatory] land-use data not available: {ex.Message}"); return null; }
    }

    /// <summary>What the buildings around one planned site cost: from the single buildings of the map where
    /// they can be loaded, otherwise from the land-use class. Null = switched off, or no data for the site.</summary>
    private async Task<(SiteClutter? Clutter, BuildingMap? Map)> SiteClutterAsync(double lat, double lon, double heightM, PlanTerrain? fine)
    {
        if (!_planBuilt) return (null, null);
        BuildingMap? map = null;
        if (_buildingLoader != null)
        {
            try { map = await _buildingLoader(lat, lon); }
            catch (Exception ex) { Logger.Warn($"[Observatory] building data not available: {ex.Message}"); }
        }
        if (map != null && await Task.Run(() => Clutter.FromBuildings(map, fine?.BareGround, lat, lon, heightM)) is { } single) return (single, map);
        var landUse = await LandUseAsync(lat - 0.01, lon - 0.015, lat + 0.01, lon + 0.015);
        return (Clutter.FromLandUse(landUse, lat, lon, heightM), null);
    }

    /// <summary>What the building data say about one site, as lines for the result.</summary>
    private IEnumerable<TextBlock> BuiltLines(SiteClutter? clutter, BuildingMap? map)
    {
        if (!_planBuilt) yield break;
        if (clutter == null) { yield return Text(Loc("StrObsPlanBuiltNoData"), 11.5, Theme.TextMuted); yield break; }
        if (clutter.BelowOwnRoof)
            yield return Text(Fmt("StrObsPlanBuiltBelowRoof", clutter.OwnBuildingM!.Value, Clutter.MaxLossDb), 11.5, Theme.Warn);
        else if (clutter.MaxDb < 1)
            yield return Text(clutter.OwnBuildingM is double roof ? Fmt("StrObsPlanBuiltOnRoof", roof) : Loc("StrObsPlanBuiltClear"), 11.5, Theme.TextMuted);
        else
        {
            if (clutter.OwnBuildingM is double roof) yield return Text(Fmt("StrObsPlanBuiltOnRoof", roof), 11.5, Theme.TextMuted);
            yield return Text(Fmt("StrObsPlanBuiltOn", clutter.MaxDb, clutter.MeanDb, clutter.ClearBins, SiteClutter.BinCount), 11.5, Theme.Warn);
        }
        yield return clutter.FromBuildings && map != null
            ? Text(Fmt(map.TypicalFromMap ? "StrObsPlanBuiltSourceMap" : "StrObsPlanBuiltSourceMapNominal", Clutter.BuildingReachM, map.EstimatedShare * 100, map.TypicalHeightM), 11, Theme.TextFaint)
            : Text(Fmt("StrObsPlanBuiltSourceClass", Clutter.ResidentialHeightM, Clutter.DenseHeightM), 11, Theme.TextFaint);
    }

    // chains of nodes between two ends
    private RoutePlan? _route;
    private Func<double, double, byte?>? _routeLandUse;
    private Func<double, double, bool?>? _routeForest;
    private LinkSettings _routeBudget = new();
    private PlanTerrain? _routeTerrain;
    private Func<double, double, double?>? _routeElev;
    private CoverageRaster? _routeCoverage;
    /// <summary>Choosing the two ends of a connection by two clicks: 0 = not, 1 = the first is asked for, 2 = the second.</summary>
    private int _routePick;
    private uint _routeFirst;
    /// <summary>The node whose antenna the user is entering right now (0 = none).</summary>
    private uint _antennaEdit;
    private int _routeSel;

    // nodes without a position: not on the map, listed here instead
    private Border? _unlocatedChip;
    private readonly TextBlock _unlocatedText = new() { FontSize = 11.5 };
    private bool _showUnlocated;
    /// <summary>When this window asked a node for its position (one packet per click, nothing by itself).</summary>
    private readonly Dictionary<uint, DateTime> _positionAsked = new();
    private uint _positionNotSent;
    /// <summary>How long an asked node is given before the request counts as unanswered.</summary>
    public static readonly TimeSpan PositionAnswerTime = TimeSpan.FromMinutes(3);
    private Border? _banner;
    private readonly TextBlock _bannerText = new() { FontSize = 12 };
    private uint _pinNode;                                   // a node whose site the next click on the map sets
    private DateTime _lastRefresh = DateTime.MinValue;
    private readonly StackPanel _planResults = new();
    private Border? _planControls, _planResultsCard;      // built once and re-used: an element can only have one parent
    private int _days;
    private bool _onlineOn;
    private bool _busy, _again, _settingUi;
    private MapImportResult? _lastImport;

    /// <summary>The user switched the online source on or off. The owner decides (it asks first), stores
    /// the setting and answers with <see cref="SetOnlineState"/>.</summary>
    public event Action<bool>? OnlineToggleRequested;
    public event Action? FetchRequested;
    /// <summary>The user wants the stored data of the online source deleted. Offered only while the source
    /// is off: switching it off hides the data, it does not delete it.</summary>
    public event Action? ClearStoredRequested;
    public event Action<int>? WindowDaysChanged;
    /// <summary>The user chose another hop limit for the computation.</summary>
    public event Action<int>? HopLimitChanged;

    public MeshObservatoryWindow(TelemetryDatabaseService db, Func<ObservatoryContext> context,
        Func<BruTile.ITileSource?> tileSource, int windowDays, bool onlineOn,
        Action<uint>? openNodeInfo = null, Action<uint>? openTraceroute = null,
        Func<double, double, double, double, Task<Func<double, double, double?>?>>? terrainLoader = null,
        Func<uint, bool>? requestPosition = null, int hopLimit = GraphAnalysis.DefaultHopLimit,
        Func<double, double, double, double, Task<Func<double, double, bool?>?>>? forestLoader = null,
        Func<double, double, double, double, Task<PlanTerrain?>>? planTerrainLoader = null,
        Func<double, double, double, double, Task<Func<double, double, byte?>?>>? landUseLoader = null,
        Func<double, double, Task<BuildingMap?>>? buildingLoader = null)
    {
        _landUseLoader = landUseLoader;
        _buildingLoader = buildingLoader;
        _forestLoader = forestLoader;
        _planTerrainLoader = planTerrainLoader;
        _requestPosition = requestPosition;
        _hops = Math.Clamp(hopLimit, GraphAnalysis.MinHopChoice, GraphAnalysis.MaxHopChoice);
        _db = db;
        // terrain heights for a bounding box; the default asks the terrain tiles of the configured map server
        _terrainLoader = terrainLoader ?? (async (minLat, minLon, maxLat, maxLon) =>
        {
            var grid = await TerrainService.Instance.LoadGridAsync(minLat, minLon, maxLat, maxLon);
            return grid == null ? null : grid.ElevationAt;
        });
        _context = context;
        _openNodeInfo = openNodeInfo;
        _openTraceroute = openTraceroute;
        _days = windowDays is 1 or 7 or 30 or 90 ? windowDays : 7;
        _onlineOn = onlineOn;

        Title = Loc("StrObsTitle");
        Width = 1240; Height = 800; MinWidth = 900; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // every colour of the window is a key of the colour vocabulary: it follows the colour scheme by itself
        SetResourceReference(BackgroundProperty, Theme.Bg);
        SetResourceReference(ForegroundProperty, Theme.Text);
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, true);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = BuildHeader();
        root.Children.Add(header);
        Grid.SetRow(_kpiGrid, 1);
        root.Children.Add(_kpiGrid);

        var main = new Grid { Margin = new Thickness(8, 0, 8, 0) };
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        _map.IsDark = Theme.IsDark;                          // the veil of the map; the map follows a change by itself
        _map.SetTileSource(tileSource);
        _map.NewSiteFormat = Loc("StrObsRouteNewName");
        _map.NodeClicked += OnMapNodeClicked;
        _map.MapClicked += OnMapClicked;
        var mapArea = new Grid();
        mapArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mapArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mapArea.Children.Add(BuildLayerBar());
        var mapBorder = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _map, ClipToBounds = true };
        mapBorder.SetResourceReference(Border.BorderBrushProperty, Theme.Border);
        Grid.SetRow(mapBorder, 1);
        mapArea.Children.Add(mapBorder);
        _banner = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            Child = _bannerText,
        };
        _banner.SetResourceReference(Border.BackgroundProperty, Theme.Glass);
        _banner.SetResourceReference(Border.BorderBrushProperty, Theme.Brand);
        _bannerText.SetResourceReference(TextBlock.ForegroundProperty, Theme.Text);
        Grid.SetRow(_banner, 1);
        mapArea.Children.Add(_banner);
        _unlocatedText.SetResourceReference(TextBlock.ForegroundProperty, Theme.Text);
        _unlocatedChip = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(10, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Cursor = System.Windows.Input.Cursors.Hand,
            Visibility = Visibility.Collapsed, Child = _unlocatedText, ToolTip = Loc("StrObsUnlocatedTip"),
        };
        _unlocatedChip.SetResourceReference(Border.BackgroundProperty, Theme.Glass);
        _unlocatedChip.SetResourceReference(Border.BorderBrushProperty, Theme.Border);
        _unlocatedChip.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowUnlocated(); };
        Grid.SetRow(_unlocatedChip, 1);
        mapArea.Children.Add(_unlocatedChip);
        main.Children.Add(mapArea);
        var side = BuildSidePanel();
        Grid.SetColumn(side, 1);
        main.Children.Add(side);
        Grid.SetRow(main, 2);
        root.Children.Add(main);

        var footer = BuildFooter();
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);
        Content = root;

        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        _pendingTimer.Tick += (_, _) => Refresh();
        _routeReplanTimer.Tick += (_, _) => { _routeReplanTimer.Stop(); _ = ReplanRouteAsync(); };
        Closed += (_, _) => { _timer.Stop(); _pendingTimer.Stop(); _routeReplanTimer.Stop(); };
        // back from the traceroute window: what was asked for and measured in between belongs into the picture
        Activated += (_, _) =>
        {
            if (!IsLoaded || !_refreshOnReturn && DateTime.UtcNow - _lastRefresh <= TimeSpan.FromSeconds(20)) return;
            _refreshOnReturn = false;
            Refresh();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            if (_pinNode != 0) { EndPin(); e.Handled = true; }
            else if (_routePick != 0) { _routePick = 0; UpdateBanner(); e.Handled = true; }
        };
    }

    // ── layout ──

    /// <summary>A line of text. <paramref name="color"/> is a key of the colour vocabulary (<see cref="Theme"/>),
    /// null = normal text.</summary>
    private TextBlock Text(string text, double size = 12, string? color = null, bool bold = false, bool wrap = true)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, color ?? Theme.Text);
        return block;
    }

    /// <summary>A line of text in a data colour: the colour of the mark the map draws for the same thing.</summary>
    private TextBlock DataText(string text, double size, Color color)
    {
        var block = Text(text, size);
        block.Foreground = DataColors.Paint(color);
        return block;
    }

    private Border Card(UIElement child, Thickness? margin = null)
    {
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = margin ?? new Thickness(0, 0, 0, 6), Child = child,
        };
        card.SetResourceReference(Border.BackgroundProperty, Theme.Surface);
        card.SetResourceReference(Border.BorderBrushProperty, Theme.Border);
        return card;
    }

    private FrameworkElement BuildHeader()
    {
        var grid = new Grid { Margin = new Thickness(12, 10, 12, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(Text(Loc("StrObsTitle"), 18, bold: true));
        left.Children.Add(Text(Loc("StrObsSubtitle"), 11.5, Theme.TextMuted));
        grid.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(Text(Loc("StrObsWindow"), 12, Theme.TextMuted, wrap: false));
        ((TextBlock)right.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        ((TextBlock)right.Children[0]).Margin = new Thickness(0, 0, 6, 0);
        foreach (var (days, key) in new[] { (1, "StrObsWin1"), (7, "StrObsWin7"), (30, "StrObsWin30"), (90, "StrObsWin90") })
            _windowCombo.Items.Add(new ComboBoxItem { Content = Loc(key), Tag = days, IsSelected = days == _days });
        _windowCombo.SelectionChanged += (_, _) =>
        {
            if (_settingUi || _windowCombo.SelectedItem is not ComboBoxItem { Tag: int d } || d == _days) return;
            _days = d;
            WindowDaysChanged?.Invoke(d);
            Refresh();
        };
        right.Children.Add(_windowCombo);
        // the hop limit of the computation: what a node carries, and who falls out of reach when one fails
        var hopLabel = Text(Loc("StrObsHops"), 12, Theme.TextMuted, wrap: false);
        hopLabel.VerticalAlignment = VerticalAlignment.Center;
        hopLabel.Margin = new Thickness(12, 0, 6, 0);
        right.Children.Add(hopLabel);
        for (int h = GraphAnalysis.MinHopChoice; h <= GraphAnalysis.MaxHopChoice; h++)
            _hopCombo.Items.Add(new ComboBoxItem { Content = h.ToString(), Tag = h, IsSelected = h == _hops });
        _hopCombo.ToolTip = Fmt("StrObsHopsTip", "?");
        _hopCombo.SelectionChanged += (_, _) =>
        {
            if (_settingUi || _hopCombo.SelectedItem is not ComboBoxItem { Tag: int h } || h == _hops) return;
            _hops = h;
            HopLimitChanged?.Invoke(h);
            Refresh();
        };
        right.Children.Add(_hopCombo);
        var fit = new Button { Content = Loc("StrObsFit"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
        fit.Click += (_, _) => _map.FitToGraph();
        right.Children.Add(fit);
        var refresh = new Button { Content = Loc("StrObsRefresh"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
        refresh.Click += (_, _) => Refresh();
        right.Children.Add(refresh);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private FrameworkElement BuildLayerBar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (layer, key, tip) in new[]
        {
            (ObservatoryLayer.Topology, "StrObsLayerTopology", "StrObsLayerTopologyTip"), (ObservatoryLayer.Critical, "StrObsLayerCritical", "StrObsLayerCriticalTip"),
            (ObservatoryLayer.Coverage, "StrObsLayerCoverage", "StrObsLayerCoverageTip"), (ObservatoryLayer.Planning, "StrObsLayerPlanning", "StrObsLayerPlanningTip"),
        })
        {
            var b = new ToggleButton { Content = Loc(key), ToolTip = Loc(tip), IsChecked = layer == _layer, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(12, 3, 12, 3) };
            var captured = layer;
            b.Click += (_, _) => SetLayer(captured);
            _layerButtons[layer] = b;
            bar.Children.Add(b);
        }
        return bar;
    }

    private FrameworkElement BuildSidePanel()
    {
        var grid = new Grid { Margin = new Thickness(8, 0, 0, 0) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var top = new DockPanel();
        var h1 = Text(Loc("StrObsNeedsAttention"), 13, bold: true);
        h1.Margin = new Thickness(2, 0, 0, 6);
        DockPanel.SetDock(h1, Dock.Top);
        top.Children.Add(h1);
        top.Children.Add(new ScrollViewer { Content = _findingsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) });
        grid.Children.Add(top);

        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var h2 = Text(Loc("StrObsSelection"), 13, bold: true);
        h2.Margin = new Thickness(2, 0, 0, 6);
        DockPanel.SetDock(h2, Dock.Top);
        bottom.Children.Add(h2);
        bottom.Children.Add(new ScrollViewer { Content = _selectionPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) });
        Grid.SetRow(bottom, 1);
        grid.Children.Add(bottom);
        return grid;
    }

    private FrameworkElement BuildFooter()
    {
        var panel = new StackPanel { Margin = new Thickness(12, 8, 12, 10) };

        // the online source: off unless switched on here
        var online = new DockPanel { LastChildFill = true };
        _onlineCheck.Content = Loc("StrObsOnline");
        _onlineCheck.ToolTip = Loc("StrObsOnlineTip");
        _onlineCheck.IsChecked = _onlineOn;
        _onlineCheck.Click += (_, _) =>
        {
            if (_settingUi) return;
            bool want = _onlineCheck.IsChecked == true;
            _settingUi = true; _onlineCheck.IsChecked = _onlineOn; _settingUi = false;     // stays as it is until the owner has decided
            OnlineToggleRequested?.Invoke(want);
        };
        DockPanel.SetDock(_onlineCheck, Dock.Left);
        online.Children.Add(_onlineCheck);
        _fetchButton.Content = Loc("StrObsFetchNow");
        _fetchButton.Click += (_, _) => FetchRequested?.Invoke();
        DockPanel.SetDock(_fetchButton, Dock.Right);
        online.Children.Add(_fetchButton);
        _clearButton.Content = Loc("StrObsClearMapData");
        _clearButton.Click += (_, _) => ClearStoredRequested?.Invoke();
        DockPanel.SetDock(_clearButton, Dock.Right);
        online.Children.Add(_clearButton);
        _onlineStatus.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextMuted);
        _onlineStatus.FontSize = 11.5;
        online.Children.Add(_onlineStatus);
        panel.Children.Add(online);

        var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Item(Shape shape, string key)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 2) };
            shape.VerticalAlignment = VerticalAlignment.Center; shape.Margin = new Thickness(0, 0, 5, 0);
            sp.Children.Add(shape);
            sp.Children.Add(Text(Loc(key), 11, Theme.TextMuted, wrap: false));
            legend.Children.Add(sp);
        }
        // The marks of the map in the colours the map draws them with (data colours). What the map draws in
        // its neutral grey stands here in the muted text colour: the legend lies on the client's ground.
        Ellipse Dot(Color c) => new() { Width = 10, Height = 10, Fill = DataColors.Paint(c), Stroke = DataColors.Paint(c), StrokeThickness = 1.6 };
        Ellipse QuietDot()
        {
            var dot = new Ellipse { Width = 10, Height = 10, StrokeThickness = 1.6 };
            dot.SetResourceReference(Shape.FillProperty, Theme.TextMuted);
            dot.SetResourceReference(Shape.StrokeProperty, Theme.TextMuted);
            return dot;
        }
        Ellipse Ring(Color c, bool dashed) => new() { Width = 13, Height = 13, Stroke = DataColors.Paint(c), StrokeThickness = 2, StrokeDashArray = dashed ? new DoubleCollection { 1.5, 1.5 } : null };
        Line Dash(bool dashed)
        {
            var line = new Line { X1 = 0, X2 = 22, Y1 = 0, Y2 = 0, StrokeThickness = 1.8, StrokeDashArray = dashed ? new DoubleCollection { 2.5, 1.8 } : null, Width = 22, Height = 2, Stretch = Stretch.None };
            line.SetResourceReference(Shape.StrokeProperty, Theme.TextMuted);
            return line;
        }
        Item(Dot(DataColors.ObsNodeOwn), "StrObsLegOwn");
        Item(Dot(DataColors.ObsNodeRf), "StrObsLegRf");
        Item(Dot(DataColors.ObsNodeMqtt), "StrObsLegMqtt");
        Item(QuietDot(), "StrObsLegMap");
        Item(new Path
        {
            Width = 16, Height = 12, Fill = DataColors.Paint(DataColors.ObsNodeRf), Stroke = DataColors.Paint(DataColors.ObsNodeRf), StrokeThickness = 2, StrokeEndLineCap = PenLineCap.Round,
            Data = new GeometryGroup { Children = { new EllipseGeometry(new Point(5, 7), 3.5, 3.5), new LineGeometry(new Point(8, 4), new Point(14, 1)) } },
        }, "StrObsLegDirectional");
        Item(Ring(DataColors.ObsCritical, false), "StrObsLegCritical");
        Item(Ring(DataColors.ObsOpen, true), "StrObsLegOpen");
        Item(Ring(DataColors.ObsLoadBearing, false), "StrObsLegLoad");
        Item(Dash(false), "StrObsLegLink");
        Item(Dash(true), "StrObsLegMapLink");
        Item(new Rectangle { Width = 12, Height = 12, Fill = DataColors.Paint(DataColors.ObsPlausible, 150) }, "StrObsLegCoverage");
        Item(new Rectangle { Width = 12, Height = 12, Fill = DataColors.Paint(DataColors.ObsPossible, 110) }, "StrObsLegCoveragePossible");
        panel.Children.Add(legend);

        _statusText.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextFaint);
        _statusText.FontSize = 11;
        _statusText.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(_statusText);
        return panel;
    }

    // ── evaluation ──

    /// <summary>The owner's answer to a toggle or a download.</summary>
    public void SetOnlineState(bool on, MapImportResult? last)
    {
        _onlineOn = on;
        if (last != null) _lastImport = last;
        _settingUi = true; _onlineCheck.IsChecked = on; _settingUi = false;
        UpdateOnlineStatus();
        Refresh();
    }

    private void UpdateOnlineStatus()
    {
        _fetchButton.Visibility = _onlineOn ? Visibility.Visible : Visibility.Collapsed;
        _clearButton.Visibility = !_onlineOn && _hasStoredMapData ? Visibility.Visible : Visibility.Collapsed;
        _onlineStatus.Text = !_onlineOn
                ? Loc(_hasStoredMapData ? "StrObsOnlineStored" : "StrObsOnlineOff")
            : _lastImport is { Ok: false } bad ? Fmt("StrObsOnlineError", bad.Error ?? "?")
            : _lastImport is { Ok: true } ok ? Fmt("StrObsOnlineLast", ok.AtUtc.ToLocalTime(), ok.Nodes, ok.Links)
            : Loc("StrObsOnlineWaiting");
    }

    /// <summary>The owner deleted the stored data of the online source.</summary>
    public void MapDataCleared()
    {
        _lastImport = null;
        _hasStoredMapData = false;
        UpdateOnlineStatus();
        Refresh();
    }

    /// <summary>Chooses the hop limit of the computation, as the box in the header does.</summary>
    public Task SetHopLimitAsync(int hops)
    {
        hops = Math.Clamp(hops, GraphAnalysis.MinHopChoice, GraphAnalysis.MaxHopChoice);
        if (hops != _hops)
        {
            _hops = hops;
            _settingUi = true;
            foreach (var item in _hopCombo.Items.OfType<ComboBoxItem>()) item.IsSelected = item.Tag is int h && h == hops;
            _settingUi = false;
            HopLimitChanged?.Invoke(hops);
        }
        return RefreshAsync();
    }

    public void Refresh() => _ = RefreshAsync();

    /// <summary>Evaluates in the background and shows the result; the task ends when the window is up to date.</summary>
    public Task RefreshAsync()
    {
        if (_busy) { _again = true; return Task.CompletedTask; }
        _busy = true;
        ObservatoryContext ctx;
        try { ctx = _context(); }
        catch (Exception ex) { _busy = false; Logger.Error($"[Observatory] context: {ex.Message}"); return Task.CompletedTask; }
        int days = _days; bool online = _onlineOn; int hops = _hops;
        _hopCombo.ToolTip = Fmt("StrObsHopsTip", ctx.HopLimit);
        _statusText.Text = Loc("StrObsLoading");

        return Task.Run(() =>
        {
            var inputs = _db.GetObservatoryInputs(days, online);
            // names, roles and positions of the live node list for the nodes that take part; the stored
            // positions and the online source follow and only fill what is missing
            var ids = new HashSet<uint>(inputs.Nodes.Select(n => n.Id));
            foreach (var l in inputs.Links) { ids.Add(l.Observer); ids.Add(l.Neighbor); }
            ids.Add(ctx.OwnNodeId);
            var nodes = ctx.LiveNodes.Where(n => ids.Contains(n.Id)).Concat(inputs.Nodes).ToList();
            var graph = MeshGraph.Build(ctx.OwnNodeId, nodes, inputs.Links);
            var summary = GraphAnalysis.Analyze(graph, ctx.HopLimit);
            // with the chosen hop limit (the firmware's default unless changed), not our own: the load is
            // about every sender in the mesh
            var loads = GraphAnalysis.Loads(graph, summary.Components, hops);
            MeshHealthScore? health = null; SignalAnalysisResult? analysis = null;
            try
            {
                health = _db.GetMeshHealthScore(ctx.LongDays);
                analysis = _db.GetSignalAnalysis(0, ctx.ShortHours, ctx.LongDays, ctx.NodeNames);
            }
            catch (Exception ex) { Logger.Warn($"[Observatory] station figures: {ex.Message}"); }
            Dictionary<uint, TracerouteAttempt>? traces = null;
            try { traces = _db.GetRecentTraceroutes(DateTime.UtcNow - ObservatoryFindings.TracerouteFresh); } catch { /* the suggestions then stay as they are */ }
            var findings = ObservatoryFindings.Build(graph, summary, health, analysis, online, traces, loads: loads, loadHopLimit: hops);
            return (graph, summary, health, findings, inputs, nodes, loads);
        }).ContinueWith(t =>
        {
            _busy = false;
            if (t.IsFaulted)
            {
                Logger.Error($"[Observatory] evaluation failed: {t.Exception?.GetBaseException().Message}");
                _statusText.Text = t.Exception?.GetBaseException().Message ?? string.Empty;
            }
            else
            {
                _lastRefresh = DateTime.UtcNow;
                var (graph, summary, health, findings, inputs, nodes, loads) = t.Result;
                _graph = graph; _summary = summary; _loads = loads;
                _ctx = ctx; _inputNodes = nodes; _inputLinks = inputs.Links;
                _hasStoredMapData = inputs.LastImportUtc != null || inputs.ExternalLinks > 0;
                if (_lastImport == null && inputs.LastImportUtc is DateTime at && online)
                    _lastImport = new MapImportResult(true, graph.Nodes.Values.Count(n => n.PositionFromMap || n.KnownOnlyFromMap), inputs.ExternalLinks, 0, null, at);
                _map.SetGraph(graph, summary);
                _map.SetLoads(loads);
                // a node that was asked for its position and has one now: there is nothing left to wait for
                foreach (uint asked in _positionAsked.Keys.ToList())
                    if (graph.Nodes.TryGetValue(asked, out var an) && an.HasPosition)
                    {
                        _positionAsked.Remove(asked);
                        if (_map.SelectedNode == asked) _map.Select(asked, center: true);
                    }
                UpdateUnlocatedChip();
                ShowKpis(summary, health);
                ShowFindings(findings);
                // A refresh keeps what the user is looking at: the selection, a running simulation, the view.
                var failed = _map.FailedNodes.Where(graph.Nodes.ContainsKey).ToList();
                bool selected = _map.SelectedNode != 0 && graph.Nodes.ContainsKey(_map.SelectedNode);
                if (selected && failed.Count > 0) Simulate(failed);
                else if (selected) ShowSelection(_map.SelectedNode);
                else { _map.Select(0); _map.ShowFailure(0, Array.Empty<uint>()); ShowSelection(0); }
                // what the layer adds has to follow the new data
                if (_layer == ObservatoryLayer.Critical) { if (!selected) ShowCriticalNodes(fit: false); }
                else if (_layer == ObservatoryLayer.Coverage) _ = ShowCoverageAsync();
                else if (_layer == ObservatoryLayer.Planning) { if (_plan != null) _ = EvaluatePlanAsync(); else ShowPlanPanel(); }
                if (_showUnlocated && !selected)                           // the user is reading that list
                {
                    if (Unlocated().Count > 0) RenderUnlocated(); else _showUnlocated = false;
                }
                UpdateOnlineStatus();
                int local = graph.Edges.Count(e => e.Evidence.HasLocal());
                _statusText.Text = graph.Edges.Count == 0
                    ? Loc("StrObsNoData")
                    : Fmt("StrObsStatus", Loc(days switch { 1 => "StrObsWin1", 30 => "StrObsWin30", 90 => "StrObsWin90", _ => "StrObsWin7" }), local, graph.Edges.Count - local, DateTime.Now);
            }
            if (_again) { _again = false; Refresh(); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ShowKpis(GraphSummary s, MeshHealthScore? health)
    {
        _kpiGrid.Children.Clear();
        void Tile(string titleKey, string value, string sub, string? valueColor = null, Action? click = null, string? tipKey = null)
        {
            var sp = new StackPanel();
            sp.Children.Add(Text(Loc(titleKey), 11, Theme.TextMuted, wrap: false));
            sp.Children.Add(Text(value, 24, valueColor ?? Theme.Text, bold: true, wrap: false));
            sp.Children.Add(Text(sub, 11, Theme.TextMuted));
            var card = Card(sp, new Thickness(0, 0, 6, 0));
            if (click != null)
            {
                card.Cursor = System.Windows.Input.Cursors.Hand;
                card.MouseLeftButtonUp += (_, _) => click();
                if (tipKey != null) card.ToolTip = Loc(tipKey);
            }
            _kpiGrid.Children.Add(card);
        }
        string State(LedState st) => st switch { LedState.Good => Theme.Ok, LedState.Warning => Theme.Warn, LedState.Alert => Theme.Alert, _ => Theme.TextMuted };

        if (health != null && health.State != LedState.NoData)
            Tile("StrObsKpiHealth", $"{health.Score:0} %" + (health.Issues.Count > 0 ? " ⚠" : string.Empty),
                Fmt("StrObsKpiHealthSub", MeshHealthText.CoveragePercent(health)), State(health.State));
        else
            Tile("StrObsKpiHealth", "–", Loc("StrObsKpiHealthNone"));

        Tile("StrObsKpiNodes", s.NodesHeard.ToString(),
            Fmt("StrObsKpiNodesSub", s.NodesHeardOverRf, s.NodesOnlyViaMqtt) + (s.NodesOnlyFromMap > 0 ? Fmt("StrObsKpiNodesMap", s.NodesOnlyFromMap) : string.Empty));
        Tile("StrObsKpiCoverage", s.NodesHeard > 0 ? $"{s.TopologyCoverage * 100:0} %" : "–",
            Fmt("StrObsKpiCoverageSub", s.HeardNodesWithLink, s.NodesHeard),
            s.NodesHeard == 0 ? Theme.TextMuted : s.TopologyCoverage >= 0.5 ? Theme.Ok : Theme.Warn);
        Tile("StrObsKpiLinks", s.Edges.ToString(), Fmt("StrObsKpiLinksSub", s.BidirectionalEdges, s.EdgesOnlyFromMap));
        int confirmed = s.Critical.Count(c => c.Confirmed);
        int carrying = _loads.Count(l => l.LoadBearing);
        Tile("StrObsKpiCritical", confirmed.ToString(),
            Fmt("StrObsKpiCriticalSub", s.Critical.Count - confirmed) + (carrying > 0 ? Fmt("StrObsKpiCriticalLoad", carrying) : string.Empty),
            confirmed > 0 ? Theme.Alert : s.Critical.Count > 0 ? Theme.Warn : Theme.Ok,
            s.Critical.Count > 0 || _loads.Count > 0 ? () => { _showUnlocated = false; ShowCriticalNodes(); } : null, "StrObsKpiCriticalTip");
    }

    /// <summary>The tile "critical nodes": shows them all on the map and lists them, the confirmed first.</summary>
    public void ShowCriticalNodes(bool fit = true)
    {
        if (_graph == null || _summary == null) return;
        var graph = _graph;
        var carriers = _loads.Where(l => (l.LoadBearing || l.RouterRole) && graph.Nodes.ContainsKey(l.Id)).ToList();
        if (_summary.Critical.Count == 0 && carriers.Count == 0)
        {
            if (_layer == ObservatoryLayer.Critical) Hint("StrObsNoCritical");
            return;
        }
        if (_layer != ObservatoryLayer.Critical) { SetLayer(ObservatoryLayer.Critical); return; }
        var areas = GraphAnalysis.DependencyAreas(_graph, _summary);
        var access = areas.Where(a => a.Access).Select(a => a.Node.Id).ToHashSet();
        _map.ShowFailure(0, Array.Empty<uint>());
        _map.Select(0);
        _map.Highlight(Array.Empty<uint>());                 // the layer itself shows them: areas, bridges, counts
        if (fit) _map.FitTo(areas.Select(a => a.Node.Id).Concat(areas.Where(a => !a.Access).SelectMany(a => a.Members))
            .Concat(carriers.Where(l => l.LoadBearing).Select(l => l.Id)));

        _selectionPanel.Children.Clear();
        if (_summary.Critical.Count > 0)
        {
            var sp = new StackPanel();
            sp.Children.Add(Text(Fmt("StrObsCriticalList", _summary.Critical.Count), 12, bold: true));
            foreach (var c in _summary.Critical.OrderByDescending(c => c.Confirmed).ThenByDescending(c => c.CutOff.Count))
            {
                var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
                row.Children.Add(Text(_graph.Nodes[c.Id].Name, 12, c.Confirmed ? Theme.Alert : Theme.Warn));
                row.Children.Add(Text(Fmt(c.Confirmed ? "StrObsCriticalRowConfirmed" : "StrObsCriticalRowOpen", c.CutOff.Count, c.ObservedCutOff), 11, Theme.TextMuted));
                if (access.Contains(c.Id)) row.Children.Add(Text(Loc("StrObsCriticalRowAccess"), 11, Theme.TextFaint));
                uint id = c.Id;
                row.MouseLeftButtonUp += (_, _) => ShowFailureOf(id);
                sp.Children.Add(row);
            }
            _selectionPanel.Children.Add(Card(sp));
        }
        if (carriers.Count == 0) return;

        // The nodes that carry the mesh: nobody is cut off when one of them fails, and still a large part
        // of the connections then needs more relays than the hop limit allows. Nodes in a router role
        // are listed in any case, with what they carry.
        var cut = _summary.Critical.ToDictionary(c => c.Id, c => c.CutOff.Count);
        var lp = new StackPanel();
        lp.Children.Add(Text(Fmt("StrObsLoadList", carriers.Count(l => l.LoadBearing)), 12, bold: true));
        lp.Children.Add(Text(Fmt("StrObsLoadListNote", HopLimit), 11, Theme.TextFaint));
        foreach (var l in carriers.Take(MaxLoadRows))
        {
            var node = _graph.Nodes[l.Id];
            var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
            row.Children.Add(l.LoadBearing ? DataText(node.Name, 12, DataColors.ObsLoadBearing) : Text(node.Name, 12));
            var parts = new List<string>();
            string role = MeshGraph.RoleLabel(node.Role);
            if (role.Length > 0) parts.Add(role);
            parts.Add(l.PairsLost > 0 ? Fmt("StrObsLoadRow", l.Share * 100) : Loc("StrObsLoadRowNone"));
            if (cut.TryGetValue(l.Id, out int hanging)) parts.Add(Fmt("StrObsLoadRowCut", hanging));
            row.Children.Add(Text(string.Join(" · ", parts), 11, Theme.TextMuted));
            uint id = l.Id;
            row.MouseLeftButtonUp += (_, _) => ShowFailureOf(id);
            lp.Children.Add(row);
        }
        _selectionPanel.Children.Add(Card(lp));
    }

    public const int MaxLoadRows = 20;

    private void ShowFindings(List<Finding> findings)
    {
        _findingsPanel.Children.Clear();
        _pendingTimer.IsEnabled = findings.Any(f => f.NoteKey == "StrObsTraceRunning") || PositionPending;
        if (findings.Count == 0)
        {
            _findingsPanel.Children.Add(Card(Text(Loc("StrObsNoFindings"), 12, Theme.TextMuted)));
            return;
        }
        foreach (var f in findings)
        {
            string mark = f.Severity switch { FindingSeverity.Alert => Theme.LedAlert, FindingSeverity.Warning => Theme.LedWarn, _ => Theme.LedInfo };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var bar = new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 0, 1) };
            bar.SetResourceReference(Border.BackgroundProperty, mark);
            grid.Children.Add(bar);
            var sp = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            sp.Children.Add(Text(Fmt(f.TitleKey, f.TitleArgs), 12, bold: true));
            sp.Children.Add(Text(Fmt(f.DetailKey, f.DetailArgs), 11.5, Theme.TextMuted));
            if (f.NoteKey != null) sp.Children.Add(Text(Fmt(f.NoteKey, f.NoteArgs ?? Array.Empty<object>()), 11.5, Theme.Text));
            if (f.Action != FindingAction.None)
            {
                var b = new Button
                {
                    Content = Loc(f.Action switch { FindingAction.Traceroute => "StrObsActTraceroute", FindingAction.SetSite => "StrObsBtnPin", _ => "StrObsActOnline" }),
                    Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, FontSize = 11.5,
                };
                var captured = f;
                b.Click += (_, e) =>
                {
                    e.Handled = true;
                    if (captured.Action == FindingAction.Traceroute) { _refreshOnReturn = true; _openTraceroute?.Invoke(captured.ActionNode); }
                    else if (captured.Action == FindingAction.SetSite) { SelectNode(captured.ActionNode, fromMap: true); BeginPin(captured.ActionNode); }
                    else OnlineToggleRequested?.Invoke(true);
                };
                sp.Children.Add(b);
            }
            Grid.SetColumn(sp, 1);
            grid.Children.Add(sp);
            var card = Card(grid);
            if (f.Nodes.Count > 0)
            {
                card.Cursor = System.Windows.Input.Cursors.Hand;
                var nodes = f.Nodes;
                card.MouseLeftButtonUp += (_, _) =>
                {
                    _map.ShowFailure(0, Array.Empty<uint>());
                    SelectNode(nodes[0], fromMap: true, keepHighlight: true);
                    _map.Highlight(nodes);
                    _map.FitTo(nodes);
                };
            }
            _findingsPanel.Children.Add(card);
        }
    }

    // ── selection and failure simulation ──

    /// <summary>Selects a node as a click on the map would, and centres the map on it.</summary>
    public void ShowNode(uint id) => SelectNode(id, fromMap: false);

    /// <summary>Selects a node and plays through its failure.</summary>
    public void ShowFailureOf(uint id)
    {
        SelectNode(id, fromMap: false);
        if (_graph != null && _graph.Nodes.ContainsKey(id)) Simulate(new[] { id });
    }

    /// <summary>Selects several nodes as Ctrl+clicks would, and plays through their joint failure.</summary>
    public void ShowFailureOf(IReadOnlyCollection<uint> ids)
    {
        SelectNode(0, fromMap: true);
        foreach (uint id in ids) _map.ToggleSelect(id);
        if (_graph != null) Simulate(ids.Where(_graph.Nodes.ContainsKey).ToList());
    }

    /// <summary>Starts choosing the two ends of a connection: the next two nodes clicked are taken.</summary>
    public void BeginRoutePick()
    {
        if (_layer != ObservatoryLayer.Planning) SetLayer(ObservatoryLayer.Planning);
        _routePick = 1;
        _routeFirst = 0;
        _map.Select(0);
        _map.Highlight(Array.Empty<uint>());
        UpdateBanner();
    }

    /// <summary>A click on a node of the map, as the map reports it.</summary>
    public void PickNode(uint id) => OnNodeClicked(id, false);

    /// <summary>A click on a node of the map. Where several nodes stand on exactly the same spot (reduced
    /// position precision puts every node of a grid cell there) only the one on top can be hit, so the
    /// click first lists them all (issue #128).</summary>
    private void OnMapNodeClicked(uint id, bool additive)
    {
        if (id != 0 && _pinNode == 0 && _graph != null && _map.StackAt(id) is { Count: > 1 } stack)
        {
            var menu = new ContextMenu { PlacementTarget = _map, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            menu.Items.Add(new MenuItem { Header = string.Format(Loc("StrMapStackHeader"), stack.Count), IsEnabled = false });
            menu.Items.Add(new Separator());
            foreach (uint member in stack)
            {
                if (!_graph.Nodes.TryGetValue(member, out var n)) continue;
                uint captured = member;
                var item = new MenuItem { Header = StackLine(n) };
                item.Click += (_, _) => OnNodeClicked(captured, additive);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
            return;
        }
        OnNodeClicked(id, additive);
    }

    /// <summary>One line of the list of nodes on a spot: short name, long name, role. Underscores doubled,
    /// a single one would be taken as the menu's access key.</summary>
    public static string StackLine(GraphNode n)
    {
        string line = string.IsNullOrEmpty(n.ShortName) || n.ShortName == n.Name ? n.Name : $"{n.ShortName}  ·  {n.Name}";
        string role = MeshGraph.RoleLabel(n.Role);
        if (!string.IsNullOrEmpty(role)) line += $"  ·  {role}";
        return line.Replace("_", "__");
    }

    private void OnNodeClicked(uint id, bool additive)
    {
        if (_pinNode != 0) return;                           // setting a site: only a click on the bare map counts
        if (_routePick != 0)
        {
            // the two ends of a connection: only nodes count, and the second has to be another one
            if (id == 0 || _graph == null || !_graph.Nodes.TryGetValue(id, out var end) || !end.HasPosition) return;
            if (_routePick == 1)
            {
                _routeFirst = id;
                _routePick = 2;
                _map.Select(id);
                UpdateBanner();
            }
            else if (id != _routeFirst)
            {
                _routePick = 0;
                _ = PlanRouteAsync(_routeFirst, id);
            }
            return;
        }
        if (additive && id != 0)
        {
            // Ctrl+click: add the node to the selection or take it out again
            _map.Highlight(Array.Empty<uint>());
            _map.ShowFailure(0, Array.Empty<uint>());
            _map.ToggleSelect(id);
            ShowSelection(_map.SelectedNode);
            if (_layer == ObservatoryLayer.Coverage) _ = ShowCoverageAsync();
            return;
        }
        SelectNode(id, fromMap: true);
    }

    /// <summary>A click on the bare map, as the map reports it.</summary>
    public void ClickMap(double lat, double lon) => OnMapClicked(lat, lon);

    private void OnMapClicked(double lat, double lon)
    {
        if (_pinNode != 0)
        {
            uint id = _pinNode;
            try { _db.SetSitePin(id, lat, lon); }
            catch (Exception ex) { Logger.Warn($"[Observatory] site not stored: {ex.Message}"); }
            EndPin();
            _terrainTried = false;                           // the area of the graph may have grown
            Refresh();
            return;
        }
        if (_routePick != 0) return;                         // choosing two nodes: a click beside them changes nothing
        if (_route != null) { SelectNode(0, fromMap: true); return; }          // a planned connection stays: the click only leads back to it
        if (_layer == ObservatoryLayer.Planning) _ = PlaceNodeAsync(lat, lon);
    }

    private void BeginPin(uint id)
    {
        if (_graph == null || !_graph.Nodes.TryGetValue(id, out var n)) return;
        _pinNode = id;
        _map.PlacingEnabled = true;
        Banner(Fmt("StrObsPinBanner", n.Name));
    }

    private void EndPin()
    {
        _pinNode = 0;
        _map.PlacingEnabled = _layer == ObservatoryLayer.Planning && _route == null;
        UpdateBanner();
    }

    private void Banner(string? text)
    {
        if (_banner == null) return;
        _bannerText.Text = text ?? string.Empty;
        _banner.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>What the layer needs from the user right now, written over the map where the click goes.</summary>
    private void UpdateBanner() => Banner(
        _pinNode != 0 ? _bannerText.Text
        : _routePick == 1 ? Loc("StrObsRoutePick1")
        : _routePick == 2 ? Fmt("StrObsRoutePick2", _graph != null && _graph.Nodes.TryGetValue(_routeFirst, out var first) ? first.Name : string.Empty)
        : _layer == ObservatoryLayer.Planning && _plan == null && _route == null ? Loc("StrObsPlanBanner")
        : _layer == ObservatoryLayer.Coverage && _map.SelectedNodes.Count == 0 ? Loc("StrObsCoverageBanner")
        : null);

    private void SelectNode(uint id, bool fromMap, bool keepHighlight = false)
    {
        _showUnlocated = false;
        _positionNotSent = 0;
        if (!keepHighlight) _map.Highlight(Array.Empty<uint>());
        if (_map.FailedNodes.Count > 0 && !(_map.FailedNodes.Count == 1 && _map.FailedNode == id)) _map.ShowFailure(0, Array.Empty<uint>());
        _map.Select(id, center: !fromMap && id != 0 && _graph != null && _graph.Nodes.TryGetValue(id, out var n) && n.HasPosition);
        UpdateBanner();
        if (_layer == ObservatoryLayer.Planning && id == 0) { ShowPlanPanel(); return; }
        if (_layer == ObservatoryLayer.Critical && id == 0) { ShowCriticalNodes(); return; }
        ShowSelection(id);
        if (_layer == ObservatoryLayer.Coverage) _ = ShowCoverageAsync(fit: !fromMap);        // a click on the map leaves the view alone
    }

    // ── nodes without a position ──

    private bool PositionPending => _positionAsked.Values.Any(t => DateTime.UtcNow - t < PositionAnswerTime);

    /// <summary>The nodes that take part in a link and have no known position. They are not on the map
    /// (a node set next to a partner looks like a site), but they count in every evaluation.</summary>
    private List<GraphNode> Unlocated() => _graph == null ? new List<GraphNode>()
        : _graph.Nodes.Values.Where(n => !n.HasPosition && n.Partners.Count > 0)
            .OrderByDescending(n => n.IsOwn).ThenByDescending(n => n.Partners.Count).ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    private void UpdateUnlocatedChip()
    {
        if (_unlocatedChip == null) return;
        int count = Unlocated().Count;
        _unlocatedText.Text = count == 0 ? string.Empty : count == 1 ? Loc("StrObsUnlocatedChipOne") : Fmt("StrObsUnlocatedChip", count);
        _unlocatedChip.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Lists the nodes without a position (the note on the map opens it). A click on a row shows
    /// the node, where its position can be asked for or its site set by hand.</summary>
    public void ShowUnlocated()
    {
        if (_graph == null) return;
        _map.ShowFailure(0, Array.Empty<uint>());
        _map.Highlight(Array.Empty<uint>());
        _map.Select(0);
        _showUnlocated = true;
        UpdateBanner();
        RenderUnlocated();
    }

    public const int MaxUnlocatedListed = 60;

    private string HeardText(GraphNode n) =>
        Loc(n.IsOwn ? "StrObsNodeOwn" : n.KnownOnlyFromMap ? "StrObsNodeMapOnly" : n.HeardOverRf ? "StrObsNodeHeardRf" : n.HeardViaMqtt ? "StrObsNodeHeardMqtt" : "StrObsNodeNotHeard");

    private void RenderUnlocated()
    {
        var nodes = Unlocated();
        _selectionPanel.Children.Clear();
        var sp = new StackPanel();
        sp.Children.Add(Text(Fmt("StrObsUnlocatedTitle", nodes.Count), 13, bold: true));
        sp.Children.Add(Text(Loc(_onlineOn ? "StrObsUnlocatedNoteOnline" : "StrObsUnlocatedNote"), 11.5, Theme.TextMuted));
        if (!_onlineOn)
        {
            var online = new Button { Content = Loc("StrObsBtnOnline"), Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Left };
            online.Click += (_, _) => OnlineToggleRequested?.Invoke(true);
            sp.Children.Add(online);
        }
        foreach (var n in nodes.Take(MaxUnlocatedListed))
        {
            var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
            row.Children.Add(Text(n.Name, 12));
            string state = Fmt("StrObsUnlocatedRow", HeardText(n), n.Partners.Count);
            if (_positionAsked.TryGetValue(n.Id, out var at)) state += " · " + Fmt("StrObsUnlocatedAsked", at.ToLocalTime());
            row.Children.Add(Text(state, 11, Theme.TextMuted));
            uint id = n.Id;
            row.MouseLeftButtonUp += (_, _) => SelectNode(id, fromMap: false);
            sp.Children.Add(row);
        }
        if (nodes.Count > MaxUnlocatedListed) sp.Children.Add(Text(Fmt("StrObsUnlocatedMore", nodes.Count - MaxUnlocatedListed), 11, Theme.TextFaint));
        _selectionPanel.Children.Add(Card(sp));
    }

    /// <summary>Asks a node for its position: one packet, on the user's click. The answer, if one comes,
    /// reaches the node list of the main window; the next refresh then puts the node on the map.</summary>
    public void AskPosition(uint id)
    {
        if (_requestPosition == null || _graph == null || !_graph.Nodes.ContainsKey(id)) return;
        if (_requestPosition(id))
        {
            _positionAsked[id] = DateTime.UtcNow;
            _positionNotSent = 0;
            _pendingTimer.Start();
        }
        else _positionNotSent = id;
        if (_map.SelectedNode == id) ShowSelection(id);
    }

    private string Compass(double degrees)
    {
        var points = Loc("StrObsCompass").Split(',');
        return points.Length == 16 ? points[AntennaPattern.CompassPoint(degrees)] : $"{degrees:0}°";
    }

    // ── layers ──

    public void SetLayer(ObservatoryLayer layer)
    {
        _showUnlocated = false;
        _routePick = 0;
        _layer = layer;
        foreach (var (l, b) in _layerButtons) b.IsChecked = l == layer;
        _computeVersion++;
        _pinNode = 0;
        _map.PlacingEnabled = layer == ObservatoryLayer.Planning && _route == null;
        _map.QuietLinks = layer is ObservatoryLayer.Coverage or ObservatoryLayer.Planning;     // a surface must stay readable
        _map.ShowSpof = layer == ObservatoryLayer.Critical;
        _map.ShowCriticalRings = layer != ObservatoryLayer.Coverage;                           // there the surface is the subject
        _map.SetCoverage(null);
        if (layer != ObservatoryLayer.Planning) _map.SetPlan(null);
        _map.SetRoutes(layer == ObservatoryLayer.Planning ? _route?.Proposals : null, _routeSel);
        _map.ShowFailure(0, Array.Empty<uint>());
        _map.Highlight(Array.Empty<uint>());
        switch (layer)
        {
            case ObservatoryLayer.Critical:
                if (_summary == null) Hint("StrObsNoCritical"); else ShowCriticalNodes();
                break;
            case ObservatoryLayer.Coverage:
                // nothing selected yet: start with our own node, or the best connected one, so the layer shows something at once
                if (_map.SelectedNodes.Count == 0 && _graph != null)
                {
                    var first = _graph.Nodes.Values.Where(n => n.HasPosition && n.Partners.Count > 0)
                        .OrderByDescending(n => n.IsOwn).ThenByDescending(n => n.Partners.Count).ThenBy(n => n.Id).FirstOrDefault();
                    if (first != null) _map.Select(first.Id);
                }
                ShowSelection(_map.SelectedNode);
                _ = ShowCoverageAsync(fit: true);
                break;
            case ObservatoryLayer.Planning: if (_plan != null) _ = EvaluatePlanAsync(); else ShowPlanPanel(); break;
            default: ShowSelection(_map.SelectedNode); break;
        }
        UpdateBanner();
    }

    private void Hint(string key)
    {
        _selectionPanel.Children.Clear();
        _selectionPanel.Children.Add(Card(Text(Loc(key), 12, Theme.TextMuted)));
    }

    /// <summary>Terrain heights for the area of the graph, loaded once. Null = no terrain data (offline
    /// without cache, or outside the coverage of the terrain tiles): the model then uses distance alone.</summary>
    private async Task<Func<double, double, double?>?> TerrainAsync()
    {
        if (_terrainTried || _graph == null) return _terrain;
        _terrainTried = true;
        var pts = ObservatoryMapView.WithoutFarOutliers(_graph.Nodes.Values.Where(n => n.HasPosition).Select(n => (n.Lat!.Value, n.Lon!.Value)).ToList());
        if (_plan != null) pts.Add((_plan.Lat, _plan.Lon));
        if (pts.Count == 0) return null;
        try { _terrain = await _terrainLoader(pts.Min(p => p.Lat) - 0.3, pts.Min(p => p.Lon) - 0.45, pts.Max(p => p.Lat) + 0.3, pts.Max(p => p.Lon) + 0.45); }
        catch (Exception ex) { Logger.Warn($"[Observatory] terrain not available: {ex.Message}"); _terrain = null; }
        return _terrain;
    }

    private string ModelNote(bool withTerrain) => Loc("StrObsModelNote") + (withTerrain ? string.Empty : Loc("StrObsNoTerrain"));

    // ── computed coverage of a node ──

    /// <summary>Selects a node and shows its computed coverage.</summary>
    public Task ShowCoverageOfAsync(uint id)
    {
        _map.Select(id);
        ShowSelection(id);
        return ShowCoverageAsync(fit: true);
    }

    public const int MaxCoverageSites = 12;

    /// <summary>Computed coverage of the selected nodes (one surface for all of them). Each node's
    /// surface is aligned with its own measured links: where the node demonstrably reaches partners the
    /// bare model would call out of reach, its surface reaches further by that much.</summary>
    private async Task ShowCoverageAsync(bool fit = false)
    {
        int version = ++_computeVersion;
        var graph = _graph;
        var chosen = graph == null ? new List<GraphNode>()
            : _map.SelectedNodes.Where(graph.Nodes.ContainsKey).Select(id => graph.Nodes[id]).Where(n => n.HasPosition).Take(MaxCoverageSites).ToList();
        if (graph == null || chosen.Count == 0)
        {
            _map.SetCoverage(null);
            if (graph != null && _map.SelectedNodes.Count > 0)
            {
                // a node without a position: its card stays (that is where its position can be asked for), the hint follows
                ShowSelection(_map.SelectedNode);
                _selectionPanel.Children.Add(Card(Text(Loc("StrObsCoverageHint"), 12, Theme.TextMuted)));
            }
            else if (_showUnlocated) RenderUnlocated();
            else Hint("StrObsCoverageHint");
            UpdateBanner();
            return;
        }
        Banner(Loc("StrObsComputing"));
        var elev = await TerrainAsync();
        var (raster, calibration) = await Task.Run(() =>
        {
            var cal = chosen.Select(n => LinkPredictor.Calibrate(graph, n, elev)).ToList();
            var sites = chosen.Select((n, i) => new CoverageSite(n.Lat!.Value, n.Lon!.Value,
                cal[i].HeightM, n.Antenna?.GainDbi ?? LinkPredictor.ReferenceGainDbi, cal[i].OffsetDb,
                n.Antenna is { IsDirectional: true } ? n.Antenna.BeamAngle : null, n.Antenna is { IsDirectional: true } ? n.Antenna.Orientation : null)).ToList();
            // far enough to hold the farthest partner a node is observed with
            double radius = Math.Clamp(cal.Max(c => c.FarthestKm) * 1.15, 30, 110);
            return (CoverageCalculator.Compute(elev, sites, radius, size: 180), cal);
        });
        if (version != _computeVersion) return;
        _map.SetCoverage(raster);
        if (fit) _map.FitToCoverage();
        UpdateBanner();
        ShowSelection(_map.SelectedNode);
        var sp = new StackPanel();
        sp.Children.Add(Text(chosen.Count > 1 ? Fmt("StrObsCoverageMulti", chosen.Count) : Loc("StrObsCoverageTitle"), 12, bold: true));
        sp.Children.Add(Text(Fmt("StrObsCoverageAreas", raster.PlausibleCells * raster.CellKm2, raster.PossibleCells * raster.CellKm2), 11.5));
        if (chosen.Count == 1)
        {
            var n = chosen[0];
            sp.Children.Add(Text(n.Antenna?.HeightM != null
                ? Fmt("StrObsCoverageAssumeKnown", n.Antenna.HeightM.Value, n.Antenna.GainDbi ?? LinkPredictor.ReferenceGainDbi)
                : Loc("StrObsCoverageAssumeDefault"), 11.5, Theme.TextMuted));
            if (n.Antenna is { IsDirectional: true } beam)
                sp.Children.Add(Text(Fmt("StrObsCoverageDirectional", Compass(beam.Orientation!.Value), beam.BeamAngle!.Value, AntennaPattern.FrontToBackFor(beam.BeamAngle.Value)), 11.5, Theme.TextMuted));
            var cal = calibration[0];
            if (cal.Links < LinkPredictor.MinCalibrationLinks) sp.Children.Add(Text(Loc("StrObsCoverageUncalibrated"), 11.5, Theme.TextMuted));
            else if (cal.HeightRaised)
            {
                sp.Children.Add(Text(Fmt("StrObsCoverageCalHeight", cal.Links, cal.HeightM), 11.5, Theme.TextMuted));
                if (cal.OffsetDb >= 1) sp.Children.Add(Text(Fmt("StrObsCoverageCalExtra", cal.OffsetDb), 11.5, Theme.TextMuted));
            }
            else sp.Children.Add(Text(cal.OffsetDb >= 1 ? Fmt("StrObsCoverageCalibrated", cal.Links, cal.OffsetDb) : Fmt("StrObsCoverageCalNone", cal.Links), 11.5, Theme.TextMuted));
            sp.Children.Add(Text(Fmt("StrObsCoverageMeasured", n.Partners.Count), 11.5, Theme.TextMuted));
        }
        sp.Children.Add(Text(Fmt("StrObsCoverageRadius", raster.RadiusKm), 11.5, Theme.TextMuted));
        sp.Children.Add(Text(ModelNote(raster.WithTerrain), 11, Theme.TextFaint));
        _selectionPanel.Children.Insert(Math.Min(1, _selectionPanel.Children.Count), Card(sp));
    }

    // ── planning a node ──

    /// <summary>Sets the planned node (a click on the map in the planning layer) and evaluates it.</summary>
    public Task PlaceNodeAsync(double lat, double lon)
    {
        _showUnlocated = false;
        _route = null;                                       // a single planned node takes the place of a planned connection
        ShowRouteOnMap();
        _plan = new PlannedNode(lat, lon, _planHeight, _planGain, _planRole, _planDirectional ? _planBeam : null, _planDirectional ? _planOrientation : null);
        UpdateBanner();
        return EvaluatePlanAsync();
    }

    private void ShowPlanPanel()
    {
        _selectionPanel.Children.Clear();
        if (_route != null) { ShowRouteOnMap(); RenderRoutePanel(); return; }      // back at the connection: its chain stands out again
        if (_plan == null)
        {
            var hint = new StackPanel();
            hint.Children.Add(Text(Loc("StrObsPlanHint"), 12, Theme.TextMuted));
            hint.Children.Add(RoutePickButton(new Thickness(0, 8, 0, 0)));
            _selectionPanel.Children.Add(Card(hint));
            return;
        }
        _planControls ??= BuildPlanControls();
        _planResultsCard ??= Card(_planResults);
        _selectionPanel.Children.Add(_planControls);
        _selectionPanel.Children.Add(_planResultsCard);
    }

    /// <summary>Antenna gains offered for a new node: the common whips at 2 to 3 dBi, then the larger ones.</summary>
    private static readonly double[] GainChoices = { 2, 3, 5, 8, 10, 13 };

    /// <summary>
    /// The settings of the new nodes of a planned connection, right in its panel: how high they hang, what
    /// antenna and radio they carry, and whether forest counts. The same values as at the single planned
    /// node. A change computes the connection again, a moment after the last one.
    /// </summary>
    private Border BuildRouteControls()
    {
        var sp = new StackPanel();
        sp.Children.Add(Text(Loc("StrObsRouteNewNodes"), 12, bold: true));
        var heightLabel = Text(Fmt("StrObsPlanHeight", _planHeight), 11.5, Theme.TextMuted);
        heightLabel.Margin = new Thickness(0, 4, 0, 0);
        var slider = new Slider { Minimum = 2, Maximum = 40, Value = _planHeight, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 0) };
        slider.ValueChanged += (_, e) =>
        {
            _planHeight = Math.Round(e.NewValue);
            heightLabel.Text = Fmt("StrObsPlanHeight", _planHeight);
            RouteSettingsChanged();
        };
        sp.Children.Add(heightLabel);
        sp.Children.Add(slider);

        ComboBox Choice(double[] values, string unit, double current, Action<double> set, double width)
        {
            var box = new ComboBox { Margin = new Thickness(6, 0, 12, 0), MinWidth = width };
            foreach (double v in values) box.Items.Add(new ComboBoxItem { Content = $"{v:0} {unit}", Tag = v, IsSelected = v == current });
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem { Tag: double v }) { set(v); RouteSettingsChanged(); } };
            return box;
        }
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Labelled(string key, UIElement box)
        {
            var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var label = Text(Loc(key), 11.5, Theme.TextMuted, wrap: false);
            label.VerticalAlignment = VerticalAlignment.Center;
            pair.Children.Add(label);
            pair.Children.Add(box);
            row.Children.Add(pair);
        }
        Labelled("StrObsPlanGain", Choice(GainChoices, "dBi", _planGain, v => _planGain = v, 80));
        Labelled("StrObsPlanTx", Choice(new[] { 14.0, 17.0, 20.0, 22.0, 27.0 }, "dBm", _planTx, v => _planTx = v, 84));
        Labelled("StrObsPlanCable", Choice(new[] { 0.0, 1.0, 2.0, 3.0, 5.0 }, "dB", _planCable, v => _planCable = v, 70));
        sp.Children.Add(row);

        var woods = new CheckBox { Content = Loc("StrObsPlanForest"), ToolTip = Fmt("StrObsPlanForestTip", LinkPredictor.ForestHeightM, LinkPredictor.ForestLossDbBelowCrowns), IsChecked = _planForest, FontSize = 11.5 };
        void Woods(object sender, RoutedEventArgs e) { _planForest = woods.IsChecked == true; RouteSettingsChanged(); }
        woods.Checked += Woods;
        woods.Unchecked += Woods;
        sp.Children.Add(woods);
        var roofs = new CheckBox { Content = Loc("StrObsPlanBuilt"), ToolTip = Fmt("StrObsPlanBuiltTip", Clutter.MaxLossDb), IsChecked = _planBuilt, FontSize = 11.5 };
        void Roofs(object sender, RoutedEventArgs e) { _planBuilt = roofs.IsChecked == true; RouteSettingsChanged(); }
        roofs.Checked += Roofs;
        roofs.Unchecked += Roofs;
        sp.Children.Add(roofs);
        return Card(sp);
    }

    private readonly DispatcherTimer _routeReplanTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    /// <summary>A setting of the new nodes changed: the single planned node shows the new values the next
    /// time it is built, and the connection is computed again once the user has stopped changing things.</summary>
    private void RouteSettingsChanged()
    {
        _planControls = null;
        _routeReplanTimer.Stop();
        _routeReplanTimer.Start();
    }

    /// <summary>Computes the planned connection again with the current settings of the new nodes.</summary>
    public Task ReplanRouteAsync() => _route is { } route ? PlanRouteAsync(route.A, route.B) : Task.CompletedTask;

    /// <summary>How far ahead of a directional antenna the terrain is looked at, and from which loss on it is named.</summary>
    public const double AimCheckKm = 10, AimBlockedDb = 10;

    private Button RoutePickButton(Thickness margin)
    {
        var b = new Button { Content = Loc("StrObsBtnRoutePick"), ToolTip = Loc("StrObsBtnRoutePickTip"), Margin = margin, Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => BeginRoutePick();
        return b;
    }

    private Border BuildPlanControls()
    {
        var sp = new StackPanel();
        sp.Children.Add(Text(Loc("StrObsPlanTitle"), 13, bold: true));
        var heightLabel = Text(Fmt("StrObsPlanHeight", _planHeight), 11.5, Theme.TextMuted);
        heightLabel.Margin = new Thickness(0, 6, 0, 0);
        var slider = new Slider { Minimum = 2, Maximum = 40, Value = _planHeight, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 0) };
        slider.ValueChanged += (_, e) =>
        {
            _planHeight = Math.Round(e.NewValue);
            heightLabel.Text = Fmt("StrObsPlanHeight", _planHeight);
            Replan();
        };
        sp.Children.Add(heightLabel);
        sp.Children.Add(slider);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(Text(Loc("StrObsPlanGain"), 11.5, Theme.TextMuted, wrap: false));
        var gain = new ComboBox { Margin = new Thickness(6, 0, 12, 0), MinWidth = 80 };
        foreach (double g in GainChoices) gain.Items.Add(new ComboBoxItem { Content = $"{g:0} dBi", Tag = g, IsSelected = g == _planGain });
        gain.SelectionChanged += (_, _) => { if (gain.SelectedItem is ComboBoxItem { Tag: double g }) { _planGain = g; Replan(); } };
        row.Children.Add(gain);
        row.Children.Add(Text(Loc("StrObsPlanRole"), 11.5, Theme.TextMuted, wrap: false));
        var role = new ComboBox { Margin = new Thickness(6, 0, 0, 0), MinWidth = 110 };
        foreach (var (name, value) in new[] { ("Router", "ROUTER"), ("Client", "CLIENT"), ("Client Mute", "CLIENT_MUTE") })
            role.Items.Add(new ComboBoxItem { Content = name, Tag = value, IsSelected = value == _planRole });
        role.SelectionChanged += (_, _) => { if (role.SelectedItem is ComboBoxItem { Tag: string r }) { _planRole = r; Replan(); } };
        row.Children.Add(role);
        foreach (var child in row.Children.OfType<TextBlock>()) child.VerticalAlignment = VerticalAlignment.Center;
        sp.Children.Add(row);

        // a directional antenna: beam width and where it points
        var directional = new CheckBox { Content = Loc("StrObsPlanDirectional"), IsChecked = _planDirectional, Margin = new Thickness(0, 6, 0, 0), FontSize = 11.5 };
        var aim = new StackPanel { Visibility = _planDirectional ? Visibility.Visible : Visibility.Collapsed };
        var beamRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        var beamLabel = Text(Loc("StrObsPlanBeam"), 11.5, Theme.TextMuted, wrap: false);
        beamLabel.VerticalAlignment = VerticalAlignment.Center;
        beamRow.Children.Add(beamLabel);
        var beam = new ComboBox { Margin = new Thickness(6, 0, 0, 0), MinWidth = 80 };
        foreach (double b in new[] { 30.0, 45.0, 60.0, 90.0, 120.0 }) beam.Items.Add(new ComboBoxItem { Content = $"{b:0}°", Tag = b, IsSelected = b == _planBeam });
        beam.SelectionChanged += (_, _) => { if (beam.SelectedItem is ComboBoxItem { Tag: double b }) { _planBeam = b; Replan(); } };
        beamRow.Children.Add(beam);
        aim.Children.Add(beamRow);
        var headingLabel = Text(Fmt("StrObsPlanHeading", _planOrientation, Compass(_planOrientation)), 11.5, Theme.TextMuted);
        headingLabel.Margin = new Thickness(0, 6, 0, 0);
        var heading = new Slider { Minimum = 0, Maximum = 355, Value = _planOrientation, TickFrequency = 5, IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 0) };
        heading.ValueChanged += (_, e) =>
        {
            _planOrientation = Math.Round(e.NewValue);
            headingLabel.Text = Fmt("StrObsPlanHeading", _planOrientation, Compass(_planOrientation));
            Replan();
        };
        aim.Children.Add(headingLabel);
        aim.Children.Add(heading);
        // Checked and Unchecked, not Click: the box can also be switched by keyboard or by an assistive tool
        void Aim(object sender, RoutedEventArgs e)
        {
            _planDirectional = directional.IsChecked == true;
            aim.Visibility = _planDirectional ? Visibility.Visible : Visibility.Collapsed;
            Replan();
        }
        directional.Checked += Aim;
        directional.Unchecked += Aim;
        sp.Children.Add(directional);
        sp.Children.Add(aim);

        // the radio: transmit power and what the cable to the antenna costs
        var radio = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        radio.Children.Add(Text(Loc("StrObsPlanTx"), 11.5, Theme.TextMuted, wrap: false));
        var tx = new ComboBox { Margin = new Thickness(6, 0, 12, 0), MinWidth = 84 };
        foreach (double p in new[] { 14.0, 17.0, 20.0, 22.0, 27.0 }) tx.Items.Add(new ComboBoxItem { Content = $"{p:0} dBm", Tag = p, IsSelected = p == _planTx });
        tx.SelectionChanged += (_, _) => { if (tx.SelectedItem is ComboBoxItem { Tag: double p }) { _planTx = p; Replan(); } };
        radio.Children.Add(tx);
        radio.Children.Add(Text(Loc("StrObsPlanCable"), 11.5, Theme.TextMuted, wrap: false));
        var cable = new ComboBox { Margin = new Thickness(6, 0, 0, 0), MinWidth = 70 };
        foreach (double c in new[] { 0.0, 1.0, 2.0, 3.0, 5.0 }) cable.Items.Add(new ComboBoxItem { Content = $"{c:0} dB", Tag = c, IsSelected = c == _planCable });
        cable.SelectionChanged += (_, _) => { if (cable.SelectedItem is ComboBoxItem { Tag: double c }) { _planCable = c; Replan(); } };
        radio.Children.Add(cable);
        foreach (var child in radio.Children.OfType<TextBlock>()) child.VerticalAlignment = VerticalAlignment.Center;
        sp.Children.Add(radio);

        // forest: the model has no data on it, so the user says whether the site stands among trees
        var woods = new CheckBox { Content = Loc("StrObsPlanForest"), ToolTip = Fmt("StrObsPlanForestTip", LinkPredictor.ForestHeightM, LinkPredictor.ForestLossDbBelowCrowns), IsChecked = _planForest, Margin = new Thickness(0, 2, 0, 0), FontSize = 11.5 };
        void Woods(object sender, RoutedEventArgs e) { _planForest = woods.IsChecked == true; Replan(); }
        woods.Checked += Woods;
        woods.Unchecked += Woods;
        sp.Children.Add(woods);
        var roofs = new CheckBox { Content = Loc("StrObsPlanBuilt"), ToolTip = Fmt("StrObsPlanBuiltTip", Clutter.MaxLossDb), IsChecked = _planBuilt, Margin = new Thickness(0, 2, 0, 0), FontSize = 11.5 };
        void Roofs(object sender, RoutedEventArgs e) { _planBuilt = roofs.IsChecked == true; Replan(); }
        roofs.Checked += Roofs;
        roofs.Unchecked += Roofs;
        sp.Children.Add(roofs);

        // where the planned node stands, to take along: into a map, a note, a message
        _planCoordText.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextMuted);
        _planCoordText.Margin = new Thickness(0, 8, 0, 0);
        sp.Children.Add(_planCoordText);
        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var copy = new Button { Content = Loc("StrObsPlanCopy"), ToolTip = Loc("StrObsPlanCopyTip"), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
        copy.Click += (_, _) =>
        {
            string text = PlanCoordinates();
            if (text.Length == 0) return;
            try { Clipboard.SetText(text); _planCoordText.Text = Fmt("StrObsPlanCopied", text); }
            catch (Exception ex) { Logger.Warn($"[Observatory] coordinates not copied: {ex.Message}"); }   // the clipboard is held by another program
        };
        actions.Children.Add(copy);
        var remove = new Button { Content = Loc("StrObsPlanRemove"), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
        remove.Click += (_, _) =>
        {
            _plan = null; _computeVersion++;
            _map.SetPlan(null); _map.SetCoverage(null);
            ShowPlanPanel();
        };
        actions.Children.Add(remove);
        actions.Children.Add(RoutePickButton(new Thickness(0, 0, 6, 4)));
        sp.Children.Add(actions);
        return Card(sp);
    }

    // ── a connection between two nodes ──

    /// <summary>Looks for chains of nodes that would connect two nodes, and shows up to three proposals
    /// (see <see cref="LinkRoutePlanner"/>). New nodes are computed with the antenna height, gain and
    /// forest switch of the planning panel. Nothing is sent.</summary>
    public async Task PlanRouteAsync(uint a, uint b)
    {
        var graph = _graph;
        if (graph == null || !graph.Nodes.TryGetValue(a, out var na) || !graph.Nodes.TryGetValue(b, out var nb) || !na.HasPosition || !nb.HasPosition) return;
        _plan = null;
        // another pair of ends: the old proposals go at once; the same pair again keeps them until the new ones are there
        if (_route != null && (_route.A != a || _route.B != b)) { _route = null; _map.SetRoutes(null); }
        if (_layer != ObservatoryLayer.Planning) SetLayer(ObservatoryLayer.Planning);
        _map.SetPlan(null);
        _map.SetCoverage(null);
        _map.Select(0);
        _map.Highlight(new[] { a, b });
        int version = ++_computeVersion;
        Banner(Loc("StrObsComputing"));
        double height = _planHeight, gain = _planGain;
        // fine terrain and forest over the corridor between the two ends, with the room the search takes to both sides
        double south = Math.Min(na.Lat!.Value, nb.Lat!.Value) - 0.3, west = Math.Min(na.Lon!.Value, nb.Lon!.Value) - 0.45,
               north = Math.Max(na.Lat.Value, nb.Lat.Value) + 0.3, east = Math.Max(na.Lon.Value, nb.Lon.Value) + 0.45;
        var (elev, canopy, fineTerrain) = await PlanTerrainAsync(south, west, north, east);
        var forest = await ForestAsync(south, west, north, east);
        var landUse = await LandUseAsync(south, west, north, east);
        RoutePlan plan;
        var budget = Budget;
        try { plan = await Task.Run(() => LinkRoutePlanner.Plan(graph, a, b, elev, height, gain, forest: forest, budget: budget, canopy: canopy, landUse: landUse)); }
        catch (Exception ex) { Logger.Warn($"[Observatory] connection not planned: {ex.Message}"); UpdateBanner(); return; }
        if (version != _computeVersion) return;
        _route = plan;
        _routeElev = elev;
        _routeCoverage = null;
        _routeTerrain = fineTerrain;
        _routeBudget = budget;
        _routeForest = forest;
        _routeLandUse = landUse;
        _routeSel = 0;
        ShowRouteOnMap(fit: true);
        UpdateBanner();
        if (_layer == ObservatoryLayer.Planning) ShowPlanPanel();
        await ShowRouteCoverageAsync();
    }

    /// <summary>Radius the coverage of the new nodes of a planned connection is computed to.</summary>
    public const double RouteCoverageKm = 30;

    /// <summary>
    /// The computed coverage of the new nodes of the chosen proposal, as one surface under the chain: what
    /// the connection would bring to the area, without planning each of its nodes again by hand. Nothing
    /// for a proposal that needs no new node.
    /// </summary>
    private async Task ShowRouteCoverageAsync()
    {
        var plan = _route;
        int chosen = _routeSel, version = _computeVersion;
        if (plan == null || chosen < 0 || chosen >= plan.Proposals.Count) return;
        var graph = _graph;
        var stops = plan.Proposals[chosen].Stops.Skip(1).SkipLast(1).ToList();     // every node between the two ends
        _routeCoverage = null;
        if (stops.Count == 0) { _map.SetCoverage(null); return; }
        var elev = _routeElev; var canopy = _routeTerrain?.Canopy; var forest = _routeForest; var landUse = _routeLandUse;
        double fresh = LinkBudget.OffsetDb(_routeBudget, true, false), standing = LinkBudget.OffsetDb(_routeBudget, false, false);
        var sites = stops.Select(s =>
        {
            if (s.IsNew) return new CoverageSite(s.Lat, s.Lon, plan.NewHeightM, plan.NewGainDbi, -fresh, InForest: true,
                Clutter: Clutter.FromLandUse(landUse, s.Lat, s.Lon, plan.NewHeightM));
            // an existing node of the chain: with the antenna it has on record, where it stands
            var antenna = graph != null && graph.Nodes.TryGetValue(s.NodeId, out var node) ? node.Antenna : null;
            return new CoverageSite(s.Lat, s.Lon, antenna?.HeightM ?? LinkPredictor.DefaultHeightM, antenna?.GainDbi ?? LinkPredictor.ReferenceGainDbi, -standing,
                antenna is { IsDirectional: true } ? antenna.BeamAngle : null, antenna is { IsDirectional: true } ? antenna.Orientation : null);
        }).ToList();
        CoverageRaster raster;
        try { raster = await Task.Run(() => CoverageCalculator.Compute(elev, sites, RouteCoverageKm, size: 150, forest: forest, canopy: canopy)); }
        catch (Exception ex) { Logger.Warn($"[Observatory] coverage of the new nodes not computed: {ex.Message}"); return; }
        if (version != _computeVersion || !ReferenceEquals(plan, _route) || chosen != _routeSel || _layer != ObservatoryLayer.Planning) return;
        _routeCoverage = raster;
        _map.SetCoverage(raster);
        ShowPlanPanel();
    }

    private string StopName(RouteStop s) => s.IsNew ? Fmt("StrObsRouteNewName", s.Name) : s.Name;

    /// <summary>While a connection is planned the map does not take clicks for a single new node, and the
    /// nodes of the chosen chain stand out: its two ends and the existing nodes it runs over.</summary>
    private void ShowRouteOnMap(bool fit = false)
    {
        _map.PlacingEnabled = _layer == ObservatoryLayer.Planning && _route == null && _pinNode == 0 || _pinNode != 0;
        if (_route == null) { _map.SetRoutes(null); return; }
        _map.SetRoutes(_route.Proposals, _routeSel, fit);
        var chain = _routeSel >= 0 && _routeSel < _route.Proposals.Count
            ? _route.Proposals[_routeSel].Stops.Where(s => !s.IsNew).Select(s => s.NodeId) : Enumerable.Empty<uint>();
        _map.Highlight(chain.Append(_route.A).Append(_route.B).Distinct());
    }

    /// <summary>The chain of a proposal from end to end, one node per line: name, latitude and longitude
    /// in decimal degrees. The new sites and the existing nodes it runs over alike.</summary>
    public string RouteCoordinates(int proposal)
    {
        if (_route == null || proposal < 0 || proposal >= _route.Proposals.Count) return string.Empty;
        return string.Join(Environment.NewLine, _route.Proposals[proposal].Stops
            .Select(s => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{StopName(s)}: {s.Lat:0.00000}, {s.Lon:0.00000}")));
    }

    /// <summary>Chooses one of the proposals, as a click on its card does.</summary>
    public void SelectRoute(int proposal)
    {
        if (_route == null || proposal < 0 || proposal >= _route.Proposals.Count) return;
        _routeSel = proposal;
        _routeCoverage = null;
        ShowRouteOnMap();
        if (_layer == ObservatoryLayer.Planning) ShowPlanPanel();
        _ = ShowRouteCoverageAsync();
    }

    private void RenderRoutePanel()
    {
        var plan = _route!;
        string Name(uint id) => _graph != null && _graph.Nodes.TryGetValue(id, out var n) ? n.Name : $"!{id:x8}";
        string Class(LinkLikelihood l) => Loc(l == LinkLikelihood.Plausible ? "StrObsLikelyPlausible" : l == LinkLikelihood.Possible ? "StrObsLikelyPossible" : "StrObsLikelyUnlikely");

        var head = new StackPanel();
        head.Children.Add(Text(Fmt("StrObsRouteTitle", Name(plan.A), Name(plan.B)), 13, bold: true));
        if (plan.Direct is { } direct)
            head.Children.Add(Text(Fmt("StrObsRouteDirect", plan.DirectKm, Class(direct.Likelihood), direct.MarginDb), 11.5, Theme.TextMuted));
        // the two ends: with the antenna the map has on record, or with what is assumed where it has none
        foreach (uint end in new[] { plan.A, plan.B })
        {
            if (_graph == null || !_graph.Nodes.TryGetValue(end, out var node)) continue;
            double gain = node.Antenna?.GainDbi ?? LinkPredictor.ReferenceGainDbi;
            string line = node.Antenna?.HeightM is double known
                ? Fmt(node.ManualAntenna?.HeightM != null ? "StrObsRouteEndManual" : "StrObsRouteEndKnown", node.Name, known, gain)
                : Fmt("StrObsRouteEndAssumed", node.Name, LinkRoutePlanner.EndDefaultHeightM, gain);
            if (node.Antenna is { IsDirectional: true } aimed) line += Fmt("StrObsRouteEndAimed", Compass(aimed.Orientation!.Value));
            var endLine = Text(line, 11.5, node.Antenna?.HeightM != null ? Theme.TextMuted : Theme.Warn);
            // a click leads to the node, where its antenna can be entered
            endLine.Cursor = System.Windows.Input.Cursors.Hand;
            endLine.ToolTip = Loc("StrObsRouteEndTip");
            uint endId = end;
            endLine.MouseLeftButtonUp += (_, _) => { _antennaEdit = endId; SelectNode(endId, fromMap: true); };
            head.Children.Add(endLine);
        }
        head.Children.Add(Text(Fmt("StrObsRouteAssume", plan.NewHeightM, plan.NewGainDbi), 11.5, Theme.TextMuted));
        head.Children.Add(Text(BudgetLine(_routeBudget), 11.5, Theme.TextMuted));
        head.Children.Add(Text(Loc(!_planForest ? "StrObsRouteForestOff" : _routeForest == null ? "StrObsPlanForestNoData"
            : plan.NewHeightM >= LinkPredictor.ForestHeightM ? "StrObsRouteForestAbove" : "StrObsRouteForestOn"), 11.5, Theme.TextMuted));
        head.Children.Add(Text(!_planBuilt ? Loc("StrObsRouteBuiltOff") : _routeLandUse == null ? Loc("StrObsPlanBuiltNoData")
            : Fmt("StrObsRouteBuiltOn", Clutter.MaxLossDb), 11.5, Theme.TextMuted));
        if (plan.EndsCoarse) head.Children.Add(Text(Loc("StrObsRouteCoarse"), 11.5, Theme.Warn));
        if (plan.Proposals.Count == 0) head.Children.Add(Text(Fmt("StrObsRouteNone", plan.Candidates), 12, Theme.Warn));
        else if (!plan.Proposals[0].AllPlausible) head.Children.Add(Text(Loc("StrObsRouteOnlyPossible"), 11.5, Theme.Warn));
        var remove = new Button { Content = Loc("StrObsRouteRemove"), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Left };
        remove.Click += (_, _) =>
        {
            _route = null; _routeCoverage = null; _computeVersion++;
            ShowRouteOnMap();
            _map.SetCoverage(null);
            _map.Highlight(Array.Empty<uint>());
            UpdateBanner();
            ShowPlanPanel();
        };
        var routeActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        remove.Margin = new Thickness(0, 0, 6, 4);
        routeActions.Children.Add(remove);
        routeActions.Children.Add(RoutePickButton(new Thickness(0, 0, 6, 4)));
        head.Children.Add(routeActions);
        _selectionPanel.Children.Add(Card(head));
        _selectionPanel.Children.Add(BuildRouteControls());

        for (int k = 0; k < plan.Proposals.Count; k++)
        {
            var p = plan.Proposals[k];
            bool chosen = k == _routeSel;
            var sp = new StackPanel();
            string kind = Loc(p.Kind switch
            {
                RouteKind.FewestNodes => "StrObsRouteKindFewest", RouteKind.BestReserve => "StrObsRouteKindReserve",
                RouteKind.Independent => "StrObsRouteKindIndependent", _ => "StrObsRouteKindAlternative",
            });
            sp.Children.Add(Text($"{k + 1} · {kind}", 12, chosen ? Theme.Brand : Theme.Text, bold: true));
            string nodes = p.NewNodes == 0 ? Loc("StrObsRouteNew0") : p.NewNodes == 1 ? Loc("StrObsRouteNew1") : Fmt("StrObsRouteNewN", p.NewNodes);
            sp.Children.Add(Text(Fmt("StrObsRouteSummary", nodes, p.Relays, p.TotalKm), 11.5));
            sp.Children.Add(Text(p.WeakestMarginDb is double weakest ? Fmt("StrObsRouteWeakest", weakest) : Loc("StrObsRouteAllMeasured"), 11.5,
                p.WeakestMarginDb < LinkBudget.PlausibleMarginDb ? Theme.Warn : Theme.TextMuted));
            if (p.Relays > HopLimit) sp.Children.Add(Text(Fmt("StrObsRouteHopWarn", HopLimit), 11.5, Theme.Warn));
            // a way around that only exists with weaker links, next to proposals that are plausible throughout
            if (!p.AllPlausible && plan.Proposals[0].AllPlausible) sp.Children.Add(Text(Loc("StrObsRoutePossibleLegs"), 11.5, Theme.Warn));
            if (chosen && p.Relays > 0)
                sp.Children.Add(Text(_routeCoverage is { } cover
                    ? Fmt("StrObsRouteCoverage", cover.PlausibleCells * cover.CellKm2, cover.PossibleCells * cover.CellKm2)
                    : Loc("StrObsRouteCoverageBusy"), 11.5, Theme.TextMuted));
            if (chosen)
            {
                for (int i = 0; i < p.Legs.Count; i++)
                {
                    var leg = p.Legs[i];
                    string from = StopName(p.Stops[i]), to = StopName(p.Stops[i + 1]);
                    var line = Text(leg.Measured
                        ? Fmt("StrObsRouteLegMeasured", from, to, leg.DistanceKm, leg.Snr is float snr ? Fmt("StrObsRouteLegSnr", snr) : string.Empty)
                        : Fmt("StrObsRouteLeg", from, to, leg.DistanceKm, Class(leg.Likelihood), leg.MarginDb), 11.5,
                        leg.Measured ? Theme.Info : leg.Likelihood == LinkLikelihood.Plausible ? Theme.Text : Theme.Warn);
                    line.Margin = new Thickness(0, i == 0 ? 6 : 2, 0, 0);
                    sp.Children.Add(line);
                }
                foreach (var s in p.Stops.Skip(1).SkipLast(1))
                {
                    string at = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{s.Lat:0.00000}, {s.Lon:0.00000}");
                    string where = s.GroundM is double ground ? Fmt("StrObsRouteSite", StopName(s), at, ground) : Fmt("StrObsRouteSiteNoGround", StopName(s), at);
                    if (!s.IsNew) where += Loc("StrObsRouteSiteExisting");
                    else
                    {
                        if (_routeForest?.Invoke(s.Lat, s.Lon) == true) where += Loc("StrObsRouteSiteForest");
                        if (_routeLandUse?.Invoke(s.Lat, s.Lon) is byte built && built != 0) where += Loc("StrObsRouteSiteBuilt");
                    }
                    var site = Text(where, 11.5, Theme.TextMuted);
                    site.Margin = new Thickness(0, 2, 0, 0);
                    sp.Children.Add(site);
                }
                if (p.Relays > 0)
                {
                    int index = k;
                    var copy = new Button { Content = Loc("StrObsPlanCopy"), Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Left };
                    copy.Click += (_, e) =>
                    {
                        e.Handled = true;
                        try { Clipboard.SetText(RouteCoordinates(index)); copy.Content = Loc("StrObsRouteCopied"); }
                        catch (Exception ex) { Logger.Warn($"[Observatory] coordinates not copied: {ex.Message}"); }
                    };
                    sp.Children.Add(copy);
                }
            }
            var card = Card(sp);
            if (chosen) card.SetResourceReference(Border.BorderBrushProperty, Theme.Brand);
            else
            {
                card.Cursor = System.Windows.Input.Cursors.Hand;
                int index = k;
                card.MouseLeftButtonUp += (_, _) => SelectRoute(index);
            }
            _selectionPanel.Children.Add(card);
        }
        var foot = new StackPanel();
        // fewer than three: said, so that nobody waits for more
        if (plan.Proposals.Count is > 0 and < LinkRoutePlanner.WantedProposals)
        {
            bool onlyDirect = plan.Proposals.Count == 1 && plan.Proposals[0].Relays == 0;
            var fewer = Text(onlyDirect ? Loc("StrObsRouteFewerDirect") : Fmt(plan.Proposals.Count == 1 ? "StrObsRouteFewerOne" : "StrObsRouteFewer", plan.Proposals.Count), 11.5, Theme.TextMuted);
            fewer.Margin = new Thickness(0, 0, 0, 6);
            foot.Children.Add(fewer);
        }
        foot.Children.Add(Text(Loc("StrObsRouteNote") + " " + ModelNote(plan.WithTerrain), 11, Theme.TextFaint));
        foot.Children.Add(TerrainLine(_routeTerrain, plan.WithTerrain));
        _selectionPanel.Children.Add(Card(foot));
    }

    private readonly TextBlock _planCoordText = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };

    /// <summary>The site of the planned node as "latitude, longitude" in decimal degrees with a point,
    /// five places (about a metre): the form maps and other programs take. Empty without a planned node.</summary>
    public string PlanCoordinates() => _plan == null ? string.Empty
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{_plan.Lat:0.00000}, {_plan.Lon:0.00000}");

    private void Replan()
    {
        if (_plan == null) return;
        _plan = _plan with
        {
            HeightM = _planHeight, GainDbi = _planGain, Role = _planRole,
            BeamAngle = _planDirectional ? _planBeam : null, Orientation = _planDirectional ? _planOrientation : null,
        };
        _ = EvaluatePlanAsync();
    }

    private async Task EvaluatePlanAsync()
    {
        if (_plan == null || _ctx == null) return;
        int version = ++_computeVersion;
        var plan = _plan; var ctx = _ctx; var nodes = _inputNodes; var links = _inputLinks;
        _map.SetPlan(plan);
        _planCoordText.Text = Fmt("StrObsPlanCoords", PlanCoordinates());
        if (_layer == ObservatoryLayer.Planning && (_selectionPanel.Children.Count == 0 || !ReferenceEquals(_selectionPanel.Children[0], _planControls))) ShowPlanPanel();
        // fine terrain for what the coverage of the site reaches
        var (elev, canopy, fineTerrain) = await PlanTerrainAsync(plan.Lat - 0.4, plan.Lon - 0.62, plan.Lat + 0.4, plan.Lon + 0.62);
        var forest = await ForestAsync(plan.Lat - 0.01, plan.Lon - 0.015, plan.Lat + 0.01, plan.Lon + 0.015);      // the trees right around the site
        var (clutter, buildings) = await SiteClutterAsync(plan.Lat, plan.Lon, plan.HeightM, fineTerrain);     // the buildings right around it
        var budget = Budget;
        double settings = LinkBudget.OffsetDb(budget, true, false);             // towards a station that exists: reference power, no cable
        var (result, raster) = await Task.Run(() => (
            MeshPlanner.Evaluate(ctx.OwnNodeId, nodes, links, plan, elev, ctx.HopLimit, DateTime.UtcNow, forest, budget, canopy, clutter == null ? null : clutter.LossDb),
            CoverageCalculator.Compute(elev, new[] { new CoverageSite(plan.Lat, plan.Lon, plan.HeightM, plan.GainDbi, -settings, plan.BeamAngle, plan.Orientation, InForest: true, Clutter: clutter) }, forest: forest, canopy: canopy)));
        if (version != _computeVersion || _layer != ObservatoryLayer.Planning) return;
        _map.SetPlan(plan, result.Links);
        _map.SetCoverage(raster);

        _planResults.Children.Clear();
        int plausible = result.Links.Count(l => l.Likelihood == LinkLikelihood.Plausible), possible = result.Links.Count(l => l.Likelihood == LinkLikelihood.Possible);
        _planResults.Children.Add(Text(Fmt("StrObsPlanLinks", plausible, possible), 12, bold: true));
        _planResults.Children.Add(Text(result.NewlyReachable.Count > 0 ? Fmt("StrObsPlanReach", result.NewlyReachable.Count) : Loc("StrObsPlanReachNone"), 11.5,
            result.NewlyReachable.Count > 0 ? Theme.Ok : Theme.TextMuted));
        if (result.NoLongerCritical.Count > 0)
            _planResults.Children.Add(Text(Fmt("StrObsPlanCritical", string.Join(", ", result.NoLongerCritical.Take(6).Select(id => result.Before.Nodes[id].Name))), 11.5, Theme.Ok));
        _planResults.Children.Add(Text(Fmt("StrObsCoverageAreas", raster.PlausibleCells * raster.CellKm2, raster.PossibleCells * raster.CellKm2), 11.5, Theme.TextMuted));
        if (AntennaPattern.IsDirectional(plan.BeamAngle, plan.Orientation))
        {
            _planResults.Children.Add(Text(Fmt("StrObsCoverageDirectional", Compass(plan.Orientation!.Value), plan.BeamAngle!.Value, AntennaPattern.FrontToBackFor(plan.BeamAngle.Value)), 11.5, Theme.TextMuted));
            // where the antenna points the terrain may stand in the way: then the surface does not follow the wedge
            if (elev != null)
            {
                double Terrain(double bearing)
                {
                    double rad = bearing * Math.PI / 180;
                    double lat = plan.Lat + Math.Cos(rad) * AimCheckKm / 111.32, lon = plan.Lon + Math.Sin(rad) * AimCheckKm / (111.32 * Math.Cos(plan.Lat * Math.PI / 180));
                    return LinkPredictor.Score(elev, plan.Lat, plan.Lon, plan.HeightM, lat, lon, LinkPredictor.DefaultHeightM, canopy: canopy).TerrainLossDb;
                }
                double ahead = Terrain(plan.Orientation.Value), behind = Terrain(plan.Orientation.Value + 180);
                if (ahead >= AimBlockedDb) _planResults.Children.Add(Text(Fmt("StrObsPlanAimTerrain", AimCheckKm, ahead, behind), 11.5, Theme.Warn));
            }
        }
        if (ForestLine(forest, plan.Lat, plan.Lon, plan.HeightM) is { } trees) _planResults.Children.Add(trees);
        foreach (var line in BuiltLines(clutter, buildings)) _planResults.Children.Add(line);
        _planResults.Children.Add(Text(BudgetLine(budget), 11.5, Theme.TextMuted));
        if (!MeshGraph.RoleRelays(plan.Role)) _planResults.Children.Add(Text(Loc("StrObsPlanMuteNote"), 11.5, Theme.TextMuted));
        int coarse = result.Links.Count(l => l.Likelihood != LinkLikelihood.Unlikely && l.PositionCoarse);
        if (coarse > 0) _planResults.Children.Add(Text(Fmt("StrObsPlanCoarse", coarse), 11.5, Theme.TextMuted));
        foreach (var l in result.Links.Where(l => l.Likelihood != LinkLikelihood.Unlikely).Take(10))
        {
            var line = Text($"{result.Before.Nodes[l.NodeId].Name} · {l.DistanceKm:0.0} km · {Loc(l.Likelihood == LinkLikelihood.Plausible ? "StrObsLikelyPlausible" : "StrObsLikelyPossible")}"
                + " · " + Fmt("StrObsMargin", l.MarginDb)
                + (l.PositionCoarse ? " · " + Loc("StrObsCoarse") : string.Empty), 11.5, l.Likelihood == LinkLikelihood.Plausible ? Theme.Text : Theme.TextMuted);
            line.Margin = new Thickness(0, 3, 0, 0);
            _planResults.Children.Add(line);
        }
        var note = Text(Loc("StrObsPlanOnlyPlausible") + " " + ModelNote(result.WithTerrain), 11, Theme.TextFaint);
        note.Margin = new Thickness(0, 6, 0, 0);
        _planResults.Children.Add(note);
        _planResults.Children.Add(TerrainLine(fineTerrain, elev != null));
    }

    private static string Age(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalHours < 48 ? Fmt("StrObsAgeHours", Math.Max(0, d.TotalHours)) : Fmt("StrObsAgeDays", d.TotalDays);
    }

    private static string Sources(LinkSources e)
    {
        var parts = new List<string>();
        if (e.HasFlag(LinkSources.OwnReception))    parts.Add(Loc("StrObsSrcOwn"));
        if (e.HasFlag(LinkSources.Traceroute))      parts.Add(Loc("StrObsSrcTrace"));
        if (e.HasFlag(LinkSources.NeighborInfo))    parts.Add(Loc("StrObsSrcNi"));
        if (e.HasFlag(LinkSources.MapGateway))      parts.Add(Loc("StrObsSrcMapGw"));
        if (e.HasFlag(LinkSources.MapTraceroute))   parts.Add(Loc("StrObsSrcMapTr"));
        if (e.HasFlag(LinkSources.MapNeighborInfo)) parts.Add(Loc("StrObsSrcMapNi"));
        return string.Join(", ", parts);
    }

    private void ShowSelection(uint id)
    {
        _selectionPanel.Children.Clear();
        if (_graph != null && _summary != null && _map.SelectedNodes.Count > 1) { ShowMultiSelection(); return; }
        if (id == 0 || _graph == null || _summary == null || !_graph.Nodes.TryGetValue(id, out var n))
        {
            _selectionPanel.Children.Add(Card(Text(Loc("StrObsSelectHint"), 12, Theme.TextMuted)));
            return;
        }

        var head = new StackPanel();
        head.Children.Add(Text(n.Name, 13, bold: true));
        var facts = new List<string> { $"!{n.Id:x8}" };
        if (!string.IsNullOrEmpty(n.Role)) facts.Add(MeshGraph.RoleLabel(n.Role));
        facts.Add(HeardText(n));
        head.Children.Add(Text(string.Join(" · ", facts), 11.5, Theme.TextMuted));
        string pos = !n.HasPosition ? Loc("StrObsNodePosUnknown")
                   : n.PositionUncertaintyM is double m ? (m <= 0 ? Loc("StrObsNodePosExact") : Fmt("StrObsNodePos", m))
                   : Loc("StrObsNodePosNoPrecision");
        head.Children.Add(Text(n.PositionPinned ? Loc("StrObsNodePosPinned") : pos + (n.PositionFromMap ? Loc("StrObsNodePosMap") : string.Empty), 11.5, Theme.TextMuted));
        bool canAsk = !n.HasPosition && _requestPosition != null && !n.IsOwn && !n.KnownOnlyFromMap;
        bool asking = false;
        if (!n.HasPosition)
        {
            head.Children.Add(Text(Loc(_onlineOn ? "StrObsNodePosHintNone" : "StrObsNodePosHintOnline"), 11.5, Theme.TextMuted));
            if (_positionAsked.TryGetValue(n.Id, out var askedAt))
            {
                asking = DateTime.UtcNow - askedAt < PositionAnswerTime;
                head.Children.Add(Text(Fmt(asking ? "StrObsPosAsked" : "StrObsPosNoAnswer", askedAt.ToLocalTime()), 11.5, Theme.Text));
            }
            if (_positionNotSent == n.Id) head.Children.Add(Text(Loc("StrObsPosNotSent"), 11.5, Theme.Warn));
        }
        if (!n.Relays) head.Children.Add(Text(Loc("StrObsNodeNoRelay"), 11.5, Theme.TextMuted));
        if (_loads.FirstOrDefault(l => l.Id == n.Id) is { PairsLost: > 0 } carried)
            head.Children.Add(carried.LoadBearing
                ? DataText(Fmt("StrObsNodeLoad", carried.Share * 100, HopLimit), 11.5, DataColors.ObsLoadBearing)
                : Text(Fmt("StrObsNodeLoad", carried.Share * 100, HopLimit), 11.5, Theme.TextMuted));
        if (n.IsGateway || n.Antenna != null)
        {
            var parts = new List<string>();
            if (n.Antenna is { } ant)
            {
                if (!string.IsNullOrEmpty(ant.Type))
                    parts.Add(ant.Type switch { "rundstrahler" => Loc("StrObsAntOmni"), "richtantenne" => Loc("StrObsAntDirectional"), _ => ant.Type });
                if (ant.GainDbi is double gain) parts.Add($"{gain:0.#} dBi");
                if (ant.HeightM is double height) parts.Add(Fmt("StrObsAntHeight", height));
                if (!string.IsNullOrEmpty(ant.Placement)) parts.Add(ant.Placement);
                if (ant.BeamAngle is double beam && ant.Orientation is double heading) parts.Add(Fmt("StrObsAntBeam", beam, Compass(heading), heading));
            }
            head.Children.Add(Text((n.IsGateway ? Loc("StrObsNodeGateway") : string.Empty)
                + (parts.Count > 0 ? (n.IsGateway ? " · " : string.Empty) + Fmt("StrObsNodeAntenna", string.Join(", ", parts)) : string.Empty)
                + (n.AntennaManual ? Loc("StrObsNodeAntennaManual") : string.Empty), 11.5, Theme.TextMuted));
        }
        if (!n.IsOwn && _graph.OwnNodeId != 0)
            head.Children.Add(Text(_summary.LinksFromOwn.TryGetValue(n.Id, out int links)
                ? (links <= 1 ? Loc("StrObsNodeDirect") : links == 2 ? Loc("StrObsNodeHopsOne") : Fmt("StrObsNodeHops", links - 1))
                : Loc("StrObsNodeNoPath"), 11.5, Theme.TextMuted));

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button Btn(string key, Action click)
        {
            var b = new Button { Content = Loc(key), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
            b.Click += (_, _) => click();
            return b;
        }
        if (_openNodeInfo != null && !n.KnownOnlyFromMap) buttons.Children.Add(Btn("StrObsBtnNodeInfo", () => _openNodeInfo(n.Id)));
        if (_openTraceroute != null && !n.IsOwn && !n.KnownOnlyFromMap) buttons.Children.Add(Btn("StrObsBtnTraceroute", () => { _refreshOnReturn = true; _openTraceroute(n.Id); }));
        bool simulating = _map.FailedNodes.Count == 1 && _map.FailedNode == n.Id;
        if (n.Partners.Count > 0)                            // also our own node: its failure is seen from the rest of the mesh
            buttons.Children.Add(simulating
                ? Btn("StrObsBtnEndSim", () => { _map.ShowFailure(0, Array.Empty<uint>()); ShowSelection(n.Id); })
                : Btn("StrObsBtnSimulate", () => Simulate(new[] { n.Id })));
        // no position: ask the node for it (one packet), or look it up in the online source
        if (canAsk && !asking) buttons.Children.Add(Btn("StrObsBtnAskPosition", () => AskPosition(n.Id)));
        if (!n.HasPosition && !_onlineOn) buttons.Children.Add(Btn("StrObsBtnOnline", () => OnlineToggleRequested?.Invoke(true)));
        // a site set by hand: for a node that sends no position, or only a blurred one. Stored locally only.
        buttons.Children.Add(Btn("StrObsBtnPin", () => BeginPin(n.Id)));
        if (n.PositionPinned) buttons.Children.Add(Btn("StrObsBtnUnpin", () => { try { _db.ClearSitePin(n.Id); } catch { } Refresh(); }));
        // height and gain of the antenna, entered by hand where the map has none or the user knows better
        buttons.Children.Add(Btn("StrObsBtnAntenna", () => { _antennaEdit = _antennaEdit == n.Id ? 0 : n.Id; ShowSelection(n.Id); }));
        head.Children.Add(buttons);
        if (_antennaEdit == n.Id) head.Children.Add(AntennaEditor(n));
        _selectionPanel.Children.Add(Card(head));

        if (simulating) _selectionPanel.Children.Add(Card(SimulationText(new[] { n.Id })));

        var linksPanel = new StackPanel();
        linksPanel.Children.Add(Text(Fmt("StrObsNodeLinks", n.Partners.Count), 12, bold: true));
        foreach (var e in _graph.Edges.Where(e => e.A == n.Id || e.B == n.Id).OrderByDescending(e => e.LastSeenUtc).Take(40))
        {
            uint other = e.Other(n.Id);
            var hears = n.Id == e.A ? e.AHearsB : e.BHearsA;      // this node hears the other
            var heardBy = n.Id == e.A ? e.BHearsA : e.AHearsB;
            string dir = e.Bidirectional ? Loc("StrObsDirBoth") : hears != null ? Loc("StrObsDirHears") : Loc("StrObsDirHeardBy");
            string snr = e.Bidirectional
                ? $"{(hears!.Snr is float a ? a.ToString("0.0") : "?")} / {(heardBy!.Snr is float b ? b.ToString("0.0") : "?")} dB"
                : (hears ?? heardBy)!.Snr is float s ? $"{s:0.0} dB" : Loc("StrObsNoSnr");
            var row = new StackPanel { Margin = new Thickness(0, 5, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
            var name = Text(_graph.Nodes[other].Name, 12);
            if (e.WeakestSnr is float w) name.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(SignalRating.ColorHex(w)));
            row.Children.Add(name);
            row.Children.Add(Text($"{dir} · {snr} · {Sources(e.Evidence)} · {Age(e.LastSeenUtc)}", 11, Theme.TextMuted));
            row.MouseLeftButtonUp += (_, _) => SelectNode(other, fromMap: false);
            linksPanel.Children.Add(row);
        }
        _selectionPanel.Children.Add(Card(linksPanel));
    }

    /// <summary>The small form for a node's antenna: height above ground and gain. Empty fields leave the
    /// value to the map. Stored locally, like a site set by hand.</summary>
    private UIElement AntennaEditor(GraphNode n)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var sp = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        TextBox Box(double? value, double fallback) => new()
        {
            Text = (value ?? fallback).ToString("0.#", culture), Width = 62, Margin = new Thickness(6, 0, 12, 0), FontSize = 11.5,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        var height = Box(n.ManualAntenna?.HeightM ?? n.Antenna?.HeightM, LinkRoutePlanner.EndDefaultHeightM);
        var gain = Box(n.ManualAntenna?.GainDbi ?? n.Antenna?.GainDbi, LinkPredictor.ReferenceGainDbi);
        row.Children.Add(Text(Loc("StrObsAntEditHeight"), 11.5, Theme.TextMuted, wrap: false));
        row.Children.Add(height);
        row.Children.Add(Text(Loc("StrObsAntEditGain"), 11.5, Theme.TextMuted, wrap: false));
        row.Children.Add(gain);
        foreach (var label in row.Children.OfType<TextBlock>()) label.VerticalAlignment = VerticalAlignment.Center;
        sp.Children.Add(row);
        var problem = Text(string.Empty, 11.5, Theme.Warn);
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var save = new Button { Content = Loc("StrObsAntEditSave"), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
        save.Click += (_, _) =>
        {
            if (!TryNumber(height.Text, 0, 300, out double h) || !TryNumber(gain.Text, -10, 30, out double g)) { problem.Text = Loc("StrObsAntEditInvalid"); return; }
            _ = SetAntennaAsync(n.Id, h, g);
        };
        actions.Children.Add(save);
        if (n.AntennaManual)
        {
            var clear = new Button { Content = Loc("StrObsAntEditClear"), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
            clear.Click += (_, _) => _ = SetAntennaAsync(n.Id, null, null);
            actions.Children.Add(clear);
        }
        sp.Children.Add(actions);
        sp.Children.Add(problem);
        sp.Children.Add(Text(Fmt("StrObsAntEditHint", LinkRoutePlanner.EndDefaultHeightM, LinkPredictor.ReferenceGainDbi), 11, Theme.TextFaint));
        return sp;
    }

    /// <summary>A number as the user types it: with a comma or a point.</summary>
    private static bool TryNumber(string text, double min, double max, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)
        && !double.IsNaN(value) && value >= min && value <= max;

    /// <summary>Stores the antenna the user entered for a node (both null removes the entry), and computes
    /// again what rests on it: a planned connection that ends at the node.</summary>
    public async Task SetAntennaAsync(uint id, double? heightM, double? gainDbi)
    {
        try { _db.SetAntennaOverride(id, heightM, gainDbi); }
        catch (Exception ex) { Logger.Warn($"[Observatory] antenna not stored: {ex.Message}"); return; }
        _antennaEdit = 0;
        await RefreshAsync();
        if (_route is { } route && (route.A == id || route.B == id)) await PlanRouteAsync(route.A, route.B);
    }

    private void Simulate(IReadOnlyCollection<uint> ids)
    {
        if (_graph == null || ids.Count == 0) return;
        var result = GraphAnalysis.SimulateFailures(_graph, ids, HopLimit);
        _map.Highlight(Array.Empty<uint>());
        _map.ShowFailure(ids, result.Lost, result.OutOfReach);
        ShowSelection(_map.SelectedNode);
    }

    /// <summary>Several nodes are selected (Ctrl+click): who they are, and what their joint failure would cut off.</summary>
    private void ShowMultiSelection()
    {
        var ids = _map.SelectedNodes.Where(_graph!.Nodes.ContainsKey).ToList();
        var sp = new StackPanel();
        sp.Children.Add(Text(Fmt("StrObsMultiTitle", ids.Count), 13, bold: true));
        foreach (uint id in ids.Take(20))
        {
            var row = Text(_graph.Nodes[id].Name, 12);
            row.Cursor = System.Windows.Input.Cursors.Hand;
            row.Margin = new Thickness(0, 2, 0, 0);
            uint captured = id;
            row.MouseLeftButtonUp += (_, _) => SelectNode(captured, fromMap: false);
            sp.Children.Add(row);
        }
        sp.Children.Add(Text(Loc("StrObsMultiHint"), 11, Theme.TextFaint));
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button Btn(string key, Action click)
        {
            var b = new Button { Content = Loc(key), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5 };
            b.Click += (_, _) => click();
            return b;
        }
        bool simulating = _map.FailedNodes.Count == ids.Count && ids.All(_map.FailedNodes.Contains);
        buttons.Children.Add(simulating
            ? Btn("StrObsBtnEndSim", () => { _map.ShowFailure(0, Array.Empty<uint>()); ShowSelection(_map.SelectedNode); })
            : Btn("StrObsBtnSimulateAll", () => Simulate(ids)));
        if (ids.Count == 2 && ids.All(id => _graph.Nodes[id].HasPosition))
            buttons.Children.Add(Btn("StrObsBtnRoute", () => _ = PlanRouteAsync(ids[0], ids[1])));
        buttons.Children.Add(Btn("StrObsBtnClearSel", () => SelectNode(0, fromMap: true)));
        sp.Children.Add(buttons);
        _selectionPanel.Children.Add(Card(sp));
        if (simulating) _selectionPanel.Children.Add(Card(SimulationText(ids)));
    }

    private UIElement SimulationText(IReadOnlyCollection<uint> failed)
    {
        var result = GraphAnalysis.SimulateFailures(_graph!, failed, HopLimit);
        var n = _graph!.Nodes[failed.First()];
        var sp = new StackPanel();
        if (result.Lost.Count == 0 && result.OutOfReach.Count > 0)
            sp.Children.Add(Text(failed.Count > 1 ? Fmt("StrObsSimNoCutMulti", failed.Count) : Fmt("StrObsSimNoCut", n.Name), 12, bold: true));
        else if (result.Lost.Count == 0)
            sp.Children.Add(Text(failed.Count > 1 ? Fmt("StrObsSimNoneMulti", failed.Count) : Fmt("StrObsSimNone", n.Name), 12, bold: true));
        else
        {
            sp.Children.Add(Text(failed.Count > 1 ? Fmt("StrObsSimResultMulti", failed.Count, result.Lost.Count)
                : result.Lost.Count == 1 ? Fmt("StrObsSimResultOne", n.Name) : Fmt("StrObsSimResult", n.Name, result.Lost.Count), 12, Theme.Alert, bold: true));
            int observed = result.Lost.Count(x => _graph!.Nodes[x].ReportsNeighbourhood);
            sp.Children.Add(Text(observed * 2 >= result.Lost.Count ? Fmt("StrObsSimConfirmed", observed, result.Lost.Count) : Loc("StrObsSimOpen"), 11.5, Theme.TextMuted));
            sp.Children.Add(Text(string.Join(", ", result.Lost.Take(14).Select(x => _graph!.Nodes[x].ShortName)) + (result.Lost.Count > 14 ? " …" : string.Empty), 11.5, Theme.TextMuted));
        }
        // still on a path, but a longer one than the hop limit allows: what the failure of a hilltop router does
        if (result.OutOfReach.Count > 0)
            sp.Children.Add(Text(result.OutOfReach.Count == 1 ? Fmt("StrObsSimBeyondOne", HopLimit) : Fmt("StrObsSimBeyond", result.OutOfReach.Count, HopLimit), 11.5, Theme.Warn));
        if (failed.Count == 1 && _loads.FirstOrDefault(l => l.Id == n.Id) is { PairsLost: > 0 } load)
            sp.Children.Add(Text(Fmt("StrObsSimLoad", load.Share * 100, HopLimit), 11.5, Theme.TextMuted));
        // our own node among the failed ones: the rest of the mesh is then looked at from another node
        if (_graph!.OwnNodeId != 0 && failed.Contains(_graph.OwnNodeId) && result.Root != 0 && _graph.Nodes.TryGetValue(result.Root, out var seenFrom))
            sp.Children.Add(Text(Fmt("StrObsSimFromOther", seenFrom.Name), 11.5, Theme.TextMuted));
        sp.Children.Add(Text(Loc("StrObsSimNote"), 11, Theme.TextFaint));
        return sp;
    }
}
