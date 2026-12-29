using System.IO;
using System.Text.Json;
using Google.Protobuf;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>A parsed device-configuration backup (the JSON written by <see cref="MeshtasticProtocolService.BuildConfigBackupJson"/>).</summary>
public sealed record ConfigBackup(
    string NodeIdHex,
    string FirmwareVersion,
    DateTime? ExportedAtUtc,
    IReadOnlyList<Config> Configs,
    IReadOnlyList<ModuleConfig> ModuleConfigs,
    IReadOnlyList<Channel> Channels,
    User? Owner)
{
    /// <summary>Own position of the node at backup time (coordinates of a fixed position), or null.</summary>
    public Position? Position { get; init; }
    /// <summary>Ringtone (RTTTL) of the external notification module; null when the backup has none.</summary>
    public string? Ringtone { get; init; }
    /// <summary>Canned messages, separated by "|"; null when the backup has none.</summary>
    public string? CannedMessages { get; init; }

    public Config.Types.SecurityConfig? Security =>
        Configs.FirstOrDefault(c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Security)?.Security;
    public bool HasSecurity => Security != null;
    /// <summary>The node's private key, when the backup holds a usable one (32 bytes, not all zero).</summary>
    public byte[]? PrivateKey =>
        Security?.PrivateKey is { Length: KeyText.KeyLength } key && key.Any(b => b != 0) ? key.ToByteArray() : null;
    public bool HasPrivateKey => PrivateKey != null;
    /// <summary>The public key that belongs to <see cref="PrivateKey"/>.</summary>
    public byte[]? PublicKey => KeyText.PublicKeyFor(PrivateKey);
    /// <summary>The node number a device gets with this key on firmware 2.8.3 and later; 0 without a key.</summary>
    public uint KeyNodeNum => MeshhessenClient.Models.NodeIdentityRules.CanonicalNodeNum(PublicKey);
    /// <summary>The backup says "position is fixed" and knows where.</summary>
    public bool WantsFixedPosition =>
        Position != null &&
        Configs.Any(c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Position && c.Position.FixedPosition);
    public int SectionCount => Configs.Count + ModuleConfigs.Count + Channels.Count + (Owner != null ? 1 : 0);
}

/// <summary>
/// What restoring a backup onto the connected device means for its identity.
/// <para><see cref="SameNode"/>: the backup is this device's own, by number or by key (a node that was
/// renumbered by the 2.8 upgrade keeps its key, a node that was reset on older firmware keeps its number).
/// </para>
/// <para><see cref="CanTakeOverIdentity"/>: another device, and the file holds the private key: a full
/// restore is possible and turns this device into the node the backup came from.</para>
/// <para><see cref="NodeNumberMoves"/>: writing the key changes the node number. Firmware 2.8.3 and later
/// derive the number from the public key; older firmware keeps the number it has.</para>
/// </summary>
public sealed record ConfigRestorePlan(bool SameNode, bool CanTakeOverIdentity, bool NodeNumberMoves, uint NodeNumAfter)
{
    public static ConfigRestorePlan For(ConfigBackup backup, uint deviceNodeNum, byte[]? devicePublicKey, string? deviceFirmware)
    {
        byte[]? backupKey = backup.PublicKey;
        bool sameNumber = uint.TryParse(backup.NodeIdHex, System.Globalization.NumberStyles.HexNumber,
                              System.Globalization.CultureInfo.InvariantCulture, out var backupNum)
                          && backupNum != 0 && backupNum == deviceNodeNum;
        bool sameKey = backupKey != null && devicePublicKey != null && backupKey.AsSpan().SequenceEqual(devicePublicKey);
        bool sameNode = sameNumber || sameKey;

        uint keyNum = backup.KeyNodeNum;
        bool moves = backupKey != null && !sameKey && keyNum != 0 && keyNum != deviceNodeNum
                     && FirmwareCaps.AtLeast(deviceFirmware, 2, 8, 3);
        return new ConfigRestorePlan(sameNode, !sameNode && backup.HasPrivateKey, moves, moves ? keyNum : deviceNodeNum);
    }
}

/// <summary>Reads the backup JSON back into protobuf messages. Tolerant of unknown fields so a file
/// written by a newer client (newer protobufs) still restores what this build understands.</summary>
public static class ConfigBackupFile
{
    private static readonly JsonParser Parser = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    public static ConfigBackup Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("config", out _))
            throw new InvalidDataException("Not a Meshhessen configuration backup (no \"config\" section)");

        var nodeId = root.TryGetProperty("nodeId", out var n) && n.ValueKind == JsonValueKind.String ? (n.GetString() ?? "") : "";
        var fw = root.TryGetProperty("firmwareVersion", out var f) && f.ValueKind == JsonValueKind.String ? (f.GetString() ?? "") : "";
        DateTime? exported = null;
        if (root.TryGetProperty("exportedAt", out var e) && e.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(e.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
            exported = dt.ToUniversalTime();

        var configs = ParseArray(root, "config", Config.Parser);
        var modules = ParseArray(root, "moduleConfig", ModuleConfig.Parser);
        var channels = ParseArray(root, "channels", Channel.Parser);
        User? owner = null;
        if (root.TryGetProperty("owner", out var o) && o.ValueKind == JsonValueKind.Object)
            owner = Parser.Parse<User>(o.GetRawText());

        Position? position = null;
        if (root.TryGetProperty("position", out var pos) && pos.ValueKind == JsonValueKind.Object)
        {
            var parsed = Parser.Parse<Position>(pos.GetRawText());
            if (parsed.LatitudeI != 0 || parsed.LongitudeI != 0) position = parsed;
        }

        return new ConfigBackup(nodeId.TrimStart('!'), fw, exported, configs, modules, channels, owner)
        {
            Position = position,
            Ringtone = Text(root, "ringtone"),
            CannedMessages = Text(root, "cannedMessages"),
        };
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static List<T> ParseArray<T>(JsonElement root, string name, MessageParser<T> _) where T : IMessage<T>, new()
    {
        var list = new List<T>();
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            list.Add(Parser.Parse<T>(el.GetRawText()));
        }
        return list;
    }

    /// <summary>Short human-readable inventory for the confirmation dialog.</summary>
    public static string Describe(ConfigBackup b)
    {
        var cfg = string.Join(", ", b.Configs.Select(c => c.PayloadVariantCase.ToString()));
        var mod = string.Join(", ", b.ModuleConfigs.Select(m => m.PayloadVariantCase.ToString()));
        var ch = string.Join(", ", b.Channels.OrderBy(c => c.Index).Select(c =>
            $"{c.Index}:{(string.IsNullOrEmpty(c.Settings?.Name) ? c.Role.ToString() : c.Settings!.Name)}"));
        return $"Config ({b.Configs.Count}): {cfg}\nModule ({b.ModuleConfigs.Count}): {mod}\nChannels ({b.Channels.Count}): {ch}" +
               (b.Owner != null ? $"\nOwner: {b.Owner.LongName} ({b.Owner.ShortName})" : "");
    }
}
