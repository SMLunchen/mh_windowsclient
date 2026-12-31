using System.IO;
using System.Windows;
using System.Windows.Controls;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;

namespace MeshhessenClient;

public partial class PlotWindow : Window
{
    private static string Loc(string key) => Application.Current?.Resources[key] as string ?? key;

    private readonly TelemetryDatabaseService _db;
    private readonly Dictionary<uint, string> _nodeNames;
    private int _days = 7;
    private TimeSpan _rollingWindow = TimeSpan.Zero; // Zero = raw
    private bool _ready;
    // Titles of metrics that joined the list from outside (see the constructor)
    private readonly Dictionary<string, string> _extraTitles = new(StringComparer.OrdinalIgnoreCase);

    public PlotWindow(
        TelemetryDatabaseService db,
        Dictionary<uint, string> nodeNames,
        uint preselectedNodeId = 0,
        string? preselectedMetric = null,
        string? preselectedMetricTitle = null,
        int days = -1)
    {
        InitializeComponent();
        // Owned, modeless window: closing it would otherwise minimize the main window (issue #53).
        Closing += (_, _) => { try { Owner?.Activate(); } catch { } };
        // The chart is drawn with the colours of the moment: draw it again when the colour scheme changes
        Theme.Changed += RefreshPlot;
        Closed += (_, _) => Theme.Changed -= RefreshPlot;
        _db        = db;
        _nodeNames = nodeNames;

        // Populate node list
        foreach (var kv in nodeNames.OrderBy(k => k.Value))
        {
            var item = new ListBoxItem
            {
                Tag     = kv.Key,
                Content = kv.Value,
            };
            NodeListBox.Items.Add(item);
            if (kv.Key == preselectedNodeId)
                NodeListBox.SelectedItems.Add(item);
        }

        // Pre-select the metric the caller came from (a small chart of the telemetry window), else SNR.
        // A metric the list does not offer (a sensor value, a LocalStats rate) joins it for this window.
        if (preselectedMetric != null)
        {
            var item = MetricListBox.Items.OfType<ListBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Tag as string, preselectedMetric, StringComparison.OrdinalIgnoreCase));
            if (item == null)
            {
                item = new ListBoxItem { Tag = preselectedMetric, Content = preselectedMetricTitle ?? preselectedMetric };
                MetricListBox.Items.Add(item);
            }
            _extraTitles[preselectedMetric] = preselectedMetricTitle ?? preselectedMetric;
            MetricListBox.SelectedItems.Add(item);
        }
        else if (MetricListBox.Items.Count > 0)
            MetricListBox.SelectedIndex = 0;

        // Same period as the window the caller came from
        if (days >= 0)
        {
            _days = days is 7 or 14 or 30 ? days : 0;
            (days switch { 7 => PlotRange7d, 14 => PlotRange14d, 30 => PlotRange30d, _ => PlotRangeAll }).IsChecked = true;
        }

        MetricListBox.SelectionChanged += OnSelectionChanged;

        _ready = true;
        Loaded += (_, _) => RefreshPlot();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshPlot();
    private void OnPlotRangeChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _days = PlotRange7d.IsChecked  == true ? 7
              : PlotRange14d.IsChecked == true ? 14
              : PlotRange30d.IsChecked == true ? 30
              : 0;
        RefreshPlot();
    }

    private void OnViewChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _rollingWindow = ViewAvg1h.IsChecked  == true ? TimeSpan.FromHours(1)
                       : ViewAvg6h.IsChecked  == true ? TimeSpan.FromHours(6)
                       : ViewAvg24h.IsChecked == true ? TimeSpan.FromHours(24)
                       : TimeSpan.Zero;
        RefreshPlot();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshPlot();

    private void RefreshPlot()
    {
        if (!_ready) return;
        var selectedNodes = NodeListBox.SelectedItems.OfType<ListBoxItem>()
                                       .Select(i => (uint)(i.Tag ?? 0u))
                                       .Where(id => id != 0)
                                       .ToArray();

        var selectedMetrics = MetricListBox.SelectedItems.OfType<ListBoxItem>()
                                           .Select(i => i.Tag as string ?? "snr")
                                           .ToArray();

        if (selectedNodes.Length == 0 || selectedMetrics.Length == 0)
        {
            StatusText.Text = Loc("StrPlotSelectHint");
            Plot.Model      = null;
            return;
        }

        try
        {
            // Chart chrome in the colours of the scheme; the series are data colours
            var ground   = Theme.Color(Theme.Bg);
            var oxyText  = Theme.Oxy(Theme.TextMuted);
            var oxyLine  = Theme.Oxy(Theme.BorderStrong);
            var oxyGrid  = Theme.Oxy(Theme.Overlay);

            var model = new PlotModel
            {
                Background          = OxyColors.Transparent,
                PlotAreaBorderColor = oxyLine,
            };
            model.Legends.Add(new Legend
            {
                LegendPosition   = LegendPosition.TopLeft,
                LegendBackground = Theme.Oxy(Theme.Glass),
                LegendTextColor  = Theme.Oxy(Theme.Text),
            });

            // X axis: time
            model.Axes.Add(new DateTimeAxis
            {
                Position   = AxisPosition.Bottom,
                StringFormat = "dd.MM HH:mm",
                MajorGridlineStyle = LineStyle.Dot,
                MajorGridlineColor = oxyGrid,
                TextColor  = oxyText,
                TicklineColor = oxyLine,
            });

            // Keep track of unique axis keys per metric type
            var yAxes = new Dictionary<string, string>(); // metric → axisKey
            int colorIndex = 0;

            foreach (var metric in selectedMetrics)
            {
                string yUnit = metric switch
                {
                    "snr"          => "dB",
                    "rssi"         => "dBm",
                    "battery"      => "%",
                    "voltage"      => "V",
                    "channel_util" => "%",
                    "air_tx_util"  => "%",
                    "hop_count"    => "",
                    "noise_floor"  => "dBm",
                    "rx_pph" or "tx_pph" => Loc("StrUnitPacketsPerHour"),
                    _ when EnvironmentMetricInfo.ByKey(metric) is { } env => env.Unit,
                    _              => "",
                };
                string axisKey = metric switch
                {
                    "rssi" or "noise_floor" => "rssi",
                    "battery" or "channel_util" or "air_tx_util" => "pct",
                    "voltage"      => "volt",
                    "hop_count"    => "hops",
                    "snr"          => "db",
                    "rx_pph" or "tx_pph" => "pph",
                    // a sensor value shares an axis only with values of the same unit
                    _ when EnvironmentMetricInfo.ByKey(metric) is { } env => "env:" + env.Unit,
                    _              => "db",
                };

                if (!yAxes.ContainsKey(axisKey))
                {
                    model.Axes.Add(new LinearAxis
                    {
                        Key      = axisKey,
                        Position = yAxes.Count % 2 == 0 ? AxisPosition.Left : AxisPosition.Right,
                        Title    = yUnit,
                        MajorGridlineStyle = LineStyle.Dot,
                        MajorGridlineColor = oxyGrid,
                        TextColor    = oxyText,
                        TicklineColor = oxyLine,
                        TitleColor   = oxyText,
                    });
                    yAxes[axisKey] = axisKey;
                }

                string metricLabel = metric switch
                {
                    "snr"          => "SNR",
                    "rssi"         => "RSSI",
                    "battery"      => Application.Current?.Resources["StrPlotMetricBattery"] as string ?? "Battery",
                    "voltage"      => Application.Current?.Resources["StrPlotMetricVoltage"] as string ?? "Voltage",
                    "channel_util" => "Ch-Util",
                    "air_tx_util"  => "Air-TX",
                    "hop_count"    => "Hops",
                    _ when _extraTitles.TryGetValue(metric, out var extra) => extra,
                    _              => metric,
                };

                var points = _db.GetTimeSeries(selectedNodes, metric, _days);
                if (_rollingWindow > TimeSpan.Zero)
                    points = TelemetryDatabaseService.RollingAverage(points, _rollingWindow);

                foreach (var nodeId in selectedNodes)
                {
                    var nodePoints = points.Where(p => p.NodeId == nodeId)
                                          .OrderBy(p => p.Timestamp)
                                          .ToList();
                    if (nodePoints.Count == 0) continue;

                    _nodeNames.TryGetValue(nodeId, out var nodeName);
                    string seriesTitle = selectedNodes.Length == 1
                        ? metricLabel
                        : $"{nodeName ?? $"!{nodeId:x8}"} – {metricLabel}";

                    var color = Theme.Oxy(DataColors.ChartSeriesOn(ground, colorIndex));
                    colorIndex++;

                    var series = new LineSeries
                    {
                        Title          = seriesTitle,
                        Color          = color,
                        StrokeThickness = 1.5,
                        MarkerType     = nodePoints.Count < 100 ? MarkerType.Circle : MarkerType.None,
                        MarkerSize     = 3,
                        YAxisKey       = axisKey,
                    };

                    foreach (var pt in nodePoints)
                        series.Points.Add(DateTimeAxis.CreateDataPoint(pt.Timestamp, pt.Value));

                    model.Series.Add(series);
                }
            }

            Plot.Model  = model;
            int totalPts = model.Series.OfType<LineSeries>().Sum(s => s.Points.Count);
            string noDataHint = model.Series.Count == 0 ? Loc("StrPlotNoDbEntries") : "";
            StatusText.Text = string.Format(Loc("StrPlotStatus"), selectedNodes.Length, selectedMetrics.Length, model.Series.Count, totalPts, noDataHint);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(Loc("StrErrorDetail"), ex.Message);
        }
    }

    private void ExportPng_Click(object sender, RoutedEventArgs e)
    {
        if (Plot.Model == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title      = Loc("StrPlotSaveTitle"),
            Filter     = Loc("StrPlotPngFilter"),
            DefaultExt = ".png",
            FileName   = $"telemetry_{DateTime.Now:yyyyMMdd_HHmm}.png",
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                var exporter = new OxyPlot.Wpf.PngExporter { Width = 1200, Height = 700 };
                using var stream = File.Create(dlg.FileName);
                exporter.Export(Plot.Model, stream);
                StatusText.Text = string.Format(Loc("StrPlotSaved"), dlg.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(Loc("StrPlotExportFailed"), ex.Message), Loc("StrError"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
