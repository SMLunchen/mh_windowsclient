using Meshtastic.Protobufs;

namespace MeshhessenClient.Models;

/// <summary>
/// Plain-language reasons for a routing NAK (Routing.Error), resolved from the string dictionaries so the
/// chat tooltip, the DM window and the remote-admin dialogs say the same thing. The enum name stays visible
/// next to the text: it is what users paste into bug reports and what the firmware log prints.
/// </summary>
public static class RoutingErrorText
{
    /// <summary>Resource key of the hint for <paramref name="error"/>, e.g. StrNakPkiUnknownPubkey.</summary>
    public static string Key(Routing.Types.Error error) => "StrNak" + error;

    /// <summary>Wire-style name as the firmware prints it (MAX_RETRANSMIT), for the bracketed suffix.</summary>
    public static string WireName(Routing.Types.Error error) =>
        string.Concat(error.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + c : c.ToString())).ToUpperInvariant();

    /// <summary>Localized hint, or an empty string when the dictionaries hold none for this error
    /// (a value newer firmware introduced) — callers then fall back to the bare name.</summary>
    public static string Hint(Routing.Types.Error error)
    {
        if (error == Routing.Types.Error.None) return string.Empty;
        return System.Windows.Application.Current?.TryFindResource(Key(error)) as string ?? string.Empty;
    }

    /// <summary>"hint [NAME]" — or just "[NAME]" without a hint.</summary>
    public static string Describe(Routing.Types.Error error)
    {
        if (error == Routing.Types.Error.None) return string.Empty;
        var hint = Hint(error);
        return hint.Length > 0 ? $"{hint} [{WireName(error)}]" : $"[{WireName(error)}]";
    }
}
