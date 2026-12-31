// Telemetry window: the newest values on top of each tab and the small trend charts next to the statistics
// (issue #132: the tabs only showed averages, and a node that is charging showed no battery state at all).
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using MeshhessenClient.Controls;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

public partial class TelemetryWindow
{
    /// <summary>One newest value of a tab: label, text, and where it has one its place on the red-to-green
    /// scale (0 = bad, 1 = good) and an explanation.</summary>
    public sealed record CurrentValue(string Label, string Text, float? Scale = null, string? ToolTip = null);

    /// <summary>One small chart: the metric (name as in <see cref="TelemetryDatabaseService.GetTimeSeries"/>),
    /// its title, how a value is written, and which stored values are readings at all.</summary>
    public sealed record TrendSpec(string Metric, string Title, Func<double, string> Format, Func<double, bool>? Keep = null);

    private DispatcherTimer? _currentTimer;

    private static string Num(double value, string format) => value.ToString(format, CultureInfo.CurrentCulture);

    // ── What the tabs show as "current" ──────────────────────────────────────

    /// <summary>Battery, voltage and uptime as the node reported them last. While the node charges or runs
    /// on external power the firmware sends level 101 instead of a percentage: the plug is shown as that,
    /// with a level estimated from the voltage next to it and marked as an estimate.</summary>
    public static List<CurrentValue> PowerValues(double? level, double? voltage, double? uptimeSeconds, Func<string, string> loc)
    {
        var list = new List<CurrentValue>();
        float? volts = voltage is > 0 ? (float)voltage.Value : null;
        if (BatteryDisplay.IsPowered((float?)level))
        {
            list.Add(new CurrentValue(loc("StrPlotMetricBattery"), loc("StrTelCurPowered"), ToolTip: loc("StrTtCurPowered")));
            if (BatteryDisplay.EstimatePercent(volts) is { } estimate)
                list.Add(new CurrentValue(loc("StrTelCurEstimate"), $"≈ {estimate} %", estimate / 100f, loc("StrTtCurEstimate")));
        }
        else if (level.HasValue)
        {
            list.Add(new CurrentValue(loc("StrPlotMetricBattery"), $"{Num(level.Value, "F0")} %", (float)level.Value / 100f));
        }
        if (volts.HasValue) list.Add(new CurrentValue(loc("StrPlotMetricVoltage"), $"{Num(volts.Value, "F2")} V"));
        if (uptimeSeconds is > 0) list.Add(new CurrentValue(loc("StrTelCurUptime"), FormatUptime((long)uptimeSeconds.Value)));
        return list;
    }

    public static List<CurrentValue> SignalValues(double? snr, double? rssi)
    {
        var list = new List<CurrentValue>();
        if (snr.HasValue) list.Add(new CurrentValue("SNR", $"{Num(snr.Value, "F1")} dB", SignalRating.Scale((float)snr.Value)));
        if (rssi.HasValue) list.Add(new CurrentValue("RSSI", $"{Num(rssi.Value, "F0")} dBm", ((float)rssi.Value + 120f) / 60f));
        return list;
    }

    public static List<CurrentValue> AirtimeValues(double? channelUtil, double? airTxUtil, Func<string, string> loc)
    {
        var list = new List<CurrentValue>();
        if (channelUtil.HasValue)
            list.Add(new CurrentValue(loc("StrTelCurChanUtil"), $"{Num(channelUtil.Value, "F1")} %", 1f - (float)channelUtil.Value / 50f));
        if (airTxUtil.HasValue)
            list.Add(new CurrentValue(loc("StrTelCurAirTx"), $"{Num(airTxUtil.Value, "F1")} %"));
        return list;
    }

    public static List<CurrentValue> RoutingValues(int? hops, bool viaMqtt, Func<string, string> loc)
    {
        string text = hops switch
        {
            null => loc("StrTelCurHopsUnknown"),
            0    => loc("StrTelCurHopsDirect"),
            _    => hops.Value.ToString(CultureInfo.CurrentCulture),
        };
        if (viaMqtt) text += " · " + loc("StrTelCurViaMqtt");
        return new List<CurrentValue> { new(loc("StrTelCurHops"), text) };
    }

    /// <summary>"3 min ago" for the time a value was heard.</summary>
    public static string AgeText(DateTime at, DateTime now, Func<string, string> loc)
    {
        var age = now - at;
        if (age < TimeSpan.FromMinutes(1)) return loc("StrTelAgeNow");
        if (age < TimeSpan.FromHours(1)) return string.Format(loc("StrTelAgeMinutes"), (int)age.TotalMinutes);
        if (age < TimeSpan.FromDays(2)) return string.Format(loc("StrTelAgeHours"), (int)age.TotalHours);
        return string.Format(loc("StrTelAgeDays"), (int)age.TotalDays);
    }

