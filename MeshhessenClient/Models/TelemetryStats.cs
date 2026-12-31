namespace MeshhessenClient.Models;

// ── Aggregated stats returned by TelemetryDatabaseService queries ──────────────

public class SignalStats
{
    public int     Days            { get; set; }
    public int     TotalPackets   { get; set; }

    // SNR (rx_snr – empfangen von diesem Node)
    public float? DaySnrMedian    { get; set; }
    public float? NightSnrMedian  { get; set; }
    public float? SnrMin          { get; set; }
    public float? SnrMax          { get; set; }
    public float? SnrVariance     { get; set; }

    // RSSI
    public float? DayRssiMedian   { get; set; }
    public float? NightRssiMedian { get; set; }
    public float? RssiMin         { get; set; }
    public float? RssiMax         { get; set; }
}

public class PowerStats
{
    public int    Days             { get; set; }
    public int    TotalReadings    { get; set; }

    public float? DayBatteryAvg    { get; set; }
    public float? NightBatteryAvg  { get; set; }
    /// <summary>Night Ø – Day Ø: negative = drops overnight (discharge), positive = rises (solar charging)</summary>
    public float? NightBatteryDrop { get; set; }

    public float? DayVoltageAvg    { get; set; }
    public float? NightVoltageAvg  { get; set; }
    public float? NightVoltageDrop { get; set; }

    public float? VoltageMin       { get; set; }
    public float? VoltageMax       { get; set; }

    public long?  LastUptimeSeconds { get; set; }

    /// <summary>Readings that carried a battery level at all, and how many of them were the firmware's
    /// plug marker (level 101: charging, externally powered or no battery). Those are no percentages and
    /// stay out of the averages above.</summary>
    public int    BatteryReadings  { get; set; }
    public int    PoweredReadings  { get; set; }
}

public class AirtimeStats
{
    public int    Days                 { get; set; }

    public float? DayChannelUtilAvg    { get; set; }
    public float? NightChannelUtilAvg  { get; set; }
    public float? ChannelUtilMax       { get; set; }

    public float? DayAirTxUtilAvg      { get; set; }
    public float? NightAirTxUtilAvg    { get; set; }
    public float? AirTxUtilMax         { get; set; }
}

public class RoutingStats
{
    public int    Days            { get; set; }

    public float? AvgHops         { get; set; }
    public int?   MinHops         { get; set; }
    public int?   MaxHops         { get; set; }

    public int    TotalPackets    { get; set; }
    public int    AckRequested    { get; set; }
    public int    AckReceived     { get; set; }
    /// <summary>AckReceived / AckRequested, 0–1</summary>
    public float? AckSuccessRate  { get; set; }

    public int    UniqueFromNodes { get; set; }

    // Hop-count distribution: key = hop count, value = # packets
    public Dictionary<int, int> HopDistribution { get; set; } = new();
}

public class NeighborStats
{
    public uint   NeighborId      { get; set; }
    public string NeighborName    { get; set; } = string.Empty;

    public float? MedianRssi      { get; set; }
    public float? MedianSnr       { get; set; }
    public float  PacketsPerHour  { get; set; }
    public DateTime LastSeen      { get; set; }
    public int    TotalPackets    { get; set; }
}

public class TimeSeriesPoint
{
    public uint     NodeId    { get; set; }
    public DateTime Timestamp { get; set; }
    public double   Value     { get; set; }
    public string   Metric    { get; set; } = string.Empty;
}

// ── Signal analysis models ─────────────────────────────────────────────────────

public enum LedState { NoData, Good, Warning, Alert }

/// <summary>Why the long-term SNR of most neighbours is falling.</summary>
public enum SnrLossCause
{
    /// <summary>The radio reports no noise floor: cannot be told.</summary>
    Unknown,
    /// <summary>The noise floor is steady: antenna, cable, plug or position of the own node.</summary>
    OwnSide,
    /// <summary>The noise floor climbs along: an interferer near the own node.</summary>
    Interference,
    /// <summary>Received level and noise floor fell together: the receive chain itself (antenna, cable,
    /// preamplifier) attenuates signal and noise alike.</summary>
    ReceiveChain,
    /// <summary>Neither the received level nor the noise floor moved: the levels do not show the cause
    /// (intermittent interference, frequency offset, measuring uncertainty).</summary>
    Unclear,
}

/// <summary>How a regularly heard direct neighbour is doing, judged by how often it is heard.</summary>
public enum NeighborAvailabilityState
{
    /// <summary>Heard about as often as usual.</summary>
    Regular,
    /// <summary>Heard far less often than its usual rate, and clearly worse than the other neighbours.</summary>
    Quiet,
    /// <summary>Not heard at all in the last 24 hours although receptions were to be expected.</summary>
    Lost,
}

