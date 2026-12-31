using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
// The main project maps these via global usings; the test project must name them explicitly.
using DisplayConfig = Meshtastic.Protobufs.Config.Types.DisplayConfig;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;
using Role = Meshtastic.Protobufs.Config.Types.DeviceConfig.Types.Role;
using Kind = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;

namespace MeshhessenClient.Tests;

/// <summary>
/// What a save of the remote administration window sends: complete sections that differ from what was read,
/// nothing else, and nothing at all when an input cannot be written as it is shown.
/// </summary>
public class RemoteAdmin2PlanTests
{
    private const string Fw = "2.8.3.65961e2";

    /// <summary>Everything read, as the scripted target holds it.</summary>
    private static RemoteAdminSections Read(Action<RemoteAdmin2Target>? change = null)
    {
        var target = new RemoteAdmin2Target();
        change?.Invoke(target);
        return new RemoteAdminSections
        {
            Owner = target.Owner, Device = target.Device, Position = target.Position, Lora = target.Lora,
            Bluetooth = target.Bluetooth, Network = target.Network, Display = target.Display,
            Security = target.Security, MeshBeacon = target.MeshBeacon,
        };
    }

    private static string B64(ByteString key) => Convert.ToBase64String(key.ToByteArray());

    /// <summary>The forms as the window fills them from what was read.</summary>
    private static RemoteAdminForms Forms(RemoteAdminSections r)
    {
        var keys = r.Security?.AdminKey.ToList() ?? new List<ByteString>();
        string Key(int i) => i < keys.Count ? B64(keys[i]) : "";
        return new RemoteAdminForms
        {
            Owner = r.Owner == null ? null : new OwnerForm(r.Owner.ShortName, r.Owner.LongName, r.Owner.IsLicensed),
            Device = r.Device == null ? null : new DeviceForm((int)r.Device.Role, r.Device.NodeInfoBroadcastSecs.ToString()),
            Position = r.Position == null ? null : new PositionForm((int)r.Position.GpsMode, (int)r.Position.PositionBroadcastSecs,
                r.Position.PositionBroadcastSmartEnabled, r.Position.GpsUpdateInterval.ToString(), r.Position.FixedPosition,
                r.FixedLatitude, r.FixedLongitude, r.FixedAltitude),
            Lora = r.Lora == null ? null : new LoraForm((int)r.Lora.Region, (int)r.Lora.ModemPreset, r.Lora.HopLimit.ToString(),
                r.Lora.TxPower.ToString(), r.Lora.TxEnabled),
            Bluetooth = r.Bluetooth == null ? null : new BluetoothForm(r.Bluetooth.Enabled, (int)r.Bluetooth.Mode, r.Bluetooth.FixedPin.ToString()),
            Network = r.Network == null ? null : new NetworkForm(r.Network.WifiEnabled, r.Network.WifiSsid, r.Network.WifiPsk,
                r.Network.EthEnabled, r.Network.NtpServer),
            Display = r.Display == null ? null : new DisplayForm(r.Display.ScreenOnSecs.ToString(), r.Display.FlipScreen,
                (int)r.Display.Units, (int)r.Display.Oled),
            Security = r.Security == null ? null : new SecurityForm(Key(0), Key(1), Key(2), r.Security.AdminChannelEnabled,
                r.Security.IsManaged, r.Security.SerialEnabled, r.Security.DebugLogApiEnabled, (int)r.Security.PacketSignaturePolicy),
            MeshBeacon = r.MeshBeacon == null ? null : new MeshBeaconForm((r.MeshBeacon.Flags & 1) != 0, (r.MeshBeacon.Flags & 2) != 0,
                (r.MeshBeacon.Flags & 4) != 0, r.MeshBeacon.BroadcastMessage, r.MeshBeacon.BroadcastIntervalSecs.ToString(), -2,
                r.MeshBeacon.HasBroadcastOfferPreset ? (int)r.MeshBeacon.BroadcastOfferPreset : -1,
                r.MeshBeacon.HasBroadcastOfferFrequencySlot ? r.MeshBeacon.BroadcastOfferFrequencySlot.ToString() : ""),
        };
    }

    private static RemoteAdminPlanResult Plan(RemoteAdminSections read, RemoteAdminForms forms, string fw = Fw, byte[]? ownKey = null) =>
        RemoteAdminPlan.Build(read, forms, fw, ownKey);

