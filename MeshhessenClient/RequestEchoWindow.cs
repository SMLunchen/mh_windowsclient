using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.Wpf;
using FontWeights = System.Windows.FontWeights;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Path = System.Windows.Shapes.Path;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace MeshhessenClient;

/// <summary>Funk-Echo window "Wer funkt mich an?": journal of directed requests other
/// stations sent to our node, plus a 7-day curiosity statistic. V1 — the interactive
/// radar view is planned as a third tab later.</summary>
public partial class RequestEchoWindow : Window
{
    private static string Loc(string key) =>
        Application.Current?.Resources[key] as string ?? key;

    private readonly TelemetryDatabaseService _db;
    private readonly Func<uint, string> _shortLabel;
    private readonly Func<uint, string> _fullName;
    private readonly Func<bool> _casualTone;
    private readonly Action<uint>? _openNodeInfo;
    private readonly Action<uint>? _showOnMap;
    private readonly Action<uint>? _openDm;
    private readonly Func<ModemPreset?>? _modemPreset;
    private readonly Action<uint, List<uint>>? _showRouteOnMap;

    // Radar state — retro sonar scope: black field, phosphor-green rings/markers, a
    // rotating sweep, and movie-style ping animations on a separate overlay canvas
    // (the overlay survives RenderRadar rebuilds, so running pings aren't cut off).
    private readonly Canvas _radarCanvas = new() { ClipToBounds = true };
    private readonly Canvas _pingOverlay = new() { ClipToBounds = true, Background = Brushes.Transparent, IsHitTestVisible = false };
    private readonly Border _drillPanel = new() { Visibility = Visibility.Collapsed };
    private List<TelemetryDatabaseService.RequestEchoRow> _radarRows = new();
    private uint _radarSelected;
    private readonly Dictionary<uint, (double X, double Y)> _radarPositions = new();
    private (double X, double Y, double MaxR) _radarScope;

    // The phosphor palette of radar and situation scope is the group DataColors.Scope…: the tube stays
    // green in every colour scheme. Everything around it takes its colours from the vocabulary (Theme).

    // Filters (shared range for journal + stats; type/search apply to the journal)
    private int _rangeDays = 7;
    private string? _typeFilter;
    private string _searchText = string.Empty;

    private readonly StackPanel _journalPanel = new();
    private readonly StackPanel _statsPanel   = new() { Margin = new Thickness(16) };
    private FrameworkElement? _filterBar;   // journal/radar/stats filters — meaningless on the situation map, hidden there
    private readonly DispatcherTimer _refreshDebounce = new() { Interval = TimeSpan.FromMilliseconds(600) };

    private static readonly Dictionary<string, (string icon, Color color)> TypeStyle = new()
    {
        ["NodeInfo"]   = ("👋", DataColors.EchoNodeInfo),
        ["Position"]   = ("📍", DataColors.EchoPosition),
        ["Telemetry"]  = ("🔋", DataColors.EchoTelemetry),
        ["Traceroute"] = ("🛰️", DataColors.EchoTraceroute),
        ["Admin"]      = ("🛠️", DataColors.EchoAdmin),
    };

    /// <summary>The text block with its colour bound to a key of the colour vocabulary (<see cref="Theme"/>):
    /// it follows the colour scheme by itself. Returns the block, for use inside an initialiser.</summary>
    private static TextBlock Ink(TextBlock block, string key)
    {
        block.SetResourceReference(TextBlock.ForegroundProperty, key);
        return block;
    }

    /// <summary>The border as a card of the colour scheme: surface with a hairline.</summary>
    private static Border Card(Border border)
    {
        border.SetResourceReference(Border.BackgroundProperty, Theme.Surface);
        border.SetResourceReference(Border.BorderBrushProperty, Theme.Border);
        return border;
    }

