using System.Windows.Media;
using MeshhessenClient.Converters;
using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// Colour schemes and text size: every design has to stay readable, a node colour the user chose stays
/// what it is with lettering that can be read on it, and the palette only names colours the UI library has.
/// </summary>
public class ColorSchemeTests
{
    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    [Fact]
    public void The_list_offers_the_stock_looks_and_the_designs_with_unique_keys()
    {
        var keys = ColorSchemes.All.Select(s => s.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.Equal(new[] { "light", "dark", "system", "gray", "navy", "sky", "orange", "phosphor" }, keys);
        Assert.All(ColorSchemes.All.Take(3), s => Assert.False(s.HasPalette));
        Assert.All(ColorSchemes.All.Skip(3), s => Assert.True(s.HasPalette && s.Accent.HasValue && s.Dark.HasValue));
        Assert.Equal("navy", ColorSchemes.ByKey(" NAVY ")!.Key);
        Assert.Null(ColorSchemes.ByKey("purple"));
        Assert.Null(ColorSchemes.ByKey(null));

        // grey is a step up from the black of the dark mode, not a light look
        var gray = ColorSchemes.ByKey("gray")!;
        Assert.True(gray.Dark);
        Assert.InRange(ColorSchemes.Luminance(gray.Background!.Value), 0.01, 0.06);
    }

    [Theory]
    [InlineData("gray")]
    [InlineData("navy")]
    [InlineData("sky")]
    [InlineData("orange")]
    [InlineData("phosphor")]
    public void A_design_stays_readable(string key)
    {
        var s = ColorSchemes.ByKey(key)!;
        Color text = s.Lettering;
        var palette = ColorSchemes.Palette(s);

        // text on the background and on every surface: WCAG AAA for body text
        foreach (var name in new[] { "AltHigh", "ChromeLow", "ChromeMediumLow", "ChromeMedium", "ListLow", "ListMedium" })
            Assert.True(ColorSchemes.Contrast(text, palette[name]) >= 7, $"{key}: text on {name} = {ColorSchemes.Contrast(text, palette[name]):0.0}");
        // the accent (links, selection marks, focus) has to stand out from the background
        Assert.True(ColorSchemes.Contrast(s.Accent!.Value, s.Background!.Value) >= 4.5, $"{key}: accent on background");
        // the surfaces are steps, not one colour
        Assert.NotEqual(palette["AltHigh"], palette["ChromeMediumLow"]);
        Assert.NotEqual(palette["ChromeMediumLow"], palette["ListMedium"]);

        // chat bubbles: readable, and the name of the sender too
        var app = ColorSchemes.AppColors(s);
        Assert.True(ColorSchemes.Contrast(text, app["MsgBubbleOtherBg"]) >= 7);
        Assert.True(ColorSchemes.Contrast(text, app["MsgBubbleSelfBg"]) >= 7);
        Assert.True(ColorSchemes.Contrast(app["MsgSenderNameFg"], app["MsgBubbleOtherBg"]) >= 4.5, $"{key}: sender name");
        // a selected list row keeps readable text
        var (top, bottom) = ColorSchemes.AppGradients(s)["NodeRowSelectedBg"];
        Assert.True(ColorSchemes.Contrast(text, top) >= 4.5 && ColorSchemes.Contrast(text, bottom) >= 4.5, $"{key}: selected row");

        // the colour vocabulary: secondary text on the background and on both surfaces, hints at least as
        // labels of controls, and the areas are the design's
        foreach (var area in new[] { "MhBg", "MhSurface", "MhSurfaceHigh" })
        {
            Assert.True(ColorSchemes.Contrast(app["MhTextMuted"], app[area]) >= 4.5, $"{key}: muted text on {area} = {ColorSchemes.Contrast(app["MhTextMuted"], app[area]):0.0}");
            Assert.True(ColorSchemes.Contrast(app["MhText"], app[area]) >= 7, $"{key}: text on {area}");
        }
        Assert.True(ColorSchemes.Contrast(app["MhTextFaint"], app["MhBg"]) >= 3, $"{key}: faint text = {ColorSchemes.Contrast(app["MhTextFaint"], app["MhBg"]):0.0}");
        Assert.Equal(s.Background, app["MhBg"]);
        Assert.Equal(text, app["MhText"]);
    }

    /// <summary>The vocabulary is complete in every look: a key missing in one of them would show as
    /// magenta there (or not at all in XAML).</summary>
    [Fact]
    public void Every_look_defines_the_whole_colour_vocabulary()
    {
        string appXaml = File.ReadAllText(Path.Combine(RepoRoot(), "MeshhessenClient", "App.xaml"));
        foreach (var look in new[] { "Light", "Dark", "HighContrast" })
        {
            int start = appXaml.IndexOf($"<ResourceDictionary x:Key=\"{look}\">", StringComparison.Ordinal);
            int end = appXaml.IndexOf("</ResourceDictionary>", start, StringComparison.Ordinal);
            Assert.True(start > 0 && end > start, look);
            string dictionary = appXaml[start..end];
            foreach (var key in Theme.AllKeys)
                Assert.True(dictionary.Contains($"x:Key=\"{key}\""), $"{look} lacks {key}");
        }
        Assert.Equal(Theme.AllKeys.Count, Theme.AllKeys.Distinct().Count());
        Assert.All(Theme.AllKeys, k => Assert.StartsWith("Mh", k));

        // phosphor: lettering of its own, in the palette of the UI library too
        var phosphor = ColorSchemes.ByKey("phosphor")!;
        Assert.Equal(phosphor.Text, ColorSchemes.Palette(phosphor)["BaseHigh"]);
        Assert.True(phosphor.Text!.Value.G > phosphor.Text.Value.R && phosphor.Text.Value.G > phosphor.Text.Value.B);
        Assert.False(ColorSchemes.Palette(ColorSchemes.ByKey("navy")!).ContainsKey("BaseHigh"));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    [Fact]
    public void The_palette_only_names_colours_the_ui_library_has()
    {
        var known = typeof(ModernWpf.ColorPaletteResources).GetProperties()
            .Where(p => p.PropertyType == typeof(Color?)).Select(p => p.Name).ToHashSet();
        foreach (var s in ColorSchemes.All.Where(s => s.HasPalette))
            Assert.All(ColorSchemes.Palette(s).Keys, name => Assert.Contains(name, known));
        Assert.Empty(ColorSchemes.Palette(ColorSchemes.ByKey("dark")!));
        Assert.Empty(ColorSchemes.AppColors(ColorSchemes.ByKey("system")!));
    }

    /// <summary>The eight colours of the node menu and the neutral fallback: the fill stays, the lettering
    /// is the one that can be read on it.</summary>
    [Theory]
    [InlineData("#00FF00", "black")]   // green
    [InlineData("#FFFF00", "black")]   // yellow
    [InlineData("#00FFFF", "black")]   // cyan
    [InlineData("#FF8000", "black")]   // orange
    [InlineData("#FF00FF", "black")]   // pink
    [InlineData("#0080FF", "black")]   // blue (a light one)
    [InlineData("#8000FF", "white")]   // purple
    [InlineData("#804000", "white")]   // brown
    [InlineData("#546E7A", "white")]   // neutral avatar
    [InlineData("#000000", "white")]
    [InlineData("#FFFFFF", "black")]
    public void Lettering_on_a_node_colour_follows_the_colour(string fill, string expected)
    {
        Color text = ColorSchemes.TextOn(Hex(fill));
        Assert.Equal(expected == "black" ? Colors.Black : Colors.White, text);
        Assert.True(ColorSchemes.Contrast(text, Hex(fill)) >= 4.5, $"{fill}: {ColorSchemes.Contrast(text, Hex(fill)):0.0}");

        var brush = new HexToTextOnBrushConverter().Convert(fill, typeof(Brush), null!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Same(expected == "black" ? Brushes.Black : Brushes.White, brush);
    }

    [Fact]
    public void Colour_arithmetic()
    {
        Assert.Equal(21, ColorSchemes.Contrast(Colors.Black, Colors.White), 1);
        Assert.Equal(1, ColorSchemes.Contrast(Colors.Red, Colors.Red), 3);
        Assert.Equal(Color.FromRgb(128, 128, 128), ColorSchemes.Blend(Colors.Black, Colors.White, 0.5));
        Assert.Equal(Colors.Black, ColorSchemes.Blend(Colors.Black, Colors.White, -1));
        Assert.Equal(Colors.White, ColorSchemes.Blend(Colors.Black, Colors.White, 2));
        Assert.Equal((byte)0x33, ColorSchemes.WithAlpha(Colors.Red, 0x33).A);
    }

    /// <summary>The bar at the top of the main window: side by side while both parts fit, the right part at
    /// the right edge; two rows when they do not, so a larger text size cannot hide the connect button.</summary>
    [Fact]
    public void The_top_bar_wraps_instead_of_cutting_its_left_part_off()
    {
        Assert.True(MeshhessenClient.Controls.SplitWrapPanel.FitsOnOneRow(new[] { 100.0, 50.0 }, 150));
        Assert.False(MeshhessenClient.Controls.SplitWrapPanel.FitsOnOneRow(new[] { 100.0, 50.0 }, 149));
        Assert.True(MeshhessenClient.Controls.SplitWrapPanel.FitsOnOneRow(new[] { 100.0, 50.0 }, double.PositiveInfinity));

        WpfTestApp.Run(() =>
        {
            var left = new System.Windows.Controls.Border { Width = 100, Height = 20 };
            var right = new System.Windows.Controls.Border { Width = 50, Height = 30 };
            var panel = new MeshhessenClient.Controls.SplitWrapPanel { RowGap = 6 };
            panel.Children.Add(left);
            panel.Children.Add(right);

            panel.Measure(new System.Windows.Size(300, 500));
            panel.Arrange(new System.Windows.Rect(0, 0, 300, panel.DesiredSize.Height));
            Assert.Equal(30, panel.DesiredSize.Height);
            Assert.Equal(0, System.Windows.Media.VisualTreeHelper.GetOffset(left).X);
            Assert.Equal(250, System.Windows.Media.VisualTreeHelper.GetOffset(right).X);   // at the right edge

            panel.Measure(new System.Windows.Size(120, 500));
            panel.Arrange(new System.Windows.Rect(0, 0, 120, panel.DesiredSize.Height));
            Assert.Equal(20 + 6 + 30, panel.DesiredSize.Height);
            Assert.Equal(0, System.Windows.Media.VisualTreeHelper.GetOffset(right).X);
            Assert.Equal(26, System.Windows.Media.VisualTreeHelper.GetOffset(right).Y);    // on a row of its own
        });
    }

    [Fact]
    public void Text_size_is_one_of_the_offered_steps()
    {
        Assert.Contains(100, UiScales.Steps);
        Assert.True(UiScales.Steps.Min() < 100 && UiScales.Steps.Max() > 100);
        Assert.Equal(115, UiScales.Normalize(115));
        Assert.Equal(100, UiScales.Normalize(0));
        Assert.Equal(100, UiScales.Normalize(117));
    }
}