    /// <summary>The later of two times, either of which may be missing.</summary>
    private static DateTime? Newer(DateTime? a, DateTime? b) => a == null ? b : b == null ? a : (a > b ? a : b);

    /// <summary>Fills the "current" blocks of the four fixed tabs from the newest stored values, whatever
    /// period is chosen for the statistics. Runs with every refresh and twice a minute while the window is
    /// open, so a value that arrives on its own shows up without a click.</summary>
    private void RefreshCurrent()
    {
        if (_db == null || _node == null) return;
        try
        {
            uint id = _node.NodeId;

            var snr = _db.GetLatestMetric(id, "snr");
            var rssi = _db.GetLatestMetric(id, "rssi");
            var heard = _db.GetLatestReception(id);
            // Heard, but never without a relay: say why the two values are missing
            string? signalNote = snr == null && heard != null ? Loc("StrTelCurNoDirect") : null;
            ShowCurrent(SignalCurrentPanel, SignalValues(snr?.Value, rssi?.Value), Newer(snr?.At, rssi?.At), signalNote);

            var level = _db.GetLatestMetric(id, "battery");
            var volt = _db.GetLatestMetric(id, "voltage");
            var uptime = _db.GetLatestMetric(id, "uptime");
            ShowCurrent(PowerCurrentPanel, PowerValues(level?.Value, volt?.Value, uptime?.Value, Loc), Newer(level?.At, volt?.At));

            var cu = _db.GetLatestMetric(id, "channel_util");
            var au = _db.GetLatestMetric(id, "air_tx_util");
            ShowCurrent(AirtimeCurrentPanel, AirtimeValues(cu?.Value, au?.Value, Loc), Newer(cu?.At, au?.At));

            ShowCurrent(RoutingCurrentPanel,
                heard is { } h ? RoutingValues(h.Hops, h.ViaMqtt, Loc) : new List<CurrentValue>(), heard?.At);

            // The energy lamp: a node on the plug has no percentage to judge, and is not "no data" either
            if (BatteryDisplay.IsPowered((float?)level?.Value))
                SetLed(NodeBatteryLed, LedState.Good, Loc("StrTelBatteryLedPowered"));
        }
        catch (Exception ex)
        {
            FooterInfoText.Text = string.Format(Loc("StrErrorDetail"), ex.Message);
        }
    }

    private void StartCurrentTimer()
    {
        if (_currentTimer != null) return;
        _currentTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _currentTimer.Tick += (_, _) => RefreshCurrent();
        Closed += (_, _) => _currentTimer.Stop();
        _currentTimer.Start();
    }

