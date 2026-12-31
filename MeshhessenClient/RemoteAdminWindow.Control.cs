using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using RoutingErrorText = MeshhessenClient.Models.RoutingErrorText;
using Theme = MeshhessenClient.Services.Theme;   // Meshtastic.Protobufs has a Theme too

namespace MeshhessenClient;

// Single actions: restart, shutdown, resets, favourites on the target. Each goes through the session, which
// renews the passkey first when it is too old, and each ends with what is known: acknowledged by the target,
// refused with the reason, or no answer.
public partial class RemoteAdminWindow
{
    /// <summary>Sends one action and shows its outcome. Returns true when the target acknowledged it.</summary>
    /// <param name="answerUnlikely">The action takes the target off the mesh (factory reset): silence is the
    /// normal outcome and is said so instead of raising a warning.</param>
    private async Task<bool> RunActionAsync(string labelKey, AdminMessage message, bool answerUnlikely = false)
    {
        SetStatus("StrRa2StatusSending", Theme.LedInfo);
        var result = await _session.SendActionAsync(message);
        if (_closed) return false;
        string label = Loc(labelKey);
        switch (result.State)
        {
            case RemoteWriteState.Acknowledged:
                // an ACK from firmware before 2.8.3 only proves arrival: it acknowledged refused commands as well
                bool proves = FirmwareCaps.NaksRefusedAdminWrites(_session.FirmwareVersion);
                SetStatusText($"{label} – {Loc(proves ? "StrRaAckConfirmed" : "StrRa2AckLegacy")}", Theme.LedOk);
                return true;
            case RemoteWriteState.NoAnswer:
                SetStatusText($"{label} – {Loc(answerUnlikely ? "StrRa2AckNotExpected" : "StrRaAckNone")}", Theme.LedWarn);
                if (!answerUnlikely) Tell(string.Format(Loc("StrRa2ActionNoAnswer"), label), MessageBoxImage.Warning);
                return false;
            case RemoteWriteState.Refused:
                SetStatus("StrRemoteAdminRejected", Theme.LedAlert);
                Tell(string.Format(Loc("StrRaWriteRefused"), label, RefusalText(result.Error)), MessageBoxImage.Warning);
                return false;
            default:
                ReportNotSent(result);
                return false;
        }
    }

    private async void RebootButton_Click(object sender, RoutedEventArgs e)
    {
        if (Ask(Loc("StrRemoteAdminRebootConfirm")) != MessageBoxResult.Yes) return;
        await RunAsync(() => RunActionAsync("StrRemoteAdminRebooting", new AdminMessage { RebootSeconds = 3 }));
    }

