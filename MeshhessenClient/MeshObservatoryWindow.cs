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
using ModernWpf;

namespace MeshhessenClient;

/// <summary>What the map of the observatory shows.</summary>
public enum ObservatoryLayer { Topology, Critical, Coverage, Planning }

/// <summary>What the main window knows and the observatory needs for one evaluation.</summary>
public sealed record ObservatoryContext(
    uint OwnNodeId, IReadOnlyList<GraphNodeInput> LiveNodes, int HopLimit, int ShortHours, int LongDays,
    Dictionary<uint, string> NodeNames);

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

    private readonly bool _isDark;
    private readonly Color _bgCard, _borderCol, _fgMain, _fgSub, _fgMuted;
    private static readonly Color Accent = Color.FromRgb(0x20, 0xC9, 0x97);
    private static readonly Color Red = Color.FromRgb(0xF0, 0x4C, 0x4C), Yellow = Color.FromRgb(0xFF, 0xC1, 0x07), Blue = Color.FromRgb(0x58, 0xA6, 0xFF), Orange = Color.FromRgb(0xDB, 0x9A, 0x44);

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
    private static readonly Color Violet = ObservatoryMapView.Violet;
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
    private double _planHeight = 10, _planGain = LinkPredictor.ReferenceGainDbi;
    private string _planRole = "ROUTER";
    private bool _planDirectional;
    private double _planBeam = 60, _planOrientation;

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
        Func<uint, bool>? requestPosition = null, int hopLimit = GraphAnalysis.DefaultHopLimit)
    {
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

        _isDark    = ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark;
        _bgCard    = _isDark ? Color.FromRgb(22, 27, 34)    : Color.FromRgb(250, 251, 253);
        _borderCol = _isDark ? Color.FromRgb(48, 54, 61)    : Color.FromRgb(216, 222, 228);
        _fgMain    = _isDark ? Color.FromRgb(230, 237, 243) : Color.FromRgb(31, 35, 40);
        _fgSub     = _isDark ? Color.FromRgb(139, 148, 158) : Color.FromRgb(96, 105, 115);
        _fgMuted   = _isDark ? Color.FromRgb(110, 118, 129) : Color.FromRgb(140, 149, 158);

        Title = Loc("StrObsTitle");
        Width = 1240; Height = 800; MinWidth = 900; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(_isDark ? Color.FromRgb(13, 17, 23) : Color.FromRgb(243, 245, 247));
        Foreground = new SolidColorBrush(_fgMain);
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
        _map.IsDark = _isDark;
        _map.SetTileSource(tileSource);
        _map.NodeClicked += OnNodeClicked;
        _map.MapClicked += OnMapClicked;
        var mapArea = new Grid();
        mapArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mapArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mapArea.Children.Add(BuildLayerBar());
        var mapBorder = new Border { BorderBrush = new SolidColorBrush(_borderCol), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = _map, ClipToBounds = true };
        Grid.SetRow(mapBorder, 1);
        mapArea.Children.Add(mapBorder);
        _banner = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, _bgCard.R, _bgCard.G, _bgCard.B)), BorderBrush = new SolidColorBrush(Accent), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            Child = _bannerText,
        };
        Grid.SetRow(_banner, 1);
        mapArea.Children.Add(_banner);
        _unlocatedText.Foreground = new SolidColorBrush(_fgMain);
        _unlocatedChip = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, _bgCard.R, _bgCard.G, _bgCard.B)), BorderBrush = new SolidColorBrush(_borderCol), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(10, 0, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Cursor = System.Windows.Input.Cursors.Hand,
            Visibility = Visibility.Collapsed, Child = _unlocatedText, ToolTip = Loc("StrObsUnlocatedTip"),
        };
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
        Closed += (_, _) => { _timer.Stop(); _pendingTimer.Stop(); };
        // back from the traceroute window: what was asked for and measured in between belongs into the picture
        Activated += (_, _) =>
        {
            if (!IsLoaded || !_refreshOnReturn && DateTime.UtcNow - _lastRefresh <= TimeSpan.FromSeconds(20)) return;
            _refreshOnReturn = false;
            Refresh();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && _pinNode != 0) { EndPin(); e.Handled = true; } };
    }

    // ── layout ──

    private TextBlock Text(string text, double size = 12, Color? color = null, bool bold = false, bool wrap = true) => new()
    {
        Text = text, FontSize = size, Foreground = new SolidColorBrush(color ?? _fgMain),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    private Border Card(UIElement child, Thickness? margin = null) => new()
    {
        Background = new SolidColorBrush(_bgCard), BorderBrush = new SolidColorBrush(_borderCol), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = margin ?? new Thickness(0, 0, 0, 6), Child = child,
    };

    private FrameworkElement BuildHeader()
    {
        var grid = new Grid { Margin = new Thickness(12, 10, 12, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(Text(Loc("StrObsTitle"), 18, bold: true));
        left.Children.Add(Text(Loc("StrObsSubtitle"), 11.5, _fgSub));
        grid.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(Text(Loc("StrObsWindow"), 12, _fgSub, wrap: false));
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
        var hopLabel = Text(Loc("StrObsHops"), 12, _fgSub, wrap: false);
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
        _onlineStatus.Foreground = new SolidColorBrush(_fgSub);
        _onlineStatus.FontSize = 11.5;
        online.Children.Add(_onlineStatus);
        panel.Children.Add(online);

        var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Item(Shape shape, string key)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 2) };
            shape.VerticalAlignment = VerticalAlignment.Center; shape.Margin = new Thickness(0, 0, 5, 0);
            sp.Children.Add(shape);
            sp.Children.Add(Text(Loc(key), 11, _fgSub, wrap: false));
            legend.Children.Add(sp);
        }
        Ellipse Dot(Color c) => new() { Width = 10, Height = 10, Fill = new SolidColorBrush(c), Stroke = new SolidColorBrush(c), StrokeThickness = 1.6 };
        Ellipse Ring(Color c, bool dashed) => new() { Width = 13, Height = 13, Stroke = new SolidColorBrush(c), StrokeThickness = 2, StrokeDashArray = dashed ? new DoubleCollection { 1.5, 1.5 } : null };
        Line Dash(bool dashed) => new() { X1 = 0, X2 = 22, Y1 = 0, Y2 = 0, Stroke = new SolidColorBrush(_fgSub), StrokeThickness = 1.8, StrokeDashArray = dashed ? new DoubleCollection { 2.5, 1.8 } : null, Width = 22, Height = 2, Stretch = Stretch.None };
        Item(Dot(Accent), "StrObsLegOwn");
        Item(Dot(Blue), "StrObsLegRf");
        Item(Dot(Orange), "StrObsLegMqtt");
        Item(Dot(_fgSub), "StrObsLegMap");
        Item(new Path
        {
            Width = 16, Height = 12, Fill = new SolidColorBrush(Blue), Stroke = new SolidColorBrush(Blue), StrokeThickness = 2, StrokeEndLineCap = PenLineCap.Round,
            Data = new GeometryGroup { Children = { new EllipseGeometry(new Point(5, 7), 3.5, 3.5), new LineGeometry(new Point(8, 4), new Point(14, 1)) } },
        }, "StrObsLegDirectional");
        Item(Ring(Red, false), "StrObsLegCritical");
        Item(Ring(Yellow, true), "StrObsLegOpen");
        Item(Ring(Violet, false), "StrObsLegLoad");
        Item(Dash(false), "StrObsLegLink");
        Item(Dash(true), "StrObsLegMapLink");
        Item(new Rectangle { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.FromArgb(150, Accent.R, Accent.G, Accent.B)) }, "StrObsLegCoverage");
        Item(new Rectangle { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.FromArgb(110, Yellow.R, Yellow.G, Yellow.B)) }, "StrObsLegCoveragePossible");
        panel.Children.Add(legend);

        _statusText.Foreground = new SolidColorBrush(_fgMuted);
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
        void Tile(string titleKey, string value, string sub, Color? valueColor = null, Action? click = null, string? tipKey = null)
        {
            var sp = new StackPanel();
            sp.Children.Add(Text(Loc(titleKey), 11, _fgSub, wrap: false));
            sp.Children.Add(Text(value, 24, valueColor ?? _fgMain, bold: true, wrap: false));
            sp.Children.Add(Text(sub, 11, _fgSub));
            var card = Card(sp, new Thickness(0, 0, 6, 0));
            if (click != null)
            {
                card.Cursor = System.Windows.Input.Cursors.Hand;
                card.MouseLeftButtonUp += (_, _) => click();
                if (tipKey != null) card.ToolTip = Loc(tipKey);
            }
            _kpiGrid.Children.Add(card);
        }
        Color State(LedState st) => st switch { LedState.Good => Accent, LedState.Warning => Yellow, LedState.Alert => Red, _ => _fgSub };

        if (health != null && health.State != LedState.NoData)
            Tile("StrObsKpiHealth", $"{health.Score:0} %" + (health.Issues.Count > 0 ? " ⚠" : string.Empty),
                Fmt("StrObsKpiHealthSub", MeshHealthText.CoveragePercent(health)), State(health.State));
        else
            Tile("StrObsKpiHealth", "–", Loc("StrObsKpiHealthNone"));

        Tile("StrObsKpiNodes", s.NodesHeard.ToString(),
            Fmt("StrObsKpiNodesSub", s.NodesHeardOverRf, s.NodesOnlyViaMqtt) + (s.NodesOnlyFromMap > 0 ? Fmt("StrObsKpiNodesMap", s.NodesOnlyFromMap) : string.Empty));
        Tile("StrObsKpiCoverage", s.NodesHeard > 0 ? $"{s.TopologyCoverage * 100:0} %" : "–",
            Fmt("StrObsKpiCoverageSub", s.HeardNodesWithLink, s.NodesHeard),
            s.NodesHeard == 0 ? _fgSub : s.TopologyCoverage >= 0.5 ? Accent : s.TopologyCoverage >= 0.25 ? Yellow : Orange);
        Tile("StrObsKpiLinks", s.Edges.ToString(), Fmt("StrObsKpiLinksSub", s.BidirectionalEdges, s.EdgesOnlyFromMap));
        int confirmed = s.Critical.Count(c => c.Confirmed);
        int carrying = _loads.Count(l => l.LoadBearing);
        Tile("StrObsKpiCritical", confirmed.ToString(),
            Fmt("StrObsKpiCriticalSub", s.Critical.Count - confirmed) + (carrying > 0 ? Fmt("StrObsKpiCriticalLoad", carrying) : string.Empty),
            confirmed > 0 ? Red : s.Critical.Count > 0 ? Yellow : Accent,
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
                row.Children.Add(Text(_graph.Nodes[c.Id].Name, 12, c.Confirmed ? Red : Yellow));
                row.Children.Add(Text(Fmt(c.Confirmed ? "StrObsCriticalRowConfirmed" : "StrObsCriticalRowOpen", c.CutOff.Count, c.ObservedCutOff), 11, _fgSub));
                if (access.Contains(c.Id)) row.Children.Add(Text(Loc("StrObsCriticalRowAccess"), 11, _fgMuted));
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
        lp.Children.Add(Text(Fmt("StrObsLoadListNote", HopLimit), 11, _fgMuted));
        foreach (var l in carriers.Take(MaxLoadRows))
        {
            var node = _graph.Nodes[l.Id];
            var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
            row.Children.Add(Text(node.Name, 12, l.LoadBearing ? Violet : _fgMain));
            var parts = new List<string>();
            string role = MeshGraph.RoleLabel(node.Role);
            if (role.Length > 0) parts.Add(role);
            parts.Add(l.PairsLost > 0 ? Fmt("StrObsLoadRow", l.Share * 100) : Loc("StrObsLoadRowNone"));
            if (cut.TryGetValue(l.Id, out int hanging)) parts.Add(Fmt("StrObsLoadRowCut", hanging));
            row.Children.Add(Text(string.Join(" · ", parts), 11, _fgSub));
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
            _findingsPanel.Children.Add(Card(Text(Loc("StrObsNoFindings"), 12, _fgSub)));
            return;
        }
        foreach (var f in findings)
        {
            var color = f.Severity switch { FindingSeverity.Alert => Red, FindingSeverity.Warning => Yellow, _ => Blue };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new Border { Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 0, 1) });
            var sp = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            sp.Children.Add(Text(Fmt(f.TitleKey, f.TitleArgs), 12, bold: true));
            sp.Children.Add(Text(Fmt(f.DetailKey, f.DetailArgs), 11.5, _fgSub));
            if (f.NoteKey != null) sp.Children.Add(Text(Fmt(f.NoteKey, f.NoteArgs ?? Array.Empty<object>()), 11.5, _fgMain));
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

    private void OnNodeClicked(uint id, bool additive)
    {
        if (_pinNode != 0) return;                           // setting a site: only a click on the bare map counts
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
        _map.PlacingEnabled = _layer == ObservatoryLayer.Planning;
        UpdateBanner();
    }

    private void Banner(string? text)
    {
        if (_banner == null) return;
        _bannerText.Text = text ?? string.Empty;
        _bannerText.Foreground = new SolidColorBrush(_fgMain);
        _banner.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>What the layer needs from the user right now, written over the map where the click goes.</summary>
    private void UpdateBanner() => Banner(
        _pinNode != 0 ? _bannerText.Text
        : _layer == ObservatoryLayer.Planning && _plan == null ? Loc("StrObsPlanBanner")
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
        sp.Children.Add(Text(Loc(_onlineOn ? "StrObsUnlocatedNoteOnline" : "StrObsUnlocatedNote"), 11.5, _fgSub));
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
            row.Children.Add(Text(state, 11, _fgSub));
            uint id = n.Id;
            row.MouseLeftButtonUp += (_, _) => SelectNode(id, fromMap: false);
            sp.Children.Add(row);
        }
        if (nodes.Count > MaxUnlocatedListed) sp.Children.Add(Text(Fmt("StrObsUnlocatedMore", nodes.Count - MaxUnlocatedListed), 11, _fgMuted));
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
        _layer = layer;
        foreach (var (l, b) in _layerButtons) b.IsChecked = l == layer;
        _computeVersion++;
        _pinNode = 0;
        _map.PlacingEnabled = layer == ObservatoryLayer.Planning;
        _map.QuietLinks = layer is ObservatoryLayer.Coverage or ObservatoryLayer.Planning;     // a surface must stay readable
        _map.ShowSpof = layer == ObservatoryLayer.Critical;
        _map.ShowCriticalRings = layer != ObservatoryLayer.Coverage;                           // there the surface is the subject
        _map.SetCoverage(null);
        if (layer != ObservatoryLayer.Planning) _map.SetPlan(null);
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
        _selectionPanel.Children.Add(Card(Text(Loc(key), 12, _fgSub)));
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
                _selectionPanel.Children.Add(Card(Text(Loc("StrObsCoverageHint"), 12, _fgSub)));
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
                : Loc("StrObsCoverageAssumeDefault"), 11.5, _fgSub));
            if (n.Antenna is { IsDirectional: true } beam)
                sp.Children.Add(Text(Fmt("StrObsCoverageDirectional", Compass(beam.Orientation!.Value), beam.BeamAngle!.Value, AntennaPattern.FrontToBackDb), 11.5, _fgSub));
            var cal = calibration[0];
            if (cal.Links < LinkPredictor.MinCalibrationLinks) sp.Children.Add(Text(Loc("StrObsCoverageUncalibrated"), 11.5, _fgSub));
            else if (cal.HeightRaised)
            {
                sp.Children.Add(Text(Fmt("StrObsCoverageCalHeight", cal.Links, cal.HeightM), 11.5, _fgSub));
                if (cal.OffsetDb >= 1) sp.Children.Add(Text(Fmt("StrObsCoverageCalExtra", cal.OffsetDb), 11.5, _fgSub));
            }
            else sp.Children.Add(Text(cal.OffsetDb >= 1 ? Fmt("StrObsCoverageCalibrated", cal.Links, cal.OffsetDb) : Fmt("StrObsCoverageCalNone", cal.Links), 11.5, _fgSub));
            sp.Children.Add(Text(Fmt("StrObsCoverageMeasured", n.Partners.Count), 11.5, _fgSub));
        }
        sp.Children.Add(Text(Fmt("StrObsCoverageRadius", raster.RadiusKm), 11.5, _fgSub));
        sp.Children.Add(Text(ModelNote(raster.WithTerrain), 11, _fgMuted));
        _selectionPanel.Children.Insert(Math.Min(1, _selectionPanel.Children.Count), Card(sp));
    }

    // ── planning a node ──

    /// <summary>Sets the planned node (a click on the map in the planning layer) and evaluates it.</summary>
    public Task PlaceNodeAsync(double lat, double lon)
    {
        _showUnlocated = false;
        _plan = new PlannedNode(lat, lon, _planHeight, _planGain, _planRole, _planDirectional ? _planBeam : null, _planDirectional ? _planOrientation : null);
        UpdateBanner();
        return EvaluatePlanAsync();
    }

    private void ShowPlanPanel()
    {
        _selectionPanel.Children.Clear();
        if (_plan == null)
        {
            _selectionPanel.Children.Add(Card(Text(Loc("StrObsPlanHint"), 12, _fgSub)));
            return;
        }
        _planControls ??= BuildPlanControls();
        _planResultsCard ??= Card(_planResults);
        _selectionPanel.Children.Add(_planControls);
        _selectionPanel.Children.Add(_planResultsCard);
    }

    private Border BuildPlanControls()
    {
        var sp = new StackPanel();
        sp.Children.Add(Text(Loc("StrObsPlanTitle"), 13, bold: true));
        var heightLabel = Text(Fmt("StrObsPlanHeight", _planHeight), 11.5, _fgSub);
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
        row.Children.Add(Text(Loc("StrObsPlanGain"), 11.5, _fgSub, wrap: false));
        var gain = new ComboBox { Margin = new Thickness(6, 0, 12, 0), MinWidth = 80 };
        foreach (double g in new[] { 2.0, 5.0, 8.0, 10.0, 13.0 }) gain.Items.Add(new ComboBoxItem { Content = $"{g:0} dBi", Tag = g, IsSelected = g == _planGain });
        gain.SelectionChanged += (_, _) => { if (gain.SelectedItem is ComboBoxItem { Tag: double g }) { _planGain = g; Replan(); } };
        row.Children.Add(gain);
        row.Children.Add(Text(Loc("StrObsPlanRole"), 11.5, _fgSub, wrap: false));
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
        var beamLabel = Text(Loc("StrObsPlanBeam"), 11.5, _fgSub, wrap: false);
        beamLabel.VerticalAlignment = VerticalAlignment.Center;
        beamRow.Children.Add(beamLabel);
        var beam = new ComboBox { Margin = new Thickness(6, 0, 0, 0), MinWidth = 80 };
        foreach (double b in new[] { 30.0, 45.0, 60.0, 90.0, 120.0 }) beam.Items.Add(new ComboBoxItem { Content = $"{b:0}°", Tag = b, IsSelected = b == _planBeam });
        beam.SelectionChanged += (_, _) => { if (beam.SelectedItem is ComboBoxItem { Tag: double b }) { _planBeam = b; Replan(); } };
        beamRow.Children.Add(beam);
        aim.Children.Add(beamRow);
        var headingLabel = Text(Fmt("StrObsPlanHeading", _planOrientation, Compass(_planOrientation)), 11.5, _fgSub);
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

        var remove = new Button { Content = Loc("StrObsPlanRemove"), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 2, 10, 2), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Left };
        remove.Click += (_, _) =>
        {
            _plan = null; _computeVersion++;
            _map.SetPlan(null); _map.SetCoverage(null);
            ShowPlanPanel();
        };
        sp.Children.Add(remove);
        return Card(sp);
    }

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
        if (_layer == ObservatoryLayer.Planning && (_selectionPanel.Children.Count == 0 || !ReferenceEquals(_selectionPanel.Children[0], _planControls))) ShowPlanPanel();
        var elev = await TerrainAsync();
        var (result, raster) = await Task.Run(() => (
            MeshPlanner.Evaluate(ctx.OwnNodeId, nodes, links, plan, elev, ctx.HopLimit, DateTime.UtcNow),
            CoverageCalculator.Compute(elev, new[] { new CoverageSite(plan.Lat, plan.Lon, plan.HeightM, plan.GainDbi, 0, plan.BeamAngle, plan.Orientation) })));
        if (version != _computeVersion || _layer != ObservatoryLayer.Planning) return;
        _map.SetPlan(plan, result.Links);
        _map.SetCoverage(raster);

        _planResults.Children.Clear();
        int plausible = result.Links.Count(l => l.Likelihood == LinkLikelihood.Plausible), possible = result.Links.Count(l => l.Likelihood == LinkLikelihood.Possible);
        _planResults.Children.Add(Text(Fmt("StrObsPlanLinks", plausible, possible), 12, bold: true));
        _planResults.Children.Add(Text(result.NewlyReachable.Count > 0 ? Fmt("StrObsPlanReach", result.NewlyReachable.Count) : Loc("StrObsPlanReachNone"), 11.5,
            result.NewlyReachable.Count > 0 ? Accent : _fgSub));
        if (result.NoLongerCritical.Count > 0)
            _planResults.Children.Add(Text(Fmt("StrObsPlanCritical", string.Join(", ", result.NoLongerCritical.Take(6).Select(id => result.Before.Nodes[id].Name))), 11.5, Accent));
        _planResults.Children.Add(Text(Fmt("StrObsCoverageAreas", raster.PlausibleCells * raster.CellKm2, raster.PossibleCells * raster.CellKm2), 11.5, _fgSub));
        if (AntennaPattern.IsDirectional(plan.BeamAngle, plan.Orientation))
            _planResults.Children.Add(Text(Fmt("StrObsCoverageDirectional", Compass(plan.Orientation!.Value), plan.BeamAngle!.Value, AntennaPattern.FrontToBackDb), 11.5, _fgSub));
        if (!MeshGraph.RoleRelays(plan.Role)) _planResults.Children.Add(Text(Loc("StrObsPlanMuteNote"), 11.5, _fgSub));
        int coarse = result.Links.Count(l => l.Likelihood != LinkLikelihood.Unlikely && l.PositionCoarse);
        if (coarse > 0) _planResults.Children.Add(Text(Fmt("StrObsPlanCoarse", coarse), 11.5, _fgSub));
        foreach (var l in result.Links.Where(l => l.Likelihood != LinkLikelihood.Unlikely).Take(10))
        {
            var line = Text($"{result.Before.Nodes[l.NodeId].Name} · {l.DistanceKm:0.0} km · {Loc(l.Likelihood == LinkLikelihood.Plausible ? "StrObsLikelyPlausible" : "StrObsLikelyPossible")}"
                + (l.PositionCoarse ? " · " + Loc("StrObsCoarse") : string.Empty), 11.5, l.Likelihood == LinkLikelihood.Plausible ? _fgMain : _fgSub);
            line.Margin = new Thickness(0, 3, 0, 0);
            _planResults.Children.Add(line);
        }
        var note = Text(Loc("StrObsPlanOnlyPlausible") + " " + ModelNote(result.WithTerrain), 11, _fgMuted);
        note.Margin = new Thickness(0, 6, 0, 0);
        _planResults.Children.Add(note);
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
            _selectionPanel.Children.Add(Card(Text(Loc("StrObsSelectHint"), 12, _fgSub)));
            return;
        }

        var head = new StackPanel();
        head.Children.Add(Text(n.Name, 13, bold: true));
        var facts = new List<string> { $"!{n.Id:x8}" };
        if (!string.IsNullOrEmpty(n.Role)) facts.Add(MeshGraph.RoleLabel(n.Role));
        facts.Add(HeardText(n));
        head.Children.Add(Text(string.Join(" · ", facts), 11.5, _fgSub));
        string pos = !n.HasPosition ? Loc("StrObsNodePosUnknown")
                   : n.PositionUncertaintyM is double m ? (m <= 0 ? Loc("StrObsNodePosExact") : Fmt("StrObsNodePos", m))
                   : Loc("StrObsNodePosNoPrecision");
        head.Children.Add(Text(n.PositionPinned ? Loc("StrObsNodePosPinned") : pos + (n.PositionFromMap ? Loc("StrObsNodePosMap") : string.Empty), 11.5, _fgSub));
        bool canAsk = !n.HasPosition && _requestPosition != null && !n.IsOwn && !n.KnownOnlyFromMap;
        bool asking = false;
        if (!n.HasPosition)
        {
            head.Children.Add(Text(Loc(_onlineOn ? "StrObsNodePosHintNone" : "StrObsNodePosHintOnline"), 11.5, _fgSub));
            if (_positionAsked.TryGetValue(n.Id, out var askedAt))
            {
                asking = DateTime.UtcNow - askedAt < PositionAnswerTime;
                head.Children.Add(Text(Fmt(asking ? "StrObsPosAsked" : "StrObsPosNoAnswer", askedAt.ToLocalTime()), 11.5, _fgMain));
            }
            if (_positionNotSent == n.Id) head.Children.Add(Text(Loc("StrObsPosNotSent"), 11.5, Yellow));
        }
        if (!n.Relays) head.Children.Add(Text(Loc("StrObsNodeNoRelay"), 11.5, _fgSub));
        if (_loads.FirstOrDefault(l => l.Id == n.Id) is { PairsLost: > 0 } carried)
            head.Children.Add(Text(Fmt("StrObsNodeLoad", carried.Share * 100, HopLimit), 11.5, carried.LoadBearing ? Violet : _fgSub));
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
                + (parts.Count > 0 ? (n.IsGateway ? " · " : string.Empty) + Fmt("StrObsNodeAntenna", string.Join(", ", parts)) : string.Empty), 11.5, _fgSub));
        }
        if (!n.IsOwn && _graph.OwnNodeId != 0)
            head.Children.Add(Text(_summary.LinksFromOwn.TryGetValue(n.Id, out int links)
                ? (links <= 1 ? Loc("StrObsNodeDirect") : links == 2 ? Loc("StrObsNodeHopsOne") : Fmt("StrObsNodeHops", links - 1))
                : Loc("StrObsNodeNoPath"), 11.5, _fgSub));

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
        head.Children.Add(buttons);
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
            row.Children.Add(Text($"{dir} · {snr} · {Sources(e.Evidence)} · {Age(e.LastSeenUtc)}", 11, _fgSub));
            row.MouseLeftButtonUp += (_, _) => SelectNode(other, fromMap: false);
            linksPanel.Children.Add(row);
        }
        _selectionPanel.Children.Add(Card(linksPanel));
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
        sp.Children.Add(Text(Loc("StrObsMultiHint"), 11, _fgMuted));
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
                : result.Lost.Count == 1 ? Fmt("StrObsSimResultOne", n.Name) : Fmt("StrObsSimResult", n.Name, result.Lost.Count), 12, Red, bold: true));
            int observed = result.Lost.Count(x => _graph!.Nodes[x].ReportsNeighbourhood);
            sp.Children.Add(Text(observed * 2 >= result.Lost.Count ? Fmt("StrObsSimConfirmed", observed, result.Lost.Count) : Loc("StrObsSimOpen"), 11.5, _fgSub));
            sp.Children.Add(Text(string.Join(", ", result.Lost.Take(14).Select(x => _graph!.Nodes[x].ShortName)) + (result.Lost.Count > 14 ? " …" : string.Empty), 11.5, _fgSub));
        }
        // still on a path, but a longer one than the hop limit allows: what the failure of a hilltop router does
        if (result.OutOfReach.Count > 0)
            sp.Children.Add(Text(result.OutOfReach.Count == 1 ? Fmt("StrObsSimBeyondOne", HopLimit) : Fmt("StrObsSimBeyond", result.OutOfReach.Count, HopLimit), 11.5, Yellow));
        if (failed.Count == 1 && _loads.FirstOrDefault(l => l.Id == n.Id) is { PairsLost: > 0 } load)
            sp.Children.Add(Text(Fmt("StrObsSimLoad", load.Share * 100, HopLimit), 11.5, _fgSub));
        // our own node among the failed ones: the rest of the mesh is then looked at from another node
        if (_graph!.OwnNodeId != 0 && failed.Contains(_graph.OwnNodeId) && result.Root != 0 && _graph.Nodes.TryGetValue(result.Root, out var seenFrom))
            sp.Children.Add(Text(Fmt("StrObsSimFromOther", seenFrom.Name), 11.5, _fgSub));
        sp.Children.Add(Text(Loc("StrObsSimNote"), 11, _fgMuted));
        return sp;
    }
}
