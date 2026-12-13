using System.Windows;
using System.Windows.Controls;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Network nodes in the connection bar (#113): the host field lists favourites the user named, the addresses
/// a connection succeeded to, and nodes that answer a search on the local network (mDNS, like the phone apps).
/// </summary>
public partial class MainWindow
{
    private List<TcpEndpoint> _tcpDiscovered = new();
    private bool _tcpChoicesUpdating;

    /// <summary>Rebuilds the list without disturbing what stands in the field.</summary>
    private void RefreshTcpHostChoices(AppSettings? settings = null)
    {
        if (TcpHostBox == null) return;
        settings ??= _currentSettings;
        var text = TcpHostBox.Text;
        _tcpChoicesUpdating = true;
        try
        {
            TcpHostBox.ItemsSource = TcpEndpointLists.BuildChoices(settings.TcpFavoriteHosts, settings.TcpRecentHosts, _tcpDiscovered);
            TcpHostBox.SelectedItem = null;
            TcpHostBox.Text = text;
        }
        finally
        {
            _tcpChoicesUpdating = false;
        }
    }

    /// <summary>Picking an entry also sets its port; the editable field shows the host.</summary>
    private void TcpHostBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_tcpChoicesUpdating) return;
        if (TcpHostBox.SelectedItem is TcpHostChoice choice && TcpPortTextBox != null)
            TcpPortTextBox.Text = choice.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The address in the two fields, or null while it is incomplete.</summary>
    private TcpEndpoint? CurrentTcpEndpoint()
    {
        var host = TcpHostBox?.Text?.Trim();
        if (string.IsNullOrEmpty(host)) return null;
        if (!int.TryParse(TcpPortTextBox?.Text, out var port) || port <= 0 || port > 65535) return null;
        return new TcpEndpoint(host, port);
    }

    /// <summary>A connection to this address came up: move it to the top of the recently used addresses.
    /// The caller saves the settings.</summary>
    private void RememberTcpEndpoint(string host, int port)
    {
        TcpEndpointLists.Remember(_currentSettings.TcpRecentHosts, new TcpEndpoint(host, port));
        RefreshTcpHostChoices();
    }

    /// <summary>Our own node's name became known while connected over the network: show it next to the address.</summary>
    private void NoteTcpNodeName(string? name)
    {
        if (_currentConnectionType != ConnectionType.Tcp || _lastConnectionParams is not TcpConnectionParameters tcp) return;
        if (string.IsNullOrWhiteSpace(name) || name == "Unknown") return;
        var here = new TcpEndpoint(tcp.Hostname, tcp.Port, name);
        var known = _currentSettings.TcpRecentHosts.FirstOrDefault(e => e.SameAddress(here));
        if (known == null || known.Name == name) return;
        _currentSettings.TcpRecentHosts[_currentSettings.TcpRecentHosts.IndexOf(known)] = here;
        try { SettingsService.Save(_currentSettings); } catch { }
        RefreshTcpHostChoices();
    }

    /// <summary>★: name the address in the fields and keep it, or rename / remove it when it is a favourite already.</summary>
    private void TcpFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTcpEndpoint() is not { } endpoint)
        {
            UpdateStatusBar(Loc("StrEnterTcpHost"));
            return;
        }
        var favorite = _currentSettings.TcpFavoriteHosts.FirstOrDefault(f => f.SameAddress(endpoint));
        var suggestion = favorite?.Name
            ?? _currentSettings.TcpRecentHosts.FirstOrDefault(r => r.SameAddress(endpoint))?.Name
            ?? _tcpDiscovered.FirstOrDefault(d => d.SameAddress(endpoint))?.Name
            ?? string.Empty;

        var dialog = new TcpFavoriteDialog(endpoint.Address, suggestion, isFavorite: favorite != null) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        if (dialog.Remove)
            TcpEndpointLists.RemoveFavorite(_currentSettings.TcpFavoriteHosts, endpoint);
        else
            TcpEndpointLists.SetFavorite(_currentSettings.TcpFavoriteHosts, endpoint with { Name = dialog.Alias });
        try { SettingsService.Save(_currentSettings); } catch { }
        RefreshTcpHostChoices();
        UpdateStatusBar(string.Format(Loc(dialog.Remove ? "StrTcpFavoriteRemoved" : "StrTcpFavoriteSaved"), endpoint.Address));
    }

    /// <summary>🔍: ask the local network for Meshtastic nodes and offer the answers in the host list.</summary>
    private async void TcpDiscover_Click(object sender, RoutedEventArgs e)
    {
        TcpDiscoverButton.IsEnabled = false;
        UpdateStatusBar(Loc("StrTcpDiscovering"));
        try
        {
            var services = await MdnsDiscovery.DiscoverAsync(MdnsDiscovery.MeshtasticService, TimeSpan.FromSeconds(3), CancellationToken.None);
            _tcpDiscovered = services
                .Select(s => new TcpEndpoint(s.Host, s.Port, s.DisplayName))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            RefreshTcpHostChoices();
            if (_tcpDiscovered.Count == 0)
            {
                UpdateStatusBar(Loc("StrTcpDiscoverNone"));
                return;
            }
            UpdateStatusBar(string.Format(Loc("StrTcpDiscoverFound"), _tcpDiscovered.Count));
            TcpHostBox.IsDropDownOpen = true;
        }
        catch (Exception ex)
        {
            Logger.WriteLine($"[mDNS] search failed: {ex.Message}");
            UpdateStatusBar(Loc("StrTcpDiscoverNone"));
        }
        finally
        {
            TcpDiscoverButton.IsEnabled = true;
        }
    }
}
