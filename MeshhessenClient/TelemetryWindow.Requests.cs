// Telemetry window: the "Messwerte" tab (sensor values of every Telemetry variant, issue #129) and the
// request buttons of all tabs, which ask the node for its current values and wait for the answer.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MeshhessenClient.Services;

namespace MeshhessenClient;

public partial class TelemetryWindow
{
    /// <summary>Sends an info request to this window's node: request type (name of
    /// <see cref="MeshtasticProtocolService.InfoRequestType"/>) and its label for the status bar.
    /// Returns whether the request went out. Set by the main window; without it the buttons stay hidden.</summary>
    public Func<string, string, Task<bool>>? RequestInfo { get; set; }

    /// <summary>How long a request button waits for the node's answer before it gives up. A reply over
    /// several hops takes a while, and the firmware throttles some answers.</summary>
    public const int ReplyWaitSeconds = 90;

    /// <summary>The firmware takes one telemetry packet from the client every ten seconds and refuses the
    /// next with RATE_LIMIT_EXCEEDED (PhoneAPI.cpp), whichever node it is for. The telemetry buttons of
    /// this window therefore pause together after each request. A little more than the limit, so a
    /// request sent the moment the pause ends is not the one that is refused.</summary>
    public const int TelemetryGapSeconds = 11;

    /// <summary>Request types that are Telemetry packets and share the firmware's limit. The neighbour
    /// table travels on a port of its own.</summary>
    public static bool SharesTelemetryLimit(string requestTag) => requestTag != "NeighborInfo";

    private DateTime _telemetryHoldUntil = DateTime.MinValue;

    private sealed class RequestBar
    {
        public required Button Button { get; init; }
        public required TextBlock Status { get; init; }
        public required string Tag { get; init; }
        public required string LabelKey { get; init; }
        public required Func<DateTime?> Newest { get; init; }
        public DateTime? Baseline;
        public DateTime Deadline;
        public bool Waiting;
    }

    private sealed class SensorGroupView
    {
        public required EnvMetricGroup Group { get; init; }
        public required StackPanel Root { get; init; }
        public required StackPanel Content { get; init; }
        public bool Requestable;
    }

    private readonly List<RequestBar> _requestBars = new();
    private readonly List<SensorGroupView> _sensorGroups = new();
    private DispatcherTimer? _replyTimer;

    // Order of the groups on the tab, with the request that refreshes each (null = the firmware has none).
    private static readonly (EnvMetricGroup Group, string TitleKey, string? Tag, string? LabelKey)[] SensorGroupOrder =
    {
        (EnvMetricGroup.Environment, "StrTelGrpEnvironment", "EnvironmentMetrics", "StrReqEnvMetrics"),
        (EnvMetricGroup.AirQuality,  "StrTelGrpAirQuality",  "AirQualityMetrics",  "StrReqAirQuality"),
        (EnvMetricGroup.SoilWater,   "StrTelGrpSoilWater",   null,                 null),
        (EnvMetricGroup.Power,       "StrTelGrpPower",       "PowerMetrics",       "StrReqPowerMetrics"),
        (EnvMetricGroup.Health,      "StrTelGrpHealth",      null,                 null),
        (EnvMetricGroup.Host,        "StrTelGrpHost",        "HostMetrics",        "StrReqHostMetrics"),
    };