/// <summary>
/// A neighbour of the reference set: a node the connected node has heard directly on most of the days
/// it was listening. Its availability is judged independently of its SNR trend, because the trend needs
/// packets: a link that gets worse loses its weak packets first, and a neighbour that has gone quiet or
/// silent would otherwise simply drop out of the picture.
/// </summary>
public class NeighborAvailability
{
    public uint   NodeId { get; set; }
    public string Name   { get; set; } = string.Empty;
    public NeighborAvailabilityState State { get; set; }
    /// <summary>Direct receptions in the last 24 hours.</summary>
    public int    RecentRx { get; set; }
    /// <summary>Usual direct receptions per hour of listening, before the last 24 hours.</summary>
    public float  UsualPerHour { get; set; }
    /// <summary>Direct receptions per hour of listening in the last 24 hours.</summary>
    public float  RecentPerHour { get; set; }
    /// <summary>What the usual rate would have given in the listening time of the last 24 hours.</summary>
    public float  ExpectedRx { get; set; }
    /// <summary>The same, scaled down by a drop that all neighbours share: the yardstick for THIS link.</summary>
    public float  ExpectedGivenAll { get; set; }
    /// <summary>Its share of all direct receptions now against before (1 = unchanged). Tells a neighbour
    /// that behaves differently from the rest apart from a common change.</summary>
    public float  ShareRatio { get; set; }
    /// <summary>Days of the reference period on which it was heard.</summary>
    public int    HeardDays { get; set; }
    public DateTime LastHeardUtc { get; set; }
}

public sealed record HealthIssue(string TextKey, LedState Severity, object[] Args);
public sealed record HealthHint(string TextKey, object[] Args);
/// <summary>Channel utilization of one node inside the evaluation window.</summary>
public sealed record ChannelUtilNode(uint NodeId, float Median, float Max, int Count, int AgeMinutes);

/// <summary>The own radio as the firmware reports it in LocalStats, for the last hours, and the
/// transmit airtime against the duty cycle. A value without data is null.</summary>
public class RadioHealth
{
    /// <summary>The worst of the parts that have data; NoData when none has.</summary>
    public LedState State { get; set; }

    /// <summary>Packets the radio received in the window (good and bad).</summary>
    public int    PacketsRx { get; set; }
    /// <summary>Share of packets that failed the checksum, percent. Collisions and interference raise it.</summary>
    public float? BadSharePercent { get; set; }
    /// <summary>Share of packets heard more than once, percent. A sign of several relays in reach.</summary>
    public float? DupeSharePercent { get; set; }
    /// <summary>Share of the node's own relays that it cancelled because another node was faster.</summary>
    public float? RelayCanceledSharePercent { get; set; }
    /// <summary>Packets dropped in the window because the transmit queue was full (num_tx_dropped).
    /// A counter increase inside the window, not the lifetime total.</summary>
    public int    TxDropped { get; set; }
    /// <summary>The same per hour of covered time.</summary>
    public float? TxDroppedPerHour { get; set; }
    /// <summary>Time inside the window the counters actually cover, hours (pairs of reports no more than
    /// two hours apart and without a reboot in between).</summary>
    public float  CoveredHours { get; set; }
    /// <summary>Reboots of the radio seen in the last 24 hours (uptime or counters fell back).</summary>
    public int    Reboots24h { get; set; }
    /// <summary>When the radio last reported, null without any report in the long window.</summary>
    public DateTime? LastReportUtc { get; set; }
    /// <summary>Free heap of the radio at the last report, bytes.</summary>
    public long?  HeapFreeBytes { get; set; }

    /// <summary>Noise floor now, dBm (median of the last readings).</summary>
    public float? NoiseFloorNow { get; set; }
    /// <summary>The node's own usual noise floor, dBm (median over the long window).</summary>
    public float? NoiseFloorBaseline { get; set; }
    public float? NoiseRiseDb => NoiseFloorNow - NoiseFloorBaseline;
    /// <summary>Trend of the noise floor over the long window, dB per day.</summary>
    public float? NoiseSlopePerDay { get; set; }

    /// <summary>The node's own transmit airtime of the last hour, percent.</summary>
    public float? AirUtilTx { get; set; }
    /// <summary>What the region allows, percent (100 = no limit).</summary>
    public float  DutyCyclePercent { get; set; } = 100f;
    /// <summary>Share of the allowance in use, 0…1. Null without a limit or without a reading.</summary>
    public float? DutyShare => AirUtilTx.HasValue && DutyCyclePercent > 0f && DutyCyclePercent < 100f
        ? AirUtilTx.Value / DutyCyclePercent
        : null;

