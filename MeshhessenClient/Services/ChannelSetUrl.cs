using Google.Protobuf;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// The channel link every Meshtastic app reads: <c>https://meshtastic.org/e/#&lt;base64url of a ChannelSet&gt;</c>
/// and <c>https://meshtastic.org/e/?add=true#…</c> (apponly.proto; Android core/model/util/ChannelSet.kt).
/// The ChannelSet holds the channel settings, keys included, and optionally the LoRa config. An "add" link
/// never carries a LoRa config: it only appends channels.
/// </summary>
public static class ChannelSetUrl
{
    public const string Host = "meshtastic.org";
    public const string Prefix = "https://meshtastic.org/e/";

    /// <summary>What a link holds. <see cref="Add"/>: the link asks to append its channels.</summary>
    public sealed record Parsed(ChannelSet Set, bool Add);

    public enum Error { None, Empty, NotAChannelLink, BadBase64, BadProtobuf, NoChannels }

    /// <summary>The link for a channel set. With <paramref name="add"/> the LoRa config is left out, as
    /// the reference apps do (ChannelSet.getChannelUrl, shouldAdd).</summary>
    public static string Build(ChannelSet set, bool add)
    {
        var copy = set.Clone();
        if (add) copy.LoraConfig = null;
        string data = Convert.ToBase64String(copy.ToByteArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Prefix + (add ? "?add=true" : "") + "#" + data;
    }

    public static Error TryParse(string? text, out Parsed? parsed)
    {
        parsed = null;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return Error.Empty;

        int hash = text.IndexOf('#');
        if (hash < 0) return Error.NotAChannelLink;
        string front = text[..hash], fragment = text[(hash + 1)..];
        if (!Uri.TryCreate(front, UriKind.Absolute, out var uri)) return Error.NotAChannelLink;
        bool hostOk = uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase)
                   || uri.Host.Equals("www." + Host, StringComparison.OrdinalIgnoreCase);
        bool pathOk = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(s => s.Equals("e", StringComparison.OrdinalIgnoreCase));
        if (!hostOk || !pathOk || string.IsNullOrWhiteSpace(fragment)) return Error.NotAChannelLink;

        // Older Apple and web clients put "?add=true" behind the data, inside the fragment.
        string data = fragment, fragmentQuery = "";
        int q = fragment.IndexOf('?');
        if (q >= 0) { data = fragment[..q]; fragmentQuery = fragment[(q + 1)..]; }
        bool add = AddParameter(fragmentQuery) ?? AddParameter(uri.Query.TrimStart('?')) ?? false;

        byte[] bytes;
        try
        {
            string b64 = data.Trim().Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            bytes = Convert.FromBase64String(b64);
        }
        catch (FormatException) { return Error.BadBase64; }

        ChannelSet set;
        try { set = ChannelSet.Parser.ParseFrom(bytes); }
        catch (InvalidProtocolBufferException) { return Error.BadProtobuf; }
        if (set.Settings.Count == 0) return Error.NoChannels;

        if (add) set.LoraConfig = null;
        parsed = new Parsed(set, add);
        return Error.None;
    }

    /// <summary>The value of "add" in a query string, or null when the query has no such parameter.
    /// A bare "add" counts as true.</summary>
    private static bool? AddParameter(string query)
    {
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string key = eq < 0 ? part : part[..eq];
            if (!key.Equals("add", StringComparison.OrdinalIgnoreCase)) continue;
            return eq < 0 || part[(eq + 1)..].Equals("true", StringComparison.OrdinalIgnoreCase);
        }
        return null;
    }
}