    /// <summary>Builds the request bars of the fixed tabs and the frame of the sensor tab. Called once,
    /// when the window is loaded: the main window has set <see cref="RequestInfo"/> by then.</summary>
    private void BuildRequestUi()
    {
        uint id = _node.NodeId;
        DateTime? Later(DateTime? a, DateTime? b) => a == null ? b : b == null ? a : (a > b ? a : b);

        // Signal: like the Android app, "signal quality" asks for the node's LocalStats. Any packet that
        // comes back is a new signal reading, so both tables count as an answer.
        AddRequestBar(SignalRequestBar, "LocalStats", "StrReqLocalStats",
            () => Later(_db.GetNewestTelemetryTime(id, "packet_rx"), _db.GetNewestTelemetryTime(id, "local_stats")));
        AddRequestBar(PowerRequestBar, "DeviceMetrics", "StrReqDeviceMetrics",
            () => _db.GetNewestTelemetryTime(id, "device_telemetry"));
        AddRequestBar(AirtimeRequestBar, "DeviceMetrics", "StrReqDeviceMetrics",
            () => _db.GetNewestTelemetryTime(id, "device_telemetry"));
        AddRequestBar(RoutingRequestBar, "LocalStats", "StrReqLocalStats",
            () => _db.GetNewestTelemetryTime(id, "local_stats"));
        AddRequestBar(NeighborRequestBar, "NeighborInfo", "StrReqNeighborInfo",
            () => _db.GetNewestTelemetryTime(id, "neighborinfo"));

        var hint = new TextBlock
        {
            FontSize = 11, FontStyle = FontStyles.Italic, Opacity = 0.6, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        };
        hint.SetResourceReference(TextBlock.TextProperty, "StrTelSensorsHint");
        SensorsPanel.Children.Add(hint);

        foreach (var (group, titleKey, tag, labelKey) in SensorGroupOrder)
        {
            var root = new StackPanel();
            var title = new TextBlock { Style = (Style)FindResource("SectionHeader") };
            title.SetResourceReference(TextBlock.TextProperty, titleKey);
            root.Children.Add(title);

            bool requestable = tag != null && RequestInfo != null;
            if (requestable)
            {
                var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
                root.Children.Add(bar);
                var g = group;
                AddRequestBar(bar, tag!, labelKey!, () => NewestOfGroup(g));
            }

            var content = new StackPanel();
            root.Children.Add(content);
            SensorsPanel.Children.Add(root);
            _sensorGroups.Add(new SensorGroupView { Group = group, Root = root, Content = content, Requestable = requestable });
        }
    }

    private DateTime? NewestOfGroup(EnvMetricGroup group)
    {
        DateTime? newest = null;
        foreach (var s in _db.GetSensorSummary(_node.NodeId, 0))
            if (s.Metric.Group == group && (newest == null || s.LatestAt > newest)) newest = s.LatestAt;
        return newest;
    }

