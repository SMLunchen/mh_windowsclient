using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// One telemetry.db serves every device the client is connected to in turn. The "Net:" LEDs describe
/// the radio surroundings of the node that is connected NOW: what another own node heard at another
/// site must not enter its trends, its reception baseline or its paths. Found on 2026-12-17 when a
/// second device was connected to an instance that had recorded a first one.
/// </summary>
public class OwnNodeSeparationTests : IDisposable
{
    private const uint Home = 0x11, Attic = 0x22, A = 0xA1, B = 0xB2, D = 0xD4;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_own_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;
    private readonly Dictionary<uint, string> _names = new();
    private uint _packetId = 1;

    public OwnNodeSeparationTests() => _db = new TelemetryDatabaseService(_dbPath);

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private void Heard(uint receiver, uint from, DateTime utc, float snr) =>
        _db.InsertPacketRx(from, _packetId++, utc, snr, -90, hopCount: 0, wantAck: false, viaMqtt: false, rxNode: receiver);

    [Fact]
    public void Trends_OnlyWhatTheConnectedNodeHeard()
    {
        // The attic node hears A at +8 dB, the node at home hears it at -6 dB. Connected in turn, the
        // mixed series looked like a link that loses 14 dB whenever the device changes.
        var now = DateTime.UtcNow;
        for (int i = 0; i < 12; i++)
        {
            Heard(Attic, A, now.AddHours(-70 + i * 6), 8f);
            Heard(Home, A, now.AddHours(-67 + i * 6), -6f);
        }

        _db.OwnNodeId = Home;
        var home = _db.GetSingleNodeTrend(A, 6, 7, _names);
        Assert.NotNull(home);
        Assert.Equal(12, home!.PointCount);
        Assert.Equal(0f, home.LongSlope, 2);

        _db.OwnNodeId = Attic;
        Assert.Equal(12, Assert.Single(_db.GetNeighborSnrTrends(0, 6, 7, _names)).PointCount);
    }

    [Fact]
    public void ReceptionRate_BaselineOfTheConnectedNode()
    {
        // The attic node hears 60 packets an hour, the node at home 6.
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        for (int m = 0; m < 6 * 60; m++)
            Heard(Attic, A, now.AddDays(-1).AddMinutes(-m), 3f);
        for (int m = 0; m < 6 * 60; m += 10)
            Heard(Home, B, now.AddDays(-2).AddMinutes(-m).AddSeconds(-30), 3f);
        for (int m = 0; m < 180; m += 10)
            Heard(Home, B, now.AddMinutes(-m).AddSeconds(-30), 3f);

        _db.OwnNodeId = Home;
        _db.ListeningSinceUtc = now.AddHours(-3);
        var rate = _db.GetReceptionRate(7, 2, now);
        Assert.Equal(6f, rate.DayPerHour, 0);       // not the attic's 60
        Assert.Equal(1f, rate.Score, 1);
    }

    [Fact]
    public void LinkEvidence_ADirectNeighbourOfAnotherDeviceIsNotOurs()
    {
        var now = DateTime.UtcNow;
        Heard(Attic, A, now.AddMinutes(-30), 8f);                                             // the attic hears A directly
        _db.InsertPacketRx(A, _packetId++, now.AddMinutes(-20), 2f, -100, 3, false, false, Home);  // at home A comes over three hops

        var home = _db.GetLinkEvidence(Home);
        Assert.Null(home[A].LastDirectAt);
        Assert.Equal(3, home[A].LastRfHops);
        Assert.NotNull(_db.GetLinkEvidence(Attic)[A].LastDirectAt);
    }

