using System.Windows;
using MeshhessenClient.Models;

namespace MeshhessenClient;

/// <summary>
/// Manual key verification: the node menu entry that starts one, and the routing of the device's handshake
/// steps into the single <see cref="KeyVerificationWindow"/> (the device itself has one session slot).
/// </summary>
public partial class MainWindow
{
    private KeyVerificationWindow? _keyVerificationWindow;

    private async void NodeContextMenu_VerifyKey_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNodeForMenu is not NodeInfo node) return;
        if (!_connectionService.IsConnected)
        {
            UpdateStatusBar(Loc("StrKvNotConnected"));
            return;
        }
        if (node.NodeId == _myNodeId) return;
        if (_keyVerificationWindow is { IsFinished: false })
        {
            _keyVerificationWindow.Activate();
            return;
        }
        var window = OpenKeyVerificationWindow(node.NodeId, node.Name);
        await window.StartAsync();
    }

    private KeyVerificationWindow OpenKeyVerificationWindow(uint nodeId, string name)
    {
        _keyVerificationWindow?.Close();
        // A session another node opened must not pull the keyboard focus away from what the user types.
        var window = new KeyVerificationWindow(_protocolService, nodeId, name) { Owner = this, ShowActivated = nodeId != 0 };
        window.Closed += (_, _) => { if (ReferenceEquals(_keyVerificationWindow, window)) _keyVerificationWindow = null; };
        window.Verified += OnKeyVerified;
        _keyVerificationWindow = window;
        window.Show();
        return window;
    }

    private void OnKeyVerification(object? sender, KeyVerificationEvent step)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_keyVerificationWindow is not { IsFinished: false })
            {
                // Nothing to tell when no dialog waits for it: the notice flyout already says why.
                if (step.Step == KeyVerificationStep.Unavailable) return;
                // Another node started it, or the user did on the device itself.
                OpenKeyVerificationWindow(0, string.IsNullOrWhiteSpace(step.RemoteName) ? "?" : step.RemoteName);
                if (!IsActive && _currentSettings.MessageToasts)
                    Services.ToastService.ShowMessage(Loc("StrKvTitle"), string.Format(Loc("StrKvIncomingToast"), step.RemoteName));
            }
            _keyVerificationWindow!.OnEvent(step);
        });
    }

    /// <summary>The user accepted: show the node as verified right away. Without a node number (a session
    /// another node started) the long name decides, and only when exactly one node carries it.</summary>
    private void OnKeyVerified(uint nodeId, string name)
    {
        NodeInfo? node = nodeId != 0
            ? _allNodes.FirstOrDefault(n => n.NodeId == nodeId)
            : _allNodes.Where(n => n.Name == name).Take(2).ToList() is { Count: 1 } single ? single[0] : null;
        if (node == null) return;
        node.KeyVerified = true;
        _protocolService.MarkKeyVerified(node.NodeId);
        ApplyNodeSortAndFilterCore();
    }
}
