namespace MeshhessenClient.Models;

/// <summary>
/// Contains the full result of a traceroute response from the mesh.
/// </summary>
public class TracerouteResult
{
    public uint RequestId { get; set; }
    public uint DestinationNodeId { get; set; }
    public uint SourceNodeId { get; set; }
    public bool IsViaMqtt { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.Now;

    // Outbound route: list of node IDs from us to destination (excluding us, including dest)
    public List<uint> RouteForward { get; set; } = new();
    // SNR values for each forward hop (scaled by 4, so divide by 4 to get dB)
    public List<int> SnrTowards { get; set; } = new();

    // Return route: node IDs from destination back to us
    public List<uint> RouteBack { get; set; } = new();
    // SNR values for each return hop
    public List<int> SnrBack { get; set; } = new();

    /// <summary>True when a raw q4-scaled traceroute SNR means "no RF measurement":
    /// −128 is the firmware's explicit unknown-sentinel (inserted for hops that never
    /// recorded themselves), and 0 is what a relay appends when the packet reached it
    /// WITHOUT radio — rx_snr of an MQTT-downlinked or API-injected packet is 0, and
    /// the firmware passes it unfiltered (TraceRouteModule: appendMyIDandSNR(r, p.rx_snr)).
    /// A genuine 0.0 dB reading (|SNR| &lt; 0.125 dB before q4 rounding) is sacrificed —
    /// far rarer and far cheaper than treating an MQTT bridge as a real RF link.</summary>
    public static bool IsNonRfSnr(int snrScaled) => snrScaled <= -128 || snrScaled == 0;

    /// <summary>What a raw traceroute SNR says about HOW a segment was crossed. A missing radio reading
    /// is not proof of an MQTT bridge: the firmware writes −128 for every hop it knows nothing about
    /// (a relay that did not enter itself, an older firmware), and only a raw 0 looks like a reception
    /// without a radio. Proof needs the firmware's own word, and that exists for one segment only: the
    /// last one of the way back, into our node (<see cref="IsViaMqtt"/>).</summary>
    public static TraceSegmentKind SegmentKind(int snrScaled, bool reachedUsViaMqtt = false) =>
        reachedUsViaMqtt  ? TraceSegmentKind.MqttConfirmed
        : snrScaled <= -128 ? TraceSegmentKind.Unknown
        : snrScaled == 0    ? TraceSegmentKind.MqttSuspected
        : TraceSegmentKind.Rf;
}

/// <summary>How one segment of a traceroute was crossed, as far as the result can tell.</summary>
public enum TraceSegmentKind
{
    /// <summary>A radio measured it: there is an SNR.</summary>
    Rf,
    /// <summary>The firmware flagged the packet as received over MQTT (only knowable for the segment into our own node).</summary>
    MqttConfirmed,
    /// <summary>Raw SNR 0: looks like a reception without a radio (MQTT, UDP, API). A true 0.0 dB reading looks the same.</summary>
    MqttSuspected,
    /// <summary>−128: the firmware has no reading for this segment. Nothing is known about the transport.</summary>
    Unknown,
}
