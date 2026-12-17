namespace MeshhessenClient.Services;

/// <summary>
/// Every limit behind the "Net:" LEDs and the mesh health score in one place.
///
/// The values were checked on 2026-12-17 against 80 days of recordings of one station (24 directly
/// heard neighbours, about 1000 direct receptions, 614 intervals of the node's own LocalStats, mesh on
/// ShortSlow). That is one site, not a survey: the numbers are named here so they can be corrected
/// when more field data says otherwise.
///
/// What the data showed about the earlier limits:
/// - Short-term slope of one link over 6 h: median -0.1 dB/h, a quarter of all windows below -0.4,
///   one in five below the old limit of -0.5 dB/h. With two or three neighbours the weather LED went
///   red by chance about one time in eight. The SNR of one link scatters by 1.2 dB (median) to 1.8 dB
///   within six hours, so a slope has to mean several dB over the window before it means anything.
/// - Long-term slope over 7 days: 44 % of all windows below -0.1 dB/day, 31 % below -0.2 dB/day.
///   Those were the yellow and the red limit.
/// - Bad packets (CRC errors) of the own radio: median 18 %, 95 % of all intervals below 30 %.
/// - Noise floor: 95 % of all readings within 4 dB above the node's own median, 99 % within 8 dB.
/// - Radio receptions per two-hour window: one window in three below 80 % of the usual rate, one in
///   eight below 50 %. Scoring every shortfall against 100 % took points off a third of the time.
/// </summary>
public static class MeshHealthThresholds
{
    // ── Short-term SNR trend (weather LED, neighbour LED, trend dot in the node list) ──
    // Expressed as dB lost across the short window, so the limit keeps its meaning when the
    // window length is changed in the settings. With the default of 6 hours: -1.0 and -1.5 dB/h.

    /// <summary>A neighbour counts as "falling" when it loses this many dB across the short window.</summary>
    public const float ShortFallingDb = 6f;
    /// <summary>A single neighbour is a "problem neighbour" from this loss on …</summary>
    public const float NeighborProblemDb = 9f;
    /// <summary>… if it also loses this much more than the median neighbour.</summary>
    public const float NeighborVsMedianDb = 5f;

    public static float ShortFallingSlope(int windowHours)   => -ShortFallingDb     / Math.Max(1, windowHours);
    public static float NeighborProblemSlope(int windowHours) => -NeighborProblemDb  / Math.Max(1, windowHours);
    public static float NeighborVsMedianSlope(int windowHours) => NeighborVsMedianDb / Math.Max(1, windowHours);

    /// <summary>Weather: red when at least two neighbours and this share fall at the same time.</summary>
    public const float WeatherAlertShare = 0.4f;
    /// <summary>Weather: yellow from this share on (at least one neighbour).</summary>
    public const float WeatherWarningShare = 0.25f;

    // ── Long-term SNR trend (LT-SNR LED), dB per day ──

    /// <summary>A neighbour counts as falling long-term below this slope.</summary>
    public const float LongFalling = -0.25f;
    /// <summary>Yellow: median of all neighbours below this, and <see cref="LongWarningShare"/> of them falling.</summary>
    public const float LongWarning = -0.5f;
    public const float LongWarningShare = 0.6f;
    /// <summary>Red: median below this (7 dB in a week), and <see cref="LongAlertShare"/> of them falling.</summary>
    public const float LongAlert = -1.0f;
    public const float LongAlertShare = 0.75f;

    /// <summary>The noise floor explains a falling SNR when it rises by at least this much per day
    /// and by at least half of what the SNR loses.</summary>
    public const float NoiseExplainsSlope = 0.25f;

    // ── Paths ──

    /// <summary>SNR margin above the decoding limit of the modem preset from which a link counts as
    /// fully good. Below the limit itself nothing is decoded; 15 dB is a comfortable fade reserve.</summary>
    public const float FullMarginDb = 15f;
    /// <summary>Scatter of one link between traceroutes (variance in dB²) that counts as fully unsteady.</summary>
    public const float FullLinkVariance = 50f;
    public const float PathWarning = 0.3f;
    public const float PathAlert = 0.6f;
    /// <summary>Without link SNRs the share of changed paths alone turns the LED yellow from here on,
    /// and only with at least <see cref="PathChangeMinComparisons"/> comparisons. Never red: a path
    /// that varies is how a flooding mesh works.</summary>
    public const float PathChangeWarningShare = 0.5f;
    public const int PathChangeMinComparisons = 4;

    // ── Reception rate ──

    /// <summary>Down to this share of the usual rate nothing is deducted.</summary>
    public const float RxTolerance = 0.7f;
    /// <summary>Below this share the arrow points down.</summary>
    public const float RxLow = 0.4f;

    /// <summary>Penalty 0…1 for a reception rate at <paramref name="ratio"/> of the usual one.</summary>
    public static float RxPenalty(float ratio) => Math.Clamp((RxTolerance - ratio) / RxTolerance, 0f, 1f);

    // ── Own radio (LocalStats of the connected node) ──