    [Fact]
    public void Nothing_changed_writes_nothing()
    {
        var read = Read();
        var plan = Plan(read, Forms(read));
        Assert.Null(plan.Error);
        Assert.Empty(plan.Writes);
        Assert.Empty(plan.Changed);
        Assert.Equal(9, plan.Unchanged.Count);
        Assert.Empty(plan.NotRead);
        Assert.Equal(RemoteReboot.Never, plan.Reboot);
        Assert.False(plan.UsesTransaction);
    }

    [Fact]
    public void One_changed_field_writes_its_whole_section_and_only_that_one()
    {
        var read = Read();
        var forms = Forms(read);
        forms.Owner = forms.Owner! with { LongName = "Berg Süd" };
        var plan = Plan(read, forms);

        var write = Assert.Single(plan.Writes);
        Assert.Equal(new[] { RemoteSection.Owner }, plan.Changed);
        Assert.Equal(Kind.SetOwner, write.Message.PayloadVariantCase);
        // the complete owner as it was read, with the one change: nothing is left out
        var expected = read.Owner!.Clone();
        expected.LongName = "Berg Süd";
        Assert.Equal(expected, write.Message.SetOwner);
        Assert.True(write.Message.SetOwner.IsUnmessagable);
        Assert.Equal(HardwareModel.HeltecV3, write.Message.SetOwner.HwModel);
        Assert.False(plan.UsesTransaction);                  // one page on its own, as the Android app writes it
        Assert.Equal(RemoteReboot.Always, plan.Reboot);
    }

    [Fact]
    public void A_section_keeps_the_fields_the_window_does_not_show()
    {
        var read = Read();
        var forms = Forms(read);
        forms.Lora = forms.Lora! with { HopLimit = "5" };
        forms.Device = forms.Device! with { NodeInfoSecs = "7200" };
        var plan = Plan(read, forms);

        Assert.Equal(new[] { RemoteSection.Device, RemoteSection.Lora }, plan.Changed);
        var device = plan.Writes[0].Message.SetConfig.Device;
        Assert.Equal(7200u, device.NodeInfoBroadcastSecs);
        Assert.Equal(7u, device.ButtonGpio);
        Assert.Equal(read.Device!.RebroadcastMode, device.RebroadcastMode);

        var lora = plan.Writes[1].Message.SetConfig.Lora;
        var expected = read.Lora!.Clone();
        expected.HopLimit = 5;
        Assert.Equal(expected, lora);
        Assert.True(lora.UsePreset);
        Assert.Equal(1u, lora.ChannelNum);
        Assert.True(lora.Sx126XRxBoostedGain);
        Assert.True(plan.UsesTransaction);                   // several sections go inside begin/commit
        Assert.Equal(RemoteReboot.Always, plan.Reboot);
    }

    [Fact]
    public void A_section_that_was_not_read_is_never_written()
    {
        var read = Read();
        var forms = Forms(read);
        read.Network = null;
        forms.Network = new NetworkForm(false, "", "", false, "");   // the tab's XAML defaults
        read.Lora = null;
        var plan = Plan(read, forms);
        Assert.Empty(plan.Writes);
        Assert.Equal(new[] { RemoteSection.Lora, RemoteSection.Network }, plan.NotRead);
    }

    [Fact]
    public void A_number_that_cannot_be_written_as_shown_stops_the_save_and_names_the_field()
    {
        var read = Read();

        var forms = Forms(read);
        forms.Owner = forms.Owner! with { LongName = "would have been written" };
        forms.Position = forms.Position! with { GpsUpdateSecs = "2 min" };   // used to become 0
        var plan = Plan(read, forms);
        Assert.Empty(plan.Writes);
        Assert.Equal(RemoteSection.Position, plan.Error!.Section);
        Assert.Equal("StrRa2ErrNumber", plan.Error.MessageKey);
        Assert.Contains(new LocKey("StrRaPosGpsUpdateInterval"), plan.Error.Args);

        forms = Forms(read);
        forms.Lora = forms.Lora! with { HopLimit = "8" };                    // used to be sent as it is
        Assert.Contains(new LocKey("StrRaLoraHopLimit"), Plan(read, forms).Error!.Args);

        forms = Forms(read);
        forms.Device = forms.Device! with { NodeInfoSecs = "600" };          // the firmware would store 3600
        Assert.Contains(new LocKey("StrRaDeviceNodeInfoInterval"), Plan(read, forms).Error!.Args);

        forms = Forms(read);
        forms.MeshBeacon = forms.MeshBeacon! with { IntervalSecs = "" };     // used to become 3600
        Assert.Contains(new LocKey("StrNcMbInterval"), Plan(read, forms).Error!.Args);

        forms = Forms(read);
        forms.Bluetooth = forms.Bluetooth! with { Pin = "1234" };
        Assert.Contains(new LocKey("StrRaBtPin"), Plan(read, forms).Error!.Args);
    }

