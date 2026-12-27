using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// Synthetic telemetry series for typical fault patterns, run against the whole chain behind the "Net:"
/// strip (third handbook review, 2026-12-17). Three rules they guard:
///   - a missing reading is not a good reading,
///   - a link that failed must not vanish from the verdict,
///   - a critical single condition must not be hidden by a good average.
/// Each test builds a week of normal operation and then breaks one thing. The preset change has its own
/// tests in <see cref="AnalysisPeriodTests"/>.
/// </summary>
public class DiagnosticsScenarioTests : IDisposable
{
    private const uint Me = 0x11, A = 0xA1, B = 0xB2, C = 0xC3, D = 0xD4, New = 0xEE;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_diag_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;
    private readonly Dictionary<uint, string> _names = new() { [A] = "Alpha", [B] = "Bravo", [C] = "Charlie", [D] = "Delta", [New] = "Newcomer" };
    /// <summary>A summer day at 13:00 UTC: the two hours before it are day at the default position.</summary>
    private readonly DateTime _now = new(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
    private uint _packetId = 1;

    public DiagnosticsScenarioTests()
    {
        _db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = Me, DutyCyclePercent = 10f };
        _db.SnrLimitDb = LoRaAirtime.SnrLimitDb(8);      // ShortSlow
        _db.ListeningSinceUtc = _now.AddDays(-8);
    }

