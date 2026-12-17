using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The numbers behind the status LEDs (weather, long-term SNR, neighbour, paths) and the mesh health
/// score. Each test pins one rule that the review of 2026-12 found broken: relayed packets counted as
/// the originator's signal, bursts turned into steep slopes, a baseline thinned out by offline hours,
/// a reception rate that collapsed at dusk, stale channel readings of far-away nodes, and a score of
/// 100 % without any data.
/// </summary>
public class MeshHealthAnalysisTests : IDisposable
{
    private const uint Me = 0x11, A = 0xA1, B = 0xB2, C = 0xC3, D = 0xD4;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_health_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;
    private readonly Dictionary<uint, string> _names = new();
    private uint _packetId = 1;

    public MeshHealthAnalysisTests()
    {
        _db = new TelemetryDatabaseService(_dbPath);
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private void Direct(uint node, DateTime utc, float snr, int rssi = -90) =>
        _db.InsertPacketRx(node, _packetId++, utc, snr, rssi, hopCount: 0, wantAck: false);

    private void Relayed(uint node, DateTime utc, float snr) =>
        _db.InsertPacketRx(node, _packetId++, utc, snr, -95, hopCount: 2, wantAck: false);

    private void ViaMqtt(uint node, DateTime utc) =>
        _db.InsertPacketRx(node, _packetId++, utc, 0f, 0, hopCount: 1, wantAck: false, viaMqtt: true);

    private bool IsDay(DateTime utc) => SunriseSunsetService.IsDay(utc, _db.Latitude, _db.Longitude);

    /// <summary>The latest day-to-night change before <paramref name="beforeUtc"/>, on a 5-minute grid.</summary>
    private DateTime LastSunset(DateTime beforeUtc)
    {
        var t = new DateTime(beforeUtc.Ticks - beforeUtc.Ticks % TimeSpan.FromMinutes(5).Ticks, DateTimeKind.Utc);
        for (int i = 0; i < 2 * 24 * 12; i++, t = t.AddMinutes(-5))
            if (!IsDay(t) && IsDay(t.AddMinutes(-5))) return t;
        throw new InvalidOperationException("no sunset found");
    }

    // ── Trend math ───────────────────────────────────────────────────────────

    [Fact]
    public void BucketMedians_OneMedianPerBucket()
    {
        var pts = new List<(long, float)> { (0, 1f), (10, 9f), (20, 2f), (3600, 5f), (3700, 7f) };
        var buckets = SignalTrendMath.BucketMedians(pts, 1800);
        Assert.Equal(2, buckets.Count);
        Assert.Equal(2f, buckets[0].val);
        Assert.Equal(6f, buckets[1].val);
    }

    [Fact]
    public void TheilSen_FollowsALineAndIgnoresOneOutlier()
    {
        var line = Enumerable.Range(0, 8).Select(i => ((long)i * 3600, 10f - i)).ToList();
        Assert.Equal(-1f, SignalTrendMath.TheilSenSlopePerHour(line), 3);

        var flatWithOutlier = Enumerable.Range(0, 8).Select(i => ((long)i * 3600, i == 6 ? -20f : 4f)).ToList();
        Assert.Equal(0f, SignalTrendMath.TheilSenSlopePerHour(flatWithOutlier), 3);
    }

    [Fact]
    public void ShortSlope_ABurstOfPacketsIsNoTrend()
    {
        // Node info, position and telemetry within two minutes, 3 dB apart: a line through these
        // five points would be dozens of dB per hour.
        var burst = new List<(long, float)> { (0, 6f), (20, 5f), (45, 4f), (70, 3.5f), (110, 3f) };
        Assert.Null(SignalTrendMath.ShortSlope(burst, 6));
    }

    [Fact]
    public void ShortSlope_SpreadOverTheWindowGivesTheSlope()
    {
        var falling = Enumerable.Range(0, 11).Select(i => ((long)i * 1800, 8f - i * 0.5f)).ToList();
        var slope = SignalTrendMath.ShortSlope(falling, 6);
        Assert.NotNull(slope);
        Assert.Equal(-1f, slope!.Value, 2);
    }

    [Fact]
    public void LongSlope_NeedsDataAcrossAThirdOfTheWindow()
    {
        var oneAfternoon = Enumerable.Range(0, 12).Select(i => ((long)i * 1200, 5f - i * 0.2f)).ToList();
        Assert.Null(SignalTrendMath.LongSlopePerDay(oneAfternoon, 7));

        var sixDays = Enumerable.Range(0, 24).Select(i => ((long)i * 6 * 3600, 5f - i * 0.125f)).ToList();
        var slope = SignalTrendMath.LongSlopePerDay(sixDays, 7);
        Assert.NotNull(slope);
        Assert.Equal(-0.5f, slope!.Value, 2);
    }

    [Fact]
    public void SameRoute_UnknownHopMatchesAnyNode()
    {
        Assert.True(SignalTrendMath.SameRoute(new uint[] { A, 0xFFFFFFFF }, new uint[] { A, B }));
        Assert.False(SignalTrendMath.SameRoute(new uint[] { A, C }, new uint[] { A, B }));
        Assert.False(SignalTrendMath.SameRoute(new uint[] { A }, new uint[] { A, B }));
    }

    // ── Which receptions count ───────────────────────────────────────────────

    [Fact]
    public void Trends_OnlyDirectReceptions()
    {
        var now = DateTime.UtcNow;
        for (int i = 0; i < 8; i++)
        {
            Direct(A, now.AddMinutes(-30 * i - 5), 5f);
            Relayed(B, now.AddMinutes(-30 * i - 5), -8f);   // the SNR of whoever relayed B's packet
            ViaMqtt(C, now.AddMinutes(-30 * i - 5));
        }

        var trends = _db.GetNeighborSnrTrends(0, 6, 7, _names);
        Assert.Single(trends);
        Assert.Equal(A, trends[0].NeighborId);
        Assert.Null(_db.GetSingleNodeTrend(B, 6, 7, _names));
    }

    [Fact]
    public void PacketRx_ZeroDbIsAReading_NoRadioIsNot()
    {
        var now = DateTime.UtcNow;
        Direct(A, now.AddMinutes(-2), 0f, rssi: -101);
        ViaMqtt(B, now.AddMinutes(-2));

        var last = _db.GetLastSnrPerNode(1);
        Assert.True(last.ContainsKey(A));
        Assert.Equal(0f, last[A]);
        Assert.False(last.ContainsKey(B));
    }

    // ── LEDs ─────────────────────────────────────────────────────────────────

    private void Series(uint node, DateTime now, float startSnr, float dbPerDay, int days = 6)
    {
        for (int i = 0; i <= days * 4; i++)
        {
            var t = now.AddHours(-days * 24 + i * 6).AddMinutes(-10);
            Direct(node, t, startSnr + dbPerDay * (i / 4f));
        }
    }

    [Fact]
    public void Analysis_OneNeighbourCannotBeJudged()
    {
        Series(A, DateTime.UtcNow, 6f, -1f);
        var a = _db.GetSignalAnalysis(0, 6, 7, _names);
        Assert.Equal(1, a.TotalNeighbors);
        Assert.Equal(LedState.NoData, a.WeatherLed);
        Assert.Equal(LedState.NoData, a.AntennaLed);
        Assert.Equal(LedState.NoData, a.NeighborLed);
    }

    [Fact]
    public void Antenna_OneNeighbourFallingIsNotTheOwnAntenna()
    {
        var now = DateTime.UtcNow;
        Series(A, now, 6f, 0f);
        Series(B, now, 4f, 0f);
        Series(C, now, 8f, -2f);    // moved away, or its own problem
        var a = _db.GetSignalAnalysis(0, 6, 7, _names);
        Assert.Equal(3, a.LongValidNeighbors);
        Assert.Equal(LedState.Good, a.AntennaLed);
    }

    [Fact]
    public void Antenna_AllNeighboursFallingIsTheOwnSide()
    {
        var now = DateTime.UtcNow;
        Series(A, now, 6f, -1.2f);
        Series(B, now, 4f, -1.1f);
        Series(C, now, 8f, -1.3f);
        var a = _db.GetSignalAnalysis(0, 6, 7, _names);
        Assert.Equal(LedState.Alert, a.AntennaLed);
        Assert.Equal(-1.2f, a.MedianLongSlope, 1);
        // No noise floor readings: whether antenna or interferer cannot be told.
        Assert.Equal(SnrLossCause.Unknown, a.AntennaCause);
    }

    [Fact]
    public void Analysis_PerNodeDescribesThatNode()
    {
        var now = DateTime.UtcNow;
        Series(A, now, 6f, 0f);
        Series(B, now, 8f, -1.5f);
        var a = _db.GetSignalAnalysis(B, 6, 7, _names);
        Assert.Single(a.Trends);
        Assert.Equal(B, a.Trends[0].NeighborId);
        Assert.Equal(LedState.Alert, a.AntennaLed);       // long-term trend of this one link
        Assert.Equal(LedState.NoData, a.WeatherLed);       // one link cannot show a weather effect
    }

    // ── Reception rate ───────────────────────────────────────────────────────

    /// <summary>Twelve radio receptions per hour in every hour of <paramref name="hours"/> before
    /// <paramref name="endUtc"/>.</summary>
    private void Steady(DateTime endUtc, int hours, int perHour = 12)
    {
        for (int m = 0; m < hours * 60; m += 60 / perHour)
            Direct(A, endUtc.AddMinutes(-m).AddSeconds(-30), 3f);
    }

    [Fact]
    public void ReceptionRate_BaselineOnlyCountsRecordedHours()
    {
        // The client ran one afternoon three days ago and is running again now. The 160 hours in
        // between were not silent, they were not recorded.
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        Steady(now.AddDays(-3), 4);
        Steady(now, 3);
        _db.ListeningSinceUtc = now.AddHours(-3);

        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.True(rate.IsDay);
        Assert.Equal(12f, rate.DayPerHour, 0);
        Assert.Equal(12f, rate.CurrentPerHour, 0);
        Assert.Equal(1f, rate.Score, 1);
    }

    [Fact]
    public void ReceptionRate_IgnoresWhatTheBrokerDelivered()
    {
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        Steady(now.AddDays(-1), 4);
        _db.ListeningSinceUtc = now.AddHours(-3);
        // The radio hears nothing, the broker keeps delivering.
        for (int m = 0; m < 180; m += 2) ViaMqtt(C, now.AddMinutes(-m));

        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.True(rate.Known);
        Assert.Equal(0f, rate.CurrentPerHour);
        Assert.Equal(0f, rate.Score);
    }

    [Fact]
    public void ReceptionRate_DoesNotCollapseAfterSunset()
    {
        var sunset = LastSunset(new DateTime(2026, 6, 10, 23, 0, 0, DateTimeKind.Utc));
        var now = sunset.AddMinutes(25);
        Steady(now, 5 * 24);                 // the same traffic day and night for five days
        _db.ListeningSinceUtc = now.AddDays(-5);

        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.False(rate.IsDay);
        Assert.True(rate.Known);
        // 25 minutes of night so far. Counting them against a full two-hour window gave 20 %.
        Assert.InRange(rate.Score, 0.8f, 1f);
    }

    [Fact]
    public void ReceptionRate_NotListeningIsNotSilence()
    {
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        Steady(now.AddDays(-1), 4);          // yesterday; nothing since, the client was closed
        _db.ListeningSinceUtc = null;

        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.False(rate.Known);
        Assert.Equal(1f, rate.Score);
    }

    [Fact]
    public void ReceptionRate_ABreakBetweenTwoSessionsIsNotSilence()
    {
        // The client was closed for an hour and a half and has been running again for 20 minutes.
        // Counting the break as part of the window gave a quarter of the usual rate.
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        Steady(now.AddDays(-1), 4);
        Steady(now.AddMinutes(-110), 3);         // the session before, until 110 minutes ago
        foreach (int minutesAgo in new[] { 1, 6, 11, 16 })
            Direct(A, now.AddMinutes(-minutesAgo), 3f);
        _db.ListeningSinceUtc = now.AddMinutes(-20);

        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.True(rate.Known);
        // Only the 20 minutes of this session count: four receptions in a third of an hour.
        Assert.Equal(12f, rate.CurrentPerHour, 0);
        Assert.Equal(1f, rate.Score, 1);
    }

    [Fact]
    public void ReceptionRate_AReconnectKeepsTheWindow()
    {
        // The node rebooted after a configuration change: three minutes without a connection.
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        Steady(now.AddDays(-1), 4);
        Steady(now.AddMinutes(-8), 4);           // steady traffic until eight minutes ago
        _db.ListeningSinceUtc = now.AddMinutes(-5);
        Direct(A, now.AddMinutes(-2), 3f);

        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.True(rate.Known);                 // not "just connected, wait a quarter of an hour"
        Assert.InRange(rate.Score, 0.8f, 1f);
    }

    [Fact]
    public void ReceptionRate_ListeningAndSilentIsAnOutage()
    {
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        Steady(now.AddDays(-1), 4);
        _db.ListeningSinceUtc = now.AddHours(-3);

        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.True(rate.Known);
        Assert.Equal(0f, rate.Score);
    }

    [Fact]
    public void ReceptionRate_JustConnectedWaitsBeforeJudging()
    {
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        Steady(now.AddDays(-1), 4);
        _db.ListeningSinceUtc = now.AddMinutes(-5);
        Direct(A, now.AddMinutes(-2), 3f);

        Assert.False(_db.GetReceptionRate(7, 2, now).Known);
    }

    // ── Mesh health score ────────────────────────────────────────────────────

    [Fact]
    public void Score_WithoutDataThereIsNoScore()
    {
        var health = _db.GetMeshHealthScore(7);
        Assert.Equal(LedState.NoData, health.State);
        Assert.False(health.RxKnown);
        Assert.False(health.ChannelUtilKnown);
        Assert.False(health.PathKnown);
        Assert.Equal(0f, health.Coverage);
        Assert.Equal(6, health.MissingParts.Count);
    }

    [Fact]
    public void ChannelUtil_OwnNodeAndDirectNeighboursWithFreshReadings()
    {
        var now = DateTime.UtcNow;
        _db.OwnNodeId = Me;
        Direct(A, now.AddMinutes(-20), 4f);                                   // A is a direct neighbour
        ViaMqtt(C, now.AddMinutes(-20));                                      // C only over the broker
        _db.InsertDeviceTelemetry(Me, now.AddMinutes(-5), 90, 4.0f, 10f, 1f, 100);
        _db.InsertDeviceTelemetry(A, now.AddMinutes(-30), 80, 3.9f, 20f, 1f, 100);
        _db.InsertDeviceTelemetry(B, now.AddHours(-5), 80, 3.9f, 60f, 1f, 100);     // stale and not direct
        _db.InsertDeviceTelemetry(C, now.AddMinutes(-10), 80, 3.9f, 90f, 1f, 100);  // another channel far away
        _db.InsertDeviceTelemetry(A, now.AddHours(-4), 80, 3.9f, 99f, 1f, 100);     // A's old reading

        var health = _db.GetMeshHealthScore(7);
        Assert.True(health.ChannelUtilKnown);
        Assert.Equal(2, health.ChannelUtilNodeCount);
        Assert.Equal(15f, health.ChannelUtilization, 1);
    }

    [Fact]
    public void Score_APartWithoutDataDoesNotCountAsPerfect()
    {
        var now = DateTime.UtcNow;
        _db.OwnNodeId = Me;
        _db.InsertDeviceTelemetry(Me, now.AddMinutes(-5), 90, 4.0f, 25f, 1f, 100);

        // Only the channel utilization is known and it sits at the firmware's limit.
        var health = _db.GetMeshHealthScore(7);
        Assert.Equal(0f, health.Score, 0);
        Assert.Equal(LedState.Alert, health.State);
        // One part of six: a fifth of the weight. A node with 100 % from this footing is not "excellent".
        Assert.Equal(0.20f, health.Coverage, 3);
        Assert.DoesNotContain("StrMeshPartChannel", health.MissingParts);
        Assert.Equal(5, health.MissingParts.Count);
    }

    // ── Traceroute data ──────────────────────────────────────────────────────

    private static TracerouteResult Trace(uint source, uint dest, uint requestId, DateTime at,
        uint[] forward, int[] snrTowards, uint[] back, int[] snrBack) => new()
    {
        RequestId = requestId, SourceNodeId = source, DestinationNodeId = dest, ReceivedAt = at.ToLocalTime(),
        RouteForward = forward.ToList(), SnrTowards = snrTowards.ToList(),
        RouteBack = back.ToList(), SnrBack = snrBack.ToList(),
    };

    private List<(long hopIndex, double? snrBack)> HopRows()
    {
        using var con = new SqliteConnection($"Data Source={_dbPath};");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT hop_index, snr_back FROM traceroute_hops ORDER BY id";
        var rows = new List<(long, double?)>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) rows.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetDouble(1)));
        return rows;
    }

    [Fact]
    public void Traceroute_DirectWayBackAfterARelayedWayOutIsStored()
    {
        var now = DateTime.UtcNow;
        _db.InsertTracerouteHops(Trace(Me, D, 1, now, new[] { A }, new[] { 20, 12 }, Array.Empty<uint>(), new[] { 8 }));

        // Way out: A, then D. Way back: straight to us. (Such a traceroute used to leave no row.)
        var back = Assert.Single(_db.GetRecentTracerouteResults(7));
        Assert.Equal(new[] { A }, back.RouteForward);
        Assert.Equal(new[] { 20, 12 }, back.SnrTowards);
        Assert.Empty(back.RouteBack);
        Assert.Equal(new[] { 8 }, back.SnrBack);
    }

    [Fact]
    public void Traceroute_UnknownSnrIsNotStoredAsMinus32()
    {
        var now = DateTime.UtcNow;
        _db.InsertTracerouteHops(Trace(Me, D, 1, now,
            new[] { A }, new[] { 20, 12 }, new[] { 0xFFFFFFFFu, B }, new[] { -128, 0, 16 }));

        var rows = HopRows();
        Assert.Equal(5, rows.Count);                        // way out: A, D; way back: unknown, B, us
        Assert.DoesNotContain(rows, r => r.snrBack is <= -31.0 or 0.0);
        var back = Assert.Single(_db.GetRecentTracerouteResults(7));
        Assert.True(TracerouteResult.IsNonRfSnr(back.SnrBack[0]));   // unknown hop
        Assert.True(TracerouteResult.IsNonRfSnr(back.SnrBack[1]));   // raw 0: did not reach this hop by radio
        Assert.Equal(16, back.SnrBack[2]);
    }

    [Fact]
    public void Traceroute_ComesBackAsItWasReceived_TwoRelaysAndDifferentWays()
    {
        // Out over A and B, back over C alone: the earlier format stored only C and paired it with
        // the way-out SNR of A.
        var now = DateTime.UtcNow;
        _db.InsertTracerouteHops(Trace(Me, D, 7, now, new[] { A, B }, new[] { 24, -20, 8 }, new[] { C }, new[] { -12, 30 }));

        var t = Assert.Single(_db.GetRecentTracerouteResults(7));
        Assert.Equal(Me, t.SourceNodeId);
        Assert.Equal(D, t.DestinationNodeId);
        Assert.Equal(new[] { A, B }, t.RouteForward);
        Assert.Equal(new[] { 24, -20, 8 }, t.SnrTowards);
        Assert.Equal(new[] { C }, t.RouteBack);
        Assert.Equal(new[] { -12, 30 }, t.SnrBack);
    }

    [Fact]
    public void Traceroute_DirectConnectionKeepsItsSnr()
    {
        var now = DateTime.UtcNow;
        _db.InsertTracerouteHops(Trace(Me, D, 9, now, Array.Empty<uint>(), new[] { 22 }, Array.Empty<uint>(), new[] { 18 }));

        var t = Assert.Single(_db.GetRecentTracerouteResults(7));
        Assert.Empty(t.RouteForward);
        Assert.Empty(t.RouteBack);
        Assert.Equal(new[] { 22 }, t.SnrTowards);
        Assert.Equal(new[] { 18 }, t.SnrBack);
    }

    /// <summary>A row as versions up to 1.7.4 wrote it: one per relay of the way back, no leg.</summary>
    private void LegacyHop(uint requestId, uint source, uint dest, DateTime at, int hopIndex, uint node, double? snrTowards, double? snrBack)
    {
        using var con = new SqliteConnection($"Data Source={_dbPath};");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"INSERT INTO traceroute_hops (request_id, source_node_id, dest_node_id, timestamp, hop_index, node_id, snr_towards, snr_back)
VALUES ($r, $s, $d, $t, $h, $n, $st, $sb)";
        cmd.Parameters.AddWithValue("$r", (long)requestId);
        cmd.Parameters.AddWithValue("$s", (long)source);
        cmd.Parameters.AddWithValue("$d", (long)dest);
        cmd.Parameters.AddWithValue("$t", new DateTimeOffset(at).ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$h", hopIndex);
        cmd.Parameters.AddWithValue("$n", (long)node);
        cmd.Parameters.AddWithValue("$st", snrTowards.HasValue ? snrTowards.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$sb", snrBack.HasValue ? snrBack.Value : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Traceroute_RowsOfTheEarlierFormatStayReadable()
    {
        var at = DateTime.UtcNow.AddHours(-3);
        LegacyHop(5, Me, D, at, 0, B, 5.0, 2.5);
        LegacyHop(5, Me, D, at, 1, A, 3.0, -4.0);

        var t = Assert.Single(_db.GetRecentTracerouteResults(7));
        Assert.Equal(new[] { B, A }, t.RouteBack);
        Assert.Equal(new[] { A, B }, t.RouteForward);       // approximated as the way back reversed
        Assert.Equal(new[] { 10, -16 }, t.SnrBack);
    }

    [Fact]
    public void RouteChanges_EarlierAndCurrentRowsDescribeTheSameRoute()
    {
        var t0 = DateTime.UtcNow.AddHours(-5);
        LegacyHop(1, Me, D, t0, 0, A, 2.0, 2.0);                                        // back over A
        _db.InsertTracerouteHops(Trace(Me, D, 2, t0.AddHours(1), new[] { A }, new[] { 8, 8 }, new[] { A }, new[] { 8, 8 }));
        LegacyHop(3, Me, C, t0, -1, C, null, null);                                     // direct, marker row
        _db.InsertTracerouteHops(Trace(Me, C, 4, t0.AddHours(1), Array.Empty<uint>(), new[] { 8 }, Array.Empty<uint>(), new[] { 8 }));

        Assert.Equal((0, 2), _db.GetRouteChanges(0, 7));
    }

    [Fact]
    public void RouteChanges_OnlyWithinTheSameSourceAndDestination()
    {
        var t0 = DateTime.UtcNow.AddHours(-10);
        // Two own nodes (the telemetry.db of a PC that connects to different devices) reach D over
        // different relays. Each of them is stable.
        for (uint i = 0; i < 3; i++)
        {
            _db.InsertTracerouteHops(Trace(Me, D, 10 + i, t0.AddHours(i * 2), new[] { A }, new[] { 8, 8 }, new[] { A }, new[] { 8, 8 }));
            _db.InsertTracerouteHops(Trace(C, D, 20 + i, t0.AddHours(i * 2 + 1), new[] { B }, new[] { 8, 8 }, new[] { B }, new[] { 8, 8 }));
        }
        Assert.Equal((0, 4), _db.GetRouteChanges(0, 7));

        // One real change for Me → D
        _db.InsertTracerouteHops(Trace(Me, D, 30, t0.AddHours(10), new[] { B }, new[] { 8, 8 }, new[] { B }, new[] { 8, 8 }));
        Assert.Equal((1, 5), _db.GetRouteChanges(0, 7));
    }

    [Fact]
    public void RouteChanges_TheShareDoesNotDependOnHowFastTraceroutesFollowEachOther()
    {
        // The same alternation between two relays, once within minutes and once over days: "changes per
        // hour" called the first unstable and the second calm.
        var now = DateTime.UtcNow;
        for (uint i = 0; i < 6; i++)
        {
            var relay = new[] { i % 2 == 0 ? A : B };
            _db.InsertTracerouteHops(Trace(Me, D, 100 + i, now.AddMinutes(-60 + i * 2), relay, new[] { 8, 8 }, relay, new[] { 8, 8 }));
            _db.InsertTracerouteHops(Trace(Me, C, 200 + i, now.AddDays(-6).AddHours(i * 20), relay, new[] { 8, 8 }, relay, new[] { 8, 8 }));
        }
        Assert.Equal((5, 5), _db.GetRouteChanges(D, 7));
        Assert.Equal((5, 5), _db.GetRouteChanges(C, 7));
    }

    [Fact]
    public void HopCost_DifferentLinksAreNotInstability()
    {
        var now = DateTime.UtcNow;
        for (int i = 0; i < 4; i++)
        {
            _db.UpsertRfLink(A, Me, 5f, "traceroute", now.AddHours(-i));     // a good link, steady
            _db.UpsertRfLink(D, A, -15f, "traceroute", now.AddHours(-i));    // a weak link, steady
        }

        // LongFast decodes down to -17.5 dB: a median of -5 dB leaves 12.5 dB of reserve.
        _db.SnrLimitDb = LoRaAirtime.SnrLimitDb(11);
        var longFast = _db.GetHopCost(0, 7);
        Assert.Equal(8, longFast.Samples);
        Assert.Equal(-5f, longFast.MedianSnr);
        Assert.Equal(12.5f, longFast.MarginDb);
        Assert.Equal(0.7f * (1f - 12.5f / 15f), longFast.Cost, 3);      // no scatter per link

        // ShortSlow stops at -10 dB: the same links have only 5 dB left.
        _db.SnrLimitDb = LoRaAirtime.SnrLimitDb(8);
        var shortSlow = _db.GetHopCost(0, 7);
        Assert.Equal(5f, shortSlow.MarginDb);
        Assert.Equal(0.7f * (1f - 5f / 15f), shortSlow.Cost, 3);
        Assert.True(shortSlow.Cost > longFast.Cost * 3);
    }

    [Fact]
    public void SegmentStats_ReadTheLinkInItsDirection()
    {
        var now = DateTime.UtcNow;
        // A traceroute out over A and B: the link A → B was measured by B.
        _db.UpsertRfLink(observer: B, neighbor: A, 4f, "traceroute", now.AddHours(-2));
        _db.UpsertRfLink(observer: B, neighbor: A, 8f, "traceroute", now.AddHours(-1));
        _db.UpsertRfLink(observer: A, neighbor: B, -9f, "traceroute", now.AddHours(-1));   // the way back

        var stats = _db.GetSegmentSnrStats(A, B);
        Assert.NotNull(stats);
        Assert.Equal(2, stats!.Count);
        Assert.Equal(6f, stats.Avg);
        Assert.Equal(new[] { 4f, 8f }, _db.GetSegmentSnrTimeSeries(A, B).Select(p => p.Snr).ToArray());
        Assert.Equal(-9f, _db.GetSegmentSnrStats(B, A)!.Avg);
        Assert.Null(_db.GetSegmentSnrStats(A, D));
    }
}
