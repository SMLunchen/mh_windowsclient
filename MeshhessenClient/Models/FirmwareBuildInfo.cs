using Meshtastic.Protobufs;

namespace MeshhessenClient.Models;

/// <summary>
/// What the connected node says about its firmware build in MyNodeInfo, beyond the version string:
/// the oldest app protocol it still talks to, and whether it is a special edition (event firmware).
/// </summary>
/// <param name="MinAppVersion">MyNodeInfo.min_app_version, format Mmmss with M = major + 1 (30200 = 2.2.0).
/// 0 = not told (a locked-down node tells an unauthorised client nothing).</param>
/// <param name="Edition">MyNodeInfo.firmware_edition; Vanilla is the ordinary firmware.</param>
/// <param name="PioEnv">Build environment name (MyNodeInfo.pio_env), may be empty.</param>
public sealed record FirmwareBuildInfo(uint MinAppVersion, FirmwareEdition Edition, string PioEnv)
{
    /// <summary>The app protocol version this client implements, in the firmware's Mmmss format: the
    /// protocol of firmware 2.8. A node that asks for more needs a newer client.</summary>
    public const uint ClientAppVersion = 30800;

    /// <summary>True when the node asks for a newer app than this client is.</summary>
    public bool RequiresNewerApp => MinAppVersion > ClientAppVersion;

    /// <summary>True for an event or vendor edition (anything but the ordinary firmware). Such builds can
    /// come with fixed settings, e.g. their own hop limit.</summary>
    public bool IsSpecialEdition => Edition != FirmwareEdition.Vanilla;

    /// <summary>min_app_version as a readable version ("2.2.0"), or "" when the node did not tell.</summary>
    public string MinAppVersionText => FormatAppVersion(MinAppVersion);

    /// <summary>Mmmss as "major.minor.patch": 30200 is 2.2.0, 20341 is 1.3.41.</summary>
    public static string FormatAppVersion(uint mmmss)
    {
        if (mmmss < 10000) return string.Empty;
        uint major = mmmss / 10000 - 1, minor = mmmss / 100 % 100, patch = mmmss % 100;
        return $"{major}.{minor}.{patch}";
    }
}
