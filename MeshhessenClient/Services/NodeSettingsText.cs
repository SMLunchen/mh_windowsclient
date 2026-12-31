using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Google.Protobuf;

namespace MeshhessenClient.Services;

/// <summary>
/// Numbers of the node settings as a person types them. Every reader here says "cannot be read" instead of
/// returning zero: until 1.7.4.5 a typo in a number field was written to the node as 0 (or, for the hop
/// limit, as 3) without a word, and a German system read "869.525" as 869525.
/// </summary>
public static class SettingsNumber
{
    /// <summary>A whole number without sign, digits only.</summary>
    public static bool TryUInt(string? text, out uint value)
    {
        value = 0;
        string s = (text ?? string.Empty).Trim();
        return s.Length > 0 && s.All(c => c is >= '0' and <= '9') &&
               uint.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>A whole number, a leading minus allowed.</summary>
    public static bool TryInt(string? text, out int value)
    {
        value = 0;
        string s = (text ?? string.Empty).Trim();
        return Regex.IsMatch(s, @"^-?\d+$") &&
               int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>A decimal number with a comma or a point as decimal separator, on any system language, and
    /// never a thousands separator: "869,525" and "869.525" are both 869.525, "1.234,5" is unreadable.</summary>
    public static bool TryDecimal(string? text, out double value)
    {
        value = 0;
        string s = (text ?? string.Empty).Trim();
        if (!Regex.IsMatch(s, @"^[+-]?(\d+([.,]\d*)?|[.,]\d+)$")) return false;
        return double.TryParse(s.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                   CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    /// <summary>Like <see cref="TryDecimal"/>, as the 32-bit float the protocol stores.</summary>
    public static bool TryFloat(string? text, out float value)
    {
        value = 0;
        if (!TryDecimal(text, out double d)) return false;
        value = (float)d;
        return float.IsFinite(value);
    }

    /// <summary>The shortest text that reads back as exactly this float: 869.4625 stays 869.4625 (it used to
    /// be shown as 869.463 and written back as that).</summary>
    public static string Float(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A number written as 0x40 or as 64.</summary>
    public static bool TryHexOrDecimal(string? text, out uint value)
    {
        value = 0;
        string s = (text ?? string.Empty).Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return s.Length > 2 && s.Length <= 10 && s.Skip(2).All(Uri.IsHexDigit) &&
                   uint.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        return TryUInt(s, out value);
    }

    /// <summary>A Bluetooth PIN is six digits, leading zeros included.</summary>
    public static string Pin(uint pin) => pin.ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>Exactly six digits.</summary>
    public static bool TryPin(string? text, out uint pin)
    {
        pin = 0;
        string s = (text ?? string.Empty).Trim();
        return s.Length == 6 && TryUInt(s, out pin);
    }

    /// <summary>Degrees as the protocol stores them (× 1e7, rounded, not cut off).</summary>
    public static int DegreesE7(double degrees) => (int)Math.Round(degrees * 1e7, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Durations of the node settings: <c>90</c>, <c>90s</c>, <c>15m</c>, <c>1h30m</c>, <c>1,5h</c>,
/// <c>1.5h</c>, <c>2d</c>. Anything else is unreadable; the old reader took the digits it could find, so
/// "5 Stunden" became five seconds and "abc" became 0.
/// </summary>
public static class DurationText
{
    /// <summary>The firmware's "never" (<c>MAX_INTERVAL</c> = INT32_MAX; some defaults use UINT32_MAX).</summary>
    public const uint Never = int.MaxValue;

    public static bool IsNever(uint seconds) => seconds >= Never;

    private static readonly Regex Token = new(@"(\d+(?:[.,]\d+)?)([dhms])", RegexOptions.Compiled);
    private static readonly Regex Whole = new(@"^(?:\d+(?:[.,]\d+)?[dhms])+$", RegexOptions.Compiled);

    /// <summary>Reads a duration in seconds. <paramref name="neverWord"/> (and "never"/"nie") reads as
    /// <see cref="Never"/>.</summary>
    public static bool TryParse(string? text, out uint seconds, string? neverWord = null)
    {
        seconds = 0;
        string s = Regex.Replace((text ?? string.Empty).Trim().ToLowerInvariant(), @"\s+", "");
        if (s.Length == 0) return false;
        if (s is "never" or "nie" || (!string.IsNullOrWhiteSpace(neverWord) && s == neverWord.Trim().ToLowerInvariant()))
        {
            seconds = Never;
            return true;
        }
        if (SettingsNumber.TryUInt(s, out seconds)) return true;
        if (!Whole.IsMatch(s)) return false;

        decimal total = 0;
        foreach (Match m in Token.Matches(s))
        {
            if (!decimal.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal amount)) return false;
            total += amount * m.Groups[2].Value switch { "d" => 86400m, "h" => 3600m, "m" => 60m, _ => 1m };
            if (total > uint.MaxValue) return false;
        }
        if (total != decimal.Truncate(total)) return false;   // half seconds do not exist
        seconds = (uint)total;
        return true;
    }

    /// <summary>The compact form the reader takes back: "1h30m", "2d", "90s"; 0 stays "0" and the
    /// firmware's "never" is the word, not "24855d3h14m7s".</summary>
    public static string Format(uint seconds, string neverWord)
    {
        if (seconds == 0) return "0";
        if (IsNever(seconds)) return neverWord;
        var sb = new System.Text.StringBuilder();
        uint rest = seconds;
        if (rest >= 86400) { sb.Append(rest / 86400).Append('d'); rest %= 86400; }
        if (rest >= 3600)  { sb.Append(rest / 3600).Append('h');  rest %= 3600; }
        if (rest >= 60)    { sb.Append(rest / 60).Append('m');    rest %= 60; }
        if (rest > 0)      { sb.Append(rest).Append('s'); }
        return sb.ToString();
    }
}

/// <summary>How many bytes the firmware has room for (<c>protobufs/meshtastic/*.options</c>, max_size minus
/// the terminating zero). A longer text does not get cut: the node cannot decode the message and drops the
/// whole section without an answer.</summary>
public static class SettingsLimits
{
    public const int MqttAddress = 63, MqttUsername = 63, MqttPassword = 31, MqttRoot = 31;
    public const int NtpServer = 32, RsyslogServer = 32, Tzdef = 64, WifiSsid = 32, WifiPsk = 64;
    public const int DetectionName = 19, BeaconMessage = 60, AllowInputSource = 15;
    public const int CannedMessages = 200, Ringtone = 230;
    /// <summary><c>HamParameters</c> (admin.options): call sign 8, long name 15 with the terminating zero.</summary>
    public const int HamCallSign = 7, HamLongName = 14;

    /// <summary>Long name: 24 bytes since firmware 2.8, 39 before.</summary>
    public static int LongName(string? firmwareVersion) =>
        FirmwareCaps.AtLeast(firmwareVersion, 2, 8) ? Utf8Text.LongNameMaxBytes : Utf8Text.LongNameMaxBytesLegacy;

    public static bool Fits(string? text, int maxBytes) => Utf8Text.ByteCount(text) <= maxBytes;
}

/// <summary>The three admin keys of the Security page. A box that holds something that is no key stops the
/// save; it used to be skipped, so a typo deleted the key.</summary>
public static class AdminKeyText
{
    /// <summary>Reads the boxes in order; empty ones are left out. False with the index of the first box
    /// that holds no 32-byte key (Base64 or hex, see <see cref="KeyText.Parse"/>).</summary>
    public static bool TryParse(IReadOnlyList<string?> boxes, out List<byte[]> keys, out int badIndex)
    {
        keys = new List<byte[]>();
        badIndex = -1;
        for (int i = 0; i < boxes.Count; i++)
        {
            switch (KeyText.Parse(boxes[i], out var key))
            {
                case KeyText.Kind.Empty: continue;
                case KeyText.Kind.Valid: keys.Add(key); break;
                default: badIndex = i; return false;
            }
        }
        return true;
    }

    /// <summary>Same keys in the same order?</summary>
    public static bool Same(IEnumerable<ByteString> loaded, IReadOnlyList<byte[]> typed)
    {
        var a = loaded.Select(k => k.ToByteArray()).ToList();
        return a.Count == typed.Count && a.Zip(typed).All(p => p.First.AsSpan().SequenceEqual(p.Second));
    }
}

/// <summary>IPv4 addresses of the static network configuration. The firmware hands the fixed32 straight to
/// <c>WiFi.config()</c>: first octet in the low byte, the same packing as in the connection status.</summary>
public static class Ipv4Text
{
    public static string Format(uint packed) =>
        packed == 0 ? string.Empty : new IPAddress(BitConverter.GetBytes(packed)).ToString();

    /// <summary>Reads "192.168.1.20". An empty text is 0 ("not set").</summary>
    public static bool TryParse(string? text, out uint packed)
    {
        packed = 0;
        string s = (text ?? string.Empty).Trim();
        if (s.Length == 0) return true;
        var parts = s.Split('.');
        if (parts.Length != 4) return false;
        var bytes = new byte[4];
        for (int i = 0; i < 4; i++)
        {
            if (!SettingsNumber.TryUInt(parts[i], out uint octet) || octet > 255 || parts[i].Length > 3) return false;
            bytes[i] = (byte)octet;
        }
        packed = BitConverter.ToUInt32(bytes, 0);
        return true;
    }
}

/// <summary>What a save has to do with the fixed position (<c>set_fixed_position</c> /
/// <c>remove_fixed_position</c> in AdminModule.cpp; both also set the flag in the position config).</summary>
public static class FixedPositionPlan
{
    public enum Action { None, Set, Remove, CoordinatesMissing, CoordinatesOutOfRange }

    /// <param name="wasFixed">the flag the node reported</param>
    /// <param name="isFixed">the tick in the form</param>
    /// <param name="loaded">the coordinates the form was filled with (degrees × 1e7, metres), or null</param>
    /// <param name="latText">latitude as typed</param>
    public static Action Decide(bool wasFixed, bool isFixed, (int LatI, int LonI, int Alt)? loaded,
        string? latText, string? lonText, string? altText, out (int LatI, int LonI, int Alt) typed)
    {
        typed = default;
        if (!isFixed) return wasFixed ? Action.Remove : Action.None;

        if (!SettingsNumber.TryDecimal(latText, out double lat) || !SettingsNumber.TryDecimal(lonText, out double lon))
            return Action.CoordinatesMissing;
        int alt = 0;
        if (!string.IsNullOrWhiteSpace(altText) && !SettingsNumber.TryInt(altText, out alt)) return Action.CoordinatesMissing;
        if (lat is < -90 or > 90 || lon is < -180 or > 180 || (lat == 0 && lon == 0)) return Action.CoordinatesOutOfRange;

        typed = (SettingsNumber.DegreesE7(lat), SettingsNumber.DegreesE7(lon), alt);
        if (wasFixed && loaded is { } was && was == typed) return Action.None;
        return Action.Set;
    }
}

/// <summary>Which modem presets a region allows, from the map the node sends during the handshake
/// (<c>FromRadio.region_presets</c>, firmware 2.8: <c>getRegionPresetMap</c> in RadioInterface.cpp). A region
/// the map does not list carries no rule and is not restricted; neither is anything on a node that sent no
/// map.</summary>
public static class RegionPresetRules
{
    /// <summary>The legal presets of <paramref name="region"/>, or null when nothing is known.</summary>
    public static IReadOnlyCollection<int>? LegalPresets(Meshtastic.Protobufs.LoRaRegionPresetMap? map, int region) =>
        GroupOf(map, region)?.Presets.Select(p => (int)p).ToHashSet();

    public static bool IsLegal(Meshtastic.Protobufs.LoRaRegionPresetMap? map, int region, int preset) =>
        LegalPresets(map, region) is not { } legal || legal.Contains(preset);

    /// <summary>The preset the firmware falls back to in that region, or null.</summary>
    public static int? DefaultPreset(Meshtastic.Protobufs.LoRaRegionPresetMap? map, int region) =>
        GroupOf(map, region) is { } g ? (int)g.DefaultPreset : null;

    /// <summary>Does the region need the licensed (ham) mode?</summary>
    public static bool LicensedOnly(Meshtastic.Protobufs.LoRaRegionPresetMap? map, int region) =>
        GroupOf(map, region)?.LicensedOnly == true;

    private static Meshtastic.Protobufs.LoRaPresetGroup? GroupOf(Meshtastic.Protobufs.LoRaRegionPresetMap? map, int region)
    {
        if (map == null) return null;
        var entry = map.RegionGroups.FirstOrDefault(r => (int)r.Region == region);
        if (entry == null || entry.GroupIndex >= map.Groups.Count) return null;
        return map.Groups[(int)entry.GroupIndex];
    }
}

/// <summary>Position flags (<c>Config.PositionConfig.PositionFlags</c>): which optional fields a position
/// packet carries.</summary>
public static class PositionFlagBits
{
    public const uint Altitude = 0x0001, AltitudeMsl = 0x0002, GeoidalSeparation = 0x0004, Dop = 0x0008,
        Hvdop = 0x0010, SatInView = 0x0020, SeqNo = 0x0040, Timestamp = 0x0080, Heading = 0x0100, Speed = 0x0200;

    public static readonly uint[] All =
        { Altitude, AltitudeMsl, GeoidalSeparation, Dop, Hvdop, SatInView, SeqNo, Timestamp, Heading, Speed };

    /// <summary>The flags after the checkboxes: known bits from the boxes, unknown bits as they were.</summary>
    public static uint Combine(uint loaded, IEnumerable<(uint Bit, bool On)> boxes)
    {
        uint known = 0, set = 0;
        foreach (var (bit, on) in boxes) { known |= bit; if (on) set |= bit; }
        return (loaded & ~known) | set;
    }
}

/// <summary>Modules a firmware build was compiled without (<c>DeviceMetadata.excluded_modules</c>, the
/// <c>ExcludedModules</c> bits of mesh.proto), by the page tag of the settings window.</summary>
public static class ExcludedModuleBits
{
    public static readonly IReadOnlyDictionary<string, uint> ByPage = new Dictionary<string, uint>
    {
        ["Mqtt"] = 0x0001, ["Serial"] = 0x0002, ["ExtNotif"] = 0x0004, ["StoreForward"] = 0x0008,
        ["RangeTest"] = 0x0010, ["Telemetry"] = 0x0020, ["CannedMsg"] = 0x0040, ["Audio"] = 0x0080,
        ["RemoteHardware"] = 0x0100, ["NeighborInfo"] = 0x0200, ["AmbientLighting"] = 0x0400,
        ["DetectionSensor"] = 0x0800, ["Paxcounter"] = 0x1000, ["Bluetooth"] = 0x2000, ["Network"] = 0x4000,
        ["TrafficManagement"] = 0x10000, ["Tak"] = 0x20000, ["MeshBeacon"] = 0x40000,
    };

    public static bool IsExcluded(uint excludedModules, string page) =>
        ByPage.TryGetValue(page, out uint bit) && (excludedModules & bit) != 0;
}
