namespace MeshhessenClient.Models;

/// <summary>
/// Battery wording shared by the header indicator and the node views. The firmware reports
/// <c>battery_level</c> 0–100 for a battery and 101 for "charging, externally powered or no battery at all"
/// (MAGIC_USB_BATTERY_LEVEL, DeviceTelemetry.cpp), so anything above 100 is a plug, not a percentage. In
/// that state the voltage is the only thing the node still measures (issue #132): it is shown next to the
/// plug, and <see cref="EstimatePercent"/> turns it into a rough level.
/// </summary>
public static class BatteryDisplay
{
    public static bool IsPowered(float? level) => level is > 100f;

    /// <summary>A reported level that is a real percentage (0–100), not the plug marker.</summary>
    public static bool IsPercent(float? level) => level is >= 0f and <= 100f;

    /// <summary>Compact header text: "🔌 4.05 V" (plug, with the voltage when the node reports one),
    /// "🔋 87 %", or "🔋 3.98 V" when only the voltage is known; empty when the node has reported neither.</summary>
    public static string HeaderText(float? level, float? voltage)
    {
        if (IsPowered(level)) return voltage is > 0f ? $"🔌 {voltage.Value:F2} V" : "🔌";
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

    // Open-circuit voltage of one Li-ion cell at 100 %, 90 % … 0 %, in millivolts: the firmware's default
    // table (OCV_ARRAY in power.h). Boards with another cell chemistry or their own table differ.
    private static readonly int[] OcvMilliVolts = { 4190, 4050, 3990, 3890, 3800, 3720, 3630, 3530, 3420, 3300, 3100 };

    /// <summary>Rough battery level from the voltage, the way the firmware computes it for a single Li-ion
    /// cell (table interpolation, Power.cpp). An estimate only: while a charger is connected the voltage is
    /// higher than the cell's own, and a board without a battery may still report a voltage. Null outside
    /// the range of one cell (below 2.6 V the firmware itself assumes there is no battery; above 4.35 V it
    /// is a pack of several cells or no cell at all).</summary>
    public static int? EstimatePercent(float? voltage)
    {
        if (voltage is not (>= 2.6f and <= 4.35f)) return null;
        double mv = voltage.Value * 1000.0;
        int steps = OcvMilliVolts.Length - 1;
        for (int i = 0; i < OcvMilliVolts.Length; i++)
        {
            if (OcvMilliVolts[i] > mv) continue;
            if (i == 0) return 100;
            double soc = 100.0 / steps * (steps - i + (mv - OcvMilliVolts[i]) / (OcvMilliVolts[i - 1] - OcvMilliVolts[i]));
            return (int)Math.Round(Math.Clamp(soc, 0, 100));
        }
        return 0;
    }
}