    private async void ShutdownButton_Click(object sender, RoutedEventArgs e)
    {
        // only offered when the target says it can shut down at all (DeviceMetadata.canShutdown)
        if (_session.Metadata?.CanShutdown != true) return;
        if (Ask(Loc("StrRa2AskShutdown"), MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await RunAsync(() => RunActionAsync("StrRemoteAdminShutdown", new AdminMessage { ShutdownSeconds = 3 }));
    }

    private async void NodeDbResetButton_Click(object sender, RoutedEventArgs e)
    {
        // Remote node: the "reset our internal DB" option doesn't apply.
        var dlg = new NodeDbResetDialog(showInternalOption: false) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        // nodedb_reset value == keepFavorites → wipe favorites means sending false.
        await RunAsync(() => RunActionAsync("StrRaNodeDbResetSent", new AdminMessage { NodedbReset = !dlg.WipeFavorites }));
    }

    private async void FactoryResetConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (Ask(Loc("StrRa2AskFactoryConfig"), MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await RunAsync(() => RunActionAsync("StrRa2FactoryConfigSent", new AdminMessage { FactoryResetConfig = 1 }, answerUnlikely: true));
    }

    private async void FactoryResetDeviceButton_Click(object sender, RoutedEventArgs e)
    {
        // asked twice: this one also throws away the node's keys, so it comes back as another node
        if (Ask(Loc("StrRa2AskFactoryDevice"), MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (Ask(string.Format(Loc("StrRa2AskFactoryDeviceAgain"), _targetNode.Name), MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await RunAsync(() => RunActionAsync("StrRa2FactoryDeviceSent", new AdminMessage { FactoryResetDevice = 1 }, answerUnlikely: true));
    }

    // ===== Favourite of the target on our own node =====

    private async void FavoriteButton_Click(object sender, RoutedEventArgs e)
    {
        _isFavorite = !_isFavorite;
        UpdateFavoriteButton();
        try
        {
            if (_isFavorite)
                await _session.Service.AddFavoriteNodeAsync(_targetNode.NodeId);
            else
                await _session.Service.RemoveFavoriteNodeAsync(_targetNode.NodeId);
        }
        catch (Exception ex)
        {
            // Revert UI state on failure
            _isFavorite = !_isFavorite;
            UpdateFavoriteButton();
            if (!_closed) Tell($"{Loc("StrRa2ErrOperation")}\n{ex.Message}", MessageBoxImage.Error);
        }
    }

    // ===== Favourites on the target =====

    /// <summary>Why a write did not get its acknowledgement.</summary>
    private string ActionFailureText(RemoteWriteResult result) => result.State switch
    {
        RemoteWriteState.Refused => RoutingErrorText.Describe(result.Error),
        RemoteWriteState.NoSession => string.Format(Loc("StrRa2NoSession"),
            FailureText(result.Session.Failure, result.Session.Error, result.Session.Detail)),
        RemoteWriteState.NotConnected => Loc("StrRa2ReasonNotConnected"),
        RemoteWriteState.SendFailed => result.Detail ?? Loc("StrRemoteAdminError"),
        _ => Loc("StrRaAckNone"),
    };

    private async void AddFavoriteNode_Click(object sender, RoutedEventArgs e)
    {
        if (FavoriteNodeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not uint nodeId) return;
        await RunAsync(() => AddFavoriteNodeAsync(nodeId, item.Content));
    }

    /// <summary>Sequenced like the Android app: the contact goes out only with a public key (an empty one
    /// could overwrite the key the target holds, older firmware persisted it), set_favorite_node only after the
    /// target acknowledged add_contact (the firmware ignores favourites for nodes it does not hold), and the
    /// result is the target's own answer.</summary>
    private async Task AddFavoriteNodeAsync(uint nodeId, object name)
    {
        SetStatus("StrRa2StatusSending", Theme.LedInfo);
        var ackTimeout = TimeSpan.FromSeconds(30);
        var contact = await _session.AddContactAsync(nodeId, ackTimeout);
        if (_closed) return;
        if (contact == null)
        {
            SetIdleStatus();
            Tell(string.Format(Loc("StrRaFavoriteNoKey"), name), MessageBoxImage.Warning);
            return;
        }
        if (!contact.Value.IsAcknowledged)
        {
            SetIdleStatus();
            Tell(string.Format(Loc("StrRaFavoriteAckFailed"), name, ActionFailureText(contact.Value)), MessageBoxImage.Warning);
            return;
        }
        var favourite = await _session.SendActionAsync(new AdminMessage { SetFavoriteNode = nodeId }, ackTimeout);   // field 39
        if (_closed) return;
        SetIdleStatus();
        if (favourite.IsAcknowledged)
            Tell(string.Format(Loc("StrRaFavoritesAdded"), name));
        else
            Tell(string.Format(Loc("StrRaFavoriteAckFailed"), name, ActionFailureText(favourite)), MessageBoxImage.Warning);
    }

    private async void RemoveFavoriteNode_Click(object sender, RoutedEventArgs e)
    {
        if (FavoriteNodeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not uint nodeId) return;
        await RunAsync(async () =>
        {
            SetStatus("StrRa2StatusSending", Theme.LedInfo);
            var result = await _session.SendActionAsync(new AdminMessage { RemoveFavoriteNode = nodeId }, TimeSpan.FromSeconds(30));
            if (_closed) return;
            SetIdleStatus();
            if (result.IsAcknowledged)
                Tell(string.Format(Loc("StrRaFavoritesRemoved"), item.Content));
            else
                Tell(string.Format(Loc("StrRaFavoriteRemoveFailed"), item.Content, ActionFailureText(result)), MessageBoxImage.Warning);
        });
    }
}
