using System.Windows;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Open child windows and the protocol service. The main window creates a new protocol service on every
/// connect and reconnect; a window that was opened before holds the old one and talks into the void. A
/// window that wants to go on after a reconnect is registered with <see cref="FollowProtocolService"/>:
/// it is handed every new service, and told when the link is lost, until it closes.
/// </summary>
public partial class MainWindow
{
    private readonly List<(Window Window, Action<MeshtasticProtocolService> Rebind, Action? LinkLost)> _protocolFollowers = new();

    /// <summary>
    /// Keeps <paramref name="window"/> on the protocol service in use. <paramref name="rebind"/> runs on
    /// the UI thread each time a new service replaced the old one, <paramref name="linkLost"/> when the
    /// connection to the own node drops. The registration ends when the window closes.
    /// </summary>
    internal void FollowProtocolService(Window window, Action<MeshtasticProtocolService> rebind, Action? linkLost = null)
    {
        var entry = (window, rebind, linkLost);
        _protocolFollowers.Add(entry);
        window.Closed += (_, _) => _protocolFollowers.Remove(entry);
    }

    /// <summary>Called for every new protocol service (from WireSharedProtocolEvents, so from all three
    /// places that create one). May come from a worker thread.</summary>
    private void NotifyProtocolServiceReplaced()
    {
        var service = _protocolService;
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var (window, rebind, _) in _protocolFollowers.ToList())
            {
                try { rebind(service); }
                catch (Exception ex) { Logger.Error($"[Link] {window.GetType().Name} could not take the new protocol service: {ex.Message}"); }
            }
        });
    }

    /// <summary>Called on the UI thread when the connection to the own node was lost.</summary>
    private void NotifyProtocolLinkLost()
    {
        foreach (var (window, _, linkLost) in _protocolFollowers.ToList())
        {
            try { linkLost?.Invoke(); }
            catch (Exception ex) { Logger.Error($"[Link] {window.GetType().Name} could not be told about the lost link: {ex.Message}"); }
        }
    }
}
