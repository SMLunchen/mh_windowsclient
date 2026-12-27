using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

public partial class TracerouteWindow : Window
{
    private static string Loc(string key) =>
        Application.Current?.Resources[key] as string ?? key;
    private readonly MeshtasticProtocolService _protocolService;
    private readonly NodeInfo _targetNode;
    private readonly uint _myNodeId;

    // Callback: called when "Plot on Map" is clicked, passes the current result
    public event EventHandler<TracerouteResult>? PlotOnMapRequested;
    public event EventHandler<uint>? ClearFromMapRequested; // passes DestinationNodeId

    private TracerouteResult? _lastResult;
    private bool _isRequesting = false;

    // Positions of all known nodes, supplied by MainWindow
    private Dictionary<uint, (double Lat, double Lon)> _nodePositions = new();
    private (double Lat, double Lon)? _myPosition;

    public TracerouteWindow(
        MeshtasticProtocolService protocolService,
        NodeInfo targetNode,
        uint myNodeId)
    {
        InitializeComponent();
        _protocolService = protocolService;
        _targetNode = targetNode;
        _myNodeId = myNodeId;

        TargetNameText.Text = targetNode.LongName;
        TargetIdText.Text = targetNode.Id;
        Title = $"Traceroute → {targetNode.LongName}";

        _protocolService.TracerouteReceived += OnTracerouteReceived;

        // Owned window: without this, closing it minimizes the main window (issue #53 — same pitfall as in
        // every other `{ Owner = this }` window; this one had been missed).
        Closing += (_, _) => { try { Owner?.Activate(); } catch { } };
    }

    public void SetKnownPositions(
        Dictionary<uint, (double Lat, double Lon)> nodePositions,
        (double Lat, double Lon)? myPosition)
    {
        _nodePositions = nodePositions;
        _myPosition = myPosition;
    }

    private void OnTracerouteReceived(object? sender, TracerouteResult result)
    {
        // Only handle results for our target node
        if (result.DestinationNodeId != _targetNode.NodeId) return;

        Dispatcher.BeginInvoke(() => ShowResult(result));
    }

    private void ShowResult(TracerouteResult result)
    {
        _lastResult = result;

        // Positions may have arrived after the window was opened — refresh before measuring.
        RefreshPositionsFromKnownNodes();

        // Build hop lists: [us] → relay1 → relay2 → ... → destination, and the reply's way back
        var hops = BuildHopList(result);
        var backHops = BuildBackHopList(result);

        ShowReserveSummary(hops, backHops);

        StatusText.Text = $"{Loc("StrTrResultReceived")} {result.ReceivedAt:HH:mm:ss}";
        LastResultText.Text = $"{Loc("StrTrLastResult")} {result.ReceivedAt:HH:mm:ss}";
        // The header badge: the reply passed MQTT somewhere. The tooltip says what is known about where.
        MqttIndicator.Visibility = result.IsViaMqtt || result.ArrivedViaMqtt ? Visibility.Visible : Visibility.Collapsed;
        MqttIndicator.ToolTip = Loc(result.ArrivedViaMqtt ? "StrTrViaMqttTip"
                                  : result.ArrivalBearer == RelayBearer.Unknown ? "StrTrViaMqttUnknownTip"
                                  : "StrTrViaMqttOnTheWayTip");

        int knownCount = hops.Count(h => h.HasPosition);
        HopCountText.Text = string.Format(Loc("StrTrHopsPositions"), hops.Count, knownCount);

        RebuildHopRows(hops, backHops);

        PlotOnMapButton.IsEnabled = true;
        ClearMapButton.IsEnabled = false; // erst nach Plot aktivieren
        RequestButton.IsEnabled = true;
        _isRequesting = false;
    }

