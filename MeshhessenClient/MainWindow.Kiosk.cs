// Kiosk-/Trainingsmodus
// Ausgelagert aus MainWindow.xaml.cs (partial class) – reine Umsortierung, keine Logikaenderung.

using System.Collections.ObjectModel;
using System.IO;
using System.IO.Ports;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Styles;
using Mapsui.Projections;
using Mapsui.Tiling.Layers;
using Mapsui.Extensions;
using BruTile;
using BruTile.Predefined;
using NetTopologySuite.Geometries;
using Mapsui.Nts;

namespace MeshhessenClient;

public partial class MainWindow
{
    // ── Kiosk / Training mode ─────────────────────────────────────────────────
    // Accident protection for shared stations, not a security boundary:
    // anyone who can edit meshhessen-client.ini can disable it (documented).

    private static string KioskHashPassword(string password)
    {
        byte[] salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        byte[] hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
            password, salt, 100_000, System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
        return $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    private static bool KioskVerifyPassword(string password, string stored)
    {
        try
        {
            var parts = stored.Split(':');
            if (parts.Length != 2) return false;
            byte[] salt     = Convert.FromBase64String(parts[0]);
            byte[] expected = Convert.FromBase64String(parts[1]);
            byte[] actual   = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
                password, salt, 100_000, System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch { return false; }
    }

    private string CollectKioskLockedFeatures()
    {
        var f = new List<string>();
        if (KioskLockTabNodesCheckBox?.IsChecked == true)    f.Add("TabNodes");
        if (KioskLockTabChannelsCheckBox?.IsChecked == true) f.Add("TabChannels");
        if (KioskLockTabSettingsCheckBox?.IsChecked == true) f.Add("TabSettings");
        if (KioskLockTabInfoCheckBox?.IsChecked == true)     f.Add("TabInfo");
        if (KioskLockTabToolsCheckBox?.IsChecked == true)    f.Add("TabTools");
        if (KioskLockTabDebugCheckBox?.IsChecked == true)    f.Add("TabDebug");
        if (KioskLockNodeConfigCheckBox?.IsChecked == true)  f.Add("NodeConfig");
        if (KioskLockRemoteAdminCheckBox?.IsChecked == true) f.Add("RemoteAdmin");
        if (KioskLockDashboardCheckBox?.IsChecked == true)   f.Add("Dashboard");
        if (KioskLockSosCheckBox?.IsChecked == true)         f.Add("Sos");
        if (KioskLockMeshHessenCheckBox?.IsChecked == true)  f.Add("MeshHessen");
        if (KioskLockFunkEchoCheckBox?.IsChecked == true)    f.Add("FunkEcho");
        return string.Join(",", f);
    }

    private void ApplyKioskCheckboxes(string csv)
    {
        var set = new HashSet<string>(csv.Split(',', StringSplitOptions.RemoveEmptyEntries));
        if (KioskLockTabNodesCheckBox    != null) KioskLockTabNodesCheckBox.IsChecked    = set.Contains("TabNodes");
        if (KioskLockTabChannelsCheckBox != null) KioskLockTabChannelsCheckBox.IsChecked = set.Contains("TabChannels");
        if (KioskLockTabSettingsCheckBox != null) KioskLockTabSettingsCheckBox.IsChecked = set.Contains("TabSettings");
        if (KioskLockTabInfoCheckBox     != null) KioskLockTabInfoCheckBox.IsChecked     = set.Contains("TabInfo");
        if (KioskLockTabToolsCheckBox    != null) KioskLockTabToolsCheckBox.IsChecked    = set.Contains("TabTools");
        if (KioskLockTabDebugCheckBox    != null) KioskLockTabDebugCheckBox.IsChecked    = set.Contains("TabDebug");
        if (KioskLockNodeConfigCheckBox  != null) KioskLockNodeConfigCheckBox.IsChecked  = set.Contains("NodeConfig");
        if (KioskLockRemoteAdminCheckBox != null) KioskLockRemoteAdminCheckBox.IsChecked = set.Contains("RemoteAdmin");
        if (KioskLockDashboardCheckBox   != null) KioskLockDashboardCheckBox.IsChecked   = set.Contains("Dashboard");
        if (KioskLockSosCheckBox         != null) KioskLockSosCheckBox.IsChecked         = set.Contains("Sos");
        if (KioskLockMeshHessenCheckBox  != null) KioskLockMeshHessenCheckBox.IsChecked  = set.Contains("MeshHessen");
        if (KioskLockFunkEchoCheckBox    != null) KioskLockFunkEchoCheckBox.IsChecked    = set.Contains("FunkEcho");
    }

    private bool IsKioskFeatureLocked(string feature) =>
        _kioskLocked &&
        _currentSettings.KioskLockedFeatures.Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(feature);

    private void ApplyKioskLock(bool locked)
    {
        _kioskLocked = locked;
        var vis = (string feature) =>
            locked && _currentSettings.KioskLockedFeatures
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(feature)
                ? Visibility.Collapsed : Visibility.Visible;

        // Tabs (Messages + Map are never lockable so the app can't be emptied out)
        TabItemNodes.Visibility    = vis("TabNodes");
        TabItemChannels.Visibility = vis("TabChannels");
        TabItemSettings.Visibility = vis("TabSettings");
        TabItemInfo.Visibility     = vis("TabInfo");
        TabItemTools.Visibility    = vis("TabTools");
        TabItemDebug.Visibility    = vis("TabDebug");

        // If the currently selected tab is now hidden, jump to Messages (index 0)
        if (locked && MainTabs.SelectedItem is TabItem sel && sel.Visibility == Visibility.Collapsed)
            MainTabs.SelectedIndex = 0;

        // Buttons / functions
        NodeConfigButton.Visibility    = vis("NodeConfig");
        RemoteAdminButton.Visibility   = vis("RemoteAdmin");
        OpenDashboardButton.Visibility = vis("Dashboard");
        AlertBellButton.Visibility     = vis("Sos");
        MeshHessenButton.Visibility    = vis("MeshHessen");

        // Funk-Echo: kiosk lock wins; otherwise the user setting decides
        if (locked && vis("FunkEcho") == Visibility.Collapsed)
        {
            if (FunkEchoPanel != null)     FunkEchoPanel.Visibility     = Visibility.Collapsed;
            if (FunkEchoSeparator != null) FunkEchoSeparator.Visibility = Visibility.Collapsed;
            if (FunkEchoFlyout != null)    FunkEchoFlyout.IsOpen        = false;
            _funkEchoWindow?.Close();
        }
        else
        {
            ApplyFunkEchoVisibility();
        }

        // Enforce VNode admin blocking while locked (revert to setting when unlocked)
        if (_virtualNodeService != null)
            _virtualNodeService.BlockAdminCommands = EffectiveVirtualNodeBlockAdmin;

        UpdateKioskLockButton();
        UpdateStatusBar(Loc(locked ? "StrKioskLockedStatus" : "StrKioskUnlockedStatus"));
    }

    /// <summary>Whether admin commands of Virtual Node clients are blocked right now: the plain setting,
    /// or the kiosk lock. Everything that sets the block on the Virtual Node goes through here, so a
    /// settings save or a Virtual Node control cannot lift the block the lock enforces.</summary>
    private bool EffectiveVirtualNodeBlockAdmin => KioskRules.BlockVirtualNodeAdmin(_kioskLocked, _currentSettings.VirtualNodeBlockAdmin);

    private void UpdateKioskLockButton()
    {
        bool available = _currentSettings.KioskModeEnabled &&
                         !string.IsNullOrEmpty(_currentSettings.KioskPasswordHash);
        KioskLockButton.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        KioskLockButton.Content = _kioskLocked ? "🔒" : "🔓";
        KioskLockButton.ToolTip = Loc(_kioskLocked ? "StrKioskLockedTooltip" : "StrKioskUnlockedTooltip");
    }

    private void KioskLock_Click(object sender, RoutedEventArgs e)
    {
        if (_kioskLocked)
        {
            // Unlock: ask for password
            var pw = ShowPasswordDialog(Loc("StrKioskUnlockPrompt"), Loc("StrKioskUnlockTitle"));
            if (pw == null) return; // cancelled
            if (!KioskVerifyPassword(pw, _currentSettings.KioskPasswordHash))
            {
                MessageBox.Show(Loc("StrKioskWrongPassword"), Loc("StrKioskUnlockTitle"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ApplyKioskLock(false);
        }
        else
        {
            // Re-lock: take over the current checkbox selection and persist it,
            // so the lock state and feature list survive a restart
            _currentSettings = _currentSettings with { KioskLockedFeatures = CollectKioskLockedFeatures() };
            SettingsService.Save(_currentSettings);
            ApplyKioskLock(true);
        }
    }

    private void KioskEnable_Changed(object sender, RoutedEventArgs e)
    {
        if (KioskEnableCheckBox == null) return;
        // A password typed into the box counts: "Save settings" stores it together with the switch.
        if (KioskEnableCheckBox.IsChecked == true &&
            string.IsNullOrEmpty(_currentSettings.KioskPasswordHash) &&
            string.IsNullOrEmpty(KioskPasswordBox?.Password))
        {
            UpdateStatusBar(Loc("StrKioskNoPasswordWarning"));
        }
    }

    private void KioskSetPassword_Click(object sender, RoutedEventArgs e)
    {
        var pw = KioskPasswordBox.Password;
        if (string.IsNullOrEmpty(pw))
        {
            MessageBox.Show(Loc("StrKioskPasswordEmpty"), Loc("StrKioskSection"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _currentSettings = _currentSettings with { KioskPasswordHash = KioskHashPassword(pw) };
        if (!SaveSettingsOrTell(_currentSettings)) return;
        // The password is stored now: emptying the box is no unsaved change. Whatever else was marked
        // as unsaved before stays marked.
        bool wasSuppressed = _suppressDirtyTracking;
        _suppressDirtyTracking = true;
        try { KioskPasswordBox.Clear(); }
        finally { _suppressDirtyTracking = wasSuppressed; }
        SettingsControlStored(KioskPasswordBox);
        UpdateKioskLockButton();
        UpdateStatusBar(Loc("StrKioskPasswordSet"));
    }

    private string? ShowPasswordDialog(string prompt, string title)
    {
        var dialog = new System.Windows.Window
        {
            Title = title,
            Width = 340,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 8) });
        var pwBox = new PasswordBox { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(pwBox);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = Loc("StrOk"), Width = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = Loc("StrCancel"), Width = 80, IsCancel = true };
        ok.Click += (_, _) => { dialog.DialogResult = true; };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        pwBox.Focus();
        return dialog.ShowDialog() == true ? pwBox.Password : null;
    }

    private void RefreshActiveStationName()
    {
        string resolved;
        bool isGlobal = false;
        bool isNode = false;

        if (!string.IsNullOrEmpty(_currentSettings.StationName))
        {
            resolved = _currentSettings.StationName;
            isGlobal = true;
        }
        else if (_myNodeId != 0 &&
                 _currentSettings.NodeStationNames.TryGetValue(_myNodeId, out var nodeSpecific) &&
                 !string.IsNullOrEmpty(nodeSpecific))
        {
            resolved = nodeSpecific;
            isNode = true;
        }
        else if (_myNodeId != 0)
        {
            resolved = _allNodes.FirstOrDefault(n => n.NodeId == _myNodeId)?.ShortName ?? string.Empty;
        }
        else
        {
            resolved = _currentSettings.StationName;
        }

        _activeStationName = resolved;
        StationNameLabel.Text = resolved;

        if (isGlobal)
        {
            StationNameLabel.SetResourceReference(TextBlock.ForegroundProperty, Theme.Alert);
            StationNameLabel.ToolTip = Loc("StrStationNameGlobalTooltip");
        }
        else if (isNode)
        {
            StationNameLabel.SetResourceReference(TextBlock.ForegroundProperty, Theme.Warn);
            StationNameLabel.ToolTip = Loc("StrStationNameNodeTooltip");
        }
        else if (_myNodeId != 0)
        {
            StationNameLabel.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextMuted);
            StationNameLabel.ToolTip = Loc("StrStationNameAutoTooltip");
        }
        else
        {
            StationNameLabel.SetResourceReference(TextBlock.ForegroundProperty, Theme.Alert);
            StationNameLabel.ToolTip = null;
        }
    }

    private void StationNameEdit_Click(object sender, RoutedEventArgs e)
    {
        if (_myNodeId == 0) return;

        _currentSettings.NodeStationNames.TryGetValue(_myNodeId, out var current);
        var result = ShowInputDialog(
            Loc("StrSetNodeStationNamePrompt"),
            Loc("StrSetNodeStationNameTitle"),
            current ?? string.Empty);

        if (result == null) return; // cancelled

        var updated = new Dictionary<uint, string>(_currentSettings.NodeStationNames);
        if (string.IsNullOrWhiteSpace(result))
            updated.Remove(_myNodeId);
        else
            updated[_myNodeId] = result.Trim();

        _currentSettings = _currentSettings with { NodeStationNames = updated };
        SettingsService.Save(_currentSettings);
        RefreshActiveStationName();
    }

    private static string? ShowInputDialog(string prompt, string title, string defaultValue)
    {
        var dialog = new System.Windows.Window
        {
            Title = title,
            Width = 400,
            SizeToContent = System.Windows.SizeToContent.Height,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        var panel = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(12) };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = prompt,
            TextWrapping = System.Windows.TextWrapping.Wrap,
            Margin = new System.Windows.Thickness(0, 0, 0, 8)
        });
        var textBox = new System.Windows.Controls.TextBox
        {
            Text = defaultValue,
            Margin = new System.Windows.Thickness(0, 0, 0, 8)
        };
        panel.Children.Add(textBox);
        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        string? result = null;
        var ok = new System.Windows.Controls.Button
        {
            Content = Loc("StrOk"), Width = 80,
            Margin = new System.Windows.Thickness(0, 0, 8, 0),
            IsDefault = true
        };
        var cancel = new System.Windows.Controls.Button
        {
            Content = Loc("StrCancel"), Width = 80,
            IsCancel = true
        };
        ok.Click += (_, _) => { result = textBox.Text; dialog.DialogResult = true; };
        cancel.Click += (_, _) => { dialog.DialogResult = false; };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        textBox.Focus();
        textBox.SelectAll();
        dialog.ShowDialog();
        return dialog.DialogResult == true ? result : null;
    }

    private void UpdateStatusBar(string message)
    {
        StatusBarText.Text = message;
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        while (_pendingLogLines.TryDequeue(out _)) { }
        DebugLogTextBox.Clear();
        _debugLogLineCount = 0;
        UpdateStatusBar(Loc("StrDebugLogCleared"));
    }

    private async void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = DebugLogTextBox.Text;
            if (string.IsNullOrEmpty(text))
            {
                UpdateStatusBar(Loc("StrLogEmpty"));
                return;
            }

            CopyLogButton.IsEnabled = false;
            UpdateStatusBar(Loc("StrLogCopying"));

            // Clipboard operation im Hintergrund
            await Task.Run(() =>
            {
                try
                {
                    // WPF Clipboard benötigt STA thread
                    Thread thread = new Thread(() =>
                    {
                        try
                        {
                            Clipboard.SetDataObject(text, true);
                        }
                        catch (Exception ex)
                        {
                            Services.Logger.Error($"Clipboard error: {ex.Message}");
                        }
                    });
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    thread.Join(1000); // Max 1 Sekunde warten
                }
                catch (Exception ex)
                {
                    Services.Logger.Error($"Clipboard error: {ex.Message}");
                }
            });

            UpdateStatusBar(Loc("StrLogCopied"));
            CopyLogButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            UpdateStatusBar(string.Format(Loc("StrErrorDetail"), ex.Message));
            CopyLogButton.IsEnabled = true;
        }
    }

    private void OpenLogFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var logPath = Services.Logger.GetLogFilePath();
            if (!string.IsNullOrEmpty(logPath) && System.IO.File.Exists(logPath))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = logPath,
                    UseShellExecute = true
                });
                UpdateStatusBar(string.Format(Loc("StrLogFileOpened"), logPath));
            }
            else
            {
                MessageBox.Show(Loc("StrLogFileNotFound"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(string.Format(Loc("StrLogFileOpenError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>One round of the "Net:" LEDs: ask our own node for its radio counters, then compute.</summary>
    private void AnalysisTick()
    {
        _ = _protocolService?.RequestOwnLocalStatsAsync();
        RefreshSignalAnalysis();
    }

    /// <summary>The lamp next to the connection state, in a lamp colour of the scheme (Theme.Led…).</summary>
    private void SetStatusLamp(string ledKey) =>
        StatusIndicator.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ledKey);

    private void SetConnectionStatus(ConnectionStatus status)
    {
        _connectionStatus = status;   // read by the MeshStick wizard (IMeshStickHost.IsReady)
        switch (status)
        {
            case ConnectionStatus.Disconnected:
                SetStatusLamp(Theme.LedOff);
                StatusText.Text = Loc("StrDisconnected");
                if (_db != null) _db.ListeningSinceUtc = null;
                break;
            case ConnectionStatus.Connecting:
                SetStatusLamp(Theme.LedWarn);
                StatusText.Text = Loc("StrConnecting");
                break;
            case ConnectionStatus.Initializing:
                SetStatusLamp(Theme.LedWarn);
                StatusText.Text = Loc("StrInitializing");
                break;
            case ConnectionStatus.Ready:
                SetStatusLamp(Theme.LedOk);
                StatusText.Text = Loc("StrConnected");
                // From here on packets reach telemetry.db: the reception rate may count silence as silence.
                if (_db != null) _db.ListeningSinceUtc = DateTime.UtcNow;
                // Signal analysis: 5 s after connecting, then every 5 minutes. Each tick also asks our own
                // node for its radio counters (answered inside the node, no airtime); the answer triggers
                // another run with the fresh numbers (OnOwnLocalStatsReceived).
                _analysisTimer?.Dispose();
                _analysisTimer = new System.Threading.Timer(
                    _ => AnalysisTick(),
                    null,
                    TimeSpan.FromSeconds(5),
                    TimeSpan.FromMinutes(5));
                // Once more after a minute: by then the node has sent its own device metrics (channel
                // utilization, transmit airtime), which come once a minute and are usually not there yet
                // at the first run.
                var timerOfThisSession = _analysisTimer;
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(60));
                    if (ReferenceEquals(_analysisTimer, timerOfThisSession)) AnalysisTick();
                });
                // Load last 24h from message DB (once per connection)
                if (_messageDbManager != null)
                    _ = Task.Run(LoadMessagesFromDbAsync);
                break;
            case ConnectionStatus.Disconnecting:
                SetStatusLamp(Theme.LedWarn);
                StatusText.Text = Loc("StrDisconnecting");
                break;
            case ConnectionStatus.Error:
                SetStatusLamp(Theme.LedAlert);
                StatusText.Text = Loc("StrError");
                break;
        }
        UpdateBleSignalHeader();   // 📶 next to the bubble while a Bluetooth link is up (MainWindow.Ble.cs)
    }

    // -- Message DB load / lazy-load -------------------------------------------

    /// <summary>Load last 24h from DB on connection ready. Runs on background thread.</summary>
    private void LoadMessagesFromDbAsync()
    {
        try
        {
            if (_messageDbManager == null) return;
            var since = DateTimeOffset.UtcNow.AddHours(-24).ToUnixTimeSeconds();
            var entries = _messageDbManager.LoadAllChannelMessagesSince(since);
            // Every channel also starts with its newest HistoryFloor messages, however old: a quiet channel
            // used to come up empty, and an empty list (scroll offset 0) made the lazy loader page in the whole
            // history. Now there is always a little context, and only a real scroll-up loads more.
            foreach (var e in _messageDbManager.LoadAllChannelMessagesNewest(HistoryFloor))
                if (!entries.Any(x => x.ChannelIndex == e.ChannelIndex && x.ChannelName == e.ChannelName && x.Id == e.Id))
                    entries.Add(e);
            // Inline (WhatsApp-style) DMs live in the same list as channel messages and are restored here;
            // in window mode the DM window loads its own history. The newest messages of EVERY conversation
            // come along, so the sidebar lists all partners, not only those of the last 24 h.
            var dmEntries = DmInline ? _messageDbManager.LoadDmMessagesSince(since) : new List<Models.MessageDbEntry>();
            if (DmInline)
                foreach (var e in _messageDbManager.LoadDmNewestPerPartner(HistoryFloor))
                    if (!dmEntries.Any(x => x.Id == e.Id)) dmEntries.Add(e);
            if (entries.Count == 0 && dmEntries.Count == 0) return;

            // Oldest first, rows of one second in the order they were stored
            entries = Models.MessageHistory.InTimeOrder(entries);
            dmEntries = Models.MessageHistory.InTimeOrder(dmEntries);

            Dispatcher.BeginInvoke(() =>
            {
                // From here the pager continues, per conversation (see HistoryCursors)
                _historyCursors.Loaded(entries);
                _historyCursors.Loaded(dmEntries);

                foreach (var entry in entries)
                {
                    // Skip if already present (same PacketId + timestamp guard)
                    if (entry.PacketId != 0 && _messageById.ContainsKey(entry.PacketId))
                        continue;

                    var msg = DbEntryToMessageItem(entry);
                    msg.IsOwnMessage = (MyNodeIdOrLive != 0 && msg.FromId == MyNodeIdOrLive);
                    var senderNodeA = _allNodes.FirstOrDefault(n => n.NodeId == msg.FromId);
                    if (senderNodeA != null) msg.SenderShortName = senderNodeA.ShortName;
                    // The colour the user gave the node wins over the one stored with the message
                    if (!string.IsNullOrEmpty(senderNodeA?.ColorHex) && !msg.IsOwnMessage) msg.SenderColorHex = senderNodeA.ColorHex;
                    _allMessages.Add(msg);
                    if (entry.PacketId != 0)
                        _messageById[entry.PacketId] = msg;
                }

                foreach (var entry in dmEntries)
                    RestoreInlineDm(entry, prepend: false);

                // Resolve stored "Kanal N" names against the current channel list, then rebuild.
                RefreshChannelNames();
                SortDmSidebar();
                RebuildVisibleMessages();
                ScrollMessagesToBottom();
            });
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[MsgDB] LoadMessagesFromDbAsync: {ex.Message}");
        }
    }

    /// <summary>Newest messages every channel / conversation starts with regardless of age (on top of the 24 h window).</summary>
    private const int HistoryFloor = 20;
    private bool _lazyLoading;

    /// <summary>Load the next 50 older messages of the OPEN conversation: the inline DM, the selected channel,
    /// or every channel in the "all channels" view. Each conversation continues where its own history was read
    /// to (<see cref="Models.HistoryCursors"/>). Called when the user scrolls to the top.</summary>
    private void LazyLoadOlderMessages()
    {
        if (_messageDbManager == null || _lazyLoading) return;
        _lazyLoading = true;
        try { LazyLoadOlderMessagesCore(); }
        finally { _lazyLoading = false; }
    }

    private readonly Models.HistoryCursors _historyCursors = new();

    private void LazyLoadOlderMessagesCore()
    {
        var allEntries = new List<Models.MessageDbEntry>();

        if (_currentDmPartner != 0)
        {
            long before = _historyCursors.Before(Models.HistoryCursors.Dm(_currentDmPartner));
            allEntries.AddRange(_messageDbManager!.LoadDmConversationBefore(_currentDmPartner, before, 50));
        }
        else
        {
            // Only the channel that is open. Paging every channel made a click on a short channel (which
            // gets one fill page) pull another 50 messages of the busy one, every time.
            bool oneChannel = _messageChannelFilter != null && _messageChannelFilter.Index != 999;
            foreach (var channel in _channels)
            {
                if (oneChannel && channel.Index != _messageChannelFilter!.Index) continue;
                long before = _historyCursors.Before(Models.HistoryCursors.Channel(channel.Index));
                allEntries.AddRange(_messageDbManager!.LoadChannelMessagesBefore(channel.Index, channel.Name, before, 50));
            }
        }

        PrependHistoryEntries(allEntries, keepScrollPosition: true);
    }

    /// <summary>Puts rows read from the history in front of what is on screen and moves the conversations'
    /// history marks. Shared by the pager (scrolling up) and by a search hit that opens further back.</summary>
    private void PrependHistoryEntries(List<Models.MessageDbEntry> allEntries, bool keepScrollPosition)
    {
        if (allEntries.Count == 0) return;

        _historyCursors.Loaded(allEntries);
        allEntries = Models.MessageHistory.InTimeOrder(allEntries);

        // Prepend to message collections while preserving scroll position
        var firstVisible = keepScrollPosition && _messages.Count > 0 ? _messages[0] : null;

        // Newest first, each to the front: the page ends up in front of everything else, oldest first.
        // (Walking it oldest first put every page into the list backwards.)
        for (int i = allEntries.Count - 1; i >= 0; i--)
        {
            var entry = allEntries[i];
            if (entry.PacketId != 0 && _messageById.ContainsKey(entry.PacketId)) continue;
            if (entry.PartnerId != 0) { RestoreInlineDm(entry, prepend: true); continue; }
            var msg = DbEntryToMessageItem(entry);
            msg.IsOwnMessage = (MyNodeIdOrLive != 0 && msg.FromId == MyNodeIdOrLive);
            var senderNodeB = _allNodes.FirstOrDefault(n => n.NodeId == msg.FromId);
            if (senderNodeB != null) msg.SenderShortName = senderNodeB.ShortName;
            if (!string.IsNullOrEmpty(senderNodeB?.ColorHex) && !msg.IsOwnMessage) msg.SenderColorHex = senderNodeB.ColorHex;

            _allMessages.Insert(0, msg);
            if (entry.PacketId != 0) _messageById[entry.PacketId] = msg;
        }

        RefreshChannelNames();
        RebuildVisibleMessages();

        // Restore scroll position to the item that was previously first
        if (firstVisible != null && _messages.Contains(firstVisible))
            MessageListView.ScrollIntoView(firstVisible);
    }

    private static Models.MessageItem DbEntryToMessageItem(Models.MessageDbEntry e)
    {
        var dt = DateTimeOffset.FromUnixTimeSeconds(e.Timestamp).ToLocalTime();
        string timeStr = Models.MessageItem.FormatTime(dt.LocalDateTime);

        return new Models.MessageItem
        {
            Id              = e.PacketId,
            Time            = timeStr,
            SortTime        = dt.LocalDateTime,
            From            = e.FromName,
            FromId          = e.FromId,
            ToId            = e.ToId,
            Message         = e.Message,
            Channel         = e.ChannelIndex.ToString(),
            ChannelIndex    = (uint)e.ChannelIndex,
            ChannelName     = e.ChannelName,
            IsEncrypted     = e.IsEncrypted,
            PkiCipher       = e.Cipher,
            IsViaMqtt       = e.IsViaMqtt,
            ReplyId         = e.ReplyId,
            ReplyFromName   = e.ReplyFromName,
            ReplyPreview    = e.ReplyPreview,
            SenderColorHex  = e.SenderColorHex,
            SenderNote      = e.SenderNote,
            HopCount        = e.HopCount,
            RxSnr           = e.RxSnr,
            RxRssi          = e.RxRssi,
            IsPki           = e.IsPki,
            IsSigned        = e.IsSigned,
            IsAutomated     = e.IsAutomated
        };
    }

    /// <summary>Put a persisted inline DM back into the message list and make sure its partner has a sidebar
    /// entry (history carries no unread badge). The partner's name comes from the live node list first — the
    /// stored sender name may be a placeholder captured before the node was known. A still-encrypted PKI DM
    /// with kept ciphertext is retried (or the sender's key requested), as the DM window does.</summary>
    private void RestoreInlineDm(Models.MessageDbEntry entry, bool prepend)
    {
        if (entry.PartnerId == 0) return;
        if (entry.PacketId != 0 && _messageById.ContainsKey(entry.PacketId)) return;

        var msg = DbEntryToMessageItem(entry);
        // The stored unix time is the radio time from when the row was written. Compare that,
        // not SortTime: a local round-trip is unnecessary, and a row saved before the hide must
        // stay hidden across restart.
        msg.RxUnix = entry.Timestamp;
        uint me = MyNodeIdOrLive;
        msg.IsOwnMessage = me != 0 && msg.FromId == me;

        var partnerNode = _allNodes.FirstOrDefault(n => n.NodeId == entry.PartnerId);
        string partnerName =
            partnerNode != null && !Models.NodeInfo.IsPlaceholderName(partnerNode.Name, entry.PartnerId) ? partnerNode.Name
            : !msg.IsOwnMessage && !Models.NodeInfo.IsPlaceholderName(entry.FromName, entry.PartnerId) ? entry.FromName
            : Models.NodeInfo.DefaultName(entry.PartnerId);
        if (!msg.IsOwnMessage)
        {
            msg.From = partnerName;
            if (partnerNode != null)
            {
                if (!string.IsNullOrEmpty(partnerNode.ShortName)) msg.SenderShortName = partnerNode.ShortName;
                if (!string.IsNullOrEmpty(partnerNode.ColorHex)) msg.SenderColorHex = partnerNode.ColorHex;
            }
        }

        var color = !string.IsNullOrEmpty(partnerNode?.ColorHex) ? partnerNode!.ColorHex : entry.SenderColorHex ?? string.Empty;
        // A hide drops the sidebar row only. The stored message still goes back into the list.
        // Only a stored time after the hide (or opening this person again) brings the row back.
        DmSidebarItem? dmItem = ShouldShowDmSidebar(entry.PartnerId, entry.Timestamp)
            ? GetOrCreateDmItem(entry.PartnerId, partnerName, color)
            : null;
        // Footer shows the partner, not the name of channel index 0 ("LongFast"); the lock glyph says how it
        // was encrypted. The sidebar orders conversations by their latest message.
        msg.ChannelName = partnerName;
        if (dmItem != null && msg.SortTime > dmItem.LastActivity) dmItem.LastActivity = msg.SortTime;

        NoteUnhiddenMessage(entry.PartnerId, msg);
        if (prepend) _allMessages.Insert(0, msg); else _allMessages.Add(msg);
        if (entry.PacketId != 0) _messageById[entry.PacketId] = msg;

        if (msg.IsEncrypted && msg.PkiCipher is { Length: > 0 } && !msg.IsOwnMessage)
        {
            try { _protocolService.RetryOrRequestPendingDm(msg); }
            catch (Exception ex) { Services.Logger.Error($"[MsgDB] DM retry failed: {ex.Message}"); }
        }
    }

    /// <summary>Most recent conversation first, like any messenger. Called after the database restore (which
    /// lists every conversation, not only the last 24 h) and whenever a DM arrives or goes out.</summary>
    private void SortDmSidebar()
    {
        var ordered = _dmSidebarItems.OrderByDescending(d => d.LastActivity).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            int cur = _dmSidebarItems.IndexOf(ordered[i]);
            if (cur != i) _dmSidebarItems.Move(cur, i);
        }
    }

    /// <summary>Fills the visible chat from everything in memory: the open conversation only, in time order.
    /// The ONLY place that does so. Three handlers used to copy the list themselves without sorting, and
    /// the list in memory is not in time order (history pages go to the front, late deliveries to the end):
    /// a click on a channel showed whole blocks of the history in the wrong place.</summary>
    private void RebuildVisibleMessages()
    {
        _messages.Clear();
        foreach (var msg in _allMessages.OrderBy(m => m.SortTime))
        {
            bool passes;
            if (_currentDmPartner != 0)
            {
                // A DM conversation is open: only that partner's messages, both directions.
                passes = IsDmWithPartner(msg, _currentDmPartner);
            }
            else
            {
                // A channel (or "all channels") is open. DMs never belong here — in the inline DM mode they sit
                // in _allMessages and ride on a channel index too (usually 0), which is how every rebuild (history
                // load, channel-name refresh) leaked them into the primary channel (issue #73).
                passes = !IsDmMessage(msg);
                if (passes && _messageChannelFilter != null && _messageChannelFilter.Index != 999
                    && uint.TryParse(msg.Channel, out uint idx))
                    passes = idx == _messageChannelFilter.Index;
            }
            if (passes) _messages.Add(msg);
        }
    }

    private void MessageListView_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Don't lazy-load until the initial scroll-to-bottom has happened — otherwise the
        // startup layout pass (VerticalOffset 0) would immediately drag us back to the top.
        if (!_initialScrollDone) return;
        // Only a real scroll-up into the top edge of a scrollable list loads older history: a short list
        // (quiet channel, few messages in the window) sits at offset 0 permanently, and every layout pass
        // used to re-trigger the load until weeks-old messages were on screen "by themselves".
        if (_messageDbManager != null
            && Models.MessageHistory.ShouldLoadOlder(e.ExtentHeight, e.ViewportHeight, e.VerticalOffset, e.VerticalChange))
            LazyLoadOlderMessages();
    }

    /// <summary>Scroll the chat to the newest message. Deferred to Background priority so the
    /// (virtualized) list has finished its layout pass before we scroll — otherwise the scroll
    /// is a no-op and we stay at the top. Also arms lazy-load-on-scroll-up.</summary>
    private void ScrollMessagesToBottom()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_messages.Count > 0)
                MessageListView.ScrollIntoView(_messages[^1]);
            _initialScrollDone = true;
            FillIfNotScrollable();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Contexts ("dm:<partner>" / "ch:<index>") whose history returned nothing more — no further fill attempts.</summary>
    private readonly HashSet<string> _historyExhausted = new();

    /// <summary>After a rebuild: a conversation whose start messages do not fill the viewport cannot be scrolled,
    /// so scrolling can never reach its older history. Pull exactly one more page then (bounded — not the old
    /// runaway loop) and stay at the newest message; a context with nothing more is remembered.</summary>
    private void FillIfNotScrollable()
    {
        if (_messageDbManager == null) return;
        string ctx = _currentDmPartner != 0 ? $"dm:{_currentDmPartner}" : $"ch:{_messageChannelFilter?.Index ?? -1}";
        if (_historyExhausted.Contains(ctx)) return;
        var sv = FindScrollViewer(MessageListView);
        if (sv == null || !Models.MessageHistory.NeedsFill(sv.ExtentHeight, sv.ViewportHeight)) return;

        int before = _allMessages.Count;
        LazyLoadOlderMessages();
        if (_allMessages.Count == before) { _historyExhausted.Add(ctx); return; }
        if (_messages.Count > 0) MessageListView.ScrollIntoView(_messages[^1]);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject? root)
    {
        if (root == null) return null;
        if (root is ScrollViewer sv) return sv;
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var found = FindScrollViewer(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>The three "clear" buttons need the message database. Says so instead of doing nothing.</summary>
    private bool MessageDbAvailableOrTell()
    {
        if (_messageDbManager != null) return true;
        MessageBox.Show(Loc("StrMsgDbNotEnabled"), Loc("StrMsgDbClearSelectedChannel"),
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    /// <summary>
    /// Takes cleared channel messages out of the running view as well. The database was only half of
    /// it: the messages stayed on screen until the next start, which read as "the button does nothing".
    /// </summary>
    /// <param name="channelIndex">One channel, or null for all channels.</param>
    /// <param name="olderThanDays">0 = everything, otherwise only messages older than that.</param>
    private void RemoveChannelMessagesFromView(int? channelIndex, int olderThanDays)
    {
        DateTime? cutoff = olderThanDays > 0 ? DateTime.Now.AddDays(-olderThanDays) : null;
        for (int i = _allMessages.Count - 1; i >= 0; i--)
        {
            var m = _allMessages[i];
            if (IsDmMessage(m)) continue;
            if (channelIndex.HasValue && !(uint.TryParse(m.Channel, out var idx) && idx == (uint)channelIndex.Value)) continue;
            if (cutoff.HasValue && m.SortTime >= cutoff.Value) continue;
            _allMessages.RemoveAt(i);
            if (m.Id != 0) _messageById.Remove(m.Id);
        }
        RebuildVisibleMessages();
    }

    private void ClearChannelMessages_Click(object sender, RoutedEventArgs e)
    {
        if (!MessageDbAvailableOrTell()) return;
        int days = 0;
        if (ClearChannelAgeComboBox.SelectedItem is System.Windows.Controls.ComboBoxItem item &&
            item.Tag is string tag && int.TryParse(tag, out var d))
            days = d;

        // Not reversible and one click away: ask first.
        string what = days > 0 ? string.Format(Loc("StrMsgDbConfirmChannelsOlder"), days) : Loc("StrMsgDbConfirmChannelsAll");
        if (MessageBox.Show(what, Loc("StrMsgDbClearChannels"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        int deleted = _messageDbManager!.ClearAllChannelDbs(days);
        RemoveChannelMessagesFromView(null, days);
        Services.Logger.Info($"[MsgDB] Channel DBs cleared (olderThanDays={days}, rows={deleted})");
        UpdateStatusBar(string.Format(Loc("StrMsgDbClearedChannels"), deleted));
    }

    private void ClearDmMessages_Click(object sender, RoutedEventArgs e)
    {
        if (!MessageDbAvailableOrTell()) return;
        if (MessageBox.Show(Loc("StrMsgDbConfirmDms"), Loc("StrMsgDbClearDms"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        int deleted = _messageDbManager!.ClearAllDms();

        // Out of the running view too: the inline conversations with their sidebar rows, and what the
        // separate DM window shows.
        for (int i = _allMessages.Count - 1; i >= 0; i--)
        {
            var m = _allMessages[i];
            if (!IsDmMessage(m)) continue;
            _allMessages.RemoveAt(i);
            if (m.Id != 0) _messageById.Remove(m.Id);
        }
        foreach (var fade in _dmHighlightFade.Values) { fade.Cancel(); fade.Dispose(); }
        _dmHighlightFade.Clear();
        _dmSidebarItems.Clear();
        _dmByPartner.Clear();
        _dmNewSince.Clear();
        _dmWindow?.ClearAllConversationMessages();
        if (_currentDmPartner != 0) CloseDmIfCurrent();
        else RebuildVisibleMessages();

        Services.Logger.Info($"[MsgDB] All DM messages cleared (rows={deleted})");
        UpdateStatusBar(string.Format(Loc("StrMsgDbClearedDms"), deleted));
    }

    private void ClearSelectedChannelDb_Click(object sender, RoutedEventArgs e)
    {
        if (!MessageDbAvailableOrTell()) return;
        if (((System.Windows.Controls.Button)sender).Tag is not ChannelInfo channel) return;

        int? days = ShowClearDbDialog(channel.Name);
        if (days == null) return;

        int deleted = _messageDbManager!.ClearChannelDb(channel.Index, channel.Name, days.Value);
        RemoveChannelMessagesFromView(channel.Index, days.Value);
        Services.Logger.Info($"[MsgDB] Channel DB cleared: {channel.Name} (olderThanDays={days}, rows={deleted})");
        UpdateStatusBar(string.Format(Loc("StrMsgDbClearedChannel"), deleted, channel.Name));
    }

    private int? ShowClearDbDialog(string channelName)
    {
        var dlg = new Window
        {
            Title = Loc("StrMsgDbClearSelectedChannel"),
            Width = 380, Height = 185,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        // Without this the dialog is a white Windows box in the dark theme.
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(dlg, true);

        var sp = new System.Windows.Controls.StackPanel { Margin = new Thickness(16) };
        sp.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = string.Format(Loc("StrMsgDbClearChannelPrompt"), channelName),
            Margin = new Thickness(0, 0, 0, 10),
            TextWrapping = TextWrapping.Wrap
        });

        var combo = new System.Windows.Controls.ComboBox
        {
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 16)
        };
        combo.Items.Add(new System.Windows.Controls.ComboBoxItem { Tag = "0",   Content = Loc("StrMsgDbClearAll") });
        combo.Items.Add(new System.Windows.Controls.ComboBoxItem { Tag = "30",  Content = Loc("StrMsgDbClearOlder30") });
        combo.Items.Add(new System.Windows.Controls.ComboBoxItem { Tag = "90",  Content = Loc("StrMsgDbClearOlder90") });
        combo.Items.Add(new System.Windows.Controls.ComboBoxItem { Tag = "365", Content = Loc("StrMsgDbClearOlder365") });
        combo.SelectedIndex = 0;
        sp.Children.Add(combo);

        var btnPanel = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        int? result = null;
        var okBtn = new System.Windows.Controls.Button
        {
            Content = Loc("StrMsgDbClearConfirm"),
            Width = 90,
            Margin = new Thickness(0, 0, 8, 0)
        };
        okBtn.Click += (_, _) =>
        {
            if (combo.SelectedItem is System.Windows.Controls.ComboBoxItem item &&
                item.Tag is string t && int.TryParse(t, out var d))
                result = d;
            dlg.DialogResult = true;
        };
        var cancelBtn = new System.Windows.Controls.Button { Content = Loc("StrCancel"), Width = 90 };
        cancelBtn.Click += (_, _) => { dlg.DialogResult = false; };

        btnPanel.Children.Add(okBtn);
        btnPanel.Children.Add(cancelBtn);
        sp.Children.Add(btnPanel);
        dlg.Content = sp;

        return dlg.ShowDialog() == true ? result : null;
    }

    private void UpdateMessageFilterComboBox()
    {
        // Populate the (hidden) ComboBox without letting its SelectionChanged clobber the
        // sidebar-driven _messageChannelFilter — see MessageChannelFilter_Changed.
        _suppressChannelFilterCombo = true;
        try
        {
            // Speichere aktuelle Auswahl
            var selectedFilter = MessageChannelFilterComboBox.SelectedItem as ChannelInfo;

            // Erstelle Liste mit "Alle" Option
            var filterItems = new List<ChannelInfo>();
            filterItems.Add(new ChannelInfo { Index = 999, Name = Loc("StrAllChannels"), Role = "" });
            filterItems.AddRange(_channels);

            MessageChannelFilterComboBox.ItemsSource = filterItems;

            // Stelle Auswahl wieder her oder wähle "Alle"
            if (selectedFilter != null)
            {
                var restored = filterItems.FirstOrDefault(c => c.Index == selectedFilter.Index);
                MessageChannelFilterComboBox.SelectedItem = restored ?? filterItems[0];
            }
            else
            {
                MessageChannelFilterComboBox.SelectedIndex = 0;
            }
        }
        finally
        {
            _suppressChannelFilterCombo = false;
        }
    }

    // ── Colour scheme: light, dark or as Windows has it (#130) ──

    private string SelectedThemeMode =>
        (ThemeModeComboBox?.SelectedItem as ComboBoxItem)?.Tag as string ?? Services.ThemeModes.System;

    private void SelectThemeMode(string mode)
    {
        if (ThemeModeComboBox.Items.Count == 0)
            foreach (var scheme in Services.ColorSchemes.All)
            {
                var entry = new ComboBoxItem { Tag = scheme.Key };
                entry.SetResourceReference(ContentControl.ContentProperty, scheme.LabelKey);
                ThemeModeComboBox.Items.Add(entry);
            }
        foreach (ComboBoxItem item in ThemeModeComboBox.Items)
            if ((item.Tag as string) == mode) { ThemeModeComboBox.SelectedItem = item; return; }
    }

    /// <summary>Light, dark, "follow Windows" (the UI library then switches along when Windows does) or one
    /// of the designs, see <see cref="Services.ThemeService"/>.</summary>
    private static void ApplyThemeMode(string mode) => Services.ThemeService.Apply(mode);

    // ── Text size ──

    private int SelectedUiScale =>
        (UiScaleComboBox?.SelectedItem as ComboBoxItem)?.Tag is int percent ? percent : Services.UiScales.Default;

    private void SelectUiScale(int percent)
    {
        if (UiScaleComboBox.Items.Count == 0)
            foreach (int step in Services.UiScales.Steps)
            {
                var entry = new ComboBoxItem { Tag = step };
                entry.SetResourceReference(ContentControl.ContentProperty, $"StrUiScale{step}");
                UiScaleComboBox.Items.Add(entry);
            }
        percent = Services.UiScales.Normalize(percent);
        foreach (ComboBoxItem item in UiScaleComboBox.Items)
            if (item.Tag is int step && step == percent) { UiScaleComboBox.SelectedItem = item; return; }
    }

    private void UiScale_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (UiScaleComboBox?.SelectedItem == null) return;
        Services.UiScale.Set(SelectedUiScale);
        // Applies at once, so it is stored at once (not while LoadSettings fills the box).
        if (!MaySaveSetting || _currentSettings.UiScalePercent == SelectedUiScale) return;
        _currentSettings = _currentSettings with { UiScalePercent = SelectedUiScale };
        SettingsService.Save(_currentSettings);
    }

    private void ThemeMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeModeComboBox?.SelectedItem == null) return;
        try
        {
            ApplyThemeMode(SelectedThemeMode);
            Services.Logger.Info($"Theme changed to: {SelectedThemeMode}");
            // Applies at once, so it is stored at once (not while LoadSettings fills the box).
            if (MaySaveSetting && _currentSettings.Theme != SelectedThemeMode)
            {
                _currentSettings = _currentSettings with
                {
                    ThemeMode = SelectedThemeMode,
                    DarkMode = Services.ThemeModes.IsDark(SelectedThemeMode),
                };
                SettingsService.Save(_currentSettings);
            }
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Error changing theme: {ex.Message}");
        }
    }

    private void OpenDmWindow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var win = EnsureDmWindow();

            if (win.IsVisible)
                win.Activate();
            else
            {
                win.Show();
                win.Activate();
            }

            // Selected tab may be unchanged after Hide() — mark it read explicitly.
            win.MarkSelectedConversationRead();
            OpenDmWindowButton.FontWeight = FontWeights.Normal;
            UpdateDmUnreadUi(win.TotalUnreadCount);
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR opening DM window: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrDmWindowOpenError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void MessageChannelFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        // The ComboBox is hidden and only ever changes programmatically (via
        // UpdateMessageFilterComboBox). Ignore those so it can't overwrite the sidebar filter.
        if (_suppressChannelFilterCombo) return;
        try
        {
            _messageChannelFilter = MessageChannelFilterComboBox.SelectedItem as ChannelInfo;

            // Reload messages with new filter from ALL messages
            RebuildVisibleMessages();

            // Send-channel now follows the sidebar selection (ActiveChannelComboBox removed).
            if (_messageChannelFilter != null && _messageChannelFilter.Index != 999)
                _activeChannelIndex = (int)_messageChannelFilter.Index;

            Services.Logger.Info($"Message filter changed to: {_messageChannelFilter?.Name ?? "Alle"} ({_messages.Count}/{_allMessages.Count} messages)");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Error changing message filter: {ex.Message}");
        }
    }

    private void SendDmToNode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Hole ausgewählten Knoten
            var selectedNode = SelectedNodeForMenu;
            if (selectedNode == null)
            {
                MessageBox.Show(Loc("StrSelectNodeFirst"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Prüfe ob eigener Knoten
            if (selectedNode.NodeId == _myNodeId)
            {
                MessageBox.Show(Loc("StrNoDmToSelf"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Über OpenDmToNode leiten, damit der Inline/Fenster-Schalter aus den
            // Einstellungen respektiert wird (Inline: springt in den Nachrichten-Tab,
            // Fenster: öffnet das DM-Fenster und den passenden Chat).
            OpenDmToNode(selectedNode);

            Services.Logger.Info($"Opening DM chat with node: {selectedNode.Name} ({selectedNode.Id})");
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR in SendDmToNode_Click: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrChatOpenError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool _closeTeardownStarted;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Second pass: the worker below finished and called Shutdown(), which closes this window again.
        if (_closeTeardownStarted)
        {
            base.OnClosing(e);
            return;
        }
        if (!ConfirmCloseWithUnsavedSettings())
        {
            e.Cancel = true;                     // the user wants to stay
            return;
        }
        _closeTeardownStarted = true;

        // First pass only. The connected-close path hides the window and Shutdown()
        // enters OnClosing again; the placement must be captured before that hide.
        SaveWindowPlacement();

        try
        {
            if (_connectionService?.IsConnected == true)
            {
                // Never tear the device link down on the UI thread. The BLE teardown joins the reader thread
                // and disposes WinRT objects; on the STA thread that pumps messages re-entrantly and has
                // ended the process without a trace (bug report 2026-11-15: the log stops right after
                // "[BLE] Disconnecting..."). Hide the window at once, disconnect on a worker with a hard
                // time limit, then shut down — the same pattern the Disconnect button uses.
                e.Cancel = true;
                Services.Logger.Info("Application closing...");
                _intentionalDisconnect = true;   // no auto-reconnect while we are leaving
                _isReconnecting = false;
                try { Hide(); } catch { }

                var protocol = _protocolService;
                var connection = _connectionService;
                _ = Task.Run(async () =>
                {
                    var teardown = Task.Run(() =>
                    {
                        try { protocol?.Disconnect(); }
                        catch (Exception ex) { Services.Logger.Error($"Close: protocol disconnect failed: {ex.Message}"); }
                        System.Threading.Thread.Sleep(100);
                        try { connection?.Disconnect(); }
                        catch (Exception ex) { Services.Logger.Error($"Close: connection disconnect failed: {ex.Message}"); }
                    });
                    if (await Task.WhenAny(teardown, Task.Delay(5000)) == teardown)
                        Services.Logger.Info("Disconnected");
                    else
                        Services.Logger.Warn("Disconnect on close took longer than 5 s — exiting anyway");
                    Services.Logger.Close();
                    try { await Dispatcher.InvokeAsync(() => Application.Current.Shutdown()); }
                    catch { Environment.Exit(0); }
                });
                return;
            }
            Services.Logger.Close();
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Error during close: {ex.Message}");
            Services.Logger.Close();
        }

        // Force application shutdown
        Application.Current.Shutdown();

        base.OnClosing(e);
    }

}
