using System.Globalization;
using System.Text.RegularExpressions;
using Google.Protobuf;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using Xunit;
using Region = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;

namespace MeshhessenClient.Tests;

/// <summary>
/// The node settings read what a person typed. Until this round a field that could not be read was written
/// as 0, a German system read "869.525" as 869525, "5 Stunden" became five seconds, and a typo in an admin
/// key deleted the key. These tests pin the readers down, on any system language.
/// </summary>
public class NodeSettingsTextTests
{
    private static void InCulture(string name, Action body)
    {
        var before = CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture = new CultureInfo(name); body(); }
        finally { CultureInfo.CurrentCulture = before; }
    }

    // ── numbers ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void A_decimal_reads_the_same_with_comma_and_point_on_any_system_language(string culture) => InCulture(culture, () =>
    {
        Assert.True(SettingsNumber.TryFloat("869.525", out float point));
        Assert.True(SettingsNumber.TryFloat("869,525", out float comma));
        Assert.Equal(869.525f, point);
        Assert.Equal(869.525f, comma);
        Assert.True(SettingsNumber.TryDecimal(" 50,123456 ", out double lat));
        Assert.Equal(50.123456, lat, 9);
        Assert.True(SettingsNumber.TryDecimal("-8.5", out double west));
        Assert.Equal(-8.5, west);
    });

    [Theory]
    [InlineData("1.234,5")]      // a thousands separator is never read
    [InlineData("1,234.5")]
    [InlineData("1 234")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1e3")]
    [InlineData("NaN")]
    public void What_is_no_plain_decimal_is_unreadable(string text)
    {
        Assert.False(SettingsNumber.TryDecimal(text, out _));
    }

    [Theory]
    [InlineData(869.4625f)]
    [InlineData(869.525f)]
    [InlineData(433.175f)]
    [InlineData(3.2f)]
    [InlineData(0.000123f)]
    public void A_float_is_shown_so_that_it_reads_back_as_the_same_float(float stored)
    {
        string shown = SettingsNumber.Float(stored);
        Assert.DoesNotContain(",", shown);
        Assert.True(SettingsNumber.TryFloat(shown, out float back));
        Assert.Equal(BitConverter.SingleToInt32Bits(stored), BitConverter.SingleToInt32Bits(back));
        // the old display ("F3") lost the last digit of 869.4625
        if (stored == 869.4625f) Assert.Equal("869.4625", shown);
    }

    [Fact]
    public void Whole_numbers_take_digits_only()
    {
        Assert.True(SettingsNumber.TryUInt(" 7 ", out uint seven));
        Assert.Equal(7u, seven);
        Assert.False(SettingsNumber.TryUInt("7.0", out _));
        Assert.False(SettingsNumber.TryUInt("-1", out _));
        Assert.False(SettingsNumber.TryUInt("1 000", out _));
        Assert.False(SettingsNumber.TryUInt("", out _));
        Assert.False(SettingsNumber.TryUInt("99999999999", out _));
        Assert.True(SettingsNumber.TryInt("-80", out int rssi));
        Assert.Equal(-80, rssi);
        Assert.False(SettingsNumber.TryInt("--80", out _));
        Assert.True(SettingsNumber.TryHexOrDecimal("0x40", out uint hex));
        Assert.Equal(64u, hex);
        Assert.True(SettingsNumber.TryHexOrDecimal("64", out uint dec));
        Assert.Equal(64u, dec);
        Assert.False(SettingsNumber.TryHexOrDecimal("0xZZ", out _));
    }

    [Fact]
    public void A_bluetooth_pin_is_six_digits_and_keeps_its_leading_zeros()
    {
        Assert.Equal("012345", SettingsNumber.Pin(12345));
        Assert.True(SettingsNumber.TryPin("012345", out uint pin));
        Assert.Equal(12345u, pin);
        Assert.False(SettingsNumber.TryPin("12345", out _));     // five digits
        Assert.False(SettingsNumber.TryPin("1234567", out _));
        Assert.False(SettingsNumber.TryPin("12 345", out _));
        Assert.False(SettingsNumber.TryPin("", out _));
    }

    // ── durations ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("90", 90u)]
    [InlineData("90s", 90u)]
    [InlineData("15m", 900u)]
    [InlineData("1h30m", 5400u)]
    [InlineData("1h 30m", 5400u)]
    [InlineData("1,5h", 5400u)]
    [InlineData("1.5h", 5400u)]
    [InlineData("2d", 172800u)]
    [InlineData("1D 2H 3M 4S", 93784u)]
    [InlineData("0", 0u)]
    public void Durations_are_read_in_every_spelling_the_window_names(string text, uint seconds)
    {
        Assert.True(DurationText.TryParse(text, out uint read));
        Assert.Equal(seconds, read);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("5 Stunden")]     // used to become five seconds
    [InlineData("1h30")]          // used to become one hour
    [InlineData("h")]
    [InlineData("-5m")]
    [InlineData("1.5s")]          // half seconds do not exist
    [InlineData("1x")]
    [InlineData("99999999999")]
    [InlineData("99999d")]
    public void Anything_else_is_an_error_not_zero(string text) => Assert.False(DurationText.TryParse(text, out _));

    [Theory]
    [InlineData(0u, "0")]
    [InlineData(45u, "45s")]
    [InlineData(900u, "15m")]
    [InlineData(5400u, "1h30m")]
    [InlineData(10800u, "3h")]
    [InlineData(172800u, "2d")]
    [InlineData(93784u, "1d2h3m4s")]
    public void A_duration_is_shown_in_the_compact_form_and_reads_back(uint seconds, string shown)
    {
        Assert.Equal(shown, DurationText.Format(seconds, "nie"));
        Assert.True(DurationText.TryParse(shown, out uint back));
        Assert.Equal(seconds, back);
    }

    [Fact]
    public void The_firmwares_never_is_a_word()
    {
        Assert.Equal("nie", DurationText.Format(int.MaxValue, "nie"));
        Assert.Equal("never", DurationText.Format(uint.MaxValue, "never"));
        Assert.DoesNotContain("24855", DurationText.Format(int.MaxValue, "nie"));
        Assert.True(DurationText.TryParse("nie", out uint a));
        Assert.True(DurationText.TryParse("Never", out uint b));
        Assert.True(DurationText.TryParse("jamais", out uint c, "jamais"));
        Assert.Equal((uint)int.MaxValue, a);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
        Assert.True(DurationText.IsNever(uint.MaxValue));
        Assert.False(DurationText.IsNever(86400));
    }

    // ── byte limits ─────────────────────────────────────────────────────────

    [Fact]
    public void The_limits_are_the_firmwares_buffer_sizes_minus_the_terminating_zero()
    {
        string options = File.ReadAllText(Path.Combine(Root(), "protobufs", "meshtastic", "module_config.options")) +
                         File.ReadAllText(Path.Combine(Root(), "protobufs", "meshtastic", "config.options")) +
                         File.ReadAllText(Path.Combine(Root(), "protobufs", "meshtastic", "admin.options"));
        int Max(string field) => int.Parse(Regex.Match(options, Regex.Escape(field) + @"\s+max_size:(\d+)").Groups[1].Value) - 1;

        Assert.Equal(SettingsLimits.MqttAddress, Max("*MQTTConfig.address"));
        Assert.Equal(SettingsLimits.MqttUsername, Max("*MQTTConfig.username"));
        Assert.Equal(SettingsLimits.MqttPassword, Max("*MQTTConfig.password"));
        Assert.Equal(SettingsLimits.MqttRoot, Max("*MQTTConfig.root"));
        Assert.Equal(SettingsLimits.NtpServer, Max("*NetworkConfig.ntp_server"));
        Assert.Equal(SettingsLimits.RsyslogServer, Max("*NetworkConfig.rsyslog_server"));
        Assert.Equal(SettingsLimits.WifiSsid, Max("*NetworkConfig.wifi_ssid"));
        Assert.Equal(SettingsLimits.WifiPsk, Max("*NetworkConfig.wifi_psk"));
        Assert.Equal(SettingsLimits.Tzdef, Max("*DeviceConfig.tzdef"));
        Assert.Equal(SettingsLimits.DetectionName, Max("*DetectionSensorConfig.name"));
        Assert.Equal(SettingsLimits.BeaconMessage, Max("*MeshBeaconConfig.broadcast_message"));
        Assert.Equal(SettingsLimits.AllowInputSource, Max("*CannedMessageConfig.allow_input_source"));
        Assert.Equal(SettingsLimits.CannedMessages, Max("*AdminMessage.set_canned_message_module_messages"));
        Assert.Equal(SettingsLimits.Ringtone, Max("*AdminMessage.set_ringtone_message"));

        Assert.Equal(63, SettingsLimits.MqttAddress);
        Assert.Equal(31, SettingsLimits.MqttPassword);
        Assert.Equal(64, SettingsLimits.Tzdef);
    }

    [Fact]
    public void Bytes_are_counted_not_characters()
    {
        Assert.True(SettingsLimits.Fits(new string('a', 31), SettingsLimits.MqttPassword));
        Assert.False(SettingsLimits.Fits(new string('a', 32), SettingsLimits.MqttPassword));
        Assert.False(SettingsLimits.Fits(new string('ä', 16), SettingsLimits.MqttPassword));   // 32 bytes in 16 characters
        Assert.Equal(24, SettingsLimits.LongName("2.8.3.abc"));
        Assert.Equal(39, SettingsLimits.LongName("2.7.21.abc"));
    }

    // ── admin keys ──────────────────────────────────────────────────────────

    [Fact]
    public void Admin_keys_are_read_as_base64_or_hex_and_a_typo_is_named_not_dropped()
    {
        byte[] one = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        byte[] two = Enumerable.Repeat((byte)0xAB, 32).ToArray();

        Assert.True(AdminKeyText.TryParse(new[] { Convert.ToBase64String(one), "", Convert.ToHexString(two) }, out var keys, out int bad));
        Assert.Equal(-1, bad);
        Assert.Equal(new[] { one, two }, keys);

        // one character missing: this box used to be skipped, and the save deleted the key on the node
        string typo = Convert.ToBase64String(one)[..^2];
        Assert.False(AdminKeyText.TryParse(new[] { Convert.ToBase64String(two), typo, "" }, out _, out bad));
        Assert.Equal(1, bad);

        Assert.True(AdminKeyText.TryParse(new[] { "", " ", null }, out keys, out _));
        Assert.Empty(keys);

        Assert.True(AdminKeyText.Same(new[] { ByteString.CopyFrom(one), ByteString.CopyFrom(two) }, new[] { one, two }));
        Assert.False(AdminKeyText.Same(new[] { ByteString.CopyFrom(one) }, new[] { two }));
        Assert.False(AdminKeyText.Same(new[] { ByteString.CopyFrom(one) }, Array.Empty<byte[]>()));
    }

    // ── IPv4 ────────────────────────────────────────────────────────────────

    [Fact]
    public void An_ipv4_address_is_packed_as_the_firmware_reads_it()
    {
        Assert.True(Ipv4Text.TryParse("192.168.1.20", out uint packed));
        // first octet in the low byte, the same packing MqttTestReport.Ip() unpacks from the node's status
        Assert.Equal(0x1401A8C0u, packed);
        Assert.Equal("192.168.1.20", Ipv4Text.Format(packed));
        Assert.Equal("192.168.1.20", MqttTestReport.Ip(packed));
        Assert.True(Ipv4Text.TryParse("", out uint none));
        Assert.Equal(0u, none);
        Assert.Equal("", Ipv4Text.Format(0));
        Assert.False(Ipv4Text.TryParse("192.168.1", out _));
        Assert.False(Ipv4Text.TryParse("192.168.1.256", out _));
        Assert.False(Ipv4Text.TryParse("192,168,1,20", out _));
        Assert.False(Ipv4Text.TryParse("a.b.c.d", out _));
    }

    // ── fixed position ──────────────────────────────────────────────────────

    [Fact]
    public void The_fixed_position_is_set_only_when_it_changed_and_removed_when_the_tick_goes()
    {
        (int, int, int)? known = (505528001, 96753003, 312);

        // nothing touched
        Assert.Equal(FixedPositionPlan.Action.None,
            FixedPositionPlan.Decide(true, true, known, "50.5528001", "9.6753003", "312", out _));
        Assert.Equal(FixedPositionPlan.Action.None,
            FixedPositionPlan.Decide(false, false, known, "", "", "", out _));

        // coordinates changed, German comma
        Assert.Equal(FixedPositionPlan.Action.Set,
            FixedPositionPlan.Decide(true, true, known, "50,6", "9,7", "300", out var typed));
        Assert.Equal((506000000, 97000000, 300), typed);

        // switched on
        Assert.Equal(FixedPositionPlan.Action.Set,
            FixedPositionPlan.Decide(false, true, known, "50.5528001", "9.6753003", "312", out typed));
        Assert.Equal((505528001, 96753003, 312), typed);

        // switched off: remove_fixed_position, whatever stands in the boxes
        Assert.Equal(FixedPositionPlan.Action.Remove,
            FixedPositionPlan.Decide(true, false, known, "quatsch", "", "", out _));

        // ticked without readable coordinates used to be written as fixed_position=true with no position
        Assert.Equal(FixedPositionPlan.Action.CoordinatesMissing,
            FixedPositionPlan.Decide(false, true, null, "", "", "0", out _));
        Assert.Equal(FixedPositionPlan.Action.CoordinatesMissing,
            FixedPositionPlan.Decide(false, true, null, "50.1", "neun", "0", out _));
        Assert.Equal(FixedPositionPlan.Action.CoordinatesOutOfRange,
            FixedPositionPlan.Decide(false, true, null, "95", "9", "0", out _));
        Assert.Equal(FixedPositionPlan.Action.CoordinatesOutOfRange,
            FixedPositionPlan.Decide(false, true, null, "0", "0", "0", out _));
    }

    [Fact]
    public void Degrees_are_rounded_into_the_protocols_integers_not_cut_off()
    {
        // 50.5528001 * 1e7 is 505528000.99999994 in floating point: a cast made 505528000 of it
        Assert.Equal(505528001, SettingsNumber.DegreesE7(50.5528001));
        Assert.Equal(-96753003, SettingsNumber.DegreesE7(-9.6753003));
    }

    // ── presets per region ──────────────────────────────────────────────────

    private static LoRaRegionPresetMap Map()
    {
        var map = new LoRaRegionPresetMap();
        var std = new LoRaPresetGroup { DefaultPreset = ModemPreset.LongFast };
        std.Presets.AddRange(new[] { ModemPreset.LongFast, ModemPreset.MediumFast, ModemPreset.ShortTurbo });
        var eu = new LoRaPresetGroup { DefaultPreset = ModemPreset.LongFast };
        eu.Presets.AddRange(new[] { ModemPreset.LongFast, ModemPreset.MediumFast, ModemPreset.LiteFast, ModemPreset.NarrowFast });
        var ham = new LoRaPresetGroup { DefaultPreset = ModemPreset.TinyFast, LicensedOnly = true };
        ham.Presets.AddRange(new[] { ModemPreset.TinyFast, ModemPreset.TinySlow });
        map.Groups.AddRange(new[] { std, eu, ham });
        map.RegionGroups.Add(new LoRaRegionPresets { Region = Region.Us, GroupIndex = 0 });
        map.RegionGroups.Add(new LoRaRegionPresets { Region = Region.Eu868, GroupIndex = 1 });
        map.RegionGroups.Add(new LoRaRegionPresets { Region = Region.Itu12M, GroupIndex = 2 });
        map.RegionGroups.Add(new LoRaRegionPresets { Region = Region.Cn, GroupIndex = 9 });   // points nowhere
        return map;
    }

    [Fact]
    public void A_region_allows_the_presets_the_node_lists_for_it()
    {
        var map = Map();
        Assert.True(RegionPresetRules.IsLegal(map, (int)Region.Eu868, (int)ModemPreset.MediumFast));
        Assert.False(RegionPresetRules.IsLegal(map, (int)Region.Eu868, (int)ModemPreset.ShortTurbo));
        Assert.True(RegionPresetRules.IsLegal(map, (int)Region.Us, (int)ModemPreset.ShortTurbo));
        Assert.Equal((int)ModemPreset.LongFast, RegionPresetRules.DefaultPreset(map, (int)Region.Eu868));
        Assert.True(RegionPresetRules.LicensedOnly(map, (int)Region.Itu12M));
        Assert.False(RegionPresetRules.LicensedOnly(map, (int)Region.Eu868));
        Assert.Equal(4, RegionPresetRules.LegalPresets(map, (int)Region.Eu868)!.Count);
    }

    [Fact]
    public void Without_a_rule_nothing_is_restricted()
    {
        var map = Map();
        // a region the map does not list, a broken group index, a node that sent no map at all
        Assert.True(RegionPresetRules.IsLegal(map, (int)Region.Jp, (int)ModemPreset.ShortTurbo));
        Assert.Null(RegionPresetRules.LegalPresets(map, (int)Region.Jp));
        Assert.True(RegionPresetRules.IsLegal(map, (int)Region.Cn, (int)ModemPreset.TinyFast));
        Assert.True(RegionPresetRules.IsLegal(null, (int)Region.Eu868, (int)ModemPreset.ShortTurbo));
        Assert.Null(RegionPresetRules.DefaultPreset(null, (int)Region.Eu868));
        Assert.False(RegionPresetRules.LicensedOnly(null, (int)Region.Itu12M));
    }

    // ── small ones ──────────────────────────────────────────────────────────

    [Fact]
    public void Position_flags_keep_the_bits_the_window_has_no_box_for()
    {
        uint loaded = 0x8000 | PositionFlagBits.Altitude | PositionFlagBits.Speed;
        uint result = PositionFlagBits.Combine(loaded, new[]
        {
            (PositionFlagBits.Altitude, false), (PositionFlagBits.Speed, true), (PositionFlagBits.Dop, true),
        });
        Assert.Equal(0x8000u | PositionFlagBits.Speed | PositionFlagBits.Dop, result);
        Assert.Equal(10, PositionFlagBits.All.Length);
        Assert.Equal(0x3FFu, PositionFlagBits.All.Aggregate(0u, (a, b) => a | b));
    }

    [Fact]
    public void Excluded_modules_are_the_bits_of_the_protocol()
    {
        string proto = File.ReadAllText(Path.Combine(Root(), "protobufs", "meshtastic", "mesh.proto"));
        uint Bit(string name) => Convert.ToUInt32(Regex.Match(proto, @"\b" + name + @" = 0x([0-9A-Fa-f]+);").Groups[1].Value, 16);

        Assert.Equal(Bit("MQTT_CONFIG"), ExcludedModuleBits.ByPage["Mqtt"]);
        Assert.Equal(Bit("EXTNOTIF_CONFIG"), ExcludedModuleBits.ByPage["ExtNotif"]);
        Assert.Equal(Bit("PAXCOUNTER_CONFIG"), ExcludedModuleBits.ByPage["Paxcounter"]);
        Assert.Equal(Bit("TRAFFICMANAGEMENT_CONFIG"), ExcludedModuleBits.ByPage["TrafficManagement"]);
        Assert.Equal(Bit("MESHBEACON_CONFIG"), ExcludedModuleBits.ByPage["MeshBeacon"]);
        Assert.Equal(Bit("BLUETOOTH_CONFIG"), ExcludedModuleBits.ByPage["Bluetooth"]);

        Assert.True(ExcludedModuleBits.IsExcluded(0x1000 | 0x0080, "Paxcounter"));
        Assert.True(ExcludedModuleBits.IsExcluded(0x1000 | 0x0080, "Audio"));
        Assert.False(ExcludedModuleBits.IsExcluded(0x1000 | 0x0080, "Mqtt"));
        Assert.False(ExcludedModuleBits.IsExcluded(0xFFFFFFFF, "Lora"));   // no module: never excluded
    }

    [Fact]
    public void Canned_messages_are_lines_in_the_box_and_one_text_on_the_node()
    {
        Assert.Equal("Ja" + Environment.NewLine + "Nein", CannedMessagesText.ToLines("Ja|Nein"));
        Assert.True(CannedMessagesText.TryToStored("Ja\r\n\r\n  Nein  \r\nBin unterwegs\r\n", out string stored));
        Assert.Equal("Ja|Nein|Bin unterwegs", stored);
        Assert.False(CannedMessagesText.TryToStored("a|b\r\nc", out _));
        Assert.True(CannedMessagesText.TryToStored("", out stored));
        Assert.Equal("", stored);
    }

    [Fact]
    public void A_section_counts_as_unchanged_only_when_its_bytes_are_the_same()
    {
        var loaded = new Config.Types.LoRaConfig { Region = Region.Eu868, HopLimit = 3, OverrideFrequency = 869.4625f };
        var same = loaded.Clone();
        Assert.False(new SettingsSection("LoRa", loaded, same, _ => Task.FromResult(ConfigWriteResult.Sent)).Changed);

        var other = loaded.Clone();
        other.HopLimit = 4;
        Assert.True(new SettingsSection("LoRa", loaded, other, _ => Task.FromResult(ConfigWriteResult.Sent)).Changed);

        // never loaded and forced sections go out
        Assert.True(new SettingsSection("LoRa", null, same, _ => Task.FromResult(ConfigWriteResult.Sent)).Changed);
        Assert.True(new SettingsSection("LoRa", loaded, same, _ => Task.FromResult(ConfigWriteResult.Sent), force: true).Changed);

        // an optional field written with its default value is another message
        var owner = new User { LongName = "A" };
        var touched = owner.Clone();
        touched.IsUnmessagable = false;
        Assert.True(new SettingsSection("User", owner, touched, _ => Task.FromResult(ConfigWriteResult.Sent)).Changed);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
