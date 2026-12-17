using System.Text.RegularExpressions;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The version number has one source, the project file. The website and the two handbook start pages
/// name the version they describe; edited by hand they drifted apart (the website said 1.6.4.7 while
/// the handbook said 1.7.4.1, review of 2026-12-17). <c>python tools/sync_version.py</c> writes the
/// project version into them; this test fails the build when that run was forgotten, and the release
/// job needs the tests.
/// </summary>
public class VersionConsistencyTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { RepoRoot }.Concat(parts).ToArray()));

    private static string ProjectVersion()
    {
        var m = Regex.Match(Read("MeshhessenClient", "MeshhessenClient.csproj"), "<Version>([0-9.]+)</Version>");
        Assert.True(m.Success, "no <Version> in the project file");
        return m.Groups[1].Value;
    }

    [Fact]
    public void AssemblyAndFileVersion_MatchTheVersion()
    {
        string csproj = Read("MeshhessenClient", "MeshhessenClient.csproj");
        string version = ProjectVersion();
        Assert.Contains($"<AssemblyVersion>{version}</AssemblyVersion>", csproj);
        Assert.Contains($"<FileVersion>{version}</FileVersion>", csproj);
    }

    [Fact]
    public void Website_NamesTheProjectVersion()
    {
        string html = Read("docs", "index.html");
        string version = ProjectVersion();
        var software = Regex.Match(html, "\"softwareVersion\": *\"([0-9.]+)\"");
        Assert.True(software.Success, "softwareVersion missing in docs/index.html");
        Assert.True(version == software.Groups[1].Value,
            $"docs/index.html softwareVersion is {software.Groups[1].Value}, project is {version}: run python tools/sync_version.py");

        var badges = Regex.Matches(html, "<span class=\"vbadge\">v([0-9.]+)</span>");
        Assert.Equal(2, badges.Count);      // German and English block
        Assert.All(badges, b => Assert.True(version == b.Groups[1].Value,
            $"docs/index.html badge says {b.Groups[1].Value}, project is {version}: run python tools/sync_version.py"));
    }

    [Theory]
    [InlineData("docs", "index.md")]
    [InlineData("docs", "en", "index.md")]
    public void HandbookStartPage_NamesTheProjectVersion(params string[] path)
    {
        var m = Regex.Match(Read(path), "Meshhessen Client v([0-9.]+)");
        Assert.True(m.Success, "no version on " + string.Join("/", path));
        Assert.True(ProjectVersion() == m.Groups[1].Value,
            $"{string.Join("/", path)} says {m.Groups[1].Value}, project is {ProjectVersion()}: run python tools/sync_version.py");
    }

    [Fact]
    public void Changelog_HasASectionForTheProjectVersion()
    {
        Assert.Contains($"## [{ProjectVersion()}]", Read("CHANGELOG.md"));
    }
}
