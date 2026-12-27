namespace MeshhessenClient.Services.Observatory;

/// <summary>
/// What a directional antenna does away from its main direction, as far as two numbers can say it: the
/// beam width (the angle between the two directions where the gain is 3 dB down) and the compass bearing
/// of the main lobe. The usual parabolic approximation of a main lobe is used (the sector pattern of
/// 3GPP TR 36.814): <c>12 · (angle off the main direction / beam width)²</c> dB, which is 3 dB at half
/// the beam width, capped at a front-to-back ratio. Side lobes, the elevation pattern and what a mast or
/// a wall does to it are not in the two numbers, so the cap is a careful one: reflections fill the back
/// of an antenna further than its data sheet says. It follows the beam width, because a narrower beam
/// comes with a deeper back: panels and short Yagis (90° and wider) are sold with about 15 dB, long Yagis
/// with a beam of 30° with 20 to 25 dB.
/// </summary>
public static class AntennaPattern
{
    /// <summary>The least a directional antenna loses towards its back, in dB below the main lobe: a wide beam.</summary>
    public const double FrontToBackDb = 15;
    /// <summary>The most it loses: a narrow beam of 30° and less.</summary>
    public const double MaxFrontToBackDb = 25;

    /// <summary>What an antenna of this beam width loses towards its side and back at most: 15 dB from
    /// 90° on, one dB more for every 6° the beam is narrower, 25 dB at 30°.</summary>
    public static double FrontToBackFor(double beamAngle) => Math.Clamp(FrontToBackDb + (90 - beamAngle) / 6, FrontToBackDb, MaxFrontToBackDb);

    /// <summary>Beam width and main direction are both known, and the beam is not a full circle.</summary>
    public static bool IsDirectional(double? beamAngle, double? orientation) =>
        beamAngle is > 0 and < 360 && orientation is double o && !double.IsNaN(o);

    /// <summary>What the antenna loses towards a compass bearing against its main direction, in dB.
    /// 0 for an antenna that is not directional, or whose direction is not known.</summary>
    public static double LossDb(double? beamAngle, double? orientation, double bearing)
    {
        if (!IsDirectional(beamAngle, orientation)) return 0;
        double off = Math.Abs(((bearing - orientation!.Value) % 360 + 540) % 360 - 180);
        double x = off / beamAngle!.Value;
        return Math.Min(12 * x * x, FrontToBackFor(beamAngle.Value));
    }

    /// <summary>Compass bearing from one point towards another: 0 = north, 90 = east.</summary>
    public static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double dLon = (lon2 - lon1) * Math.PI / 180, a = lat1 * Math.PI / 180, b = lat2 * Math.PI / 180;
        double y = Math.Sin(dLon) * Math.Cos(b);
        double x = Math.Cos(a) * Math.Sin(b) - Math.Sin(a) * Math.Cos(b) * Math.Cos(dLon);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    /// <summary>Which of the sixteen compass points a bearing lies nearest to: 0 = N, 1 = NNE, … 15 = NNW.</summary>
    public static int CompassPoint(double degrees) => (int)Math.Round(((degrees % 360) + 360) % 360 / 22.5) % 16;

    private static readonly Dictionary<string, double> Shorthand = new()
    {
        ["n"] = 0, ["nne"] = 22.5, ["ne"] = 45, ["ene"] = 67.5, ["e"] = 90, ["ese"] = 112.5, ["se"] = 135, ["sse"] = 157.5,
        ["s"] = 180, ["ssw"] = 202.5, ["sw"] = 225, ["wsw"] = 247.5, ["w"] = 270, ["wnw"] = 292.5, ["nw"] = 315, ["nnw"] = 337.5,
    };

    // German and English words and the German shorthands (o = east), as the map's own form accepts them.
    private static readonly Dictionary<string, double> Words = new()
    {
        ["norden"] = 0, ["north"] = 0, ["nord"] = 0,
        ["nno"] = 22.5, ["nordnordost"] = 22.5,
        ["no"] = 45, ["nordost"] = 45, ["northeast"] = 45,
        ["ono"] = 67.5, ["ostnordost"] = 67.5,
        ["osten"] = 90, ["ost"] = 90, ["east"] = 90, ["o"] = 90,
        ["oso"] = 112.5, ["ostsuedost"] = 112.5,
        ["suedost"] = 135, ["southeast"] = 135, ["so"] = 135,
        ["sso"] = 157.5, ["suedsuedost"] = 157.5,
        ["sueden"] = 180, ["sued"] = 180, ["south"] = 180,
        ["suedsuedwest"] = 202.5,
        ["suedwest"] = 225, ["southwest"] = 225,
        ["westsuedwest"] = 247.5,
        ["westen"] = 270, ["west"] = 270,
        ["westnordwest"] = 292.5,
        ["nordwest"] = 315, ["northwest"] = 315,
        ["nordnordwest"] = 337.5,
    };

    /// <summary>
    /// The main direction as the community map delivers it: one of sixteen compass shorthands ("nne"), a
    /// number of degrees, or a word ("Nord", "NO", "Süd-Ost"). Degrees from 0 to below 360, or null when
    /// the text names no direction.
    /// </summary>
    public static double? ParseOrientation(string? text)
    {
        string raw = (text ?? string.Empty).Trim().ToLowerInvariant();
        if (raw.Length == 0) return null;
        if (Shorthand.TryGetValue(raw, out double point)) return point;
        int at = raw.IndexOfAny("0123456789".ToCharArray());
        if (at >= 0)
        {
            // a number anywhere in the text is taken as degrees ("90°", "ca. 135 Grad")
            int end = at;
            while (end < raw.Length && (char.IsDigit(raw[end]) || raw[end] is '.' or ',')) end++;
            string number = (at > 0 && raw[at - 1] == '-' ? "-" : string.Empty) + raw[at..end].Replace(',', '.').TrimEnd('.');
            return double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double deg)
                && !double.IsNaN(deg) && !double.IsInfinity(deg) ? ((deg % 360) + 360) % 360 : null;
        }
        string folded = new string(raw.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss").Where(c => c is >= 'a' and <= 'z').ToArray());   // i18n-ok: folds the umlauts of a typed compass word
        if (Shorthand.TryGetValue(folded, out point)) return point;
        return Words.TryGetValue(folded, out double word) ? word : null;
    }
}
