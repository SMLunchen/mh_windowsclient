using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Kind = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;

namespace MeshhessenClient.Tests;

/// <summary>
/// <see cref="RemoteNodeConfigTarget"/> against the scripted remote node: what the settings window reads and
/// writes through it arrives as the admin messages the firmware expects, and every write comes back as what
/// is known about it.
/// </summary>
public class RemoteNodeSettingsTargetTests
{
    private static async Task<(RemoteNodeSettingsLink Link, RemoteAdminSession Session, RemoteNodeConfigTarget Target)> Open()
    {
        var link = new RemoteNodeSettingsLink();
        var session = new RemoteAdminSession(link.NewService(), RemoteAdmin2Target.Node, 8000);
        Assert.True((await session.GetMetadataAsync()).Ok);   // as the remote administration window does on connect
        return (link, session, new RemoteNodeConfigTarget(session, "Berg Nord"));
    }

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);

    [Fact]
    public async Task A_remote_target_says_what_it_is_and_takes_its_time_limits_from_the_session()
    {
        var (link, session, target) = await Open();
        INodeConfigTarget seen = target;
        Assert.False(seen.IsLocal);
        Assert.Equal(RemoteAdmin2Target.Node, seen.NodeNum);
        Assert.Equal(link.Node.Firmware, seen.FirmwareVersion);
        Assert.True(seen.Metadata!.CanShutdown);
        Assert.Null(seen.RegionPresets);            // only our own node sends the map
        Assert.True(seen.IsConnected);
        Assert.Null(seen.SetHamModeAsync(new HamParameters { CallSign = "DL1ABC" }));   // never to a remote node

        // not the 8, 4 and 3 seconds of a cable: what the user allows remote administration to take
        session.RequestTimeoutMs = 45000;
        Assert.Equal(TimeSpan.FromSeconds(45), seen.SectionTimeout);
        Assert.Equal(TimeSpan.FromSeconds(45), seen.ChannelTimeout);
        Assert.Equal(TimeSpan.FromSeconds(45), seen.ExtraTimeout);
        session.RequestTimeoutMs = 90000;
        Assert.Equal(TimeSpan.FromSeconds(90), seen.SectionTimeout);

        // our own node keeps its short limits
        INodeConfigTarget local = new FakeNodeConfigTarget();
        Assert.Equal(TimeSpan.FromSeconds(8), local.SectionTimeout);
        Assert.Equal(TimeSpan.FromSeconds(4), local.ChannelTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), local.ExtraTimeout);

        session.NotifyDisconnected();
        Assert.False(seen.IsConnected);
    }

    [Fact]
    public async Task Every_read_is_the_nodes_answer_to_that_question()
    {
        var (link, _, target) = await Open();
        Assert.Equal("Berg Nord", (await target.GetOwnerAsync(Limit))!.LongName);
        Assert.Equal(link.Power, (await target.GetConfigAsync(CfgType.PowerConfig, Limit))!.Power);
        Assert.Equal(link.Node.Lora, (await target.GetConfigAsync(CfgType.LoraConfig, Limit))!.Lora);
        Assert.Equal(link.Modules[ModType.MqttConfig], await target.GetModuleConfigAsync(ModType.MqttConfig, Limit));
        Assert.Equal(link.Modules[ModType.PaxcounterConfig], await target.GetModuleConfigAsync(ModType.PaxcounterConfig, Limit));
        var channel = await target.GetChannelAsync(1, Limit);
        Assert.Equal("Nord", channel!.Settings.Name);
        Assert.Equal(1, channel.Index);
        Assert.Equal(link.Ringtone, await target.GetRingtoneAsync(Limit));
        Assert.Equal(link.CannedMessages, await target.GetCannedMessagesAsync(Limit));
        Assert.Equal("Huette", (await target.GetConnectionStatusAsync(Limit))!.Wifi.Ssid);
        Assert.Null(target.LastReadFailure);
        Assert.Empty(link.Node.Writes);   // a get needs no passkey and writes nothing
    }

    [Fact]
    public async Task A_read_without_an_answer_is_null_and_says_why()
    {
        var (link, _, target) = await Open();
        link.Silent = m => m.PayloadVariantCase == Kind.GetModuleConfigRequest;
        Assert.Null(await target.GetModuleConfigAsync(ModType.SerialConfig, TimeSpan.FromMilliseconds(300)));
        Assert.Equal(RemoteFailure.Timeout, target.LastReadFailure!.Value.Failure);

        link.Silent = null;
        link.Node.Refuse = m => m.PayloadVariantCase == Kind.GetOwnerRequest ? Routing.Types.Error.AdminPublicKeyUnauthorized : null;
        Assert.Null(await target.GetOwnerAsync(Limit));
        Assert.Equal(RemoteFailure.Refused, target.LastReadFailure!.Value.Failure);
        Assert.Equal(Routing.Types.Error.AdminPublicKeyUnauthorized, target.LastReadFailure!.Value.Error);

        // a ringtone the build does not have: no answer, not an empty ringtone
        link.Node.Refuse = null;
        link.Ringtone = null;
        Assert.Null(await target.GetRingtoneAsync(TimeSpan.FromMilliseconds(300)));

        link.Ringtone = "";
        Assert.Equal("", await target.GetRingtoneAsync(Limit));   // an empty ringtone is an answer
        Assert.Null(target.LastReadFailure);
    }

    [Fact]
    public async Task A_write_ends_as_acknowledged_refused_unanswered_or_not_sent()
    {
        var (link, session, target) = await Open();
        link.Node.CheckPasskey = true;   // like the firmware: only the current passkey is taken
        var mqtt = link.Modules[ModType.MqttConfig].Clone();
        mqtt.Mqtt.TlsEnabled = false;

        var taken = await target.SetModuleConfigAsync(mqtt);
        Assert.Equal(ConfigWriteStatus.Acknowledged, taken.Status);
        Assert.False(taken.Failed);
        var arrived = Assert.Single(link.Node.Writes);
        Assert.Equal(mqtt, arrived.SetModuleConfig);                        // the whole section, as handed in
        Assert.Equal(link.Node.Passkey, arrived.SessionPasskey.ToByteArray());

        link.Node.Refuse = m => m.PayloadVariantCase == Kind.SetModuleConfig ? Routing.Types.Error.BadRequest : null;
        var refused = await target.SetModuleConfigAsync(mqtt);
        Assert.Equal(ConfigWriteStatus.Refused, refused.Status);
        Assert.True(refused.Failed);
        Assert.Contains("BAD_REQUEST", refused.Reason);
        Assert.Equal(Routing.Types.Error.BadRequest, refused.Remote!.Value.Error);

        link.Node.Refuse = null;
        link.Silent = m => m.PayloadVariantCase == Kind.SetModuleConfig;
        session.RequestTimeoutMs = 300;
        session.MinAckTimeout = TimeSpan.FromMilliseconds(300);
        var silent = await target.SetModuleConfigAsync(mqtt);
        Assert.Equal(ConfigWriteStatus.NoAnswer, silent.Status);            // it went out: whether it arrived is not known
        Assert.True(silent.Failed);

        int before = link.Node.Received.Count;
        session.NotifyDisconnected();
        var unsent = await target.SetModuleConfigAsync(mqtt);
        Assert.Equal(ConfigWriteStatus.NotSent, unsent.Status);
        Assert.Equal(RemoteWriteState.NotConnected, unsent.Remote!.Value.State);
        Assert.Equal(before, link.Node.Received.Count);
    }

    [Fact]
    public async Task A_write_fetches_a_passkey_first_when_it_holds_none()
    {
        var (link, session, target) = await Open();
        session.ForgetPasskey();
        link.Node.CheckPasskey = true;
        int before = link.Node.Received.Count;

        var result = await target.SetOwnerAsync(link.Node.Owner.Clone());
        Assert.Equal(ConfigWriteStatus.Acknowledged, result.Status);
        var sent = link.Node.Received.Skip(before).ToList();
        Assert.Equal(new[] { Kind.GetConfigRequest, Kind.SetOwner }, sent.Select(m => m.PayloadVariantCase));
        Assert.Equal(8, (int)sent[0].GetConfigRequest);                     // SESSIONKEY_CONFIG

        // without an answer to that question nothing is written
        session.ForgetPasskey();
        session.RequestTimeoutMs = 300;
        link.Silent = m => m.PayloadVariantCase == Kind.GetConfigRequest;
        before = link.Node.Writes.Count;
        var none = await target.SetOwnerAsync(link.Node.Owner.Clone());
        Assert.Equal(ConfigWriteStatus.NotSent, none.Status);
        Assert.Equal(RemoteWriteState.NoSession, none.Remote!.Value.State);
        Assert.Equal(before, link.Node.Writes.Count);
    }

    [Fact]
    public async Task The_private_key_never_goes_over_the_air()
    {
        var (link, _, target) = await Open();
        var security = new Config
        {
            Security = new Config.Types.SecurityConfig
            {
                PublicKey = ByteString.CopyFrom(RemoteAdmin2Target.Key(0x50)),
                PrivateKey = ByteString.CopyFrom(RemoteAdmin2Target.Key(0x10)),   // as only our own node would hand it out
                SerialEnabled = true, IsManaged = false, DebugLogApiEnabled = true,
            },
        };
        security.Security.AdminKey.Add(ByteString.CopyFrom(RemoteAdmin2Target.Key(0x70)));

        Assert.Equal(ConfigWriteStatus.Acknowledged, (await target.SetConfigAsync(security)).Status);
        var written = Assert.Single(link.Node.Writes).SetConfig.Security;
        Assert.True(written.PrivateKey.IsEmpty);
        var expected = security.Security.Clone();
        expected.PrivateKey = ByteString.Empty;
        Assert.Equal(expected, written);                                     // everything else exactly as handed in
        Assert.Equal(32, security.Security.PrivateKey.Length);               // the caller's message is not touched
    }

    [Fact]
    public async Task The_other_writes_use_the_verbs_and_arguments_of_the_firmware()
    {
        var (link, _, target) = await Open();
        await target.BeginEditAsync();
        await target.SetFixedPositionAsync(505528001, 89123456, 212);
        await target.RemoveFixedPositionAsync();
        await target.SetRingtoneAsync("a:d=4,o=5,b=100:c");
        await target.SetCannedMessagesAsync("Ja|Nein");
        var channel = (await target.GetChannelAsync(1, Limit))!;
        channel.Settings.UplinkEnabled = true;
        await target.SetChannelAsync(channel);
        await target.CommitEditAsync();
        await target.RebootAsync(5);
        await target.ShutdownAsync(7);
        await target.FactoryResetConfigAsync();
        await target.FactoryResetDeviceAsync();
        await target.ResetNodeDbAsync(keepFavorites: true);

        var w = link.Node.Writes;
        Assert.Equal(new[]
        {
            Kind.BeginEditSettings, Kind.SetFixedPosition, Kind.RemoveFixedPosition, Kind.SetRingtoneMessage,
            Kind.SetCannedMessageModuleMessages, Kind.SetChannel, Kind.CommitEditSettings, Kind.RebootSeconds,
            Kind.ShutdownSeconds, Kind.FactoryResetConfig, Kind.FactoryResetDevice, Kind.NodedbReset,
        }, w.Select(m => m.PayloadVariantCase));
        Assert.True(w[0].BeginEditSettings);
        Assert.Equal((505528001, 89123456, 212), (w[1].SetFixedPosition.LatitudeI, w[1].SetFixedPosition.LongitudeI, w[1].SetFixedPosition.Altitude));
        Assert.True(w[2].RemoveFixedPosition);
        Assert.Equal("a:d=4,o=5,b=100:c", w[3].SetRingtoneMessage);
        Assert.Equal("Ja|Nein", w[4].SetCannedMessageModuleMessages);
        Assert.Equal("Nord", w[5].SetChannel.Settings.Name);                 // the node's own channel, name and key intact
        Assert.False(w[5].SetChannel.Settings.Psk.IsEmpty);
        Assert.True(w[5].SetChannel.Settings.UplinkEnabled);
        Assert.True(w[6].CommitEditSettings);
        Assert.Equal(5, w[7].RebootSeconds);
        Assert.Equal(7, w[8].ShutdownSeconds);
        Assert.True(w[11].NodedbReset);
        Assert.All(w, m => Assert.Equal(link.Node.Passkey, m.SessionPasskey.ToByteArray()));   // every one of them needs it
    }

    [Fact]
    public void The_preset_table_for_remote_nodes_lists_each_regions_own_presets()
    {
        var map = RemoteLoraRules.PresetMap();
        // EU_868 (3): the seven of its profile, not the turbo presets and not those of its 868 siblings
        Assert.True(RegionPresetRules.IsLegal(map, 3, 0));
        Assert.True(RegionPresetRules.IsLegal(map, 3, 7));
        Assert.False(RegionPresetRules.IsLegal(map, 3, 8));    // SHORT_TURBO
        Assert.False(RegionPresetRules.IsLegal(map, 3, 12));   // NARROW_FAST belongs to EU_N_868
        Assert.True(RegionPresetRules.IsLegal(map, 32, 12));
        Assert.Equal(13, RegionPresetRules.DefaultPreset(map, 32));
        Assert.True(RegionPresetRules.IsLegal(map, 1, 8));     // US: the standard list
        Assert.True(RegionPresetRules.LicensedOnly(map, 27));  // ITU1_2M
        Assert.False(RegionPresetRules.LicensedOnly(map, 3));
        Assert.True(RegionPresetRules.IsLegal(map, 15, 8));    // a region the table does not hold is not restricted
        foreach (var entry in map.RegionGroups)
            Assert.Equal(RemoteLoraRules.AllowedPresets((int)entry.Region)!, map.Groups[(int)entry.GroupIndex].Presets.Select(p => (int)p));
    }

    [Fact]
    public void A_section_written_alone_restarts_the_node_only_where_the_firmware_does()
    {
        const string fw = "2.8.3.abc";
        static SettingsSection Section(IMessage loaded, IMessage built) => new("x", loaded, built, _ => Task.FromResult(ConfigWriteResult.Sent));
        var device = new Config.Types.DeviceConfig { Role = Config.Types.DeviceConfig.Types.Role.Client, NodeInfoBroadcastSecs = 3600 };
        var tz = device.Clone(); tz.Tzdef = "CET-1CEST";
        var role = device.Clone(); role.Role = Config.Types.DeviceConfig.Types.Role.Router;
        Assert.Equal(RemoteReboot.Never, RemoteRestartRule.For(Section(device, tz), fw));
        Assert.Equal(RemoteReboot.Always, RemoteRestartRule.For(Section(device, role), fw));
        Assert.Equal(RemoteReboot.Maybe, RemoteRestartRule.For(Section(device, tz), "2.7.21"));   // not read for old firmware

        var power = new Config.Types.PowerConfig { LsSecs = 300 };
        var adc = power.Clone(); adc.AdcMultiplierOverride = 2.1f;
        var sleep = power.Clone(); sleep.LsSecs = 600;
        Assert.Equal(RemoteReboot.Never, RemoteRestartRule.For(Section(power, adc), fw));
        Assert.Equal(RemoteReboot.Always, RemoteRestartRule.For(Section(power, sleep), fw));

        var lora = new Config.Types.LoRaConfig { HopLimit = 3 };
        var hops = lora.Clone(); hops.HopLimit = 4;
        Assert.Equal(RemoteReboot.Never, RemoteRestartRule.For(Section(lora, hops), fw));
        Assert.Equal(RemoteReboot.Always, RemoteRestartRule.For(Section(new User(), new User { LongName = "x" }), fw));
        Assert.Equal(RemoteReboot.Always, RemoteRestartRule.For(Section(new ModuleConfig.Types.MQTTConfig(), new ModuleConfig.Types.MQTTConfig { Enabled = true }), fw));
        Assert.Equal(RemoteReboot.Never, RemoteRestartRule.For(Section(new ModuleConfig.Types.MeshBeaconConfig(), new ModuleConfig.Types.MeshBeaconConfig { Flags = 1 }), fw));
        Assert.Equal(RemoteReboot.Never, RemoteRestartRule.For(Section(new Channel(), new Channel { Index = 1 }), fw));
    }
}
