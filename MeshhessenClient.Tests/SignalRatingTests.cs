using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Xunit;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;

namespace MeshhessenClient.Tests;

/// <summary>
/// An SNR is rated by its reserve above the decoding limit of the mesh's modem preset, everywhere in
/// the client. Before, node list and tiles called everything below -5 dB "weak" while the hop cost of
/// the same link, which worked with the reserve, called it solid (handbook review of 2026-12-17).
/// </summary>
public class SignalRatingTests
{
    [Theory]
    // The review's example: one reception at -8 dB under six presets.
    [InlineData(7,  SnrReserveLevel.BelowLimit)]   // ShortFast:  -0.5 dB
    [InlineData(8,  SnrReserveLevel.Marginal)]     // ShortSlow:  +2 dB
    [InlineData(9,  SnrReserveLevel.Marginal)]     // MediumFast: +4.5 dB
    [InlineData(10, SnrReserveLevel.Sufficient)]   // MediumSlow: +7 dB
    [InlineData(11, SnrReserveLevel.Sufficient)]   // LongFast:   +9.5 dB
    [InlineData(12, SnrReserveLevel.Good)]         // LongSlow:   +12 dB
    public void TheSameReadingRatesDifferentlyPerPreset(int sf, SnrReserveLevel expected)
    {
        float reserve = -8f - LoRaAirtime.SnrLimitDb(sf);
        Assert.Equal(expected, SignalRating.LevelOfReserve(reserve));
    }

    [Theory]
    [InlineData(15f, SnrReserveLevel.VeryGood)]
    [InlineData(14.9f, SnrReserveLevel.Good)]
    [InlineData(10f, SnrReserveLevel.Good)]
    [InlineData(5f, SnrReserveLevel.Sufficient)]
    [InlineData(0f, SnrReserveLevel.Marginal)]
    [InlineData(-0.1f, SnrReserveLevel.BelowLimit)]
    public void Steps(float reserveDb, SnrReserveLevel expected) =>
        Assert.Equal(expected, SignalRating.LevelOfReserve(reserveDb));

    [Fact]
    public void ColoursAndScaleFollowTheLimitOfTheConnectedNode()
    {
        float before = SignalRating.SnrLimitDb;
        try
        {
            int raised = 0;
            void Count() => raised++;
            SignalRating.LimitChanged += Count;

            SignalRating.SnrLimitDb = LoRaAirtime.SnrLimitDb(11);          // LongFast: -17.5 dB
            Assert.Equal(9.5f, SignalRating.ReserveDb(-8f), 2);
            Assert.Equal("#FFC107", SignalRating.ColorHex(-8f));           // sufficient: yellow
            Assert.Equal(9.5f / 15f, SignalRating.Scale(-8f), 3);

            SignalRating.SnrLimitDb = LoRaAirtime.SnrLimitDb(7);           // ShortFast: -7.5 dB
            Assert.Equal("#F44336", SignalRating.ColorHex(-8f));           // below the limit: red
            Assert.Equal(0f, SignalRating.Scale(-8f));
            Assert.Equal("#4CAF50", SignalRating.ColorHex(8f));            // 15.5 dB reserve: green
            Assert.Equal(1f, SignalRating.Scale(8f));

            SignalRating.SnrLimitDb = LoRaAirtime.SnrLimitDb(7);           // same value again: no event
            SignalRating.LimitChanged -= Count;
            Assert.True(raised is 1 or 2);                                 // 1 when the suite started on LongFast
        }
        finally
        {
            SignalRating.SnrLimitDb = before;
        }
    }

    [Fact]
    public void EveryLevelHasAName()
    {
        var keys = Enum.GetValues<SnrReserveLevel>().Select(SignalRating.LabelKey).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.All(keys, k => Assert.StartsWith("StrSnrLevel", k));
    }

    // ── Band of the connected node, for the Fresnel zone of the elevation profile ──

    [Fact]
    public void Frequency_FromTheRegionOrTheOverride()
    {
        Config.Types.LoRaConfig Lora(Region r, float over = 0) => new() { Region = r, OverrideFrequency = over };
        Assert.Equal(869.525, LoRaAirtime.CenterFrequencyMhz(Lora(Region.Eu868)), 3);
        Assert.Equal(433.5, LoRaAirtime.CenterFrequencyMhz(Lora(Region.Eu433)), 3);
        Assert.Equal(915.0, LoRaAirtime.CenterFrequencyMhz(Lora(Region.Us)), 3);
        Assert.Equal(2441.75, LoRaAirtime.CenterFrequencyMhz(Lora(Region.Lora24)), 3);
        Assert.Equal(LoRaAirtime.DefaultFrequencyMhz, LoRaAirtime.CenterFrequencyMhz(Lora(Region.Unset)), 3);
        Assert.Equal(868.1, LoRaAirtime.CenterFrequencyMhz(Lora(Region.Eu868, 868.1f)), 3);
    }
}
