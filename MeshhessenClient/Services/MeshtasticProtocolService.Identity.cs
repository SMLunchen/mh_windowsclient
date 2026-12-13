using MeshhessenClient.Models;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;

namespace MeshhessenClient.Services;

/// <summary>A node moved to another node number; everything filed under <see cref="OldId"/> now belongs to
/// <see cref="NewId"/>. <see cref="ByKey"/>: recognised by its unchanged public key (the new number is the
/// key's CRC); otherwise it is our own device, followed by the local link / its hardware id.</summary>
public sealed record NodeRenumbered(uint OldId, uint NewId, string Name, bool IsOwnNode, bool ByKey);

/// <summary>
/// Node identity across number changes. Firmware 2.8 derives the node number from the public key
/// (<see cref="NodeIdentityRules"/>): the 2.7 → 2.8 upgrade, a factory reset and a new key all give a node a
/// new number. This part of the service recognises the move, re-files what is stored under the old number
/// (telemetry.db, key store, live node list) and keeps the old number from coming back as a ghost.
///
/// Other nodes: the same public key under a different number, where the NEW number is the key's CRC.
/// Our own device: a second my_info with another number in one session (the firmware re-announces itself),
/// or the same factory device id under another number than last time — that also covers a new key, where
/// nothing links the two numbers cryptographically.
/// </summary>
public partial class MeshtasticProtocolService
{
    /// <summary>Raised after a node's data was re-filed under its new number (may fire during the connect
    /// handshake). The UI moves what it owns: message databases, colours, notes, open conversations.</summary>
    public event EventHandler<NodeRenumbered>? NodeRenumbered;

    // old number → where it went; guarded by _dataLock
    private Dictionary<uint, TelemetryDatabaseService.NodeRenumber> _retiredNodes = new();

    private void LoadRetiredNodes(TelemetryDatabaseService db)
    {
        try
        {
            var retired = db.GetRetiredNodes();
            lock (_dataLock) { _retiredNodes = retired; }
        }
        catch (Exception ex) { Logger.WriteLine($"Retired node numbers load failed: {ex.Message}"); }
    }

    /// <summary>Where a retired number went (0 = the number is not retired).</summary>
    public uint ResolveRetiredNode(uint nodeId)
    {
        lock (_dataLock) { return _retiredNodes.TryGetValue(nodeId, out var r) ? r.NewId : 0; }
    }

    /// <summary>Gate for every identity a node presents — a device NodeDB row or a NodeInfo packet — before it
    /// reaches the key store and the node list. Returns false when the presentation must be dropped: it is the
    /// stale identity of a number whose node moved on. Recognises a renumbering on the way and migrates.</summary>
    private bool AdmitIdentity(uint nodeNum, byte[]? publicKey, string? name)
    {
        if (nodeNum == 0) return true;
        bool usableKey = NodeIdentityRules.IsUsableKey(publicKey);
        string keyB64 = usableKey ? Convert.ToBase64String(publicKey!) : string.Empty;

        TelemetryDatabaseService.NodeRenumber? retired;
        lock (_dataLock) { _retiredNodes.TryGetValue(nodeNum, out retired); }
        if (retired != null)
        {
            // Our own live number is never a ghost, and a DIFFERENT key under the old number means another
            // node really uses it now. Without a key, or with the key that moved, it is the old identity.
            bool stale = nodeNum != _myNodeId
                && (!usableKey || (retired.KeyBase64.Length > 0 && retired.KeyBase64 == keyB64));
            if (stale)
            {
                if (_debugDevice)
                    Logger.WriteLine($"[Identity] !{nodeNum:x8} is retired (moved to !{retired.NewId:x8}) — stale identity ignored");
                return false;
            }
            Logger.WriteLine($"[Identity] retired number !{nodeNum:x8} is in use again — no longer suppressed");
            lock (_dataLock) { _retiredNodes.Remove(nodeNum); }
            try { _db?.UnretireNode(nodeNum); } catch { /* non-critical */ }
        }

        if (usableKey && _nodeKeyService != null)
        {
            foreach (var oldId in _nodeKeyService.FindNodesByKey(publicKey!, nodeNum))
            {
                // Somebody else showing OUR key under its CRC while we still run under another number is a
                // duplicated key (the firmware warns about it), not us moving.
                if (oldId == _myNodeId) continue;
                if (NodeIdentityRules.IsRenumbering(nodeNum, oldId, publicKey))
                    MigrateNodeIdentity(oldId, nodeNum, keyB64, name, isOwn: nodeNum == _myNodeId, byKey: true);
            }
        }
        return true;
    }

