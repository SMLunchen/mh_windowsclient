using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Google.Protobuf;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using Xunit;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;
using Role = Meshtastic.Protobufs.Config.Types.DeviceConfig.Types.Role;

namespace MeshhessenClient.Tests;

/// <summary>
/// The node settings window against a node in memory. The user's worry about "save only what changed" is
/// the centre here: for every section, changing one field writes that whole section, with every other field
/// of it exactly as the node had it (also the ones the window has no control for), and nothing else; and
/// changing nothing writes nothing.
/// </summary>
public class NodeSettingsWindowTests
{
    /// <summary>Opens the window on <paramref name="node"/>, waits until it has read everything, runs the
    /// body, closes the window.</summary>
    private static void WithWindow(FakeNodeConfigTarget node, Action<NodeConfigWindow> body) => WpfTestApp.Run(() =>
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
        win.FindName(name) as T ?? throw new InvalidOperationException($"{name} not found as {typeof(T).Name}");

    private static void Toggle(NodeConfigWindow win, string name)
    {
        var box = Get<CheckBox>(win, name);
        box.IsChecked = box.IsChecked != true;
    }

    private static void Type(NodeConfigWindow win, string name, string text) => Get<TextBox>(win, name).Text = text;

    private static void Select(NodeConfigWindow win, string name, int tag)
    {
        var combo = Get<ComboBox>(win, name);
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().First(i => (i.Tag as string) == tag.ToString() || (i.Tag is int n && n == tag));
    }

    private static SettingsSavePlan.Outcome Save(NodeConfigWindow win, FakeNodeConfigTarget node)
    {
        var plan = win.BuildSavePlan(out var error);
        Assert.True(plan != null, "the form was refused: " + error?.Message);
        return plan!.Sections.RunAsync(node).GetAwaiter().GetResult();
    }

    // ── nothing changed ─────────────────────────────────────────────────────

    [Fact]
    public void Opening_and_saving_without_a_change_writes_nothing()
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Assert.Empty(win.MissingSections);
            var plan = win.BuildSavePlan(out var error);
            Assert.Null(error);
            Assert.True(plan!.Sections.NothingToWrite,
                "sections that count as changed without a change: " + string.Join(", ", plan.Sections.ToWrite.Select(s => s.Name)));
            Assert.Equal(NodeConfigWindow.SaveWarning.None, plan.Warnings);
            Save(win, node);
            Assert.Empty(node.Writes);
        });
    }

    // ── one field, one whole section ────────────────────────────────────────

    public static IEnumerable<object[]> OneFieldPerSection() => new[]
    {
        new object[] { "owner" }, new object[] { "Device" }, new object[] { "Position" }, new object[] { "Power" },
        new object[] { "Network" }, new object[] { "Display" }, new object[] { "Bluetooth" }, new object[] { "Lora" },
        new object[] { "Security" }, new object[] { "Mqtt" }, new object[] { "Telemetry" }, new object[] { "NeighborInfo" },
        new object[] { "StoreForward" }, new object[] { "ExternalNotification" }, new object[] { "CannedMessage" },
        new object[] { "RangeTest" }, new object[] { "Serial" }, new object[] { "MeshBeacon" }, new object[] { "Audio" },
        new object[] { "RemoteHardware" }, new object[] { "AmbientLighting" }, new object[] { "DetectionSensor" },
        new object[] { "Paxcounter" }, new object[] { "Tak" }, new object[] { "TrafficManagement" },
    };

    [Theory]
    [MemberData(nameof(OneFieldPerSection))]
    public void One_changed_field_writes_its_whole_section_with_everything_else_intact_and_nothing_more(string section)
    {
        var node = FakeNodeConfigTarget.Full();
        IMessage expected = null!;
        Action<NodeConfigWindow> change = null!;

        // what the node holds, with exactly the one field changed that the form changes
        void Cfg(CfgType type, Action<Config> edit, Action<NodeConfigWindow> act) { var c = node.Configs[type].Clone(); edit(c); expected = c; change = act; }
        void Mod(ModType type, Action<ModuleConfig> edit, Action<NodeConfigWindow> act) { var m = node.Modules[type].Clone(); edit(m); expected = m; change = act; }

        switch (section)
        {
            case "owner": { var o = node.Owner!.Clone(); o.LongName = "Relais Süd"; expected = o; change = w => Type(w, "LongNameTextBox", "Relais Süd"); break; }
            case "Device": Cfg(CfgType.DeviceConfig, c => c.Device.LedHeartbeatDisabled = false, w => Toggle(w, "LedHeartbeatCheckBox")); break;
            case "Position": Cfg(CfgType.PositionConfig, c => c.Position.PositionBroadcastSmartEnabled = false, w => Toggle(w, "SmartBroadcastCheckBox")); break;
            case "Power": Cfg(CfgType.PowerConfig, c => c.Power.IsPowerSaving = false, w => Toggle(w, "PowerSavingCheckBox")); break;
            case "Network": Cfg(CfgType.NetworkConfig, c => c.Network.EthEnabled = false, w => Toggle(w, "EthEnabledCheckBox")); break;
            case "Display": Cfg(CfgType.DisplayConfig, c => c.Display.FlipScreen = false, w => Toggle(w, "FlipScreenCheckBox")); break;
            case "Bluetooth": Cfg(CfgType.BluetoothConfig, c => c.Bluetooth.Enabled = false, w => Toggle(w, "BtEnabledCheckBox")); break;
            case "Lora": Cfg(CfgType.LoraConfig, c => c.Lora.HopLimit = 5, w => Type(w, "HopLimitTextBox", "5")); break;
            case "Security": Cfg(CfgType.SecurityConfig, c => c.Security.DebugLogApiEnabled = false, w => Toggle(w, "SecDebugLogCheckBox")); break;
            case "Mqtt": Mod(ModType.MqttConfig, m => m.Mqtt.TlsEnabled = false, w => Toggle(w, "MqttTlsCheckBox")); break;
            case "Telemetry": Mod(ModType.TelemetryConfig, m => m.Telemetry.DeviceTelemetryEnabled = false, w => Toggle(w, "DeviceTelemetryEnabledCheckBox")); break;
            case "NeighborInfo": Mod(ModType.NeighborinfoConfig, m => m.NeighborInfo.TransmitOverLora = false, w => Toggle(w, "NiTransmitLoraCheckBox")); break;
            case "StoreForward": Mod(ModType.StoreforwardConfig, m => m.StoreForward.IsServer = false, w => Toggle(w, "SfIsServerCheckBox")); break;
            case "ExternalNotification": Mod(ModType.ExtnotifConfig, m => m.ExternalNotification.UsePwm = false, w => Toggle(w, "EnUsePwmCheckBox")); break;
            case "CannedMessage": Mod(ModType.CannedmsgConfig, m => m.CannedMessage.SendBell = false, w => Toggle(w, "CmSendBellCheckBox")); break;
            case "RangeTest": Mod(ModType.RangetestConfig, m => m.RangeTest.ClearOnReboot = false, w => Toggle(w, "RtClearOnRebootCheckBox")); break;
            case "Serial": Mod(ModType.SerialConfig, m => m.Serial.OverrideConsoleSerialPort = false, w => Toggle(w, "SerOverrideConsoleCheckBox")); break;
            case "MeshBeacon": Mod(ModType.MeshbeaconConfig, m => m.MeshBeacon.BroadcastIntervalSecs = 7200, w => Type(w, "MbIntervalTextBox", "2h")); break;
            case "Audio": Mod(ModType.AudioConfig, m => m.Audio.Codec2Enabled = false, w => Toggle(w, "AuEnabledCheckBox")); break;
            case "RemoteHardware": Mod(ModType.RemotehardwareConfig, m => m.RemoteHardware.Enabled = false, w => Toggle(w, "RhEnabledCheckBox")); break;
            case "AmbientLighting": Mod(ModType.AmbientlightingConfig, m => m.AmbientLighting.LedState = false, w => Toggle(w, "AlLedStateCheckBox")); break;
            case "DetectionSensor": Mod(ModType.DetectionsensorConfig, m => m.DetectionSensor.SendBell = false, w => Toggle(w, "DsBellCheckBox")); break;
            case "Paxcounter": Mod(ModType.PaxcounterConfig, m => m.Paxcounter.Enabled = false, w => Toggle(w, "PxEnabledCheckBox")); break;
            case "Tak": Mod(ModType.TakConfig, m => m.Tak.Team = Team.Red, w => Select(w, "TakTeamCombo", (int)Team.Red)); break;
            case "TrafficManagement": Mod(ModType.TrafficmanagementConfig, m => m.TrafficManagement.RateLimitMaxPackets = 7, w => Type(w, "TmRatePacketsTextBox", "7")); break;
            default: throw new InvalidOperationException(section);
        }

        WithWindow(node, win =>
        {
            change(win);
            var outcome = Save(win, node);

            // exactly one section between begin and commit
            Assert.Equal(new[] { "begin", section, "commit" }, node.Writes.Select(w => w.Verb));
            Assert.Single(outcome.Written);
            // byte for byte: what the node had, plus the one change
            Assert.Equal(expected.ToByteArray(), node.Writes[1].Message!.ToByteArray());

            // what was written is the new base: a second save has nothing to do
            node.Writes.Clear();
            Save(win, node);
            Assert.Empty(node.Writes);
        });
    }

    [Fact]
    public void A_channel_row_writes_the_nodes_own_channel_with_only_the_three_fields_touched()
    {
        var node = FakeNodeConfigTarget.Full();
        var expected = node.Channels[1].Clone();
        expected.Settings.UplinkEnabled = true;
        WithWindow(node, win =>
        {
            Toggle(win, "Ch1Uplink");
            Save(win, node);
            Assert.Equal(new[] { "begin", "channel", "commit" }, node.Writes.Select(w => w.Verb));
            var written = (Channel)node.Writes[1].Message!;
            Assert.Equal(expected.ToByteArray(), written.ToByteArray());
            Assert.Equal("Privat", written.Settings.Name);          // name, key, id and mute stay (#69)
            Assert.True(written.Settings.ModuleSettings.IsMuted);

            // a disabled channel cannot be edited here and is never written
            Assert.False(Get<CheckBox>(win, "Ch2Uplink").IsEnabled);
            Assert.False(Get<ComboBox>(win, "Ch2Precision").IsEnabled);
            Assert.True(Get<CheckBox>(win, "Ch1Uplink").IsEnabled);
        });
    }

    [Fact]
    public void Several_changed_pages_go_out_in_the_fixed_order_with_lora_late_and_security_last()
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Toggle(win, "SecDebugLogCheckBox");
            Type(win, "HopLimitTextBox", "5");
            Toggle(win, "MqttTlsCheckBox");
            Toggle(win, "Ch1Uplink");
            Toggle(win, "LedHeartbeatCheckBox");
            Type(win, "LongNameTextBox", "Relais Süd");
            Save(win, node);
            Assert.Equal(new[] { "begin", "owner", "Device", "Mqtt", "channel", "Lora", "Security", "commit" }, node.Writes.Select(w => w.Verb));
        });
    }

    // ── values survive the round trip ───────────────────────────────────────

    [Fact]
    public void Floats_and_never_survive_load_and_save_and_are_shown_readably()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Configs[CfgType.LoraConfig].Lora.OverrideFrequency = 869.4625f;
        node.Configs[CfgType.PowerConfig].Power.AdcMultiplierOverride = 3.245f;
        node.Configs[CfgType.PowerConfig].Power.SdsSecs = uint.MaxValue;
        node.Configs[CfgType.DeviceConfig].Device.NodeInfoBroadcastSecs = int.MaxValue;
        node.Configs[CfgType.BluetoothConfig].Bluetooth.FixedPin = 12345;
        WithWindow(node, win =>
        {
            Assert.Equal("869.4625", Get<TextBox>(win, "LoraOverrideFreqTextBox").Text);   // was 869.463
            Assert.Equal("3.245", Get<TextBox>(win, "AdcMultTextBox").Text);              // was 3.25
            Assert.Equal("nie", Get<TextBox>(win, "SdsSecsTextBox").Text);                // was 4294967295
            Assert.Equal("nie", Get<TextBox>(win, "NodeInfoIntervalTextBox").Text);       // was 24855d 3h 14m 7s
            Assert.Equal("012345", Get<TextBox>(win, "BtFixedPinTextBox").Text);

            // another field of the same sections changes: the floats and "never" go back as they came
            Toggle(win, "TxEnabledCheckBox");
            Toggle(win, "PowerSavingCheckBox");
            Toggle(win, "LedHeartbeatCheckBox");
            Save(win, node);
            var lora = ((Config)node.Writes.Single(w => w.Verb == "Lora").Message!).Lora;
            var power = ((Config)node.Writes.Single(w => w.Verb == "Power").Message!).Power;
            var device = ((Config)node.Writes.Single(w => w.Verb == "Device").Message!).Device;
            Assert.Equal(BitConverter.SingleToInt32Bits(869.4625f), BitConverter.SingleToInt32Bits(lora.OverrideFrequency));
            Assert.Equal(BitConverter.SingleToInt32Bits(3.245f), BitConverter.SingleToInt32Bits(power.AdcMultiplierOverride));
            Assert.Equal(uint.MaxValue, power.SdsSecs);
            Assert.Equal((uint)int.MaxValue, device.NodeInfoBroadcastSecs);
        });
    }

    [Fact]
    public void A_decimal_typed_with_a_comma_is_written_as_the_number_it_means()
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Type(win, "LoraOverrideFreqTextBox", "869,525");
            Type(win, "AdcMultTextBox", "3,2");
            Type(win, "NodeInfoIntervalTextBox", "1,5h");
            Save(win, node);
            Assert.Equal(869.525f, ((Config)node.Writes.Single(w => w.Verb == "Lora").Message!).Lora.OverrideFrequency);
            Assert.Equal(3.2f, ((Config)node.Writes.Single(w => w.Verb == "Power").Message!).Power.AdcMultiplierOverride);
            Assert.Equal(5400u, ((Config)node.Writes.Single(w => w.Verb == "Device").Message!).Device.NodeInfoBroadcastSecs);
        });
    }

    // ── input is checked before anything is written ─────────────────────────

    [Theory]
    [InlineData("HopLimitTextBox", "8", "Lora")]                 // 0 to 7
    [InlineData("HopLimitTextBox", "drei", "Lora")]              // used to be written as 3
    [InlineData("HopLimitTextBox", "", "Lora")]
    [InlineData("TxPowerTextBox", "99", "Lora")]
    [InlineData("LoraOverrideFreqTextBox", "869.525.1", "Lora")]
    [InlineData("ButtonGpioTextBox", "300", "Device")]           // GPIO 0 to 255
    [InlineData("ButtonGpioTextBox", "x", "Device")]             // used to be written as 0
    [InlineData("NodeInfoIntervalTextBox", "5 Stunden", "Device")]
    [InlineData("ShutdownAfterSecsTextBox", "10", "Power")]      // 0 or at least 30 s
    [InlineData("BtFixedPinTextBox", "1234", "Bluetooth")]       // exactly six digits
    [InlineData("AdcMultTextBox", "1.234,5", "Power")]
    [InlineData("BatteryInaAddrTextBox", "0x1FF", "Power")]
    [InlineData("AlCurrentTextBox", "32", "AmbientLighting")]    // used to be cut to 31 without a word
    [InlineData("MbIntervalTextBox", "10m", "MeshBeacon")]       // at least one hour
    [InlineData("TmNodeinfoHopsTextBox", "4", "TrafficManagement")]
    [InlineData("Ipv4IpTextBox", "192.168.1", "Network")]
    public void A_field_that_cannot_be_read_or_is_out_of_range_stops_the_save_and_names_its_page(string box, string text, string page)
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Type(win, box, text);
            var plan = win.BuildSavePlan(out var error);
            Assert.Null(plan);
            Assert.NotNull(error);
            Assert.Equal(page, error!.Page);
            Assert.Same(Get<TextBox>(win, box), error.Field);
            Assert.False(string.IsNullOrWhiteSpace(error.Message));
            Assert.Empty(node.Writes);
        });
    }

    [Theory]
    [InlineData("MqttAddressTextBox", 64, "Mqtt")]
    [InlineData("MqttUsernameTextBox", 64, "Mqtt")]
    [InlineData("MqttPasswordBox", 32, "Mqtt")]
    [InlineData("MqttRootTextBox", 32, "Mqtt")]
    [InlineData("NtpServerTextBox", 33, "Network")]
    [InlineData("RsyslogServerTextBox", 33, "Network")]
    [InlineData("TzdefTextBox", 65, "Device")]
    [InlineData("LongNameTextBox", 25, "User")]
    [InlineData("ShortNameTextBox", 5, "User")]
    public void A_text_one_byte_over_the_firmwares_limit_is_refused_not_sent(string box, int bytes, string page)
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Get<TextBox>(win, box).MaxLength = 0;      // the limit that counts is bytes, checked on save
            Type(win, box, new string('a', bytes));
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal(page, error!.Page);

            // one byte less fits
            Type(win, box, new string('a', bytes - 1));
            Assert.NotNull(win.BuildSavePlan(out error));
            Assert.Null(error);
        });
    }

    [Fact]
    public void Umlauts_count_as_the_bytes_they_are()
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Type(win, "LongNameTextBox", new string('ä', 13));   // 13 characters, 26 bytes; firmware 2.8 takes 24
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("User", error!.Page);
        });
    }

    [Fact]
    public void An_empty_name_is_refused()
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Type(win, "ShortNameTextBox", "  ");
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("User", error!.Page);
            Type(win, "ShortNameTextBox", "RN");
            Type(win, "LongNameTextBox", "");
            Assert.Null(win.BuildSavePlan(out error));
            Assert.Equal("User", error!.Page);
        });
    }

    [Fact]
    public void A_typo_in_an_admin_key_stops_the_save_and_a_good_key_is_written()
    {
        var node = FakeNodeConfigTarget.Full();
        byte[] second = Enumerable.Repeat((byte)0x42, 32).ToArray();
        WithWindow(node, win =>
        {
            string first = Get<TextBox>(win, "SecAdminKey1TextBox").Text;
            Type(win, "SecAdminKey2TextBox", Convert.ToBase64String(second)[..^3]);
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("Security", error!.Page);
            Assert.Same(Get<TextBox>(win, "SecAdminKey2TextBox"), error.Field);

            Type(win, "SecAdminKey2TextBox", Convert.ToHexString(second));
            Save(win, node);
            var security = ((Config)node.Writes.Single(w => w.Verb == "Security").Message!).Security;
            Assert.Equal(2, security.AdminKey.Count);
            Assert.Equal(first, Convert.ToBase64String(security.AdminKey[0].ToByteArray()));
            Assert.Equal(second, security.AdminKey[1].ToByteArray());
        });
    }

    // ── fixed position ──────────────────────────────────────────────────────

    [Fact]
    public void New_coordinates_go_out_as_set_fixed_position_before_the_position_section()
    {
        var node = FakeNodeConfigTarget.Full();
        node.KnownPosition = (505528001, 96753003, 312);
        WithWindow(node, win =>
        {
            Assert.Equal("50.5528001", Get<TextBox>(win, "FixedLatTextBox").Text);
            Type(win, "FixedLatTextBox", "50,6");
            Save(win, node);
            // as the Android position page does: the coordinates, then the section, always together
            Assert.Equal(new[] { "begin", "fixed", "Position", "commit" }, node.Writes.Select(w => w.Verb));
            var at = (Position)node.Writes[1].Message!;
            Assert.Equal(506000000, at.LatitudeI);
            Assert.Equal(96753003, at.LongitudeI);
            Assert.Equal(312, at.Altitude);
            Assert.Equal(node.Configs[CfgType.PositionConfig].ToByteArray(), node.Writes[2].Message!.ToByteArray());
        });
    }

    [Fact]
    public void Unticking_fixed_position_sends_remove_fixed_position()
    {
        var node = FakeNodeConfigTarget.Full();
        node.KnownPosition = (505528001, 96753003, 312);
        WithWindow(node, win =>
        {
            Toggle(win, "FixedPositionCheckBox");
            Save(win, node);
            Assert.Equal(new[] { "begin", "unfixed", "Position", "commit" }, node.Writes.Select(w => w.Verb));
            Assert.False(((Config)node.Writes[2].Message!).Position.FixedPosition);
        });
    }

    [Fact]
    public void Ticking_fixed_position_without_coordinates_is_an_error_not_a_silent_flag()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Configs[CfgType.PositionConfig].Position.FixedPosition = false;
        WithWindow(node, win =>
        {
            Toggle(win, "FixedPositionCheckBox");
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("Position", error!.Page);

            Type(win, "FixedLatTextBox", "50,123");
            Type(win, "FixedLonTextBox", "8.654");
            Save(win, node);
            Assert.Equal(new[] { "begin", "fixed", "Position", "commit" }, node.Writes.Select(w => w.Verb));
            Assert.Equal(501230000, ((Position)node.Writes[1].Message!).LatitudeI);
        });
    }

    [Fact]
    public void A_fixed_node_whose_coordinates_are_unknown_can_still_be_saved()
    {
        var node = FakeNodeConfigTarget.Full();       // fixed_position is on, no position known
        WithWindow(node, win =>
        {
            Toggle(win, "SmartBroadcastCheckBox");
            Save(win, node);
            Assert.Equal(new[] { "begin", "Position", "commit" }, node.Writes.Select(w => w.Verb));
        });
    }

    // ── dangerous switches ──────────────────────────────────────────────────

    [Fact]
    public void Licensed_mode_router_roles_and_managed_mode_are_flagged_for_a_question()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Configs[CfgType.DeviceConfig].Device.Role = Role.Client;
        node.Configs[CfgType.SecurityConfig].Security.IsManaged = false;
        WithWindow(node, win =>
        {
            Toggle(win, "IsLicensedCheckBox");
            Select(win, "RoleComboBox", (int)Role.Router);
            Toggle(win, "SecIsManagedCheckBox");
            var plan = win.BuildSavePlan(out var error);
            Assert.Null(error);
            Assert.True(plan!.Warnings.HasFlag(NodeConfigWindow.SaveWarning.LicensedOn));
            Assert.True(plan.Warnings.HasFlag(NodeConfigWindow.SaveWarning.RouterRole));
            Assert.True(plan.Warnings.HasFlag(NodeConfigWindow.SaveWarning.ManagedOn));
            Assert.False(plan.Warnings.HasFlag(NodeConfigWindow.SaveWarning.RepeaterRole));

            Select(win, "RoleComboBox", (int)Role.Repeater);
            plan = win.BuildSavePlan(out _);
            Assert.True(plan!.Warnings.HasFlag(NodeConfigWindow.SaveWarning.RepeaterRole));
            Assert.False(plan.Warnings.HasFlag(NodeConfigWindow.SaveWarning.RouterRole));
        });
    }

    [Fact]
    public void Managed_mode_without_an_admin_key_is_refused_in_the_client()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Configs[CfgType.SecurityConfig].Security.IsManaged = false;
        node.Configs[CfgType.SecurityConfig].Security.AdminKey.Clear();
        WithWindow(node, win =>
        {
            Toggle(win, "SecIsManagedCheckBox");
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("Security", error!.Page);
        });
    }

    [Fact]
    public void A_role_change_writes_the_device_section_only_so_the_firmwares_role_defaults_stay()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Configs[CfgType.DeviceConfig].Device.Role = Role.Client;
        WithWindow(node, win =>
        {
            Select(win, "RoleComboBox", (int)Role.Sensor);
            Save(win, node);
            // installRoleDefaults() changes telemetry, position and the owner on the node; none of them is
            // overwritten with what this window read before
            Assert.Equal(new[] { "begin", "Device", "commit" }, node.Writes.Select(w => w.Verb));
            Assert.Equal(Role.Sensor, ((Config)node.Writes[1].Message!).Device.Role);
        });
    }

    [Fact]
    public void Deprecated_entries_stay_in_the_lists_and_say_what_they_are()
    {
        WithWindow(FakeNodeConfigTarget.Full(), win =>
        {
            string Item(string combo, int tag) =>
                (string)Get<ComboBox>(win, combo).Items.OfType<ComboBoxItem>().First(i => (i.Tag as string) == tag.ToString()).Content;
            Assert.Equal("REPEATER (veraltet)", Item("RoleComboBox", 4));
            Assert.Equal("ROUTER_CLIENT (veraltet)", Item("RoleComboBox", 3));
            Assert.Equal("ALL_SKIP_DECODING (veraltet)", Item("RebroadcastComboBox", 1));
            Assert.Equal("UA_868 (veraltet)", Item("LoraRegionComboBox", 15));
            Assert.Equal("CODEC2_700 (veraltet)", Item("AuBitrateCombo", 7));
            Assert.Equal("CODEC2_700B (veraltet)", Item("AuBitrateCombo", 8));
            Assert.Equal("ROUTER", Item("RoleComboBox", 2));
            Assert.Contains("veraltet", (string)Get<CheckBox>(win, "MqttJsonCheckBox").Content);
            Assert.Contains("veraltet", (string)Get<CheckBox>(win, "CmEnabledCheckBox").Content);
            Assert.Contains("veraltet", (string)Get<CheckBox>(win, "CompassNorthTopCheckBox").Content);
        });
    }

    // ── LoRa without a preset, presets per region ───────────────────────────

    [Fact]
    public void Without_a_preset_the_three_radio_values_are_shown_and_have_to_be_set()
    {
        var node = FakeNodeConfigTarget.Full();
        var lora = node.Configs[CfgType.LoraConfig].Lora;
        lora.Bandwidth = 0; lora.SpreadFactor = 11; lora.CodingRate = 5;
        WithWindow(node, win =>
        {
            Assert.Equal(Visibility.Collapsed, Get<Border>(win, "LoraManualPanel").Visibility);
            Toggle(win, "LoraUsePresetCheckBox");
            Assert.Equal(Visibility.Visible, Get<Border>(win, "LoraManualPanel").Visibility);

            // bandwidth still 0: the firmware would fall back to its own values and the node would leave the mesh
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("Lora", error!.Page);

            Type(win, "LoraBandwidthTextBox", "125");
            Type(win, "LoraSpreadFactorTextBox", "10");
            Save(win, node);
            var written = ((Config)node.Writes.Single(w => w.Verb == "Lora").Message!).Lora;
            Assert.False(written.UsePreset);
            Assert.Equal(125u, written.Bandwidth);
            Assert.Equal(10u, written.SpreadFactor);
            Assert.Equal(5u, written.CodingRate);
        });
    }

    [Fact]
    public void A_preset_the_region_does_not_allow_is_marked_and_refused()
    {
        var node = FakeNodeConfigTarget.Full();
        var lora = node.Configs[CfgType.LoraConfig].Lora;
        lora.Region = Region.Eu868; lora.ModemPreset = ModemPreset.LongFast; lora.UsePreset = true;
        var map = new LoRaRegionPresetMap();
        var eu = new LoRaPresetGroup { DefaultPreset = ModemPreset.LongFast };
        eu.Presets.AddRange(new[] { ModemPreset.LongFast, ModemPreset.MediumFast });
        map.Groups.Add(eu);
        map.RegionGroups.Add(new LoRaRegionPresets { Region = Region.Eu868, GroupIndex = 0 });
        node.RegionPresets = map;

        WithWindow(node, win =>
        {
            var presets = Get<ComboBox>(win, "LoraPresetComboBox").Items.OfType<ComboBoxItem>().ToList();
            string Label(ModemPreset p) => (string)presets.First(i => (i.Tag as string) == ((int)p).ToString()).Content;
            Assert.Equal("MEDIUM_FAST", Label(ModemPreset.MediumFast));
            Assert.Contains("in dieser Region nicht erlaubt", Label(ModemPreset.ShortTurbo));

            Select(win, "LoraPresetComboBox", (int)ModemPreset.ShortTurbo);
            Assert.Equal(Visibility.Visible, Get<TextBlock>(win, "LoraPresetRegionHint").Visibility);
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("Lora", error!.Page);

            Select(win, "LoraPresetComboBox", (int)ModemPreset.MediumFast);
            Assert.Equal(Visibility.Collapsed, Get<TextBlock>(win, "LoraPresetRegionHint").Visibility);
            Assert.NotNull(win.BuildSavePlan(out error));

            // another region: the map has no rule for it, nothing is marked
            Select(win, "LoraRegionComboBox", (int)Region.Us);
            Assert.Equal("SHORT_TURBO", Label(ModemPreset.ShortTurbo));
        });
    }

    // ── what did not load, what the build lacks ─────────────────────────────

    [Fact]
    public void Sections_that_did_not_answer_are_named_and_never_written()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Modules.Remove(ModType.MqttConfig);
        node.Configs.Remove(CfgType.PowerConfig);
        node.Owner = null;
        WithWindow(node, win =>
        {
            Assert.Equal(new[] { "Benutzer", "Energie", "MQTT" }, win.MissingSections);
            string status = Get<TextBlock>(win, "StatusText").Text;
            Assert.Contains("Benutzer, Energie, MQTT", status);     // the string used to drop the list

            // their boxes are empty; a save of something else does not write them
            Toggle(win, "LedHeartbeatCheckBox");
            Save(win, node);
            Assert.Equal(new[] { "begin", "Device", "commit" }, node.Writes.Select(w => w.Verb));
        });
    }

    [Fact]
    public void Modules_the_build_lacks_and_pages_of_a_newer_firmware_are_not_asked_for()
    {
        var node = FakeNodeConfigTarget.Full();
        node.FirmwareVersion = "2.7.21.abc";
        node.Metadata = new DeviceMetadata { ExcludedModules = 0x1000 | 0x0080 };   // PAXCOUNTER, AUDIO
        WithWindow(node, win =>
        {
            Assert.DoesNotContain("PaxcounterConfig", node.Reads);
            Assert.DoesNotContain("AudioConfig", node.Reads);
            Assert.DoesNotContain("MeshbeaconConfig", node.Reads);
            Assert.DoesNotContain("TakConfig", node.Reads);
            Assert.DoesNotContain("TrafficmanagementConfig", node.Reads);
            Assert.Contains("MqttConfig", node.Reads);
            Assert.Empty(win.MissingSections);

            var nav = Get<ListBox>(win, "NavList").Items.OfType<ListBoxItem>().ToList();
            Assert.True(nav.First(i => (i.Tag as string) == "Paxcounter").Opacity < 1);
            Assert.Equal(1.0, nav.First(i => (i.Tag as string) == "Mqtt").Opacity);
            Assert.Equal(Visibility.Collapsed, nav.First(i => (i.Tag as string) == "TrafficManagement").Visibility);
            Assert.Equal(Visibility.Visible, Get<TextBlock>(win, "MbUnsupportedText").Visibility);

            // firmware 2.7 still takes 39 bytes for the long name
            Type(win, "LongNameTextBox", new string('a', 39));
            Assert.NotNull(win.BuildSavePlan(out _));
        });
    }

    [Fact]
    public void Ringtone_and_canned_messages_are_shown_edited_and_written_only_when_touched()
    {
        var node = FakeNodeConfigTarget.Full();
        WithWindow(node, win =>
        {
            Assert.Equal(node.Ringtone, Get<TextBox>(win, "EnRingtoneTextBox").Text);
            Assert.Equal("Ja" + Environment.NewLine + "Nein" + Environment.NewLine + "Bin unterwegs", Get<TextBox>(win, "CmMessagesTextBox").Text);

            Type(win, "CmMessagesTextBox", "Ja\r\nNein\r\nKomme gleich");
            Type(win, "EnRingtoneTextBox", "x:d=4,o=5,b=100:c");
            Save(win, node);
            Assert.Equal(new[] { "begin", "ringtone", "canned", "commit" }, node.Writes.Select(w => w.Verb));
            Assert.Equal("Ja|Nein|Komme gleich", ((Google.Protobuf.WellKnownTypes.StringValue)node.Writes[2].Message!).Value);

            Type(win, "CmMessagesTextBox", "a|b");
            Assert.Null(win.BuildSavePlan(out var error));
            Assert.Equal("CannedMsg", error!.Page);
        });
    }

    [Fact]
    public void A_node_that_does_not_answer_for_its_ringtone_keeps_the_box_locked()
    {
        var node = FakeNodeConfigTarget.Full();
        node.Ringtone = null;
        WithWindow(node, win =>
        {
            Assert.False(Get<TextBox>(win, "EnRingtoneTextBox").IsEnabled);
            Assert.Equal(Visibility.Visible, Get<TextBlock>(win, "EnRingtoneStateText").Visibility);
            Assert.True(Get<TextBox>(win, "CmMessagesTextBox").IsEnabled);
        });
    }

    [Fact]
    public void What_only_makes_sense_on_the_own_node_is_hidden_for_another()
    {
        var node = FakeNodeConfigTarget.Full();
        node.IsLocal = false;
        // A node that is not our own is read page by page (RemoteNodeSettingsWindowTests): the window does
        // not load everything when it opens, so there is no "finished loading" to wait for.
        WpfTestApp.Run(() =>
        {
            var win = new NodeConfigWindow(node);
            win.Show();
            try
            {
                Assert.Empty(node.Reads);
                Assert.Equal(Visibility.Collapsed, Get<Button>(win, "MqttTestButton").Visibility);
                Assert.Equal(Visibility.Collapsed, Get<Button>(win, "UseCurrentPosButton").Visibility);

                var read = win.ReadPageAsync("Security");
                var until = DateTime.UtcNow.AddSeconds(20);
                while (!read.IsCompleted && DateTime.UtcNow < until)
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.Equal("Read", win.PageStateName("Security"));
                Assert.True(Get<TextBox>(win, "SecPrivKeyBox").IsReadOnly);
                Assert.Equal("", Get<TextBox>(win, "SecPrivKeyBox").Text);   // the key of another node is never shown
                Assert.Equal(new[] { "SecurityConfig" }, node.Reads);        // that page and nothing else
            }
            finally
            {
                win.Close();
            }
        });
    }

    // ── footer ──────────────────────────────────────────────────────────────

    [Fact]
    public void The_footer_offers_restart_switch_off_and_both_factory_resets()
    {
        WithWindow(FakeNodeConfigTarget.Full(), win =>
        {
            var menu = Get<ContextMenu>(win, "DeviceActionsMenu");
            var items = menu.Items.OfType<MenuItem>().Select(i => (string)i.Header).ToList();
            Assert.Equal(new[] { "Neu starten …", "Ausschalten …", "Werkseinstellungen (Konfiguration) …", "Werkseinstellungen (ganzes Gerät) …" }, items);
            Assert.NotNull(win.FindName("DeviceActionsButton"));
        });
    }

    // ── texts ───────────────────────────────────────────────────────────────

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static Dictionary<string, string> Strings(string language) =>
        Regex.Matches(File.ReadAllText(Path.Combine(Root(), "MeshhessenClient", "Resources", $"Strings.{language}.xaml")),
                @"<sys:String x:Key=""([^""]+)""[^>]*>(.*?)</sys:String>", RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[1].Value, m => System.Net.WebUtility.HtmlDecode(m.Groups[2].Value));

    [Fact]
    public void Every_text_the_window_uses_exists_in_both_languages()
    {
        var keys = new HashSet<string>();
        foreach (string file in Directory.GetFiles(Path.Combine(Root(), "MeshhessenClient"), "NodeConfigWindow*"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\bStr[A-Z][A-Za-z0-9]+\b"))
                keys.Add(m.Value);
        Assert.True(keys.Count > 300);

        var de = Strings("de");
        var en = Strings("en");
        Assert.DoesNotContain(keys, k => !de.ContainsKey(k));
        Assert.DoesNotContain(keys, k => !en.ContainsKey(k));
        // a placeholder in one language is a placeholder in the other
        foreach (string key in keys.Where(k => k.StartsWith("StrNc", StringComparison.Ordinal)))
            Assert.True(Regex.Matches(de[key], @"\{\d\}").Select(m => m.Value).Distinct().OrderBy(x => x)
                .SequenceEqual(Regex.Matches(en[key], @"\{\d\}").Select(m => m.Value).Distinct().OrderBy(x => x)), key);
    }

    [Theory]
    [InlineData("StrNcDescScreenOn", "10 Minuten", "0 = Display immer an")]
    [InlineData("StrNcDescNodeInfo", "3 Stunden", "900")]
    [InlineData("StrNcPosBroadcast", "Standard", "Smart")]
    [InlineData("StrNcBtFixedPinLabel", "genau 6", "4–6")]
    [InlineData("StrNcDescPxEnabled", "Bluetooth und WLAN beide abgeschaltet", "deaktiviert dessen WLAN")]
    [InlineData("StrNcDescRtSave", "Flash", "SD-Karten-Slot")]
    [InlineData("StrNcSerModeDefault", "Rohdaten", "Textnachrichten")]
    [InlineData("StrNcDescIsUnmessagable", "meldet", "akzeptiert dieser Node keine")]
    [InlineData("StrNcDescIsLicensed", "Schlüssel aller Kanäle", "größere Bandbreite")]
    [InlineData("StrNcSfHistoryWindow", "Minuten", "Sekunden")]
    [InlineData("StrNcHopLimit", "0 bis 7", "1-7")]
    [InlineData("StrNcDescShutdownAfter", "30", "kein USB")]
    [InlineData("StrNcDescLongName", "24 Byte", "39 Zeichen")]
    [InlineData("StrNcLoadingTimeout", "{0}", "trotzdem freigegeben")]
    [InlineData("StrNcDeviceTelemetry", "0 = Standard", "0=Aus")]
    public void Texts_that_contradicted_the_firmware_say_what_it_does(string key, string says, string noLonger)
    {
        var de = Strings("de");
        Assert.Contains(says, de[key]);
        Assert.DoesNotContain(noLonger, de[key]);
    }
}