    [Fact]
    public void A_value_the_node_already_has_is_never_refused()
    {
        // 600 s is below what the firmware takes today, but it is what this node holds
        var read = Read(t => { t.Device.NodeInfoBroadcastSecs = 600; t.Lora.TxPower = 33; });
        var forms = Forms(read);
        forms.Device = forms.Device! with { Role = (int)Role.ClientMute };
        var plan = Plan(read, forms);
        Assert.Null(plan.Error);
        Assert.Equal(600u, Assert.Single(plan.Writes).Message.SetConfig.Device.NodeInfoBroadcastSecs);
        Assert.True(plan.RoleChanged);
    }

    [Fact]
    public void An_admin_key_that_is_no_key_stops_the_save()
    {
        var mine = RemoteAdmin2Target.Key(0x10);
        var other = RemoteAdmin2Target.Key(0x80);
        var read = Read(t => { t.Security.AdminKey.Add(ByteString.CopyFrom(mine)); t.Security.AdminKey.Add(ByteString.CopyFrom(other)); });

        // one character lost while pasting: used to delete the key on the node
        var forms = Forms(read);
        forms.Security = forms.Security! with { AdminKey1 = forms.Security.AdminKey1[..^3] };
        var plan = Plan(read, forms, ownKey: mine);
        Assert.Empty(plan.Writes);
        Assert.Equal("StrRa2ErrAdminKey", plan.Error!.MessageKey);
        Assert.Contains(new LocKey("StrNcSecAdminKey1"), plan.Error.Args);

        // the same key typed as hex is the same key: nothing to write
        forms = Forms(read);
        forms.Security = forms.Security! with { AdminKey2 = Convert.ToHexString(other) };
        plan = Plan(read, forms, ownKey: mine);
        Assert.Null(plan.Error);
        Assert.Empty(plan.Writes);

        // a third key is added: the whole security section goes out, with all three
        var third = RemoteAdmin2Target.Key(0xA0);
        forms = Forms(read);
        forms.Security = forms.Security! with { AdminKey3 = Convert.ToBase64String(third) };
        plan = Plan(read, forms, ownKey: mine);
        var security = Assert.Single(plan.Writes).Message.SetConfig.Security;
        Assert.Equal(new[] { mine, other, third }, security.AdminKey.Select(k => k.ToByteArray()));
        Assert.True(security.SerialEnabled);
        Assert.Equal(read.Security!.PublicKey, security.PublicKey);
        Assert.False(plan.RemovesAdminKey);
    }

    [Fact]
    public void Removing_the_key_this_client_uses_is_flagged_and_goes_alone()
    {
        var mine = RemoteAdmin2Target.Key(0x10);
        var other = RemoteAdmin2Target.Key(0x80);
        var read = Read(t => { t.Security.AdminKey.Add(ByteString.CopyFrom(mine)); t.Security.AdminKey.Add(ByteString.CopyFrom(other)); });

        var forms = Forms(read);
        forms.Security = forms.Security! with { AdminKey1 = "" };
        var plan = Plan(read, forms, ownKey: mine);
        Assert.True(plan.RemovesAdminKey);
        Assert.True(plan.RemovesOwnAdminKey);
        Assert.True(plan.MustGoAlone);
        Assert.Equal(new[] { other }, Assert.Single(plan.Writes).Message.SetConfig.Security.AdminKey.Select(k => k.ToByteArray()));

        forms = Forms(read);
        forms.Security = forms.Security! with { AdminKey2 = "" };
        plan = Plan(read, forms, ownKey: mine);
        Assert.True(plan.RemovesAdminKey);
        Assert.False(plan.RemovesOwnAdminKey);
    }

    [Fact]
    public void Licensed_operation_is_flagged_and_goes_alone()
    {
        var read = Read();
        var forms = Forms(read);
        forms.Owner = forms.Owner! with { Licensed = true };
        var plan = Plan(read, forms);
        Assert.True(plan.EnablesLicensed);
        Assert.True(plan.MustGoAlone);
        Assert.True(Assert.Single(plan.Writes).Message.SetOwner.IsLicensed);
    }

