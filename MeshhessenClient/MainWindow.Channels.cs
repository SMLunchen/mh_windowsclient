using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Channels tab: editing a channel, and sharing or importing the channel set as a link or QR code.
/// </summary>
public partial class MainWindow
{
    private bool ChannelsReady()
    {
        if (_connectionService?.IsConnected == true && _protocolService != null) return true;
        MessageBox.Show(Loc("StrFwErrNotConnected"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    /// <summary>Name and key (Base64) of what the node has, for the "already there" checks.</summary>
    private bool NodeHasChannel(string name, byte[] psk)
    {
        var wanted = ChannelEdit.Identity(name, psk, _currentLoRaConfig);
        return _protocolService.GetRawChannels()
            .Where(c => c.Role != ChannelRole.Disabled)
            .Any(c => ChannelEdit.Identity(c.Settings, _currentLoRaConfig) == wanted);
    }

    private void ChannelsListView_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(ChannelsListView, source) is ListViewItem)
            EditChannel_Click(sender, e);
    }

    private async void EditChannel_Click(object sender, RoutedEventArgs e)
    {
        if (ChannelsListView.SelectedItem is not ChannelInfo selected)
        {
            MessageBox.Show(Loc("StrChSelectFirst"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!ChannelsReady()) return;

        // set_channel replaces the whole channel: the edit starts from what the node reported, so the
        // position precision and the other module settings stay.
        var raw = _protocolService.GetRawChannel(selected.Index);
        if (raw == null || raw.Role == ChannelRole.Disabled)
        {
            MessageBox.Show(Loc("StrMwChEditNotLoaded"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var settings = raw.Settings ?? new ChannelSettings();
        bool isPrimary = raw.Role == ChannelRole.Primary;
        var dialog = new AddChannelWindow(settings.Name, settings.Psk.ToByteArray(), isPrimary,
            settings.UplinkEnabled, settings.DownlinkEnabled) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        try
        {
            bool sameIdentity = ChannelEdit.Identity(dialog.ChannelName, dialog.Psk, _currentLoRaConfig)
                                == ChannelEdit.Identity(settings, _currentLoRaConfig);
            if (!sameIdentity && NodeHasChannel(dialog.ChannelName, dialog.Psk))
            {
                MessageBox.Show(Loc("StrMwChExists"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var edited = ChannelEdit.WithNameKeyAndLinks(raw, dialog.ChannelName, dialog.Psk, dialog.Uplink, dialog.Downlink);
            await _protocolService.WriteChannelAsync(edited);
            // a muted channel stays muted under its new name (mutes go by channel name)
            if (dialog.ChannelName != selected.Name && dialog.ChannelName.Length > 0 && _mutes.IsChannelMuted(selected.Name))
            {
                long until = _mutes.Channels[selected.Name];
                _mutes.UnmuteChannel(selected.Name);
                _mutes.MuteChannel(dialog.ChannelName, until == MuteList.Forever ? null : DateTimeOffset.FromUnixTimeSeconds(until) - DateTimeOffset.UtcNow);
                StoreMutes();
            }
            await Task.Delay(1000);
            await _protocolService.RefreshChannelAsync(selected.Index);
            UpdateMeshHessenButtonState();
            UpdateStatusBar(string.Format(Loc("StrMwChEdited"), selected.Index));
            Logger.Info($"Channel {selected.Index} edited");
        }
        catch (Exception ex)
        {
            Logger.Error($"Editing channel {selected.Index} failed: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrMwChEditError"), ex.Message), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShareChannels_Click(object sender, RoutedEventArgs e)
    {
        if (!ChannelsReady()) return;
        var channels = _protocolService.GetRawChannels();
        if (!channels.Any(c => c.Role != ChannelRole.Disabled))
        {
            MessageBox.Show(Loc("StrMwChEditNotLoaded"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var window = new ChannelShareWindow(channels, _currentLoRaConfig?.Clone()) { Owner = this };
        window.Closing += (_, _) => { try { Activate(); } catch { } };
        window.ShowDialog();
    }

    private async void ImportChannels_Click(object sender, RoutedEventArgs e)
    {
        if (!ChannelsReady()) return;
        var dialog = new ChannelImportWindow(_protocolService.GetRawChannels(), _currentLoRaConfig?.Clone()) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Plan is not { CanApply: true } plan) return;

        try
        {
            UpdateStatusBar(Loc("StrMwImportWriting"));
            await _protocolService.ApplyChannelSetAsync(plan.Writes, dialog.LoraToWrite);

            // The commit restarts the node: say so, and wait for the link to come back.
            UpdateStatusBar(Loc("StrMwImportRestarting"));
            bool back = await WaitForReconnectAndInitAsync();
            UpdateMeshHessenButtonState();
            if (back)
            {
                UpdateStatusBar(Loc("StrMwImportDone"));
                MessageBox.Show(Loc("StrMwImportDoneText"), Loc("StrMwImportTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                UpdateStatusBar(Loc("StrMhReconnectFailed"));
                MessageBox.Show(Loc("StrMwImportNoReconnect"), Loc("StrMwImportTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"Importing the channel set failed: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrMwImportError"), ex.Message), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