    public RequestEchoWindow(TelemetryDatabaseService db, Func<uint, string> shortLabel,
        Func<uint, string> fullName, Func<bool> casualTone,
        Action<uint>? openNodeInfo = null, Action<uint>? showOnMap = null, Action<uint>? openDm = null,
        Func<ModemPreset?>? modemPreset = null, Action<uint, List<uint>>? showRouteOnMap = null,
        Func<(double lat, double lon)?>? myPosition = null, Func<uint, (double lat, double lon)?>? nodePosition = null,
        Func<BruTile.ITileSource?>? tileSource = null,
        Func<IReadOnlyList<(uint Id, string Role, double Lat, double Lon)>>? routerNodes = null)
    {
        _db = db;
        _shortLabel = shortLabel;
        _fullName = fullName;
        _casualTone = casualTone;
        _openNodeInfo = openNodeInfo;
        _showOnMap = showOnMap;
        _openDm = openDm;
        _modemPreset = modemPreset;
        _showRouteOnMap = showRouteOnMap;
        InitScope(myPosition, nodePosition, tileSource, routerNodes);   // "Lagebild" tab (RequestEchoWindow.Scope.cs)

        Title  = Loc("StrFunkEchoTitle");
        Width  = 560;
        Height = 620;
        MinWidth  = 420;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, Theme.Bg);
        SetResourceReference(ForegroundProperty, Theme.Text);
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, true);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _filterBar = BuildFilterBar();
        root.Children.Add(_filterBar);

        var tabs = new TabControl { Margin = new Thickness(8, 0, 8, 8) };
        tabs.Items.Add(new TabItem
        {
            Header  = Loc("StrFunkEchoTabJournal"),
            Content = new ScrollViewer
            {
                Content = _journalPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8, 4, 8, 8),
            },
        });
        tabs.Items.Add(new TabItem
        {
            Header  = Loc("StrFunkEchoTabRadar"),
            Content = BuildRadarTab(),
        });
        tabs.Items.Add(new TabItem
        {
            Header  = Loc("StrFunkEchoTabScope"),
            Content = BuildScopeTab(),
        });
        tabs.Items.Add(new TabItem
        {
            Header  = Loc("StrFunkEchoTabStats"),
            Content = new ScrollViewer
            {
                Content = _statsPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
        });
        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);
        Content = root;

        // The filter bar (range / type / search) belongs to journal, radar and stats — on the situation map
        // it only confuses. SelectionChanged bubbles up from the ComboBoxes inside too, hence the source check.
        tabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, tabs) || _filterBar == null) return;
            _filterBar.Visibility = tabs.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
        };

        _refreshDebounce.Tick += (_, _) => { _refreshDebounce.Stop(); Refresh(); };

        // Win32 quirk (same as TelemetryWindow): activate the owner before the active
        // owned window is destroyed, or the main window can minimize to the taskbar.
        Closing += (_, _) => { try { Owner?.Activate(); } catch { } };

        // The chart of the drill-down is drawn by OxyPlot with values read from the colour scheme: build it
        // again when the scheme changes. Everything else follows by itself.
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) => Theme.Changed -= OnThemeChanged;

        Refresh();
    }

    private void OnThemeChanged()
    {
        if (_radarSelected != 0 && _drillPanel.Visibility == Visibility.Visible) SelectRadarStation(_radarSelected);
    }

    /// <summary>Filter bar: time range (journal + stats), type and node search (journal).</summary>
    private FrameworkElement BuildFilterBar()
    {
        var bar = new WrapPanel { Margin = new Thickness(12, 10, 12, 6), Orientation = Orientation.Horizontal };

        var rangeCombo = new ComboBox { MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), FontSize = 11 };
        foreach (var (days, label) in new[]
        {
            (1, Loc("StrFunkEchoRange24h")), (7, Loc("StrFunkEchoRange7d")), (30, Loc("StrFunkEchoRange30d")),
        })
            rangeCombo.Items.Add(new ComboBoxItem { Tag = days, Content = label });
        rangeCombo.SelectedIndex = 1;
        rangeCombo.SelectionChanged += (_, _) =>
        {
            if ((rangeCombo.SelectedItem as ComboBoxItem)?.Tag is int d) { _rangeDays = d; Refresh(); }
        };
        bar.Children.Add(rangeCombo);

        var typeCombo = new ComboBox { MinWidth = 130, Margin = new Thickness(0, 0, 8, 0), FontSize = 11 };
        typeCombo.Items.Add(new ComboBoxItem { Tag = null, Content = Loc("StrFunkEchoFilterAll") });
        foreach (var t in new[] { "NodeInfo", "Position", "Telemetry", "Traceroute", "Admin" })
        {
            var (icon, _) = TypeStyle[t];
            typeCombo.Items.Add(new ComboBoxItem { Tag = t, Content = $"{icon} {Loc("StrFunkEchoType" + t)}" });
        }
        typeCombo.SelectedIndex = 0;
        typeCombo.SelectionChanged += (_, _) =>
        {
            _typeFilter = (typeCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            Refresh();
        };
        bar.Children.Add(typeCombo);

        var searchBox = new TextBox
        {
            MinWidth = 140, FontSize = 11, Padding = new Thickness(6, 3, 6, 3),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc("StrFunkEchoFilterSearchTip"),
        };
        searchBox.TextChanged += (_, _) => { _searchText = searchBox.Text.Trim(); Refresh(); };
        bar.Children.Add(searchBox);

        return bar;
    }

    private bool MatchesFilters(TelemetryDatabaseService.RequestEchoRow row)
    {
        if (_typeFilter != null && row.Type != _typeFilter) return false;
        if (_searchText.Length == 0) return true;
        string hex = $"!{row.NodeId:x8}";
        return _shortLabel(row.NodeId).Contains(_searchText, StringComparison.OrdinalIgnoreCase)
            || _fullName(row.NodeId).Contains(_searchText, StringComparison.OrdinalIgnoreCase)
            || hex.Contains(_searchText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Called from the main window when a new request arrives while open.
    /// Refresh is debounced so a burst doesn't rebuild the list 30 times — but the sonar
    /// ping fires immediately for that movie moment.</summary>
    public void NotifyNewEvent(uint fromId = 0)
    {
        if (!IsVisible) return;
        if (fromId != 0) PingStation(fromId);
        _refreshDebounce.Stop();
        _refreshDebounce.Start();
    }

    public void Refresh()
    {
        try
        {
            var rows = _db.GetRequestEchoJournal(DateTime.UtcNow.AddDays(-_rangeDays))
                          .Where(MatchesFilters).ToList();
            BuildJournal(rows);
            _radarRows = rows;
            RenderRadar();
            BuildStats(_db.GetRequestEchoStats(_rangeDays), rows);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[FunkEcho] window refresh failed: {ex.Message}");
        }
    }

    // ── Journal ───────────────────────────────────────────────────────────────

    private void BuildJournal(List<TelemetryDatabaseService.RequestEchoRow> rows)
    {
        _journalPanel.Children.Clear();

        if (rows.Count == 0)
        {
            _journalPanel.Children.Add(Ink(new TextBlock
            {
                Text = Loc("StrFunkEchoEmpty"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 24, 8, 0),
                FontSize = 12,
            }, Theme.TextFaint));
            return;
        }

        DateTime today = DateTime.Now.Date;
        DateTime? currentGroup = null;
        foreach (var row in rows)
        {
            var localDay = row.LastUtc.ToLocalTime().Date;
            if (currentGroup != localDay)
            {
                currentGroup = localDay;
                string header = localDay == today ? Loc("StrFunkEchoToday")
                              : localDay == today.AddDays(-1) ? Loc("StrFunkEchoYesterday")
                              : localDay.ToString("dd.MM.yyyy");
                _journalPanel.Children.Add(Ink(new TextBlock
                {
                    Text = header,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, 10, 0, 4),
                }, Theme.TextMuted));
            }
            _journalPanel.Children.Add(BuildJournalRow(row));
        }
    }

    private FrameworkElement BuildJournalRow(TelemetryDatabaseService.RequestEchoRow row)
    {
        var (icon, color) = TypeStyle.TryGetValue(row.Type, out var s)
            ? s : ("❔", DataColors.EchoOther);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconBorder = new Border
        {
            Background = DataColors.Paint(color, 36),
            CornerRadius = new CornerRadius(14),
            Width = 28, Height = 28,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = icon, FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(iconBorder, 0);
        grid.Children.Add(iconBorder);

        string who = _shortLabel(row.NodeId);
        bool casual = _casualTone();
        string tonePrefix = casual ? "StrFunkEchoCasual" : "StrFunkEchoFactual";
        string msg = row.Type == "Telemetry" && row.Detail != null
            ? string.Format(Loc(tonePrefix + "TelemetryDetail"), who, Loc("StrFunkEchoTelem" + row.Detail))
            : string.Format(Loc(tonePrefix + row.Type), who);

        string src = row.ViaMqtt ? Loc("StrFunkEchoSrcMqtt")
                   : row.Hops == 0 ? Loc("StrFunkEchoSrcDirect")
                   : row.Hops is int h ? string.Format(Loc("StrFunkEchoSrcHops"), h)
                   : "–";
        string typeLabel = row.Type == "Telemetry" && row.Detail != null
            ? $"{Loc("StrFunkEchoType" + row.Type)} · {Loc("StrFunkEchoTelem" + row.Detail)}"
            : Loc("StrFunkEchoType" + row.Type);
        var subParts = new List<string>
        {
            row.LastUtc.ToLocalTime().ToString("HH:mm"),
            typeLabel,
            src,
        };
        if (!string.IsNullOrEmpty(row.Route))
        {
            var hopsVia = row.Route.Split(',')
                .Select(idStr => uint.TryParse(idStr.TrimStart('!'),
                    System.Globalization.NumberStyles.HexNumber, null, out var id) ? _shortLabel(id) : idStr);
            subParts.Add(string.Format(Loc("StrFunkEchoVia"), string.Join(" → ", hopsVia)));
        }
        if (ExpectationText(row.Expected) is { } expText)
            subParts.Add(expText);

        var textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var msgLine = Ink(new TextBlock
        {
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
        }, Theme.Text);
        msgLine.Inlines.Add(new System.Windows.Documents.Run(_fullName(row.NodeId) + "  ")
        {
            FontWeight = FontWeights.SemiBold,
        });
        var said = new System.Windows.Documents.Run(msg);
        said.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, Theme.TextMuted);
        msgLine.Inlines.Add(said);
        textPanel.Children.Add(msgLine);
        textPanel.Children.Add(Ink(new TextBlock
        {
            Text = string.Join("  ·  ", subParts),
            FontSize = 10.5,
            Margin = new Thickness(0, 1, 0, 0),
        }, Theme.TextFaint));
        Grid.SetColumn(textPanel, 1);
        grid.Children.Add(textPanel);

        if (row.Count > 1)
        {
            var countBadge = new Border
            {
                Background = DataColors.Paint(color, 40),
                BorderBrush = DataColors.Paint(color, 90),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 1, 7, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = $"×{row.Count}",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = DataColors.Paint(color),
                },
            };
            Grid.SetColumn(countBadge, 2);
            grid.Children.Add(countBadge);
        }

        var rowBorder = Card(new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 2, 0, 2),
            Child = grid,
        });

        // Context menu: jump to the requesting node's existing functions (+ inbound
        // route on the map for traceroute requests)
        rowBorder.ContextMenu = BuildNodeContextMenu(row.NodeId, row.Route);

        return rowBorder;
    }

    /// <summary>Human text for the stored reply-expectation code (null = none stored).</summary>
    private static string? ExpectationText(string? code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        if (code.StartsWith("prec:") && int.TryParse(code[5..], out int bits))
        {
            double km = Services.TriangulationService.PrecisionBitsToKm(bits);
            string dist = km >= 1 ? $"±{km:F1} km" : $"±{km * 1000:F0} m";
            return string.Format(Loc("StrFunkEchoExpPrec"), dist);
        }
        return code switch
        {
            "yes"    => Loc("StrFunkEchoExpYes"),
            "no-pos" => Loc("StrFunkEchoExpNoPos"),
            "sensor" => Loc("StrFunkEchoExpSensor"),
            "auth"   => Loc("StrFunkEchoExpAuth"),
            _        => null,
        };
    }

    // ── Curiosity radar ──────────────────────────────────────────────────────

    private FrameworkElement BuildRadarTab()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _radarCanvas.Background = DataColors.Paint(DataColors.ScopeGround);
        _radarCanvas.SizeChanged += (_, _) => RenderRadar();
        grid.Children.Add(_radarCanvas);
        grid.Children.Add(_pingOverlay);   // same cell, on top

        Card(_drillPanel);
        _drillPanel.BorderThickness = new Thickness(0, 1, 0, 0);
        _drillPanel.Padding = new Thickness(10, 6, 10, 6);
        Grid.SetRow(_drillPanel, 1);
        grid.Children.Add(_drillPanel);

        return grid;
    }

    /// <summary>Retro sonar scope: us centered, requesters around us. More requests =
    /// closer + bigger + brighter phosphor green; the angle derives from the node id, so
    /// stations keep their place across refreshes. A sweep rotates like in the movies.</summary>
    private void RenderRadar()
    {
        _radarCanvas.Children.Clear();
        double w = _radarCanvas.ActualWidth, h = _radarCanvas.ActualHeight;
        if (w < 80 || h < 80) return;
        double cx = w / 2, cy = h / 2;
        double maxR = Math.Min(w, h) / 2 - 34;
        _radarScope = (cx, cy, maxR);
        _radarPositions.Clear();

        // Scope disc: subtle green-black radial gradient
        var scope = new Ellipse
        {
            Width = maxR * 2 + 24, Height = maxR * 2 + 24,
            Fill = new RadialGradientBrush(DataColors.ScopeDiscCentre, DataColors.ScopeDiscRim),
            Stroke = DataColors.Paint(DataColors.ScopeDim),
            StrokeThickness = 1.5,
        };
        Canvas.SetLeft(scope, cx - maxR - 12);
        Canvas.SetTop(scope, cy - maxR - 12);
        _radarCanvas.Children.Add(scope);

        // Range rings + crosshair
        foreach (double rr in new[] { 0.33, 0.66, 1.0 })
        {
            var ring = new Ellipse
            {
                Width = maxR * 2 * rr, Height = maxR * 2 * rr,
                Stroke = DataColors.Paint(DataColors.ScopeGrid, 150),
                StrokeThickness = 1,
            };
            Canvas.SetLeft(ring, cx - maxR * rr);
            Canvas.SetTop(ring, cy - maxR * rr);
            _radarCanvas.Children.Add(ring);
        }
        var gridBrush = DataColors.Paint(DataColors.ScopeGrid, 90);
        _radarCanvas.Children.Add(new Line { X1 = cx - maxR, Y1 = cy, X2 = cx + maxR, Y2 = cy, Stroke = gridBrush, StrokeThickness = 1 });
        _radarCanvas.Children.Add(new Line { X1 = cx, Y1 = cy - maxR, X2 = cx, Y2 = cy + maxR, Stroke = gridBrush, StrokeThickness = 1 });

        // Rotating sweep (gradient wedge, 5 s per revolution)
        var wedge = new PathGeometry();
        const double wedgeDeg = 42;
        double rad = wedgeDeg * Math.PI / 180;
        var fig = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true };
        fig.Segments.Add(new LineSegment(new Point(maxR, 0), false));
        fig.Segments.Add(new ArcSegment(new Point(maxR * Math.Cos(rad), -maxR * Math.Sin(rad)),
            new Size(maxR, maxR), 0, false, SweepDirection.Counterclockwise, false));
        wedge.Figures.Add(fig);
        var sweepRotate = new RotateTransform(0);
        var sweep = new Path
        {
            Data = wedge,
            Fill = new LinearGradientBrush(
                ColorSchemes.WithAlpha(DataColors.ScopeTrace, 110),
                ColorSchemes.WithAlpha(DataColors.ScopeTrace, 0),
                new Point(1, 0.95), new Point(0.6, 0.2)),
            RenderTransform = sweepRotate,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(sweep, cx);
        Canvas.SetTop(sweep, cy);
        _radarCanvas.Children.Add(sweep);
        sweepRotate.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(5))
        {
            RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
        });

        var stations = _radarRows
            .GroupBy(r => r.NodeId)
            .Select(g => new
            {
                NodeId = g.Key,
                Total = g.Sum(r => r.Count),
                PerType = g.GroupBy(r => r.Type).ToDictionary(t => t.Key, t => t.Sum(r => r.Count)),
            })
            .OrderByDescending(s => s.Total)
            .Take(24)
            .ToList();

        if (stations.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = Loc("StrFunkEchoEmpty"),
                Foreground = DataColors.Paint(DataColors.ScopeTrace),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = Math.Max(120, w - 40),
            };
            _radarCanvas.Children.Add(empty);
            Canvas.SetLeft(empty, 20);
            Canvas.SetTop(empty, 20);
        }

        double maxLog = stations.Count > 0 ? Math.Log(stations[0].Total + 1) : 1;
        foreach (var s in stations)
        {
            double frac = Math.Log(s.Total + 1) / Math.Max(maxLog, 1e-9);     // 0..1, 1 = busiest
            var (x, y) = RadarPosition(s.NodeId, frac);
            _radarPositions[s.NodeId] = (x, y);

            // Brightness follows activity: dim phosphor → bright phosphor
            Color dotColor = DataColors.Between(DataColors.ScopeDim, DataColors.ScopeGlow, 0.35 + 0.65 * frac);

            var line = new Line
            {
                X1 = cx, Y1 = cy, X2 = x, Y2 = y,
                Stroke = DataColors.Paint(DataColors.ScopeDim, 110),
                StrokeThickness = 1 + 1.5 * frac,
                StrokeDashArray = new DoubleCollection { 2, 3 },
            };
            _radarCanvas.Children.Add(line);

            double dotR = 5 + 6 * frac;
            var dot = new Ellipse
            {
                Width = dotR * 2, Height = dotR * 2,
                Fill = new SolidColorBrush(dotColor),
                Stroke = DataColors.Paint(s.NodeId == _radarSelected ? DataColors.ScopeSelected : dotColor),
                StrokeThickness = s.NodeId == _radarSelected ? 2 : 0,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = RadarTooltip(s.NodeId, s.Total, s.PerType),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = dotColor, BlurRadius = 10 + 8 * frac, ShadowDepth = 0, Opacity = 0.9,
                },
            };
            Canvas.SetLeft(dot, x - dotR);
            Canvas.SetTop(dot, y - dotR);
            uint nodeId = s.NodeId;
            dot.MouseLeftButtonDown += (_, e) => { SelectRadarStation(nodeId); e.Handled = true; };
            dot.ContextMenu = BuildNodeContextMenu(nodeId, route: null);
            _radarCanvas.Children.Add(dot);

            var label = new TextBlock
            {
                Text = _shortLabel(s.NodeId),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                Foreground = DataColors.Paint(DataColors.ScopeTrace, 220),
                IsHitTestVisible = false,
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, x - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, y + dotR + 2);
            _radarCanvas.Children.Add(label);
        }

        // Our node in the center: bright mast with glow
        var mast = new Path
        {
            Stroke = DataColors.Paint(DataColors.ScopeGlow),
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = Geometry.Parse("M0,-7 L-4.8,7 H4.8 Z M-3,2.8 H3 M-2,-1.4 H2 M0,-7 V-10"),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = DataColors.ScopeGlow, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.9,
            },
        };
        Canvas.SetLeft(mast, cx);
        Canvas.SetTop(mast, cy);
        _radarCanvas.Children.Add(mast);
        var meLabel = new TextBlock
        {
            Text = Loc("StrMe"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = DataColors.Paint(DataColors.ScopeTrace),
            IsHitTestVisible = false,
        };
        meLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(meLabel, cx - meLabel.DesiredSize.Width / 2);
        Canvas.SetTop(meLabel, cy + 14);
        _radarCanvas.Children.Add(meLabel);
    }

    /// <summary>Stable scope position for a node: angle from the node id, radius from
    /// activity (busiest closest). Also used as ping fallback for brand-new stations.</summary>
    private (double X, double Y) RadarPosition(uint nodeId, double frac)
    {
        var (cx, cy, maxR) = _radarScope;
        double radius = maxR * (0.92 - 0.55 * frac);
        double angle = (nodeId * 2654435761u % 3600u) / 3600.0 * 2 * Math.PI;
        return (cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
    }

    /// <summary>Movie-style sonar ping: an expanding ring from the sender reaches our
    /// center, gets "reflected" and travels back out to the sender, which then blips.</summary>
    public void PingStation(uint nodeId)
    {
        if (_radarScope.MaxR <= 0) return;
        var (cx, cy, _) = _radarScope;
        var (x, y) = _radarPositions.TryGetValue(nodeId, out var p)
            ? p
            : RadarPosition(nodeId, 0.2);   // brand-new station: deterministic fallback spot
        // Animation shared with the situation map (RequestEchoWindow.Scope.cs)
        PlaySonarPing(_pingOverlay, x, y, cx, cy);
    }

    private string RadarTooltip(uint nodeId, int total, Dictionary<string, int> perType)
    {
        var parts = perType.OrderByDescending(kv => kv.Value)
            .Select(kv => $"{(TypeStyle.TryGetValue(kv.Key, out var s) ? s.icon : "❔")} {kv.Value}");
        return $"{_fullName(nodeId)}\n{string.Format(Loc("StrFunkEchoNewCount"), total)}\n{string.Join("  ", parts)}";
    }

    private ContextMenu? BuildNodeContextMenu(uint nodeId, string? route)
    {
        var ctx = new ContextMenu();
        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            ctx.Items.Add(item);
        }
        if (_openNodeInfo != null) Add(Loc("StrNodeInfo"), () => _openNodeInfo(nodeId));
        if (_showOnMap != null) Add(Loc("StrFunkEchoCtxMap"), () => _showOnMap(nodeId));
        if (_openDm != null) Add(Loc("StrSendDm"), () => _openDm(nodeId));
        if (_showRouteOnMap != null && !string.IsNullOrEmpty(route))
        {
            var relays = route.Split(',')
                .Select(idStr => uint.TryParse(idStr.TrimStart('!'),
                    System.Globalization.NumberStyles.HexNumber, null, out var id) ? id : 0u)
                .Where(id => id != 0).ToList();
            Add(Loc("StrFunkEchoCtxRoute"), () => _showRouteOnMap(nodeId, relays));
        }
        return ctx.Items.Count > 0 ? ctx : null;
    }

    /// <summary>Drilldown: hourly request series + type breakdown for the picked station.</summary>
    private void SelectRadarStation(uint nodeId)
    {
        _radarSelected = nodeId;
        RenderRadar();

        var rows = _radarRows.Where(r => r.NodeId == nodeId).ToList();
        int total = rows.Sum(r => r.Count);
        var panel = new StackPanel();
        panel.Children.Add(Ink(new TextBlock
        {
            Text = string.Format(Loc("StrFunkEchoDrillTitle"), _fullName(nodeId), total),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
        }, Theme.Text));
        var breakdown = rows.GroupBy(r => r.Type)
            .OrderByDescending(g => g.Sum(r => r.Count))
            .Select(g =>
            {
                var (icon, _) = TypeStyle.TryGetValue(g.Key, out var s) ? s : ("❔", DataColors.EchoOther);
                string label = g.Key == "Telemetry"
                    ? string.Join(", ", g.GroupBy(r => r.Detail ?? "")
                        .Select(d => $"{(d.Key.Length == 0 ? Loc("StrFunkEchoTelemGeneric") : Loc("StrFunkEchoTelem" + d.Key))} {d.Sum(r => r.Count)}"))
                    : g.Sum(r => r.Count).ToString();
                return $"{icon} {Loc("StrFunkEchoType" + g.Key)}: {label}";
            });
        panel.Children.Add(Ink(new TextBlock
        {
            Text = string.Join("   ·   ", breakdown),
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4),
        }, Theme.TextMuted));

        // Hourly bars from the dashboard metric query ("at 03:00 there were 24 requests")
        try
        {
            var series = _db.GetTimeSeries(new[] { nodeId }, "funk_echo", _rangeDays);
            if (series.Count > 0)
            {
                // drawn by OxyPlot: the values of the colour scheme as they are now (see OnThemeChanged)
                var model = new PlotModel { Background = OxyColors.Transparent, TextColor = Theme.Oxy(Theme.TextMuted) };
                model.Axes.Add(new DateTimeAxis
                {
                    Position = AxisPosition.Bottom,
                    StringFormat = _rangeDays == 1 ? "HH:mm" : "dd.MM HH'h'",
                    TextColor = Theme.Oxy(Theme.TextMuted),
                    IsZoomEnabled = false, IsPanEnabled = false,
                });
                model.Axes.Add(new LinearAxis
                {
                    Position = AxisPosition.Left, Minimum = 0,
                    TextColor = Theme.Oxy(Theme.TextMuted),
                    MajorGridlineStyle = LineStyle.Dot,
                    MajorGridlineColor = Theme.Oxy(Theme.TextMuted, 60 / 255.0),
                    IsZoomEnabled = false, IsPanEnabled = false,
                });
                var bars = new RectangleBarSeries
                {
                    FillColor = Theme.Oxy(ColorSchemes.WithAlpha(DataColors.EchoRequestSeries, 200)),
                    StrokeThickness = 0,
                    TrackerFormatString = "{2:dd.MM HH:mm}: {4:0} " + Loc("StrUnitRequestsPerHour"),
                };
                foreach (var p in series.OrderBy(p => p.Timestamp))
                {
                    double x0 = DateTimeAxis.ToDouble(p.Timestamp);
                    bars.Items.Add(new RectangleBarItem(x0, 0, x0 + 1.0 / 24, p.Value));
                }
                model.Series.Add(bars);
                panel.Children.Add(new PlotView { Model = model, Height = 130, Background = Brushes.Transparent });
            }
        }
        catch (Exception ex) { Services.Logger.Error($"[FunkEcho] drilldown failed: {ex.Message}"); }

        _drillPanel.Child = panel;
        _drillPanel.Visibility = Visibility.Visible;
    }

    // ── Statistics ────────────────────────────────────────────────────────────

    private void BuildStats((int TotalRequests, int Stations, Dictionary<string, int> PerType,
        Dictionary<string, int> TelemetryDetails,
        List<(uint NodeId, int Count)> TopNodes) stats,
        List<TelemetryDatabaseService.RequestEchoRow> rows)
    {
        _statsPanel.Children.Clear();

        string rangeLabel = _rangeDays switch
        {
            1  => Loc("StrFunkEchoRange24h"),
            30 => Loc("StrFunkEchoRange30d"),
            _  => Loc("StrFunkEchoRange7d"),
        };
        _statsPanel.Children.Add(Ink(new TextBlock
        {
            Text = string.Format(Loc("StrFunkEchoStatsTitleRange"), rangeLabel),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10),
        }, Theme.Text));

        int traces = stats.PerType.TryGetValue("Traceroute", out var tr) ? tr : 0;
        var tiles = new UniformGrid { Rows = 1, Columns = 4, Margin = new Thickness(0, 0, 0, 14) };
        tiles.Children.Add(StatTile(stats.TotalRequests.ToString(), Loc("StrFunkEchoStatRequests")));
        tiles.Children.Add(StatTile(stats.Stations.ToString(), Loc("StrFunkEchoStatStations")));
        tiles.Children.Add(StatTile(traces.ToString(), Loc("StrFunkEchoStatTraces")));

        // Response-airtime receipt: what our node's auto-replies roughly cost on air.
        // Counts only CERTAIN replies ("yes"/"prec:"), rated at the current modem preset.
        string airtimeText = "–";
        if (_modemPreset?.Invoke() is { } preset)
        {
            double totalMs = 0;
            foreach (var r in rows)
            {
                int hops = string.IsNullOrEmpty(r.Route) ? 0 : r.Route.Split(',').Length;
                if (LoRaAirtime.ResponseAirtimeMs(r.Type, r.Detail, hops, r.Expected, preset) is { } ms)
                    totalMs += ms * r.Count;
            }
            airtimeText = totalMs >= 1000 ? $"≈ {totalMs / 1000:F1} s" : $"≈ {totalMs:F0} ms";
        }
        var airtimeTile = StatTile(airtimeText, Loc("StrFunkEchoStatAirtime"));
        airtimeTile.ToolTip = Loc("StrFunkEchoAirtimeTip");
        tiles.Children.Add(airtimeTile);
        _statsPanel.Children.Add(tiles);

        if (stats.TotalRequests == 0)
        {
            _statsPanel.Children.Add(Ink(new TextBlock
            {
                Text = Loc("StrFunkEchoEmpty"),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
            }, Theme.TextFaint));
            return;
        }

        _statsPanel.Children.Add(Ink(new TextBlock
        {
            Text = Loc("StrFunkEchoStatWhat"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 6),
        }, Theme.TextMuted));

        int max = stats.PerType.Values.DefaultIfEmpty(1).Max();
        foreach (var (type, count) in stats.PerType.OrderByDescending(kv => kv.Value))
        {
            var (icon, color) = TypeStyle.TryGetValue(type, out var s) ? s : ("❔", DataColors.EchoOther);
            _statsPanel.Children.Add(BuildStatBarRow(
                $"{icon} {Loc("StrFunkEchoType" + type)}", count, max, color,
                indent: 0, barHeight: 10, fontSize: 11.5));

            // Telemetry sub-chart: breakdown by requested data group, indented below
            if (type == "Telemetry" && stats.TelemetryDetails.Count > 0)
            {
                int detailMax = stats.TelemetryDetails.Values.DefaultIfEmpty(1).Max();
                foreach (var (detail, dCount) in stats.TelemetryDetails.OrderByDescending(kv => kv.Value))
                {
                    string dLabel = detail.Length == 0
                        ? Loc("StrFunkEchoTelemGeneric")
                        : Loc("StrFunkEchoTelem" + detail);
                    _statsPanel.Children.Add(BuildStatBarRow(
                        "  └ " + dLabel, dCount, detailMax,
                        ColorSchemes.WithAlpha(color, 200),
                        indent: 18, barHeight: 6, fontSize: 10.5));
                }
            }
        }

        if (stats.TopNodes.Count > 0)
        {
            var (topId, topCount) = stats.TopNodes[0];
            _statsPanel.Children.Add(Ink(new TextBlock
            {
                Text = string.Format(Loc("StrFunkEchoTopNode"), _fullName(topId), topCount),
                FontSize = 11.5,
                Margin = new Thickness(0, 14, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            }, Theme.Brand));
        }
    }

    /// <summary>One labeled proportional bar row (used for the type chart and the
    /// indented telemetry sub-chart).</summary>
    private FrameworkElement BuildStatBarRow(string label, int count, int max, Color color,
        double indent, double barHeight, double fontSize)
    {
        var rowGrid = new Grid { Margin = new Thickness(indent, 2, 0, 2) };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130 + 18 - indent) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

        var labelText = Ink(new TextBlock
        {
            Text = label,
            FontSize = fontSize,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        }, indent > 0 ? Theme.TextMuted : Theme.Text);
        Grid.SetColumn(labelText, 0);
        rowGrid.Children.Add(labelText);

        var barHost = new Grid { VerticalAlignment = VerticalAlignment.Center, Height = barHeight };
        barHost.Children.Add(new Border
        {
            Background = DataColors.Paint(color, 28),
            CornerRadius = new CornerRadius(barHeight / 2),
        });
        barHost.Children.Add(new Border
        {
            Background = DataColors.Paint(color),
            CornerRadius = new CornerRadius(barHeight / 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 0, // set after layout via SizeChanged (proportional)
            Tag = (double)count / Math.Max(1, max),
        });
        barHost.SizeChanged += (_, _) =>
        {
            foreach (var child in barHost.Children.OfType<Border>())
                if (child.Tag is double frac)
                    child.Width = Math.Max(4, barHost.ActualWidth * frac);
        };
        Grid.SetColumn(barHost, 1);
        rowGrid.Children.Add(barHost);

        var countText = Ink(new TextBlock
        {
            Text = count.ToString(),
            FontSize = fontSize,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        }, Theme.TextMuted);
        Grid.SetColumn(countText, 2);
        rowGrid.Children.Add(countText);

        return rowGrid;
    }

    private FrameworkElement StatTile(string value, string label) => Card(new Border
    {
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(8),
        Margin = new Thickness(0, 0, 8, 0),
        Child = new StackPanel
        {
            Children =
            {
                Ink(new TextBlock
                {
                    Text = value, FontSize = 26, FontWeight = FontWeights.Light,
                    HorizontalAlignment = HorizontalAlignment.Center,
                }, Theme.Text),
                Ink(new TextBlock
                {
                    Text = label, FontSize = 10.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                }, Theme.TextMuted),
            },
        },
    });
}
