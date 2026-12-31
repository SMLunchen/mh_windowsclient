using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Text.RegularExpressions;
using MeshhessenClient.Controls;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using NodeInfo = MeshhessenClient.Models.NodeInfo;

namespace MeshhessenClient.Tests;

/// <summary>
/// Issue #132: a node that is charging showed no battery state at all (the firmware sends level 101 then),
/// the tabs of the telemetry window showed averages but no current value, and there was no picture of the
/// course. Covered here: what is shown on the plug, the newest values per tab, the averages without the plug
/// marker, and the small charts, which exist only for metrics the node really sent.
/// </summary>
public class TelemetryCurrentTests : IDisposable
{
    private const uint A = 0xA1;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_tcur_{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private static string Key(string key) => key;

    // ── On the plug ──────────────────────────────────────────────────────────

    [Fact]
    public void On_the_plug_the_header_shows_the_voltage_the_node_still_measures()
    {
        Assert.Equal($"🔌 {4.05f:F2} V", BatteryDisplay.HeaderText(101f, 4.05f));
        Assert.Equal("🔌", BatteryDisplay.HeaderText(101f, null));          // a node that reports no voltage
        Assert.Equal("🔌", BatteryDisplay.HeaderText(101f, 0f));
        Assert.Equal("🔋 87 %", BatteryDisplay.HeaderText(87f, 4.05f));     // a real level stays a level
        Assert.True(BatteryDisplay.IsPercent(100f));
        Assert.False(BatteryDisplay.IsPercent(101f));
    }

    [Theory]
    [InlineData(4.25f, 100)]
    [InlineData(4.19f, 100)]
    [InlineData(4.05f, 90)]
    [InlineData(3.76f, 55)]   // halfway between 3.72 V (50 %) and 3.80 V (60 %)
    [InlineData(3.72f, 50)]
    [InlineData(3.10f, 0)]
    [InlineData(2.90f, 0)]    // an empty cell, still a cell
    public void The_level_is_estimated_from_the_voltage_like_the_firmware_does(float volts, int percent) =>
        Assert.Equal(percent, BatteryDisplay.EstimatePercent(volts));

    [Theory]
    [InlineData(2.0f)]   // below this the firmware assumes there is no battery
    [InlineData(5.0f)]   // a USB rail or a pack of several cells
    [InlineData(8.2f)]
    public void No_estimate_outside_the_range_of_one_cell(float volts) =>
        Assert.Null(BatteryDisplay.EstimatePercent(volts));

    [Fact]
    public void No_estimate_without_a_voltage() => Assert.Null(BatteryDisplay.EstimatePercent(null));

    [Fact]
    public void The_power_tab_says_plug_and_estimate_instead_of_nothing()
    {
        var charging = TelemetryWindow.PowerValues(101, 4.05, 7200, Key);
        Assert.Equal(new[] { "StrPlotMetricBattery", "StrTelCurEstimate", "StrPlotMetricVoltage", "StrTelCurUptime" }, charging.Select(v => v.Label));
        Assert.Equal("StrTelCurPowered", charging[0].Text);
        Assert.Equal("≈ 90 %", charging[1].Text);
        Assert.Equal("StrTtCurEstimate", charging[1].ToolTip);              // the estimate says that it is one
        Assert.Equal($"{4.05:F2} V", charging[2].Text);
        Assert.Equal("2h 0m", charging[3].Text);

        var noVoltage = TelemetryWindow.PowerValues(101, null, null, Key);    // plug, nothing to estimate from
        Assert.Equal("StrTelCurPowered", Assert.Single(noVoltage).Text);

        var usbRail = TelemetryWindow.PowerValues(101, 5.1, null, Key);       // 5 V is no cell: no percentage invented
        Assert.DoesNotContain(usbRail, v => v.Label == "StrTelCurEstimate");

        var battery = TelemetryWindow.PowerValues(64, 3.84, null, Key);
        Assert.Equal("64 %", battery[0].Text);
        Assert.Equal(0.64f, battery[0].Scale!.Value, 3);
        Assert.DoesNotContain(battery, v => v.Label == "StrTelCurEstimate");  // a reported level needs no estimate

        Assert.Empty(TelemetryWindow.PowerValues(null, null, null, Key));
    }

    [Fact]
    public void The_plug_marker_stays_out_of_the_battery_averages()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        db.InsertDeviceTelemetry(A, t.AddHours(-5), 60, 3.8f, 5, 1, 100);
        db.InsertDeviceTelemetry(A, t.AddHours(-4), 80, 3.9f, 5, 1, 200);
        db.InsertDeviceTelemetry(A, t.AddHours(-3), 101, 4.1f, 5, 1, 300);   // charging
        db.InsertDeviceTelemetry(A, t.AddHours(-2), 101, 4.2f, 5, 1, 400);

        var power = db.GetPowerStats(A, 7);
        Assert.Equal(4, power.BatteryReadings);
        Assert.Equal(2, power.PoweredReadings);
        var averages = new[] { power.DayBatteryAvg, power.NightBatteryAvg }.Where(a => a.HasValue).Select(a => a!.Value).ToList();
        Assert.NotEmpty(averages);
        Assert.All(averages, a => Assert.InRange(a, 60f, 80f));              // was pulled towards 101 before
        Assert.Equal(4.2f, power.VoltageMax!.Value, 2);                      // the voltage of those readings counts

        // the chart of the level pauses while the node charges, the voltage chart does not
        var level = new TelemetryWindow.TrendSpec("battery", "b", v => v.ToString(CultureInfo.InvariantCulture), v => v <= 100);
        var volts = new TelemetryWindow.TrendSpec("voltage", "v", v => v.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(new[] { 60.0, 80.0 }, TelemetryWindow.TrendData(db, A, level, 7).Select(p => p.Value));
        Assert.Equal(4, TelemetryWindow.TrendData(db, A, volts, 7).Count);
    }

    // ── Newest values ────────────────────────────────────────────────────────

    [Fact]
    public void The_newest_value_of_each_metric_is_found_on_its_own()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        db.InsertDeviceTelemetry(A, t.AddDays(-20), 55, 3.7f, 12, 2, 50);     // older than any period: still the newest level
        db.InsertDeviceTelemetry(A, t.AddMinutes(-30), -1, 3.9f, 9, 3, 0);    // a row without level and uptime
        db.InsertDeviceTelemetry(0xB2, t, 99, 4.1f, 1, 1, 1);                 // another node

        Assert.Equal(55, db.GetLatestMetric(A, "battery")!.Value.Value);
        Assert.Equal(3.9, db.GetLatestMetric(A, "voltage")!.Value.Value, 3);
        Assert.Equal(9, db.GetLatestMetric(A, "channel_util")!.Value.Value);
        Assert.Equal(50, db.GetLatestMetric(A, "uptime")!.Value.Value);
        Assert.True((db.GetLatestMetric(A, "voltage")!.Value.At - t.AddMinutes(-30).ToLocalTime()).Duration() < TimeSpan.FromSeconds(2));
        Assert.Null(db.GetLatestMetric(0xC3, "battery"));
        Assert.Null(db.GetLatestMetric(A, "rx_pph"));                          // a computed rate has no stored value
        Assert.Null(db.GetLatestMetric(A, "no_such_metric"));
    }