    private List<TracerouteHopItem> BuildHopList(TracerouteResult result)
    {
        var hops = new List<TracerouteHopItem>();

        // --- Start: our own node ---
        var myHop = new TracerouteHopItem
        {
            HopIndex = 0,
            NodeId = $"!{_myNodeId:x8}",
            NodeName = Loc("StrSentFrom") + " " + Loc("StrTrSourceSuffix"),
            IsSource = true,
            Distance = "—", // no previous hop
        };
        ApplyPosition(myHop, _myNodeId, preferMyPosition: true);
        hops.Add(myHop);

        // --- Relay nodes in forward route ---
        // result.RouteForward contains intermediate nodes (not us, not dest)
        for (int i = 0; i < result.RouteForward.Count; i++)
        {
            uint nodeId = result.RouteForward[i];
            var hop = MakeHopItem(i + 1, nodeId);

            // SNR towards: index i is SNR from previous node to this one. No reading is not an
            // MQTT bridge by itself (see TracerouteResult.SegmentKind); the reply's via_mqtt flag
            // says nothing about these hops.
            if (i < result.SnrTowards.Count)
                ApplySegmentSnr(hop, result.SnrTowards[i]);

            // Distance from the nearest earlier hop that has a position (skip unknowns).
            // Otherwise Me→Dest stays "?" when only the middle hop is missing — even though
            // both ends are known (issue #52).
            hop.Distance = CalcDistanceFromLastKnown(hops, hop);

            hops.Add(hop);
        }

        // --- Destination ---
        var destHop = MakeHopItem(hops.Count, _targetNode.NodeId);
        destHop.IsDestination = true;
        if (!string.IsNullOrWhiteSpace(_targetNode.LongName))
            destHop.NodeName = _targetNode.LongName;
        // Prefer live target coordinates if the snapshot missed them.
        if (!destHop.HasPosition && _targetNode.Latitude is double tLat && _targetNode.Longitude is double tLon)
        {
            destHop.HasPosition = true;
            destHop.Latitude = tLat;
            destHop.Longitude = tLon;
        }

        // Last SNR towards: after all relays, the final link is from last relay to dest
        if (result.SnrTowards.Count > result.RouteForward.Count)
            ApplySegmentSnr(destHop, result.SnrTowards[result.RouteForward.Count]);

        destHop.Distance = CalcDistanceFromLastKnown(hops, destHop);
        hops.Add(destHop);

        return hops;
    }

    /// <summary>Return leg: destination → relays → us. Each row's SNR is how that node heard the previous
    /// hop on the way back (snr_back); the last row is us with the SNR our own radio measured on the reply.
    /// Empty when the reply carries no return leg (very old firmware).</summary>
    private List<TracerouteHopItem> BuildBackHopList(TracerouteResult result)
    {
        var links = TraceroutePath.Back(result);
        var hops = new List<TracerouteHopItem>();
        for (int i = 0; i < links.Count; i++)
        {
            var link = links[i];
            bool isUs = i == links.Count - 1;
            TracerouteHopItem hop;
            if (isUs)
            {
                hop = new TracerouteHopItem
                {
                    HopIndex = i,
                    NodeId = $"!{_myNodeId:x8}",
                    NodeName = Loc("StrSentFrom") + " " + Loc("StrTrSourceSuffix"),
                    IsSource = true,
                };
                ApplyPosition(hop, _myNodeId, preferMyPosition: true);
            }
            else
            {
                hop = MakeHopItem(i, link.NodeId);
                if (i == 0)
                {
                    hop.IsDestination = true;
                    if (!string.IsNullOrWhiteSpace(_targetNode.LongName))
                        hop.NodeName = _targetNode.LongName;
                    if (!hop.HasPosition && _targetNode.Latitude is double tLat && _targetNode.Longitude is double tLon)
                    {
                        hop.HasPosition = true;
                        hop.Latitude = tLat;
                        hop.Longitude = tLon;
                    }
                }
            }

            if (i == 0)
            {
                hop.Distance = "—"; // start of the leg: no previous hop
            }
            else
            {
                // The last row is our own node: there the firmware itself says whether the reply came over MQTT.
                if (link.SnrScaled is int snr) ApplySegmentSnr(hop, snr, reachedUsViaMqtt: isUs && result.ArrivedViaMqtt);
                else { hop.SnrDisplay = "?"; hop.Segment = TraceSegmentKind.Unknown; }   // relay listed without an SNR (pre-2.3 firmware)
                hop.Distance = CalcDistanceFromLastKnown(hops, hop);
            }
            hops.Add(hop);
        }
        return hops;
    }

