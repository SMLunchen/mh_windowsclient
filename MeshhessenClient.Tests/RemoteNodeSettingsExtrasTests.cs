using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Kind = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;

namespace MeshhessenClient.Tests;

/// <summary>
/// Two things that came with the settings window for remote nodes and hold for our own node too: the
/// frequency slot is checked against what the band has, and licensed operation on our own node is switched
/// on with a call sign (<c>set_ham_mode</c>), as the Android app does it.
/// </summary>
public class RemoteNodeSettingsExtrasTests
{
    // ── frequency slots ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, true, 0, 0u, 104u)]      // US, LONG_FAST: 26 MHz in 250 kHz steps
    [InlineData(1, true, 8, 0u, 52u)]       // US, SHORT_TURBO: 500 kHz
    [InlineData(1, true, 1, 0u, 208u)]      // US, LONG_SLOW: 125 kHz
    [InlineData(3, true, 0, 0u, 1u)]        // EU_868, LONG_FAST: the band is one slot wide
    [InlineData(3, true, 7, 0u, 2u)]        // EU_868, LONG_MODERATE: 125 kHz
    [InlineData(2, true, 0, 0u, 4u)]        // EU_433
    [InlineData(29, true, 10, 0u, 4u)]      // EU_866, LITE_FAST: "4 channels" (RadioInterface.cpp, comment at the entry)
    [InlineData(32, true, 13, 0u, 3u)]      // EU_N_868, NARROW_SLOW: "3 channels"
    [InlineData(27, true, 14, 0u, 100u)]    // ITU1_2M, TINY_FAST: 2 MHz in 20 kHz steps
    [InlineData(13, true, 0, 0u, 103u)]     // LORA_24: the wide bandwidths
    [InlineData(1, false, 0, 125u, 208u)]   // US, own bandwidth 125 kHz
    [InlineData(1, false, 0, 0u, 104u)]     // own bandwidth left at 0: the firmware's default of 250 kHz
    [InlineData(1, false, 0, 62u, 416u)]    // code 62 stands for 62.5 kHz
    [InlineData(3, false, 0, 500u, 1u)]     // wider than the band: the region's default preset counts
    public void A_band_has_as_many_frequency_slots_as_the_firmware_counts(int region, bool usePreset, int preset, uint bandwidth, uint expected)
    {
        Assert.Equal(expected, LoraSlotRules.SlotCount(region, usePreset, preset, bandwidth));
    }

    [Fact]
    public void A_region_the_table_does_not_hold_has_no_count()
    {
        Assert.Null(LoraSlotRules.SlotCount(0, true, 0, 0));     // UNSET is no band
        Assert.Null(LoraSlotRules.SlotCount(15, true, 0, 0));    // UA_868: not in the firmware's table
        Assert.Null(LoraSlotRules.SlotCount(999, true, 0, 0));
    }