    /// <summary>Bad packets or noise floor can be judged.</summary>
    public bool  PenaltyKnown => BadSharePercent.HasValue || NoiseRiseDb.HasValue;
    /// <summary>Penalty 0…1 for the mesh health score: the worse of bad packets and noise floor.</summary>
    public float Penalty => Math.Max(
        BadSharePercent is float bad  ? Services.MeshHealthThresholds.BadSharePenalty(bad)   : 0f,
        NoiseRiseDb     is float rise ? Services.MeshHealthThresholds.NoiseRisePenalty(rise) : 0f);
}

public class NeighborTrend
{
    public uint   NeighborId   { get; set; }
    public string NeighborName { get; set; } = string.Empty;
    public float  ShortSlope   { get; set; }  // dB/h in short window (negative = falling)
    public float  LongSlope    { get; set; }  // dB/day in long window
    public int    PointCount   { get; set; }
    /// <summary>Direct receptions inside the short window.</summary>
    public int    ShortPointCount { get; set; }
    /// <summary>The short window holds enough data, spread widely enough, for a slope.</summary>
    public bool   ShortValid   { get; set; }
    /// <summary>The same for the long window.</summary>
    public bool   LongValid    { get; set; }
    /// <summary>Direct receptions in the last 24 hours (global view only).</summary>
    public int    RecentRx     { get; set; }
    /// <summary>What this neighbour's usual share of all direct receptions would have given in those 24 hours.</summary>
    public float  ExpectedRx   { get; set; }
    /// <summary>Heard far less often than its usual share. The SNR trend cannot show that: it only sees
    /// the packets that still arrive, and those are the strong ones.</summary>
    public bool   Quiet        { get; set; }
    /// <summary>Trend of the received level (RSSI) over the long window, dB per day; null without enough data.</summary>
    public float? RssiLongSlope { get; set; }
}

public class SignalAnalysisResult
{
    // LED 1: multiple neighbors simultaneously falling short-term → weather effect
    public LedState WeatherLed         { get; set; }
    public int      DecliningNeighbors { get; set; }
    /// <summary>Direct neighbours with at least five receptions in the long window.</summary>
    public int      TotalNeighbors     { get; set; }
    /// <summary>Of those, how many have enough recent data for a short-term slope.</summary>
    public int      ShortValidNeighbors { get; set; }
    /// <summary>Of those, how many have enough data for a long-term slope.</summary>
    public int      LongValidNeighbors { get; set; }

    // LED 2: most neighbors falling long-term → own antenna problem
    public LedState AntennaLed         { get; set; }
    /// <summary>Median of the long-term slopes in dB/day.</summary>
    public float    MedianLongSlope    { get; set; }
    /// <summary>Set when the LED is yellow or red: interferer or own side.</summary>
    public SnrLossCause AntennaCause   { get; set; }

    // LED 3: exactly one neighbor falling while others stable → neighbor problem
    public LedState NeighborLed            { get; set; }
    public uint?    ProblemNeighborId      { get; set; }
    public string   ProblemNeighborName    { get; set; } = string.Empty;

    // LED 4: path stability from traceroute data
    public LedState PathLed            { get; set; }
    public float    HopCost            { get; set; }
    /// <summary>Measured link SNRs the hop cost rests on.</summary>
    public int      HopSamples         { get; set; }
    /// <summary>Median SNR of these links, dB.</summary>
    public float    HopMedianSnr       { get; set; }
    /// <summary>The median above the decoding limit of the modem preset, dB.</summary>
    public float    HopMarginDb        { get; set; }
    /// <summary>Consecutive traceroutes to the same destination that took a different way back …</summary>
    public int      RouteChanges       { get; set; }
    /// <summary>… out of this many comparisons.</summary>
    public int      RouteComparisons   { get; set; }
    public float    RouteChangeShare => RouteComparisons > 0 ? RouteChanges / (float)RouteComparisons : 0f;

    // LED 5: the own radio (global view only)
    public LedState RadioLed           { get; set; }
    public RadioHealth? Radio          { get; set; }

    public List<NeighborTrend> Trends  { get; set; } = new();

    // Availability of the regularly heard neighbours (global view only)
    /// <summary>The reference set: neighbours heard on most listening days, with their state.</summary>
    public List<NeighborAvailability> Neighbours { get; set; } = new();
    /// <summary>Direct receptions of all neighbours per listening hour, last 24 hours against before
    /// (1 = unchanged). Null when it cannot be judged.</summary>
    public float?   CommonRxRatio      { get; set; }
    /// <summary>All neighbours are heard clearly less often: a common reception problem rather than single links.</summary>
    public bool     CommonRxDrop       { get; set; }
    /// <summary>Hours of the last 24 in which the client was recording.</summary>
    public int      RecentListeningHours { get; set; }
    /// <summary>Median trend of the received level over the neighbours with a long-term trend, dB per day.</summary>
    public float?   MedianRssiSlope    { get; set; }