    [Fact]
    public void A_fixed_position_needs_coordinates_and_is_written_before_its_section()
    {
        var read = Read();

        // "fixed" switched on with fields that hold no coordinates
        var forms = Forms(read);
        forms.Position = forms.Position! with { FixedEnabled = true, Latitude = "fünfzig", Longitude = "8.6" };
        var plan = Plan(read, forms);
        Assert.Empty(plan.Writes);
        Assert.Contains(new LocKey("StrRaPosLat"), plan.Error!.Args);

        forms = Forms(read);
        forms.Position = forms.Position! with { FixedEnabled = true };
        Assert.Equal("StrRa2ErrFixedNeedsCoords", Plan(read, forms).Error!.MessageKey);

        // with coordinates: the fixed position first, then the whole section (the order of the Android app)
        forms = Forms(read);
        forms.Position = forms.Position! with { FixedEnabled = true, Latitude = "50.1234567", Longitude = "8.6543210", Altitude = "212" };
        plan = Plan(read, forms);
        Assert.Null(plan.Error);
        Assert.Equal(new[] { Kind.SetFixedPosition, Kind.SetConfig }, plan.Writes.Select(w => w.Message.PayloadVariantCase));
        var fix = plan.Writes[0].Message.SetFixedPosition;
        Assert.Equal((501234567, 86543210, 212), (fix.LatitudeI, fix.LongitudeI, fix.Altitude));
        var section = plan.Writes[1].Message.SetConfig.Position;
        Assert.True(section.FixedPosition);
        Assert.Equal(811u, section.PositionFlags);
        Assert.Equal(new[] { RemoteSection.Position }, plan.Changed);
        Assert.True(plan.UsesTransaction);
    }

    [Fact]
    public void Moving_a_fixed_position_writes_the_position_page_as_a_whole()
    {
        var read = Read(t => t.Position.FixedPosition = true);
        read.FixedLatitude = "50.1";
        read.FixedLongitude = "8.6";
        read.FixedAltitude = "200";

        // nothing touched: nothing written, although the node is "fixed"
        Assert.Empty(Plan(read, Forms(read)).Writes);

        // only the altitude changed: the section is the same, and still goes out after the new position
        var forms = Forms(read);
        forms.Position = forms.Position! with { Altitude = "230" };
        var plan = Plan(read, forms);
        Assert.Equal(new[] { Kind.SetFixedPosition, Kind.SetConfig }, plan.Writes.Select(w => w.Message.PayloadVariantCase));
        Assert.Equal(230, plan.Writes[0].Message.SetFixedPosition.Altitude);
        Assert.Equal(read.Position, plan.Writes[1].Message.SetConfig.Position);

        // switched off: remove_fixed_position, then the section
        forms = Forms(read);
        forms.Position = forms.Position! with { FixedEnabled = false };
        plan = Plan(read, forms);
        Assert.Equal(new[] { Kind.RemoveFixedPosition, Kind.SetConfig }, plan.Writes.Select(w => w.Message.PayloadVariantCase));
        Assert.False(plan.Writes[1].Message.SetConfig.Position.FixedPosition);
    }

    [Fact]
    public void A_preset_the_region_does_not_take_is_refused_before_it_is_sent()
    {
        var read = Read();
        var forms = Forms(read);
        forms.Lora = forms.Lora! with { Preset = (int)ModemPreset.ShortTurbo };   // not in the EU_868 list
        var plan = Plan(read, forms);
        Assert.Empty(plan.Writes);
        Assert.Equal("StrRa2ErrPreset", plan.Error!.MessageKey);
        Assert.Equal(new object[] { "SHORT_TURBO", "EU_868", "LONG_FAST, LONG_SLOW, MEDIUM_SLOW, MEDIUM_FAST, SHORT_SLOW, SHORT_FAST, LONG_MODERATE" },
            plan.Error.Args);

        // firmware before 2.8 has no such lists
        Assert.Null(Plan(read, forms, fw: "2.7.21.1370b23").Error);

        // a preset the region takes
        forms.Lora = forms.Lora with { Preset = (int)ModemPreset.MediumFast };
        plan = Plan(read, forms);
        Assert.Null(plan.Error);
        Assert.True(plan.RadioChanged);
        Assert.Equal(RemoteReboot.Never, plan.Reboot);       // 2.8 applies LoRa without a restart

        // the pair the node already has is never questioned, whatever the list says
        var odd = Read(t => t.Lora.ModemPreset = ModemPreset.ShortTurbo);
        var oddForms = Forms(odd);
        oddForms.Lora = oddForms.Lora! with { HopLimit = "4" };
        Assert.Null(Plan(odd, oddForms).Error);
    }

