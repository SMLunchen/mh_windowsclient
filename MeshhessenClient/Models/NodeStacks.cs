namespace MeshhessenClient.Models;

/// <summary>
/// Several nodes on exactly the same spot of the map. That is the rule, not the exception: a node
/// publishes its position with reduced precision, the firmware cuts the low bits off and puts the
/// node into the middle of the grid cell, so every node of one cell (2.9 km wide at 13 bits)
/// reports the same coordinates. Drawn one over the other only the last one was visible and
/// reachable (issue #128). The maps draw one pin for the spot, with the number of the others in
/// its label, and a click lists them all.
/// </summary>
public static class NodeStacks
{
    /// <summary>A spot on the map, to about a metre. Positions cut to the same grid cell are bit-identical
    /// and always fall into the same place; nodes that merely stand close to each other do not.</summary>
    public readonly record struct Place(long Lat, long Lon);

    public static Place PlaceOf(double latitude, double longitude)
        => new((long)Math.Round(latitude * 1e5), (long)Math.Round(longitude * 1e5));

    /// <summary>What a pin says: the node on top, and how many more are under it.</summary>
    public static string Label(string top, int count) => count > 1 ? $"{top} +{count - 1}" : top;

    /// <summary>The label of a node's pin: short name (or id), with the user's note.</summary>
    public static string PinLabel(NodeInfo n)
        => (string.IsNullOrEmpty(n.ShortName) ? n.Id : n.ShortName) + (string.IsNullOrEmpty(n.Note) ? "" : $" ({n.Note})");

    /// <summary>The nodes of one spot in the order they are listed: the one heard last first (it gives the
    /// pin its colour and name), nodes never heard at the end, the node number as a fixed tie-break.</summary>
    public static List<NodeInfo> Ordered(IEnumerable<NodeInfo> stack)
        => stack.OrderByDescending(n => n.LastSeenDateTime ?? DateTime.MinValue).ThenBy(n => n.NodeId).ToList();

    /// <summary>All nodes with a position, grouped by spot; each group ordered as in <see cref="Ordered"/>,
    /// the groups in the order their first node came.</summary>
    public static List<List<NodeInfo>> Group(IEnumerable<NodeInfo> nodes) => Group(nodes, n => n);

    /// <summary>The same for anything that belongs to a node (a reading, a box): grouped by the spot of its
    /// node, each group in the order of <see cref="Ordered"/>.</summary>
    public static List<List<T>> Group<T>(IEnumerable<T> items, Func<T, NodeInfo> node)
    {
        var order = new List<Place>();
        var byPlace = new Dictionary<Place, List<T>>();
        foreach (var item in items)
        {
            var n = node(item);
            if (!n.Latitude.HasValue || !n.Longitude.HasValue) continue;
            var place = PlaceOf(n.Latitude.Value, n.Longitude.Value);
            if (!byPlace.TryGetValue(place, out var list)) { byPlace[place] = list = new List<T>(); order.Add(place); }
            list.Add(item);
        }
        return order.Select(p => byPlace[p]
            .OrderByDescending(i => node(i).LastSeenDateTime ?? DateTime.MinValue).ThenBy(i => node(i).NodeId).ToList()).ToList();
    }

    /// <summary>How many nodes a value box on the map spells out; the rest is one line "+2 more".
    /// A grid cell in a town can hold a dozen sensors, and the box must not cover the map.</summary>
    public const int MaxBoxSections = 3;

    /// <summary>The value box of one spot as plain text (raster map): every node with its title, its lines
    /// and its time, an empty line between two nodes, and the note about the ones left out.</summary>
    public static string BoxText(IReadOnlyList<MapBoxSection> sections, string? more)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < sections.Count; i++)
        {
            if (i > 0) sb.Append("\n\n");
            sb.Append(sections[i].Title);
            foreach (var line in sections[i].Lines) sb.Append('\n').Append(line);
            if (!string.IsNullOrEmpty(sections[i].Time)) sb.Append('\n').Append(sections[i].Time);
        }
        if (!string.IsNullOrEmpty(more)) sb.Append("\n\n").Append(more);
        return sb.ToString();
    }

    /// <summary>The nodes that share the spot of <paramref name="node"/>, itself included.</summary>
    public static List<NodeInfo> At(NodeInfo node, IEnumerable<NodeInfo> nodes)
    {
        if (!node.Latitude.HasValue || !node.Longitude.HasValue) return new List<NodeInfo> { node };
        var place = PlaceOf(node.Latitude.Value, node.Longitude.Value);
        var stack = nodes.Where(n => n.Latitude.HasValue && n.Longitude.HasValue
                                  && PlaceOf(n.Latitude!.Value, n.Longitude!.Value) == place).ToList();
        if (!stack.Any(n => n.NodeId == node.NodeId)) stack.Add(node);
        return Ordered(stack);
    }
}

/// <summary>One node's part of a value box on the map: its name, its readings, when they were taken.</summary>
public sealed record MapBoxSection(string Title, IReadOnlyList<string> Lines, string Time);
