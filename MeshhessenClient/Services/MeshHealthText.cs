using MeshhessenClient.Models;

namespace MeshhessenClient.Services;

/// <summary>The tooltip texts behind the "Net:" LEDs and the mesh health score, shared by the status
/// strip of the main window and the dashboard widget. A part without data is named as such instead of
/// showing a zero, and what is an indication is worded as one.</summary>
public static class MeshHealthText
{
    private static string Node(uint id, Func<uint, string>? nameOf) =>
        nameOf?.Invoke(id) is { Length: > 0 } name ? name : $"!{id:x8}";

    /// <summary>Quality of the radio links, share of changed paths, and what the median hides: the
    /// weakest link, the weakest tenth of the readings and the requests that never came back.</summary>
    public static List<string> PathLines(int samples, float medianSnr, float marginDb, float snrLimitDb,
        int changes, int comparisons, Func<string, string> loc,
        float? p10MarginDb = null, float? weakestMarginDb = null, string? weakestLink = null,
        int traceRequests = 0, int traceAnswered = 0)
    {
        var lines = new List<string>
        {
            samples > 0
                ? string.Format(loc("StrPathLinks"), medianSnr, marginDb, snrLimitDb, samples)
                : loc("StrPathNoSnr"),
        };
        if (samples > 1 && weakestMarginDb.HasValue && p10MarginDb.HasValue && !string.IsNullOrEmpty(weakestLink))
            lines.Add(string.Format(loc("StrPathWeakest"), weakestLink, weakestMarginDb.Value, p10MarginDb.Value));
        lines.Add(comparisons > 0
            ? string.Format(loc("StrPathChanges"), changes, comparisons, 100f * changes / comparisons)
            : loc("StrPathChangesUnknown"));
        if (traceRequests > 0)
            lines.Add(string.Format(loc("StrPathTraceSuccess"), traceAnswered, traceRequests, 100f * traceAnswered / traceRequests));
        return lines;
    }

    /// <summary>Tooltip of the path LED.</summary>
    public static string Path(SignalAnalysisResult analysis, float snrLimitDb, Func<string, string> loc,
        Func<uint, string>? nameOf = null)
    {
        // No answered traceroute at all: say so, and say how many were asked for.
        bool nothingAnswered = analysis.HopSamples == 0 && analysis.RouteComparisons == 0;
        if (nothingAnswered && (analysis.PathLed == LedState.NoData || analysis.TraceRequests > 0))
        {
            var only = new List<string> { loc("StrMeshSumNoTraceroute") };
            if (analysis.TraceRequests > 0)
                only.Add(string.Format(loc("StrPathTraceSuccess"), analysis.TraceAnswered, analysis.TraceRequests,
                                       100f * analysis.TraceAnswered / analysis.TraceRequests));
            return string.Join("\n", only);
        }
        string weakest = analysis.WeakestLinkMarginDb.HasValue
            ? $"{Node(analysis.WeakestLinkNeighbor, nameOf)} → {Node(analysis.WeakestLinkObserver, nameOf)}" : string.Empty;
        return string.Join("\n", PathLines(analysis.HopSamples, analysis.HopMedianSnr, analysis.HopMarginDb, snrLimitDb,
            analysis.RouteChanges, analysis.RouteComparisons, loc,
            analysis.PathP10MarginDb, analysis.WeakestLinkMarginDb, weakest, analysis.TraceRequests, analysis.TraceAnswered));
    }

