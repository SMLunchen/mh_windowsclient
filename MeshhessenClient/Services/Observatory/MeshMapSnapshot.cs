using System.Text.Json;

namespace MeshhessenClient.Services.Observatory;

public sealed record MapNode(uint Id, string LongName, string ShortName, string Role, string HwModel,
    double Lat, double Lon, int? PrecisionBits, DateTime? LastPositionUtc, bool IsGateway = false);

/// <summary><paramref name="Observer"/> heard <paramref name="Neighbor"/>. <paramref name="Kind"/> is the
/// map's source tag: "ni" NeighborInfo, "tr" traceroute hop, "gw" zero-hop reception at a gateway.</summary>
public sealed record MapLink(uint Observer, uint Neighbor, float? Snr, int? Rssi, string Kind, DateTime UpdatedUtc);

/// <summary>
/// One download of the community map's node file (meshmap, <c>nodes.json</c>): an object keyed by the
/// decimal node number; per node the names, role, position in 1e-7 degrees with its precision bits, and
/// <c>neighbors</c> = the nodes THIS node heard, with SNR, source tag and time.
/// The file comes from a server, so nothing in it is trusted: every entry is range-checked, anything
/// malformed is skipped, and the sizes are capped.
/// </summary>
public sealed class MeshMapSnapshot
{
    public const int MaxNodes = 20_000;
    public const int MaxNeighboursPerNode = 200;
    public const int MaxTextLength = 80;

    public List<MapNode> Nodes { get; } = new();
    public List<MapLink> Links { get; } = new();
    /// <summary>Entries that were left out because they did not pass the checks.</summary>
    public int Skipped { get; private set; }

