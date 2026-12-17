using System.Text.RegularExpressions;
using MeshhessenClient.Models;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The Settings tab shows one page per navigation entry. Markup and code-behind have to agree on the
/// page names, and every group has to sit on a page: a group outside all pages would be visible on
/// every page, a page without navigation entry would be unreachable.
/// </summary>
public class SettingsPagesTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static string SettingsTab()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot, "MeshhessenClient", "MainWindow.xaml"));
        int start = xaml.IndexOf("<TabItem x:Name=\"TabItemSettings\"", StringComparison.Ordinal);
        int end = xaml.IndexOf("<!-- Info Tab -->", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        return xaml[start..end];
    }

    [Fact]
    public void EveryNavigationEntryHasItsPage_AndTheOtherWayRound()
    {
        var tab = SettingsTab();
        var navTags = Regex.Matches(tab, "<ListBoxItem Tag=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToList();
        var pages = Regex.Matches(tab, "x:Name=\"SettingsPage(\\w+)\"").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(7, navTags.Count);
        Assert.Equal(navTags, pages);

        var code = File.ReadAllText(Path.Combine(RepoRoot, "MeshhessenClient", "MainWindow.xaml.cs"));
        var codePages = Regex.Matches(code, "yield return \\(\"(\\w+)\",\\s+SettingsPage\\w+\\);").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(navTags, codePages);
    }

    [Fact]
    public void ExactlyOnePageIsVisibleAtStart()
    {
        var tab = SettingsTab();
        var pages = Regex.Matches(tab, "<StackPanel x:Name=\"SettingsPage\\w+\"[^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(7, pages.Count);
        Assert.Single(pages, p => !p.Contains("Visibility=\"Collapsed\""));
        Assert.DoesNotContain("Collapsed", pages[0]);
    }

    [Fact]
    public void EveryGroupOfTheSettingsColumnSitsOnAPage()
    {
        var tab = SettingsTab();
        int scroll = tab.IndexOf("x:Name=\"SettingsScrollViewer\"", StringComparison.Ordinal);
        int scrollEnd = tab.IndexOf("</ScrollViewer>", scroll, StringComparison.Ordinal);
        var column = tab[scroll..scrollEnd];

        // Walk the lines: a GroupBox may only open while a page panel is open.
        bool inPage = false;
        int groups = 0;
        foreach (var line in column.Split((char)10))
        {
            if (line.Contains("x:Name=\"SettingsPage")) inPage = true;
            else if (inPage && line.TrimEnd() == new string(' ', 28) + "</StackPanel>") inPage = false;
            else if (line.Contains("<GroupBox "))
            {
                Assert.True(inPage, "group outside a settings page: " + line.Trim());
                groups++;
            }
        }
        Assert.Equal(19, groups);
    }
}
