using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>
/// Waypoint locks. A waypoint can be locked to a node (<c>Waypoint.locked_to</c>): only that node may change
/// or delete it. The client stored the field and honoured it nowhere: anyone could overwrite or delete a
/// locked waypoint here, and the client itself sent deletes for waypoints locked to somebody else. The rules
/// are those of the Android app (MeshDataHandlerImpl.handleWaypoint, WaypointLock.kt).
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>May <paramref name="nodeId"/> change or delete a waypoint with this lock? Unlocked (null or 0):
    /// anyone. Locked: only the node it is locked to.</summary>
    public static bool WaypointModifiableBy(uint? lockedTo, uint nodeId) =>
        lockedTo is null or 0 || (nodeId != 0 && lockedTo == nodeId);

    /// <summary>The stored copy of a waypoint when it still counts: an expired one binds nobody (as in the
    /// Android app, which only looks at active waypoints).</summary>
    private TelemetryDatabaseService.WaypointEntry? StoredActiveWaypoint(uint waypointId)
    {
        TelemetryDatabaseService.WaypointEntry? stored;
        try { stored = _db?.GetWaypoint(waypointId); }
        catch (Exception ex)
        {
            Logger.Error($"Waypoint lookup failed: {ex.Message}");
            return null;
        }
        if (stored?.Expire is uint expire && expire != 0 && expire <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return null;
        return stored;
    }

    /// <summary>
    /// Is a received waypoint packet (new, update or delete) from <paramref name="from"/> accepted? Two
    /// checks: the packet itself must not claim a lock for somebody else than its sender, and a stored,
    /// locked waypoint with that id is only changed by the node it is locked to. The second one is what stops
    /// a stranger from re-sending the id with the lock taken off, or with an expiry in the past.
    /// </summary>
    private bool AdmitWaypointPacket(Waypoint wp, uint from)
    {
        if (!WaypointModifiableBy(wp.LockedTo, from))
        {
            Logger.Warn($"Waypoint {wp.Id} from !{from:x8} dropped: it is locked to !{wp.LockedTo:x8}, not to its sender");
            return false;
        }
        var stored = StoredActiveWaypoint(wp.Id);
        if (stored != null && !WaypointModifiableBy(stored.LockedTo, from))
        {
            Logger.Warn($"Waypoint {wp.Id} from !{from:x8} dropped: the stored waypoint is locked to !{stored.LockedTo:x8}");
            return false;
        }
        return true;
    }

    /// <summary>May our own node change or delete this waypoint? False when it, or the stored copy with its
    /// id, is locked to another node: every receiver would drop our packet, so the change would only happen
    /// here. The window asks this before it offers "edit" or "delete".</summary>
    public bool CanModifyWaypoint(TelemetryDatabaseService.WaypointEntry waypoint)
    {
        if (!WaypointModifiableBy(waypoint.LockedTo, _myNodeId)) return false;
        var stored = StoredActiveWaypoint(waypoint.Id);
        return stored == null || WaypointModifiableBy(stored.LockedTo, _myNodeId);
    }

    /// <summary>Same question for a stored waypoint by id. An unknown id is free.</summary>
    public bool CanModifyWaypoint(uint waypointId)
    {
        var stored = StoredActiveWaypoint(waypointId);
        return stored == null || WaypointModifiableBy(stored.LockedTo, _myNodeId);
    }
}
