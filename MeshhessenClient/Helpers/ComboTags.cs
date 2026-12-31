using System.Windows.Controls;

namespace MeshhessenClient.Helpers;

/// <summary>
/// Combo boxes of the node settings whose items carry the number of a protocol value in their Tag.
/// </summary>
public static class ComboTags
{
    /// <summary>Marks an item that was added for a value the list does not know.</summary>
    public const string UnknownMarker = "unknown-value";

    /// <summary>
    /// Selects the item with the given number. A number above zero that the list does not know gets an item
    /// of its own, "(n)", and is selected: the node has that value (a region, role or display type newer than
    /// this list, or one set by another client), and saving must write it back unchanged. It used to fall
    /// back to the first item, so the next save of anything wrote that one: a region outside the list became
    /// UNSET and the node stopped transmitting. Zero and negative numbers are "nothing chosen" and keep the
    /// old behaviour: the first item, or no selection with <paramref name="keepIfNotFound"/>.
    /// </summary>
    public static void Select(ComboBox combo, int tag, bool keepIfNotFound = false)
    {
        // an item added for an earlier unknown value has had its day
        for (int i = combo.Items.Count - 1; i >= 0; i--)
            if (combo.Items[i] is ComboBoxItem { DataContext: UnknownMarker } old && TagOf(old) != tag)
                combo.Items.RemoveAt(i);

        foreach (var entry in combo.Items)
            if (entry is ComboBoxItem item && TagOf(item) == tag)
            {
                combo.SelectedItem = item;
                return;
            }

        if (tag > 0)
        {
            var unknown = new ComboBoxItem { Content = $"({tag})", Tag = tag.ToString(), DataContext = UnknownMarker };
            combo.Items.Add(unknown);
            combo.SelectedItem = unknown;
            return;
        }
        if (!keepIfNotFound && combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private static int? TagOf(ComboBoxItem item) =>
        item.Tag is string s && int.TryParse(s, out int value) ? value : null;
}