    /// <summary>
    /// A path is as good as its weakest segment, and an average over several good ones hides a bad one.
    /// So below the header: the median reserve above the decoding limit, the smallest one with the hop
    /// it belongs to, how many segments are marginal and how many have no reading at all (that share
    /// says how far the numbers can be trusted). The weakest row is marked in the table.
    /// </summary>
    private void ShowReserveSummary(List<TracerouteHopItem> hops, List<TracerouteHopItem> backHops)
    {
        // Row 0 of a leg is its sender; every further row stands for the segment into that hop.
        var segments = hops.Skip(1).Concat(backHops.Skip(1)).ToList();
        var measured = segments.Where(h => h.SnrDb.HasValue).ToList();
        if (measured.Count == 0)
        {
            ReserveSummaryText.Visibility = Visibility.Collapsed;
            return;
        }
        float Reserve(TracerouteHopItem h) => SignalRating.ReserveDb(h.SnrDb!.Value);
        var sorted  = measured.Select(Reserve).OrderBy(v => v).ToList();
        float median = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2f;
        var weakest = measured.OrderBy(Reserve).First();
        if (measured.Count >= 2) weakest.IsWeakest = true;
        int marginal = measured.Count(h => Reserve(h) < SignalRating.SufficientReserveDb);

        ReserveSummaryText.Text = string.Format(Loc("StrTrReserveSummary"),
            median, Reserve(weakest), weakest.NodeName, marginal, segments.Count - measured.Count, segments.Count);
        ReserveSummaryText.Visibility = Visibility.Visible;
    }

    private static void ApplySegmentSnr(TracerouteHopItem hop, int snrScaled, bool reachedUsViaMqtt = false)
    {
        hop.Segment = TracerouteResult.SegmentKind(snrScaled, reachedUsViaMqtt);
        hop.SnrDb = hop.Segment == TraceSegmentKind.Rf ? snrScaled / 4f : null;
        hop.SnrDisplay = hop.Segment switch
        {
            TraceSegmentKind.Rf      => FormatSnr(snrScaled),
            TraceSegmentKind.Unknown => "?",     // no reading, transport unknown
            _                        => "—",     // crossed without a radio (proven or likely)
        };
    }

    private TracerouteHopItem MakeHopItem(int index, uint nodeId)
    {
        var hop = new TracerouteHopItem
        {
            HopIndex = index,
            NodeId = $"!{nodeId:x8}",
            NodeName = $"!{nodeId:x8}",
        };

        ApplyPosition(hop, nodeId, preferMyPosition: false);

        var knownNodes = _protocolService.GetKnownNodes();
        if (knownNodes.TryGetValue(nodeId, out var nodeInfo) &&
            !string.IsNullOrWhiteSpace(nodeInfo.LongName))
        {
            hop.NodeName = nodeInfo.LongName;
        }

        return hop;
    }

