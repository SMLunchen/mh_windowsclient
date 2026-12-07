using System;
using System.Threading.Tasks;
using System.Windows;

namespace MeshhessenClient;

/// <summary>Auto-connect on start (#99): with the setting on, the client connects to the last used device of the
/// last used connection type as soon as the window is up. Serial needs the port in the refreshed port list,
/// Bluetooth a device scan first (which pre-selects the last device), TCP just the stored host.</summary>
public partial class MainWindow
{
    private async Task TryAutoConnectAsync()
    {
        if (!_currentSettings.AutoConnectOnStart) return;
        if (_connectionService?.IsConnected == true) return;
        try
        {
            await Task.Delay(500);   // let the first layout pass and the port refresh settle
            string target;
            switch (_currentConnectionType)
            {
                case Services.ConnectionType.Serial:
                    if (PortComboBox?.SelectedItem is not string port)
                    {
                        Services.Logger.WriteLine("[AutoConnect] last COM port not present — not connecting");
                        return;
                    }
                    target = port;
                    break;

                case Services.ConnectionType.Bluetooth:
                    await ScanBluetoothAsync(interactive: false);   // fills the list and pre-selects LastBtDevice
                    if (BluetoothDeviceComboBox?.SelectedItem is not Models.BluetoothDeviceInfo dev)
                    {
                        Services.Logger.WriteLine("[AutoConnect] last Bluetooth device not found — not connecting");
                        return;
                    }
                    target = dev.Name;
                    break;

                case Services.ConnectionType.Tcp:
                    var host = TcpHostTextBox?.Text?.Trim();
                    if (string.IsNullOrEmpty(host))
                    {
                        Services.Logger.WriteLine("[AutoConnect] no TCP host stored — not connecting");
                        return;
                    }
                    target = host;
                    break;

                default:
                    return;
            }
            if (_connectionService?.IsConnected == true) return;   // the user was faster
            Services.Logger.WriteLine($"[AutoConnect] connecting to {target} ({_currentConnectionType})");
            UpdateStatusBar(string.Format(Loc("StrAutoConnecting"), target));
            Connect_Click(ConnectButton, new RoutedEventArgs());
        }
        catch (Exception ex)
        {
            Services.Logger.WriteLine($"[AutoConnect] failed: {ex.Message}");
        }
    }
}
