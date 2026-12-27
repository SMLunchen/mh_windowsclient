namespace MeshhessenClient.Models;

/// <summary>How much room an SNR reading leaves above the decoding limit of the mesh's modem settings.</summary>
public enum SnrReserveLevel { VeryGood, Good, Sufficient, Marginal, BelowLimit }

/// <summary>
/// One rule for every place that rates an SNR: the reserve above the decoding limit, not the bare value.
/// LoRa decodes below the noise, and how far depends on the spreading factor: -7.5 dB at SF7, -20 dB at
/// SF12. A reading of -8 dB is therefore a link at its limit on ShortFast and a solid one with 9.5 dB to
/// spare on LongFast. The fixed steps the client used before (red below -5 dB) rated the same link
/// differently from the hop cost, which already worked with the reserve.
/// The steps are rules of thumb, not packet error rates.
/// </summary>
public static class SignalRating
{
    /// <summary>LongFast (SF11), the firmware's default preset. Used until the connected node told us its own.</summary>
    public const float DefaultSnrLimitDb = -17.5f;

    public const float VeryGoodReserveDb   = 15f;
    public const float GoodReserveDb       = 10f;
    public const float SufficientReserveDb = 5f;

    private static float _snrLimitDb = DefaultSnrLimitDb;

    /// <summary>Decoding limit of the connected node's modem settings (see LoRaAirtime.SnrLimitDb).</summary>
    public static float SnrLimitDb
    {
        get => _snrLimitDb;
        set
        {
            if (Math.Abs(_snrLimitDb - value) < 0.01f) return;
            _snrLimitDb = value;
            LimitChanged?.Invoke();
        }
    }

    /// <summary>Raised when another preset changes the limit, so shown colours can be recomputed.</summary>
    public static event Action? LimitChanged;

    public static float ReserveDb(float snr) => snr - _snrLimitDb;

    public static SnrReserveLevel Level(float snr) => LevelOfReserve(ReserveDb(snr));

    public static SnrReserveLevel LevelOfReserve(float reserveDb) => reserveDb switch
    {
        >= VeryGoodReserveDb   => SnrReserveLevel.VeryGood,
        >= GoodReserveDb       => SnrReserveLevel.Good,
        >= SufficientReserveDb => SnrReserveLevel.Sufficient,
        >= 0f                  => SnrReserveLevel.Marginal,
        _                      => SnrReserveLevel.BelowLimit,
    };

    /// <summary>Resource key of the level's name ("Very good" … "Below the decoding limit").</summary>
    public static string LabelKey(SnrReserveLevel level) => level switch
    {
        SnrReserveLevel.VeryGood   => "StrSnrLevelVeryGood",
        SnrReserveLevel.Good       => "StrSnrLevelGood",
        SnrReserveLevel.Sufficient => "StrSnrLevelSufficient",
        SnrReserveLevel.Marginal   => "StrSnrLevelMarginal",
        _                          => "StrSnrLevelBelowLimit",
    };

    /// <summary>Colour of the level for dots and tiles.</summary>
    public static string ColorHex(float snr) => Level(snr) switch
    {
        SnrReserveLevel.VeryGood   => Services.DataColors.ScaleVeryGood,
        SnrReserveLevel.Good       => Services.DataColors.ScaleGood,
        SnrReserveLevel.Sufficient => Services.DataColors.ScaleMiddle,
        SnrReserveLevel.Marginal   => Services.DataColors.ScaleMarginal,
        _                          => Services.DataColors.ScaleBad,
    };

    /// <summary>Position on a red-yellow-green scale: 0 at the decoding limit, 1 from 15 dB reserve.</summary>
    public static float Scale(float snr) => Math.Clamp(ReserveDb(snr) / VeryGoodReserveDb, 0f, 1f);
}