    /// <summary>Our own node number as the device reports it. <paramref name="sessionPrevious"/> is the number
    /// an earlier my_info of THIS session carried (0 = first one).</summary>
    private void NoteOwnIdentity(uint sessionPrevious, uint current, byte[]? deviceId)
    {
        if (current == 0) return;
        try
        {
            if (sessionPrevious != 0 && sessionPrevious != current)
            {
                Logger.WriteLine($"[Identity] own node moved during the session: !{sessionPrevious:x8} → !{current:x8}");
                MigrateNodeIdentity(sessionPrevious, current, OldKeyOf(sessionPrevious), null, isOwn: true, byKey: false);
            }

            if (_db != null && NodeIdentityRules.IsUsableDeviceId(deviceId))
            {
                var hex = Convert.ToHexString(deviceId!).ToLowerInvariant();
                uint last = _db.GetDeviceNodeNum(hex);
                if (last != 0 && last != current && last != sessionPrevious)
                {
                    Logger.WriteLine($"[Identity] this device was !{last:x8} at the last connection, now !{current:x8}");
                    MigrateNodeIdentity(last, current, OldKeyOf(last), null, isOwn: true, byKey: false);
                }
                _db.SetDeviceNodeNum(hex, current);
            }

            // Older versions filed what our own node handed the client (its telemetry and position readings,
            // texts typed on the device) as received packets. Drop those rows — after the moves above, so an
            // old number's leftovers are caught too.
            if (_db != null)
            {
                int removed = _db.DeleteOwnPacketRx(current);
                if (removed > 0)
                    Logger.WriteLine($"[Stats] removed {removed} packet_rx rows filed under our own node !{current:x8} (never receptions)");
            }
        }
        catch (Exception ex) { Logger.WriteLine($"[Identity] own identity check failed: {ex.Message}"); }
    }

    private string OldKeyOf(uint nodeId) => _nodeKeyService?.GetPublicKey(nodeId) ?? string.Empty;

    /// <summary>Re-file a node under its new number: live node list, session caches, telemetry.db and the key
    /// store; remember the old number as retired; tell the UI.</summary>
    private void MigrateNodeIdentity(uint oldId, uint newId, string keyBase64, string? name, bool isOwn, bool byKey)
    {
        if (oldId == 0 || newId == 0 || oldId == newId) return;

        string label = name ?? string.Empty;
        lock (_dataLock)
        {
            if (_knownNodes.Remove(oldId, out var oldNode))
            {
                if (ModelNodeInfo.IsPlaceholderName(label, newId)) label = oldNode.Name;
                if (_knownNodes.TryGetValue(newId, out var newNode))
                {
                    CarryOverNodeState_NoLock(oldNode, newNode);
                }
                else
                {
                    // Re-key the SAME object: the UI lists hold this instance, so the row keeps everything it
                    // knows and simply shows the new number. The device's row for the new number merges into it.
                    oldNode.NodeId = newId;
                    oldNode.Id = $"!{newId:x8}";
                    _knownNodes[newId] = oldNode;
                }
            }
            if (_identityCache.Remove(oldId, out var identity) && !_identityCache.ContainsKey(newId))
                _identityCache[newId] = identity with { NodeId = newId };
            if (ModelNodeInfo.IsPlaceholderName(label, newId) && _identityCache.TryGetValue(newId, out var known))
                label = !string.IsNullOrEmpty(known.LongName) ? known.LongName : known.ShortName;
            _remoteSessionKeys.Remove(oldId);

            _retiredNodes.Remove(newId);
            foreach (var chained in _retiredNodes.Where(kv => kv.Value.NewId == oldId).Select(kv => kv.Key).ToList())
                _retiredNodes[chained] = _retiredNodes[chained] with { NewId = newId };
            _retiredNodes[oldId] = new TelemetryDatabaseService.NodeRenumber(oldId, newId, keyBase64, DateTime.Now);
        }
        lock (_pendingPkiLock)
        {
            if (_lastGoodChannel.Remove(oldId, out var channel) && !_lastGoodChannel.ContainsKey(newId))
                _lastGoodChannel[newId] = channel;
        }

        int rows = 0;
        try { rows = _db?.MigrateNodeId(oldId, newId, keyBase64) ?? 0; }
        catch (Exception ex) { Logger.WriteLine($"[Identity] telemetry.db migration !{oldId:x8} → !{newId:x8} failed: {ex.Message}"); }

        // Same key: it simply belongs to the new number now. Own device with possibly a new key: forget the old
        // entry, the new key is stored when the device presents it.
        if (byKey) _nodeKeyService?.Rename(oldId, newId);
        else       _nodeKeyService?.Remove(oldId);

        if (string.IsNullOrEmpty(label) || ModelNodeInfo.IsPlaceholderName(label, newId)) label = $"!{newId:x8}";
        Logger.WriteLine($"[Identity] node renumbered: !{oldId:x8} → !{newId:x8} ({label}), " +
                         $"{(isOwn ? "own node, " : "")}{(byKey ? "same public key" : "local device")}; {rows} telemetry rows re-filed");
        try { NodeRenumbered?.Invoke(this, new NodeRenumbered(oldId, newId, label, isOwn, byKey)); }
        catch (Exception ex) { Logger.WriteLine($"[Identity] NodeRenumbered handler failed: {ex.Message}"); }
    }

