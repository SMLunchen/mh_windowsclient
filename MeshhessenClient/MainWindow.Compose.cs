using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MeshhessenClient.Models;

namespace MeshhessenClient;

/// <summary>Message input helpers of the main chat: byte counter (#98), emoji picker (#94) and the "@" mention
/// autocomplete (#93). The DM window has its own input and gets the same picker through the format bar.</summary>
public partial class MainWindow
{
    /// <summary>True when what the main input sends carries an authentication tag and so has 8 bytes less
    /// room: an inline direct message (PKC) or a channel with AEAD.</summary>
    private bool ComposeHasAuthTag =>
        (DmInline && _currentDmPartner != 0)
        || _channels.FirstOrDefault(c => c.Index == _activeChannelIndex)?.UseAead == true;

    private void MessageTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (MessageByteCounter != null && MessageTextBox != null)
            Helpers.MessageComposeHelper.UpdateByteCounter(MessageByteCounter, MessageTextBox.Text, _replyToMessage?.Id ?? 0, ComposeHasAuthTag);
        UpdateMentionPopup();
    }

    private void EmojiPicker_Click(object sender, RoutedEventArgs e)
    {
        Helpers.EmojiPickerPopup.Show(MessageTextBox, Loc,
            emoji => Helpers.MessageComposeHelper.InsertAtCaret(MessageTextBox, emoji), PlacementMode.Top);
    }

    // ── "@" autocomplete ─────────────────────────────────────────────────────

    private Popup? _mentionPopup;
    private ListBox? _mentionList;
    private int _mentionStart = -1;

    private void UpdateMentionPopup()
    {
        var token = Mention.TokenAtCaret(MessageTextBox.Text, MessageTextBox.CaretIndex);
        if (token == null) { CloseMentionPopup(); return; }

        var candidates = Mention.Candidates(_allNodes, token.Value.Query, _myNodeId).ToList();
        if (candidates.Count == 0) { CloseMentionPopup(); return; }

        if (_mentionPopup == null)
        {
            _mentionList = new ListBox
            {
                MaxHeight = 220, MinWidth = 260, BorderThickness = new Thickness(0),
                ToolTip = Loc("StrMentionTip"),
            };
            _mentionList.PreviewMouseLeftButtonUp += (_, _) => AcceptMention();
            _mentionPopup = new Popup
            {
                PlacementTarget = MessageTextBox, Placement = PlacementMode.Top, StaysOpen = true,
                AllowsTransparency = true,
                Child = new Border
                {
                    Child = _mentionList,
                    Background = TryFindResource("SystemControlBackgroundChromeMediumLowBrush") as System.Windows.Media.Brush,
                    BorderBrush = TryFindResource("SystemControlForegroundBaseLowBrush") as System.Windows.Media.Brush,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(2),
                },
            };
        }
        _mentionStart = token.Value.Start;
        _mentionList!.ItemsSource = candidates.Select(n => new MentionChoice(n)).ToList();
        _mentionList.SelectedIndex = 0;
        _mentionPopup.IsOpen = true;
    }

    private void CloseMentionPopup()
    {
        if (_mentionPopup != null) _mentionPopup.IsOpen = false;
        _mentionStart = -1;
    }

    /// <summary>Keys the open autocomplete consumes. Returns true when handled.</summary>
    private bool HandleMentionKey(KeyEventArgs e)
    {
        if (_mentionPopup?.IsOpen != true || _mentionList == null) return false;
        switch (e.Key)
        {
            case Key.Down:
                _mentionList.SelectedIndex = Math.Min(_mentionList.Items.Count - 1, _mentionList.SelectedIndex + 1);
                _mentionList.ScrollIntoView(_mentionList.SelectedItem);
                e.Handled = true; return true;
            case Key.Up:
                _mentionList.SelectedIndex = Math.Max(0, _mentionList.SelectedIndex - 1);
                _mentionList.ScrollIntoView(_mentionList.SelectedItem);
                e.Handled = true; return true;
            case Key.Enter:
            case Key.Tab:
                AcceptMention();
                e.Handled = true; return true;
            case Key.Escape:
                CloseMentionPopup();
                e.Handled = true; return true;
            default:
                return false;
        }
    }

    /// <summary>Replace the typed "@…" with the wire token "@!xxxxxxxx " of the selected node.</summary>
    private void AcceptMention()
    {
        if (_mentionList?.SelectedItem is not MentionChoice choice || _mentionStart < 0) { CloseMentionPopup(); return; }
        int caret = MessageTextBox.CaretIndex;
        string text = MessageTextBox.Text;
        if (_mentionStart > text.Length || caret < _mentionStart) { CloseMentionPopup(); return; }
        string token = Mention.Format(choice.Node.NodeId) + " ";
        MessageTextBox.Text = text[.._mentionStart] + token + text[caret..];
        MessageTextBox.CaretIndex = _mentionStart + token.Length;
        CloseMentionPopup();
        MessageTextBox.Focus();
    }

    private sealed record MentionChoice(NodeInfo Node)
    {
        public override string ToString() =>
            string.IsNullOrEmpty(Node.ShortName) ? $"{Node.Name}  (!{Node.NodeId:x8})" : $"{Node.ShortName} · {Node.Name}  (!{Node.NodeId:x8})";
    }
}
