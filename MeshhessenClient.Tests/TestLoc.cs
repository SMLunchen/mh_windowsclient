namespace MeshhessenClient.Tests;

/// <summary>
/// Texts under test go through the WPF string resources. Whether the shared Application (and with it a
/// string dictionary) exists depends on which other test class ran first, and it can come into being
/// BETWEEN producing a text and checking it. A check that resolves the key a second time therefore
/// races. These helpers accept both forms: the bare key (no Application at the time the text was
/// produced) and the resolved resource.
/// </summary>
internal static class TestLoc
{
    private static string? Resolved(string key) =>
        System.Windows.Application.Current?.TryFindResource(key) as string;

    /// <summary>The resource text up to its first placeholder.</summary>
    private static string Head(string text)
    {
        int brace = text.IndexOf('{');
        return (brace > 0 ? text[..brace] : text).Trim();
    }

    /// <summary>True when <paramref name="text"/> carries the resource: as its key or as its text.</summary>
    public static bool Has(string text, string key) =>
        text.Contains(key) || (Resolved(key) is string r && text.Contains(Head(r)));
}
