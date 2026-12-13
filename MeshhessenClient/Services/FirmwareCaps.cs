namespace MeshhessenClient.Services;

/// <summary>
/// Capability gating by connected-device firmware version. Version strings look like
/// "2.7.15.abcdef" — only the numeric prefix counts.
/// </summary>
public static class FirmwareCaps
{
    public static Version? Parse(string? firmwareVersion)
    {
        if (string.IsNullOrWhiteSpace(firmwareVersion)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(firmwareVersion.Trim(), @"^(\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success) return null;
        int major = int.Parse(m.Groups[1].Value);
        int minor = int.Parse(m.Groups[2].Value);
        int patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        return new Version(major, minor, patch);
    }

    public static bool AtLeast(string? firmwareVersion, int major, int minor) =>
        Parse(firmwareVersion) is { } v && (v.Major > major || (v.Major == major && v.Minor >= minor));

    public static bool AtLeast(string? firmwareVersion, int major, int minor, int patch) =>
        Parse(firmwareVersion) is { } v && v >= new Version(major, minor, patch);

    /// <summary>FW 2.8.3: a refused remote-admin write comes back as a routing NAK with the reason. Older
    /// firmware acknowledged it like an accepted one, so there an ACK only proves the packet arrived.</summary>
    public static bool NaksRefusedAdminWrites(string? firmwareVersion) => AtLeast(firmwareVersion, 2, 8, 3);
}
