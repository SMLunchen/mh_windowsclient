using MeshhessenClient.Models;

namespace MeshhessenClient.Services;

/// <summary>The tooltip texts behind the "Net:" LEDs and the mesh health score, shared by the status
/// strip of the main window and the dashboard widget. A part without data is named as such instead of
/// showing a zero.</summary>
public static class MeshHealthText
{
    /// <summary>Quality of the radio links and share of changed paths, two lines.</summary>
    public static List<string> PathLines(int samples, float medianSnr, float marginDb, float snrLimitDb,
        int changes, int comparisons, Func<string, string> loc)
    {
        var lines = new List<string>
        {
            samples > 0
                ? string.Format(loc("StrPathLinks"), medianSnr, marginDb, snrLimitDb, samples)
                : loc("StrPathNoSnr"),
            comparisons > 0
                ? string.Format(loc("StrPathChanges"), changes, comparisons, 100f * changes / comparisons)
                : loc("StrPathChangesUnknown"),
        };
        return lines;
    }

    /// <summary>Tooltip of the path LED.</summary>
    public static string Path(SignalAnalysisResult analysis, float snrLimitDb, Func<string, string> loc) =>
        analysis.PathLed == LedState.NoData
            ? loc("StrMeshSumNoTraceroute")
            : string.Join("\n", PathLines(analysis.HopSamples, analysis.HopMedianSnr, analysis.HopMarginDb, snrLimitDb,
                                          analysis.RouteChanges, analysis.RouteComparisons, loc));

    /// <summary>What the own radio reports, one line per reading that exists.</summary>
    public static List<string> RadioLines(RadioHealth? radio, Func<string, string> loc)
    {
        var lines = new List<string>();
        if (radio == null) return lines;

        if (radio.BadSharePercent is float bad)
            lines.Add(string.Format(loc("StrRadioBad"), bad, radio.PacketsRx));
        if (radio.NoiseFloorNow is float noise)
            lines.Add(radio.NoiseFloorBaseline is float usual
                ? string.Format(loc("StrRadioNoise"), noise, noise - usual, usual)
                : string.Format(loc("StrRadioNoiseNoBase"), noise));
        if (radio.DupeSharePercent is float dupes)
            lines.Add(string.Format(loc("StrRadioDupes"), dupes));
        if (radio.RelayCanceledSharePercent is float canceled)
            lines.Add(string.Format(loc("StrRadioRelayCanceled"), canceled));
        if (radio.TxDropped > 0)
            lines.Add(string.Format(loc("StrRadioTxDropped"), radio.TxDropped));
        if (radio.AirUtilTx is float air)
            lines.Add(radio.DutyShare.HasValue
                ? string.Format(loc("StrRadioDuty"), air, radio.DutyCyclePercent)
                : string.Format(loc("StrRadioAirNoLimit"), air));
        return lines;
    }

    /// <summary>Tooltip of the radio LED.</summary>
    public static string Radio(RadioHealth? radio, Func<string, string> loc)
    {
        var lines = RadioLines(radio, loc);
        return lines.Count == 0 ? loc("StrRadioNoData") : string.Join("\n", lines);
    }

    /// <summary>The line that says why the long-term SNR is falling.</summary>
    public static string AntennaCause(SignalAnalysisResult analysis, Func<string, string> loc) => analysis.AntennaCause switch
    {
        SnrLossCause.Interference => string.Format(loc("StrLedAntennaCauseInterference"), analysis.Radio?.NoiseSlopePerDay ?? 0f),
        SnrLossCause.OwnSide      => loc("StrLedAntennaCauseOwnSide"),
        _                         => loc("StrLedAntennaCauseUnknown"),
    };

