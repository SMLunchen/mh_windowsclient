using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using ThemeKeys = MeshhessenClient.Services.Theme;

namespace MeshhessenClient;

/// <summary>One hit of the message search, as the result list shows it.</summary>
public sealed class MessageSearchHit
{
    public required MessageDbEntry Entry { get; init; }
    /// <summary>"Mesh Hessen · 12.03.2026 18:04": the conversation and the time of the message.</summary>
    public required string Header { get; init; }
    /// <summary>"Sender: text", on one line.</summary>
    public required string Line { get; init; }

    public bool IsDm => Entry.PartnerId != 0;

    /// <summary>The text of a hit on one line and of bounded length.</summary>
    public static string OneLine(string? text, int max = 160)
    {
        string flat = (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }
}

/// <summary>
/// Search over the stored messages of all channels and direct conversations (Messages tab, Ctrl+F). The
/// query runs in the message databases, off the UI thread; a click on a hit opens its conversation at
/// that message.
/// </summary>
public partial class MainWindow
{
    private const int SearchMinLength = 2;
    private const int SearchLimit = 200;
    private DispatcherTimer? _searchDelay;
    private int _searchGeneration;

    /// <summary>Called once from the constructor.</summary>
    private void InitMessageSearch()
    {
        _searchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _searchDelay.Tick += (_, _) => { _searchDelay!.Stop(); RunMessageSearch(); };
        PreviewKeyDown += (_, e) =>
        {
            // Ctrl+F on the Messages tab puts the cursor into the search box
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && MainTabs.SelectedIndex == 0)
            {
                MessageSearchBox.Focus();
                MessageSearchBox.SelectAll();
                e.Handled = true;
            }
        };
    }