    /// <summary>The firmware checkout next to the repository (the one the table was taken from). On a machine
    /// without it (the build server) there is nothing to compare with.</summary>
    private static string? FirmwareRadioInterface()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        if (dir?.Parent == null) return null;
        string path = Path.Combine(dir.Parent.FullName, "firmware", "src", "mesh", "RadioInterface.cpp");
        return File.Exists(path) ? path : null;
    }

    [Fact]
    public void The_slot_table_is_the_region_table_of_the_firmware_source_when_that_is_at_hand()
    {
        if (FirmwareRadioInterface() is not { } path) return;   // no firmware checkout: nothing to compare with
        string source = File.ReadAllText(path);
        static float F(string s) => float.Parse(s.TrimEnd('f'), CultureInfo.InvariantCulture);

        var profiles = Regex.Matches(source, @"const RegionProfile (PROFILE_\w+) = \{\w+, ([\d.]+f?), ([\d.]+f?),")
            .ToDictionary(m => m.Groups[1].Value, m => (Spacing: F(m.Groups[2].Value), Padding: F(m.Groups[3].Value)));
        Assert.True(profiles.Count >= 7, "region profiles not found in the firmware source");

        var regionNumbers = Config.Types.LoRaConfig.Descriptor.EnumTypes.Single(e => e.Name == "RegionCode").Values.ToDictionary(v => v.Name, v => v.Number);
        var presetNumbers = Config.Types.LoRaConfig.Descriptor.EnumTypes.Single(e => e.Name == "ModemPreset").Values.ToDictionary(v => v.Name, v => v.Number);
        var rows = Regex.Matches(source,
            @"RDEF\((\w+),\s*([\d.]+f),\s*([\d.]+f),\s*[\d.]+,\s*\d+,\s*(?:true|false),\s*(true|false),\s*(PROFILE_\w+),\s*PRESET\((\w+)\),\s*-?\d+\)");
        Assert.True(rows.Count >= 30, "region table not found in the firmware source");

        var seen = new HashSet<int>();
        foreach (Match row in rows)
        {
            string name = row.Groups[1].Value;
            if (name == "UNSET") continue;                       // no band, no count
            int region = regionNumbers[name];
            seen.Add(region);
            var entry = LoraSlotRules.Entry(region);
            Assert.True(entry != null, $"region {name} of the firmware is missing in the client's table");
            var profile = profiles[row.Groups[5].Value];
            Assert.Equal((F(row.Groups[2].Value), F(row.Groups[3].Value), profile.Spacing, profile.Padding,
                    row.Groups[4].Value == "true", presetNumbers[row.Groups[6].Value]),
                entry!.Value);
        }
        Assert.Equal(seen.OrderBy(r => r), LoraSlotRules.Regions.OrderBy(r => r));   // and no region the firmware does not have
    }

    // ── the settings window ─────────────────────────────────────────────────

    private static void WithWindow(INodeConfigTarget node, Action<NodeConfigWindow> body) => WpfTestApp.Run(() =>
    {
        var win = new NodeConfigWindow(node);
        win.Show();
        try
        {
            var until = DateTime.UtcNow.AddSeconds(20);
            while (!((Button)win.FindName("SaveButton")).IsEnabled && DateTime.UtcNow < until)
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(((Button)win.FindName("SaveButton")).IsEnabled, "the window did not finish loading");
            body(win);
        }
        finally
        {
            win.Close();
        }
    });

    private static T Get<T>(NodeConfigWindow win, string name) where T : class =>
        win.FindName(name) as T ?? throw new InvalidOperationException(name);

    private static void Select(NodeConfigWindow win, string name, int tag)
    {
        var combo = Get<ComboBox>(win, name);
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().First(i => (i.Tag as string) == tag.ToString());
    }

    [Fact]
    public void A_frequency_slot_the_band_does_not_have_stops_the_save()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Configs[CfgType.LoraConfig] = new Config
        {
            Lora = new Config.Types.LoRaConfig
            {
                Region = Region.Us, UsePreset = true, ModemPreset = ModemPreset.LongFast, HopLimit = 3, TxEnabled = true, ChannelNum = 20,
            },
        };
        WithWindow(node, win =>
        {
            // a slot the node already has never blocks a save of something else
            Get<TextBox>(win, "HopLimitTextBox").Text = "4";
            Assert.NotNull(win.BuildSavePlan(out var none));
            Assert.Null(none);

            // EU_868 with LONG_FAST is one slot wide: slot 20 is none
            Select(win, "LoraRegionComboBox", (int)Region.Eu868);
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("Lora", error!.Page);
            Assert.Contains("Frequenz-Slot 20", error.Message);
            Assert.Contains("EU_868", error.Message);
            Assert.Contains("1 bis 1", error.Message);

            // 0 lets the node pick the slot: fine in any band
            Get<TextBox>(win, "LoraChannelNumTextBox").Text = "0";
            var plan = win.BuildSavePlan(out error);
            Assert.Null(error);
            Assert.Equal(0u, ((Config.Types.LoRaConfig)plan!.Sections.ToWrite.Single().Built).ChannelNum);

            // and a number above what the band has is refused where it is typed
            Select(win, "LoraRegionComboBox", (int)Region.Us);
            Get<TextBox>(win, "LoraChannelNumTextBox").Text = "105";
            Assert.Null(win.BuildSavePlan(out error));
            Assert.Contains("104", error!.Message);
            Get<TextBox>(win, "LoraChannelNumTextBox").Text = "104";
            Assert.NotNull(win.BuildSavePlan(out _));
        });
    }

    /// <summary>Our own node as the window sees it, with <c>set_ham_mode</c>: everything else is the node in
    /// memory of the other settings tests.</summary>
    private sealed class HamCapableNode : INodeConfigTarget
    {
        public readonly FakeNodeConfigTarget Inner = FakeNodeConfigTarget.Full();
        /// <summary>False: a remote node, which is read page by page and takes no call sign message.</summary>
        public bool Local = true;
        /// <summary>The key this client administers a remote node with.</summary>
        public byte[]? AdminKey;
        public bool IsLocal => Local;
        public byte[]? AdminPublicKey => AdminKey;
        public uint NodeNum => Inner.NodeNum;
        public string? FirmwareVersion => Inner.FirmwareVersion;
        public DeviceMetadata? Metadata => Inner.Metadata;
        public LoRaRegionPresetMap? RegionPresets => null;
        public (int LatitudeI, int LongitudeI, int AltitudeM)? KnownPosition => null;
        public bool TakesHamMode => Local;

        public Task<ConfigWriteResult>? SetHamModeAsync(HamParameters parameters)
        {
            if (!Local) return null;
            Inner.Writes.Add(("ham", parameters.Clone()));
            return Task.FromResult(ConfigWriteResult.Sent);
        }

        public Task<User?> GetOwnerAsync(TimeSpan t) => Inner.GetOwnerAsync(t);
        public Task<Config?> GetConfigAsync(CfgType type, TimeSpan t) => Inner.GetConfigAsync(type, t);
        public Task<ModuleConfig?> GetModuleConfigAsync(ModType type, TimeSpan t) => Inner.GetModuleConfigAsync(type, t);
        public Task<Channel?> GetChannelAsync(int index, TimeSpan t) => Inner.GetChannelAsync(index, t);
        public Task<string?> GetRingtoneAsync(TimeSpan t) => Inner.GetRingtoneAsync(t);
        public Task<string?> GetCannedMessagesAsync(TimeSpan t) => Inner.GetCannedMessagesAsync(t);
        public Task<DeviceConnectionStatus?> GetConnectionStatusAsync(TimeSpan t) => Inner.GetConnectionStatusAsync(t);
        public Task<ConfigWriteResult> BeginEditAsync() => Inner.BeginEditAsync();
        public Task<ConfigWriteResult> CommitEditAsync() => Inner.CommitEditAsync();
        public Task<ConfigWriteResult> SetOwnerAsync(User owner) => Inner.SetOwnerAsync(owner);
        public Task<ConfigWriteResult> SetConfigAsync(Config config) => Inner.SetConfigAsync(config);
        public Task<ConfigWriteResult> SetModuleConfigAsync(ModuleConfig config) => Inner.SetModuleConfigAsync(config);
        public Task<ConfigWriteResult> SetChannelAsync(Channel channel) => Inner.SetChannelAsync(channel);
        public Task<ConfigWriteResult> SetRingtoneAsync(string rtttl) => Inner.SetRingtoneAsync(rtttl);
        public Task<ConfigWriteResult> SetCannedMessagesAsync(string messages) => Inner.SetCannedMessagesAsync(messages);
        public Task<ConfigWriteResult> SetFixedPositionAsync(int lat, int lon, int alt) => Inner.SetFixedPositionAsync(lat, lon, alt);
        public Task<ConfigWriteResult> RemoveFixedPositionAsync() => Inner.RemoveFixedPositionAsync();
        public Task<ConfigWriteResult> RebootAsync(int seconds) => Inner.RebootAsync(seconds);
        public Task<ConfigWriteResult> ShutdownAsync(int seconds) => Inner.ShutdownAsync(seconds);
        public Task<ConfigWriteResult> FactoryResetConfigAsync() => Inner.FactoryResetConfigAsync();
        public Task<ConfigWriteResult> FactoryResetDeviceAsync() => Inner.FactoryResetDeviceAsync();
        public Task<ConfigWriteResult> ResetNodeDbAsync(bool keepFavorites) => Inner.ResetNodeDbAsync(keepFavorites);
    }

    [Fact]
    public void Licensed_operation_on_our_own_node_is_switched_on_with_the_call_sign()
    {
        var node = new HamCapableNode();
        var lora = node.Inner.Configs[CfgType.LoraConfig].Lora;
        WithWindow(node, win =>
        {
            var panel = Get<StackPanel>(win, "HamCallSignPanel");
            Assert.Equal(Visibility.Collapsed, panel.Visibility);
            Get<CheckBox>(win, "IsLicensedCheckBox").IsChecked = true;
            Assert.Equal(Visibility.Visible, panel.Visibility);

            // without a call sign nothing is sent
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("User", error!.Page);
            Assert.Contains("Rufzeichen", error.Message);

            Get<TextBox>(win, "HamCallSignTextBox").Text = "DL1ABC";
            var plan = win.BuildSavePlan(out error);
            Assert.Null(error);
            Assert.True(plan!.Warnings.HasFlag(NodeConfigWindow.SaveWarning.LicensedOn));   // the question stays
            Assert.True(plan.HamMode);
            plan.Sections.RunAsync(node).GetAwaiter().GetResult();

            // set_ham_mode alone: no set_owner, the names travel in the message
            Assert.Equal(new[] { "begin", "ham", "commit" }, node.Inner.Writes.Select(w => w.Verb));
            var ham = (HamParameters)node.Inner.Writes[1].Message!;
            Assert.Equal("DL1ABC", ham.CallSign);
            Assert.Equal("Relais Nord", ham.LongName);            // the firmware makes "DL1ABC//Relais Nord" of it
            Assert.Equal("RNOR", ham.ShortName);
            Assert.Equal(lora.TxPower, ham.TxPower);              // the node's own values go back to it,
            Assert.Equal(lora.OverrideFrequency, ham.Frequency);  // as the Android app sends them
            Assert.Equal("DL1ABC//Relais Nord", Get<TextBox>(win, "LongNameTextBox").Text);
            Assert.Equal(Visibility.Collapsed, panel.Visibility); // licensed now: no second onboarding

            // what was written is the new base
            node.Inner.Writes.Clear();
            plan = win.BuildSavePlan(out error);
            Assert.True(plan!.Sections.NothingToWrite);
        });
    }

    [Fact]
    public void Other_changes_of_the_user_page_follow_the_call_sign_as_the_owner_record()
    {
        var node = new HamCapableNode();
        WithWindow(node, win =>
        {
            Get<CheckBox>(win, "IsLicensedCheckBox").IsChecked = true;
            Get<TextBox>(win, "HamCallSignTextBox").Text = "DL1ABC";
            Get<TextBox>(win, "LongNameTextBox").Text = "DL1ABC";                 // the call sign as the whole name
            Get<CheckBox>(win, "IsUnmessagableCheckBox").IsChecked = true;        // set_ham_mode does not know this one

            var plan = win.BuildSavePlan(out var error);
            Assert.Null(error);
            plan!.Sections.RunAsync(node).GetAwaiter().GetResult();
            Assert.Equal(new[] { "begin", "ham", "owner", "commit" }, node.Inner.Writes.Select(w => w.Verb));
            Assert.Equal("", ((HamParameters)node.Inner.Writes[1].Message!).LongName);
            var owner = (User)node.Inner.Writes[2].Message!;
            Assert.Equal("DL1ABC", owner.LongName);
            Assert.True(owner.IsLicensed);
            Assert.True(owner.IsUnmessagable);
        });

        // a name that does not fit behind the call sign is refused, not cut
        var second = new HamCapableNode();
        WithWindow(second, win =>
        {
            Get<CheckBox>(win, "IsLicensedCheckBox").IsChecked = true;
            Get<TextBox>(win, "HamCallSignTextBox").Text = "DL1ABC";
            Get<TextBox>(win, "LongNameTextBox").Text = "Relais Nord am Berg";    // 19 bytes, room for 14
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Contains("14", error!.Message);
            Assert.Empty(second.Inner.Writes);
        });
    }

    [Fact]
    public void A_node_that_does_not_take_the_call_sign_message_gets_the_owner_record_as_before()
    {
        // the node in memory of the other tests stands for a target without set_ham_mode (a remote node)
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Get<CheckBox>(win, "IsLicensedCheckBox").IsChecked = true;
            Assert.Equal(Visibility.Collapsed, Get<StackPanel>(win, "HamCallSignPanel").Visibility);
            var plan = win.BuildSavePlan(out var error);
            Assert.Null(error);
            Assert.False(plan!.HamMode);
            plan.Sections.RunAsync(node).GetAwaiter().GetResult();
            Assert.Equal(new[] { "begin", "owner", "commit" }, node.Writes.Select(w => w.Verb));
        });
    }

    [Fact]
    public void Removing_the_admin_key_this_client_uses_from_a_remote_node_is_asked_and_only_saved_alone()
    {
        var node = new HamCapableNode { Local = false };
        var security = node.Inner.Configs[CfgType.SecurityConfig].Security;
        node.AdminKey = security.AdminKey[0].ToByteArray();
        WpfTestApp.Run(() =>
        {
            var win = new NodeConfigWindow(node);
            var dialogs = new List<string>();
            win.Dialog = (text, _, buttons, _) => { dialogs.Add(text); return buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Yes; };
            win.Show();
            try
            {
                void Run(Task task)
                {
                    var until = DateTime.UtcNow.AddSeconds(20);
                    while (!task.IsCompleted && DateTime.UtcNow < until)
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Assert.True(task.IsCompleted);
                }
                Run(win.ReadPageAsync("Security"));
                Run(win.ReadPageAsync("Device"));
                Get<TextBox>(win, "SecAdminKey1TextBox").Text = "";
                var led = Get<CheckBox>(win, "LedHeartbeatCheckBox");
                led.IsChecked = led.IsChecked != true;

                var plan = win.BuildSavePlan(out var error);
                Assert.Null(error);
                Assert.True(plan!.Warnings.HasFlag(NodeConfigWindow.SaveWarning.RemovesOwnAdminKey));
                Assert.True(plan.Sections.ToWrite.Single(s => s.Page == "Security").EndsAccess);

                // together with another page: refused, nothing sent (the node would not take the commit any more)
                Run(win.SaveNowAsync());
                Assert.Empty(node.Inner.Writes);
                Assert.Equal((string)Application.Current.FindResource("StrRa2AloneAdminKey"), dialogs[^1]);

                // alone: asked first, then the security section on its own, without begin and commit
                led.IsChecked = led.IsChecked != true;
                dialogs.Clear();
                Run(win.SaveNowAsync());
                Assert.Equal((string)Application.Current.FindResource("StrRa2AskRemoveOwnKey"), dialogs[0]);
                var write = Assert.Single(node.Inner.Writes);
                Assert.Equal("Security", write.Verb);
                Assert.Empty(((Config)write.Message!).Security.AdminKey);
                Assert.Equal("Stale", win.PageStateName("Security"));
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public async Task Our_own_node_gets_set_ham_mode_on_the_wire()
    {
        var connection = new FakeConnectionService();
        var service = new MeshtasticProtocolService(connection);
        connection.Receive(RemoteAdmin2Target.Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = RemoteAdmin2Target.Me } }));
        connection.Receive(RemoteAdmin2Target.Frame(new FromRadio
        {
            Packet = new MeshPacket
            {
                From = RemoteAdmin2Target.Me, To = RemoteAdmin2Target.Me, Id = 77,
                Decoded = new Data
                {
                    Portnum = PortNum.AdminApp,
                    Payload = new AdminMessage
                    {
                        SessionPasskey = ByteString.CopyFrom(1, 2, 3, 4, 5, 6, 7, 8),
                        GetConfigResponse = new Config { Sessionkey = new Config.Types.SessionkeyConfig() },
                    }.ToByteString(),
                },
            },
        }));
        INodeConfigTarget target = new LocalNodeConfigTarget(service);
        Assert.True(target.TakesHamMode);
        var parameters = new HamParameters { CallSign = "DL1ABC", LongName = "Dachboden", ShortName = "DL1A", TxPower = 20, Frequency = 433.65f };
        var result = await target.SetHamModeAsync(parameters)!;
        Assert.Equal(ConfigWriteStatus.Sent, result.Status);

        var sent = connection.Written.Select(frame => ToRadio.Parser.ParseFrom(frame.AsSpan(4).ToArray()))
            .Where(r => r.PayloadVariantCase == ToRadio.PayloadVariantOneofCase.Packet && r.Packet.Decoded?.Portnum == PortNum.AdminApp)
            .Select(r => AdminMessage.Parser.ParseFrom(r.Packet.Decoded.Payload))
            .Single(m => m.PayloadVariantCase == Kind.SetHamMode);
        Assert.Equal(parameters, sent.SetHamMode);
    }
}
