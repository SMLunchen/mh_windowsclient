using System.Text.RegularExpressions;

namespace MeshhessenClient.Tests;

/// <summary>
/// The client takes every colour from two places: the colour vocabulary (App.xaml, Services/Theme.cs,
/// overridden by the designs in Services/ColorSchemes.cs) and the named data colours
/// (Services/DataColors*.cs). A colour written as a number or a name anywhere else does not follow the
/// colour scheme: this is how windows ended up dark on white. The test reads the sources and fails on
/// every such literal, so the next one is caught when it is written.
/// <para>
/// A line that really needs a literal (a computed black or white, a shadow) carries the marker
/// <c>colour-ok</c> with its reason.
/// </para>
/// </summary>
public class NoHardCodedColorsTests
{
    private static readonly string[] Named =
        ("AliceBlue AntiqueWhite Aqua Aquamarine Azure Beige Bisque Black BlanchedAlmond Blue BlueViolet Brown BurlyWood " +
         "CadetBlue Chartreuse Chocolate Coral CornflowerBlue Cornsilk Crimson Cyan DarkBlue DarkCyan DarkGoldenrod DarkGray DarkGreen " +
         "DarkKhaki DarkMagenta DarkOliveGreen DarkOrange DarkOrchid DarkRed DarkSalmon DarkSeaGreen DarkSlateBlue DarkSlateGray " +
         "DarkTurquoise DarkViolet DeepPink DeepSkyBlue DimGray DodgerBlue Firebrick FloralWhite ForestGreen Fuchsia Gainsboro " +
         "GhostWhite Gold Goldenrod Gray Green GreenYellow Honeydew HotPink IndianRed Indigo Ivory Khaki Lavender LavenderBlush " +
         "LawnGreen LemonChiffon LightBlue LightCoral LightCyan LightGoldenrodYellow LightGray LightGreen LightPink LightSalmon " +
         "LightSeaGreen LightSkyBlue LightSlateGray LightSteelBlue LightYellow Lime LimeGreen Linen Magenta Maroon MediumAquamarine " +
         "MediumBlue MediumOrchid MediumPurple MediumSeaGreen MediumSlateBlue MediumSpringGreen MediumTurquoise MediumVioletRed " +
         "MidnightBlue MintCream MistyRose Moccasin NavajoWhite Navy OldLace Olive OliveDrab Orange OrangeRed Orchid PaleGoldenrod " +
         "PaleGreen PaleTurquoise PaleVioletRed PapayaWhip PeachPuff Peru Pink Plum PowderBlue Purple Red RosyBrown RoyalBlue " +
         "SaddleBrown Salmon SandyBrown SeaGreen SeaShell Sienna Silver SkyBlue SlateBlue SlateGray Snow SpringGreen SteelBlue Tan " +
         "Teal Thistle Tomato Turquoise Violet Wheat White WhiteSmoke Yellow YellowGreen").Split(' ');

    private static readonly Regex[] Xaml =
    {
        new("=\"#[0-9A-Fa-f]{3,8}\""),
        new(@"\b(?:Foreground|Background|Fill|Stroke|BorderBrush|Color|Value|CaretBrush|SelectionBrush|\w*Foreground|\w*Background|\w*Brush)=""(?:"
            + string.Join("|", Named) + @")"""),
    };

    private static readonly Regex[] CSharp =
    {
        new("\"#[0-9A-Fa-f]{3,8}\""),
        new(@"\bFromA?[Rr]gb\("),
        new(@"\bBrushes\.(?!Transparent\b)[A-Z]\w+"),
        new(@"(?<![\w.])Colors\.(?!Transparent\b)[A-Z]\w+"),
        new(@"\bOxyColors\.(?!Transparent\b|Undefined\b|Automatic\b)[A-Z]\w+"),
        new(@"\bOxyColor\.Parse\("),
        new(@"new\s+(?:Mapsui\.Styles\.)?Color\(\s*\d"),
        new(@"\bSKColors?\.(?!Transparent\b|Empty\b)[A-Z]\w+|new\s+SKColor\("),
    };

    /// <summary>The places that define colours.</summary>
    private static bool Defines(string relativePath) =>
        relativePath == "App.xaml"
        || relativePath == Path.Combine("Services", "ColorSchemes.cs")
        || relativePath == Path.Combine("Services", "Theme.cs")
        || relativePath.StartsWith(Path.Combine("Services", "DataColors"), StringComparison.Ordinal)
        || relativePath.StartsWith(Path.Combine("Resources", "Strings"), StringComparison.Ordinal);

