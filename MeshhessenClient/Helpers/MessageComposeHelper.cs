using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MeshhessenClient.Models;

namespace MeshhessenClient.Helpers;

/// <summary>Bits shared by the two message inputs (main chat and DM window).</summary>
public static class MessageComposeHelper
{
    /// <summary>"123 / 228 B" under the box; bold red once the text no longer fits one packet. Empty for an empty box.
    /// <paramref name="authTag"/>: the packet carries an authentication tag (direct message, AEAD channel)
    /// and has 8 bytes less room.</summary>
    public static void UpdateByteCounter(TextBlock counter, string? text, uint replyId, bool authTag = false)
    {
        if (counter == null) return;
        int used = TextMessageBudget.BytesOf(text);
        if (used == 0) { counter.Text = string.Empty; return; }
        bool over = !TextMessageBudget.Fits(text, replyId, authTag);
        counter.Text = $"{used} / {TextMessageBudget.MaxTextBytes(replyId, authTag)} B";
        counter.SetResourceReference(TextBlock.ForegroundProperty, over ? Services.Theme.Alert : Services.Theme.TextMuted);
        counter.FontWeight = over ? FontWeights.Bold : FontWeights.Normal;
    }

    /// <summary>Insert text at the caret (replacing a selection) and leave the caret behind it.</summary>
    public static void InsertAtCaret(TextBox tb, string text)
    {
        if (tb == null || string.IsNullOrEmpty(text)) return;
        int start = tb.SelectionStart;
        tb.SelectedText = text;
        tb.SelectionStart = start + text.Length;
        tb.SelectionLength = 0;
        tb.Focus();
    }
}