    private void AddRequestBar(Panel host, string tag, string labelKey, Func<DateTime?> newest)
    {
        if (RequestInfo == null) { host.Visibility = Visibility.Collapsed; return; }

        var button = new Button { Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 10, 0), FontSize = 12 };
        button.SetResourceReference(ContentControl.ContentProperty, "StrTelRequestNow");
        button.ToolTip = string.Format(Loc("StrTelRequestTip"), Loc(labelKey));
        var status = new TextBlock
        {
            FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520,
        };
        var bar = new RequestBar { Button = button, Status = status, Tag = tag, LabelKey = labelKey, Newest = newest };
        button.Click += async (_, _) => await SendRequestAsync(bar);
        host.Children.Add(button);
        host.Children.Add(status);
        _requestBars.Add(bar);
    }

    private async Task SendRequestAsync(RequestBar bar)
    {
        if (RequestInfo == null || bar.Waiting) return;
        // Tabs that ask for the same thing wait together: one request on the air, not two.
        var same = _requestBars.Where(b => b.Tag == bar.Tag).ToList();
        if (same.Any(b => b.Waiting)) return;
        if (SharesTelemetryLimit(bar.Tag) && DateTime.Now < _telemetryHoldUntil) return;

        foreach (var b in same) b.Button.IsEnabled = false;
        bool sent;
        try { sent = await RequestInfo(bar.Tag, Loc(bar.LabelKey)); }
        catch { sent = false; }

        if (!sent)
        {
            foreach (var b in same) b.Status.Text = Loc("StrTelReqNotSent");
            UpdateRequestButtons();
            return;
        }

        var now = DateTime.Now;
        if (SharesTelemetryLimit(bar.Tag)) _telemetryHoldUntil = now.AddSeconds(TelemetryGapSeconds);
        foreach (var b in same)
        {
            try { b.Baseline = b.Newest(); } catch { b.Baseline = null; }
            b.Deadline = now.AddSeconds(ReplyWaitSeconds);
            b.Waiting = true;
            b.Status.Text = string.Format(Loc("StrTelReqWaiting"), now);
        }

        if (_replyTimer == null)
        {
            _replyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _replyTimer.Tick += (_, _) => CheckReplies();
            Closed += (_, _) => _replyTimer.Stop();
        }
        _replyTimer.Start();
        UpdateRequestButtons();
    }

    /// <summary>A button can be pressed when its own request is not under way and, for a telemetry request,
    /// the firmware's pause after the last one is over. The other telemetry buttons say why they wait.</summary>
    private void UpdateRequestButtons()
    {
        bool hold = DateTime.Now < _telemetryHoldUntil;
        string holdText = string.Format(Loc("StrTelReqHold"), TelemetryGapSeconds - 1);
        foreach (var b in _requestBars)
        {
            bool held = hold && SharesTelemetryLimit(b.Tag);
            b.Button.IsEnabled = !b.Waiting && !held;
            if (held && !b.Waiting && b.Status.Text.Length == 0) b.Status.Text = holdText;
            else if (!held && b.Status.Text == holdText) b.Status.Text = "";
        }
    }

    /// <summary>The node or the mesh refused a request of this window with a routing NAK (the main window
    /// passes it on): say why instead of waiting for an answer that will not come.</summary>
    public void NoteRequestRefused(string requestTag, string reason)
    {
        foreach (var bar in _requestBars.Where(b => b.Waiting && b.Tag == requestTag))
        {
            bar.Waiting = false;
            bar.Status.Text = string.Format(Loc("StrTelReqRefused"), reason);
        }
        UpdateRequestButtons();
    }

    /// <summary>Has a request been answered? An answer is a stored row newer than the newest one at the
    /// time of the request.</summary>
    public static bool IsAnswered(DateTime? baseline, DateTime? newest) =>
        newest != null && (baseline == null || newest > baseline);

    private void CheckReplies()
    {
        bool refreshed = false;
        foreach (var bar in _requestBars.Where(b => b.Waiting).ToList())
        {
            DateTime? newest;
            try { newest = bar.Newest(); } catch { continue; }

            if (IsAnswered(bar.Baseline, newest))
            {
                bar.Waiting = false;
                bar.Status.Text = string.Format(Loc("StrTelReqAnswered"), newest!.Value);
                if (!refreshed) { Refresh(); refreshed = true; }
            }
            else if (DateTime.Now >= bar.Deadline)
            {
                bar.Waiting = false;
                bar.Status.Text = string.Format(Loc("StrTelReqNoAnswer"), ReplyWaitSeconds);
            }
        }
        UpdateRequestButtons();
        if (!_requestBars.Any(b => b.Waiting) && DateTime.Now >= _telemetryHoldUntil) _replyTimer?.Stop();
    }

    // ── Sensor tab ────────────────────────────────────────────────────────────

    /// <summary>One line of the sensor table, ready to show.</summary>
    public sealed record SensorRow(string Label, string Latest, string At, string Min, string Max, string Avg);

    /// <summary>Lines of one group. The dew point follows temperature and humidity when both are current
    /// together; an average wind direction would be a number without a meaning and is left out.</summary>
    public static List<SensorRow> SensorRows(IEnumerable<TelemetryDatabaseService.SensorSummary> values,
        EnvMetricGroup group, Func<string, string> loc)
    {
        var rows = new List<SensorRow>();
        var mine = values.Where(v => v.Metric.Group == group).ToList();
        foreach (var v in mine)
        {
            string F(double x) => EnvironmentMetricInfo.Format(v.Metric.Key, x);
            bool spread = v.Count > 1;
            rows.Add(new SensorRow(loc(v.Metric.LabelKey), F(v.Latest), v.LatestAt.ToString("dd.MM. HH:mm"),
                spread ? F(v.Min) : "–", spread ? F(v.Max) : "–",
                spread && v.Metric.Key != "wind_direction" ? F(v.Avg) : "–"));
        }

        if (group == EnvMetricGroup.Environment)
        {
            var t = mine.FirstOrDefault(v => v.Metric.Key == "temperature");
            var h = mine.FirstOrDefault(v => v.Metric.Key == "humidity");
            if (t != null && h != null && (t.LatestAt - h.LatestAt).Duration() <= TimeSpan.FromHours(1)
                && EnvironmentMetricInfo.DewPoint(t.Latest, h.Latest) is { } dew)
            {
                var older = t.LatestAt < h.LatestAt ? t.LatestAt : h.LatestAt;
                int at = rows.FindIndex(r => r.Label == loc(h.Metric.LabelKey)) + 1;
                rows.Insert(at, new SensorRow(loc("StrEnvDewPoint"), EnvironmentMetricInfo.Format("temperature", dew),
                    older.ToString("dd.MM. HH:mm"), "–", "–", "–"));
            }
        }
        return rows;
    }

    private void RefreshSensors()
    {
        if (_sensorGroups.Count == 0) return;
        var values = _db.GetSensorSummary(_node.NodeId, _days);
        foreach (var view in _sensorGroups)
        {
            var rows = SensorRows(values, view.Group, Loc);
            view.Content.Children.Clear();
            // A group the node never reported and that cannot be asked for is not worth a heading.
            view.Root.Visibility = rows.Count > 0 || view.Requestable ? Visibility.Visible : Visibility.Collapsed;
            if (rows.Count == 0)
            {
                var none = new TextBlock { Style = (Style)FindResource("StatLabel"), Margin = new Thickness(0, 2, 0, 4) };
                none.SetResourceReference(TextBlock.TextProperty, "StrTelSensorNone");
                view.Content.Children.Add(none);
                continue;
            }
            view.Content.Children.Add(BuildSensorGrid(rows));

            // One small chart per metric the node really sent in the period (TelemetryWindow.Current.cs)
            var charts = BuildCharts(SensorTrendSpecs(values, view.Group, Loc), fixedWidth: true);
            if (charts.Count > 0)
            {
                var wrap = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
                foreach (var chart in charts) wrap.Children.Add(chart);
                view.Content.Children.Add(wrap);
            }
        }
    }

    private Grid BuildSensorGrid(List<SensorRow> rows)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        foreach (double w in new[] { 190.0, 120, 110, 100, 100, 100 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        var label = (Style)FindResource("StatLabel");
        var value = (Style)FindResource("StatValue");

        void Cell(int row, int col, string text, Style style, string? resourceKey = null)
        {
            var tb = new TextBlock { Style = style, Text = text, Margin = new Thickness(0, 0, 8, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            if (resourceKey != null) tb.SetResourceReference(TextBlock.TextProperty, resourceKey);
            if (col == 0) tb.ToolTip = text;
            Grid.SetRow(tb, row); Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        string[] heads = { "StrTelSensorCurrent", "StrTelSensorAt", "StrTelSensorMin", "StrTelSensorMax", "StrTelSensorAvg" };
        for (int c = 0; c < heads.Length; c++) Cell(0, c + 1, "", label, heads[c]);

        for (int i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
            var r = rows[i];
            Cell(i + 1, 0, r.Label, label);
            Cell(i + 1, 1, r.Latest, value);
            Cell(i + 1, 2, r.At, label);
            Cell(i + 1, 3, r.Min, label);
            Cell(i + 1, 4, r.Max, label);
            Cell(i + 1, 5, r.Avg, label);
        }
        return grid;
    }
}
