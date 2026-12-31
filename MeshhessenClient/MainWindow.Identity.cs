using System.IO;
using System.Windows;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// A node moved to a new node number (firmware 2.8: number = crc32(public key) — see
/// <see cref="NodeIdentityRules"/>). The protocol service re-files telemetry.db and the key store; this part
/// moves what the window owns: message databases, the polling plan, dashboards, per-node settings (colour,
/// note, pin, favourite, station name) and the conversations that are open right now.
/// </summary>
public partial class MainWindow
{
    private void OnNodeRenumbered(object? sender, NodeRenumbered e)
    {
        // Still on the protocol thread, on purpose: a move recognised during the connect handshake must be in
        // the message databases before "Ready" loads the history from them.
        int messageRows = 0;
        try { messageRows = _messageDbManager?.RemapNode(e.OldId, e.NewId) ?? 0; }
        catch (Exception ex) { Logger.Error($"[Identity] message DB re-filing failed: {ex.Message}"); }
        try { _pollingService?.RemapNode(e.OldId, e.NewId); }
        catch (Exception ex) { Logger.Error($"[Identity] polling plan re-filing failed: {ex.Message}"); }
        RemapDashboardsFile(e.OldId, e.NewId);
        Logger.Info($"[Identity] !{e.OldId:x8} → !{e.NewId:x8}: {messageRows} message rows re-filed");

        Dispatcher.BeginInvoke(() =>
        {
            try { ApplyNodeRenumberToUi(e); }
            catch (Exception ex) { Logger.Error($"[Identity] UI update failed: {ex.Message}"); }
        });
    }

    private static void RemapDashboardsFile(uint oldId, uint newId)
    {
        try
        {
            var path = TelemetryDashboardWindow.StoreFile;
            if (!File.Exists(path)) return;
            var updated = DashboardStore.RemapNodeInJson(File.ReadAllText(path), oldId, newId);
            if (updated != null) File.WriteAllText(path, updated, new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex) { Logger.Error($"[Identity] dashboards re-filing failed: {ex.Message}"); }
    }

    private void ApplyNodeRenumberToUi(NodeRenumbered e)
    {
        uint oldId = e.OldId, newId = e.NewId;

        // 1. Per-node settings
        bool settingsChanged = false;
        settingsChanged |= NodeIdentityRules.MoveNodeSetting(_currentSettings.NodeColors, oldId, newId);
        settingsChanged |= NodeIdentityRules.MoveNodeSetting(_currentSettings.NodeNotes, oldId, newId);
        settingsChanged |= NodeIdentityRules.MoveNodeSetting(_currentSettings.PinnedNodes, oldId, newId);
        settingsChanged |= NodeIdentityRules.MoveNodeSetting(_currentSettings.FavoriteNodes, oldId, newId);
        settingsChanged |= NodeIdentityRules.MoveNodeSetting(_currentSettings.NodeStationNames, oldId, newId);
        // a muted DM partner stays muted under its new number (MainWindow.Mute.cs)
        if (_mutes.MoveDm(oldId, newId))
        {
            _currentSettings = _currentSettings with { MutedDmPartners = _mutes.DmPartners };
            settingsChanged = true;
        }
        if (settingsChanged)
        {
            try { SettingsService.Save(_currentSettings); }
            catch (Exception ex) { Logger.Error($"[Identity] settings save failed: {ex.Message}"); }
        }

        // 2. Messages already on screen
        if (e.IsOwnNode && _myNodeId == oldId) _myNodeId = newId;
        foreach (var m in _allMessages)
        {
            if (m.FromId == oldId) m.FromId = newId;
            if (m.ToId == oldId) m.ToId = newId;
            if (e.IsOwnNode && m.FromId == newId && !m.IsOwnMessage) m.IsOwnMessage = true;
        }

        // 3. Inline DM sidebar: the conversation follows its partner
        bool wasOpen = _currentDmPartner == oldId;
        DmSidebarItem? target = null;
        if (!e.IsOwnNode && _dmByPartner.Remove(oldId, out var stale))
        {
            _dmSidebarItems.Remove(stale);
            target = GetOrCreateDmItem(newId, NodeInfo.IsPlaceholderName(e.Name, newId) ? stale.Name : e.Name, stale.ColorHex);
            target.Unread += stale.Unread;
            if (stale.LastActivity > target.LastActivity) target.LastActivity = stale.LastActivity;
            SortDmSidebar();
        }
        if (wasOpen)
        {
            _currentDmPartner = newId;
            if (target != null && !ReferenceEquals(DmList.SelectedItem, target)) DmList.SelectedItem = target;
        }

        // 4. Separate DM window
        _dmWindow?.RemapPartner(oldId, newId, e.Name, e.IsOwnNode);

        // 5. Node list and map: the row follows by itself when the service re-keyed the same object; a second
        //    object for the old number (both rows came from the device) goes away.
        if (_allNodes.Any(n => n.NodeId == oldId)) RemoveNodeFromUi(oldId);
        else RemoveNodePinFromMap(oldId);
        _linkEvidence = null;   // telemetry.db was re-keyed: reload our link memory
        if (_allNodes.FirstOrDefault(n => n.NodeId == newId) is { } node)
        {
            if (_currentSettings.NodeColors.TryGetValue(newId, out var color)) node.ColorHex = color;
            if (_currentSettings.NodeNotes.TryGetValue(newId, out var note)) node.Note = note;
            node.IsPinned = _currentSettings.PinnedNodes.ContainsKey(newId);
            node.IsFavorite = _currentSettings.FavoriteNodes.ContainsKey(newId) || node.IsFavorite;
            ApplyLinkEvidence(node);
            UpdateMessagesForNode(node);
        }
        ApplyNodeSortAndFilter();
        if (!wasOpen) RebuildVisibleMessages();

        // 6. Tell the user — once, calm
        var title = Loc(e.IsOwnNode ? "StrNodeRenumberedOwnTitle" : "StrNodeRenumberedTitle");
        var text = string.Format(Loc(e.IsOwnNode ? "StrNodeRenumberedOwnText" : "StrNodeRenumberedText"),
            e.Name, $"!{oldId:x8}", $"!{newId:x8}");
        ShowDeviceNotice(DeviceNoticeSeverity.Info, title, text, string.Empty);
        UpdateStatusBar($"{title}: {e.Name} !{oldId:x8} → !{newId:x8}");
    }
}
