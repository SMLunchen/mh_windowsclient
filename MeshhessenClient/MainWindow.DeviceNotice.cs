using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MeshhessenClient.Models;

namespace MeshhessenClient;

/// <summary>
/// Device notices: the firmware's own warnings and refusals (FromRadio.client_notification) shown as a
/// transient flyout under the connection status, localized by type (FW 2.8.3), plus the wiring every
/// protocol-service instance needs.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _deviceNoticeTimer = new();
    private bool _deviceNoticeTimerWired;
    private readonly Dictionary<string, DateTime> _deviceNoticeSeen = new();
    private static readonly TimeSpan DeviceNoticeRepeatGap = TimeSpan.FromSeconds(30);

    /// <summary>Subscriptions that must exist on EVERY protocol-service instance. The service is recreated
    /// on each connect and reconnect; an event wired only in the constructor dies silently with the first
    /// connection (that is how live waypoints and the clock-drift hint went quiet after connecting).
    /// New events belong here, not in the three hand-copied blocks.</summary>
    private void WireSharedProtocolEvents()
    {
        _protocolService.TimeDriftDetected    += OnTimeDriftDetected;
        _protocolService.WaypointReceived     += OnWaypointReceived;
        _protocolService.WaypointDeleted      += OnWaypointDeletedEvent;
        _protocolService.DeviceNoticeReceived += OnDeviceNotice;
        _protocolService.RequestRefused       += OnRequestRefused;
        _protocolService.NodeRenumbered       += OnNodeRenumbered;   // MainWindow.Identity.cs
        _protocolService.KeyVerificationReceived += OnKeyVerification; // MainWindow.KeyVerification.cs
        _protocolService.LocalRestartExpected += OnLocalRestartExpected; // MainWindow.Link.cs
        _protocolService.OwnLocalStatsReceived += OnOwnLocalStatsReceived; // refreshes the Net LEDs

        // A setting that lives on the service itself has to be set on every new instance as well: the
        // time-sync limit was set once on the service of the constructor, every connect after that ran
        // on the built-in 300 s.
        ApplyTimeDriftThreshold();

        // Paxcounter answers, Mesh Beacon offers, firmware build, Store & Forward (MainWindow.ModuleEvents.cs)
        WireModuleEvents();

        // Child windows that registered with FollowProtocolService get the new service (MainWindow.ProtocolFollowers.cs)
        NotifyProtocolServiceReplaced();
    }

    private void OnWaypointDeletedEvent(object? sender, uint id) => Dispatcher.Invoke(() => OnWaypointDeleted(id));

    /// <summary>One of our own requests (traceroute, user info, position, telemetry) came back with a NAK —
    /// since FW 2.8.3 the node says RATE_LIMIT_EXCEEDED instead of dropping a too-early request silently.</summary>
    private void OnRequestRefused(object? sender, (uint DestId, string Kind, Meshtastic.Protobufs.Routing.Types.Error Error) e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            // A reaction or waypoint goes to everybody: "!ffffffff" is no name
            var name = NodeLabel(e.DestId);
            var title = string.Format(Loc("StrRequestRefusedTitle"), name);
            var hint = RoutingErrorText.Hint(e.Error);
            var detail = $"{RequestKindLabel(e.Kind, key => TryFindResource(key) as string)} [{RoutingErrorText.WireName(e.Error)}]";
            // The telemetry window that asked stops waiting and says why (#129)
            foreach (var win in _telemetryWindows.Where(w => w.NodeId == e.DestId).ToList())
                win.NoteRequestRefused(e.Kind, hint.Length > 0 ? hint : RoutingErrorText.WireName(e.Error));
            UpdateStatusBar(hint.Length > 0 ? $"{title}: {hint}" : $"{title} {detail}");
            // The firmware announces a rate-limited traceroute itself (typed notice) — one flyout is enough.
            if (e.Kind == "Traceroute" && e.Error == Meshtastic.Protobufs.Routing.Types.Error.RateLimitExceeded)
                return;
            ShowDeviceNotice(DeviceNoticeSeverity.Warning, title, hint, detail);
        });
    }

    private void OnDeviceNotice(object? sender, DeviceNotice notice)
    {
        Dispatcher.BeginInvoke(() =>
        {
            // The same notice again within a short time (one channel warning per channel write, a tracker
            // announcing its sleep on every interval) must not make the flyout flap.
            var now = DateTime.Now;
            if (_deviceNoticeSeen.TryGetValue(notice.DedupeKey, out var last) && now - last < DeviceNoticeRepeatGap)
                return;
            _deviceNoticeSeen[notice.DedupeKey] = now;
            if (_deviceNoticeSeen.Count > 64)
                foreach (var stale in _deviceNoticeSeen.Where(kv => now - kv.Value > DeviceNoticeRepeatGap).Select(kv => kv.Key).ToList())
                    _deviceNoticeSeen.Remove(stale);

            var (title, text, detail) = notice.Describe(key => TryFindResource(key) as string);
            ShowDeviceNotice(notice.Severity, title, text, detail);

            var line = string.IsNullOrEmpty(text) ? title : $"{title}: {text}";
            UpdateStatusBar(line);
            if (!IsActive && _currentSettings.MessageToasts)
                Services.ToastService.ShowMessage(title, string.IsNullOrEmpty(detail) ? text : $"{text}\n{detail}".Trim());
        });
    }

    private void ShowDeviceNotice(DeviceNoticeSeverity severity, string title, string text, string detail)
    {
        if (DeviceNoticeFlyout == null) return;
        DeviceNoticeBorder.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, severity switch
        {
            DeviceNoticeSeverity.Error   => Services.Theme.Alert,
            DeviceNoticeSeverity.Warning => Services.Theme.Warn,
            _                            => Services.Theme.Brand,
        });
        DeviceNoticeTitle.Text = (severity == DeviceNoticeSeverity.Info ? "ℹ " : "⚠ ") + title;
        DeviceNoticeBody.Text = text;
        DeviceNoticeBody.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        DeviceNoticeDetail.Text = detail;
        DeviceNoticeDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;

        if (!_deviceNoticeTimerWired)
        {
            _deviceNoticeTimer.Tick += (_, _) => CloseDeviceNotice();
            // A WPF popup floats above every window; it must not linger over another app.
            Deactivated += (_, _) => CloseDeviceNotice();
            _deviceNoticeTimerWired = true;
        }
        _deviceNoticeTimer.Stop();
        _deviceNoticeTimer.Interval = TimeSpan.FromSeconds(severity == DeviceNoticeSeverity.Info ? 8 : 15);
        // Reopen so a second notice re-anchors below the status text.
        DeviceNoticeFlyout.IsOpen = false;
        DeviceNoticeFlyout.IsOpen = IsActive;
        if (IsActive) _deviceNoticeTimer.Start();
    }

    private void CloseDeviceNotice()
    {
        _deviceNoticeTimer.Stop();
        if (DeviceNoticeFlyout != null) DeviceNoticeFlyout.IsOpen = false;
    }

    private void DeviceNoticeFlyout_Click(object sender, MouseButtonEventArgs e) => CloseDeviceNotice();
}