    // Paths: what the hop cost alone does not show
    public float?   PathP10MarginDb    { get; set; }
    public float?   WeakestLinkMarginDb { get; set; }
    public uint     WeakestLinkObserver { get; set; }
    public uint     WeakestLinkNeighbor { get; set; }
    public int      TraceRequests      { get; set; }
    public int      TraceAnswered      { get; set; }
}

public class MeshHealthScore
{
    public float    Score              { get; set; }  // 0–100, higher = better
    /// <summary>Share of the score's weight that has data behind it, 0–1. The score is formed from the
    /// parts that have data; two nodes can show the same value on very different footing, so the
    /// coverage is shown next to it: 94 % from one part of six says far less than 94 % from all.</summary>
    public float    Coverage           { get; set; }
    /// <summary>Resource keys of the parts without data ("StrMeshPartRadio" …), in the order of the weights table.</summary>
    public List<string> MissingParts   { get; set; } = new();
    /// <summary>For how many days receptions of this node have been recorded (inside the current analysis period).</summary>
    public float    ObservedDays       { get; set; }
    /// <summary>Direct neighbours heard inside the window.</summary>
    public int      DirectNeighbors    { get; set; }
    /// <summary>Set when the window was cut short because the node's radio settings changed then.</summary>
    public DateTime? AnalysisSinceUtc  { get; set; }
    /// <summary>NoData when none of the four parts has data; the score is then meaningless.</summary>
    public LedState State              { get; set; }
    public float    AvgPathCost        { get; set; }
    /// <summary>Traceroute data exists (path cost and/or route changes).</summary>
    public bool     PathKnown          { get; set; }
    public int      PathSamples        { get; set; }
    public float    PathMedianSnr      { get; set; }
    public float    PathMarginDb       { get; set; }
    /// <summary>Decoding limit of the modem preset the margin refers to, dB.</summary>
    public float    SnrLimitDb         { get; set; }
    public int      RouteChanges       { get; set; }
    public int      RouteComparisons   { get; set; }
    public float    RouteChangeShare => RouteComparisons > 0 ? RouteChanges / (float)RouteComparisons : 0f;
    /// <summary>The own radio (LocalStats) and its transmit airtime.</summary>
    public RadioHealth? Radio          { get; set; }
    /// <summary>Historical baseline: average packets/hour during daytime (NOAA).</summary>
    public float    DayRxPerHour       { get; set; }
    /// <summary>Historical baseline: average packets/hour during nighttime (NOAA).</summary>
    public float    NightRxPerHour     { get; set; }
    /// <summary>Actual packets/hour in the current short window (1–2 h).</summary>
    public float    CurrentRxPerHour   { get; set; }
    /// <summary>currentRx / expectedRx (day or night baseline), 0–1. 1 = on par with baseline.</summary>
    public float    RxScore            { get; set; }
    /// <summary>A baseline for the current period exists and the current window is long enough.</summary>
    public bool     RxKnown            { get; set; }
    /// <summary>Whether the score was formed by day (which baseline applies).</summary>
    public bool     IsDay              { get; set; }
    /// <summary>Average over our own node and its direct neighbours, readings of the last hours only.</summary>
    public float    ChannelUtilization { get; set; }
    public bool     ChannelUtilKnown   { get; set; }
    public int      ChannelUtilNodeCount { get; set; }
    /// <summary>The five highest readings, one "!aabb1122 = 8.3%" per line.</summary>
    public string   ChannelUtilDetail  { get; set; } = string.Empty;
    /// <summary>Per node: median, peak, number and age of the readings in the window, highest first.</summary>
    public List<ChannelUtilNode> ChannelUtilNodes { get; set; } = new();

    /// <summary>What the weighted score alone gives. <see cref="State"/> is never better than the worst
    /// entry of <see cref="Issues"/>: a critical single condition is not averaged away.</summary>
    public LedState ScoreState         { get; set; }
    /// <summary>Operating conditions that take precedence over the score colour.</summary>
    public List<HealthIssue> Issues    { get; set; } = new();
    /// <summary>Diagnosis hints from combined readings. They colour nothing.</summary>
    public List<HealthHint> Hints      { get; set; } = new();
    /// <summary>Current reception rate related to the time the radio could listen at all
    /// (it hears nothing while it transmits). Null when the own airtime is negligible.</summary>
    public float?   RxPerHourTxCorrected { get; set; }
    public float?   PathP10MarginDb    { get; set; }
    public float?   WeakestLinkMarginDb { get; set; }
    public uint     WeakestLinkObserver { get; set; }
    public uint     WeakestLinkNeighbor { get; set; }
    /// <summary>Traceroutes this client asked for in the window (old enough to have been answered) and how many were.</summary>
    public int      TraceRequests      { get; set; }
    public int      TraceAnswered      { get; set; }
}