    private void MessageSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_searchDelay == null) return;
        _searchDelay.Stop();
        if (MessageSearchBox.Text.Trim().Length < SearchMinLength)
        {
            _searchGeneration++;                     // drops a search that is still running
            MessageSearchPopup.IsOpen = false;
            return;
        }
        _searchDelay.Start();
    }

    private void MessageSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _searchDelay?.Stop();
            RunMessageSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            MessageSearchPopup.IsOpen = false;
            MessageSearchBox.Clear();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && MessageSearchPopup.IsOpen && MessageSearchResults.Items.Count > 0)
        {
            MessageSearchResults.SelectedIndex = Math.Max(0, MessageSearchResults.SelectedIndex);
            (MessageSearchResults.ItemContainerGenerator.ContainerFromIndex(MessageSearchResults.SelectedIndex) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private void SetSearchStatus(string text, string colourKey)
    {
        MessageSearchStatus.Text = text;
        MessageSearchStatus.SetResourceReference(TextBlock.ForegroundProperty, colourKey);
    }

    private async void RunMessageSearch()
    {
        string needle = MessageSearchBox.Text.Trim();
        if (needle.Length < SearchMinLength) return;
        int generation = ++_searchGeneration;

        var manager = _messageDbManager;
        MessageSearchResults.ItemsSource = null;
        MessageSearchPopup.IsOpen = true;
        if (manager == null)
        {
            SetSearchStatus(Loc("StrMwSearchNoDb"), ThemeKeys.Warn);
            return;
        }
        SetSearchStatus(Loc("StrMwSearchRunning"), ThemeKeys.TextMuted);

        List<MessageDbEntry> entries;
        try { entries = await Task.Run(() => manager.Search(needle, SearchLimit)); }
        catch (Exception ex)
        {
            Logger.Error($"[Search] {ex.Message}");
            entries = new();
        }
        if (generation != _searchGeneration) return;         // the text changed in the meantime

        var hits = entries.Select(ToSearchHit).ToList();
        MessageSearchResults.ItemsSource = hits;
        SetSearchStatus(hits.Count == 0 ? Loc("StrMwSearchNone")
            : hits.Count >= SearchLimit ? string.Format(Loc("StrMwSearchMany"), SearchLimit)
            : string.Format(Loc("StrMwSearchCount"), hits.Count), ThemeKeys.TextMuted);
    }

    private MessageSearchHit ToSearchHit(MessageDbEntry entry)
    {
        string conversation;
        if (entry.PartnerId != 0)
        {
            var partner = _allNodes.FirstOrDefault(n => n.NodeId == entry.PartnerId);
            string name = partner != null && !Models.NodeInfo.IsPlaceholderName(partner.Name, entry.PartnerId)
                ? partner.Name
                : _dmByPartner.TryGetValue(entry.PartnerId, out var dm) ? dm.Name
                : Models.NodeInfo.DefaultName(entry.PartnerId);
            conversation = string.Format(Loc("StrMwSearchDm"), name);
        }
        else
        {
            var channel = _channels.FirstOrDefault(c => c.Index == entry.ChannelIndex);
            conversation = !string.IsNullOrEmpty(channel?.Name) ? channel!.Name
                : !string.IsNullOrEmpty(entry.ChannelName) ? entry.ChannelName
                : entry.ChannelIndex.ToString();
        }
        var time = DateTimeOffset.FromUnixTimeSeconds(entry.Timestamp).LocalDateTime;
        return new MessageSearchHit
        {
            Entry = entry,
            Header = $"{conversation} · {time:g}",
            Line = $"{entry.FromName}: {MessageSearchHit.OneLine(entry.Message)}",
        };
    }

    private void MessageSearchResults_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(MessageSearchResults, source) is ListBoxItem { DataContext: MessageSearchHit hit })
            OpenSearchHit(hit);
    }

    private void MessageSearchResults_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && MessageSearchResults.SelectedItem is MessageSearchHit hit)
        {
            OpenSearchHit(hit);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            MessageSearchPopup.IsOpen = false;
            MessageSearchBox.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Opens the conversation of a hit and brings the message on screen.</summary>
    private void OpenSearchHit(MessageSearchHit hit)
    {
        MessageSearchPopup.IsOpen = false;
        var entry = hit.Entry;
        try
        {
            if (hit.IsDm && !DmInline)
            {
                // Separate DM window: it keeps its own history
                var partner = _allNodes.FirstOrDefault(n => n.NodeId == entry.PartnerId);
                var window = EnsureDmWindow();
                if (!window.IsVisible) window.Show();
                window.Activate();
                window.OpenChatWithNode(entry.PartnerId, partner?.Name ?? Models.NodeInfo.DefaultName(entry.PartnerId), partner?.ColorHex ?? "");
                window.ShowMessage(entry.PartnerId, entry.PacketId, entry.Timestamp);
                return;
            }

            MainTabs.SelectedIndex = 0;
            if (hit.IsDm)
            {
                var partner = _allNodes.FirstOrDefault(n => n.NodeId == entry.PartnerId);
                OpenInlineDm(entry.PartnerId, partner?.Name ?? Models.NodeInfo.DefaultName(entry.PartnerId), partner?.ColorHex ?? "");
                if (_currentDmPartner != entry.PartnerId) return;      // our own node, or nothing to open
            }
            else
            {
                var channel = _channels.FirstOrDefault(c => c.Index == entry.ChannelIndex);
                if (channel == null)
                {
                    UpdateStatusBar(Loc("StrMwSearchChannelGone"));
                    return;
                }
                if (!ReferenceEquals(ConversationList.SelectedItem, channel)) ConversationList.SelectedItem = channel;
                else ConversationList_SelectionChanged(ConversationList, null!);
            }

            LoadHistoryDownTo(entry);

            // After the selection's own "scroll to the newest message" (queued at Background priority)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var item = FindLoadedMessage(entry);
                if (item == null) return;
                MessageListView.SelectedItem = item;
                MessageListView.ScrollIntoView(item);
            }), DispatcherPriority.ApplicationIdle);
        }
        catch (Exception ex)
        {
            Logger.Error($"[Search] opening the hit failed: {ex.Message}");
        }
    }

    /// <summary>The message of a stored row in the list on screen: by packet id and sender, else by time and text.</summary>
    private MessageItem? FindLoadedMessage(MessageDbEntry entry)
    {
        if (entry.PacketId != 0)
        {
            var byId = _messages.FirstOrDefault(m => m.Id == entry.PacketId && m.FromId == entry.FromId);
            if (byId != null) return byId;
        }
        var time = DateTimeOffset.FromUnixTimeSeconds(entry.Timestamp).LocalDateTime;
        return _messages.FirstOrDefault(m => m.FromId == entry.FromId && m.Message == entry.Message
                                             && Math.Abs((m.SortTime - time).TotalSeconds) < 2);
    }

    /// <summary>Reads the stretch of the open conversation between a hit and what is already loaded, so
    /// the hit is on screen with everything after it (no gap in the history). One query, not page by page.</summary>
    private void LoadHistoryDownTo(MessageDbEntry entry)
    {
        if (_messageDbManager == null || FindLoadedMessage(entry) != null) return;
        string context = HistoryCursors.For(entry);
        long before = _historyCursors.Before(context);
        if (before <= entry.Timestamp) return;               // the range is loaded already
        var rows = entry.PartnerId != 0
            ? _messageDbManager.LoadDmConversationRange(entry.PartnerId, entry.Timestamp, before)
            : _messageDbManager.LoadChannelMessagesRange(entry.ChannelIndex, entry.Timestamp, before);
        PrependHistoryEntries(rows, keepScrollPosition: false);
    }
}
