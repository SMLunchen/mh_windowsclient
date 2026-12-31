using System.Windows;
using System.Windows.Controls;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using ThemeKeys = MeshhessenClient.Services.Theme;

namespace MeshhessenClient;

/// <summary>"Test connection" on the MQTT page: the broker from this computer with the values in the form,
/// then the way the node takes (the client's proxy, or the node's own network and MQTT state).</summary>
public partial class NodeConfigWindow
{
    /// <summary>Set by the main window: is the client's MQTT proxy connected to its broker right now?</summary>
    public Func<bool>? MqttProxyConnected { get; set; }

    private async void MqttTest_Click(object sender, RoutedEventArgs e)
    {
        MqttTestButton.IsEnabled = false;
        ShowMqttTestLines(new[] { new MqttTestLine(MqttTestTone.Neutral, "StrNcMqttTestRunning") });
        try
        {
            var endpoint = MqttEndpoint.Resolve(MqttAddressTextBox.Text, MqttTlsCheckBox.IsChecked == true,
                MqttUsernameTextBox.Text.Trim(), MqttPasswordBox.Text.Trim());
            string root = MqttEndpoint.RootTopic(MqttRootTextBox.Text);
            bool proxy = MqttProxyCheckBox.IsChecked == true;
            var input = new MqttTestInput(
                MqttEnabled: MqttEnabledCheckBox.IsChecked == true,
                ProxyToClient: proxy,
                MapReporting: MqttMapReportingCheckBox.IsChecked == true,
                AnyChannelUsesMqtt: _loadedChannels.Any(c => c != null && c.Role != ChannelRole.Disabled &&
                                                             (c.Settings?.UplinkEnabled == true || c.Settings?.DownlinkEnabled == true)),
                UnsavedChanges: MqttFormDiffersFromNode());

            // Both at once: the broker from here, and what the node says about its own connection
            var probeTask = MqttProbe.RunAsync(endpoint, $"{root}/#");
            Task<DeviceConnectionStatus?> nodeTask = proxy
                ? Task.FromResult<DeviceConnectionStatus?>(null)
                : AskNodeConnectionStatusAsync();
            var probe = await probeTask;
            var nodeStatus = await nodeTask;

            ShowMqttTestLines(MqttTestReport.Build(input, probe, nodeStatus, nodeAnswered: nodeStatus != null,
                proxyConnected: MqttProxyConnected?.Invoke() == true));
        }
        catch (Exception ex)
        {
            Logger.Warn($"[MQTT] connection test failed: {ex.Message}");
            ShowMqttTestLines(new[] { new MqttTestLine(MqttTestTone.Fail, "StrNcMqttTestOther", "", ex.Message) });
        }
        finally
        {
            MqttTestButton.IsEnabled = true;
        }
    }

    private async Task<DeviceConnectionStatus?> AskNodeConnectionStatusAsync()
    {
        try { return await _target.GetConnectionStatusAsync(TimeSpan.FromSeconds(4)); }
        catch (Exception ex)
        {
            Logger.Warn($"[MQTT] connection status of the node not read: {ex.Message}");
            return null;
        }
    }

    /// <summary>The node answers for what it has stored; the form may already say something else.</summary>
    private bool MqttFormDiffersFromNode()
    {
        var saved = _loadedMqtt;
        if (saved == null) return true;
        return saved.Enabled != (MqttEnabledCheckBox.IsChecked == true)
            || saved.ProxyToClientEnabled != (MqttProxyCheckBox.IsChecked == true)
            || saved.TlsEnabled != (MqttTlsCheckBox.IsChecked == true)
            || (saved.Address ?? "") != MqttAddressTextBox.Text.Trim()
            || (saved.Username ?? "") != MqttUsernameTextBox.Text.Trim()
            || (saved.Password ?? "") != MqttPasswordBox.Text.Trim()
            || (saved.Root ?? "") != MqttRootTextBox.Text.Trim();
    }

    private void ShowMqttTestLines(IEnumerable<MqttTestLine> lines)
    {
        MqttTestResultPanel.Children.Clear();
        foreach (var line in lines)
        {
            string mark = line.Tone switch
            {
                MqttTestTone.Ok => "✔ ",
                MqttTestTone.Fail => "✖ ",
                MqttTestTone.Warn => "⚠ ",
                _ => "",
            };
            var text = new TextBlock { Text = mark + Loc(line.Key, line.Args), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1), FontSize = 12 };
            text.SetResourceReference(TextBlock.ForegroundProperty, line.Tone switch
            {
                MqttTestTone.Ok => ThemeKeys.Ok,
                MqttTestTone.Fail => ThemeKeys.Alert,
                MqttTestTone.Warn => ThemeKeys.Warn,
                _ => ThemeKeys.TextMuted,
            });
            MqttTestResultPanel.Children.Add(text);
        }
        MqttTestResultPanel.Visibility = Visibility.Visible;
    }
}
