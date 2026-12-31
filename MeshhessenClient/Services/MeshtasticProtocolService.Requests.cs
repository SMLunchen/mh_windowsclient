using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

// Small rules about requests: which traceroute packet is an answer, and which channel reaches a node the
// client has not heard itself yet.
public partial class MeshtasticProtocolService
{
    /// <summary>
    /// Is this TRACEROUTE_APP packet the answer to a trace, as opposed to a trace somebody else runs
    /// towards our node? The firmware builds the answer as the reply to the request packet, so it carries
    /// the request's id in <c>Data.request_id</c>; a request never has one (TraceRouteModule.cpp tells the
    /// two apart by exactly this field). The firmware hands both to the client. A request is not a result:
    /// its route is the way TO us, measured in the other direction, and filing it as "our trace to the
    /// sender" wrote links with observer and neighbour swapped.
    /// </summary>
    public static bool IsTracerouteReply(Data data) => data.RequestId != 0;

    /// <summary>Channel index the device's node database last heard this node on (NodeInfo.channel), 0 when
    /// unknown. Used for a request to a node this session has not decoded a packet from.</summary>
    private uint NodeDbChannelOf(uint nodeId)
    {
        lock (_dataLock)
            return _knownNodes.TryGetValue(nodeId, out var node) && node.DeviceChannel is uint ch && ch <= 7 ? ch : 0;
    }
}
