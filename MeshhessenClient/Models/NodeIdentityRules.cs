namespace MeshhessenClient.Models;

/// <summary>
/// Node identity since firmware 2.8: a node's number is no longer derived from its MAC address but from its
/// public key — <c>my_node_num = crc32(public_key)</c> (firmware <c>NodeDB::createNewIdentity</c>). Every node
/// therefore gets a NEW number on its first boot after the 2.7 → 2.8 upgrade, and again after a factory reset
/// or a new key. Everything this client keeps is filed under the number (DM history, telemetry, notes,
/// colours, link memory), so without care an upgraded node shows up as a stranger and its history is orphaned.
///
/// The rule used here (and by the Android app for its own database): the same public key appearing under a
/// different number is a renumbering when the NEW number is the "canonical" one, i.e. exactly crc32 of that
/// key. A number that merely claims somebody's key without being its CRC is not accepted — that would let any
/// node walk off with another node's history by broadcasting its (public) key.
/// </summary>
public static class NodeIdentityRules
{
    public const int PublicKeyLength = 32;

    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            table[i] = crc;
        }
        return table;
    }

    /// <summary>CRC-32 as the firmware's <c>crc32Buffer</c> (ErriezCRC32) computes it: IEEE 802.3 / zlib,
    /// reflected polynomial 0xEDB88320, initial value and final XOR 0xFFFFFFFF.</summary>
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (var b in data)
            crc = (crc >> 8) ^ Table[(crc ^ b) & 0xFF];
        return ~crc;
    }

    /// <summary>The node number firmware 2.8+ gives the holder of <paramref name="publicKey"/>; 0 when the key
    /// is not a usable 32-byte key.</summary>
    public static uint CanonicalNodeNum(byte[]? publicKey) =>
        IsUsableKey(publicKey) ? Crc32(publicKey) : 0;

    /// <summary>A real Curve25519 public key: 32 bytes, not all zero (the firmware's "no key" filler).</summary>
    public static bool IsUsableKey(byte[]? publicKey) =>
        publicKey is { Length: PublicKeyLength } && publicKey.Any(b => b != 0);

    /// <summary>True when <paramref name="nodeNum"/> is the key-derived number of <paramref name="publicKey"/>.</summary>
    public static bool IsCanonical(uint nodeNum, byte[]? publicKey) =>
        nodeNum != 0 && IsUsableKey(publicKey) && CanonicalNodeNum(publicKey) == nodeNum;

    /// <summary>Is <paramref name="presentedNum"/> the same node as the one stored under
    /// <paramref name="storedNum"/> with the same key, moved to its key-derived number?</summary>
    public static bool IsRenumbering(uint presentedNum, uint storedNum, byte[]? publicKey) =>
        storedNum != 0 && storedNum != presentedNum && IsCanonical(presentedNum, publicKey);

    /// <summary>A factory-burned MyNodeInfo.device_id that can tell devices apart: present, long enough, and
    /// not a filler pattern (all bytes equal — zeroed by lockdown, 0xFF on boards without a unique id).</summary>
    public static bool IsUsableDeviceId(byte[]? deviceId) =>
        deviceId is { Length: >= 4 } && deviceId.Distinct().Count() > 1;

    /// <summary>Move a per-node setting (colour, note, pin …) to the node's new number. An entry the new
    /// number already has stays; returns true when the old entry existed.</summary>
    public static bool MoveNodeSetting<T>(Dictionary<uint, T> settings, uint oldId, uint newId)
    {
        if (oldId == newId || !settings.Remove(oldId, out var value)) return false;
        settings.TryAdd(newId, value);
        return true;
    }
}