    /// <summary>Tooltip of the mesh health score.</summary>
    /// <param name="health">The score with its parts.</param>
    /// <param name="loc">Lookup of a string resource by key.</param>
    public static string Summary(MeshHealthScore health, Func<string, string> loc)
    {
        var lines = new List<string> { ScoreLine(health, loc) };
        if (health.State != LedState.NoData && health.MissingParts.Count > 0)
            lines.Add(string.Format(loc("StrMeshSumMissing"), string.Join(", ", health.MissingParts.Select(loc))));

        if (health.PathKnown)
            lines.AddRange(PathLines(health.PathSamples, health.PathMedianSnr, health.PathMarginDb, health.SnrLimitDb,
                                     health.RouteChanges, health.RouteComparisons, loc));
        else
            lines.Add(loc("StrMeshSumNoTraceroute"));

        // The baseline of the period we are in: by night the day baseline is not the yardstick.
        string period   = loc(health.IsDay ? "StrTelDayLabel" : "StrTelNightLabel");
        float  baseline = health.IsDay ? health.DayRxPerHour : health.NightRxPerHour;
        if (health.RxKnown)
        {
            lines.Add(string.Format(loc("StrMeshSumRxBaseline"), period, baseline));
            lines.Add(string.Format(loc("StrMeshSumRxCurrent"), health.CurrentRxPerHour, (int)(health.RxScore * 100)));
        }
        else
        {
            lines.Add(loc("StrMeshSumRxUnknown"));
        }

        if (health.ChannelUtilKnown)
        {
            lines.Add(string.Format(loc("StrMeshSumChanUtil"), health.ChannelUtilization)
                      + " " + string.Format(loc("StrMeshSumChanUtilNodes"), health.ChannelUtilNodeCount));
            if (!string.IsNullOrEmpty(health.ChannelUtilDetail))
                lines.Add("  " + health.ChannelUtilDetail);
        }
        else
        {
            lines.Add(loc("StrMeshSumChanUtilUnknown"));
        }

        var radio = RadioLines(health.Radio, loc);
        if (radio.Count > 0) lines.AddRange(radio);
        else lines.Add(loc("StrRadioNoData"));

        // What the value stands on, and since when when the window was cut short.
        if (health.State != LedState.NoData)
            lines.Add(string.Format(loc("StrMeshSumBasis"), health.ObservedDays, health.DirectNeighbors));
        if (health.AnalysisSinceUtc is DateTime since)
            lines.Add(string.Format(loc("StrMeshSumSince"), since.ToLocalTime()));

        // What the value is about: one node's radio surroundings, not the state of the whole mesh.
        lines.Add(loc("StrMeshSumScope"));

        return string.Join("\n", lines);
    }

    /// <summary>Lines for the neighbour tooltip about neighbours heard far less often than usual, empty
    /// when there are none. The SNR trend cannot show them: it only sees packets that still arrive.</summary>
    public static string QuietNeighbours(SignalAnalysisResult analysis, Func<string, string> loc)
    {
        var quiet = analysis.Trends.Where(t => t.Quiet).OrderBy(t => t.RecentRx / Math.Max(1f, t.ExpectedRx)).Take(5).ToList();
        if (quiet.Count == 0) return string.Empty;
        return "\n" + loc("StrLedNeighborQuietIntro") + "\n"
             + string.Join("\n", quiet.Select(t => "  " + string.Format(loc("StrLedNeighborQuietLine"), t.NeighborName, t.RecentRx, t.ExpectedRx)));
    }

    /// <summary>"Mesh Health: 94% · data coverage 35%". The score comes from the parts that have data;
    /// the coverage says how much of its weight that is.</summary>
    public static string ScoreLine(MeshHealthScore health, Func<string, string> loc) =>
        health.State == LedState.NoData
            ? $"{loc("StrMeshHealthScore")}: {loc("StrMeshSumNoData")}"
            : $"{loc("StrMeshHealthScore")}: {health.Score:0}% · {string.Format(loc("StrMeshSumCoverage"), CoveragePercent(health))}";

    public static int CoveragePercent(MeshHealthScore health) => (int)Math.Round(health.Coverage * 100f);
}
