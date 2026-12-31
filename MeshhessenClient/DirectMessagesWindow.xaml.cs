using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MeshhessenClient.Helpers;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

public partial class DirectMessagesWindow : Window
{
    private MeshtasticProtocolService _protocolService;
    private readonly ObservableCollection<DirectMessageConversation> _conversations = new();
    private readonly Dictionary<uint, TabItem> _tabByNodeId = new();
    private readonly Dictionary<uint, MessageItem> _dmMessageById = new();
    private uint _myNodeId;
    private Services.MessageDbManager? _messageDbManager;

    /// <summary>When true, incoming DMs bring this window to the front (legacy behaviour).</summary>
    public bool AutoPopup { get; set; } = true;

    /// <summary>Asks the main window whether a partner is muted (no popup and no sound for their
    /// messages; the unread counter still counts, an alert still comes through).</summary>
    public Func<uint, bool>? IsPartnerMuted { get; set; }

    /// <summary>The mute entry chosen in a tab's menu: partner, name, "8h" / "week" / "forever" / "off".</summary>
    public event Action<uint, string, string>? MuteRequested;

    /// <summary>The mute list changed: bring the marks in the tab headers in step.</summary>
    public void RefreshMuteMarks()
    {
        foreach (var conversation in _conversations)
            if (_tabByNodeId.TryGetValue(conversation.NodeId, out var tab))
                UpdateTabHeader(tab, conversation);
    }

    /// <summary>Brings one message of a conversation on screen (a hit of the message search). A message
    /// that lies further back than the history this window has loaded is not found; the conversation is
    /// open then, at its newest message.</summary>
    public void ShowMessage(uint partnerId, uint packetId, long unixSeconds)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var conversation = _conversations.FirstOrDefault(c => c.NodeId == partnerId);
            if (conversation == null || !_tabByNodeId.TryGetValue(partnerId, out var tab) || tab.Tag is not ListView list) return;
            var time = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime;
            var message = (packetId != 0 ? conversation.Messages.FirstOrDefault(m => m.Id == packetId) : null)
                          ?? conversation.Messages.FirstOrDefault(m => Math.Abs((m.SortTime - time).TotalSeconds) < 2);
            if (message == null) return;
            list.SelectedItem = message;
            list.ScrollIntoView(message);
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private string TabTitle(DirectMessageConversation conversation) =>
        IsPartnerMuted?.Invoke(conversation.NodeId) == true ? "🔕 " + conversation.NodeName : conversation.NodeName;

    /// <summary>Mute and unmute in the menu of a conversation tab.</summary>
    private ContextMenu BuildTabMuteMenu(DirectMessageConversation conversation)
    {
        var menu = new ContextMenu();
        var mute = new MenuItem { Header = Loc("StrMwMuteMenu") };
        foreach (var (key, choice) in new[] { ("StrMwMute8h", "8h"), ("StrMwMuteWeek", "week"), ("StrMwMuteForever", "forever") })
        {
            var entry = new MenuItem { Header = Loc(key) };
            entry.Click += (_, _) => MuteRequested?.Invoke(conversation.NodeId, conversation.NodeName, choice);
            mute.Items.Add(entry);
        }
        var unmute = new MenuItem { Header = Loc("StrMwUnmute") };
        unmute.Click += (_, _) => MuteRequested?.Invoke(conversation.NodeId, conversation.NodeName, "off");
        menu.Items.Add(mute);
        menu.Items.Add(unmute);
        menu.Opened += (_, _) =>
        {
            bool muted = IsPartnerMuted?.Invoke(conversation.NodeId) == true;
            mute.Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
            unmute.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
        };
        return menu;
    }

    /// <summary>Total unread incoming DMs across all conversations.</summary>
    public int TotalUnreadCount => _conversations.Sum(c => c.UnreadCount);

    /// <summary>"Clear all DM messages" in the settings: the stored history is gone, so the open
    /// conversations must not keep showing it.</summary>
    public void ClearAllConversationMessages()
    {
        foreach (var conversation in _conversations)
            conversation.Messages.Clear();
    }

    /// <summary>Raised whenever <see cref="TotalUnreadCount"/> changes.</summary>
    public event Action<int>? UnreadCountChanged;

    private static string Loc(string key) =>
        Application.Current?.Resources[key] as string ?? key;

