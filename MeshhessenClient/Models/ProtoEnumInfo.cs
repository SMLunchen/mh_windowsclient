using System.Reflection;
using System.Windows.Controls;
using Google.Protobuf.Reflection;

namespace MeshhessenClient.Models;

/// <summary>
/// The values of a protobuf enum as a list for a combo box: every value the generated enum holds, under the
/// name the protocol gives it, with the ones the protobufs mark as deprecated. A list filled from here cannot
/// fall behind the protobufs the way a hand-written one does.
/// </summary>
public static class ProtoEnumInfo
{
    public sealed record Item(int Value, string WireName, bool Deprecated);

    /// <summary>Every value of <typeparamref name="T"/>, ordered by its number.</summary>
    public static IReadOnlyList<Item> Items<T>() where T : struct, Enum =>
        typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => new Item(
                Convert.ToInt32(f.GetRawConstantValue()),
                f.GetCustomAttribute<OriginalNameAttribute>()?.Name ?? f.Name,
                f.GetCustomAttribute<ObsoleteAttribute>() != null))
            .OrderBy(i => i.Value)
            .ToList();

    /// <summary>The protocol's name of a value (EU_868, CLIENT_MUTE), or its number when the enum has none.</summary>
    public static string WireName<T>(T value) where T : struct, Enum
    {
        int number = Convert.ToInt32(value);
        return Items<T>().FirstOrDefault(i => i.Value == number)?.WireName ?? number.ToString();
    }

    public static bool IsDeprecated<T>(int value) where T : struct, Enum =>
        Items<T>().Any(i => i.Value == value && i.Deprecated);

    /// <summary>Fills a combo box with every value of <typeparamref name="T"/>: the Tag is the number as
    /// text (what <c>ComboTags</c> looks for), the text is the protocol name, cut by <paramref name="prefix"/>
    /// and followed by "(<paramref name="deprecatedWord"/>)" where the protobufs say so.</summary>
    public static void Fill<T>(ComboBox combo, string deprecatedWord, string prefix = "") where T : struct, Enum
    {
        combo.Items.Clear();
        foreach (var item in Items<T>())
        {
            string name = prefix.Length > 0 && item.WireName.StartsWith(prefix, StringComparison.Ordinal)
                ? item.WireName[prefix.Length..] : item.WireName;
            combo.Items.Add(new ComboBoxItem
            {
                Tag = item.Value.ToString(),
                Content = item.Deprecated ? $"{name} ({deprecatedWord})" : name,
            });
        }
    }

    /// <summary>Appends "(<paramref name="deprecatedWord"/>)" to the items of a hand-written list whose Tag
    /// is the number of a deprecated value of <typeparamref name="T"/>.</summary>
    public static void MarkDeprecated<T>(ItemsControl list, string deprecatedWord) where T : struct, Enum
    {
        foreach (var item in list.Items.OfType<ContentControl>())
            if (item.Tag is string tag && int.TryParse(tag, out int value) && IsDeprecated<T>(value) &&
                item.Content is string name && !name.EndsWith($"({deprecatedWord})", StringComparison.Ordinal))
                item.Content = $"{name} ({deprecatedWord})";
    }
}
