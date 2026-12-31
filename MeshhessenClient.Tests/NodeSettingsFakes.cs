using Google.Protobuf;
using Google.Protobuf.Reflection;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;

namespace MeshhessenClient.Tests;

/// <summary>A node for the settings window that lives in memory: it answers every read from what it was
/// given and writes down every write in order.</summary>
internal sealed class FakeNodeConfigTarget : INodeConfigTarget
{
    public bool IsLocal { get; set; } = true;
    public uint NodeNum { get; set; } = 0x12345678;
    public string? FirmwareVersion { get; set; } = "2.8.3.abcdef0";
    public DeviceMetadata? Metadata { get; set; } = new DeviceMetadata { CanShutdown = true };
    public LoRaRegionPresetMap? RegionPresets { get; set; }
    public (int LatitudeI, int LongitudeI, int AltitudeM)? KnownPosition { get; set; }

    public User? Owner { get; set; }
    public Dictionary<CfgType, Config> Configs { get; } = new();
    public Dictionary<ModType, ModuleConfig> Modules { get; } = new();
    public Dictionary<int, Channel> Channels { get; } = new();
    public string? Ringtone { get; set; }
    public string? CannedMessages { get; set; }

    /// <summary>Every write in the order it arrived: the verb and the message as it went out.</summary>
    public List<(string Verb, IMessage? Message)> Writes { get; } = new();

    /// <summary>The verb at which the node stops answering (the write throws), or refuses.</summary>
    public string? ThrowAt { get; set; }
    public string? RefuseAt { get; set; }
    public bool ThrowAtCommit { get; set; }

    /// <summary>The questions asked, to see what was not asked at all.</summary>
    public List<string> Reads { get; } = new();

    public Task<User?> GetOwnerAsync(TimeSpan timeout) { Reads.Add("owner"); return Task.FromResult(Owner?.Clone()); }

    public Task<Config?> GetConfigAsync(CfgType type, TimeSpan timeout)
    {
        Reads.Add(type.ToString());
        return Task.FromResult(Configs.TryGetValue(type, out var c) ? c.Clone() : null);
    }

    public Task<ModuleConfig?> GetModuleConfigAsync(ModType type, TimeSpan timeout)
    {
        Reads.Add(type.ToString());
        return Task.FromResult(Modules.TryGetValue(type, out var m) ? m.Clone() : null);
    }

    public Task<Channel?> GetChannelAsync(int index, TimeSpan timeout) =>
        Task.FromResult(Channels.TryGetValue(index, out var c) ? c.Clone() : null);

    public Task<string?> GetRingtoneAsync(TimeSpan timeout) => Task.FromResult(Ringtone);
    public Task<string?> GetCannedMessagesAsync(TimeSpan timeout) => Task.FromResult(CannedMessages);
    public Task<DeviceConnectionStatus?> GetConnectionStatusAsync(TimeSpan timeout) => Task.FromResult<DeviceConnectionStatus?>(null);

    private Task<ConfigWriteResult> Record(string verb, IMessage? message = null)
    {
        if (verb == "commit" && ThrowAtCommit) throw new IOException("link down");
        if (ThrowAt == verb) throw new IOException("link down");
        if (RefuseAt == verb) return Task.FromResult(ConfigWriteResult.Refused("NOT_AUTHORIZED"));
        Writes.Add((verb, message));
        return Task.FromResult(ConfigWriteResult.Sent);
    }

    public Task<ConfigWriteResult> BeginEditAsync() => Record("begin");
    public Task<ConfigWriteResult> CommitEditAsync() => Record("commit");
    public Task<ConfigWriteResult> SetOwnerAsync(User owner) => Record("owner", owner.Clone());
    public Task<ConfigWriteResult> SetConfigAsync(Config config) => Record(config.PayloadVariantCase.ToString(), config.Clone());
    public Task<ConfigWriteResult> SetModuleConfigAsync(ModuleConfig config) => Record(config.PayloadVariantCase.ToString(), config.Clone());
    public Task<ConfigWriteResult> SetChannelAsync(Channel channel) => Record("channel", channel.Clone());
    public Task<ConfigWriteResult> SetRingtoneAsync(string rtttl) => Record("ringtone", new Google.Protobuf.WellKnownTypes.StringValue { Value = rtttl });
    public Task<ConfigWriteResult> SetCannedMessagesAsync(string messages) => Record("canned", new Google.Protobuf.WellKnownTypes.StringValue { Value = messages });
    public Task<ConfigWriteResult> SetFixedPositionAsync(int latitudeI, int longitudeI, int altitudeM) =>
        Record("fixed", new Position { LatitudeI = latitudeI, LongitudeI = longitudeI, Altitude = altitudeM });
    public Task<ConfigWriteResult> RemoveFixedPositionAsync() => Record("unfixed");
    public Task<ConfigWriteResult> RebootAsync(int seconds) => Record("reboot");
    public Task<ConfigWriteResult> ShutdownAsync(int seconds) => Record("shutdown");
    public Task<ConfigWriteResult> FactoryResetConfigAsync() => Record("factory_config");
    public Task<ConfigWriteResult> FactoryResetDeviceAsync() => Record("factory_device");
    public Task<ConfigWriteResult> ResetNodeDbAsync(bool keepFavorites) => Record("nodedb");

