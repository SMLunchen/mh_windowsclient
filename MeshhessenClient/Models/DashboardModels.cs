using System.Text.Json.Serialization;

namespace MeshhessenClient.Models;

public record DashboardWidget(
    string Id,
    string Type,        // "line","area","bar","gauge","heatmap","scatter","stat","ranking","multistat","meshhealth","histogram","candlestick","stateline","clock"
    string Metric,      // "snr","rssi","battery","voltage","channel_util","air_tx_util","temperature","humidity","pressure","packet_count"
    List<uint> NodeIds,
    int Days,
    string Title,
    double Width  = 420,
    double Height = 300,
    double Threshold = double.NaN,   // legacy single threshold — migrated to AlarmHigh on load
    bool ShowMovingAverage = false,  // MA overlay on line/area charts
    // Grafana-style zones (NaN = disabled). Configured in the widget editor; they color
    // gauges/stats/charts and fire Windows toasts on zone transitions.
    double WarnLow   = double.NaN,
    double WarnHigh  = double.NaN,
    double AlarmLow  = double.NaN,
    double AlarmHigh = double.NaN
)
{
    [JsonIgnore] public bool HasAlarmLevels =>
        !double.IsNaN(WarnLow) || !double.IsNaN(WarnHigh) ||
        !double.IsNaN(AlarmLow) || !double.IsNaN(AlarmHigh);
}

/// <summary>Zone of a value relative to a widget's warn/alarm levels. Order doubles as
/// severity: higher = worse (Ok &lt; Warn &lt; Alarm).</summary>
public enum AlarmZone { Ok = 0, WarnLow = 1, WarnHigh = 2, AlarmLow = 3, AlarmHigh = 4 }

public static class DashboardAlarms
{
    /// <summary>Classify a value: alarm bounds win over warn bounds; bounds are inclusive.</summary>
    public static AlarmZone Classify(double value, double warnLow, double warnHigh,
        double alarmLow, double alarmHigh)
    {
        if (double.IsNaN(value)) return AlarmZone.Ok;
        if (!double.IsNaN(alarmLow)  && value <= alarmLow)  return AlarmZone.AlarmLow;
        if (!double.IsNaN(alarmHigh) && value >= alarmHigh) return AlarmZone.AlarmHigh;
        if (!double.IsNaN(warnLow)   && value <= warnLow)   return AlarmZone.WarnLow;
        if (!double.IsNaN(warnHigh)  && value >= warnHigh)  return AlarmZone.WarnHigh;
        return AlarmZone.Ok;
    }

    public static AlarmZone Classify(DashboardWidget w, double value) =>
        Classify(value, w.WarnLow, w.WarnHigh, w.AlarmLow, w.AlarmHigh);

    public static bool IsAlarm(AlarmZone z) => z is AlarmZone.AlarmLow or AlarmZone.AlarmHigh;
    public static bool IsWarn(AlarmZone z)  => z is AlarmZone.WarnLow  or AlarmZone.WarnHigh;

    /// <summary>Migrate the legacy single Threshold (acted as a high alarm) into AlarmHigh.</summary>
    public static DashboardWidget Migrate(DashboardWidget w) =>
        !double.IsNaN(w.Threshold) && !w.HasAlarmLevels
            ? w with { AlarmHigh = w.Threshold, Threshold = double.NaN }
            : w;
}

public record Dashboard(
    string Name,
    List<DashboardWidget> Widgets
);

public class DashboardStore
{
    [JsonPropertyName("dashboards")]
    public List<Dashboard> Dashboards { get; set; } = new();

    /// <summary>Auto-refresh interval in seconds (0 = off). Persisted so the
    /// dashboard reopens with the user's last choice instead of resetting to 30 s.</summary>
    [JsonPropertyName("refreshSeconds")]
    public int RefreshSeconds { get; set; } = 30;

    // Window placement + last active dashboard, restored on reopen (NaN = never saved)
    [JsonPropertyName("windowWidth")]   public double  WindowWidth  { get; set; } = double.NaN;
    [JsonPropertyName("windowHeight")]  public double  WindowHeight { get; set; } = double.NaN;
    [JsonPropertyName("windowLeft")]    public double  WindowLeft   { get; set; } = double.NaN;
    [JsonPropertyName("windowTop")]     public double  WindowTop    { get; set; } = double.NaN;
    [JsonPropertyName("windowMax")]     public bool    WindowMaximized { get; set; }
    [JsonPropertyName("lastDashboard")] public string? LastDashboard   { get; set; }

    /// <summary>A node moved to a new node number (FW 2.8: number = crc32(public key)): replace the old
    /// number in every widget of a dashboards.json text. Works on the JSON tree, so the rest of the file
    /// passes through untouched. Returns the new text, or null when no widget referenced the node.</summary>
    public static string? RemapNodeInJson(string json, uint oldId, uint newId)
    {
        if (oldId == 0 || newId == 0 || oldId == newId || string.IsNullOrWhiteSpace(json)) return null;
        var root = System.Text.Json.Nodes.JsonNode.Parse(json);
        if (root?["dashboards"] is not System.Text.Json.Nodes.JsonArray dashboards) return null;

        bool changed = false;
        foreach (var dashboard in dashboards)
        {
            if (dashboard?["Widgets"] is not System.Text.Json.Nodes.JsonArray widgets) continue;
            foreach (var widget in widgets)
            {
                if (widget?["NodeIds"] is not System.Text.Json.Nodes.JsonArray ids) continue;
                var numbers = ids.Select(n => n is null ? 0u : n.GetValue<uint>()).ToList();
                if (!numbers.Contains(oldId)) continue;
                var remapped = numbers.Select(n => n == oldId ? newId : n).Distinct().ToList();
                ids.Clear();
                foreach (var n in remapped) ids.Add(n);
                changed = true;
            }
        }
        // A hand-built options object needs its resolver named, or writing the values added above throws.
        return changed
            ? root.ToJsonString(new System.Text.Json.JsonSerializerOptions
              {
                  WriteIndented = true,
                  TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
              })
            : null;
    }
}
