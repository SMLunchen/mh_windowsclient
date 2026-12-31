using Google.Protobuf;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using Xunit;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;

namespace MeshhessenClient.Tests;

/// <summary>
/// The save plan (what goes out, in which order, and what happens when the link dies half-way) and the
/// admin messages behind the device actions, byte for byte as they reach the node.
/// </summary>
public class NodeSettingsSaveTests
{
    private static SettingsSection Section(string name, IMessage loaded, IMessage built, string verb, List<string>? applied = null) =>
        new(name, loaded, built,
            t => built switch
            {
                Config c => t.SetConfigAsync(c),
                ModuleConfig m => t.SetModuleConfigAsync(m),
                User u => t.SetOwnerAsync(u),
                _ => throw new NotSupportedException(),
            },
            onWritten: () => applied?.Add(name));

    private static Config Lora(uint hops) => new() { Lora = new Config.Types.LoRaConfig { Region = Region.Eu868, HopLimit = hops } };
    private static Config Device(bool led) => new() { Device = new Config.Types.DeviceConfig { LedHeartbeatDisabled = led, Tzdef = "CET-1" } };
    private static ModuleConfig Mqtt(string address) => new() { Mqtt = new ModuleConfig.Types.MQTTConfig { Enabled = true, Address = address } };

    // ── the plan ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Nothing_changed_writes_nothing_and_opens_no_transaction()
    {
        var plan = new SettingsSavePlan();
        plan.Add(Section("Device", Device(false), Device(false), "Device"));
        plan.Add(Section("LoRa", Lora(3), Lora(3), "Lora"));
        Assert.True(plan.NothingToWrite);

        var node = new FakeNodeConfigTarget();
        var outcome = await plan.RunAsync(node);
        Assert.Empty(node.Writes);            // no begin, no commit: the node does not restart
        Assert.Empty(outcome.Written);
        Assert.Null(outcome.FailedAt);
        Assert.False(outcome.Committed);
    }

    [Fact]
    public async Task Only_the_sections_that_differ_go_out_whole_inside_one_transaction()
    {
        var applied = new List<string>();
        var plan = new SettingsSavePlan();
        plan.Add(Section("Device", Device(false), Device(true), "Device", applied));
        plan.Add(Section("MQTT", Mqtt("a"), Mqtt("a"), "Mqtt", applied));
        plan.Add(Section("LoRa", Lora(3), Lora(5), "Lora", applied));
        Assert.Equal(new[] { "Device", "LoRa" }, plan.ToWrite.Select(s => s.Name));

        var node = new FakeNodeConfigTarget();
        var outcome = await plan.RunAsync(node);

        Assert.Equal(new[] { "begin", "Device", "Lora", "commit" }, node.Writes.Select(w => w.Verb));
        Assert.Equal(new[] { "Device", "LoRa" }, outcome.Written);
        Assert.Equal(new[] { "Device", "LoRa" }, applied);
        Assert.True(outcome.Committed);
        Assert.Null(outcome.FailedAt);
        // the whole section, not the changed field alone
        var device = ((Config)node.Writes[1].Message!).Device;
        Assert.True(device.LedHeartbeatDisabled);
        Assert.Equal("CET-1", device.Tzdef);
    }

    [Fact]
    public async Task When_the_link_dies_half_way_what_was_sent_is_committed_and_named()
    {
        var applied = new List<string>();
        var plan = new SettingsSavePlan();
        plan.Add(Section("Device", Device(false), Device(true), "Device", applied));
        plan.Add(Section("MQTT", Mqtt("a"), Mqtt("b"), "Mqtt", applied));
        plan.Add(Section("LoRa", Lora(3), Lora(5), "Lora", applied));

        var node = new FakeNodeConfigTarget { ThrowAt = "Mqtt" };
        var outcome = await plan.RunAsync(node);

        // the transaction is not left open: Device was applied by the node already, so it is committed
        Assert.Equal(new[] { "begin", "Device", "commit" }, node.Writes.Select(w => w.Verb));
        Assert.Equal(new[] { "Device" }, outcome.Written);
        Assert.Equal("MQTT", outcome.FailedAt);
        Assert.Equal("link down", outcome.Reason);
        Assert.True(outcome.Committed);
        Assert.Equal(new[] { "Device" }, applied);   // LoRa was never sent and is not taken as written
    }