    /// <summary>The verbs written between begin and commit.</summary>
    public List<string> SectionVerbs => Writes.Select(w => w.Verb).Where(v => v is not ("begin" or "commit")).ToList();

    /// <summary>A node with every section the window knows, every field of every section set to something
    /// that is not its default: also the fields the window has no control for.</summary>
    public static FakeNodeConfigTarget Full()
    {
        var node = new FakeNodeConfigTarget
        {
            Owner = new User { Id = "!12345678", LongName = "Relais Nord", ShortName = "RNOR", IsLicensed = false, HwModel = HardwareModel.Rak4631 },
            Ringtone = "24:d=32,o=5,b=565:f6,p,f6,4p,p,f6,p,f6,2p",
            CannedMessages = "Ja|Nein|Bin unterwegs",
        };
        void Cfg(CfgType type, Action<Config> set) { var c = new Config(); set(c); node.Configs[type] = c; }
        void Mod(ModType type, Action<ModuleConfig> set) { var m = new ModuleConfig(); set(m); node.Modules[type] = m; }

        Cfg(CfgType.DeviceConfig, c => c.Device = Filled<Config.Types.DeviceConfig>());
        Cfg(CfgType.PositionConfig, c => c.Position = Filled<Config.Types.PositionConfig>());
        Cfg(CfgType.PowerConfig, c => c.Power = Filled<Config.Types.PowerConfig>());
        Cfg(CfgType.NetworkConfig, c => c.Network = Filled<Config.Types.NetworkConfig>());
        Cfg(CfgType.DisplayConfig, c => c.Display = Filled<Config.Types.DisplayConfig>());
        Cfg(CfgType.LoraConfig, c => c.Lora = Filled<Config.Types.LoRaConfig>());
        Cfg(CfgType.BluetoothConfig, c => c.Bluetooth = Filled<Config.Types.BluetoothConfig>());
        Cfg(CfgType.SecurityConfig, c => c.Security = Filled<Config.Types.SecurityConfig>());
        Mod(ModType.MqttConfig, m => m.Mqtt = Filled<ModuleConfig.Types.MQTTConfig>());
        Mod(ModType.TelemetryConfig, m => m.Telemetry = Filled<ModuleConfig.Types.TelemetryConfig>());
        Mod(ModType.NeighborinfoConfig, m => m.NeighborInfo = Filled<ModuleConfig.Types.NeighborInfoConfig>());
        Mod(ModType.StoreforwardConfig, m => m.StoreForward = Filled<ModuleConfig.Types.StoreForwardConfig>());
        Mod(ModType.ExtnotifConfig, m => m.ExternalNotification = Filled<ModuleConfig.Types.ExternalNotificationConfig>());
        Mod(ModType.CannedmsgConfig, m => m.CannedMessage = Filled<ModuleConfig.Types.CannedMessageConfig>());
        Mod(ModType.RangetestConfig, m => m.RangeTest = Filled<ModuleConfig.Types.RangeTestConfig>());
        Mod(ModType.SerialConfig, m => m.Serial = Filled<ModuleConfig.Types.SerialConfig>());
        Mod(ModType.AudioConfig, m => m.Audio = Filled<ModuleConfig.Types.AudioConfig>());
        Mod(ModType.RemotehardwareConfig, m => m.RemoteHardware = Filled<ModuleConfig.Types.RemoteHardwareConfig>());
        Mod(ModType.AmbientlightingConfig, m => m.AmbientLighting = Filled<ModuleConfig.Types.AmbientLightingConfig>());
        Mod(ModType.DetectionsensorConfig, m => m.DetectionSensor = Filled<ModuleConfig.Types.DetectionSensorConfig>());
        Mod(ModType.PaxcounterConfig, m => m.Paxcounter = Filled<ModuleConfig.Types.PaxcounterConfig>());
        Mod(ModType.MeshbeaconConfig, m => m.MeshBeacon = Filled<ModuleConfig.Types.MeshBeaconConfig>());
        Mod(ModType.TakConfig, m => m.Tak = Filled<ModuleConfig.Types.TAKConfig>());
        Mod(ModType.TrafficmanagementConfig, m => m.TrafficManagement = Filled<ModuleConfig.Types.TrafficManagementConfig>());

        node.Channels[0] = new Channel
        {
            Index = 0, Role = Channel.Types.Role.Primary,
            Settings = new ChannelSettings { Name = "Hessen", Psk = ByteString.CopyFrom(Enumerable.Repeat((byte)5, 32).ToArray()), Id = 77, UplinkEnabled = true },
        };
        node.Channels[1] = new Channel
        {
            Index = 1, Role = Channel.Types.Role.Secondary,
            Settings = new ChannelSettings
            {
                Name = "Privat", Psk = ByteString.CopyFrom(Enumerable.Repeat((byte)9, 16).ToArray()), Id = 78,
                ModuleSettings = new ModuleSettings { PositionPrecision = 13, IsMuted = true },
            },
        };
        node.Channels[2] = new Channel { Index = 2, Role = Channel.Types.Role.Disabled };
        return node;
    }

