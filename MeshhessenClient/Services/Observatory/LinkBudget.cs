namespace MeshhessenClient.Services.Observatory;

/// <summary>What the radios at the two ends of a planned link are set to.</summary>
/// <param name="TxPowerDbm">Transmit power of a new node.</param>
/// <param name="CableLossDb">Loss between a new node's radio and its antenna.</param>
/// <param name="SensitivityDbm">Sensitivity of the modem setting the mesh runs (see <see cref="LinkBudget.SensitivityDbm"/>).</param>
public sealed record LinkSettings(double TxPowerDbm = LinkBudget.ReferenceTxDbm, double CableLossDb = 0,
    double SensitivityDbm = double.NaN, string Preset = "")
{
    public double Sensitivity => double.IsNaN(SensitivityDbm) ? LinkBudget.ReferenceSensitivityDbm : SensitivityDbm;
}

/// <summary>
/// The link budget of a planned link: transmit power, cable, antenna gains and the sensitivity of the
/// modem setting, as a margin in dB. The terms are those of the Meshtastic Site Planner
/// (https://github.com/meshtastic/meshtastic-site-planner, GPL-3.0): power in, gains and losses along the
/// way, compared with what the receiver needs.
///
/// The path loss is not the free-space figure of a textbook budget. Free space with terrain diffraction
/// leaves tens of dB of margin on links that in the observed mesh do not exist: buildings, trees, low
/// and indoor antennas eat it. So the budget stands on the score of <see cref="LinkPredictor"/>, which
/// was fitted to observed links, and is anchored there: 0 dB of margin is where links practically end
/// (<see cref="LinkPredictor.PossibleScore"/>: beyond it about one pair in a hundred was observed), and
/// <see cref="PlausibleMarginDb"/> is where half of the observed links lie. The anchor holds for the
/// setup the fit was made on (<see cref="ReferenceTxDbm"/>, <see cref="ReferenceSf"/> /
/// <see cref="ReferenceBwKhz"/>); every dB of power, cable or sensitivity away from it moves the margin
/// by a dB, as in any link budget.
/// </summary>
public static class LinkBudget
{
    /// <summary>Noise figure of the receiver (Semtech SX126x data sheet figures follow from it).</summary>
    public const double NoiseFigureDb = 6;
    /// <summary>Transmit power the fit stands for: what an SX1262 delivers without an amplifier.</summary>
    public const double ReferenceTxDbm = 22;
    /// <summary>Modem setting of the mesh the fit was made on (Hesse, ShortSlow).</summary>
    public const int ReferenceSf = 8;
    public const double ReferenceBwKhz = 250;
    public static double ReferenceSensitivityDbm => SensitivityDbm(ReferenceSf, ReferenceBwKhz);
    /// <summary>Margin from which a link counts as plausible.</summary>
    public const double PlausibleMarginDb = LinkPredictor.PossibleScore - LinkPredictor.PlausibleScore;

    /// <summary>Sensitivity of a LoRa receiver: thermal noise in the bandwidth, the noise figure, and
    /// the SNR the spreading factor still decodes. SF7 at 125 kHz gives −124.5 dBm, SF12 −137 dBm.</summary>
    public static double SensitivityDbm(int sf, double bwKhz) =>
        -174 + 10 * Math.Log10(Math.Max(1, bwKhz) * 1000) + NoiseFigureDb + LoRaAirtime.SnrLimitDb(sf);

    /// <summary>
    /// What the settings of a link add to its score against the reference, in dB (positive = worse).
    /// A link has to work in both directions, so the weaker transmitter counts; a cable costs in both.
    /// An existing node is taken with the reference power and no cable: what it runs is not known.
    /// </summary>
    public static double OffsetDb(LinkSettings s, bool firstIsNew, bool secondIsNew)
    {
        double tx1 = firstIsNew ? s.TxPowerDbm : ReferenceTxDbm, tx2 = secondIsNew ? s.TxPowerDbm : ReferenceTxDbm;
        double cables = (firstIsNew ? s.CableLossDb : 0) + (secondIsNew ? s.CableLossDb : 0);
        return s.Sensitivity - ReferenceSensitivityDbm + cables - (Math.Min(tx1, tx2) - ReferenceTxDbm);
    }

    /// <summary>Margin of a computed link whose score already carries the settings.</summary>
    public static double MarginDb(double score) => LinkPredictor.PossibleScore - score;
}