    private void ShowCurrent(Panel host, IReadOnlyList<CurrentValue> values, DateTime? at, string? note = null)
    {
        host.Children.Clear();

        var head = new TextBlock { Style = (Style)FindResource("SectionHeader") };
        head.Inlines.Add(new Run(Loc("StrTelSensorCurrent")));
        if (values.Count > 0 && at.HasValue)
            head.Inlines.Add(new Run("   " + string.Format(Loc("StrTelCurrentAt"), at.Value, AgeText(at.Value, DateTime.Now, Loc)))
                { FontWeight = FontWeights.Normal });
        host.Children.Add(head);

        if (values.Count == 0)
        {
            host.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("StatLabel"), Text = note ?? Loc("StrTelCurrentNone"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8),
            });
            return;
        }

        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var v in values)
        {
            var tile = new StackPanel { Margin = new Thickness(0, 0, 34, 6) };
            tile.Children.Add(new TextBlock { Style = (Style)FindResource("StatLabel"), Text = v.Label });
            var value = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Text = v.Text };
            if (v.Scale.HasValue) value.Foreground = GradientBrush(v.Scale.Value);
            tile.Children.Add(value);
            if (v.ToolTip != null)
                tile.ToolTip = new TextBlock { Text = v.ToolTip, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
            row.Children.Add(tile);
        }
        host.Children.Add(row);
    }

    // ── Small trend charts ───────────────────────────────────────────────────

    /// <summary>Readings of one metric of this window's node in the chosen period, oldest first.</summary>
    public static List<TrendPoint> TrendData(TelemetryDatabaseService db, uint nodeId, TrendSpec spec, int days) =>
        db.GetTimeSeries(new[] { nodeId }, spec.Metric, days)
          .Where(p => spec.Keep == null || spec.Keep(p.Value))
          .OrderBy(p => p.Timestamp)
          .Select(p => new TrendPoint(p.Timestamp, p.Value))
          .ToList();

    /// <summary>Charts for the given metrics, one each, and only for those the node really reported in the
    /// period: a metric with fewer than two readings has no course to draw (its value stands in the table).</summary>
    private List<MiniTrendChart> BuildCharts(IEnumerable<TrendSpec> specs, bool fixedWidth)
    {
        var charts = new List<MiniTrendChart>();
        var now = DateTime.Now;
        foreach (var spec in specs)
        {
            var points = TrendData(_db, _node.NodeId, spec, _days);
            if (points.Count < 2) continue;
            var chart = new MiniTrendChart { Title = spec.Title, Format = spec.Format, ToolTip = Loc("StrTelTrendTip") };
            if (!fixedWidth) { chart.Width = double.NaN; chart.MinWidth = 200; chart.Margin = new Thickness(0, 0, 0, 10); }
            chart.SetData(points, _days > 0 ? now.AddDays(-_days) : points[0].At, now);
            string metric = spec.Metric, title = spec.Title;
            chart.Activated += (_, _) => OpenPlot(metric, title);
            charts.Add(chart);
        }
        return charts;
    }

    /// <summary>Puts the charts of a tab into its panel, under the heading "Trend". Without a single chart
    /// the panel disappears.</summary>
    private void ShowTrends(Panel host, IEnumerable<TrendSpec> specs, bool wrap)
    {
        host.Children.Clear();
        var charts = BuildCharts(specs, fixedWidth: wrap);
        host.Visibility = charts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (charts.Count == 0) return;

        var head = new TextBlock { Style = (Style)FindResource("SectionHeader") };
        head.SetResourceReference(TextBlock.TextProperty, "StrTelTrendSection");
        host.Children.Add(head);
        Panel list = wrap ? new WrapPanel() : new StackPanel();
        foreach (var chart in charts) list.Children.Add(chart);
        host.Children.Add(list);
    }

    private void RefreshTrends()
    {
        string Unit(double v, string format, string unit) => $"{Num(v, format)} {unit}";
        string perHour = Loc("StrUnitPacketsPerHour");

        ShowTrends(SignalTrendPanel, new[]
        {
            new TrendSpec("snr", "SNR", v => Unit(v, "F1", "dB")),
            new TrendSpec("rssi", "RSSI", v => Unit(v, "F0", "dBm")),
        }, wrap: false);
        ShowTrends(PowerTrendPanel, new[]
        {
            // Level 101 is the plug marker, not a reading: the line pauses while the node charges
            new TrendSpec("battery", Loc("StrPlotMetricBattery"), v => Unit(v, "F0", "%"), v => v <= 100),
            new TrendSpec("voltage", Loc("StrPlotMetricVoltage"), v => Unit(v, "F2", "V")),
        }, wrap: false);
        ShowTrends(AirtimeTrendPanel, new[]
        {
            new TrendSpec("channel_util", Loc("StrTelCurChanUtil"), v => Unit(v, "F1", "%")),
            new TrendSpec("air_tx_util", Loc("StrTelCurAirTx"), v => Unit(v, "F1", "%")),
        }, wrap: false);
        ShowTrends(RoutingTrendPanel, new[]
        {
            new TrendSpec("hop_count", Loc("StrPlotHopCount"), v => Num(v, "0.#")),
            new TrendSpec("noise_floor", Loc("StrTelNoiseFloor"), v => Unit(v, "F0", "dBm")),
            new TrendSpec("rx_pph", Loc("StrTelTrendRx"), v => Unit(v, "F0", perHour)),
            new TrendSpec("tx_pph", Loc("StrTelTrendTx"), v => Unit(v, "F0", perHour)),
        }, wrap: true);
    }

    /// <summary>Metrics of one sensor group that get a chart: those with at least two readings in the
    /// period, in the order of the table. Nothing the node never sent.</summary>
    public static List<TrendSpec> SensorTrendSpecs(IEnumerable<TelemetryDatabaseService.SensorSummary> values,
        EnvMetricGroup group, Func<string, string> loc) =>
        values.Where(v => v.Metric.Group == group && v.Count >= 2)
              .Select(v => new TrendSpec(v.Metric.Key, loc(v.Metric.LabelKey), x => EnvironmentMetricInfo.Format(v.Metric.Key, x)))
              .ToList();

    private void OpenPlot(string metric, string title)
    {
        var win = new PlotWindow(_db, _nodeNames, preselectedNodeId: _node.NodeId,
            preselectedMetric: metric, preselectedMetricTitle: title, days: _days) { Owner = this };
        win.Show();
        win.Activate();
    }
}