    /// <summary>
    /// Resolve lat/lon from the open-time snapshot, then live NodeDB / own map pin.
    /// </summary>
    private void ApplyPosition(TracerouteHopItem hop, uint nodeId, bool preferMyPosition)
    {
        if (preferMyPosition && _myPosition.HasValue)
        {
            hop.HasPosition = true;
            hop.Latitude = _myPosition.Value.Lat;
            hop.Longitude = _myPosition.Value.Lon;
            return;
        }

        if (_nodePositions.TryGetValue(nodeId, out var pos))
        {
            hop.HasPosition = true;
            hop.Latitude = pos.Lat;
            hop.Longitude = pos.Lon;
            return;
        }

        var knownNodes = _protocolService.GetKnownNodes();
        if (knownNodes.TryGetValue(nodeId, out var nodeInfo) &&
            nodeInfo.Latitude is double lat && nodeInfo.Longitude is double lon)
        {
            hop.HasPosition = true;
            hop.Latitude = lat;
            hop.Longitude = lon;
        }
    }

    /// <summary>
    /// Refresh the position snapshot from live known nodes so traceroute distances
    /// match the node list even if coords arrived after the window opened.
    /// </summary>
    private void RefreshPositionsFromKnownNodes()
    {
        foreach (var (id, info) in _protocolService.GetKnownNodes())
        {
            if (info.Latitude is double lat && info.Longitude is double lon)
                _nodePositions[id] = (lat, lon);
        }

        if (!_myPosition.HasValue &&
            _protocolService.GetKnownNodes().TryGetValue(_myNodeId, out var me) &&
            me.Latitude is double myLat && me.Longitude is double myLon)
        {
            _myPosition = (myLat, myLon);
        }
    }

    /// <summary>
    /// Distance from the nearest earlier hop that has coordinates to <paramref name="to"/>.
    /// Skips intermediate hops without a position so Me→Dest still shows when a relay is unknown.
    /// </summary>
    private static string CalcDistanceFromLastKnown(List<TracerouteHopItem> priorHops, TracerouteHopItem to)
    {
        if (!to.HasPosition) return "?";
        for (int i = priorHops.Count - 1; i >= 0; i--)
        {
            if (priorHops[i].HasPosition)
                return FormatDistanceKm(HaversineKm(
                    priorHops[i].Latitude!.Value, priorHops[i].Longitude!.Value,
                    to.Latitude!.Value, to.Longitude!.Value));
        }
        return "?";
    }

