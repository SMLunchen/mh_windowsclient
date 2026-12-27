using System.Text.RegularExpressions;

namespace MeshhessenClient.Tests;

/// <summary>
/// The client speaks German and English and switches at runtime, so a text a user can see belongs into
/// the string dictionaries (Resources/Strings.de.xaml and Strings.en.xaml). A German text written into a
/// window or into code stays German in the English UI. This test reads the sources and fails on the
/// German texts it can recognise without knowing the language: a text property in XAML or a string in
/// code that contains an umlaut or an ß. That is not every German text, but it is nearly every sentence.
/// <para>
/// Log lines stay as they are. A line that needs such a literal for another reason carries the marker
/// <c>i18n-ok</c> with its reason.
/// </para>
/// </summary>
public class NoHardCodedTextTests
{
    private static readonly Regex XamlText =
        new(@"\b(?:Text|Content|Header|ToolTip|Title|PlaceholderText|Description|Label)=""([^""{][^""]*)""");
    private static readonly Regex Literal = new(@"""((?:[^""\\]|\\.)*)""");
    private static readonly Regex German = new("[äöüÄÖÜß]");

    public static List<string> Scan(string appDirectory)
    {
        var hits = new List<string>();
        foreach (var path in Directory.EnumerateFiles(appDirectory, "*.*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(appDirectory, path);
            if (relative.StartsWith("obj" + Path.DirectorySeparatorChar) || relative.StartsWith("bin" + Path.DirectorySeparatorChar)) continue;
            if (relative.StartsWith("Resources" + Path.DirectorySeparatorChar)) continue;      // the dictionaries themselves
            bool xaml = path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
            if (!xaml && !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;

            int number = 0;
            foreach (var raw in File.ReadLines(path))
            {
                number++;
                if (raw.Contains("i18n-ok", StringComparison.Ordinal)) continue;
                bool hit;
                if (xaml)
                    hit = XamlText.Matches(raw).Any(m => German.IsMatch(m.Groups[1].Value));
                else
                {
                    string trimmed = raw.TrimStart();
                    if (trimmed.StartsWith("//") || trimmed.StartsWith("*") || raw.Contains("Logger.")) continue;
                    string code = raw;
                    int cut = code.IndexOf(" // ", StringComparison.Ordinal);
                    if (cut >= 0 && code[..cut].Count(c => c == '"') % 2 == 0) code = code[..cut];
                    hit = Literal.Matches(code).Any(m => German.IsMatch(m.Groups[1].Value));
                }
                if (hit) hits.Add($"{relative}({number}): {raw.Trim()}");
            }
        }
        return hits;
    }

    [Fact]
    public void No_german_text_is_written_into_a_window_or_into_code()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);

        var hits = Scan(Path.Combine(dir!.FullName, "MeshhessenClient"));
        Assert.True(hits.Count == 0,
            $"{hits.Count} German text(s) in the sources. Put the text into both string dictionaries and use its key " +
            "({DynamicResource StrKey} in XAML, Loc(\"StrKey\") in code), or mark the line 'i18n-ok' with a reason:\n" +
            string.Join("\n", hits.Take(40)));
    }

    [Fact]
    public void The_scan_knows_a_german_text_when_it_sees_one()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mh_txtscan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "Resources"));
        try
        {
            File.WriteAllLines(Path.Combine(dir, "A.xaml"), new[]
            {
                "<TextBlock Text=\"Verbindung prüfen\"/>",                              // hit
                "<Button ToolTip=\"Löscht die Auswahl\"/>",                             // hit
                "<TextBlock Text=\"{DynamicResource StrCheckConnection}\"/>",
                "<TextBlock Text=\"LONG_FAST\"/>",
                "<Border Tag=\"für später\"/>",                                         // not a text property
            });
            File.WriteAllLines(Path.Combine(dir, "B.cs"), new[]
            {
                "MessageBox.Show(\"Datei nicht gefunden – bitte prüfen\");",            // hit
                "Title = \"Übersicht\";",                                               // hit
                "Logger.Info(\"Gerät gefunden\");",
                "// status.Text = \"Gerät gefunden\";",
                "status.Text = Loc(\"StrDeviceFound\");",
                "var folded = raw.Replace(\"ä\", \"ae\");   // i18n-ok: folds umlauts",
            });
            File.WriteAllText(Path.Combine(dir, "Resources", "Strings.de.xaml"), "<sys:String x:Key=\"A\">Größe</sys:String>");

            var hits = Scan(dir);
            Assert.Equal(2, hits.Count(h => h.StartsWith("A.xaml")));
            Assert.Equal(2, hits.Count(h => h.StartsWith("B.cs")));
            Assert.Equal(4, hits.Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* best effort */ } }
    }
}