    [Fact]
    public async Task A_refused_section_stops_the_save_and_says_why()
    {
        var plan = new SettingsSavePlan();
        plan.Add(Section("Device", Device(false), Device(true), "Device"));
        plan.Add(Section("LoRa", Lora(3), Lora(5), "Lora"));

        var node = new FakeNodeConfigTarget { RefuseAt = "Device" };
        var outcome = await plan.RunAsync(node);

        Assert.Equal(new[] { "begin", "commit" }, node.Writes.Select(w => w.Verb));
        Assert.Empty(outcome.Written);
        Assert.Equal("Device", outcome.FailedAt);
        Assert.Equal("NOT_AUTHORIZED", outcome.Reason);
    }

    [Fact]
    public async Task A_commit_that_does_not_get_out_is_reported_as_not_committed()
    {
        var plan = new SettingsSavePlan();
        plan.Add(Section("Device", Device(false), Device(true), "Device"));

        var node = new FakeNodeConfigTarget { ThrowAtCommit = true };
        var outcome = await plan.RunAsync(node);

        Assert.Equal(new[] { "Device" }, outcome.Written);
        Assert.False(outcome.Committed);
        Assert.Equal("commit_edit_settings", outcome.FailedAt);
    }

    [Fact]
    public async Task A_refused_begin_writes_nothing()
    {
        var plan = new SettingsSavePlan();
        plan.Add(Section("Device", Device(false), Device(true), "Device"));
        var node = new FakeNodeConfigTarget { RefuseAt = "begin" };
        var outcome = await plan.RunAsync(node);
        Assert.Empty(node.Writes);
        Assert.Equal("begin_edit_settings", outcome.FailedAt);
        Assert.False(outcome.Committed);
    }

    // ── on the wire ─────────────────────────────────────────────────────────

    private const uint Me = 0x12345678;