    private static string FormatDistanceKm(double distKm) =>
        distKm < 1.0 ? $"{distKm * 1000:F0} m" : $"{distKm:F1} km";

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371.0;
        double dLat = (lat2 - lat1) * Math.PI / 180;
        double dLon = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                 + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180)
                 * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static string FormatSnr(int snrScaled) =>
        $"{snrScaled / 4.0:F1} dB";

    // ─── Build hop rows in the StackPanel ───────────────────────────────────
    private void RebuildHopRows(List<TracerouteHopItem> forward, List<TracerouteHopItem> back)
    {
        HopsPanel.Children.Clear();

        // Two legs like the Android app: the request towards the destination and the reply back to us.
        // The reply's SNRs (snr_back) were not shown before — the last row of the return leg is the SNR
        // our own radio measured (issue #85).
        AddLegHeader(Loc("StrTrTowards"), Loc("StrTrTowardsTip"), returnLeg: false);
        AddLegRows(forward);
        if (back.Count > 0)
        {
            AddLegHeader(Loc("StrTrBack"), Loc("StrTrBackTip"), returnLeg: true);
            AddLegRows(back);
        }
    }

    /// <summary>Section bar for a leg: tinted band with the leg title; the return leg gets a thick accent
    /// rule and a gap above it so the two directions read as two tables, not one long list.</summary>
    private void AddLegHeader(string text, string tip, bool returnLeg)
    {
        var band = new Border
        {
            BorderThickness = new Thickness(0, returnLeg ? 4 : 0, 0, 1),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, returnLeg ? 12 : 0, 0, 0),
            ToolTip = tip,
            Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold },
        };
        // Rule in the accent colour, band in the soft green tint: both by key, so they follow the colour scheme
        band.SetResourceReference(Border.BorderBrushProperty, "SystemControlHighlightAccentBrush");
        band.SetResourceReference(Border.BackgroundProperty, Theme.OkSoft);
        HopsPanel.Children.Add(band);
    }

    /// <summary>Fills a badge: a solid area of the colour vocabulary with the lettering that belongs on it.</summary>
    private static Border Badge(string text, string fillKey, Border badge)
    {
        var label = new TextBlock { Text = text, FontSize = 9, FontWeight = FontWeights.Bold };
        label.SetResourceReference(TextBlock.ForegroundProperty, Theme.OnFill);
        badge.SetResourceReference(Border.BackgroundProperty, fillKey);
        badge.Child = label;
        return badge;
    }

    private void AddLegRows(List<TracerouteHopItem> hops)
    {
        for (int i = 0; i < hops.Count; i++)
        {
            var hop = hops[i];
            bool isLast = i == hops.Count - 1;

            var rowBorder = new Border
            {
                Padding = new Thickness(8, 6, 8, 6),
                BorderThickness = new Thickness(0, 0, 0, isLast ? 0 : 1),
                BorderBrush = (Brush)FindResource("SystemControlForegroundBaseLowBrush"),
                Background = Brushes.Transparent,
            };
            // Both ends of the route lie on a soft blue tint
            if (hop.IsSource || hop.IsDestination)
                rowBorder.SetResourceReference(Border.BackgroundProperty, Theme.InfoSoft);

            // Fixed widths for distance, SNR and the badge column: with an Auto badge column the distance
            // and SNR values jumped left on rows that carried a badge and sat flush against the scrollbar
            // on rows that did not — hard to read on the right-hand side.
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

            // Icon column
            var iconText = new TextBlock
            {
                Text = hop.HopIcon,
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Grid.SetColumn(iconText, 0);
            grid.Children.Add(iconText);

            // Name + ID
            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
            nameStack.Children.Add(new TextBlock
            {
                Text = hop.NodeName,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            nameStack.Children.Add(new TextBlock
            {
                Text = hop.NodeId,
                FontSize = 10,
                Opacity = 0.55,
            });
            Grid.SetColumn(nameStack, 1);
            grid.Children.Add(nameStack);

            // Distance column
            var distStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(4, 0, 4, 0) };
            distStack.Children.Add(new TextBlock { Text = hop.Distance, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right });
            distStack.Children.Add(new TextBlock { Text = Loc("StrTrDistance"), FontSize = 9, Opacity = 0.5, HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(distStack, 2);
            grid.Children.Add(distStack);

            // SNR column
            var snrStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(4, 0, 4, 0) };
            var snrText = new TextBlock { Text = hop.SnrDisplay, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
            if (hop.SnrDb is float snrDb)
            {
                // Coloured by the reserve above the decoding limit of the mesh's preset, like the node list.
                snrText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(SignalRating.ColorHex(snrDb)));
                snrText.ToolTip = string.Format(Loc(hop.IsWeakest ? "StrTrReserveWeakestTip" : "StrTrReserveTip"), SignalRating.ReserveDb(snrDb));
                if (hop.IsWeakest) { snrText.Text = "▼ " + hop.SnrDisplay; snrText.FontWeight = FontWeights.Bold; }
            }
            snrStack.Children.Add(snrText);
            snrStack.Children.Add(new TextBlock { Text = Loc("StrTrSnr"), FontSize = 9, Opacity = 0.5, HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(snrStack, 3);
            grid.Children.Add(snrStack);

            // Badges column, per incoming segment: "MQTT" only where the firmware said so, "MQTT?"
            // where the reading looks like a reception without radio, "SNR ?" where nothing is known.
            var badgeStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            // The third value is the key of the badge's fill in the colour vocabulary
            var (badgeText, badgeTip, badgeFill) = hop.Segment switch
            {
                TraceSegmentKind.MqttConfirmed => ("MQTT",  "StrTrMqttConfirmedTip", Theme.WarnFill),
                TraceSegmentKind.MqttSuspected => ("MQTT?", "StrTrMqttBridgeTip",    Theme.WarnFill),
                TraceSegmentKind.Unknown       => ("SNR ?", "StrTrUnknownSegmentTip", Theme.OffFill),
                _ => (string.Empty, string.Empty, string.Empty),
            };
            bool hasSegmentBadge = badgeText.Length > 0;
            if (hasSegmentBadge)
            {
                badgeStack.Children.Add(Badge(badgeText, badgeFill, new Border
                {
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 1, 4, 1),
                    ToolTip = Loc(badgeTip),
                }));
            }
            if (!hop.HasPosition && !hop.IsSource)
            {
                badgeStack.Children.Add(Badge("?", Theme.OffFill, new Border
                {
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 1, 4, 1),
                    Margin = new Thickness(0, hasSegmentBadge ? 2 : 0, 0, 0),
                    ToolTip = Loc("StrTrNoData"),
                }));
            }
            Grid.SetColumn(badgeStack, 4);
            grid.Children.Add(badgeStack);

            rowBorder.Child = grid;

            // Context menu: terrain/Fresnel elevation profile of the segment INTO this
            // hop — needs positions at both ends (previous hop → this hop).
            if (i > 0 && hop.HasPosition && hops[i - 1].HasPosition)
            {
                var prev = hops[i - 1];
                var profileItem = new MenuItem();
                profileItem.SetResourceReference(MenuItem.HeaderProperty, "StrLinkProfileMenu");
                profileItem.Click += (_, _) =>
                    new LinkProfileWindow(
                        prev.IsSource ? Loc("StrMe") : prev.NodeName,
                        prev.Latitude!.Value, prev.Longitude!.Value,
                        hop.NodeName, hop.Latitude!.Value, hop.Longitude!.Value)
                    { Owner = this }.Show();
                rowBorder.ContextMenu = new ContextMenu { Items = { profileItem } };
            }

            HopsPanel.Children.Add(rowBorder);

            // Connector arrow between hops (not after last)
            if (!isLast)
            {
                HopsPanel.Children.Add(new TextBlock
                {
                    Text = "  ↓",
                    FontSize = 11,
                    Opacity = 0.4,
                    Margin = new Thickness(8, 0, 0, 0),
                });
            }
        }
    }

    // ─── Button handlers ────────────────────────────────────────────────────

    private async void RequestButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRequesting) return;
        _isRequesting = true;
        RequestButton.IsEnabled = false;
        StatusText.Text = Loc("StrTrNoRequest");
        HopCountText.Text = string.Empty;
        ReserveSummaryText.Visibility = Visibility.Collapsed;
        MqttIndicator.Visibility = Visibility.Collapsed;
        HopsPanel.Children.Clear();

        try
        {
            await _protocolService.SendTracerouteAsync(_targetNode.NodeId,
                hfOnly: HfOnlyCheckBox.IsChecked == true);
            StatusText.Text = Loc("StrConnecting");

            // Auto-reset after 30 s if no result arrives
            _ = Task.Delay(30_000).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (!_isRequesting) return; // result already arrived
                _isRequesting = false;
                RequestButton.IsEnabled = true;
                StatusText.Text = Loc("StrTrNoData") + " – Timeout 30s";
            }));
        }
        catch (Exception ex)
        {
            StatusText.Text = $"{Loc("StrError")}: {ex.Message}";
            RequestButton.IsEnabled = true;
            _isRequesting = false;
        }
    }

    private void ClearMapButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResult != null)
        {
            ClearFromMapRequested?.Invoke(this, _lastResult.DestinationNodeId);
            ClearMapButton.IsEnabled = false;
        }
    }

    private void PlotOnMapButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResult != null)
        {
            PlotOnMapRequested?.Invoke(this, _lastResult);
            ClearMapButton.IsEnabled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _protocolService.TracerouteReceived -= OnTracerouteReceived;
        base.OnClosed(e);
    }
}