    [Fact]
    public void Current_signal_is_the_last_direct_reception_and_the_last_packet_says_how_it_came()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        db.InsertPacketRx(A, 1, t.AddHours(-3), 6.5f, -91, 0, false);
        db.InsertPacketRx(A, 2, t.AddHours(-1), -12f, -118, 3, false);                   // relayed: the relay's signal
        db.InsertPacketRx(A, 3, t.AddMinutes(-5), 0f, 0, 2, false, viaMqtt: true);

        Assert.Equal(6.5, db.GetLatestMetric(A, "snr")!.Value.Value, 3);
        Assert.Equal(-91, db.GetLatestMetric(A, "rssi")!.Value.Value);
        var heard = db.GetLatestReception(A)!.Value;
        Assert.Equal(2, heard.Hops);
        Assert.True(heard.ViaMqtt);
        Assert.Null(db.GetLatestReception(0xC3));

        Assert.Equal(new[] { "SNR", "RSSI" }, TelemetryWindow.SignalValues(6.5, -91).Select(v => v.Label));
        Assert.Empty(TelemetryWindow.SignalValues(null, null));
        Assert.Equal("2 · StrTelCurViaMqtt", TelemetryWindow.RoutingValues(2, true, Key)[0].Text);
        Assert.Equal("StrTelCurHopsDirect", TelemetryWindow.RoutingValues(0, false, Key)[0].Text);
        Assert.Equal("StrTelCurHopsUnknown", TelemetryWindow.RoutingValues(null, false, Key)[0].Text);
        Assert.Equal(new[] { "StrTelCurChanUtil", "StrTelCurAirTx" }, TelemetryWindow.AirtimeValues(9, 3, Key).Select(v => v.Label));
    }

    [Fact]
    public void The_age_of_a_value_is_said_in_the_unit_that_fits()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        string Fmt(string key) => key switch
        {
            "StrTelAgeMinutes" => "{0} min", "StrTelAgeHours" => "{0} h", "StrTelAgeDays" => "{0} d", _ => key,
        };
        Assert.Equal("StrTelAgeNow", TelemetryWindow.AgeText(now.AddSeconds(-20), now, Fmt));
        Assert.Equal("12 min", TelemetryWindow.AgeText(now.AddMinutes(-12), now, Fmt));
        Assert.Equal("5 h", TelemetryWindow.AgeText(now.AddHours(-5), now, Fmt));
        Assert.Equal("30 h", TelemetryWindow.AgeText(now.AddHours(-30), now, Fmt));
        Assert.Equal("4 d", TelemetryWindow.AgeText(now.AddDays(-4), now, Fmt));
    }

    // ── Small charts ─────────────────────────────────────────────────────────

    private static List<TrendPoint> Every(int minutes, int count, DateTime start, Func<int, double>? value = null) =>
        Enumerable.Range(0, count).Select(i => new TrendPoint(start.AddMinutes(i * minutes), value?.Invoke(i) ?? i)).ToList();

    [Fact]
    public void The_line_breaks_where_the_node_was_silent()
    {
        var start = new DateTime(2026, 12, 24);
        var points = Every(15, 20, start);
        points.AddRange(Every(15, 20, start.AddHours(12)));                    // seven hours of silence in between
        var day = TimeSpan.FromHours(24);
        var gap = TrendSeries.GapThreshold(points, day);
        Assert.Equal(TimeSpan.FromHours(3), gap);                              // an eighth of the day shown
        var runs = TrendSeries.Split(points, gap);
        Assert.Equal(new[] { 20, 20 }, runs.Select(r => r.Count));

        // a short period: four times the usual quarter of an hour decides
        Assert.Equal(TimeSpan.FromMinutes(60), TrendSeries.GapThreshold(points, TimeSpan.FromHours(4)));
        // readings every minute: a pause of ten minutes is no gap yet
        Assert.Equal(TrendSeries.MinGap, TrendSeries.GapThreshold(Every(1, 50, start), TimeSpan.FromHours(1)));
        // over a week the same seven hours are a missed packet or two, not a silence worth a break
        Assert.Single(TrendSeries.Split(points, TrendSeries.GapThreshold(points, TimeSpan.FromDays(7))));
        Assert.Empty(TrendSeries.Split(new List<TrendPoint>(), gap));

        Assert.True(TrendSeries.IsSparse(11, 300));                            // eleven readings: a dot each
        Assert.False(TrendSeries.IsSparse(500, 300));
    }

    [Fact]
    public void Thinning_keeps_the_peaks()
    {
        var start = new DateTime(2026, 12, 24);
        var run = Every(1, 10000, start, i => i == 4321 ? 99 : i == 7777 ? -99 : Math.Sin(i / 50.0));
        var thin = TrendSeries.Thin(run, start, start.AddMinutes(10000), 300);
        Assert.True(thin.Count <= 300 * 4);
        Assert.Equal(99, thin.Max(p => p.Value));
        Assert.Equal(-99, thin.Min(p => p.Value));
        Assert.Equal(run[0], thin[0]);
        Assert.Equal(run[^1], thin[^1]);
        Assert.True(thin.Zip(thin.Skip(1)).All(pair => pair.First.At <= pair.Second.At));   // still in the order measured

        var few = Every(1, 100, start);
        Assert.Equal(few, TrendSeries.Thin(few, start, start.AddMinutes(100), 300));        // nothing to thin
    }

    [Fact]
    public void A_flat_series_gets_room_and_the_pointer_finds_the_closest_reading()
    {
        var start = new DateTime(2026, 12, 24);
        var (min, max) = TrendSeries.Range(Every(10, 5, start, _ => 3.7));
        Assert.True(min < 3.7 && max > 3.7);
        Assert.Equal((0, 4), TrendSeries.Range(Every(10, 5, start)));

        var points = Every(10, 5, start);
        Assert.Equal(0, TrendSeries.Nearest(points, start.AddMinutes(-30)));
        Assert.Equal(1, TrendSeries.Nearest(points, start.AddMinutes(12)));
        Assert.Equal(2, TrendSeries.Nearest(points, start.AddMinutes(16)));
        Assert.Equal(4, TrendSeries.Nearest(points, start.AddDays(1)));
        Assert.Equal(-1, TrendSeries.Nearest(new List<TrendPoint>(), start));
    }

    [Fact]
    public void Sensor_charts_exist_only_for_what_the_node_really_sent_whatever_the_sensor()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        // a Geiger counter with a soil probe: no temperature, no humidity
        db.InsertEnvironmentTelemetry(A, t.AddHours(-3), new Dictionary<string, double> { ["radiation"] = 11.5, ["soil_moisture"] = 40 });
        db.InsertEnvironmentTelemetry(A, t.AddHours(-2), new Dictionary<string, double> { ["radiation"] = 12.5, ["soil_moisture"] = 38 });
        db.InsertEnvironmentTelemetry(A, t.AddHours(-1), new Dictionary<string, double> { ["radiation"] = 12.0, ["weight"] = 3.2 });   // weight: once
        db.InsertEnvironmentTelemetry(A, t.AddHours(-1), new Dictionary<string, double> { ["ch1_voltage"] = 12.1 });
        db.InsertEnvironmentTelemetry(A, t, new Dictionary<string, double> { ["ch1_voltage"] = 12.3 });

        var week = db.GetSensorSummary(A, 7);
        var environment = TelemetryWindow.SensorTrendSpecs(week, EnvMetricGroup.Environment, Key);
        Assert.Equal(new[] { "soil_moisture", "radiation" }, environment.Select(s => s.Metric));      // registry order, no weight
        Assert.Equal(new[] { "ch1_voltage" }, TelemetryWindow.SensorTrendSpecs(week, EnvMetricGroup.Power, Key).Select(s => s.Metric));
        Assert.Empty(TelemetryWindow.SensorTrendSpecs(week, EnvMetricGroup.AirQuality, Key));

        var radiation = TelemetryWindow.TrendData(db, A, environment[1], 7);
        Assert.Equal(new[] { 11.5, 12.5, 12.0 }, radiation.Select(p => p.Value));
        Assert.Equal(EnvironmentMetricInfo.Format("radiation", 12.0), environment[1].Format(12.0));   // the unit of the table
    }

    // ── The window ───────────────────────────────────────────────────────────

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Logical<T>(child)) yield return deeper;
        }
    }

    [Fact]
    public void The_window_shows_current_values_and_a_chart_per_received_metric()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        for (int i = 0; i < 6; i++)
        {
            db.InsertDeviceTelemetry(A, t.AddHours(-6 + i), i < 4 ? 70 + i : 101, 3.9f + i * 0.05f, 4 + i, 1, (uint)(1000 + i * 3600));
            db.InsertPacketRx(A, (uint)(10 + i), t.AddHours(-6 + i), 5f + i, -95 + i, 0, false);
            db.InsertEnvironmentTelemetry(A, t.AddHours(-6 + i), new Dictionary<string, double> { ["radiation"] = 11 + i, ["soil_moisture"] = 40 - i });
        }

        WpfTestApp.Run(() =>
        {
            var node = new NodeInfo { NodeId = A, Id = "!000000a1", LongName = "Messbox" };
            var win = new TelemetryWindow(node, db, new Dictionary<uint, string> { [A] = "Messbox" }, 50.1, 8.6);
            win.Show();
            try
            {
                win.UpdateLayout();
                var charts = Logical<MiniTrendChart>(win).ToList();
                var titles = charts.Select(c => c.Title).ToList();
                // signal, power, airtime, hops, and the two sensors the node has: nothing else
                Assert.Equal(new[] { "SNR", "RSSI" }, titles.Take(2));
                Assert.Contains("Spannung", titles);
                Assert.Contains("Batterie", titles);
                Assert.Contains("Kanalauslastung", titles);
                Assert.Contains("Strahlung", titles);
                Assert.Contains("Bodenfeuchte", titles);
                Assert.DoesNotContain(titles, x => x.Contains("Temperatur"));
                Assert.Equal(4, charts.Single(c => c.Title == "Batterie").Points.Count);     // the two plug readings are no level
                Assert.Equal(6, charts.Single(c => c.Title == "Spannung").Points.Count);

                // the pointer over a chart picks a reading and the chart draws it; leaving lets go of it
                var snr = charts[0];
                snr.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent });
                Assert.InRange(snr.HoverIndex, 0, snr.Points.Count - 1);
                win.UpdateLayout();
                snr.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                Assert.Equal(-1, snr.HoverIndex);

                var texts = Logical<TextBlock>(win).Select(x => x.Text).ToList();
                Assert.Contains("🔌 lädt oder am Netz", texts);                               // newest reading is on the plug
                Assert.Contains(texts, x => x.StartsWith("≈ "));
                Assert.Contains($"{10f:F1} dB", texts);                                       // newest direct SNR
                Assert.Contains("0 (direkt)", texts);
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void A_node_without_any_data_gets_no_chart_and_a_plain_sentence()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        WpfTestApp.Run(() =>
        {
            var node = new NodeInfo { NodeId = A, Id = "!000000a1", LongName = "Stumm" };
            var win = new TelemetryWindow(node, db, new Dictionary<uint, string> { [A] = "Stumm" }, 50.1, 8.6);
            win.Show();
            try
            {
                win.UpdateLayout();
                Assert.Empty(Logical<MiniTrendChart>(win));
                Assert.Equal(4, Logical<TextBlock>(win).Count(x => x.Text == "Von diesem Node liegt dazu noch kein Wert vor."));
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void A_click_on_a_chart_opens_the_large_plot_with_that_metric_and_period()
    {
        using var db = new TelemetryDatabaseService(_dbPath);
        var t = DateTime.UtcNow;
        db.InsertEnvironmentTelemetry(A, t.AddHours(-2), new Dictionary<string, double> { ["radiation"] = 11.5 });
        db.InsertEnvironmentTelemetry(A, t.AddHours(-1), new Dictionary<string, double> { ["radiation"] = 12.5 });
        WpfTestApp.Run(() =>
        {
            var names = new Dictionary<uint, string> { [A] = "Messbox" };
            // a sensor value is not in the plot window's own list: it joins it, selected, under its title
            var win = new PlotWindow(db, names, A, "radiation", "Strahlung", 14);
            win.Show();
            try
            {
                var metrics = (ListBox)win.FindName("MetricListBox");
                var selected = metrics.SelectedItems.OfType<ListBoxItem>().ToList();
                Assert.Equal("radiation", Assert.Single(selected).Tag);
                Assert.Equal("Strahlung", selected[0].Content);
                Assert.True(((RadioButton)win.FindName("PlotRange14d")).IsChecked);
                var plot = (OxyPlot.Wpf.PlotView)win.FindName("Plot");
                var series = Assert.Single(plot.Model!.Series.OfType<OxyPlot.Series.LineSeries>());
                Assert.Equal(2, series.Points.Count);
                Assert.Equal("Strahlung", series.Title);
            }
            finally
            {
                win.Close();
            }

            // a metric of the list is selected in place, nothing is added
            var battery = new PlotWindow(db, names, A, "battery", "Batterie", 0);
            try
            {
                var metrics = (ListBox)battery.FindName("MetricListBox");
                Assert.Equal(7, metrics.Items.Count);
                Assert.Equal("battery", Assert.Single(metrics.SelectedItems.OfType<ListBoxItem>()).Tag);
                Assert.True(((RadioButton)battery.FindName("PlotRangeAll")).IsChecked);
            }
            finally
            {
                battery.Close();
            }
        });
    }

    // ── Texts ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Strings.de.xaml")]
    [InlineData("Strings.en.xaml")]
    public void Every_text_of_the_round_exists_in_both_languages(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        string text = File.ReadAllText(Path.Combine(dir!.FullName, "MeshhessenClient", "Resources", file));
        var keys = Regex.Matches(text, "<sys:String x:Key=\"([A-Za-z0-9_]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        foreach (var key in new[]
        {
            "StrTelCurrentAt", "StrTelAgeNow", "StrTelAgeMinutes", "StrTelAgeHours", "StrTelAgeDays", "StrTelCurrentNone",
            "StrTelCurPowered", "StrTtCurPowered", "StrTelCurEstimate", "StrTtCurEstimate", "StrTelCurUptime",
            "StrTelCurChanUtil", "StrTelCurAirTx", "StrTelCurHops", "StrTelCurHopsDirect", "StrTelCurHopsUnknown",
            "StrTelCurViaMqtt", "StrTelCurNoDirect", "StrTelTrendSection", "StrTelTrendTip", "StrTelTrendRx", "StrTelTrendTx",
            "StrTelPoweredShare", "StrTelPoweredShareValue", "StrTtPoweredShare", "StrTelBatteryLedPowered", "StrOwnBatteryEstimate",
        })
            Assert.Contains(key, keys);
    }
}
