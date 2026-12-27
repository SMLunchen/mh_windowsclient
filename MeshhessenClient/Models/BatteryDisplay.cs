namespace MeshhessenClient.Models;

/// <summary>
/// Battery wording shared by the header indicator and the node views. The firmware reports
/// <c>battery_level</c> 0–100 for a battery and 101 for "externally powered or no battery at all"
/// (MAGIC_USB_BATTERY_LEVEL), so anything above 100 is a plug, not a percentage.
/// </summary>
public static class BatteryDisplay
{
    public static bool IsPowered(float? level) => level is > 100f;

    /// <summary>Compact header text: "🔌", "🔋 87 %", or "🔋 3.98 V" when only the voltage is known; empty
    /// when the node has reported neither.</summary>
    public static string HeaderText(float? level, float? voltage)
    {
        if (IsPowered(level)) return "🔌";
        if (level.HasValue) return $"🔋 {level.Value:F0} %";
        if (voltage is > 0f) return $"🔋 {voltage.Value:F2} V";
        return string.Empty;
    }

    /// <summary>Warning colour for a battery that runs low: amber below 50 %, red below 20 %; empty (default
    /// text colour) otherwise — including external power.</summary>
    public static string WarnColorHex(float? level) => level switch
    {
        null or > 100f => string.Empty,
        < 20f          => Services.DataColors.ScaleBad,
        < 50f          => Services.DataColors.ScaleMiddle,
        _              => string.Empty,
    };
}