    [Fact]
    public void Receptions_WithoutAReceiverCountForWhoeverIsConnected()
    {
        // Rows from before 1.7.4.1: the receiver was not recorded.
        var now = DateTime.UtcNow;
        for (int i = 0; i < 8; i++)
            _db.InsertPacketRx(A, _packetId++, now.AddHours(-40 + i * 5), 4f, -90, 0, false);

        _db.OwnNodeId = Home;
        Assert.NotNull(_db.GetSingleNodeTrend(A, 6, 7, _names));
        _db.OwnNodeId = 0;      // not connected yet: nothing is filtered
        Assert.NotNull(_db.GetSingleNodeTrend(A, 6, 7, _names));
    }

    private static TracerouteResult Trace(uint source, uint dest, uint requestId, DateTime at, uint relay, int snr) => new()
    {
        RequestId = requestId, SourceNodeId = source, DestinationNodeId = dest, ReceivedAt = at.ToLocalTime(),
        RouteForward = new() { relay }, SnrTowards = new() { snr, snr },
        RouteBack = new() { relay }, SnrBack = new() { snr, snr },
    };

    /// <summary>A traceroute as the client records it: the rows of its two legs and the link readings.</summary>
    private void Record(TracerouteResult t)
    {
        _db.InsertTracerouteHops(t);
        var at = t.ReceivedAt.ToUniversalTime();
        uint relay = t.RouteForward[0];
        _db.UpsertRfLink(relay, t.SourceNodeId, t.SnrTowards[0] / 4f, "traceroute", at);
        _db.UpsertRfLink(t.DestinationNodeId, relay, t.SnrTowards[1] / 4f, "traceroute", at);
        _db.UpsertRfLink(relay, t.DestinationNodeId, t.SnrBack[0] / 4f, "traceroute", at);
        _db.UpsertRfLink(t.SourceNodeId, relay, t.SnrBack[1] / 4f, "traceroute", at);
    }

    [Fact]
    public void Paths_OnlyTheTraceroutesOfTheConnectedNode()
    {
        var t0 = DateTime.UtcNow.AddHours(-20);
        // From home the links are weak (-8 dB), from the attic strong (+8 dB) and over another relay.
        for (uint i = 0; i < 3; i++)
        {
            Record(Trace(Home, D, 10 + i, t0.AddHours(i * 2), A, -32));
            Record(Trace(Attic, D, 20 + i, t0.AddHours(i * 2).AddMinutes(30), B, 32));
        }

        _db.OwnNodeId = Home;
        var home = _db.GetHopCost(0, 7);
        Assert.Equal(12, home.Samples);
        Assert.Equal(-8f, home.MedianSnr);
        Assert.Equal((0, 2), _db.GetRouteChanges(0, 7));
        Assert.Equal(3, _db.GetRecentTracerouteResults(7).Count(t => t.SourceNodeId == Home));

        _db.OwnNodeId = Attic;
        Assert.Equal(8f, _db.GetHopCost(0, 7).MedianSnr);

        _db.OwnNodeId = 0;      // not connected: everything, as before
        Assert.Equal(24, _db.GetHopCost(0, 7).Samples);
    }

    [Fact]
    public void Radio_ReadsTheReportsOfTheConnectedNode()
    {
        var now = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        void Stats(uint node, int minutesAgo, uint rx, uint bad, int noise) =>
            _db.InsertLocalStats(node, now.AddMinutes(-minutesAgo), new Meshtastic.Protobufs.LocalStats
                { NumPacketsRx = rx, NumPacketsRxBad = bad, NoiseFloor = noise });
        Stats(Attic, 30, 1000, 100, -104); Stats(Attic, 15, 1100, 105, -104);     // 5 % bad
        Stats(Home, 30, 500, 100, -92);    Stats(Home, 15, 600, 145, -92);        // 45 % bad

        _db.OwnNodeId = Attic;
        Assert.Equal(5f, _db.GetRadioHealth(7, now).BadSharePercent!.Value, 1);
        Assert.Equal(-104f, _db.GetRadioHealth(7, now).NoiseFloorNow);
        _db.OwnNodeId = Home;
        Assert.Equal(LedState.Alert, _db.GetRadioHealth(7, now).State);
    }
}
