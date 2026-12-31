using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Muting a channel or a DM partner: no toast, no sound and no DM popup for that conversation. The unread
/// counter keeps counting, the entry carries a small mark, and an alert (bell) still comes through. The
/// global switches (toasts, alert sound, DM popup) keep working as before.
/// </summary>
public partial class MainWindow
{
    private MuteList _mutes = new();
    private DispatcherTimer? _muteTimer;

    /// <summary>Called from LoadSettings: takes the stored mutes and starts the timer that lets them run out.</summary>
    private void LoadMutes(AppSettings settings)
    {
        _mutes = new MuteList(settings.MutedChannels, settings.MutedDmPartners);
        _mutes.PruneExpired();
        if (_muteTimer == null)
        {
            _muteTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _muteTimer.Tick += (_, _) =>
            {
                if (_mutes.PruneExpired()) StoreMutes();
            };
            _muteTimer.Start();
        }
    }

    private void StoreMutes()
    {
        _currentSettings = _currentSettings with
        {
            MutedChannels = _mutes.Channels,
            MutedDmPartners = _mutes.DmPartners,
        };
        SettingsService.Save(_currentSettings);
        UpdateMuteMarks();
        _dmWindow?.RefreshMuteMarks();
    }

    /// <summary>The conversation of an incoming message is muted.</summary>
    private bool IsMessageMuted(MessageItem message, bool isDirectMessage)
    {
        if (isDirectMessage) return _mutes.IsDmMuted(message.FromId);
        return uint.TryParse(message.Channel, out uint index) && _mutes.IsChannelMuted(ResolveChannelName(index));
    }

    private void ApplyMute(ChannelInfo channel, string? choice)
    {
        if (string.IsNullOrEmpty(channel.Name)) return;
        if (choice == "off") _mutes.UnmuteChannel(channel.Name);
        else _mutes.MuteChannel(channel.Name, MuteList.DurationOf(choice));
        StoreMutes();
        UpdateStatusBar(string.Format(Loc(choice == "off" ? "StrMwUnmutedStatus" : "StrMwMutedStatus"), channel.Name));
    }

    private void ApplyMute(uint partnerId, string name, string? choice)
    {
        if (choice == "off") _mutes.UnmuteDm(partnerId);
        else _mutes.MuteDm(partnerId, MuteList.DurationOf(choice));
        StoreMutes();
        UpdateStatusBar(string.Format(Loc(choice == "off" ? "StrMwUnmutedStatus" : "StrMwMutedStatus"), name));
    }

    /// <summary>The row a context-menu entry belongs to: the menu's placement target carries it.</summary>
    private static object? ItemOfMenuEntry(object sender)
    {
        DependencyObject? node = sender as DependencyObject;
        while (node != null)
        {
            if (node is ContextMenu { PlacementTarget: FrameworkElement target })
                return target.DataContext;
            node = LogicalTreeHelper.GetParent(node);
        }
        return null;
    }

    /// <summary>Channels tab (the selected row) and the channel entries of the sidebar.</summary>
    private void ChannelMute_Click(object sender, RoutedEventArgs e)
    {
        string? choice = (sender as FrameworkElement)?.Tag as string;
        var channel = ItemOfMenuEntry(sender) as ChannelInfo ?? ChannelsListView.SelectedItem as ChannelInfo;
        if (channel != null) ApplyMute(channel, choice);
    }

    private void DmMute_Click(object sender, RoutedEventArgs e)
    {
        string? choice = (sender as FrameworkElement)?.Tag as string;
        if (ItemOfMenuEntry(sender) is DmSidebarItem dm) ApplyMute(dm.PartnerId, dm.Name, choice);
    }

    /// <summary>"Unmute" is only offered for a muted conversation, the mute entries only for one that is not.</summary>
    private void MuteContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        object? item = (menu.PlacementTarget as FrameworkElement)?.DataContext;
        if (item is not (ChannelInfo or DmSidebarItem) && ReferenceEquals(menu.PlacementTarget, ChannelsListView))
            item = ChannelsListView.SelectedItem;
        bool muted = item switch
        {
            ChannelInfo c => _mutes.IsChannelMuted(c.Name),
            DmSidebarItem d => _mutes.IsDmMuted(d.PartnerId),
            _ => false,
        };
        foreach (var entry in menu.Items.OfType<MenuItem>())
        {
            if (entry.Tag as string == "off") entry.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
            else if (entry.Tag as string == "mute") entry.Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    // ── the small mark in the sidebar ────────────────────────────────────────

    private bool IsSidebarItemMuted(object? item) => item switch
    {
        ChannelInfo c => _mutes.IsChannelMuted(c.Name),
        DmSidebarItem d => _mutes.IsDmMuted(d.PartnerId),
        _ => false,
    };

    private void MutedMark_Loaded(object sender, RoutedEventArgs e) => UpdateMutedMark(sender as FrameworkElement);

    private void MutedMark_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        UpdateMutedMark(sender as FrameworkElement);

    private void UpdateMutedMark(FrameworkElement? mark)
    {
        if (mark != null)
            mark.Visibility = IsSidebarItemMuted(mark.DataContext) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Brings the marks of the rows on screen in step with the mute list.</summary>
    private void UpdateMuteMarks()
    {
        foreach (var list in new ItemsControl?[] { ConversationList, DmList })
        {
            if (list == null) continue;
            foreach (var mark in Descendants(list).OfType<TextBlock>().Where(t => t.Name == "MutedMark"))
                UpdateMutedMark(mark);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }

    /// <summary>The DM window asks here whether a partner is muted, and hands its tab menu's choice back.</summary>
    private void WireDmWindowMute(DirectMessagesWindow window)
    {
        window.IsPartnerMuted = id => _mutes.IsDmMuted(id);
        window.MuteRequested += (id, name, choice) => ApplyMute(id, name, choice);
    }
}