    public static List<string> Scan(string appDirectory)
    {
        var hits = new List<string>();
        foreach (var path in Directory.EnumerateFiles(appDirectory, "*.*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(appDirectory, path);
            if (relative.StartsWith("obj" + Path.DirectorySeparatorChar) || relative.StartsWith("bin" + Path.DirectorySeparatorChar)) continue;
            bool xaml = path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
            if (!xaml && !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
            if (Defines(relative)) continue;

            int number = 0;
            foreach (var raw in File.ReadLines(path))
            {
                number++;
                if (raw.Contains("colour-ok", StringComparison.Ordinal)) continue;
                string code = raw;
                if (!xaml)
                {
                    string trimmed = code.TrimStart();
                    if (trimmed.StartsWith("//") || trimmed.StartsWith("*")) continue;
                    int cut = code.IndexOf(" // ", StringComparison.Ordinal);
                    if (cut >= 0 && code[..cut].Count(c => c == '"') % 2 == 0) code = code[..cut];
                }
                if ((xaml ? Xaml : CSharp).Any(pattern => pattern.IsMatch(code)))
                    hits.Add($"{relative}({number}): {raw.Trim()}");
            }
        }
        return hits;
    }

    [Fact]
    public void No_colour_is_written_outside_the_vocabulary_and_the_data_colours()
    {
        string app = Path.Combine(RepoRoot(), "MeshhessenClient");
        var hits = Scan(app);
        Assert.True(hits.Count == 0,
            $"{hits.Count} colour literal(s). Use a key of Services/Theme.cs (the look of the client) or a named colour " +
            $"in Services/DataColors*.cs (data), or mark the line 'colour-ok' with a reason:\n" +
            string.Join("\n", hits.Take(40)));
    }

    /// <summary>The scan finds what it is meant to find, and leaves alone what is not a colour.</summary>
    [Fact]
    public void The_scan_knows_a_colour_when_it_sees_one()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mh_colscan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "Services"));
        try
        {
            File.WriteAllLines(Path.Combine(dir, "A.xaml"), new[]
            {
                "<TextBlock Foreground=\"Gray\"/>",                               // hit
                "<Border Background=\"#33E0A800\"/>",                             // hit
                "<Setter Property=\"Foreground\" Value=\"OrangeRed\"/>",          // hit
                "<TextBlock Foreground=\"{DynamicResource MhTextMuted}\"/>",
                "<Border Background=\"Transparent\"/>",
                "<TextBlock Text=\"Red\" Tag=\"Gray\"/>",                         // not a colour property
                "<Rectangle Fill=\"Black\"/> <!-- colour-ok: shadow -->",
            });
            File.WriteAllLines(Path.Combine(dir, "B.cs"), new[]
            {
                "var a = Color.FromRgb(1, 2, 3);",                                // hit
                "var b = \"#FF8800\";",                                           // hit
                "x.Foreground = Brushes.White;",                                  // hit
                "var c = Colors.Red;",                                            // hit
                "var d = OxyColors.Gray;",                                        // hit
                "var e = new Mapsui.Styles.Color(40, 40, 40, 128);",              // hit
                "// var f = Colors.Red;",
                "x.Background = Brushes.Transparent;",
                "var g = Theme.Color(Theme.TextMuted);",
                "var h = ColorSchemes.TextOn(fill) == Colors.Black ? 1 : 2;   // colour-ok: computed for contrast",
                "var i = \"#abc is not followed by a quote\";",
                "var url = \"https://example.org/#12\";",
            });
            File.WriteAllText(Path.Combine(dir, "Services", "DataColors.X.cs"), "public const string A = \"#112233\";");
            File.WriteAllText(Path.Combine(dir, "App.xaml"), "<SolidColorBrush x:Key=\"MhOk\" Color=\"#1A7F37\"/>");

            var hits = Scan(dir);
            Assert.Equal(3, hits.Count(h => h.StartsWith("A.xaml")));
            Assert.Equal(6, hits.Count(h => h.StartsWith("B.cs")));
            Assert.Equal(9, hits.Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* best effort */ } }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
