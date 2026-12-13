using System.Reflection;
using System.Windows.Controls;

namespace MeshhessenClient.Models;

/// <summary>
/// Which modem presets the protobufs mark as deprecated (LONG_SLOW, VERY_LONG_SLOW today). Read from the
/// generated enum's [Obsolete] attributes, so a preset deprecated by a protobuf update is marked in every
/// preset list without touching this file. A deprecated preset stays selectable: devices still run on it.
/// </summary>
public static class ModemPresetInfo
{
    private static readonly HashSet<int> Deprecated = typeof(ModemPreset)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.GetCustomAttribute<ObsoleteAttribute>() != null)
        .Select(f => (int)f.GetRawConstantValue()!)
        .ToHashSet();

    public static bool IsDeprecated(ModemPreset preset) => Deprecated.Contains((int)preset);

    public static bool IsDeprecated(int presetValue) => Deprecated.Contains(presetValue);

    /// <summary>"LONG_SLOW (veraltet)" for a deprecated preset, the bare name otherwise.</summary>
    public static string Label(string name, int presetValue, string deprecatedWord) =>
        IsDeprecated(presetValue) ? $"{name} ({deprecatedWord})" : name;

    /// <summary>Appends the marker to the items of a preset list whose Tag is the preset number
    /// (as int, enum or string, the three ways the windows fill their lists).</summary>
    public static void MarkDeprecated(ItemsControl presets, string deprecatedWord)
    {
        foreach (var item in presets.Items.OfType<ContentControl>())
        {
            int? value = item.Tag switch
            {
                ModemPreset preset => (int)preset,
                int number => number,
                string text when int.TryParse(text, out var parsed) => parsed,
                _ => null,
            };
            if (value is { } v && IsDeprecated(v) && item.Content is string name)
                item.Content = Label(name, v, deprecatedWord);
        }
    }
}