    /// <summary>A message with every field set to a value that is not the default (by reflection, so a field
    /// added to the protocol later is covered without touching this file).</summary>
    public static T Filled<T>() where T : IMessage<T>, new()
    {
        var message = new T();
        Fill(message, 0);
        return message;
    }

    private static void Fill(IMessage message, int depth)
    {
        foreach (var field in message.Descriptor.Fields.InDeclarationOrder())
        {
            if (field.IsMap) continue;
            object? value = ValueFor(field, depth);
            if (value == null) continue;
            if (field.IsRepeated)
                ((System.Collections.IList)field.Accessor.GetValue(message)).Add(value);
            else
                field.Accessor.SetValue(message, value);
        }
    }

    private static object? ValueFor(FieldDescriptor field, int depth)
    {
        int n = field.FieldNumber;
        switch (field.FieldType)
        {
            case Google.Protobuf.Reflection.FieldType.Bool: return true;
            case Google.Protobuf.Reflection.FieldType.String: return "s" + n;
            case Google.Protobuf.Reflection.FieldType.Bytes: return ByteString.CopyFrom(Enumerable.Repeat((byte)(n + 1), 32).ToArray());
            case Google.Protobuf.Reflection.FieldType.Float: return 2.5f + n;
            case Google.Protobuf.Reflection.FieldType.Double: return 2.5 + n;
            case Google.Protobuf.Reflection.FieldType.Int32: case Google.Protobuf.Reflection.FieldType.SInt32: case Google.Protobuf.Reflection.FieldType.SFixed32: return n + 1;
            case Google.Protobuf.Reflection.FieldType.UInt32: case Google.Protobuf.Reflection.FieldType.Fixed32: return (uint)(n + 1);
            case Google.Protobuf.Reflection.FieldType.Int64: case Google.Protobuf.Reflection.FieldType.SInt64: case Google.Protobuf.Reflection.FieldType.SFixed64: return (long)(n + 1);
            case Google.Protobuf.Reflection.FieldType.UInt64: case Google.Protobuf.Reflection.FieldType.Fixed64: return (ulong)(n + 1);
            case Google.Protobuf.Reflection.FieldType.Enum:
                // the last value an enum defines: never the default, always one the protocol knows
                var values = field.EnumType.Values;
                var number = values[values.Count - 1].Number;
                return number == 0 ? null : Enum.ToObject(field.EnumType.ClrType, number);
            case Google.Protobuf.Reflection.FieldType.Message:
                if (depth > 2) return null;
                var inner = (IMessage)Activator.CreateInstance(field.MessageType.ClrType)!;
                Fill(inner, depth + 1);
                return inner;
            default: return null;
        }
    }
}
