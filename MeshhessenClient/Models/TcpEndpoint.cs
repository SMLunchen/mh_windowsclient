namespace MeshhessenClient.Models;

/// <summary>A network node the client can connect to: host or IP, API port and an optional display name
/// (the alias of a favourite, or the node name learned while connected).</summary>
public sealed record TcpEndpoint(string Host, int Port, string Name = "")
{
    public const int DefaultPort = 4403;

    /// <summary>"host:port"; an IPv6 literal is bracketed.</summary>
    public string Address => Host.Contains(':') ? $"[{Host}]:{Port}" : $"{Host}:{Port}";

    public bool SameAddress(TcpEndpoint other) =>
        Port == other.Port && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>One settings line: "host:port|name". The name comes last, so it may contain any character.</summary>
    public string Serialize() => $"{Address}|{Name}";

    public static TcpEndpoint? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        int bar = line.IndexOf('|');
        var address = bar < 0 ? line : line[..bar];
        var name = bar < 0 ? string.Empty : line[(bar + 1)..].Trim();
        return TryParseAddress(address, out var host, out var port) ? new TcpEndpoint(host, port, name) : null;
    }

    /// <summary>Accepts "host", "host:port", "[v6]", "[v6]:port" and a bare IPv6 literal. A missing port is the
    /// Meshtastic API default.</summary>
    public static bool TryParseAddress(string? text, out string host, out int port)
    {
        host = string.Empty;
        port = DefaultPort;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();

        if (t.StartsWith('['))
        {
            int close = t.IndexOf(']');
            if (close < 2) return false;
            host = t[1..close];
            var rest = t[(close + 1)..];
            if (rest.Length == 0) return true;
            return rest[0] == ':' && TryPort(rest[1..], out port);
        }

        int first = t.IndexOf(':');
        if (first < 0 || first != t.LastIndexOf(':'))
        {
            host = t;            // plain host, or a bare IPv6 literal (several colons)
            return true;
        }
        host = t[..first];
        return host.Length > 0 && TryPort(t[(first + 1)..], out port);
    }

    private static bool TryPort(string text, out int port) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port)
        && port is > 0 and <= 65535;
}

public enum TcpHostKind { Favorite, Recent, Discovered }

/// <summary>One entry of the host box. <see cref="ToString"/> is the host, so picking an entry leaves a plain
/// address in the editable field.</summary>
public sealed record TcpHostChoice(string Host, int Port, string Label, TcpHostKind Kind)
{
    public override string ToString() => Host;
}

public static class TcpEndpointLists
{
    public const int MaxRecent = 8;

    /// <summary>Puts an address at the top of the recently used list. A name already known for the address
    /// is kept when the new entry brings none.</summary>
    public static void Remember(List<TcpEndpoint> recent, TcpEndpoint endpoint)
    {
        var known = recent.FirstOrDefault(e => e.SameAddress(endpoint));
        if (known != null)
        {
            recent.Remove(known);
            if (string.IsNullOrEmpty(endpoint.Name)) endpoint = endpoint with { Name = known.Name };
        }
        recent.Insert(0, endpoint);
        if (recent.Count > MaxRecent) recent.RemoveRange(MaxRecent, recent.Count - MaxRecent);
    }

    /// <summary>Adds a favourite or renames the one with the same address; the list stays sorted by name.</summary>
    public static void SetFavorite(List<TcpEndpoint> favorites, TcpEndpoint endpoint)
    {
        favorites.RemoveAll(e => e.SameAddress(endpoint));
        favorites.Add(endpoint);
        favorites.Sort((a, b) => string.Compare(DisplayName(a), DisplayName(b), StringComparison.CurrentCultureIgnoreCase));
    }

    public static bool RemoveFavorite(List<TcpEndpoint> favorites, TcpEndpoint endpoint) =>
        favorites.RemoveAll(e => e.SameAddress(endpoint)) > 0;

    private static string DisplayName(TcpEndpoint e) => string.IsNullOrEmpty(e.Name) ? e.Host : e.Name;

    /// <summary>The host box: favourites, then recent addresses that are no favourite, then nodes found on the
    /// network that are neither.</summary>
    public static List<TcpHostChoice> BuildChoices(IEnumerable<TcpEndpoint> favorites, IEnumerable<TcpEndpoint> recent,
        IEnumerable<TcpEndpoint> discovered)
    {
        var choices = new List<TcpHostChoice>();
        var seen = new List<TcpEndpoint>();

        void Add(IEnumerable<TcpEndpoint> source, TcpHostKind kind, string glyph)
        {
            foreach (var e in source)
            {
                if (seen.Any(s => s.SameAddress(e))) continue;
                seen.Add(e);
                var label = string.IsNullOrEmpty(e.Name) ? $"{glyph} {e.Address}" : $"{glyph} {e.Name}  ·  {e.Address}";
                choices.Add(new TcpHostChoice(e.Host, e.Port, label, kind));
            }
        }

        Add(favorites, TcpHostKind.Favorite, "★");
        Add(recent, TcpHostKind.Recent, "🕘");
        Add(discovered, TcpHostKind.Discovered, "🔍");
        return choices;
    }
}
