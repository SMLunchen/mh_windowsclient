using System.IO;
using System.Windows;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>Firmware-update wizard hook-up: the main window owns the connection, so it provides the
/// controlled disconnect (no auto-reconnect while the loader is driven) and the reconnect afterwards.</summary>
public partial class MainWindow : IFirmwareUpdateHost
{
    MeshtasticProtocolService? IFirmwareUpdateHost.Protocol => _protocolService;
    bool IFirmwareUpdateHost.IsConnected => _connectionService?.IsConnected == true;
    ConnectionParameters? IFirmwareUpdateHost.ConnectionParams => _lastConnectionParams;

    private void FirmwareUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        new FirmwareUpdateWindow(this) { Owner = this }.Show();
    }

    /// <summary>Prefetch firmware for any device types while online (the dialog loads the catalog itself).</summary>
    private void FirmwarePrefetchBtn_Click(object sender, RoutedEventArgs e)
    {
        new FirmwarePrefetchWindow(null, null) { Owner = this }.Show();
    }

    // ── Configuration backup / restore (Tools) ───────────────────────────────

    private static string BackupDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "firmware", "backups");

    private async void ConfigBackupBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_connectionService?.IsConnected != true)
        {
            MessageBox.Show(Loc("StrNodeStatusNotConnected"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            Directory.CreateDirectory(BackupDir);
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Loc("StrCfgBackupBtn"),
                Filter = Loc("StrCfgBackupFilter"),
                InitialDirectory = BackupDir,
                FileName = $"node-{_protocolService.GetMyNodeId():x8}-{DateTime.Now:yyyyMMdd-HHmmss}.json"
            };
            if (dlg.ShowDialog(this) != true) return;
            // Ringtone and canned messages are not part of the handshake: the node is asked for them
            ConfigBackupBtn.IsEnabled = false;
            UpdateStatusBar(Loc("StrCfgBackupReading"));
            string json;
            try { json = await _protocolService.BuildConfigBackupJsonAsync(); }
            finally { ConfigBackupBtn.IsEnabled = true; }
            File.WriteAllText(dlg.FileName, json);
            UpdateStatusBar(string.Format(Loc("StrCfgBackupSaved"), dlg.FileName));
            MessageBox.Show(string.Format(Loc("StrCfgBackupSaved"), dlg.FileName) + "\n\n" + Loc("StrCfgBackupSensitive"),
                Loc("StrCfgToolsSection"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[Backup] failed: {ex}");
            MessageBox.Show(string.Format(Loc("StrCfgBackupFailed"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ConfigRestoreBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_connectionService?.IsConnected != true)
        {
            MessageBox.Show(Loc("StrNodeStatusNotConnected"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc("StrCfgRestoreBtn"),
            Filter = Loc("StrCfgBackupFilterAll"),
            InitialDirectory = Directory.Exists(BackupDir) ? BackupDir : null
        };
        if (dlg.ShowDialog(this) != true) return;

        ConfigBackup backup;
        try
        {
            backup = ConfigBackupFile.Parse(File.ReadAllText(dlg.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(string.Format(Loc("StrCfgRestoreInvalid"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        uint myNum = _protocolService.GetMyNodeId();
        var myId = $"{myNum:x8}";
        string? firmware = _protocolService.GetFirmwareVersion();
        var plan = ConfigRestorePlan.For(backup, myNum, _protocolService.GetOwnPublicKey(), firmware);
        var summary = string.Format(Loc("StrCfgRestoreSummary"),
            Path.GetFileName(dlg.FileName),
            "!" + backup.NodeIdHex, "!" + myId,
            string.IsNullOrEmpty(backup.FirmwareVersion) ? "?" : backup.FirmwareVersion,
            firmware ?? "?",
            backup.ExportedAtUtc?.ToLocalTime().ToString("g") ?? "?",
            ConfigBackupFile.Describe(backup));
        var extras = new List<string>();
        if (backup.WantsFixedPosition) extras.Add(Loc("StrCfgRestoreExtraPosition"));
        if (backup.Ringtone != null) extras.Add(Loc("StrCfgRestoreExtraRingtone"));
        if (backup.CannedMessages != null) extras.Add(Loc("StrCfgRestoreExtraCanned"));
        if (extras.Count > 0) summary += "\n" + string.Format(Loc("StrCfgRestoreExtras"), string.Join(", ", extras));

        bool includeSecurity;
        if (plan.SameNode)
        {
            if (backup.HasSecurity) summary += "\n\n" + Loc("StrCfgRestoreSecurityIncluded");
            summary += "\n\n" + Loc("StrCfgRestoreConfirm");
            if (MessageBox.Show(summary, Loc("StrCfgRestoreBtn"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            includeSecurity = backup.HasSecurity;
        }
        else if (!plan.CanTakeOverIdentity)
        {
            // Another node, and the file holds no private key: only the settings can go across
            summary += "\n\n" + Loc("StrCfgRestoreNodeMismatch") + "\n\n" + Loc("StrCfgRestoreConfirm");
            if (MessageBox.Show(summary, Loc("StrCfgRestoreBtn"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            includeSecurity = false;
        }
        else
        {
            // Another node, with its key: the user decides between a full restore and the settings alone
            summary += "\n\n" + string.Format(Loc("StrCfgRestoreOtherNodeIntro"), "!" + backup.NodeIdHex) + " " +
                       (plan.NodeNumberMoves
                           ? string.Format(Loc("StrCfgRestoreIdentityMoves"), "!" + plan.NodeNumAfter.ToString("x8"))
                           : string.Format(Loc("StrCfgRestoreIdentityStays"), "!" + myId)) +
                       "\n\n" + Loc("StrCfgRestoreOtherNodeChoices");
            var answer = MessageBox.Show(summary, Loc("StrCfgRestoreBtn"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            if (answer != MessageBoxResult.Yes && answer != MessageBoxResult.No) return;
            includeSecurity = answer == MessageBoxResult.Yes;
        }

        // With a new key the firmware drops its own node entry at the reboot, and the fixed position with it:
        // the coordinates are written once the device is back under its new identity.
        bool positionAfterReboot = includeSecurity && plan.NodeNumberMoves && backup.WantsFixedPosition;

        ConfigBackupBtn.IsEnabled = false;
        ConfigRestoreBtn.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(s => UpdateStatusBar(string.Format(Loc("StrCfgRestoreProgress"), s)));
            await _protocolService.RestoreConfigBackupAsync(backup, includeSecurity, progress, includeFixedPosition: !positionAfterReboot);
            if (positionAfterReboot && backup.PublicKey is { } restoredKey)
            {
                _pendingRestorePosition = new PendingRestorePosition(restoredKey,
                    backup.Position!.LatitudeI, backup.Position.LongitudeI, backup.Position.Altitude,
                    DateTime.UtcNow.AddMinutes(30));
            }
            string doneText = includeSecurity && !plan.SameNode
                ? string.Format(Loc("StrCfgRestoreDoneIdentity"), "!" + plan.NodeNumAfter.ToString("x8"))
                : Loc("StrCfgRestoreDone");
            if (positionAfterReboot) doneText += "\n\n" + Loc("StrCfgRestorePositionLater");
            UpdateStatusBar(doneText.Split('\n')[0]);
            MessageBox.Show(doneText, Loc("StrCfgToolsSection"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[Restore] failed: {ex}");
            MessageBox.Show(string.Format(Loc("StrCfgRestoreFailed"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ConfigBackupBtn.IsEnabled = true;
            ConfigRestoreBtn.IsEnabled = true;
        }
    }

    /// <summary>A fixed position that still has to be written after a full restore: the device with
    /// <paramref name="PublicKey"/> gets it once it is back from its reboot.</summary>
    private sealed record PendingRestorePosition(byte[] PublicKey, int LatitudeI, int LongitudeI, int Altitude, DateTime UntilUtc);
    private PendingRestorePosition? _pendingRestorePosition;

    /// <summary>Called after every finished handshake. Writes the fixed position of a full restore when the
    /// device that just connected is the restored one and has no position of its own yet.</summary>
    private async Task ApplyPendingRestorePositionAsync()
    {
        var pending = _pendingRestorePosition;
        if (pending == null) return;
        if (DateTime.UtcNow > pending.UntilUtc) { _pendingRestorePosition = null; return; }
        try
        {
            var own = _protocolService.GetOwnPublicKey();
            // Another device, or the same one before its reboot: keep waiting
            if (own == null || !own.AsSpan().SequenceEqual(pending.PublicKey)) return;
            _pendingRestorePosition = null;
            if (_protocolService.GetOwnSnapshotPosition() is { } has &&
                has.LatitudeI == pending.LatitudeI && has.LongitudeI == pending.LongitudeI)
                return;                                   // the firmware kept it
            await _protocolService.SetFixedPositionE7Async(pending.LatitudeI, pending.LongitudeI, pending.Altitude);
            Services.Logger.Info("[Restore] fixed position written after the reboot into the restored identity");
            _ = Dispatcher.BeginInvoke(() => UpdateStatusBar(Loc("StrCfgRestorePositionApplied")));
        }
        catch (Exception ex)
        {
            Services.Logger.Warn($"[Restore] fixed position after reboot failed: {ex.Message}");
        }
    }

    /// <summary>The device reboots on its own right after ota_request / enter_dfu_mode — before the wizard
    /// gets to tear the connection down. Marking the disconnect as intentional up front keeps the
    /// auto-reconnect from grabbing the device (or its bootloader) while the loader is being driven.</summary>
    public void SetAutoReconnectSuppressed(bool suppressed)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _intentionalDisconnect = suppressed;
            if (suppressed) _isReconnecting = false;
            Services.Logger.Info($"[FW] Auto-reconnect {(suppressed ? "suppressed" : "re-enabled")}");
        });
    }

    public async Task DisconnectForFirmwareUpdateAsync()
    {
        await Dispatcher.InvokeAsync(() =>
        {
            _intentionalDisconnect = true;
            _isReconnecting = false;
            ConnectButton.IsEnabled = false;
            SetConnectionStatus(ConnectionStatus.Disconnecting);
            UpdateStatusBar(Loc("StrFwStatusDisconnecting"));
        });

        var disconnectTask = Task.Run(() =>
        {
            try { _protocolService.Disconnect(); } catch (Exception ex) { Services.Logger.Error($"[FW] protocol disconnect: {ex.Message}"); }
            System.Threading.Thread.Sleep(200);
            try { _connectionService?.Disconnect(); } catch (Exception ex) { Services.Logger.Error($"[FW] connection disconnect: {ex.Message}"); }
        });
        if (await Task.WhenAny(disconnectTask, Task.Delay(8000)) != disconnectTask)
            Services.Logger.Warn("[FW] Disconnect took longer than 8s — continuing (teardown runs in background)");

        await Dispatcher.InvokeAsync(() =>
        {
            ConnectButton.Content = Loc("StrConnect");
            ConnectButton.IsEnabled = true;
            UpdateStatusBar(Loc("StrFwStatusUpdating"));
            SetConnectionStatus(ConnectionStatus.Disconnected);
            _myNodeId = 0;
            StationNameEditButton.Visibility = Visibility.Collapsed;
            RefreshActiveStationName();
        });
    }

    public void ReconnectAfterFirmwareUpdate()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_lastConnectionParams == null || _connectionService?.IsConnected == true) return;
            _intentionalDisconnect = false;
            _isReconnecting = true;
            ConnectButton.Content = Loc("StrDisconnect");
            ConnectButton.IsEnabled = false;
            SetConnectionStatus(ConnectionStatus.Connecting);
            UpdateStatusBar(Loc("StrFwStatusReconnecting"));
            _ = TryReconnectAsync(keepNodeList: false);   // new firmware may have reset the NodeDB → full download
        });
    }
}