    public DirectMessagesWindow(MeshtasticProtocolService protocolService, uint myNodeId)
    {
        InitializeComponent();
        _protocolService = protocolService;
        _myNodeId = myNodeId;
        DmTabControl.SelectionChanged += DmTabControl_SelectionChanged;
        DmTabControl.SelectionChanged += DmTabControl_MarkReadOnSelect;
        // Hide() keeps the selected tab — SelectionChanged won't fire on Show/Activate,
        // so mark the visible tab as read when the window becomes visible again.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
                MarkSelectedConversationRead();
        };
        Activated += (_, _) => MarkSelectedConversationRead();
    }

    // On switching to a DM tab, scroll its message list to the newest message.
    private void DmTabControl_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // Ignore selection changes bubbling up from inner selectors (the message list).
        if (!ReferenceEquals(e.OriginalSource, DmTabControl)) return;
        if (DmTabControl.SelectedItem is TabItem { Tag: ListView lv } && lv.Items.Count > 0)
            lv.Dispatcher.BeginInvoke(new System.Action(() => lv.ScrollIntoView(lv.Items[lv.Items.Count - 1])),
                System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void DmTabControl_MarkReadOnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, DmTabControl)) return;
        if (DmTabControl.SelectedItem is TabItem tab)
        {
            var conv = _conversations.FirstOrDefault(c =>
                _tabByNodeId.TryGetValue(c.NodeId, out var t) && ReferenceEquals(t, tab));
            if (conv != null)
                MarkConversationRead(conv, tab);
        }
    }

    private void MarkConversationRead(DirectMessageConversation conversation, TabItem tab)
    {
        if (conversation.UnreadCount == 0 && !conversation.HasUnread) return;
        conversation.UnreadCount = 0;
        conversation.HasUnread = false;
        UpdateTabHeader(tab, conversation);
        UnreadCountChanged?.Invoke(TotalUnreadCount);
    }

    /// <summary>Clear unread for the currently selected tab (e.g. after Show/Activate).</summary>
    public void MarkSelectedConversationRead()
    {
        if (DmTabControl.SelectedItem is not TabItem tab) return;
        var conv = _conversations.FirstOrDefault(c =>
            _tabByNodeId.TryGetValue(c.NodeId, out var t) && ReferenceEquals(t, tab));
        if (conv != null)
            MarkConversationRead(conv, tab);
    }

    public void UpdateProtocolService(MeshtasticProtocolService protocolService)
    {
        _protocolService = protocolService;
    }

    // Called by MainWindow when a node's NodeInfo arrives: resolve "Unknown"
    // senders in existing DM messages (and the conversation title) to the real name.
    public void UpdateSenderInfo(uint nodeId, string name, string shortName, string colorHex)
    {
        if (nodeId == 0 || string.IsNullOrEmpty(name)) return;
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var conv in _conversations)
            {
                foreach (var m in conv.Messages)
                {
                    if (m.FromId != nodeId || m.IsOwnMessage) continue;
                    if (m.From != name) m.From = name;
                    if (!string.IsNullOrEmpty(shortName)) m.SenderShortName = shortName;
                    if (!string.IsNullOrEmpty(colorHex)) m.SenderColorHex = colorHex;
                }

                // Update the conversation title/tab if it was still a placeholder.
                if (conv.NodeId == nodeId &&
                    (conv.NodeName == "Unknown" || conv.NodeName.StartsWith("!") ||
                     conv.NodeName.StartsWith("→ !") || conv.NodeName.StartsWith("Meshtastic ")))
                {
                    conv.NodeName = name;
                    if (_tabByNodeId.TryGetValue(nodeId, out var tab))
                        UpdateTabHeader(tab, conv);
                }
            }
        });
    }

    public void SetMessageDbManager(Services.MessageDbManager? manager)
    {
        _messageDbManager = manager;
        if (manager != null)
            Task.Run(LoadAllDmHistoryFromDb);
    }

    // Manual "request key / decrypt" on an encrypted DM bubble: decrypt now if we
    // have the sender's key, otherwise (force-)request their NodeInfo.
    private void RequestKey_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MessageItem item)
        {
            Services.Logger.Info($"[PKI] Manual key request clicked: from=!{item.FromId:x8} pkt=!{item.Id:x8} " +
                $"hasCipher={item.PkiCipher is { Length: > 0 }} encrypted={item.IsEncrypted}");
            _protocolService.RetryOrRequestPendingDm(item, force: true);
            StatusText.Text = item.PkiCipher is { Length: > 0 }
                ? string.Format(Loc("StrRequestingKey"), item.From)
                : Loc("StrNoCipherToDecrypt");
        }
        else
        {
            Services.Logger.Info("[PKI] Manual key request: DataContext is not a MessageItem");
        }
    }

    public void AddOrUpdateMessage(MessageItem message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                // Dedup: late decrypt may re-deliver a packet we already have.
                if (message.Id != 0 && _dmMessageById.ContainsKey(message.Id))
                {
                    var existing = _dmMessageById[message.Id];
                    if (existing.IsEncrypted && !message.IsEncrypted)
                    {
                        existing.Message = message.Message;
                        existing.IsEncrypted = false;
                    }
                    return;
                }

                // Bestimme den Chat-Partner (nicht ich selbst)
                uint partnerId = message.FromId == _myNodeId ? message.ToId : message.FromId;

                // Finde oder erstelle Conversation
                var conversation = _conversations.FirstOrDefault(c => c.NodeId == partnerId);
                if (conversation == null)
                {
                    conversation = new DirectMessageConversation
                    {
                        NodeId = partnerId,
                        NodeName = message.FromId == _myNodeId ? $"→ {message.From}" : message.From,
                        ColorHex = message.SenderColorHex
                    };
                    _conversations.Add(conversation);
                    // Don't auto-activate: otherwise a new tab is selected immediately and
                    // never counts as unread (badge/pulse would stay at 0).
                    CreateTabForConversation(conversation, activate: false);
                }

                // Populate reply preview from original DM message
                if (message.ReplyId != 0 && _dmMessageById.TryGetValue(message.ReplyId, out var origDm))
                {
                    message.ReplyFromName = origDm.From;
                    message.ReplyPreview = origDm.Message?.Length > 60 ? origDm.Message[..60] + "…" : origDm.Message ?? string.Empty;
                }

                // Set own-message flag for bubble alignment
                message.IsOwnMessage = (message.FromId == _myNodeId);

                // Store in ID lookup
                if (message.Id != 0)
                    _dmMessageById[message.Id] = message;

                // Füge Nachricht zeitlich einsortiert hinzu (live + History mischen sich sonst)
                MessageItem.InsertByTime(conversation.Messages, message);

                // Persistiere in DM-Datenbank
                if (_messageDbManager != null)
                {
                    var pid = partnerId;
                    var msg = message;
                    System.Threading.Tasks.Task.Run(() => _messageDbManager.InsertDmMessage(pid, msg));
                }

                // Log die Nachricht
                Services.MessageLogger.LogDirectMessage(partnerId, conversation.NodeName, message.From, message.Message, message.IsViaMqtt);

                var tab = _tabByNodeId[partnerId];
                bool incoming = message.FromId != _myNodeId && !message.IsEncrypted;
                if (incoming)
                {
                    // A muted partner opens nothing and makes no sound; an alert comes through.
                    bool muted = !message.HasAlertBell && IsPartnerMuted?.Invoke(partnerId) == true;
                    if (AutoPopup && !muted)
                    {
                        // Open/focus the conversation — counts as seen, no badge.
                        DmTabControl.SelectedItem = tab;
                        MakeWindowProminent();
                    }
                    else
                    {
                        // Window Hide() keeps the last tab selected — only treat as "seen"
                        // when the window is actually visible AND that tab is active.
                        bool viewingThisChat = IsVisible && ReferenceEquals(DmTabControl.SelectedItem, tab);
                        if (!viewingThisChat)
                        {
                            conversation.UnreadCount++;
                            conversation.HasUnread = true;
                            UpdateTabHeader(tab, conversation);
                            UnreadCountChanged?.Invoke(TotalUnreadCount);
                            if (!IsVisible && !muted)
                                System.Media.SystemSounds.Asterisk.Play();
                        }
                    }

                    if (message.HasAlertBell)
                        ShowAlertBellAnimation();
                }

                UpdateStatusBar();
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"ERROR in DM window: {ex.Message}");
            }
        });
    }

    private static Models.MessageItem DbEntryToMessageItem(Models.MessageDbEntry e)
    {
        var dt = DateTimeOffset.FromUnixTimeSeconds(e.Timestamp).ToLocalTime().DateTime;
        var timeStr = Models.MessageItem.FormatTime(dt);
        return new Models.MessageItem
        {
            Id            = e.PacketId,
            Time          = timeStr,
            SortTime      = dt,
            From          = e.FromName,
            FromId        = e.FromId,
            ToId          = e.ToId,
            Message       = e.Message,
            ChannelIndex  = (uint)e.ChannelIndex,
            IsViaMqtt     = e.IsViaMqtt,
            IsEncrypted   = e.IsEncrypted,
            PkiCipher     = e.Cipher,
            ReplyId       = e.ReplyId,
            ReplyFromName = e.ReplyFromName,
            ReplyPreview  = e.ReplyPreview,
            SenderColorHex = e.SenderColorHex,
            SenderNote    = e.SenderNote,
            HopCount      = e.HopCount,
            RxSnr         = e.RxSnr,
            RxRssi        = e.RxRssi,
            IsPki         = e.IsPki,
            IsSigned      = e.IsSigned,
            IsAutomated   = e.IsAutomated
        };
    }

    private void LoadAllDmHistoryFromDb()
    {
        if (_messageDbManager == null) return;
        try
        {
            var since = DateTimeOffset.UtcNow.AddHours(-24).ToUnixTimeSeconds();
            var all = _messageDbManager.LoadDmMessagesSince(since);
            if (all.Count == 0) return;

            var byPartner = all
                .Where(e => e.PartnerId != 0)
                .GroupBy(e => e.PartnerId);

            Dispatcher.BeginInvoke(() =>
            {
                foreach (var group in byPartner)
                {
                    var partnerId = group.Key;
                    var entries   = group.OrderBy(e => e.Timestamp).ToList();

                    var firstReceived = entries.FirstOrDefault(e => e.FromId != _myNodeId);
                    // Prefer the CURRENT node name; the stored name may be a stale
                    // placeholder ("Unknown"/"!hex") captured before the node was known.
                    var storedName    = firstReceived?.FromName;
                    var partnerName   = _protocolService.GetKnownNodeName(partnerId)
                                        ?? (!string.IsNullOrEmpty(storedName) && storedName != "Unknown" && !storedName.StartsWith("!")
                                            ? storedName : Models.NodeInfo.DefaultName(partnerId));
                    var colorHex      = firstReceived?.SenderColorHex ?? string.Empty;

                    var conversation = _conversations.FirstOrDefault(c => c.NodeId == partnerId);
                    if (conversation == null)
                    {
                        conversation = new DirectMessageConversation
                        {
                            NodeId   = partnerId,
                            NodeName = partnerName,
                            ColorHex = colorHex
                        };
                        _conversations.Add(conversation);
                        CreateTabForConversation(conversation, activate: false);
                    }

                    foreach (var entry in entries)
                    {
                        if (entry.PacketId != 0 && _dmMessageById.ContainsKey(entry.PacketId)) continue;
                        var msg = DbEntryToMessageItem(entry);
                        msg.IsOwnMessage = (_myNodeId != 0 && entry.FromId == _myNodeId);
                        // Resolve a stale stored sender name to the current node name,
                        // else a Meshtastic-style placeholder.
                        if (!msg.IsOwnMessage)
                        {
                            if (_protocolService.GetKnownNodeName(msg.FromId) is { } liveName)
                                msg.From = liveName;
                            else if (string.IsNullOrEmpty(msg.From) || msg.From == "Unknown" || msg.From.StartsWith("!"))
                                msg.From = Models.NodeInfo.DefaultName(msg.FromId);
                        }
                        MessageItem.InsertByTime(conversation.Messages, msg);
                        if (entry.PacketId != 0) _dmMessageById[entry.PacketId] = msg;

                        // Restored, still-encrypted DM with kept ciphertext: try to
                        // decrypt now (or request the sender's key) so it can heal
                        // across restarts.
                        if (msg.IsEncrypted && msg.PkiCipher is { Length: > 0 } && !msg.IsOwnMessage)
                            _protocolService.RetryOrRequestPendingDm(msg);
                    }
                }
                UpdateStatusBar();
            });
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"[MsgDB] LoadAllDmHistory: {ex.Message}");
        }
    }

    /// <summary>Click on a reply quote: jump to the quoted DM (issue #89), in whichever conversation tab it lives.
    /// A quoted message that was never loaded (older than the history window) cannot be reached.</summary>
    private void ReplyQuote_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MessageItem reply || reply.ReplyId == 0) return;
        e.Handled = true;
        if (!_dmMessageById.TryGetValue(reply.ReplyId, out var original)) return;
        var conversation = _conversations.FirstOrDefault(c => c.Messages.Contains(original));
        if (conversation == null || !_tabByNodeId.TryGetValue(conversation.NodeId, out var tab)) return;
        DmTabControl.SelectedItem = tab;
        if (tab.Tag is ListView lv)
            Dispatcher.BeginInvoke(() => { lv.ScrollIntoView(original); lv.SelectedItem = original; },
                System.Windows.Threading.DispatcherPriority.Background);
    }

    private void CreateTabForConversation(DirectMessageConversation conversation, bool activate = true)
    {
        var tab = new TabItem();
        _tabByNodeId[conversation.NodeId] = tab;

        // Tab Header
        UpdateTabHeader(tab, conversation);

        // Tab Content: ListView + TextBox
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Messages ListView — chat bubble style
        var listView = new ListView
        {
            Margin = new Thickness(4, 4, 4, 4),
            ItemsSource = conversation.Messages,
            ItemTemplate = (DataTemplate)FindResource("DmBubbleTemplate"),
            ItemContainerStyle = (Style)FindResource("DmBubbleItemContainerStyle"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        tab.Tag = listView; // so tab-switch can scroll it to the newest message

        // Auto-scroll — but only when the *newest* message is added, so inserting an
        // older message mid-list (history / out-of-order) doesn't jump the view up.
        conversation.Messages.CollectionChanged += (s, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add &&
                conversation.Messages.Count > 0 &&
                e.NewItems != null && e.NewItems.Contains(conversation.Messages[^1]))
                listView.ScrollIntoView(conversation.Messages[^1]);
        };

        // Per-conversation reply state
        MessageItem? dmReplyTarget = null;

        // Right-click context menu for reactions and replies on DM messages
        var cmenu = new ContextMenu();

        var copyItem = new MenuItem { Header = Loc("StrCopyMessage") };
        copyItem.Click += (s, e) =>
        {
            if (listView.SelectedItem is MeshhessenClient.Models.MessageItem msg)
                System.Windows.Clipboard.SetText(msg.Message ?? string.Empty);
        };
        cmenu.Items.Add(copyItem);
        cmenu.Items.Add(new Separator());

        var reactItem = new MenuItem { Header = Loc("StrReact") };
        reactItem.Click += (s, e) =>
        {
            if (listView.SelectedItem is MeshhessenClient.Models.MessageItem msg)
                ShowDmEmojiPicker(msg, conversation.NodeId);
        };
        cmenu.Items.Add(reactItem);

        var replyItem = new MenuItem { Header = Loc("StrReplyMessage") };
        cmenu.Items.Add(replyItem);
        listView.ContextMenu = cmenu;

        // Update selection to right-clicked item before menu opens
        listView.ContextMenuOpening += (s, e) =>
        {
            if (e.OriginalSource is DependencyObject d)
            {
                var container = ItemsControl.ContainerFromElement(listView, d) as ListViewItem;
                if (container?.Content is MeshhessenClient.Models.MessageItem clickedMsg)
                    listView.SelectedItem = clickedMsg;
            }
        };

        Grid.SetRow(listView, 0);
        grid.Children.Add(listView);

        // Send Message Area
        var sendPanel = new StackPanel();

        // Reply indicator bar
        var replyIndicatorBorder = new Border
        {
            Visibility = Visibility.Collapsed,
            BorderThickness = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(10, 4, 10, 4)
        };
        replyIndicatorBorder.SetResourceReference(Border.BackgroundProperty, Theme.InfoSoft);
        replyIndicatorBorder.SetResourceReference(Border.BorderBrushProperty, Theme.Info);
        var replyIndicatorGrid = new Grid();
        replyIndicatorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        replyIndicatorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var replyIndicatorText = new TextBlock
        {
            FontStyle = FontStyles.Italic,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(replyIndicatorText, 0);
        var cancelReplyBtn = new Button
        {
            Content = Loc("StrCancelReply"),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(8, 0, 0, 0),
            Background = Brushes.Transparent,
            FontSize = 11
        };
        Grid.SetColumn(cancelReplyBtn, 1);
        replyIndicatorGrid.Children.Add(replyIndicatorText);
        replyIndicatorGrid.Children.Add(cancelReplyBtn);
        replyIndicatorBorder.Child = replyIndicatorGrid;
        sendPanel.Children.Add(replyIndicatorBorder);

        cancelReplyBtn.Click += (s, e) =>
        {
            dmReplyTarget = null;
            replyIndicatorBorder.Visibility = Visibility.Collapsed;
        };

        replyItem.Click += (s, e) =>
        {
            if (listView.SelectedItem is MeshhessenClient.Models.MessageItem msg)
            {
                dmReplyTarget = msg;
                var preview = msg.Message?.Length > 60 ? msg.Message[..60] + "…" : msg.Message ?? string.Empty;
                replyIndicatorText.Text = string.Format(Loc("StrReplyingTo"), msg.From, preview);
                replyIndicatorBorder.Visibility = Visibility.Visible;
            }
        };

        var sendGrid = new Grid { Margin = new Thickness(10) };
        sendGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sendGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sendGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sendGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sendGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // No character cap any more: one packet carries 233 bytes of encoded Data, and Hebrew/umlauts/emoji take
        // 2–4 bytes per character — the old 200-character limit let a 400-byte text through to a TooLarge NAK
        // (#98). The counter below the box shows the byte budget, sending is refused when it is exceeded.
        var byteCounter = new TextBlock
        {
            FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 2, 0, 0), ToolTip = Loc("StrMsgByteCounterTip")
        };
        byteCounter.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextMuted);
        Grid.SetRow(byteCounter, 1);
        Grid.SetColumn(byteCounter, 0);
        sendGrid.Children.Add(byteCounter);

        var textBox = new TextBox
        {
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(10),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 120,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = ""
        };
        textBox.TextChanged += (_, _) =>
            Helpers.MessageComposeHelper.UpdateByteCounter(byteCounter, textBox.Text, dmReplyTarget?.Id ?? 0, authTag: true);
        textBox.PreviewKeyDown += (s, e) =>
        {
            // Enter sends; Shift+Enter falls through to AcceptsReturn and inserts a line break (#72)
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                if (!DmTextFits(textBox.Text, dmReplyTarget?.Id ?? 0)) return;
                var reply = dmReplyTarget;
                dmReplyTarget = null;
                replyIndicatorBorder.Visibility = Visibility.Collapsed;
                SendDirectMessage(conversation.NodeId, textBox.Text, reply?.Id ?? 0, reply);
                textBox.Clear();
            }
        };

        Grid.SetColumn(textBox, 0);
        sendGrid.Children.Add(textBox);

        var alertBellButton = new Button
        {
            Content = "🚨 SOS",
            Width = 80,
            Margin = new Thickness(10, 0, 0, 0),
            FontWeight = FontWeights.Bold,
            ToolTip = Loc("StrSosTooltip")
        };
        alertBellButton.SetResourceReference(Control.BackgroundProperty, Theme.AlertFill);
        alertBellButton.SetResourceReference(Control.ForegroundProperty, Theme.OnFill);
        alertBellButton.Click += async (s, e) =>
        {
            var result = MessageBox.Show(
                string.Format(Loc("StrAlertConfirmTextDm"), "\n"),
                Loc("StrAlertConfirmTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;

            // Send Alert Bell - use EMOJI 🔔 (as used by other clients)
            string alertMessage;
            var additionalText = textBox.Text.Trim();

            if (!string.IsNullOrEmpty(additionalText))
            {
                // ASCII BEL (triggers the firmware bell) + bell emoji + user text
                alertMessage = Helpers.EmojiPalette.AlertPrefix + additionalText;
            }
            else
            {
                // ASCII BEL + bell emoji + standard text (compatible with other Meshtastic clients)
                alertMessage = Helpers.EmojiPalette.AlertPrefix + "Alert Bell Character!";
            }

            // Debug log with hex dump (always log for DM alerts as they're critical)
            var bytes = System.Text.Encoding.UTF8.GetBytes(alertMessage);
            var hexDump = string.Join(" ", bytes.Select(b => $"{b:X2}"));
            Services.Logger.Info($"[MSG DEBUG] Sending DM Alert Bell {bytes.Length} bytes to !{conversation.NodeId:X8}: {hexDump}");

            dmReplyTarget = null;
            replyIndicatorBorder.Visibility = Visibility.Collapsed;
            SendDirectMessage(conversation.NodeId, alertMessage);
            textBox.Clear();
        };

        Grid.SetColumn(alertBellButton, 1);
        sendGrid.Children.Add(alertBellButton);

        var sendButton = new Button
        {
            Content = Loc("StrSend"),
            Width = 100,
            Margin = new Thickness(10, 0, 0, 0)
        };
        sendButton.Click += (s, e) =>
        {
            if (!DmTextFits(textBox.Text, dmReplyTarget?.Id ?? 0)) return;
            var reply = dmReplyTarget;
            dmReplyTarget = null;
            replyIndicatorBorder.Visibility = Visibility.Collapsed;
            SendDirectMessage(conversation.NodeId, textBox.Text, reply?.Id ?? 0, reply);
            textBox.Clear();
        };

        Grid.SetColumn(sendButton, 2);
        sendGrid.Children.Add(sendButton);

        // Text formatting toolbar (wraps the selection in the input box)
        var formatBar = Helpers.TextFormattingHelper.CreateFormatBar(textBox, Loc, emojiPicker: true);
        formatBar.Margin = new Thickness(10, 4, 10, 0);
        sendPanel.Children.Add(formatBar);

        sendPanel.Children.Add(sendGrid);

        // "Clear conversation" button (only visible when DB is active)
        var clearConvGrid = new Grid { Margin = new Thickness(10, 0, 10, 6) };
        clearConvGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        clearConvGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var clearConvBtn = new Button
        {
            Content = Loc("StrMsgDbClearConversation"),
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 11,
            Background = Brushes.Transparent,
            ToolTip = Loc("StrMsgDbClearConversationHint")
        };
        var convNodeId = conversation.NodeId;
        clearConvBtn.Click += (s, e) =>
        {
            if (_messageDbManager == null) return;
            var confirm = MessageBox.Show(
                string.Format(Loc("StrMsgDbClearConversationConfirm"), conversation.NodeName),
                Loc("StrMsgDbClearConversation"),
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
            _messageDbManager.ClearDmConversation(convNodeId);
            conversation.Messages.Clear();
        };
        Grid.SetColumn(clearConvBtn, 1);
        clearConvGrid.Children.Add(clearConvBtn);
        sendPanel.Children.Add(clearConvGrid);

        Grid.SetRow(sendPanel, 1);
        grid.Children.Add(sendPanel);

        tab.Content = grid;

        // Event: Markiere als gelesen wenn Tab gewählt wird
        tab.GotFocus += (s, e) => MarkConversationRead(conversation, tab);

        DmTabControl.Items.Add(tab);
        if (activate)
            DmTabControl.SelectedItem = tab;
    }

    private void UpdateTabHeader(TabItem tab, DirectMessageConversation conversation)
    {
        // Reuse existing header to avoid replacing elements during click events
        if (tab.Header is StackPanel existingPanel)
        {
            var existingText = existingPanel.Children.OfType<TextBlock>().FirstOrDefault();
            if (existingText != null)
            {
                existingText.Text = TabTitle(conversation);
                existingText.FontWeight = conversation.HasUnread ? FontWeights.Bold : FontWeights.Normal;
                existingText.SetResourceReference(TextBlock.ForegroundProperty,
                    conversation.HasUnread ? Theme.Warn : "SystemControlForegroundBaseHighBrush");
                return;
            }
        }

        // First-time creation
        var headerPanel = new StackPanel { Orientation = Orientation.Horizontal };

        // Color indicator
        if (!string.IsNullOrEmpty(conversation.ColorHex))
        {
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(conversation.ColorHex);
                var colorBox = new Border
                {
                    Width = 12,
                    Height = 12,
                    Background = new SolidColorBrush(color),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0)
                };
                colorBox.SetResourceReference(Border.BorderBrushProperty, Theme.BorderStrong);
                headerPanel.Children.Add(colorBox);
            }
            catch { /* ignore invalid color */ }
        }

        var headerText = new TextBlock
        {
            Text = TabTitle(conversation),
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = conversation.HasUnread ? FontWeights.Bold : FontWeights.Normal
        };
        headerText.SetResourceReference(TextBlock.ForegroundProperty,
            conversation.HasUnread ? Theme.Warn : "SystemControlForegroundBaseHighBrush");
        headerPanel.Children.Add(headerText);

        var closeButton = new Button
        {
            Content = "\u2715",
            FontSize = 10,
            Padding = new Thickness(2),
            Margin = new Thickness(6, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = Loc("StrCloseTab"),
            Tag = conversation.NodeId
        };
        closeButton.Click += CloseTab_Click;
        headerPanel.Children.Add(closeButton);

        headerPanel.ContextMenu = BuildTabMuteMenu(conversation);
        tab.Header = headerPanel;
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is uint nodeId)
        {
            if (_tabByNodeId.TryGetValue(nodeId, out var tab))
            {
                DmTabControl.Items.Remove(tab);
                _tabByNodeId.Remove(nodeId);

                var conversation = _conversations.FirstOrDefault(c => c.NodeId == nodeId);
                if (conversation != null)
                    _conversations.Remove(conversation);

                UpdateStatusBar();
            }
        }
    }

    /// <summary>Send a DM and show it with delivery ticks like the main chat (#98): Sending → Sent → Relayed /
    /// Delivered on the routing acks, Failed on a NAK (our own node's TooLarge or PKI errors included), an
    /// exception or the 5-minute timeout. <paramref name="resend"/> reuses a failed bubble under a new packet id.</summary>
    private async void SendDirectMessage(uint toNodeId, string messageText, uint replyId = 0, MessageItem? replyTarget = null,
                                         MessageItem? resend = null)
    {
        if (string.IsNullOrWhiteSpace(messageText))
            return;

        var conversation = _conversations.FirstOrDefault(c => c.NodeId == toNodeId);
        var item = resend;
        if (item == null)
        {
            item = new MessageItem
            {
                Time = DateTime.Now.ToString("HH:mm"),
                From = Loc("StrSentFrom"),
                Message = messageText,
                FromId = _myNodeId,
                ToId = toNodeId,
                IsOwnMessage = true,
                ReplyId = replyId,
                ReplyFromName = replyTarget?.From ?? string.Empty,
                ReplyPreview = replyTarget?.Message?.Length > 60 ? replyTarget.Message[..60] + "…" : replyTarget?.Message ?? string.Empty,
                // Our node encrypts with PKI whenever it holds the peer's key (pushed before every DM)
                IsPki = PeerKeyKnown(toNodeId) ? 1 : 0,
            };
            conversation?.Messages.Add(item);
        }
        item.Status = SendState.Sending;

        try
        {
            uint packetId = await _protocolService.SendTextMessageAsync(messageText, toNodeId, 0, replyId);
            Services.Logger.Info($"DM sent to {toNodeId:X8}: {messageText}");
            item.Id = packetId;
            if (packetId != 0) _dmMessageById[packetId] = item;
            item.Status = SendState.Sent;
            _ = AwaitDmDeliveryAsync(item, packetId);

            if (resend == null && conversation != null)
            {
                if (_messageDbManager != null)
                {
                    var msgToSave = item;
                    Task.Run(() => _messageDbManager.InsertDmMessage(toNodeId, msgToSave));
                }
                Services.MessageLogger.LogDirectMessage(toNodeId, conversation.NodeName, Loc("StrSentFrom"), messageText, false);
            }
        }
        catch (Exception ex)
        {
            item.Status = SendState.Failed;
            Services.Logger.Error($"ERROR sending DM: {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrDmSendError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool PeerKeyKnown(uint nodeId)
    {
        try { return _protocolService.GetKnownNodes().TryGetValue(nodeId, out var n) && n.PkiKeyKnown; }
        catch { return false; }
    }

    /// <summary>Routing ACK/NAK for one of our DMs, forwarded by the main window (which owns the service events).</summary>
    public void ApplyDelivery(DeliveryUpdate e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_dmMessageById.TryGetValue(e.PacketId, out var m)) m.ApplyDelivery(e);
        });
    }

    private static async Task AwaitDmDeliveryAsync(MessageItem item, uint packetId)
    {
        await Task.Delay(TimeSpan.FromMinutes(5));
        if (item.Id == packetId && item.Status is SendState.Sending or SendState.Sent)
            item.Status = SendState.Failed;
    }

    private void DmResend_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MessageItem item || !item.IsOwnMessage) return;
        SendDirectMessage(item.ToId, item.Message, item.ReplyId, null, resend: item);
    }

    /// <summary>False (with a beep and a status hint) when the text does not fit one packet — the box no
    /// longer caps characters, because Hebrew, umlauts and emoji take 2–4 bytes each.</summary>
    private bool DmTextFits(string text, uint replyId)
    {
        // A direct message is PKC encrypted: 12 bytes of tag come off the budget.
        if (TextMessageBudget.Fits(text, replyId, authTag: true)) return true;
        System.Media.SystemSounds.Beep.Play();
        StatusText.Text = string.Format(Loc("StrMsgTooLong"), TextMessageBudget.BytesOf(text), TextMessageBudget.MaxTextBytes(replyId, authTag: true));
        return false;
    }

    private void UpdateStatusBar()
    {
        StatusText.Text = _conversations.Count == 1
            ? Loc("StrActiveChat")
            : string.Format(Loc("StrActiveChats"), _conversations.Count);
    }

    private void MakeWindowProminent()
    {
        try
        {
            // Zeige Fenster falls versteckt
            if (!IsVisible)
            {
                Show();
            }

            // Bringe Fenster in den Vordergrund
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            // Aktiviere Fenster (bringt es in den Vordergrund)
            Activate();

            // Falls Fenster nicht aktiviert werden konnte, lasse Taskbar blinken
            if (!IsActive)
            {
                System.Windows.Interop.WindowInteropHelper helper = new System.Windows.Interop.WindowInteropHelper(this);
                FlashWindow(helper.Handle, true);
            }

            // Spiele System-Benachrichtigungssound
            System.Media.SystemSounds.Exclamation.Play();
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"ERROR making DM window prominent: {ex.Message}");
        }
    }

    public void OpenChatWithNode(uint nodeId, string nodeName, string colorHex = "")
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                // Finde oder erstelle Conversation
                var conversation = _conversations.FirstOrDefault(c => c.NodeId == nodeId);
                if (conversation == null)
                {
                    conversation = new DirectMessageConversation
                    {
                        NodeId = nodeId,
                        NodeName = nodeName,
                        ColorHex = colorHex
                    };
                    _conversations.Add(conversation);
                    CreateTabForConversation(conversation);
                }

                // Aktiviere den Tab für diese Conversation
                if (_tabByNodeId.ContainsKey(nodeId))
                {
                    DmTabControl.SelectedItem = _tabByNodeId[nodeId];
                }

                // Zeige Fenster
                MakeWindowProminent();

                UpdateStatusBar();
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"ERROR opening chat with node: {ex.Message}");
            }
        });
    }

    /// <summary>A node moved to a new number (FW 2.8: number = crc32(public key)): its open conversation
    /// follows — same tab, same messages, new address. With both numbers open the old tab is folded into the
    /// new one. <paramref name="ownNode"/>: it was our own node, so only the message addresses change.</summary>
    public void RemapPartner(uint oldId, uint newId, string name, bool ownNode)
    {
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                foreach (var c in _conversations)
                    foreach (var m in c.Messages)
                    {
                        if (m.FromId == oldId) m.FromId = newId;
                        if (m.ToId == oldId) m.ToId = newId;
                    }
                if (ownNode) { _myNodeId = newId; return; }

                var conversation = _conversations.FirstOrDefault(c => c.NodeId == oldId);
                if (conversation == null || !_tabByNodeId.Remove(oldId, out var tab)) return;

                var target = _conversations.FirstOrDefault(c => c.NodeId == newId);
                if (target != null)
                {
                    foreach (var m in conversation.Messages.ToList())
                        MessageItem.InsertByTime(target.Messages, m);
                    target.UnreadCount += conversation.UnreadCount;
                    target.HasUnread |= conversation.HasUnread;
                    DmTabControl.Items.Remove(tab);
                    _conversations.Remove(conversation);
                    if (_tabByNodeId.TryGetValue(newId, out var targetTab)) UpdateTabHeader(targetTab, target);
                }
                else
                {
                    // The tab's handlers read conversation.NodeId, so re-keying the object re-addresses it.
                    conversation.NodeId = newId;
                    if (!NodeInfo.IsPlaceholderName(name, newId)) conversation.NodeName = name;
                    _tabByNodeId[newId] = tab;
                    if (tab.Header is StackPanel header)
                        foreach (var close in header.Children.OfType<Button>())
                            if (close.Tag is uint) close.Tag = newId;
                    UpdateTabHeader(tab, conversation);
                }
                UpdateStatusBar();
            }
            catch (Exception ex)
            {
                Services.Logger.Error($"ERROR re-addressing DM conversation: {ex.Message}");
            }
        });
    }

    // Windows API für Taskbar-Blinken
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool FlashWindow(IntPtr hwnd, bool bInvert);

    private void ShowAlertBellAnimation()
    {
        try
        {
            Dispatcher.BeginInvoke(() =>
            {
                // Start blink animation
                var storyboard = new System.Windows.Media.Animation.Storyboard();

                // Create animation for opacity (blink effect)
                var opacityAnimation = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 0.0,
                    To = 1.0,
                    Duration = TimeSpan.FromMilliseconds(300),
                    AutoReverse = true,
                    RepeatBehavior = new System.Windows.Media.Animation.RepeatBehavior(6) // 6 blinks (3 seconds)
                };

                System.Windows.Media.Animation.Storyboard.SetTarget(opacityAnimation, AlertBellOverlay);
                System.Windows.Media.Animation.Storyboard.SetTargetProperty(opacityAnimation, new PropertyPath(Border.OpacityProperty));

                storyboard.Children.Add(opacityAnimation);

                // Show overlay and start animation
                AlertBellGlow.Color = Theme.Color(Theme.LedAlert);
                AlertBellOverlay.Visibility = Visibility.Visible;

                storyboard.Completed += (s, e) =>
                {
                    AlertBellOverlay.Visibility = Visibility.Collapsed;
                };

                storyboard.Begin();

                // Flash window in taskbar
                var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                FlashWindow(hwnd, true);
            });
        }
        catch (Exception ex)
        {
            Services.Logger.Error($"Error showing alert bell animation in DM window: {ex.Message}");
        }
    }

    private void ShowDmEmojiPicker(MeshhessenClient.Models.MessageItem message, uint partnerNodeId)
    {
        var quickEmojis = Helpers.EmojiPalette.Reactions;

        var popup = new System.Windows.Controls.Primitives.Popup
        {
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
        };

        var border = new Border
        {
            Background = (Brush)FindResource("SystemControlBackgroundChromeMediumLowBrush"),
            BorderBrush = (Brush)FindResource("SystemControlForegroundBaseLowBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
        };

        var panel = new WrapPanel { MaxWidth = 380 }; // 8 columns × ~47px
        foreach (var emoji in quickEmojis)
        {
            var emojiBlock = new Emoji.Wpf.TextBlock
            {
                Text = emoji,
                FontSize = 24,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var btn = new Button
            {
                Content = emojiBlock,
                Padding = new Thickness(4),
                Margin = new Thickness(2),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                MinWidth = 40,
                MinHeight = 40,
            };
            btn.Click += async (_, _) =>
            {
                popup.IsOpen = false;
                try
                {
                    await _protocolService.SendReactionAsync(emoji, message.Id, partnerNodeId, 0);
                    message.AddReaction(emoji, _myNodeId, Loc("StrMe"));
                }
                catch (Exception ex)
                {
                    Services.Logger.Error($"Error sending DM reaction: {ex.Message}");
                }
            };
            panel.Children.Add(btn);
        }

        border.Child = panel;
        popup.Child = border;
        popup.IsOpen = true;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Verstecke Fenster statt es zu schließen
        e.Cancel = true;
        Hide();
    }
}
