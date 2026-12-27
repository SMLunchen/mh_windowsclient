using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Microsoft.Data.Sqlite;
using Xunit;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;

namespace MeshhessenClient.Tests;

/// <summary>
/// Second handbook review of 2026-12-17. Two things the "Net:" strip could not know before:
/// a node that changed its radio settings is in another radio environment afterwards, so its older
/// recordings must not enter trends, baselines and link reserves; and the SNR trend only sees packets
/// that arrive, so a neighbour that is heard far less often than usual looks stable or even better.
/// </summary>
public class AnalysisPeriodTests : IDisposable
{
    private const uint Me = 0x11, Other = 0x22, A = 0xA1, B = 0xB2, C = 0xC3;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_period_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;
    private readonly Dictionary<uint, string> _names = new() { [A] = "Alpha", [B] = "Bravo", [C] = "Charlie" };
    private uint _packetId = 1;

    public AnalysisPeriodTests() => _db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = Me };

    public void Dispose()
    {
        _db.Dispose();
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private void Heard(uint from, DateTime utc, float snr) =>
        _db.InsertPacketRx(from, _packetId++, utc, snr, -90, hopCount: 0, wantAck: false, viaMqtt: false, rxNode: Me);

    private static Config.Types.LoRaConfig Lora(ModemPreset preset, uint hopLimit = 3, int txPower = 27) => new()
    {
        Region = Region.Eu868, UsePreset = true, ModemPreset = preset, HopLimit = hopLimit, TxPower = txPower,
    };

    // ── Radio settings signature ────────────────────────────────────────────

    [Fact]
    public void Signature_ChangesWithWhatTheNodeHears_NotWithHopLimitOrPower()
    {
        string longFast = LoRaAirtime.RadioSettingsSignature(Lora(ModemPreset.LongFast));
        Assert.Equal(longFast, LoRaAirtime.RadioSettingsSignature(Lora(ModemPreset.LongFast, hopLimit: 7, txPower: 10)));
        Assert.NotEqual(longFast, LoRaAirtime.RadioSettingsSignature(Lora(ModemPreset.ShortSlow)));

        var custom = new Config.Types.LoRaConfig { Region = Region.Eu868, UsePreset = false, SpreadFactor = 7, Bandwidth = 250, CodingRate = 5 };
        Assert.Contains("SF7", LoRaAirtime.RadioSettingsSignature(custom));
        var region = Lora(ModemPreset.LongFast); region.Region = Region.Us;
        Assert.NotEqual(longFast, LoRaAirtime.RadioSettingsSignature(region));
        var slot = Lora(ModemPreset.LongFast); slot.ChannelNum = 4;
        Assert.NotEqual(longFast, LoRaAirtime.RadioSettingsSignature(slot));
    }

    // ── Analysis period ─────────────────────────────────────────────────────

    [Fact]
    public void FirstSightingKeepsTheHistory_AChangeStartsANewPeriod()
    {
        var now = DateTime.UtcNow;
        // A was heard at +6 dB on LongFast for five days, then the node moved to ShortSlow two days ago
        // and hears A at -4 dB. Across the change that is a "loss" of 10 dB that never happened.
        // The oldest reception lies one hour inside the seven days, not on their edge: the database takes its
        // own clock in whole seconds, and on a slow runner the second turned over between here and the query.
        for (int h = 167; h > 48; h -= 4) Heard(A, now.AddHours(-h), 6f);
        for (int h = 46; h > 0; h -= 4)  Heard(A, now.AddHours(-h), -4f);

        string longFast = LoRaAirtime.RadioSettingsSignature(Lora(ModemPreset.LongFast));
        string shortSlow = LoRaAirtime.RadioSettingsSignature(Lora(ModemPreset.ShortSlow));

        // First sighting: nobody knows since when the node has run these settings. Nothing is cut.
        Assert.False(_db.NoteRadioSettings(longFast, now.AddDays(-7)));
        Assert.Null(_db.AnalysisEpochUtc);
        int all = Assert.Single(_db.GetNeighborSnrTrends(0, 6, 7, _names)).PointCount;
        Assert.Equal(42, all);
        Assert.False(_db.NoteRadioSettings(longFast, now.AddDays(-3)));        // the same settings again: nothing
        Assert.Null(_db.AnalysisEpochUtc);

        // Other settings: a new period starts at that moment.
        Assert.True(_db.NoteRadioSettings(shortSlow, now.AddHours(-47)));
        Assert.NotNull(_db.AnalysisEpochUtc);
        var trend = Assert.Single(_db.GetNeighborSnrTrends(0, 6, 7, _names));
        Assert.Equal(12, trend.PointCount);                                    // only what was heard since
        Assert.Equal(0f, trend.LongSlope, 2);                                  // level, no invented loss
        Assert.Equal(12, _db.GetSingleNodeTrend(A, 6, 7, _names)!.PointCount);

        var health = _db.GetMeshHealthScore(7);
        Assert.NotNull(health.AnalysisSinceUtc);                               // the tooltip says why the window is short
        Assert.InRange(health.ObservedDays, 1.8f, 2.0f);
        Assert.Equal(1, health.DirectNeighbors);

        // The period belongs to the node: another own device has its own history, and it survives a restart.
        _db.OwnNodeId = Other;
        Assert.Null(_db.AnalysisEpochUtc);
        _db.OwnNodeId = Me;
        Assert.NotNull(_db.AnalysisEpochUtc);
        using var again = new TelemetryDatabaseService(_dbPath) { OwnNodeId = Me };
        Assert.Equal(_db.AnalysisEpochUtc, again.AnalysisEpochUtc);
    }

    [Fact]
    public void WithoutAChange_TheWindowIsNotCutAndTheTooltipSaysNothing()
    {
        var now = DateTime.UtcNow;
        for (int h = 100; h > 0; h -= 5) Heard(A, now.AddHours(-h), 3f);
        _db.NoteRadioSettings(LoRaAirtime.RadioSettingsSignature(Lora(ModemPreset.ShortSlow)));
        var health = _db.GetMeshHealthScore(7);
        Assert.Null(health.AnalysisSinceUtc);
        Assert.InRange(health.ObservedDays, 4.1f, 4.2f);

        // A change that lies before the window does not shorten it either.
        Assert.True(_db.NoteRadioSettings(LoRaAirtime.RadioSettingsSignature(Lora(ModemPreset.LongFast)), now.AddDays(-30)));
        Assert.Null(_db.GetMeshHealthScore(7).AnalysisSinceUtc);
    }

    [Fact]
    public void HopCost_OnlyCountsLinkReadingsOfTheCurrentPeriod()
    {
        var now = DateTime.UtcNow;
        void Trace(uint requestId, DateTime at, int snrQ4)
        {
            var t = new TracerouteResult
            {
                RequestId = requestId, SourceNodeId = Me, DestinationNodeId = B, ReceivedAt = at.ToLocalTime(),
                RouteForward = new() { A }, SnrTowards = new() { snrQ4, snrQ4 },
                RouteBack = new() { A }, SnrBack = new() { snrQ4, snrQ4 },
            };
            _db.InsertTracerouteHops(t);
            _db.UpsertRfLink(A, Me, snrQ4 / 4f, "traceroute", at);
            _db.UpsertRfLink(B, A, snrQ4 / 4f, "traceroute", at);
        }
        Trace(1, now.AddDays(-4), 40);      // +10 dB before the change
        Trace(2, now.AddHours(-5), -24);    // -6 dB since

        _db.NoteRadioSettings("EU_868|LongFast|slot0|f0", now.AddDays(-6));
        Assert.Equal(4, _db.GetHopCost(0, 7).Samples);
        _db.NoteRadioSettings("EU_868|ShortSlow|slot0|f0", now.AddDays(-1));
        var cost = _db.GetHopCost(0, 7);
        Assert.Equal(2, cost.Samples);
        Assert.Equal(-6f, cost.MedianSnr);
    }
}