    public static MeshMapSnapshot Parse(ReadOnlySpan<byte> json, DateTime nowUtc)
    {
        var snap = new MeshMapSnapshot();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 16 }); }
        catch (JsonException ex) { throw new FormatException("node file is not valid JSON: " + ex.Message); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new FormatException("node file: an object keyed by node number was expected");

            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                if (snap.Nodes.Count >= MaxNodes) { snap.Skipped++; continue; }
                if (!TryNodeId(entry.Name, out uint id) || entry.Value.ValueKind != JsonValueKind.Object) { snap.Skipped++; continue; }
                var v = entry.Value;

                if (Int(v, "latitude") is long latI && Int(v, "longitude") is long lonI)
                {
                    double lat = latI / 1e7, lon = lonI / 1e7;
                    if (MeshGraph.IsUsablePosition(lat, lon))
                    {
                        int? bits = Int(v, "precision") is long p && p is > 0 and <= 32 ? (int)p : null;
                        snap.Nodes.Add(new MapNode(id, Text(v, "longName"), Text(v, "shortName"), Text(v, "role"), Text(v, "hwModel"),
                            lat, lon, bits, Time(Int(v, "lastPosition"), nowUtc),
                            IsGateway: Time(Int(v, "lastMapReport"), nowUtc) != null));     // only gateways send map reports
                    }
                    else snap.Skipped++;
                }

                if (!v.TryGetProperty("neighbors", out var nbs) || nbs.ValueKind != JsonValueKind.Object) continue;
                int taken = 0;
                foreach (var nb in nbs.EnumerateObject())
                {
                    if (taken >= MaxNeighboursPerNode) { snap.Skipped++; continue; }
                    if (!TryNodeId(nb.Name, out uint other) || other == id || nb.Value.ValueKind != JsonValueKind.Object) { snap.Skipped++; continue; }
                    string kind = Text(nb.Value, "src");
                    var updated = Time(Int(nb.Value, "updated"), nowUtc);
                    if (kind is not ("ni" or "tr" or "gw") || updated == null) { snap.Skipped++; continue; }
                    float? snr = Number(nb.Value, "snr") is double s && s is >= -40 and <= 40 && s != 0 ? (float)s : null;
                    int? rssi = Int(nb.Value, "rssi") is long r && r is >= -150 and < 0 ? (int)r : null;
                    snap.Links.Add(new MapLink(id, other, snr, rssi, kind, updated.Value));
                    taken++;
                }
            }
        }
        return snap;
    }

    /// <summary>Answer of the map's antenna endpoint (<c>/api/nodes/!hex/antenna</c>):
    /// <c>{"antenna":{"type","gain","gain_dbi","height_m","placement","beam_angle","orientation"}}</c>.
    /// The gain is a free text for gateways ("5 dBi") and also a number for nodes their owners entered
    /// (<c>gain_dbi</c>). The direction of a directional antenna comes as a compass shorthand ("ne"),
    /// as degrees or as a word; it is stored as degrees. Null when the answer holds no usable antenna.
    /// Values out of range are dropped, texts cleaned.</summary>
    public static NodeAntenna? ParseAntenna(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("antenna", out var a) || a.ValueKind != JsonValueKind.Object) return null;
            return AntennaFrom(a);
        }
        catch (JsonException) { return null; }
    }

    public const int MaxAntennasListed = 20_000;

    /// <summary>Answer of the map's list endpoint (<c>/api/antennas</c>): every antenna on record in one
    /// answer, <c>{"antennas":[{"node_id":"!hex","antenna":{…}}]}</c>, the entries in the form of the
    /// single request. Null when the answer is not such a list; entries that do not pass the checks are
    /// left out.</summary>
    public static Dictionary<uint, NodeAntenna>? ParseAntennaList(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("antennas", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            var result = new Dictionary<uint, NodeAntenna>();
            foreach (var entry in list.EnumerateArray())
            {
                if (result.Count >= MaxAntennasListed) break;
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("antenna", out var a) || a.ValueKind != JsonValueKind.Object) continue;
                string hex = Text(entry, "node_id").TrimStart('!');
                if (hex.Length is 0 or > 8 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint id)
                    || id == 0 || id == uint.MaxValue) continue;
                if (AntennaFrom(a) is { } antenna) result[id] = antenna;
            }
            return result;
        }
        catch (JsonException) { return null; }
    }

    private static NodeAntenna? AntennaFrom(JsonElement a)
    {
        {
            double? gain = Number(a, "gain_dbi") ?? Number(a, "gain") ?? LeadingNumber(Text(a, "gain"));
            double? beam = Number(a, "beam_angle") ?? LeadingNumber(Text(a, "beam_angle"));
            double? orientation = Number(a, "orientation") is double deg
                ? (double.IsInfinity(deg) ? (double?)null : ((deg % 360) + 360) % 360)
                : AntennaPattern.ParseOrientation(Text(a, "orientation"));
            var antenna = new NodeAntenna(
                Text(a, "type").ToLowerInvariant(),
                gain is >= -10 and <= 30 ? gain : null,
                Number(a, "height_m") is double h && h is >= 0 and <= 500 ? h : null,
                Text(a, "placement"),
                beam is > 0 and <= 360 ? beam : null,
                orientation);
            return antenna.IsEmpty ? null : antenna;
        }
    }

    /// <summary>"5.8 dBi" or "5,8" as a number; null when the text does not start with one.</summary>
    private static double? LeadingNumber(string text)
    {
        var digits = new string(text.TrimStart().TakeWhile(c => char.IsDigit(c) || c is '.' or ',' or '-').ToArray()).Replace(',', '.');
        return double.TryParse(digits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    private static bool TryNodeId(string key, out uint id) =>
        uint.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out id)
        && id != 0 && id != uint.MaxValue;

    private static long? Int(JsonElement o, string name) =>
        o.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out long v) ? v : null;

    private static double? Number(JsonElement o, string name) =>
        o.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out double v) && !double.IsNaN(v) ? v : null;

    private static string Text(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String) return string.Empty;
        string s = e.GetString() ?? string.Empty;
        // Names are shown in the window: no control characters, and not arbitrarily long.
        var clean = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > MaxTextLength ? clean[..MaxTextLength] : clean;
    }

    /// <summary>Unix seconds to UTC; null for nothing, for the far past and for the future (a server
    /// clock that runs ahead must not make a link look fresher than the moment of the download).</summary>
    private static DateTime? Time(long? unix, DateTime nowUtc)
    {
        if (unix is not long u || u < 1_500_000_000 || u > 4_000_000_000) return null;
        var t = DateTime.UnixEpoch.AddSeconds(u);
        return t > nowUtc.AddMinutes(10) ? null : t > nowUtc ? nowUtc : t;
    }
}