    /// <summary>How far back the "current" state of the own radio reaches.</summary>
    public const int RadioWindowHours = 3;
    /// <summary>Received packets needed before a share of bad packets is formed.</summary>
    public const int RadioMinPackets = 20;
    /// <summary>Share of bad packets (percent) up to which nothing is deducted.</summary>
    public const float BadShareNormal = 20f;
    public const float BadShareWarning = 30f;
    public const float BadShareAlert = 40f;
    /// <summary>Noise floor above the node's own usual level (dB) up to which nothing is deducted.</summary>
    public const float NoiseRiseNormal = 2f;
    public const float NoiseRiseWarning = 4f;
    public const float NoiseRiseAlert = 8f;
    /// <summary>Readings needed for a usual noise level.</summary>
    public const int NoiseMinBaseline = 5;

    public static float BadSharePenalty(float percent) =>
        Math.Clamp((percent - BadShareNormal) / (BadShareAlert - BadShareNormal), 0f, 1f);
    public static float NoiseRisePenalty(float riseDb) =>
        Math.Clamp((riseDb - NoiseRiseNormal) / (NoiseRiseAlert - NoiseRiseNormal), 0f, 1f);

    // ── Airtime ──

    /// <summary>Channel utilization (percent) from which the firmware holds back telemetry and
    /// position packets (airtime.h, polite_channel_util_percent). Full deduction there.</summary>
    public const float ChannelUtilFull = 25f;
    /// <summary>Share of the duty-cycle allowance from which the firmware holds back the same
    /// packets (airtime.h, polite_duty_cycle_percent). Yellow from here on.</summary>
    public const float DutyPoliteShare = 0.5f;
    /// <summary>Red from here on: the allowance is nearly used up.</summary>
    public const float DutyAlertShare = 0.9f;

    // ── Mesh health score: weight of each part ──
    // A part without data takes no part; the weights of the others are scaled up.

    public const float WeightPathCost   = 0.25f;
    /// <summary>Small on purpose: changing paths are normal in a flooding mesh.</summary>
    public const float WeightPathChange = 0.05f;
    public const float WeightReception  = 0.25f;
    public const float WeightChannel    = 0.20f;
    public const float WeightRadio      = 0.15f;
    public const float WeightDutyCycle  = 0.10f;
    /// <summary>All six weights. The share of it that has data is the score's data coverage.</summary>
    public const float WeightTotal = WeightPathCost + WeightPathChange + WeightReception + WeightChannel + WeightRadio + WeightDutyCycle;

    // ── Neighbours heard far less often than usual (hint in the neighbour tooltip, no LED colour) ──
    /// <summary>Below this share of the receptions its usual share would have given, a neighbour is "quiet".</summary>
    public const float NeighborQuietRatio = 0.3f;
    /// <summary>Only neighbours that would usually deliver at least this many receptions a day are judged.</summary>
    public const float NeighborQuietMinExpected = 8f;
    /// <summary>Reference period for "regularly heard", days (never before the current analysis period).</summary>
    public const int NeighborReferenceDays = 30;
    /// <summary>A neighbour is regular when it was heard on at least this many days …</summary>
    public const int NeighborRegularMinDays = 3;
    /// <summary>… and on at least this share of the days the client was listening.</summary>
    public const float NeighborRegularDayShare = 0.6f;
    /// <summary>"Lost" needs at least this many receptions to have been expected in the last 24 hours
    /// (with four expected, hearing none by chance has a probability below 2 %).</summary>
    public const float NeighborLostMinExpected = 4f;
    /// <summary>Hours of listening in the last 24 needed to judge the neighbours at all.</summary>
    public const int NeighborMinRecentListeningHours = 6;
    /// <summary>Hours of listening before that needed for a usual picture (two days).</summary>
    public const int NeighborMinEarlierListeningHours = 48;
    /// <summary>All neighbours together below this share of their usual rate: a common reception problem.</summary>
    public const float CommonRxDropRatio = 0.5f;
    /// <summary>A lost neighbour colours the neighbour LED for this many days after it was last heard.</summary>
    public const int NeighborLostLedDays = 7;

    // ── Conditions that take precedence over the score ──
    /// <summary>Reception at or below this share of the usual rate counts as a reception failure.</summary>
    public const float RxCritical = 0.1f;

    // ── Traceroutes ──
    /// <summary>A request without an answer after this many seconds counts as unanswered.</summary>
    public const int TracerouteAnswerTimeoutSeconds = 180;
    /// <summary>Requests needed before the success rate is judged.</summary>
    public const int TracerouteMinRequests = 5;
    /// <summary>Below this share of answered requests the path LED is at least yellow.</summary>
    public const float TracerouteSuccessWarning = 0.5f;
    /// <summary>Link readings needed before the weakest tenth is judged.</summary>
    public const int PathP10MinSamples = 10;

    // ── Cause of a falling SNR ──
    /// <summary>The received level counts as falling (or the noise floor as falling) from this slope on, dB per day.</summary>
    public const float LevelFallingSlope = 0.25f;

    // ── Diagnosis hints ──
    /// <summary>Many bad packets together with at least this channel utilization: collisions are the likely cause.</summary>
    public const float CollisionChannelUtil = 15f;
    /// <summary>Own airtime from which the reception rate is also shown related to the listening time, percent.</summary>
    public const float TxCorrectionMinPercent = 2f;
    /// <summary>Reboots of the radio in 24 hours from which a hint is given.</summary>
    public const int RebootHintCount = 2;

    public const float ScoreGood = 70f;
    public const float ScoreWarning = 40f;
}