    /// <summary>Both numbers are in the node list at the moment of the move (the device streamed the old row
    /// first): fold into the new entry what only the old one knows. Must hold _dataLock.</summary>
    private static void CarryOverNodeState_NoLock(ModelNodeInfo from, ModelNodeInfo to)
    {
        static DateTime? Later(DateTime? a, DateTime? b) => a.HasValue && b.HasValue ? (a > b ? a : b) : a ?? b;

        if (ModelNodeInfo.IsPlaceholderName(to.Name, to.NodeId) && !ModelNodeInfo.IsPlaceholderName(from.Name, from.NodeId))
        {
            to.Name = from.Name; to.LongName = from.LongName; to.ShortName = from.ShortName;
        }
        if (string.IsNullOrEmpty(to.HardwareModel)) to.HardwareModel = from.HardwareModel;
        if (string.IsNullOrEmpty(to.Role)) to.Role = from.Role;
        if (!to.Latitude.HasValue && from.Latitude.HasValue)
        {
            to.Latitude = from.Latitude; to.Longitude = from.Longitude; to.Altitude = from.Altitude;
            to.PositionPrecisionBits = from.PositionPrecisionBits;
        }
        to.BatteryValue ??= from.BatteryValue;
        to.BatteryVoltage ??= from.BatteryVoltage;
        to.Temperature ??= from.Temperature;
        to.RelativeHumidity ??= from.RelativeHumidity;
        to.BarometricPressure ??= from.BarometricPressure;
        if (string.IsNullOrEmpty(to.Status)) to.Status = from.Status;
        to.SignsPackets |= from.SignsPackets;

        // Our own link memory: whichever contact is more recent
        if (from.DirectNeighborAt.HasValue && (!to.DirectNeighborAt.HasValue || from.DirectNeighborAt > to.DirectNeighborAt))
        {
            to.DirectNeighborAt = from.DirectNeighborAt; to.DirectNeighborSnr = from.DirectNeighborSnr;
        }
        if (from.LastRfAt.HasValue && (!to.LastRfAt.HasValue || from.LastRfAt > to.LastRfAt))
        {
            to.LastRfAt = from.LastRfAt; to.LastRfHops = from.LastRfHops;
        }
        if (from.HeardUsDirectAt.HasValue && (!to.HeardUsDirectAt.HasValue || from.HeardUsDirectAt > to.HeardUsDirectAt))
        {
            to.HeardUsDirectAt = from.HeardUsDirectAt; to.HeardUsSnr = from.HeardUsSnr;
        }
        to.LastMqttAt = Later(to.LastMqttAt, from.LastMqttAt);
    }
}