    /// <summary>What the own radio reports, one line per reading that exists.</summary>
    public static List<string> RadioLines(RadioHealth? radio, Func<string, string> loc, DateTime? nowUtc = null)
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
            lines.Add(string.Format(loc("StrRadioTxDropped"), radio.TxDropped, radio.CoveredHours, radio.TxDroppedPerHour ?? 0f));
        if (radio.AirUtilTx is float air)
            lines.Add(radio.DutyShare.HasValue
                ? string.Format(loc("StrRadioDuty"), air, radio.DutyCyclePercent)
                : string.Format(loc("StrRadioAirNoLimit"), air));
        if (radio.Reboots24h > 0)
            lines.Add(string.Format(loc("StrRadioReboots"), radio.Reboots24h));
        // How old the picture is. A value that stopped moving is not a good value.
        if (lines.Count > 0 && radio.LastReportUtc is DateTime last)
        {
            double minutes = Math.Max(0, ((nowUtc ?? DateTime.UtcNow) - last).TotalMinutes);
            lines.Add(string.Format(loc(minutes >= 20 ? "StrRadioAgeStale" : "StrRadioAge"), minutes));
        }
        return lines;
    }

    /// <summary>Tooltip of the radio LED.</summary>
    public static string Radio(RadioHealth? radio, Func<string, string> loc)
    {
        var lines = RadioLines(radio, loc);
        return lines.Count == 0 ? loc("StrRadioNoData") : string.Join("\n", lines);
    }

    /// <summary>The line that says what a falling long-term SNR points to. Three levels are read together:
    /// SNR, the received level of the packets and the noise floor. An indication, never a diagnosis.</summary>
    public static string AntennaCause(SignalAnalysisResult analysis, Func<string, string> loc) => analysis.AntennaCause switch
    {
        SnrLossCause.Interference => string.Format(loc("StrLedAntennaCauseInterference"), analysis.Radio?.NoiseSlopePerDay ?? 0f),
        SnrLossCause.ReceiveChain => string.Format(loc("StrLedAntennaCauseReceiveChain"), analysis.MedianRssiSlope ?? 0f, analysis.Radio?.NoiseSlopePerDay ?? 0f),
        SnrLossCause.Unclear      => loc("StrLedAntennaCauseUnclear"),
        // "The noise floor did not fall" is only true when there is a noise floor.
        SnrLossCause.OwnSide when analysis.MedianRssiSlope is float rssi && rssi <= -MeshHealthThresholds.LevelFallingSlope
                                  => string.Format(loc(analysis.Radio?.NoiseSlopePerDay is null
                                         ? "StrLedAntennaCauseLevelOnly" : "StrLedAntennaCauseAttenuation"), rssi),
        SnrLossCause.OwnSide      => loc("StrLedAntennaCauseOwnSide"),
        _                         => loc("StrLedAntennaCauseUnknown"),
    };

    /// <summary>Tooltip of the mesh health score.</summary>
    /// <param name="health">The score with its parts.</param>
    /// <param name="loc">Lookup of a string resource by key.</param>
    /// <param name="nameOf">Name of a node, for the weakest link and the channel utilization; ids otherwise.</param>
    public static string Summary(MeshHealthScore health, Func<string, string> loc, Func<uint, string>? nameOf = null)
    {
        var lines = new List<string> { ScoreLine(health, loc) };

        // First what must not be averaged away.
        foreach (var issue in health.Issues.OrderByDescending(i => i.Severity))
            lines.Add("⚠ " + string.Format(loc(issue.TextKey), issue.Args));

        if (health.State != LedState.NoData && health.MissingParts.Count > 0)
            lines.Add(string.Format(loc("StrMeshSumMissing"), string.Join(", ", health.MissingParts.Select(loc))));

        if (health.PathKnown)
        {
            string weakest = health.WeakestLinkMarginDb.HasValue
                ? $"{Node(health.WeakestLinkNeighbor, nameOf)} → {Node(health.WeakestLinkObserver, nameOf)}" : string.Empty;
            lines.AddRange(PathLines(health.PathSamples, health.PathMedianSnr, health.PathMarginDb, health.SnrLimitDb,
                                     health.RouteChanges, health.RouteComparisons, loc,
                                     health.PathP10MarginDb, health.WeakestLinkMarginDb, weakest,
                                     health.TraceRequests, health.TraceAnswered));
        }
        else
        {
            lines.Add(loc("StrMeshSumNoTraceroute"));
            if (health.TraceRequests > 0)
                lines.Add(string.Format(loc("StrPathTraceSuccess"), health.TraceAnswered, health.TraceRequests,
                                        100f * health.TraceAnswered / health.TraceRequests));
        }

        // The baseline of the period we are in: by night the day baseline is not the yardstick.
        string period   = loc(health.IsDay ? "StrTelDayLabel" : "StrTelNightLabel");
        float  baseline = health.IsDay ? health.DayRxPerHour : health.NightRxPerHour;
        if (health.RxKnown)
        {
            lines.Add(string.Format(loc("StrMeshSumRxBaseline"), period, baseline));
            lines.Add(string.Format(loc("StrMeshSumRxCurrent"), health.CurrentRxPerHour, (int)(health.RxScore * 100)));
            if (health.RxPerHourTxCorrected is float corrected)
                lines.Add(string.Format(loc("StrMeshSumRxTxCorrected"), corrected, health.Radio?.AirUtilTx ?? 0f));
        }
        else
        {
            lines.Add(loc("StrMeshSumRxUnknown"));
        }

        if (health.ChannelUtilKnown)
        {
            lines.Add(string.Format(loc("StrMeshSumChanUtil"), health.ChannelUtilization)
                      + " " + string.Format(loc("StrMeshSumChanUtilNodes"), health.ChannelUtilNodeCount));
            if (health.ChannelUtilNodes.Count > 0)
            {
                // Median of the readings per node, with their number and age: a reading covers about a
                // minute, and one busy minute must not stand for three hours.
                foreach (var n in health.ChannelUtilNodes.Take(5))
                    lines.Add("  " + string.Format(loc("StrMeshSumChanNode"), Node(n.NodeId, nameOf), n.Median, n.Count, n.AgeMinutes)
                              + (n.Max - n.Median >= 10f ? string.Format(loc("StrMeshSumChanPeak"), n.Max) : string.Empty));
            }
            else if (!string.IsNullOrEmpty(health.ChannelUtilDetail))
            {
                lines.Add("  " + health.ChannelUtilDetail);
            }
        }
        else
        {
            lines.Add(loc("StrMeshSumChanUtilUnknown"));
        }

        var radio = RadioLines(health.Radio, loc);
        if (radio.Count > 0) lines.AddRange(radio);
        else lines.Add(loc("StrRadioNoData"));

        // Readings that only mean something together.
        if (health.Hints.Count > 0)
        {
            lines.Add(loc("StrMeshSumHints"));
            foreach (var hint in health.Hints)
                lines.Add("  • " + string.Format(loc(hint.TextKey), hint.Args));
        }

        // What the value stands on, and since when when the window was cut short.
        if (health.State != LedState.NoData)
            lines.Add(string.Format(loc("StrMeshSumBasis"), health.ObservedDays, health.DirectNeighbors));
        if (health.AnalysisSinceUtc is DateTime since)
            lines.Add(string.Format(loc("StrMeshSumSince"), since.ToLocalTime()));

        // What the value is about: one node's radio surroundings, not the state of the whole mesh.
        lines.Add(loc("StrMeshSumScope"));

        return string.Join("\n", lines);
    }

    /// <summary>Lines for the neighbour tooltip about how often the regular neighbours are heard: lost
    /// ones first, then the ones heard far less often, then a drop that all of them share. Empty when
    /// there is nothing to say. The SNR trend cannot show any of this: it only sees packets that arrive.</summary>
    public static string Neighbours(SignalAnalysisResult analysis, Func<string, string> loc)
    {
        var lines = new List<string>();
        var lost  = analysis.Neighbours.Where(a => a.State == NeighborAvailabilityState.Lost).Take(5).ToList();
        var quiet = analysis.Neighbours.Where(a => a.State == NeighborAvailabilityState.Quiet).Take(5).ToList();
        if (lost.Count > 0)
        {
            lines.Add(loc("StrLedNeighborLostIntro"));
            lines.AddRange(lost.Select(a => "  " + string.Format(loc("StrLedNeighborLostLine"), a.Name, a.LastHeardUtc.ToLocalTime(), a.ExpectedRx)));
        }
        if (quiet.Count > 0)
        {
            lines.Add(loc("StrLedNeighborQuietIntro"));
            lines.AddRange(quiet.Select(a => "  " + string.Format(loc("StrLedNeighborQuietLine"), a.Name, a.RecentRx, a.ExpectedRx)));
        }
        if (analysis.CommonRxDrop && analysis.CommonRxRatio is float common)
            lines.Add(string.Format(loc("StrLedNeighborCommonDrop"), common * 100f));
        return lines.Count == 0 ? string.Empty : "\n" + string.Join("\n", lines);
    }

    /// <summary>The small arrow next to an LED in the strip: up, down or level. Written as escapes on
    /// purpose: an editor that saved the file as ANSI once turned all three into "?" (commit b2c1ada),
    /// and the strip showed a question mark for every state from then on.</summary>
    public static string TrendGlyph(bool up, bool down) => up ? "\u2191" : down ? "\u2193" : "\u2192";

    /// <summary>Tooltip of the neighbour LED: first what the SNR trends say, then who has gone quiet or
    /// silent. A lost neighbour can colour the LED while the trends have too little data. The first line
    /// then says that the trends have no statement, instead of calling the SNR values alike.</summary>
    public static string NeighbourLed(SignalAnalysisResult analysis, Func<string, string> loc)
    {
        string trends = analysis.ShortValidNeighbors < 2
            ? string.Format(loc("StrLedNotEnoughData"), analysis.ShortValidNeighbors, analysis.TotalNeighbors)
            : string.IsNullOrEmpty(analysis.ProblemNeighborName)
                ? loc("StrLedAllGoodNeighbor")
                : string.Format(loc("StrLedNeighborProblem"), analysis.ProblemNeighborName);
        return trends + Neighbours(analysis, loc);
    }

    /// <summary>Tooltip of the arrow next to the neighbour LED when it points down: the SNR outlier if
    /// there is one, otherwise who has gone silent.</summary>
    public static string NeighbourArrowDown(SignalAnalysisResult analysis, Func<string, string> loc) =>
        !string.IsNullOrEmpty(analysis.ProblemNeighborName)
            ? string.Format(loc("StrArrowNeighborDown"), analysis.ProblemNeighborName)
            : TrendGlyph(up: false, down: true) + " " + Neighbours(analysis, loc).TrimStart((char)10);

    /// <summary>"Mesh Health: 94% · data coverage 35%". The score comes from the parts that have data;
    /// the coverage says how much of its weight that is.</summary>
    public static string ScoreLine(MeshHealthScore health, Func<string, string> loc) =>
        health.State == LedState.NoData
            ? $"{loc("StrMeshHealthScore")}: {loc("StrMeshSumNoData")}"
            : $"{loc("StrMeshHealthScore")}: {health.Score:0}% · {string.Format(loc("StrMeshSumCoverage"), CoveragePercent(health))}";

    public static int CoveragePercent(MeshHealthScore health) => (int)Math.Round(health.Coverage * 100f);
}
