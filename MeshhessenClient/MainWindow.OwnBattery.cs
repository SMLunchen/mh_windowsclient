using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MeshhessenClient.Models;

namespace MeshhessenClient;

/// <summary>Header indicator next to the connection status: battery of the node we are connected to, from its
/// own device metrics (NodeDB row at connect, then every telemetry packet the node hands to the client).</summary>
public partial class MainWindow
{
    private void UpdateOwnBatteryIndicator(NodeInfo own)
    {
        if (OwnBatteryText == null) return;
        var text = BatteryDisplay.HeaderText(own.BatteryValue, own.BatteryVoltage);
        if (text.Length == 0)
        {
            // Nothing reported yet — keep whatever is shown (a NodeInfo without metrics must not blank it).
            return;
        }

        OwnBatteryText.Text = text;
        var warn = BatteryDisplay.WarnColorHex(own.BatteryValue);
        if (warn.Length > 0)
            OwnBatteryText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(warn));
        else
            OwnBatteryText.ClearValue(TextBlock.ForegroundProperty);

        var lines = new List<string>();
        if (BatteryDisplay.IsPowered(own.BatteryValue))
            lines.Add(Loc("StrOwnBatteryPowered"));
        else if (own.BatteryValue.HasValue)
            lines.Add(string.Format(Loc("StrOwnBatteryLevel"), own.BatteryValue.Value.ToString("F0")));
        if (own.BatteryVoltage is > 0f)
            lines.Add(string.Format(Loc("StrOwnBatteryVoltage"), own.BatteryVoltage.Value.ToString("F2")));
        // On the plug the firmware reports no level (issue #132): the voltage is all there is, with a level
        // estimated from it and named as an estimate.
        if (BatteryDisplay.IsPowered(own.BatteryValue) && BatteryDisplay.EstimatePercent(own.BatteryVoltage) is { } estimate)
            lines.Add(string.Format(Loc("StrOwnBatteryEstimate"), estimate));
        OwnBatteryToolTipText.Text = string.Join("\n", lines);
        OwnBatteryText.Visibility = Visibility.Visible;
    }

    private void HideOwnBatteryIndicator()
    {
        if (OwnBatteryText == null) return;
        OwnBatteryText.Visibility = Visibility.Collapsed;
        OwnBatteryText.Text = string.Empty;
    }
}