    public void Dispose()
    {
        _db.Dispose();
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    // ── Building blocks ─────────────────────────────────────────────────────

    /// <summary>Direct receptions of one neighbour, evenly spread, from <paramref name="fromHours"/> to
    /// <paramref name="toHours"/> hours before now. SNR and RSSI can run from one value to another.</summary>
    private void Heard(uint node, double fromHours, double toHours, double perHour,
        float snr = 4f, float? snrEnd = null, int rssi = -92, int? rssiEnd = null)
    {
        if (perHour <= 0) return;
        double step = 1.0 / perHour, span = fromHours - toHours;
        for (double h = fromHours - step / 2 - (node % 7) * 0.003; h > toHours; h -= step)
        {
            double done = span > 0 ? (fromHours - h) / span : 0;
            float s = snr + (float)(((snrEnd ?? snr) - snr) * done);
            int r = (int)Math.Round(rssi + ((rssiEnd ?? rssi) - rssi) * done);
            _db.InsertPacketRx(node, _packetId++, _now.AddHours(-h), s, r, hopCount: 0, wantAck: false, viaMqtt: false, rxNode: Me);
        }
    }

    /// <summary>Packets that only came from the MQTT broker.</summary>
    private void ViaMqtt(uint node, double fromHours, double toHours, double perHour)
    {
        double step = 1.0 / perHour;
        for (double h = fromHours - step / 2; h > toHours; h -= step)
            _db.InsertPacketRx(node, _packetId++, _now.AddHours(-h), 0f, 0, hopCount: 3, wantAck: false, viaMqtt: true, rxNode: Me);
    }

    /// <summary>What the own radio reports every half hour while the client is connected: its counters
    /// (they count since boot), noise floor, channel utilization and own airtime.</summary>
    private void Radio(double fromHours, double toHours, double rxPerHour = 80, double badShare = 0.12,
        float noise = -104, float? noiseEnd = null, float channelUtil = 6f, float airTx = 0.8f,
        double droppedPerHour = 0, double relayPerHour = 4)
    {
        double span = fromHours - toHours;
        for (double h = fromHours; h >= toHours - 1e-9; h -= 0.5)
        {
            double up = fromHours - h;
            double done = span > 0 ? up / span : 0;
            var at = _now.AddHours(-h);
            _db.InsertLocalStats(Me, at, new LocalStats
            {
                UptimeSeconds = (uint)(up * 3600 + 600),
                NumPacketsRx = (uint)(1000 + up * rxPerHour), NumPacketsRxBad = (uint)(1000 * 0.1 + up * rxPerHour * badShare),
                NumRxDupe = (uint)(up * rxPerHour * 0.2), NumTxRelay = (uint)(up * relayPerHour), NumTxRelayCanceled = (uint)(up * 1),
                NumTxDropped = (uint)(up * droppedPerHour), NumPacketsTx = (uint)(up * 6),
                NoiseFloor = (int)Math.Round(noise + ((noiseEnd ?? noise) - noise) * done),
                HeapFreeBytes = 180_000, HeapTotalBytes = 300_000,
            });
            _db.InsertDeviceTelemetry(Me, at, 90, 4.0f, channelUtil, airTx, (uint)(up * 3600 + 600));
        }
    }

    /// <summary>A week in which everything is as usual: four neighbours, the radio reporting, the broker delivering.</summary>
    private void NormalWeek(double untilHours = 0)
    {
        foreach (var (node, snr, rssi) in new[] { (A, 6f, -88), (B, 3f, -95), (C, 0f, -101), (D, 8f, -84) })
            Heard(node, 168, untilHours, 20, snr, rssi: rssi);
        Radio(168, untilHours);
    }

    private SignalAnalysisResult Analysis() => _db.GetSignalAnalysis(0, 6, 7, _names, _now);
    private MeshHealthScore Health() => _db.GetMeshHealthScore(7, _now);

    private static string Text(string key) => key;      // the resource key stands for its text

    // ── 16. Normal operation ────────────────────────────────────────────────

    [Fact]
    public void NormalOperation_NothingIsFlagged()
    {
        NormalWeek();
        var a = Analysis();
        Assert.Equal(LedState.Good, a.WeatherLed);
        Assert.Equal(LedState.Good, a.AntennaLed);
        Assert.Equal(LedState.Good, a.NeighborLed);
        Assert.Equal(LedState.Good, a.RadioLed);
        Assert.Equal(4, a.Neighbours.Count);
        Assert.All(a.Neighbours, n => Assert.Equal(NeighborAvailabilityState.Regular, n.State));
        Assert.False(a.CommonRxDrop);
        Assert.InRange(a.CommonRxRatio!.Value, 0.9f, 1.1f);
        Assert.Equal(string.Empty, MeshHealthText.Neighbours(a, Text));

        var h = Health();
        Assert.Equal(LedState.Good, h.State);
        Assert.Empty(h.Issues);
        Assert.Empty(h.Hints);
        Assert.Null(h.RxPerHourTxCorrected);
    }

    // ── 1. Antenna damage: every neighbour loses 10 dB ──────────────────────

    [Fact]
    public void AntennaDamage_AllNeighboursLoseTenDb_PointsToAttenuation()
    {
        foreach (var (node, snr, rssi) in new[] { (A, 6f, -88), (B, 3f, -95), (C, 0f, -101), (D, 8f, -84) })
            Heard(node, 168, 0, 20, snr, snr - 10f, rssi, rssi - 10);       // signal AND level fall
        Radio(168, 0);                                                      // the noise floor does not move

        var a = Analysis();
        Assert.Equal(LedState.Alert, a.AntennaLed);
        Assert.True(a.MedianRssiSlope < -1f);
        Assert.Equal(SnrLossCause.OwnSide, a.AntennaCause);
        Assert.Contains("StrLedAntennaCauseAttenuation", MeshHealthText.AntennaCause(a, Text));
    }

    [Fact]
    public void AntennaDamage_WithoutANoiseFloor_DoesNotClaimTheNoiseStayedPut()
    {
        foreach (var (node, snr, rssi) in new[] { (A, 6f, -88), (B, 3f, -95), (C, 0f, -101), (D, 8f, -84) })
            Heard(node, 168, 0, 20, snr, snr - 10f, rssi, rssi - 10);
        // No LocalStats at all: a firmware that reports no noise floor.

        var a = Analysis();
        Assert.Equal(SnrLossCause.OwnSide, a.AntennaCause);
        Assert.Equal("StrLedAntennaCauseLevelOnly", MeshHealthText.AntennaCause(a, Text));
    }

    [Fact]
    public void ReceiveChainFault_LevelAndNoiseFallTogether()
    {
        foreach (var (node, snr, rssi) in new[] { (A, 6f, -88), (B, 3f, -95), (C, 0f, -101) })
            Heard(node, 168, 0, 20, snr, snr - 8f, rssi, rssi - 14);
        Radio(168, 0, noise: -100, noiseEnd: -108);
        var a = Analysis();
        Assert.NotEqual(LedState.Good, a.AntennaLed);
        Assert.Equal(SnrLossCause.ReceiveChain, a.AntennaCause);
    }

    [Fact]
    public void SnrFallsButNoLevelMoves_TheCauseIsLeftOpen()
    {
        foreach (var (node, snr, rssi) in new[] { (A, 6f, -88), (B, 3f, -95), (C, 0f, -101) })
            Heard(node, 168, 0, 20, snr, snr - 8f, rssi);                   // RSSI steady
        Radio(168, 0);                                                      // noise steady
        var a = Analysis();
        Assert.NotEqual(LedState.Good, a.AntennaLed);
        Assert.Equal(SnrLossCause.Unclear, a.AntennaCause);
    }

    // ── 2. Local interferer: the noise floor rises, the SNR sinks ───────────

    [Fact]
    public void LocalInterferer_NoiseRisesEightDb_PointsToInterference()
    {
        foreach (var (node, snr, rssi) in new[] { (A, 6f, -88), (B, 3f, -95), (C, 0f, -101), (D, 8f, -84) })
            Heard(node, 168, 0, 20, snr, snr - 8f, rssi);                   // the level stays, the SNR sinks
        Radio(168, 0, noise: -106, noiseEnd: -98);

        var a = Analysis();
        Assert.NotEqual(LedState.Good, a.AntennaLed);
        Assert.Equal(SnrLossCause.Interference, a.AntennaCause);
        Assert.True(a.Radio!.NoiseSlopePerDay > 0.5f);
        Assert.NotEqual(LedState.Good, a.RadioLed);                         // the noise floor itself is flagged too
    }

    // ── 3. Uniform loss: every neighbour delivers 80 % fewer packets ────────

    [Fact]
    public void UniformReceptionLoss_IsACommonProblem_NotFourBadLinks()
    {
        foreach (var node in new[] { A, B, C, D }) { Heard(node, 168, 24, 20); Heard(node, 24, 0, 4); }
        Radio(168, 0);

        var a = Analysis();
        // Shares alone saw nothing here: each neighbour still holds a quarter of the receptions.
        Assert.All(a.Neighbours, n => Assert.InRange(n.ShareRatio, 0.9f, 1.1f));
        Assert.All(a.Neighbours, n => Assert.InRange(n.RecentPerHour / n.UsualPerHour, 0.15f, 0.25f));
        // Nobody is singled out: the drop is the same for all …
        Assert.All(a.Neighbours, n => Assert.Equal(NeighborAvailabilityState.Regular, n.State));
        // … and that is said in so many words.
        Assert.InRange(a.CommonRxRatio!.Value, 0.15f, 0.25f);
        Assert.True(a.CommonRxDrop);
        Assert.Contains("StrLedNeighborCommonDrop", MeshHealthText.Neighbours(a, Text));
    }

    // ── 4. One neighbour that was stable disappears ─────────────────────────

    [Fact]
    public void ANeighbourThatVanishes_StaysInTheVerdict()
    {
        foreach (var node in new[] { A, B, D }) Heard(node, 168, 0, 20);
        Heard(C, 168, 30, 20);                                              // silent for 30 hours
        Radio(168, 0);

        var a = Analysis();
        // C has too few fresh packets for a short-term trend. Before, the neighbour LED then judged
        // A, B and D alone and stayed green.
        var charlie = Assert.Single(a.Neighbours, n => n.NodeId == C);
        Assert.Equal(NeighborAvailabilityState.Lost, charlie.State);
        Assert.Equal(0, charlie.RecentRx);
        Assert.InRange(charlie.ExpectedRx, 400f, 520f);
        Assert.True(a.NeighborLed >= LedState.Warning);
        Assert.Equal(3, a.Neighbours.Count(n => n.State == NeighborAvailabilityState.Regular));
        string tip = MeshHealthText.Neighbours(a, Text);
        Assert.Contains("StrLedNeighborLostIntro", tip);
        Assert.DoesNotContain("StrLedNeighborCommonDrop", tip);
    }

    [Fact]
    public void ALostNeighbourWithTooFewTrends_IsNamedWithoutCallingTheSnrValuesAlike()
    {
        Heard(A, 168, 0, 20);                                               // the only neighbour with a trend
        Heard(B, 168, 30, 20);                                              // silent for 30 hours
        Radio(168, 0);

        var a = Analysis();
        Assert.True(a.ShortValidNeighbors < 2);                             // no statement from the trends …
        Assert.Equal(LedState.Alert, a.NeighborLed);                        // … and still not grey: one of two is gone
        string tip = MeshHealthText.NeighbourLed(a, Text);
        Assert.StartsWith("StrLedNotEnoughData", tip);
        Assert.Contains("StrLedNeighborLostIntro", tip);
        Assert.DoesNotContain("StrLedAllGoodNeighbor", tip);
        // The arrow next to the LED points down and names the lost neighbour, not an SNR outlier.
        Assert.StartsWith((char)0x2193 + " StrLedNeighborLostIntro", MeshHealthText.NeighbourArrowDown(a, Text));
    }

    [Fact]
    public void ANeighbourLostLongAgo_IsStillListedButNoLongerColoursTheLed()
    {
        foreach (var node in new[] { A, B, D }) Heard(node, 720, 0, 6);
        Heard(C, 720, 24 * 9, 6);                                           // regular for three weeks, gone for nine days
        Radio(720, 0, rxPerHour: 24);

        var a = Analysis();
        Assert.Equal(NeighborAvailabilityState.Lost, Assert.Single(a.Neighbours, n => n.NodeId == C).State);
        Assert.Equal(LedState.Good, a.NeighborLed);                         // a week has passed: the list keeps it, the LED lets go
    }

    [Fact]
    public void AStationHeardOnce_IsNoReferenceAndRaisesNoAlarm()
    {
        NormalWeek();
        Heard(New, 100, 97, 15);                                            // a hiker passing by, four days ago
        var a = Analysis();
        Assert.DoesNotContain(a.Neighbours, n => n.NodeId == New);
        Assert.Equal(LedState.Good, a.NeighborLed);
    }

    // ── Survivorship: only the strong packets still arrive ──────────────────

    [Fact]
    public void ANeighbourHeardRarely_IsMarkedAlthoughItsSnrLooksBetter()
    {
        foreach (var node in new[] { A, B, D }) Heard(node, 168, 0, 20);
        Heard(C, 168, 24, 20, snr: -9f);
        Heard(C, 24, 0, 3, snr: -5f);                                       // 15 %: and the median SNR went UP
        Radio(168, 0);

        var a = Analysis();
        var charlie = Assert.Single(a.Neighbours, n => n.NodeId == C);
        Assert.Equal(NeighborAvailabilityState.Quiet, charlie.State);
        Assert.True(a.Trends.Single(t => t.NeighborId == C).LongSlope >= 0f);   // the trend alone calls this link fine
        Assert.True(a.Trends.Single(t => t.NeighborId == C).Quiet);
        Assert.Contains("StrLedNeighborQuietIntro", MeshHealthText.Neighbours(a, Text));
    }

    // ── 10. Creeping failure over thirty days ───────────────────────────────

    [Fact]
    public void ANeighbourThatFadesOverAMonth_IsCaughtAgainstItsMonthlyRate()
    {
        foreach (var node in new[] { A, B, D }) Heard(node, 720, 0, 10);
        for (int day = 30; day >= 1; day--)                                 // from 20 an hour down to 1.3
            Heard(C, day * 24, (day - 1) * 24, 20.0 * day / 30.0);
        Radio(720, 0, rxPerHour: 40);

        var a = Analysis();
        var charlie = Assert.Single(a.Neighbours, n => n.NodeId == C);
        // The last day against the average of the month before, not against last week alone.
        Assert.Equal(NeighborAvailabilityState.Quiet, charlie.State);
        Assert.InRange(charlie.RecentPerHour / charlie.UsualPerHour, 0.02f, 0.2f);
    }

    // ── 11. A new, very active node pushes every share down ─────────────────

    [Fact]
    public void ANewBusyNode_DoesNotMakeTheOthersLookQuiet()
    {
        NormalWeek();
        Heard(New, 24, 0, 400);                                             // five times the traffic of all others together
        var a = Analysis();
        var regular = a.Neighbours.Where(n => n.NodeId != New).ToList();
        Assert.Equal(4, regular.Count);
        Assert.All(regular, n => Assert.True(n.ShareRatio < 0.3f));          // their shares collapsed …
        Assert.All(regular, n => Assert.Equal(NeighborAvailabilityState.Regular, n.State));   // … their links did not
        Assert.False(a.CommonRxDrop);
        Assert.DoesNotContain(a.Neighbours, n => n.NodeId == New);          // one day does not make it a reference
    }

    // ── 9. The client was offline for twelve hours ──────────────────────────

    [Fact]
    public void TwelveHoursWithoutRecording_AreNotSilence()
    {
        foreach (var node in new[] { A, B, C, D }) { Heard(node, 168, 24, 20); Heard(node, 12, 0, 20); }
        Radio(168, 24);
        Radio(12, 0);                                                       // nothing at all between 24 and 12 hours ago

        var a = Analysis();
        Assert.InRange(a.RecentListeningHours, 12, 13);
        Assert.All(a.Neighbours, n => Assert.Equal(NeighborAvailabilityState.Regular, n.State));
        Assert.InRange(a.CommonRxRatio!.Value, 0.9f, 1.1f);
        Assert.False(a.CommonRxDrop);
    }

    [Fact]
    public void WithTooLittleListeningTime_NothingIsJudged()
    {
        foreach (var node in new[] { A, B, C, D }) { Heard(node, 168, 24, 20); Heard(node, 3, 0, 20); }
        Radio(168, 24);
        Radio(3, 0);
        var a = Analysis();
        Assert.Empty(a.Neighbours);                                         // "unknown", not "lost"
        Assert.Null(a.CommonRxRatio);
        Assert.Equal(string.Empty, MeshHealthText.Neighbours(a, Text));
    }

    // ── 5. Reception fails completely while the client stays connected ──────

    [Fact]
    public void CompleteReceptionFailure_OutranksAGoodScore()
    {
        NormalWeek(untilHours: 3);
        Radio(3, 0, rxPerHour: 0, channelUtil: 1f);                         // the radio still reports: it hears nothing
        for (uint i = 0; i < 6; i++) Trace(50 + i, 60 - i * 6, answered: true);   // the paths looked fine all week
        _db.ListeningSinceUtc = _now.AddDays(-2);

        var h = Health();
        // An idle channel, no bad packets, hardly any airtime: the weighted mean alone stays friendly.
        Assert.True(h.Score > 70f, $"score {h.Score}");
        Assert.Equal(LedState.Good, h.ScoreState);
        // The condition is named on its own and decides the LED.
        var issue = Assert.Single(h.Issues, i => i.TextKey == "StrIssueReceptionLost");
        Assert.Equal(LedState.Alert, issue.Severity);
        Assert.Equal(LedState.Alert, h.State);
        string tip = MeshHealthText.Summary(h, Text);
        Assert.Contains("⚠ StrIssueReceptionLost", tip);
    }

    // ── 6. MQTT hides a radio outage ────────────────────────────────────────

    [Fact]
    public void MqttKeepsDelivering_WhileTheRadioSideCollapses()
    {
        NormalWeek(untilHours: 4);
        foreach (var node in new[] { A, B, C, D }) Heard(node, 4, 0, 3);    // 15 % of the usual
        Radio(4, 0, rxPerHour: 12);
        ViaMqtt(0xF0, 168, 0, 30);                                          // the broker delivers as ever
        _db.ListeningSinceUtc = _now.AddDays(-2);

        var h = Health();
        Assert.True(h.RxKnown);
        Assert.True(h.RxScore < 0.4f);
        var hint = Assert.Single(h.Hints, x => x.TextKey == "StrHintMqttMasks");
        Assert.InRange((float)hint.Args[1], 80f, 120f);
        Assert.Contains("StrMeshSumHints", MeshHealthText.Summary(h, Text));
    }

    // ── 7. A relay at its limit ─────────────────────────────────────────────

    [Fact]
    public void RouterOverload_DroppedTransmissionsAndAirtimeAtTheLimit()
    {
        NormalWeek(untilHours: 3);
        foreach (var node in new[] { A, B, C, D }) Heard(node, 3, 0, 20);
        Radio(3, 0, airTx: 9.6f, droppedPerHour: 14, relayPerHour: 300);

        var h = Health();
        Assert.Contains(h.Issues, i => i.TextKey == "StrIssueDutyLimit" && i.Severity == LedState.Alert);
        Assert.Contains(h.Issues, i => i.TextKey == "StrIssueTxQueue" && i.Severity == LedState.Warning);
        Assert.Equal(LedState.Alert, h.State);
        Assert.Contains(h.Hints, x => x.TextKey == "StrHintRelayOverload");
        Assert.InRange(h.Radio!.TxDroppedPerHour!.Value, 12f, 16f);          // a rate for now, not a lifetime total
        Assert.InRange(h.RxPerHourTxCorrected!.Value, h.CurrentRxPerHour * 1.09f, h.CurrentRxPerHour * 1.12f);
    }

    [Fact]
    public void ASingleDroppedPacket_IsWordedInTheSingular()
    {
        void Report(double hoursAgo, uint dropped) =>
            _db.InsertLocalStats(Me, _now.AddHours(-hoursAgo), new LocalStats { UptimeSeconds = (uint)((100 - hoursAgo) * 3600), NumPacketsRx = (uint)(5000 - hoursAgo * 100), NumTxDropped = dropped });
        Report(2.0, 5);
        Report(1.0, 5);
        Report(0.1, 6);
        var issue = Assert.Single(Health().Issues, i => i.TextKey.StartsWith("StrIssueTxQueue"));
        Assert.Equal("StrIssueTxQueueOne", issue.TextKey);
        Assert.Single(issue.Args);                                           // only the hours: the count is in the wording
    }

    [Fact]
    public void DropsFromLongAgo_AreNoCurrentCondition()
    {
        Heard(A, 168, 0, 20); Heard(B, 168, 0, 20);
        Radio(168, 100, droppedPerHour: 5);                                  // trouble four days ago …
        // … then a reboot and quiet running since
        Radio(99, 0);
        var h = Health();
        Assert.Equal(0, h.Radio!.TxDropped);
        Assert.DoesNotContain(h.Issues, i => i.TextKey == "StrIssueTxQueue");
    }

    // ── 8. The node reboots: uptime and every counter fall back ─────────────

    [Fact]
    public void NodeReboot_NoNegativeAndNoInflatedRate()
    {
        void Report(double hoursAgo, uint uptime, uint rx, uint bad, uint dropped = 0) =>
            _db.InsertLocalStats(Me, _now.AddHours(-hoursAgo), new LocalStats
                { UptimeSeconds = uptime, NumPacketsRx = rx, NumPacketsRxBad = bad, NumRxDupe = rx / 5, NumTxDropped = dropped, NoiseFloor = -103 });
        Report(2.0, 500_000, 182_000, 21_000);
        Report(1.0, 503_600, 184_000, 21_240);                              // 2000 received, 240 bad
        Report(0.1, 600, 230, 20);                                           // rebooted in between

        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(1, radio.Reboots24h);
        Assert.Equal(2000, radio.PacketsRx);                                 // only the pair without a reboot
        Assert.Equal(12f, radio.BadSharePercent!.Value, 1);
        Assert.InRange(radio.CoveredHours, 0.99f, 1.01f);
        Assert.Contains("StrRadioReboots", string.Join("|", MeshHealthText.RadioLines(radio, Text, _now)));
    }

    [Fact]
    public void RateSeriesOfTheDashboard_SkipsTheIntervalWithAReboot()
    {
        // The dashboard reads against the real clock, so these rows are stamped relative to it.
        var now = DateTime.UtcNow;
        void Report(double hoursAgo, uint uptime, uint rx) =>
            _db.InsertLocalStats(Me, now.AddHours(-hoursAgo), new LocalStats { UptimeSeconds = uptime, NumPacketsRx = rx });
        Report(4.0, 500_000, 182_000);
        Report(3.0, 503_600, 184_000);        // 2000 in one hour
        Report(2.0, 600, 230);                // rebooted: the counter fell back
        Report(1.0, 4_200, 1_230);            // 1000 in one hour
        var series = _db.GetTimeSeries(new[] { Me }, "rx_pph", 1);
        Assert.Equal(new[] { 2000d, 1000d }, series.Select(p => Math.Round(p.Value)).ToArray());

        // A busy node can stand higher after a reboot than a quiet one stood before it. Only the
        // uptime shows that: the counter alone would report 150 packets for that hour.
        void Other(double hoursAgo, uint uptime, uint rx) =>
            _db.InsertLocalStats(A, now.AddHours(-hoursAgo), new LocalStats { UptimeSeconds = uptime, NumPacketsRx = rx });
        Other(3.0, 90_000, 100);
        Other(2.0, 900, 250);
        Other(1.0, 4_500, 650);
        var other = _db.GetTimeSeries(new[] { A }, "rx_pph", 1);
        Assert.Equal(new[] { 400d }, other.Select(p => Math.Round(p.Value)).ToArray());
    }

    [Fact]
    public void RebootWithoutUptime_AndAWrappedCounter_AreSkippedTheSameWay()
    {
        void Report(double hoursAgo, uint rx, uint bad) =>
            _db.InsertLocalStats(Me, _now.AddHours(-hoursAgo), new LocalStats { NumPacketsRx = rx, NumPacketsRxBad = bad });
        Report(2.5, 4_294_967_000, 500);      // close to the top of a 32-bit counter
        Report(2.0, 4_294_967_200, 520);      // +200, +20
        Report(1.5, 150, 530);                // wrapped: lower than before
        Report(1.0, 400, 560);                // +250, +30
        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(450, radio.PacketsRx);
        Assert.Equal(100f * 50 / 450, radio.BadSharePercent!.Value, 1);
        Assert.Null(radio.DupeSharePercent);                                 // never reported: unknown, not "0 %"
        Assert.Equal(0, radio.TxDropped);
    }

    [Fact]
    public void AGapBetweenTwoReports_IsNotCountedAsOneLongInterval()
    {
        void Report(double hoursAgo, uint rx) =>
            _db.InsertLocalStats(Me, _now.AddHours(-hoursAgo), new LocalStats { UptimeSeconds = (uint)((100 - hoursAgo) * 3600), NumPacketsRx = rx, NumPacketsRxBad = rx / 10 });
        Report(9.0, 1000);
        Report(2.9, 9000);                    // the client was away for six hours: 8000 packets, but when?
        Report(2.4, 9100);
        Report(1.9, 9200);
        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(200, radio.PacketsRx);
        Assert.InRange(radio.CoveredHours, 0.99f, 1.01f);
    }

    // ── 14. Readings that stopped moving ────────────────────────────────────

    [Fact]
    public void ChannelUtilization_MedianOfTheWindow_WithAgeAndPeak()
    {
        Heard(A, 168, 0, 20); Heard(B, 168, 0, 20);
        _db.InsertDeviceTelemetry(A, _now.AddHours(-4), 80, 3.9f, 44f, 1f, 100);          // four hours old: says nothing about now
        foreach (var (minutes, cu) in new[] { (170, 5f), (110, 6f), (50, 31f), (12, 5f) }) // one busy minute among four reports
            _db.InsertDeviceTelemetry(B, _now.AddMinutes(-minutes), 80, 3.9f, cu, 1f, 100);
        _db.InsertDeviceTelemetry(Me, _now.AddMinutes(-3), 90, 4f, 7f, 1f, 100);

        var h = Health();
        Assert.Equal(2, h.ChannelUtilNodeCount);                             // B and the own node; A's old reading is out
        var bravo = Assert.Single(h.ChannelUtilNodes, n => n.NodeId == B);
        Assert.Equal(5.5f, bravo.Median, 1);                                 // not the 31 % of one minute
        Assert.Equal(31f, bravo.Max);
        Assert.Equal(4, bravo.Count);
        Assert.Equal(12, bravo.AgeMinutes);
        Assert.Equal(6.25f, h.ChannelUtilization, 2);
        string tip = MeshHealthText.Summary(h, Text, id => _names.TryGetValue(id, out var n) ? n : string.Empty);
        Assert.Contains("StrMeshSumChanNode", tip);
        Assert.Contains("StrMeshSumChanPeak", tip);
    }

    [Fact]
    public void AnOldRadioReport_IsShownAsStale()
    {
        Radio(10, 0.9);                                                      // the last report is 54 minutes old
        var radio = _db.GetRadioHealth(7, _now);
        var lines = MeshHealthText.RadioLines(radio, Text, _now);
        Assert.Contains(lines, l => l.StartsWith("StrRadioAgeStale"));
        Assert.DoesNotContain(lines, l => l == "StrRadioAge");
    }

    // ── 13. Traceroutes that never come back ────────────────────────────────

    private void Trace(uint requestId, double hoursAgo, bool answered, int snrQ4 = 40)
    {
        var at = _now.AddHours(-hoursAgo);
        _db.NoteTracerouteRequest(requestId, D, rfOnly: false, at);
        if (!answered) return;
        var t = new TracerouteResult
        {
            RequestId = requestId, SourceNodeId = Me, DestinationNodeId = D, ReceivedAt = at.AddSeconds(8).ToLocalTime(),
            RouteForward = new() { A }, SnrTowards = new() { snrQ4, snrQ4 },
            RouteBack = new() { A }, SnrBack = new() { snrQ4, snrQ4 },
        };
        _db.InsertTracerouteHops(t);
        var heard = t.ReceivedAt.ToUniversalTime();
        _db.UpsertRfLink(A, Me, snrQ4 / 4f, "traceroute", heard);
        _db.UpsertRfLink(D, A, snrQ4 / 4f, "traceroute", heard);
        _db.NoteTracerouteAnswered(requestId, heard);
    }

    [Fact]
    public void EightOfTenTraceroutesUnanswered_GoodAnswersDoNotMakeAGoodPath()
    {
        NormalWeek();
        for (uint i = 0; i < 10; i++) Trace(100 + i, 30 - i * 2, answered: i is 2 or 7);
        _db.NoteTracerouteRequest(999, D, false, _now.AddSeconds(-20));      // still open: counts for neither side

        var a = Analysis();
        Assert.Equal(10, a.TraceRequests);
        Assert.Equal(2, a.TraceAnswered);
        Assert.True(a.HopCost < 0.2f);                                       // the two answers look excellent: +10 dB
        Assert.Equal(LedState.Warning, a.PathLed);
        Assert.Contains("StrPathTraceSuccess", MeshHealthText.Path(a, _db.SnrLimitDb, Text));

        var h = Health();
        Assert.Contains(h.Hints, x => x.TextKey == "StrHintRemoteMesh");     // the local radio side is fine
    }

    [Fact]
    public void RequestsWithoutAnyAnswer_TurnThePathLedYellowInsteadOfGrey()
    {
        NormalWeek();
        for (uint i = 0; i < 6; i++) Trace(200 + i, 20 - i, answered: false);
        var a = Analysis();
        Assert.Equal(0, a.HopSamples);
        Assert.Equal(LedState.Warning, a.PathLed);                           // "no data" would have been the comfortable answer
        string tip = MeshHealthText.Path(a, _db.SnrLimitDb, Text);
        Assert.Contains("StrMeshSumNoTraceroute", tip);
        Assert.Contains("StrPathTraceSuccess", tip);
    }

    // ── The weakest link, not the average ───────────────────────────────────

    [Fact]
    public void OneBadLinkAmongGoodOnes_IsNamed()
    {
        NormalWeek();
        var at = _now.AddHours(-5);
        for (int i = 0; i < 6; i++)
        {
            _db.NoteTracerouteRequest((uint)(300 + i), D, false, at.AddMinutes(i * 10));
            var t = new TracerouteResult
            {
                RequestId = (uint)(300 + i), SourceNodeId = Me, DestinationNodeId = D, ReceivedAt = at.AddMinutes(i * 10).ToLocalTime(),
                RouteForward = new() { A, B }, SnrTowards = new() { 48, -36, 44 },
                RouteBack = new() { B, A }, SnrBack = new() { 40, -38, 52 },
            };
            _db.InsertTracerouteHops(t);
            var heard = t.ReceivedAt.ToUniversalTime();
            _db.UpsertRfLink(A, Me, 12f, "traceroute", heard);
            _db.UpsertRfLink(B, A, -9f, "traceroute", heard);                // one dB above the ShortSlow limit
            _db.UpsertRfLink(D, B, 11f, "traceroute", heard);
            _db.UpsertRfLink(B, D, 10f, "traceroute", heard);
            _db.UpsertRfLink(A, B, -9.5f, "traceroute", heard);
            _db.UpsertRfLink(Me, A, 13f, "traceroute", heard);
            _db.NoteTracerouteAnswered(t.RequestId, heard);
        }

        var hop = _db.GetHopCost(0, 7, _now);
        Assert.True(hop.MarginDb > 15f);                                     // the median says: plenty of reserve
        Assert.InRange(hop.WeakestMarginDb!.Value, 0.4f, 0.6f);              // the weakest link says: half a dB
        Assert.Equal((A, B), (hop.WeakestObserver, hop.WeakestNeighbor));
        Assert.InRange(hop.P10MarginDb!.Value, 0.4f, 1.1f);
        string tip = MeshHealthText.Path(Analysis(), _db.SnrLimitDb, Text, id => _names.TryGetValue(id, out var n) ? n : string.Empty);
        Assert.Contains("StrPathWeakest", tip);
    }
}
