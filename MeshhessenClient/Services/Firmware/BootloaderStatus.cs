using System.Text.Json;
using System.Text.RegularExpressions;

namespace MeshhessenClient.Services.Firmware;

/// <summary>
/// The nRF52 bootloader a running device reports in <c>DeviceMetadata.bootloader_version</c> (firmware
/// 2.8.3 and newer), set against the latest Meshtastic nRF52 Bootloader release. Rules follow meshtastic/design#172:
/// the field is informative only and never gates an update.
/// </summary>
/// <param name="Installed">Decoded version; for <see cref="OlderThanFirstNumbered"/> it is the shared 0.9.2.</param>
/// <param name="OlderThanFirstNumbered">The device reports 0.9.2, which stock Adafruit 0.9.2 and every
/// Meshtastic release before 2.6.0 report alike — all that is known is "older than 2.6.0".</param>
/// <param name="Latest">Latest release when its tag is plain x.y.z, else null (no comparison possible).</param>
public sealed record BootloaderStatus(Version Installed, bool OlderThanFirstNumbered, Version? Latest)
{
    /// <summary>First Meshtastic nRF52 Bootloader release tagged plain x.y.z, hence the first that reports its own version.</summary>
    public static readonly Version FirstNumbered = new(2, 6, 0);

    private static readonly Version SharedLegacy = new(0, 9, 2);
    private static readonly Regex PlainVersion = new(@"^\d{1,5}\.\d{1,5}\.\d{1,5}$", RegexOptions.Compiled);

    /// <summary>True when the installed bootloader is known to be at least the latest release.</summary>
    public bool IsCurrent => !OlderThanFirstNumbered && Latest != null && Installed >= Latest;

    /// <summary>True when a newer bootloader is known to exist. Without a comparable latest release only the
    /// shared 0.9.2 and other pre-2.6.0 versions count as older.</summary>
    public bool UpgradeOffered =>
        OlderThanFirstNumbered || (Latest != null ? Installed < Latest : Installed < FirstNumbered);

    /// <summary>True when this bootloader may predate 2.6.0. Such bootloaders often cannot take an update
    /// over Bluetooth, so the catalog's generic warning still applies.</summary>
    public bool MayPredateFirstNumbered => OlderThanFirstNumbered || Installed < FirstNumbered;

    /// <summary>"2.6.1", or null for the shared 0.9.2 where no version may be named.</summary>
    public string? InstalledText => OlderThanFirstNumbered ? null : Installed.ToString(3);

    /// <summary>The value of the "Bootloader" row. <paramref name="lookup"/> resolves a resource key to its
    /// format string. Never names a version for the shared 0.9.2.</summary>
    public string Describe(Func<string, string> lookup)
    {
        string Fmt(string key, params object[] args)
        {
            var format = lookup(key);
            try { return string.Format(format, args); }
            catch (FormatException) { return format; }
        }

        var installed = InstalledText ?? Fmt("StrFwBootloaderOlder", FirstNumbered.ToString(3));
        if (Latest != null)
            return Fmt(IsCurrent ? "StrFwBootloaderCurrent" : "StrFwBootloaderOutdated", installed, Latest.ToString(3));
        return UpgradeOffered ? Fmt("StrFwBootloaderOutdatedNoLatest", installed) : installed;
    }

    /// <summary>Decodes <c>major &lt;&lt; 16 | minor &lt;&lt; 8 | patch</c>. 0 or a major past one byte = not reported.</summary>
    public static Version? Decode(uint packed)
    {
        uint major = packed >> 16;
        if (packed == 0 || major > 0xFF) return null;
        return new Version((int)major, (int)((packed >> 8) & 0xFF), (int)(packed & 0xFF));
    }

    /// <summary>Parses a release tag that is exactly x.y.z; anything else has no order to compare against.</summary>
    public static Version? ParsePlain(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim();
        return PlainVersion.IsMatch(t) && Version.TryParse(t, out var v) ? v : null;
    }

    /// <summary>Null when the device reports no bootloader version: the screen then stays as it was before the field existed.</summary>
    public static BootloaderStatus? From(uint packed, string? latestTag)
    {
        var installed = Decode(packed);
        if (installed == null) return null;
        return new BootloaderStatus(installed, installed == SharedLegacy, ParsePlain(latestTag));
    }

    /// <summary>Reads <c>otafixReleaseTag</c> from the API's maintenance-UF2 manifest; null when absent or malformed.</summary>
    public static string? ParseOtafixReleaseTag(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("otafixReleaseTag", out var v)
                   && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
