namespace MeshhessenClient.Models;

/// <summary>
/// Contains the full result of a traceroute response from the mesh.
/// </summary>
public class TracerouteResult
{
    public uint RequestId { get; set; }
    public uint DestinationNodeId { get; set; }
    public uint SourceNodeId { get; set; }
    /// <summary>MeshPacket.via_mqtt of the reply: it passed MQTT SOMEWHERE along its way. It may still
    /// have reached our node by radio, so this alone proves nothing about the last segment.</summary>
    public bool IsViaMqtt { get; set; }
    /// <summary>How the reply arrived at our own node (MeshPacket.transport_mechanism, firmware 2.7.5
    /// and newer; Unknown on older firmware). Only <see cref="RelayBearer.Mqtt"/> proves that the last
    /// segment of the way back was MQTT.</summary>
    public RelayBearer ArrivalBearer { get; set; } = RelayBearer.Unknown;
    public bool ArrivedViaMqtt => ArrivalBearer == RelayBearer.Mqtt;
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
    /// last one of the way back, into our node (<see cref="ArrivedViaMqtt"/>, the transport the packet
    /// arrived over; via_mqtt would also be set when the reply was bridged earlier and came in by radio).</summary>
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