    [Fact]
    public void A_ham_region_needs_a_licensed_owner()
    {
        var read = Read();
        var forms = Forms(read);
        forms.Lora = forms.Lora! with { Region = 34, Preset = (int)ModemPreset.NarrowSlow };   // ITU1_70CM
        Assert.Equal("StrRa2ErrRegionLicensed", Plan(read, forms).Error!.MessageKey);

        read.Owner = null;
        forms.Owner = null;
        Assert.Equal("StrRa2ErrRegionOwnerUnknown", Plan(read, forms).Error!.MessageKey);

        Assert.Equal(RemoteLoraRules.Verdict.Ok, RemoteLoraRules.Check(34, (int)ModemPreset.NarrowSlow, true, licensed: true));
        Assert.Equal(RemoteLoraRules.Verdict.PresetNotAllowed, RemoteLoraRules.Check(34, (int)ModemPreset.LongFast, true, licensed: true));
        Assert.Equal(RemoteLoraRules.Verdict.Ok, RemoteLoraRules.Check(999, (int)ModemPreset.LongFast, true, licensed: false));   // a region newer than the table
        Assert.Equal(RemoteLoraRules.Verdict.Ok, RemoteLoraRules.Check(3, (int)ModemPreset.ShortTurbo, usePreset: false, licensed: false));
    }

    [Fact]
    public void Mesh_beacon_keeps_what_the_tab_does_not_show()
    {
        var read = Read();
        Assert.Equal(0u, read.MeshBeacon!.BroadcastIntervalSecs);   // the default, shown as 0
        var forms = Forms(read);
        forms.MeshBeacon = forms.MeshBeacon! with { Broadcast = true };
        var plan = Plan(read, forms);
        var beacon = Assert.Single(plan.Writes).Message.SetModuleConfig.MeshBeacon;
        Assert.Equal(1u | 2u | 16u, beacon.Flags);                  // bit 16 is none of the three check boxes
        Assert.Equal(0u, beacon.BroadcastIntervalSecs);
        Assert.Equal("Hallo", beacon.BroadcastMessage);
        Assert.False(beacon.HasBroadcastOfferPreset);
        Assert.Equal(RemoteReboot.Never, plan.Reboot);
    }

    [Fact]
    public void The_restart_follows_what_the_firmware_does_with_the_section()
    {
        var read = Read();

        var forms = Forms(read);
        forms.Display = forms.Display! with { Units = 1 };
        Assert.Equal(RemoteReboot.Never, Plan(read, forms).Reboot);
        Assert.Equal(RemoteReboot.Maybe, Plan(read, forms, fw: "2.6.11.60ec05e").Reboot);

        forms.Display = forms.Display with { ScreenOnSecs = "30" };
        Assert.Equal(RemoteReboot.Always, Plan(read, forms).Reboot);

        forms = Forms(read);
        forms.Device = forms.Device! with { NodeInfoSecs = "3600" };
        Assert.Equal(RemoteReboot.Never, Plan(read, forms).Reboot);
        forms.Device = forms.Device with { Role = (int)Role.Router };
        Assert.Equal(RemoteReboot.Always, Plan(read, forms).Reboot);

        forms = Forms(read);
        forms.Network = forms.Network! with { NtpServer = "pool.ntp.org" };
        var plan = Plan(read, forms);
        Assert.Equal(RemoteReboot.Always, plan.Reboot);
        Assert.Equal("sekrit", plan.Writes[0].Message.SetConfig.Network.WifiPsk);   // the node keeps its password for this word
    }

    [Fact]
    public void Role_and_display_lists_hold_every_value_of_the_protobufs()
    {
        var roles = ProtoEnumInfo.Items<Role>();
        Assert.Equal(Enum.GetValues<Role>().Select(r => (int)r).OrderBy(v => v), roles.Select(r => r.Value));
        Assert.Contains(roles, r => r.WireName == "CLIENT_BASE");
        Assert.True(roles.Single(r => r.WireName == "REPEATER").Deprecated);
        Assert.True(roles.Single(r => r.WireName == "ROUTER_CLIENT").Deprecated);
        Assert.False(roles.Single(r => r.WireName == "ROUTER").Deprecated);

        var oled = ProtoEnumInfo.Items<DisplayConfig.Types.OledType>();
        Assert.Equal(Enum.GetValues<DisplayConfig.Types.OledType>().Length, oled.Count);
        Assert.Contains(oled, o => o.WireName == "OLED_SH1107_128_128");

        Assert.True(ProtoEnumInfo.IsDeprecated<Region>(15));    // UA_868
        Assert.False(ProtoEnumInfo.IsDeprecated<Region>(3));
        Assert.Equal("EU_868", ProtoEnumInfo.WireName(Region.Eu868));
    }
}
