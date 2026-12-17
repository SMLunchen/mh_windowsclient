using System.Windows;
using System.Windows.Controls;
using MeshhessenClient.Models;

namespace MeshhessenClient;

/// <summary>
/// Issue #114: "📥 Anfordern über Kanal". The plain "Informationen anfordern" menu picks the channel itself
/// (the one the node was last heard on, else the primary). This second menu sends the same requests on a
/// channel the user chooses: channel first, then the kind of information.
///
/// Why the channel matters: user-info and position requests are never encrypted for the recipient by the
/// firmware, they travel with the channel key, and a position answer uses the precision configured for the
/// channel the request arrived on. A node only answers on a channel it has itself.
/// </summary>
public partial class MainWindow
{
    /// <summary>Lazy fill when the submenu opens. The XAML menus carry a placeholder child so the arrow shows;
    /// <c>Tag</c> names where the target node comes from ("node", "msg", "dm").</summary>
    private void RequestInfoChannelMenu_Opened(object sender, RoutedEventArgs e)
    {
        // SubmenuOpened bubbles: the channel entries below raise it too.
        if (sender is not MenuItem root || !ReferenceEquals(e.OriginalSource, root)) return;
        FillRequestInfoChannelMenu(root, root.Tag as string ?? "node");
    }

    /// <summary>Builds the complete "request over channel" item for a context menu created in code (map).</summary>
    private MenuItem BuildRequestInfoChannelMenu(string source)
    {
        var root = new MenuItem { Header = Loc("StrRequestInfoOnChannel") };
        FillRequestInfoChannelMenu(root, source);
        return root;
    }

    private void FillRequestInfoChannelMenu(MenuItem root, string source)
    {
        root.Items.Clear();
        var channels = _channels.OrderBy(c => c.Index).ToList();
        if (channels.Count == 0)
        {
            root.Items.Add(new MenuItem { Header = Loc("StrRequestInfoNoChannels"), IsEnabled = false });
            return;
        }

        // The explanation sits inside the submenu as a caption. A tooltip on the parent entry would open
        // exactly where this submenu opens and hide the channels.
        var hint = new MenuItem { Header = Loc("StrRequestInfoOnChannelHint"), IsEnabled = false, ToolTip = Loc("StrRequestInfoOnChannelTip") };
        ToolTipService.SetShowOnDisabled(hint, true);
        root.Items.Add(hint);
        root.Items.Add(new Separator());

        foreach (var channel in channels)
        {
            var channelItem = new MenuItem { Header = channel.IndexedName };
            foreach (var (key, tag) in InfoRequestMenuEntries)
            {
                string label = Loc(key);
                var leaf = new MenuItem { Header = label };
                if (tag == "NeighborInfo") leaf.ToolTip = Loc("StrReqNeighborInfoTip");
                leaf.Click += (s, _) =>
                {
                    if (ResolveRequestTarget(source, s) is { } target)
                        SendInfoRequest(target.Id, target.Name, tag, label, channel);
                };
                channelItem.Items.Add(leaf);
            }
            root.Items.Add(channelItem);
        }
    }

    /// <summary>The node a request menu was opened for, resolved at click time like the plain request handlers do.</summary>
    private (uint Id, string Name)? ResolveRequestTarget(string source, object? sender)
    {
        switch (source)
        {
            case "map":
                return _mapContextMenuNode is { } mapNode ? (mapNode.NodeId, mapNode.Name) : null;

            case "dm":
                return sender != null && DmItemFromSender(sender) is { } dm ? (dm.PartnerId, dm.Name) : null;

            case "msg":
                if (GetNodeFromSelectedMessage() is { } msgNode) return (msgNode.NodeId, msgNode.Name);
                // Still unknown node: the sender id of the message is enough to ask.
                return MessageListView.SelectedItem is MessageItem msg && msg.FromId != 0 && msg.FromId != _myNodeId
                    ? (msg.FromId, msg.From)
                    : null;

            default:
                return SelectedNodeForMenu is NodeInfo node ? (node.NodeId, node.Name) : null;
        }
    }
}
