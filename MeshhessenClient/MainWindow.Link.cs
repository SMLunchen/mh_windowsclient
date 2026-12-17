using System.Windows;

namespace MeshhessenClient;

/// <summary>Reaction to a dead device link that the transport itself did not notice (port/socket still
/// open, device silent): drop the connection so the normal auto-reconnect path brings it back.</summary>
public partial class MainWindow
{
    private void OnLinkStale(object? sender, string why)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_intentionalDisconnect || _isReconnecting || _connectionService?.IsConnected != true) return;
            Services.Logger.Warn($"[LINK] Device silent although connected ({why}) — reconnecting");
            UpdateStatusBar(Loc("StrLinkStaleReconnect"));
            // Not intentional: OnConnectionStateChanged(false) starts TryReconnectAsync.
            _intentionalDisconnect = false;
            Task.Run(() =>
            {
                try { _protocolService.Disconnect(); } catch { }
                try { _connectionService?.Disconnect(); } catch { }
            });
        });
    }

    /// <summary>Seconds to wait beyond the announced restart before the link is dropped.</summary>
    private const int RestartGraceSeconds = 2;

    /// <summary>We told our own node to restart (settings saved, reboot, NodeDB or factory reset). Bluetooth
    /// and native USB lose the link by themselves and reconnect. A network connection, and a serial one behind
    /// a USB bridge, stays open towards a device that has forgotten the session: the client then sat there
    /// "connected" until the link watchdog fired minutes later (seen 2026-12-16: three minutes after saving
    /// the LoRa settings over TCP). Now the link is dropped once the device has gone down, and the normal
    /// auto-reconnect loop brings it back as soon as the node answers again.</summary>
    private void OnLocalRestartExpected(object? sender, int seconds)
    {
        var service = sender as Services.MeshtasticProtocolService;
        Dispatcher.BeginInvoke(async () =>
        {
            if (!ReferenceEquals(service, _protocolService) || _connectionService?.IsConnected != true) return;
            Services.Logger.Info($"[LINK] Device restart expected in {seconds} s — will reconnect afterwards");
            UpdateStatusBar(Loc("StrDeviceRestartingReconnect"));
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 300) + RestartGraceSeconds));

            // Another connection by now, a disconnect by the user, a firmware update that manages the link
            // itself, or the transport already dropped and is reconnecting: nothing to do.
            if (!ReferenceEquals(service, _protocolService) || _intentionalDisconnect || _isReconnecting
                || _connectionService?.IsConnected != true) return;
            Services.Logger.Info("[LINK] Device has restarted — dropping the old connection to reconnect");
            _ = Task.Run(() =>
            {
                try { _connectionService?.Disconnect(); } catch { }
            });
        });
    }
}
