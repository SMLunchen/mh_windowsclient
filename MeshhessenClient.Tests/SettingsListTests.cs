using System.Text.RegularExpressions;
using System.Windows.Controls;
using MeshhessenClient.Helpers;

namespace MeshhessenClient.Tests;

/// <summary>
/// The lists of the node settings carry protocol numbers. Found in the audit of 2026-12-31: the serial list
/// offered "921600 Baud" under the number of 576000, the region list of the remote administration lacked
/// LORA_24 so every later region carried the number of its predecessor, the local region list ended at
/// SG_923, and a value the list did not know was replaced by the first entry on the next save (a region
/// became UNSET and the node fell silent). These tests read the lists and the protocol definition and
/// compare them, so a list cannot drift away from the protocol unnoticed again.
/// </summary>
public class SettingsListTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string App(string file) => File.ReadAllText(Path.Combine(Root(), "MeshhessenClient", file));

    /// <summary>Name → number of one enum in a .proto file.</summary>
    private static Dictionary<string, int> ProtoEnum(string protoFile, string enumName)
    {
        string text = File.ReadAllText(Path.Combine(Root(), "protobufs", "meshtastic", protoFile));
        int start = text.IndexOf("enum " + enumName + " {", StringComparison.Ordinal);
        Assert.True(start >= 0, $"enum {enumName} not found in {protoFile}");
        // the enum's closing brace is the first one at the start of a line with no deeper indentation than the enum
        string indent = text[(text.LastIndexOf('\n', start) + 1)..start];
        int end = text.IndexOf("\n" + indent + "}", start, StringComparison.Ordinal);
        return Regex.Matches(text[start..end], @"^\s+([A-Z][A-Z_0-9]*) = (\d+)", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
    }

    /// <summary>Content → Tag of the items of one named combo box in a XAML file.</summary>
    private static List<(string Content, int Tag)> ComboItems(string xamlFile, string comboName)
    {
        string xaml = App(xamlFile);
        int start = xaml.IndexOf($"x:Name=\"{comboName}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{comboName} not found in {xamlFile}");
        int end = xaml.IndexOf("</ComboBox>", start, StringComparison.Ordinal);
        var items = new List<(string, int)>();
        foreach (Match item in Regex.Matches(xaml[start..end], @"<ComboBoxItem\b[^>]*>"))
        {
            var content = Regex.Match(item.Value, "Content=\"([^\"]*)\"");
            var tag = Regex.Match(item.Value, "Tag=\"(-?\\d+)\"");
            if (content.Success && tag.Success) items.Add((content.Groups[1].Value, int.Parse(tag.Groups[1].Value)));
        }
        return items;
    }

    [Theory]
    [InlineData("NodeConfigWindow.xaml", "LoraRegionComboBox")]
    [InlineData("RemoteAdminWindow.xaml", "LoraRegionCombo")]
    public void The_region_list_is_the_protocols_region_list(string file, string combo)
    {
        var proto = ProtoEnum("config.proto", "RegionCode");
        var items = ComboItems(file, combo);
        Assert.Equal(3, proto["EU_868"]);
        Assert.Equal(32, proto["EU_N_868"]);
        foreach (var (content, tag) in items)
        {
            string name = content == "Unset" ? "UNSET" : content;
            Assert.True(proto.TryGetValue(name, out int number), $"{file}: region '{content}' is not in the protocol");
            Assert.True(number == tag, $"{file}: region {content} carries {tag}, the protocol says {number}");
        }
        // every region of the protocol can be chosen, and shown when a node has it
        Assert.Empty(proto.Values.Except(items.Select(i => i.Tag)));
    }

    [Fact]
    public void The_serial_baud_list_carries_the_protocols_numbers()
    {
        var proto = ProtoEnum("module_config.proto", "Serial_Baud");
        var items = ComboItems("NodeConfigWindow.xaml", "SerBaudComboBox");
        Assert.Equal(15, proto["BAUD_921600"]);
        foreach (var (content, tag) in items)
        {
            var digits = Regex.Match(content, @"^(\d+) Baud$");
            if (!digits.Success) { Assert.Equal(0, tag); continue; }                 // "Default"
            Assert.True(proto["BAUD_" + digits.Groups[1].Value] == tag, $"{content} carries {tag}");
        }
        Assert.Empty(proto.Values.Except(items.Select(i => i.Tag)));
    }

    [Fact]
    public void A_value_the_list_does_not_know_stays_what_it_is()
    {
        WpfTestApp.Run(() =>
        {
            var combo = new ComboBox();
            foreach (var (text, tag) in new[] { ("Unset", 0), ("US", 1), ("EU_868", 3) })
                combo.Items.Add(new ComboBoxItem { Content = text, Tag = tag.ToString() });
            int Chosen() => int.Parse((string)((ComboBoxItem)combo.SelectedItem).Tag);

            ComboTags.Select(combo, 3);
            Assert.Equal(3, Chosen());
            Assert.Equal(3, combo.Items.Count);

            // the node has a region newer than the list: it is shown as a number and written back as it is,
            // where it used to become "Unset" on the next save
            ComboTags.Select(combo, 99);
            Assert.Equal(99, Chosen());
            Assert.Equal("(99)", ((ComboBoxItem)combo.SelectedItem).Content);

            // the next load brings a known value: the stand-in is gone again
            ComboTags.Select(combo, 1);
            Assert.Equal(1, Chosen());
            Assert.Equal(3, combo.Items.Count);

            // loading the same unknown value twice does not pile up entries
            ComboTags.Select(combo, 99);
            ComboTags.Select(combo, 99);
            Assert.Equal(4, combo.Items.Count);

            // "nothing chosen" (0 not in a list, or the -1 of an optional field) keeps the first entry …
            var optional = new ComboBox();
            optional.Items.Add(new ComboBoxItem { Content = "like the device", Tag = "-1" });
            optional.Items.Add(new ComboBoxItem { Content = "LONG_FAST", Tag = "0" });
            ComboTags.Select(optional, -5);
            Assert.Equal(0, optional.SelectedIndex);
            // … or no selection where the caller asks for that
            var open = new ComboBox();
            open.Items.Add(new ComboBoxItem { Content = "a", Tag = "4" });
            ComboTags.Select(open, 0, keepIfNotFound: true);
            Assert.Null(open.SelectedItem);
        });
    }

    [Fact]
    public void Both_settings_windows_select_through_the_shared_helper()
    {
        Assert.Contains("Helpers.ComboTags.Select(cb, tag, keepIfNotFound)", App("NodeConfigWindow.xaml.cs"));
        Assert.Contains("Helpers.ComboTags.Select(combo, tagValue)", App("RemoteAdminWindow.xaml.cs"));
    }

    [Fact]
    public void Sections_that_never_loaded_are_not_written_and_loading_settings_does_not_save_them()
    {
        string window = App("NodeConfigWindow.xaml.cs");
        // owner and MQTT were the two sections built from an empty message after a load timeout
        Assert.DoesNotContain("new User()", window);
        Assert.DoesNotContain("new MQTTConfig()", window);

        // the inline-DM switch saved the placeholder settings while the real ones were still being loaded
        string main = App("MainWindow.xaml.cs");
        int handler = main.IndexOf("private void DmInline_Changed(", StringComparison.Ordinal);
        int guard = main.IndexOf("if (_suppressDirtyTracking) return;", handler, StringComparison.Ordinal);
        int save = main.IndexOf("SettingsService.Save(", handler, StringComparison.Ordinal);
        Assert.True(handler >= 0 && guard > handler && guard < save, "DmInline_Changed must not save while settings load");
    }
}
