using System.Windows;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// What the protocol service learned to receive in the round of 2026-12-31 and the main window has to
/// say: the answer to a paxcounter request, a Mesh Beacon that offers a mesh, a firmware that asks for a
/// newer client, and a Store &amp; Forward server announcing how much history it sends. All of them are
/// wired in <see cref="WireSharedProtocolEvents"/>, so they live on every protocol-service instance.
/// </summary>
public partial class MainWindow
{
    private void WireModuleEvents()
    {
        _protocolService.PaxcountReceived             += OnPaxcountReceived;
        _protocolService.MeshBeaconOfferReceived      += OnMeshBeaconOffer;
        _protocolService.FirmwareBuildInfoReceived    += OnFirmwareBuildInfo;
        _protocolService.StoreForwardHistoryAnnounced += OnStoreForwardHistoryAnnounced;
    }

    private string NodeLabel(uint nodeId) =>
        nodeId == 0xFFFFFFFF ? Loc("StrIwEveryone")
        : _allNodes.FirstOrDefault(n => n.NodeId == nodeId)?.Name ?? $"!{nodeId:x8}";

    /// <summary>Readable name of a request kind the protocol service reports as refused. Kinds without a
    /// text of their own (the telemetry variants, traceroute) are shown as they are.</summary>
    public static string RequestKindLabel(string kind, Func<string, string?> find) =>
        find("StrIwReqKind" + kind) ?? kind;

    /// <summary>The answer to "Request info, Paxcounter". The node's own periodic counts go to the sensor
    /// tab of its telemetry window without a line here.</summary>
    private void OnPaxcountReceived(object? sender, PaxcountReading reading)
    {
        if (!reading.IsReply) return;
        Dispatcher.BeginInvoke(() =>
            UpdateStatusBar(string.Format(Loc("StrIwPaxReply"), NodeLabel(reading.NodeId), reading.Wifi, reading.Ble)));
    }

    /// <summary>A node invites to a mesh (Mesh Beacon). Shown once per offer, and not for the mesh this
    /// node is on already. Joining is done by hand in the channel settings: the notice names what is offered.</summary>
    private void OnMeshBeaconOffer(object? sender, MeshBeaconOffer offer)
    {
        if (!offer.IsNew || offer.AlreadyJoined) return;
        Dispatcher.BeginInvoke(() =>
        {
            string from = string.IsNullOrWhiteSpace(offer.FromName) ? NodeLabel(offer.FromId) : offer.FromName;
            string channel = string.IsNullOrWhiteSpace(offer.Channel?.Name) ? Loc("StrIwBeaconNoChannel") : offer.Channel!.Name;
            string preset = offer.OfferedPreset?.ToString() ?? "–";
            string title = string.Format(Loc("StrIwBeaconTitle"), from);
            string text = string.Format(Loc("StrIwBeaconText"), channel, offer.OfferedRegion, preset);
            ShowDeviceNotice(DeviceNoticeSeverity.Info, title, text, offer.Message ?? string.Empty);
            UpdateStatusBar($"{title}: {text}");
        });
    }

    /// <summary>The node says which app version it expects and which edition of the firmware it runs.</summary>
    private void OnFirmwareBuildInfo(object? sender, FirmwareBuildInfo info)
    {
        if (!info.RequiresNewerApp && !info.IsSpecialEdition) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (info.RequiresNewerApp)
                ShowDeviceNotice(DeviceNoticeSeverity.Warning, Loc("StrIwNewerAppTitle"),
                    string.Format(Loc("StrIwNewerAppText"), info.MinAppVersionText), string.Empty);
            else
                UpdateStatusBar(string.Format(Loc("StrIwEdition"), info.Edition));
        });
    }

    private void OnStoreForwardHistoryAnnounced(object? sender, (uint ServerId, uint Messages, uint WindowMinutes) e) =>
        Dispatcher.BeginInvoke(() =>
            UpdateStatusBar(string.Format(Loc("StrIwSfHistory"), NodeLabel(e.ServerId), e.Messages)));
}
