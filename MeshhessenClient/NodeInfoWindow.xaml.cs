using System.Windows;
using System.Windows.Media;
using MeshhessenClient.Models;

namespace MeshhessenClient;

public partial class NodeInfoWindow : Window
{
    private readonly Action? _requestPosition;
    private static readonly string[] CompassKeys =
    {
        "StrNiDirN", "StrNiDirNE", "StrNiDirE", "StrNiDirSE",
        "StrNiDirS", "StrNiDirSW", "StrNiDirW", "StrNiDirNW"
    };

    public NodeInfoWindow(NodeInfo node, DateTime? firstSeen = null,
        (double Lat, double Lon)? ownPosition = null, Action? requestPosition = null)
    {
        InitializeComponent();
        _requestPosition = requestPosition;

        // ── Header ────────────────────────────────────────────────────────
        Color fill;
        try { fill = (Color)ColorConverter.ConvertFromString(node.AvatarColor); }
        catch { fill = (Color)ColorConverter.ConvertFromString(Services.DataColors.NodeNeutral); }
        AvatarBorder.Background = new SolidColorBrush(fill);
        // the node colour stays, the lettering follows it
        AvatarText.Foreground = new SolidColorBrush(Services.ColorSchemes.TextOn(fill));
        AvatarText.Text = node.AvatarLabel;

        LongNameText.Text = string.IsNullOrEmpty(node.LongName) ? node.Name : node.LongName;
        NodeIdText.Text   = node.Id;

        if (string.IsNullOrEmpty(node.RoleDisplay))
            RoleBadge.Visibility = Visibility.Collapsed;
        else
            RoleBadgeText.Text = node.RoleDisplay;

        // Broadcast status (StatusMessage module) — banner only when one is set
        if (node.HasStatus)
        {
            NodeStatusBannerText.Text = node.Status;
            NodeStatusBanner.Visibility = Visibility.Visible;
        }

        // ── Device card ───────────────────────────────────────────────────
        HardwareModelText.Text = string.IsNullOrEmpty(node.HardwareModel) ? "–" : node.HardwareModel;
        RoleText.Text          = string.IsNullOrEmpty(node.RoleDisplay)   ? "–" : node.RoleDisplay;
        PkiKeyText.Text = node.PkiKeyKnown
            ? (TryFindResource("StrPkiKeyAvailable")   as string ?? "🔑 PKI decryption available")
            : (TryFindResource("StrPkiKeyUnavailable") as string ?? "PKI key unknown");
        if (node.SignsPackets)
            PkiKeyText.Text += " · " + (TryFindResource("StrNiSignsPackets") as string ?? "🔏 signs its packets");
        if (node.KeyVerified)
            PkiKeyText.Text += " · " + (TryFindResource("StrNiKeyVerified") as string ?? "🔐 key verified by hand");

        // ── Status card ───────────────────────────────────────────────────
        BatteryText.Text = node.IsPowered ? Models.BatteryDisplay.HeaderText(node.BatteryValue, node.BatteryVoltage)
                         : node.HasBattery ? $"{(int)node.BatteryValue!.Value} %"
                         : "–";
        SignalText.Text  = BuildSignalText(node);
        FirstSeenText.Text = firstSeen.HasValue ? firstSeen.Value.ToString("dd.MM.yyyy HH:mm") : "–";
        LastSeenText.Text = string.IsNullOrEmpty(node.LastSeen) || node.LastSeen == "-"
            ? "–" : node.LastSeen;

        ApplyPosition(node, ownPosition);
    }

    /// <summary>Refresh the position card. A reply to “request position” can arrive while the window is open.</summary>
    public void ApplyPosition(NodeInfo node, (double Lat, double Lon)? ownPosition)
    {
        bool hasNode = node.Latitude.HasValue && node.Longitude.HasValue;
        if (hasNode)
        {
            CoordinatesText.Text = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:F6}, {1:F6}", node.Latitude!.Value, node.Longitude!.Value);
            AltText.Text = node.HasAltitude ? $"{node.Altitude} m" : "–";
        }
        else
        {
            CoordinatesText.Text = Text("StrNiNoPosition", "–");
            AltText.Text = "–";
        }

        if (!hasNode || ownPosition is not { } own)
        {
            var missing = !hasNode && ownPosition is null ? Text("StrNiPositionsUnknown", "–")
                : !hasNode ? Text("StrNiNoNodePosition", "–")
                : Text("StrNiNoOwnPosition", "–");
            DistanceText.Text = missing;
            DirectionText.Text = missing;
            return;
        }

        double km = HaversineKm(own.Lat, own.Lon, node.Latitude!.Value, node.Longitude!.Value);
        DistanceText.Text = FormatDistance(km);
        // A few metres apart the bearing is noise, not a direction.
        DirectionText.Text = km < 0.001 ? "–" : FormatBearing(
            BearingDeg(own.Lat, own.Lon, node.Latitude!.Value, node.Longitude!.Value));
    }

    private void RequestPosition_Click(object sender, RoutedEventArgs e) => _requestPosition?.Invoke();

    private string Text(string key, string fallback)
        => TryFindResource(key) as string ?? fallback;

    private string FormatBearing(double degrees)
    {
        int sector = (int)Math.Round(degrees / 45.0) % 8;
        if (sector < 0) sector += 8;
        int shown = (int)Math.Round(degrees) % 360;
        if (shown < 0) shown += 360;
        var point = Text(CompassKeys[sector], CompassKeys[sector]);
        return $"{shown}° {point}";
    }

    private static string FormatDistance(double distanceKm)
    {
        if (distanceKm < 1.0)
            return $"{(int)Math.Round(distanceKm * 1000)} m";
        if (distanceKm < 10.0)
            return $"{distanceKm:F2} km";
        return $"{distanceKm:F1} km";
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double BearingDeg(double lat1, double lon1, double lat2, double lon2)
    {
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var lat1R = lat1 * Math.PI / 180;
        var lat2R = lat2 * Math.PI / 180;
        var y = Math.Sin(dLon) * Math.Cos(lat2R);
        var x = Math.Cos(lat1R) * Math.Sin(lat2R) - Math.Sin(lat1R) * Math.Cos(lat2R) * Math.Cos(dLon);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    private static string BuildSignalText(NodeInfo node)
    {
        // SnrDisplay already folds in MQTT / hop semantics ("7.5", "2 Hops", "MQTT", …)
        var snr = node.SnrDisplay;
        if (string.IsNullOrEmpty(snr) || snr == "-") return "–";
        var rssi = node.RssiDisplay;
        return string.IsNullOrEmpty(rssi) ? snr : $"{snr} dB · {rssi} dBm";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
