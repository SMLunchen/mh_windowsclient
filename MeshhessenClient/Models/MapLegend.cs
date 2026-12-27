// What the legend of the map says. One description, two drawings: a WPF panel on the raster map and an
// HTML panel inside the page of the vector map (WPF cannot draw over the vector map).
using System.Windows.Media;
using MeshhessenClient.Services;

namespace MeshhessenClient.Models;

public enum LegendRowKind
{
    Line,       // a sample of a line: Color, Dash
    Pin,        // a node pin: Color = fill, Ring = outline
    Dot,        // a small filled dot: Color
    Gradient,   // a colour scale: Stops, with Left / Middle / Right below it
    Sample,     // a label as it stands on the map: Sample
}

/// <summary>One line of the legend. Colours are "#RRGGBB" texts, so both drawings can use them.</summary>
public sealed record LegendRow(
    LegendRowKind Kind,
    string Text,
    string? Color = null,
    double[]? Dash = null,
    string? Ring = null,
    IReadOnlyList<string>? Stops = null,
    string? Left = null,
    string? Middle = null,
    string? Right = null,
    string? Sample = null);

public sealed record LegendSection(string? Title, IReadOnlyList<LegendRow> Rows, string? Hint = null);

/// <summary>What is on the map right now, as far as the legend depends on it.</summary>
public sealed record MapLegendState(
    bool NeighborLines,
    bool NeighborByAge,
    bool EnvironmentData,
    IReadOnlyList<(string Color, string Name)> Traceroutes);

public sealed record MapLegendModel(string Title, IReadOnlyList<LegendSection> Sections)
{
    /// <summary>
    /// The legend for a state of the map. It explains and has nothing to switch. A section appears only
    /// while the thing it explains is on the map: the green ring while environment data is shown, the scale
    /// of the neighbour lines while they are drawn, the colours of the traceroutes while some are loaded.
    /// The pictograms of an extra layer of the vector map are added by the map page itself, which has
    /// the pictures.
    /// </summary>
    public static MapLegendModel Build(MapLegendState state, Func<string, string> loc)
    {
        static string Hex(Color c) => DataColors.Hex(c);
        var sections = new List<LegendSection>();

        // ── Nodes ──
        var nodes = new List<LegendRow>
        {
            new(LegendRowKind.Pin, loc("StrLegendNode"), Hex(DataColors.MapPinDefault), Ring: Hex(DataColors.MapPinOutline)),
        };
        if (state.EnvironmentData)
            nodes.Add(new(LegendRowKind.Pin, loc("StrLegendNodeEnv"), Hex(DataColors.MapPinDefault), Ring: Hex(DataColors.MapPinEnvOutline)));
        nodes.Add(new(LegendRowKind.Pin, loc("StrLegendOwnPosition"), Hex(DataColors.MapOwnPosition), Ring: Hex(DataColors.MapPinOutline)));
        nodes.Add(new(LegendRowKind.Sample, loc("StrLegendNodeStack"), Sample: NodeStacks.Label("ABC", 3)));
        sections.Add(new LegendSection(loc("StrLegendNodes"), nodes));

        // ── Lines of a traceroute ──
        sections.Add(new LegendSection(loc("StrLegendTraceLines"), new[]
        {
            new LegendRow(LegendRowKind.Line, loc("StrLegendNormalHop"), DataColors.ScaleNone),
            new LegendRow(LegendRowKind.Line, loc("StrLegendMqttHop"), Hex(DataColors.TraceMqttHop), Dash: new[] { 3.0, 2.0 }),
            new LegendRow(LegendRowKind.Line, loc("StrLegendUnknownHop"), Hex(DataColors.TraceUnknownHop), Dash: new[] { 4.0, 3.0 }),
        }, loc("StrLegendSnrHint")));

        // ── Neighbour lines, while they are drawn ──
        if (state.NeighborLines)
            sections.Add(new LegendSection(loc("StrMapSecNeighbors"), new[]
            {
                state.NeighborByAge
                    ? new LegendRow(LegendRowKind.Gradient, loc("StrNeighborColorAge"),
                        Stops: new[] { Hex(DataColors.NeighborAgeFresh), Hex(DataColors.NeighborAgeOld) },
                        Left: loc("StrNeighborAgeNow"), Right: "24 h")
                    : new LegendRow(LegendRowKind.Gradient, loc("StrNeighborColorSnr"),
                        Stops: new[] { Hex(DataColors.NeighborSnrBad), Hex(DataColors.NeighborSnrMiddle), Hex(DataColors.NeighborSnrGood) },
                        Left: "−20 dB", Middle: "0", Right: "+10 dB"),
            }));

        // ── Traceroutes on the map ──
        if (state.Traceroutes.Count > 0)
            sections.Add(new LegendSection(loc("StrMapTracerouteBtn"),
                state.Traceroutes.Select(t => new LegendRow(LegendRowKind.Dot, t.Name, t.Color)).ToList()));

        return new MapLegendModel(loc("StrLegendTitle"), sections);
    }
}
