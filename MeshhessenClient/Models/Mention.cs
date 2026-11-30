using System.Text.RegularExpressions;

namespace MeshhessenClient.Models;

/// <summary>@mentions (#93). Wire format shared with the Android app (meshtastic/design#21): <c>@</c> followed by
/// the node's hex user id, e.g. <c>@!ffccee11</c> — the id, not the name, so every client recognises it the
/// same way; the apps render it as the node's name. The 8-hex run plus the negative lookahead reject a partial
/// match against a longer id.</summary>
public static partial class Mention
{
    public static readonly Regex Token = new(@"@(![0-9a-fA-F]{8})(?![0-9a-fA-F])", RegexOptions.Compiled);

    public static string Format(uint nodeId) => $"@!{nodeId:x8}";

    public static bool TryParseId(string token, out uint nodeId)
    {
        nodeId = 0;
        if (string.IsNullOrEmpty(token)) return false;
        var hex = token.StartsWith('!') ? token[1..] : token;
        return hex.Length == 8 && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out nodeId);
    }

    /// <summary>True when <paramref name="text"/> @mentions <paramref name="nodeId"/> (case-insensitive, token boundary honoured).</summary>
    public static bool MentionsNode(string? text, uint nodeId)
    {
        if (nodeId == 0 || string.IsNullOrEmpty(text)) return false;
        foreach (Match m in Token.Matches(text))
            if (TryParseId(m.Groups[1].Value, out var id) && id == nodeId) return true;
        return false;
    }

    /// <summary>The "@…" token being typed at <paramref name="caret"/>: start index of the '@' and the text after
    /// it, or null when the caret is not inside such a token (the '@' must start the text or follow whitespace).</summary>
    public static (int Start, string Query)? TokenAtCaret(string? text, int caret)
    {
        if (string.IsNullOrEmpty(text) || caret <= 0 || caret > text.Length) return null;
        int i = caret - 1;
        while (i >= 0 && !char.IsWhiteSpace(text[i]) && text[i] != '@') i--;
        if (i < 0 || text[i] != '@') return null;
        if (i > 0 && !char.IsWhiteSpace(text[i - 1])) return null;
        return (i, text[(i + 1)..caret]);
    }

    /// <summary>Nodes matching the typed <paramref name="query"/> (prefix of short name, prefix of a word of the
    /// long name, or prefix of the hex id); an empty query lists everything. Most recently heard first.</summary>
    public static IEnumerable<NodeInfo> Candidates(IEnumerable<NodeInfo> nodes, string query, uint myNodeId, int max = 8)
    {
        var q = (query ?? string.Empty).Trim().TrimStart('!');
        bool Matches(NodeInfo n)
        {
            if (q.Length == 0) return true;
            if (n.ShortName.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return true;
            if (n.NodeId.ToString("x8").StartsWith(q, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var word in (n.LongName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (word.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return true;
            return n.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase);
        }
        return nodes.Where(n => n.NodeId != myNodeId && n.NodeId != 0 && Matches(n))
                    .OrderByDescending(n => n.LastSeenDateTime ?? DateTime.MinValue)
                    .Take(max);
    }
}