    private static (MeshtasticProtocolService Svc, FakeConnectionService Fake) Node()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        fake.Receive(Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }));
        typeof(MeshtasticProtocolService)
            .GetField("_sessionPasskey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(svc, new byte[] { 1, 2, 3, 4 });
        return (svc, fake);
    }

    [Fact]
    public async Task The_device_actions_use_the_verbs_and_arguments_the_firmware_reads()
    {
        var (svc, fake) = Node();
        var target = new LocalNodeConfigTarget(svc);

        await target.RebootAsync(5);
        await target.ShutdownAsync(5);
        await target.FactoryResetConfigAsync();
        await target.FactoryResetDeviceAsync();
        await target.RemoveFixedPositionAsync();
        await target.SetRingtoneAsync("a:d=4,o=5,b=100:c");
        await target.SetCannedMessagesAsync("Ja|Nein");
        await target.ResetNodeDbAsync(keepFavorites: true);

        var sent = Admins(fake);
        Assert.Equal(new[]
        {
            AdminMessage.PayloadVariantOneofCase.RebootSeconds,
            AdminMessage.PayloadVariantOneofCase.ShutdownSeconds,
            AdminMessage.PayloadVariantOneofCase.FactoryResetConfig,
            AdminMessage.PayloadVariantOneofCase.FactoryResetDevice,
            AdminMessage.PayloadVariantOneofCase.RemoveFixedPosition,
            AdminMessage.PayloadVariantOneofCase.SetRingtoneMessage,
            AdminMessage.PayloadVariantOneofCase.SetCannedMessageModuleMessages,
            AdminMessage.PayloadVariantOneofCase.NodedbReset,
        }, sent.Select(a => a.PayloadVariantCase));

        Assert.Equal(5, sent[0].RebootSeconds);
        Assert.Equal(5, sent[1].ShutdownSeconds);
        Assert.True(sent[4].RemoveFixedPosition);
        Assert.Equal("a:d=4,o=5,b=100:c", sent[5].SetRingtoneMessage);
        Assert.Equal("Ja|Nein", sent[6].SetCannedMessageModuleMessages);
        Assert.True(sent[7].NodedbReset);
        // every write carries the session key the firmware asks for
        Assert.All(sent, a => Assert.Equal(new byte[] { 1, 2, 3, 4 }, a.SessionPasskey.ToByteArray()));

        // the exact bytes: field 97 (reboot_seconds), 98, 99 (factory_reset_config), 94 (factory_reset_device), varint
        static byte[] Body(AdminMessage a) { var copy = a.Clone(); copy.SessionPasskey = ByteString.Empty; return copy.ToByteArray(); }
        Assert.Equal(new byte[] { 0x88, 0x06, 0x05 }, Body(sent[0]));
        Assert.Equal(new byte[] { 0x90, 0x06, 0x05 }, Body(sent[1]));
        Assert.Equal(new byte[] { 0x98, 0x06, 0x01 }, Body(sent[2]));
        Assert.Equal(new byte[] { 0xF0, 0x05, 0x01 }, Body(sent[3]));
        Assert.Equal(new byte[] { 0xD0, 0x02, 0x01 }, Body(sent[4]));   // field 42, bool true
    }

    [Fact]
    public async Task The_protocol_service_has_the_same_actions_under_its_own_names()
    {
        var (svc, fake) = Node();
        await svc.ShutdownAsync(3);
        await svc.FactoryResetConfigAsync();
        await svc.FactoryResetDeviceAsync();
        await svc.RemoveFixedPositionAsync();
        await svc.SetRingtoneAsync("x");
        await svc.SetCannedMessagesAsync("y");
        await svc.SetTrafficManagementConfigAsync(new ModuleConfig.Types.TrafficManagementConfig { RateLimitMaxPackets = 7, RateLimitWindowSecs = 300 });

        var sent = Admins(fake);
        Assert.Equal(3, sent[0].ShutdownSeconds);
        Assert.Equal(AdminMessage.PayloadVariantOneofCase.FactoryResetConfig, sent[1].PayloadVariantCase);
        Assert.Equal(AdminMessage.PayloadVariantOneofCase.FactoryResetDevice, sent[2].PayloadVariantCase);
        Assert.True(sent[3].RemoveFixedPosition);
        Assert.Equal("x", sent[4].SetRingtoneMessage);
        Assert.Equal("y", sent[5].SetCannedMessageModuleMessages);
        Assert.Equal(ModuleConfig.PayloadVariantOneofCase.TrafficManagement, sent[6].SetModuleConfig.PayloadVariantCase);
        Assert.Equal(7u, sent[6].SetModuleConfig.TrafficManagement.RateLimitMaxPackets);
    }

    [Fact]
    public async Task Sections_and_transaction_marks_go_out_as_set_config_set_module_config_and_set_owner()
    {
        var (svc, fake) = Node();
        var target = new LocalNodeConfigTarget(svc);
        var lora = new Config { Lora = new Config.Types.LoRaConfig { Region = Region.Eu868, HopLimit = 4, OverrideFrequency = 869.4625f } };
        var mqtt = new ModuleConfig { Mqtt = new ModuleConfig.Types.MQTTConfig { Enabled = true, Address = "mqtt.example" } };
        var owner = new User { LongName = "Relais", ShortName = "RLS" };

        Assert.Equal(ConfigWriteStatus.Sent, (await target.BeginEditAsync()).Status);
        await target.SetOwnerAsync(owner);
        await target.SetConfigAsync(lora);
        await target.SetModuleConfigAsync(mqtt);
        await target.SetFixedPositionAsync(505528001, 96753003, 312);
        await target.CommitEditAsync();

        var sent = Admins(fake);
        Assert.True(sent[0].BeginEditSettings);
        Assert.Equal(owner, sent[1].SetOwner);
        Assert.Equal(lora.ToByteArray(), sent[2].SetConfig.ToByteArray());
        Assert.Equal(mqtt.ToByteArray(), sent[3].SetModuleConfig.ToByteArray());
        Assert.Equal(505528001, sent[4].SetFixedPosition.LatitudeI);
        Assert.Equal(312, sent[4].SetFixedPosition.Altitude);
        Assert.True(sent[5].CommitEditSettings);
        Assert.True(target.IsLocal);
        Assert.Equal(Me, target.NodeNum);
    }

    [Fact]
    public async Task A_section_is_asked_for_and_only_the_matching_answer_is_taken()
    {
        var (svc, fake) = Node();
        var target = new LocalNodeConfigTarget(svc);

        var asking = target.GetModuleConfigAsync(ModType.TrafficmanagementConfig, TimeSpan.FromSeconds(5));
        await WaitFor(() => Admins(fake).Any(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetModuleConfigRequest));
        Assert.Equal(ModType.TrafficmanagementConfig, Admins(fake).Last().GetModuleConfigRequest);

        // a late answer to an earlier question: the same kind of message, another module
        fake.Receive(AdminFromNode(new AdminMessage { GetModuleConfigResponse = new ModuleConfig { Paxcounter = new ModuleConfig.Types.PaxcounterConfig { Enabled = true } } }));
        await Task.Delay(50);
        Assert.False(asking.IsCompleted);
        fake.Receive(AdminFromNode(new AdminMessage
        {
            GetModuleConfigResponse = new ModuleConfig { TrafficManagement = new ModuleConfig.Types.TrafficManagementConfig { UnknownPacketThreshold = 9 } }
        }));
        var answer = await asking;
        Assert.Equal(9u, answer!.TrafficManagement.UnknownPacketThreshold);

        var config = target.GetConfigAsync(CfgType.LoraConfig, TimeSpan.FromSeconds(5));
        await WaitFor(() => Admins(fake).Any(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetConfigRequest));
        fake.Receive(AdminFromNode(new AdminMessage { GetConfigResponse = new Config { Lora = new Config.Types.LoRaConfig { HopLimit = 6 } } }));
        Assert.Equal(6u, (await config)!.Lora.HopLimit);

        var owner = target.GetOwnerAsync(TimeSpan.FromSeconds(5));
        await WaitFor(() => Admins(fake).Any(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetOwnerRequest));
        fake.Receive(AdminFromNode(new AdminMessage { GetOwnerResponse = new User { LongName = "Relais" } }));
        Assert.Equal("Relais", (await owner)!.LongName);

        var channel = target.GetChannelAsync(2, TimeSpan.FromSeconds(5));
        await WaitFor(() => Admins(fake).Any(a => a.PayloadVariantCase == AdminMessage.PayloadVariantOneofCase.GetChannelRequest));
        Assert.Equal(3u, Admins(fake).Last().GetChannelRequest);   // the protocol counts channels from 1 here
        fake.Receive(AdminFromNode(new AdminMessage { GetChannelResponse = new Channel { Index = 2, Role = Channel.Types.Role.Secondary, Settings = new ChannelSettings { Name = "Privat" } } }));
        Assert.Equal("Privat", (await channel)!.Settings.Name);
    }

    [Fact]
    public async Task A_node_that_does_not_answer_costs_the_time_limit_and_the_section_stays_unread()
    {
        var (svc, _) = Node();
        var target = new LocalNodeConfigTarget(svc);
        Assert.Null(await target.GetModuleConfigAsync(ModType.PaxcounterConfig, TimeSpan.FromMilliseconds(120)));
        Assert.Null(await target.GetConfigAsync(CfgType.PowerConfig, TimeSpan.FromMilliseconds(120)));
        Assert.Null(await target.GetOwnerAsync(TimeSpan.FromMilliseconds(120)));
        Assert.Null(await svc.GetTrafficManagementConfigAsync(TimeSpan.FromMilliseconds(120)));
    }

    [Fact]
    public void The_map_of_legal_presets_from_the_handshake_is_kept()
    {
        var (svc, fake) = Node();
        Assert.Null(svc.GetRegionPresets());

        var map = new LoRaRegionPresetMap();
        var group = new LoRaPresetGroup { DefaultPreset = Config.Types.LoRaConfig.Types.ModemPreset.LongFast };
        group.Presets.Add(Config.Types.LoRaConfig.Types.ModemPreset.LongFast);
        group.Presets.Add(Config.Types.LoRaConfig.Types.ModemPreset.MediumFast);
        map.Groups.Add(group);
        map.RegionGroups.Add(new LoRaRegionPresets { Region = Region.Eu868, GroupIndex = 0 });
        fake.Receive(Frame(new FromRadio { RegionPresets = map }));

        var kept = new LocalNodeConfigTarget(svc).RegionPresets;
        Assert.NotNull(kept);
        Assert.False(RegionPresetRules.IsLegal(kept, (int)Region.Eu868, (int)Config.Types.LoRaConfig.Types.ModemPreset.ShortTurbo));
        Assert.True(RegionPresetRules.IsLegal(kept, (int)Region.Eu868, (int)Config.Types.LoRaConfig.Types.ModemPreset.MediumFast));
    }

    [Fact]
    public void Every_config_and_module_type_maps_to_the_variant_that_answers_it()
    {
        foreach (CfgType type in Enum.GetValues(typeof(CfgType)))
            Assert.NotEqual(Config.PayloadVariantOneofCase.None, MeshtasticProtocolService.ConfigCaseOf(type));
        foreach (ModType type in Enum.GetValues(typeof(ModType)))
            Assert.NotEqual(ModuleConfig.PayloadVariantOneofCase.None, MeshtasticProtocolService.ModuleCaseOf(type));
        Assert.Equal(Config.PayloadVariantOneofCase.Lora, MeshtasticProtocolService.ConfigCaseOf(CfgType.LoraConfig));
        Assert.Equal(ModuleConfig.PayloadVariantOneofCase.NeighborInfo, MeshtasticProtocolService.ModuleCaseOf(ModType.NeighborinfoConfig));
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition(), "waited five seconds for the request to be sent");
    }

    private static byte[] Frame(FromRadio fr)
    {
        var payload = fr.ToByteArray();
        var frame = new byte[4 + payload.Length];
        frame[0] = 0x94;
        frame[1] = 0xC3;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    private static byte[] AdminFromNode(AdminMessage answer) => Frame(new FromRadio
    {
        Packet = new MeshPacket { From = Me, To = Me, Decoded = new Data { Portnum = PortNum.AdminApp, Payload = answer.ToByteString() } }
    });

    private static List<AdminMessage> Admins(FakeConnectionService fake)
    {
        var result = new List<AdminMessage>();
        byte[][] frames;
        // the fake appends from the sending thread: a copy taken in the middle of that is taken again
        try { frames = fake.Written.ToArray(); }
        catch (Exception) { Thread.Sleep(5); frames = fake.Written.ToArray(); }
        foreach (var frame in frames)
        {
            try
            {
                if (frame.Length < 4 || frame[0] != 0x94 || frame[1] != 0xC3) continue;
                var toRadio = ToRadio.Parser.ParseFrom(frame.AsSpan(4).ToArray());
                if (toRadio.PayloadVariantCase != ToRadio.PayloadVariantOneofCase.Packet) continue;
                if (toRadio.Packet.Decoded?.Portnum != PortNum.AdminApp) continue;
                result.Add(AdminMessage.Parser.ParseFrom(toRadio.Packet.Decoded.Payload));
            }
            catch { /* not an admin frame */ }
        }
        return result;
    }
}
