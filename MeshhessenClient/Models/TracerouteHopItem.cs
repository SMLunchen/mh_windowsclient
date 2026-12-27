namespace MeshhessenClient.Models;

/// <summary>
/// Represents one hop in a traceroute result, displayed in TracerouteWindow.
/// </summary>
public class TracerouteHopItem
{
    public int HopIndex { get; set; }       // 0 = us, last = destination
    public string NodeId { get; set; } = string.Empty;
    public string NodeName { get; set; } = string.Empty;
    public string Distance { get; set; } = "?";
    public string SnrDisplay { get; set; } = "-";   // e.g. "12.5 dB", or "—" for a bridged segment
    public string RssiDisplay { get; set; } = "-";
    // How the link INTO this hop was crossed (TracerouteResult.SegmentKind). A missing radio reading
    // alone is not an MQTT bridge: −128 means "unknown", only a raw 0 points to a reception without
    // radio, and only the firmware's via_mqtt flag on the reply proves it — for the last segment.
    public TraceSegmentKind Segment { get; set; } = TraceSegmentKind.Rf;
    public bool IsMqttBridge => Segment is TraceSegmentKind.MqttConfirmed or TraceSegmentKind.MqttSuspected;
    public bool IsUnknownSegment => Segment == TraceSegmentKind.Unknown;
    /// <summary>SNR of the link into this hop in dB, null without a radio reading.</summary>
    public float? SnrDb { get; set; }
    /// <summary>The link into this hop has the smallest reserve of the whole traceroute: a path is as
    /// good as its weakest segment.</summary>
    public bool IsWeakest { get; set; }
    public bool HasPosition { get; set; } = false;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public bool IsSource { get; set; } = false;     // First hop (us)
    public bool IsDestination { get; set; } = false;
    public bool IsPositionKnown => HasPosition;

    // Icon for each hop row
    public string HopIcon
    {
        get
        {
            if (IsSource) return "📍";
            if (IsDestination) return "🎯";
            return "🔗";
        }
    }

    // Status badge text
    public string StatusBadge
    {
        get
        {
            if (Segment == TraceSegmentKind.MqttConfirmed) return "MQTT";
            if (Segment == TraceSegmentKind.MqttSuspected) return "MQTT?";
            if (!HasPosition) return "?";
            return string.Empty;
        }
    }
}
