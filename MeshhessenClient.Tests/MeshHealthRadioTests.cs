using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The parts of the "Net:" strip that rest on what the firmware reports about its own radio
/// (LocalStats: bad packets, noise floor, duplicates, cancelled relays), the transmit airtime against
/// the duty cycle, the decoding limit per modem preset, and the limits themselves.
/// </summary>
public class MeshHealthRadioTests : IDisposable
{
    private const uint Me = 0x11, A = 0xA1, B = 0xB2, C = 0xC3;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_radio_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;
    private readonly Dictionary<uint, string> _names = new();
    private readonly DateTime _now = new(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
    private uint _packetId = 1;

    public MeshHealthRadioTests()
    {
        _db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = Me };
    }

    public void Dispose()
    {
        _db.Dispose();
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    /// <summary>One LocalStats report of our own node. The counters count since boot.</summary>
    private void Stats(DateTime at, uint rx, uint bad, int noise = 0, uint dupe = 0, uint relay = 0, uint canceled = 0, uint dropped = 0) =>
        _db.InsertLocalStats(Me, at, new LocalStats
        {
            NumPacketsRx = rx, NumPacketsRxBad = bad, NoiseFloor = noise, NumRxDupe = dupe,
            NumTxRelay = relay, NumTxRelayCanceled = canceled, NumTxDropped = dropped,
        });

    // ── LocalStats ───────────────────────────────────────────────────────────

    [Fact]
    public void Radio_WithoutOwnNodeOrReportsThereIsNoVerdict()
    {
        Assert.Equal(LedState.NoData, _db.GetRadioHealth(7, _now).State);
        _db.OwnNodeId = 0;
        Stats(_now.AddMinutes(-30), 100, 10);
        Stats(_now.AddMinutes(-15), 200, 20);
        Assert.Equal(LedState.NoData, _db.GetRadioHealth(7, _now).State);
    }

    [Fact]
    public void Radio_SharesComeFromWhatWasAddedInTheWindow()
    {
        // Thousands of packets since boot, most of them long ago. The last hours added 200, 30 bad.
        Stats(_now.AddMinutes(-45), rx: 9000, bad: 500, dupe: 4000, relay: 1000, canceled: 900);
        Stats(_now.AddMinutes(-30), rx: 9100, bad: 512, dupe: 4040, relay: 1010, canceled: 910);
        Stats(_now.AddMinutes(-15), rx: 9200, bad: 530, dupe: 4080, relay: 1020, canceled: 920);

        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(200, radio.PacketsRx);
        Assert.Equal(15f, radio.BadSharePercent!.Value, 1);
        Assert.Equal(40f, radio.DupeSharePercent!.Value, 1);
        Assert.Equal(50f, radio.RelayCanceledSharePercent!.Value, 1);
        Assert.Equal(LedState.Good, radio.State);
        Assert.Equal(0f, radio.Penalty);
    }

    [Fact]
    public void Radio_ARebootIsNotCountedAsNegativeTraffic()
    {
        Stats(_now.AddMinutes(-150), rx: 5000, bad: 100);
        Stats(_now.AddMinutes(-135), rx: 5100, bad: 110);     // +100, 10 bad
        Stats(_now.AddMinutes(-120), rx: 40, bad: 4);         // rebooted: counters start again
        Stats(_now.AddMinutes(-105), rx: 140, bad: 14);       // +100, 10 bad
        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(200, radio.PacketsRx);
        Assert.Equal(10f, radio.BadSharePercent!.Value, 1);
    }

    [Fact]
    public void Radio_ManyBadPacketsTurnTheLedYellowThenRed()
    {
        Stats(_now.AddMinutes(-30), rx: 1000, bad: 100);
        Stats(_now.AddMinutes(-15), rx: 1100, bad: 135);      // 35 % bad
        Assert.Equal(LedState.Warning, _db.GetRadioHealth(7, _now).State);

        Stats(_now.AddMinutes(-5), rx: 1300, bad: 235);       // together 135 of 300 = 45 %
        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(LedState.Alert, radio.State);
        Assert.Equal(1f, radio.Penalty);
    }

    [Fact]
    public void Radio_ADroppedTransmissionIsWorthAWarning()
    {
        Stats(_now.AddMinutes(-30), rx: 1000, bad: 100);
        Stats(_now.AddMinutes(-15), rx: 1100, bad: 110, dropped: 2);
        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(2, radio.TxDropped);
        Assert.Equal(LedState.Warning, radio.State);
    }

    [Fact]
    public void Radio_NoiseFloorIsJudgedAgainstTheNodesOwnUsualLevel()
    {
        // Six days at -101 dBm, then the room gets louder.
        uint rx = 0;
        for (int h = 6 * 24; h > 3; h -= 6) Stats(_now.AddHours(-h), rx += 50, rx / 10, noise: -101);
        Stats(_now.AddMinutes(-40), rx += 50, rx / 10, noise: -96);
        Stats(_now.AddMinutes(-25), rx += 50, rx / 10, noise: -96);
        Stats(_now.AddMinutes(-10), rx += 50, rx / 10, noise: -95);

        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(-96f, radio.NoiseFloorNow);
        Assert.Equal(-101f, radio.NoiseFloorBaseline);
        Assert.Equal(5f, radio.NoiseRiseDb);
        Assert.Equal(LedState.Warning, radio.State);
        Assert.InRange(radio.Penalty, 0.4f, 0.6f);
    }

    // ── Duty cycle ───────────────────────────────────────────────────────────

    [Fact]
    public void DutyCycle_OwnAirtimeAgainstTheAllowanceOfTheRegion()
    {
        _db.DutyCyclePercent = 10f;                                              // EU868
        _db.InsertDeviceTelemetry(Me, _now.AddMinutes(-5), 90, 4.0f, 5f, 0.7f, 100);
        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(0.07f, radio.DutyShare!.Value, 3);
        Assert.Equal(LedState.Good, radio.State);

        _db.InsertDeviceTelemetry(Me, _now.AddMinutes(-2), 90, 4.0f, 5f, 6f, 100);   // 60 % of the allowance
        Assert.Equal(LedState.Warning, _db.GetRadioHealth(7, _now).State);

        _db.InsertDeviceTelemetry(Me, _now.AddMinutes(-1), 90, 4.0f, 5f, 9.5f, 100);
        Assert.Equal(LedState.Alert, _db.GetRadioHealth(7, _now).State);
    }

    [Fact]
    public void DutyCycle_ARegionWithoutLimitHasNothingToJudge()
    {
        _db.DutyCyclePercent = 100f;
        _db.InsertDeviceTelemetry(Me, _now.AddMinutes(-5), 90, 4.0f, 5f, 30f, 100);
        var radio = _db.GetRadioHealth(7, _now);
        Assert.Equal(30f, radio.AirUtilTx);
        Assert.Null(radio.DutyShare);
        Assert.Equal(LedState.NoData, radio.State);
    }

    [Fact]
    public void Score_BadPacketsAndDutyCycleTakePart()
    {
        _db.DutyCyclePercent = 10f;
        _db.InsertDeviceTelemetry(Me, _now.AddMinutes(-5), 90, 4.0f, 0f, 10f, 100);   // channel 0 %, airtime at the limit
        Stats(_now.AddMinutes(-30), rx: 1000, bad: 100);
        Stats(_now.AddMinutes(-15), rx: 1100, bad: 140);                              // 40 % bad: full penalty

        var health = _db.GetMeshHealthScore(7, _now);
        // Three parts have data: channel (weight 0.20, penalty 0), radio (0.15, 1), duty cycle (0.10, 1).
        Assert.Equal(100f * (1f - 0.25f / 0.45f), health.Score, 0);
        // ... and the value says so: 45 % of its weight has data, the three parts without are named.
        Assert.Equal(0.45f, health.Coverage, 3);
        Assert.Equal(new[] { "StrMeshPartPathCost", "StrMeshPartPathChange", "StrMeshPartReception" }, health.MissingParts);
        Assert.NotNull(health.Radio);
        Assert.Equal(LedState.Alert, health.Radio!.State);
    }

    // ── Antenna or interferer ────────────────────────────────────────────────

    private void FallingNeighbours(DateTime now)
    {
        foreach (var (node, start) in new[] { (A, 6f), (B, 4f), (C, 8f) })
            for (int i = 0; i <= 24; i++)
                _db.InsertPacketRx(node, _packetId++, now.AddHours(-144 + i * 6).AddMinutes(-10), start - 1.2f * (i / 4f), -90, 0, false);
    }

    [Fact]
    public void Antenna_ARisingNoiseFloorPointsToAnInterferer()
    {
        var now = DateTime.UtcNow;
        FallingNeighbours(now);
        uint rx = 0;
        for (int i = 0; i <= 24; i++)       // the noise floor climbs by 1 dB per day
            _db.InsertLocalStats(Me, now.AddHours(-144 + i * 6), new LocalStats { NumPacketsRx = rx += 50, NoiseFloor = -104 + i / 4 });

        var a = _db.GetSignalAnalysis(0, 6, 7, _names);
        Assert.Equal(LedState.Alert, a.AntennaLed);
        Assert.Equal(SnrLossCause.Interference, a.AntennaCause);
    }

    [Fact]
    public void Antenna_SteadyNoiseAndSteadyLevel_LeaveTheCauseOpen()
    {
        // The SNR falls, the noise floor does not move, and neither does the received level (the
        // packets of FallingNeighbours all carry -90 dBm). Until 1.7.4.3 this was called "own side".
        // Without a falling level nothing points to attenuation: the levels do not show the cause.
        // The cases where they do are in DiagnosticsScenarioTests.
        var now = DateTime.UtcNow;
        FallingNeighbours(now);
        uint rx = 0;
        for (int i = 0; i <= 24; i++)
            _db.InsertLocalStats(Me, now.AddHours(-144 + i * 6), new LocalStats { NumPacketsRx = rx += 50, NoiseFloor = -101 });

        var a = _db.GetSignalAnalysis(0, 6, 7, _names);
        Assert.Equal(LedState.Alert, a.AntennaLed);
        Assert.Equal(SnrLossCause.Unclear, a.AntennaCause);
    }

    // ── Limits and modem presets ─────────────────────────────────────────────

    [Theory]
    [InlineData(7, -7.5f)]
    [InlineData(8, -10f)]
    [InlineData(11, -17.5f)]
    [InlineData(12, -20f)]
    public void SnrLimit_PerSpreadingFactor(int sf, float expected) =>
        Assert.Equal(expected, LoRaAirtime.SnrLimitDb(sf));

    [Fact]
    public void SnrLimit_FromThePresetOrTheCustomSetting()
    {
        Assert.Equal(-10f, LoRaAirtime.SnrLimitDb(new Config.Types.LoRaConfig { UsePreset = true, ModemPreset = Config.Types.LoRaConfig.Types.ModemPreset.ShortSlow }));
        Assert.Equal(-17.5f, LoRaAirtime.SnrLimitDb(new Config.Types.LoRaConfig { UsePreset = true, ModemPreset = Config.Types.LoRaConfig.Types.ModemPreset.LongFast }));
        Assert.Equal(-12.5f, LoRaAirtime.SnrLimitDb(new Config.Types.LoRaConfig { UsePreset = false, SpreadFactor = 9 }));
        Assert.Equal(-17.5f, LoRaAirtime.SnrLimitDb(new Config.Types.LoRaConfig { UsePreset = false, SpreadFactor = 0 }));   // unset: LongFast
    }

    [Fact]
    public void DutyCycle_PerRegionAsInTheFirmware()
    {
        static Config.Types.LoRaConfig Cfg(Config.Types.LoRaConfig.Types.RegionCode region, bool over = false) =>
            new() { Region = region, OverrideDutyCycle = over };
        Assert.Equal(10f, LoRaAirtime.DutyCyclePercent(Cfg(Config.Types.LoRaConfig.Types.RegionCode.Eu868)));
        Assert.Equal(10f, LoRaAirtime.DutyCyclePercent(Cfg(Config.Types.LoRaConfig.Types.RegionCode.Eu433)));
        Assert.Equal(2.5f, LoRaAirtime.DutyCyclePercent(Cfg(Config.Types.LoRaConfig.Types.RegionCode.Eu866)));
        Assert.Equal(100f, LoRaAirtime.DutyCyclePercent(Cfg(Config.Types.LoRaConfig.Types.RegionCode.Us)));
        Assert.Equal(100f, LoRaAirtime.DutyCyclePercent(Cfg(Config.Types.LoRaConfig.Types.RegionCode.Eu868, over: true)));
    }

    [Fact]
    public void Limits_FollowTheLengthOfTheShortWindow()
    {
        // 6 dB across the window: -1 dB/h over six hours, -0.5 dB/h over twelve.
        Assert.Equal(-1f, MeshHealthThresholds.ShortFallingSlope(6));
        Assert.Equal(-0.5f, MeshHealthThresholds.ShortFallingSlope(12));
        Assert.Equal(-1.5f, MeshHealthThresholds.NeighborProblemSlope(6));
    }

    [Fact]
    public void Limits_ReceptionRateHasATolerance()
    {
        Assert.Equal(0f, MeshHealthThresholds.RxPenalty(1f));
        Assert.Equal(0f, MeshHealthThresholds.RxPenalty(0.75f));     // one window in three is this low
        Assert.Equal(0.5f, MeshHealthThresholds.RxPenalty(0.35f), 2);
        Assert.Equal(1f, MeshHealthThresholds.RxPenalty(0f));
    }

    [Fact]
    public void Limits_TheWeightsOfTheScoreAddUpToOne()
    {
        float sum = MeshHealthThresholds.WeightPathCost + MeshHealthThresholds.WeightPathChange
                  + MeshHealthThresholds.WeightReception + MeshHealthThresholds.WeightChannel
                  + MeshHealthThresholds.WeightRadio + MeshHealthThresholds.WeightDutyCycle;
        Assert.Equal(1f, sum, 4);
    }

    [Fact]
    public void Tooltip_RadioNamesWhatTheFirmwareReported()
    {
        static string Loc(string key) => key switch
        {
            "StrRadioBad"   => "bad {0:0}% of {1}",
            "StrRadioNoise" => "noise {0:0} ({1:+0;-0;0} vs {2:0})",
            "StrRadioDuty"  => "air {0:0.0} of {1:0.#}",
            _ => key,
        };
        var radio = new RadioHealth
        {
            PacketsRx = 200, BadSharePercent = 15f, NoiseFloorNow = -96f, NoiseFloorBaseline = -101f,
            AirUtilTx = 0.5f, DutyCyclePercent = 10f,
        };
        var text = MeshHealthText.Radio(radio, Loc);
        Assert.Contains("bad 15% of 200", text);
        Assert.Contains("noise -96 (+5 vs -101)", text);
        Assert.Contains("air 0" + System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "5 of 10", text);
        Assert.Equal("StrRadioNoData", MeshHealthText.Radio(new RadioHealth(), Loc));
    }
}
