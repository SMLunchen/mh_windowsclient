using System.Reflection;
using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using LoRaConfig = Meshtastic.Protobufs.Config.Types.LoRaConfig;
using RegionCode = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.RegionCode;
using ModemPreset = Meshtastic.Protobufs.Config.Types.LoRaConfig.Types.ModemPreset;
using ChannelRole = Meshtastic.Protobufs.Channel.Types.Role;

namespace MeshhessenClient.Tests;

/// <summary>
/// Channels tab of this round: the channel link every Meshtastic app reads (URL and QR code), what an
/// import writes in "add" and in "replace" mode, editing a channel without losing its module settings,
/// the kinds of key the dialog offers, and "already on the device" by name and key.
/// </summary>
public class MainFeaturesChannelTests
{
    private static readonly byte[] Key32 = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] Key16 = Enumerable.Range(101, 16).Select(i => (byte)i).ToArray();

    private static ChannelSettings Settings(string name, byte[] psk, bool up = false, bool down = false, uint precision = 0)
    {
        var s = new ChannelSettings { Name = name, Psk = ByteString.CopyFrom(psk), UplinkEnabled = up, DownlinkEnabled = down };
        if (precision != 0) s.ModuleSettings = new ModuleSettings { PositionPrecision = precision };
        return s;
    }

    private static Channel Slot(int index, ChannelRole role, ChannelSettings? settings = null) =>
        new() { Index = index, Role = role, Settings = settings ?? new ChannelSettings() };

    private static LoRaConfig Lora(ModemPreset preset = ModemPreset.ShortSlow) =>
        new() { UsePreset = true, ModemPreset = preset, Region = RegionCode.Eu868, HopLimit = 3, TxEnabled = true, TxPower = 20 };

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ── the link ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheLinkOfTheDefaultChannel_IsTheOneEveryAppProduces()
    {
        // ChannelSet { settings { psk: 01 } lora_config { use_preset: true region: EU_868 hop_limit: 3 tx_enabled: true } }
        // written out by hand: 0A 03 12 01 01 | 12 08 08 01 38 03 40 03 48 01
        var bytes = new byte[] { 0x0A, 0x03, 0x12, 0x01, 0x01, 0x12, 0x08, 0x08, 0x01, 0x38, 0x03, 0x40, 0x03, 0x48, 0x01 };
        const string link = "https://meshtastic.org/e/#CgMSAQESCAgBOANAA0gB";
        Assert.Equal("CgMSAQESCAgBOANAA0gB", Base64Url(bytes));

        var set = new ChannelSet { LoraConfig = new LoRaConfig { UsePreset = true, Region = RegionCode.Eu868, HopLimit = 3, TxEnabled = true } };
        set.Settings.Add(new ChannelSettings { Psk = ByteString.CopyFrom(ChannelEdit.DefaultKeyMarker) });
        Assert.Equal(bytes, set.ToByteArray());
        Assert.Equal(link, ChannelSetUrl.Build(set, add: false));

        Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse(link, out var parsed));
        Assert.False(parsed!.Add);
        Assert.Equal(set, parsed.Set);
        Assert.Equal(new byte[] { 1 }, parsed.Set.Settings[0].Psk.ToByteArray());     // the default key shorthand stays one byte
        Assert.Equal(RegionCode.Eu868, parsed.Set.LoraConfig.Region);
    }

    [Fact]
    public void ALinkRoundTrips_WithA32ByteKey_TheShorthand_AndTheLoRaPart()
    {
        var set = new ChannelSet { LoraConfig = Lora() };
        set.Settings.Add(Settings("", ChannelEdit.DefaultKeyMarker));
        set.Settings.Add(Settings("Mesh Hessen", Key32, up: true, down: true, precision: 13));
        set.Settings.Add(Settings("Örtlich", Key16));

        string expected = "https://meshtastic.org/e/#" + Base64Url(set.ToByteArray());
        string link = ChannelSetUrl.Build(set, add: false);
        Assert.Equal(expected, link);
        Assert.DoesNotContain('=', link[link.IndexOf('#')..]);            // no padding, URL-safe alphabet
        Assert.DoesNotContain('+', link);

        Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse("  " + link + "\r\n", out var parsed));
        Assert.Equal(set, parsed!.Set);
        Assert.Equal(Key32, parsed.Set.Settings[1].Psk.ToByteArray());
        Assert.Equal(13u, parsed.Set.Settings[1].ModuleSettings.PositionPrecision);
        Assert.True(parsed.Set.Settings[1].UplinkEnabled);
        Assert.Equal("Örtlich", parsed.Set.Settings[2].Name);
        Assert.Equal(ModemPreset.ShortSlow, parsed.Set.LoraConfig.ModemPreset);
    }

    [Fact]
    public void AnAddLink_CarriesNoLoRaConfig_AndIsRecognisedInBothSpellings()
    {
        var set = new ChannelSet { LoraConfig = Lora() };
        set.Settings.Add(Settings("Mesh Hessen", Key32));

        var withoutLora = set.Clone();
        withoutLora.LoraConfig = null;
        string data = Base64Url(withoutLora.ToByteArray());
        string link = ChannelSetUrl.Build(set, add: true);
        Assert.Equal("https://meshtastic.org/e/?add=true#" + data, link);      // the reference form

        Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse(link, out var parsed));
        Assert.True(parsed!.Add);
        Assert.Null(parsed.Set.LoraConfig);
        Assert.Equal(Key32, parsed.Set.Settings[0].Psk.ToByteArray());

        // older Apple and web clients: the parameter behind the data, inside the fragment
        Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse("https://meshtastic.org/e/#" + data + "?add=true", out var old));
        Assert.True(old!.Add);

        // a full link marked "add" loses its LoRa part on reading: an add never touches LoRa
        string full = Base64Url(set.ToByteArray());
        Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse("https://www.meshtastic.org/E/?add=true#" + full, out var marked));
        Assert.True(marked!.Add);
        Assert.Null(marked.Set.LoraConfig);

        Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse("https://meshtastic.org/e/?add=false#" + full, out var notAdd));
        Assert.False(notAdd!.Add);
        Assert.NotNull(notAdd.Set.LoraConfig);
    }

    [Theory]
    [InlineData("", ChannelSetUrl.Error.Empty)]
    [InlineData("   ", ChannelSetUrl.Error.Empty)]
    [InlineData("hallo", ChannelSetUrl.Error.NotAChannelLink)]
    [InlineData("https://meshtastic.org/e/", ChannelSetUrl.Error.NotAChannelLink)]               // no data
    [InlineData("https://example.org/e/#CgMSAQE", ChannelSetUrl.Error.NotAChannelLink)]          // another host
    [InlineData("https://meshtastic.org/v/#CgMSAQE", ChannelSetUrl.Error.NotAChannelLink)]       // a contact link, not a channel link
    [InlineData("https://meshtastic.org/e/#!!!!", ChannelSetUrl.Error.BadBase64)]
    [InlineData("https://meshtastic.org/e/#CgP_", ChannelSetUrl.Error.BadProtobuf)]              // a length that runs past the end
    [InlineData("https://meshtastic.org/e/#EgIIAQ", ChannelSetUrl.Error.NoChannels)]             // only a LoRa config
    public void WhatIsNoChannelLink_IsNamed_NotGuessed(string text, ChannelSetUrl.Error expected)
    {
        Assert.Equal(expected, ChannelSetUrl.TryParse(text, out var parsed));
        Assert.Null(parsed);
    }

    // ── QR code ──────────────────────────────────────────────────────────────

    [Fact]
    public void AQrCodeOfALink_ReadsBackAsTheSameLink()
    {
        var set = new ChannelSet { LoraConfig = Lora() };
        set.Settings.Add(Settings("", ChannelEdit.DefaultKeyMarker));
        set.Settings.Add(Settings("Mesh Hessen", Key32, up: true, down: true));
        set.Settings.Add(Settings("Notfall", Key16));
        string link = ChannelSetUrl.Build(set, add: false);

        bool[,] modules = QrCodeImage.Encode(link);
        Assert.Equal(modules.GetLength(0), modules.GetLength(1));
        // the quiet zone: four light modules on every side
        for (int i = 0; i < modules.GetLength(0); i++)
            for (int q = 0; q < QrCodeImage.QuietZone; q++)
            {
                Assert.False(modules[q, i]);
                Assert.False(modules[i, q]);
                Assert.False(modules[modules.GetLength(0) - 1 - q, i]);
                Assert.False(modules[i, modules.GetLength(1) - 1 - q]);
            }

        var (pixels, width, height) = QrCodeImage.ToBgra(modules, 6);
        Assert.Equal(modules.GetLength(1) * 6, width);
        // black on white only, fully opaque: no colour of the scheme reaches the picture
        for (int i = 0; i < pixels.Length; i += 4)
        {
            Assert.True(pixels[i] is 0 or 255);
            Assert.Equal(pixels[i], pixels[i + 1]);
            Assert.Equal(pixels[i], pixels[i + 2]);
            Assert.Equal(255, pixels[i + 3]);
        }

        Assert.Equal(link, QrCodeImage.DecodeBgra(pixels, width, height));
        Assert.Null(QrCodeImage.DecodeBgra(new byte[64 * 64 * 4], 64, 64));          // a picture without a code
    }

    [Fact]
    public void AQrPictureSavedAsAFile_IsReadFromThatFile()
    {
        string link = ChannelSetUrl.Build(new ChannelSet { Settings = { Settings("Mesh Hessen", Key32) } }, add: true);
        string path = Path.Combine(Path.GetTempPath(), $"mh_qr_{Guid.NewGuid():N}.png");
        try
        {
            QrCodeImage.SavePng(QrCodeImage.ToBitmap(QrCodeImage.Encode(link), 5), path);
            Assert.Equal(link, QrCodeImage.DecodeFile(path));
        }
        finally
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    // ── planning an import ───────────────────────────────────────────────────

    private static List<Channel> Device(params (string Name, byte[] Psk)[] secondaries)
    {
        var list = new List<Channel> { Slot(0, ChannelRole.Primary, Settings("", ChannelEdit.DefaultKeyMarker)) };
        for (int i = 0; i < secondaries.Length; i++)
            list.Add(Slot(i + 1, ChannelRole.Secondary, Settings(secondaries[i].Name, secondaries[i].Psk)));
        for (int i = list.Count; i < ChannelEdit.MaxChannels; i++)
            list.Add(Slot(i, ChannelRole.Disabled));
        return list;
    }

    [Fact]
    public void Add_AppendsWhatIsMissing_ToTheFreeSlots_AndNeverTouchesSlotZero()
    {
        var device = Device(("Mesh Hessen", Key32));
        var incoming = new[]
        {
            Settings("", ChannelEdit.DefaultKeyMarker),          // the link's primary: the device has it (unnamed = preset name)
            Settings("Mesh Hessen", Key32),                      // there already
            Settings("Notfall", Key16, up: true),                // new
            Settings("Notfall", Key16),                          // the same channel a second time
            Settings("Mesh Hessen", Key16),                      // same name, other key: another channel
            new ChannelSettings(),                               // padding
        };

        var plan = ChannelSetPlan.Add(device, incoming, Lora());

        Assert.True(plan.CanApply);
        Assert.Equal(new[] { 2, 3 }, plan.Writes.Select(w => w.Index));
        Assert.All(plan.Writes, w => Assert.Equal(ChannelRole.Secondary, w.Role));
        Assert.Equal("Notfall", plan.Writes[0].Settings.Name);
        Assert.True(plan.Writes[0].Settings.UplinkEnabled);                       // the settings come as the link has them
        Assert.Equal(Key16, plan.Writes[1].Settings.Psk.ToByteArray());
        Assert.DoesNotContain(plan.Writes, w => w.Index == 0);
        Assert.Empty(plan.Lost);

        Assert.Equal(new[]
        {
            ChannelSetPlan.SkipReason.AlreadyOnDevice, ChannelSetPlan.SkipReason.AlreadyOnDevice,
            ChannelSetPlan.SkipReason.DuplicateInLink, ChannelSetPlan.SkipReason.Placeholder,
        }, plan.Skipped.Select(s => s.Reason));
    }

    [Fact]
    public void Add_FillsAGapLeftByADeletedChannel_AndRefusesAtEight()
    {
        // slots 0..7 taken except slot 3
        var device = Device(("A", Key16), ("B", Key32), ("C", Key16), ("D", Key32), ("E", Key16), ("F", Key32), ("G", Key16));
        device[3] = Slot(3, ChannelRole.Disabled);
        var incoming = new[] { Settings("Neu1", Key32), Settings("Neu2", Key32) };

        var plan = ChannelSetPlan.Add(device, incoming, Lora());

        var write = Assert.Single(plan.Writes);
        Assert.Equal(3, write.Index);
        Assert.Equal("Neu1", write.Settings.Name);
        var refused = Assert.Single(plan.Skipped);
        Assert.Equal(ChannelSetPlan.SkipReason.NoFreeSlot, refused.Reason);
        Assert.Equal("Neu2", refused.Settings.Name);

        // a full device: nothing to write, and the plan says so instead of overwriting something
        var full = Device(("A", Key16), ("B", Key32), ("C", Key16), ("D", Key32), ("E", Key16), ("F", Key32), ("G", Key16));
        var none = ChannelSetPlan.Add(full, incoming, Lora());
        Assert.False(none.CanApply);
        Assert.Empty(none.Writes);
        Assert.All(none.Skipped, s => Assert.Equal(ChannelSetPlan.SkipReason.NoFreeSlot, s.Reason));
    }

    [Fact]
    public void Add_RefusesANameOverElevenBytes_InsteadOfCuttingIt()
    {
        var plan = ChannelSetPlan.Add(Device(), new[] { Settings("Zwölf Zeichen", Key32), Settings("Kurz", new byte[5]) }, Lora());
        Assert.Empty(plan.Writes);
        Assert.Equal(new[] { ChannelSetPlan.SkipReason.NameTooLong, ChannelSetPlan.SkipReason.BadKeyLength }, plan.Skipped.Select(s => s.Reason));
    }

    [Fact]
    public void Replace_WritesAllEightSlots_FirstIsPrimary_TheRestIsSwitchedOff_AndNamesWhatIsLost()
    {
        var device = Device(("Mesh Hessen", Key32), ("Alt", Key16), ("Weg", Key16));
        var incoming = new[]
        {
            Settings("Verein", Key32),
            new ChannelSettings(),                               // padding in the middle
            Settings("Mesh Hessen", Key32),
            Settings("Mesh Hessen", Key32),                      // twice
        };

        var plan = ChannelSetPlan.Replace(device, incoming, Lora(), incomingLora: null);

        Assert.True(plan.CanApply);
        Assert.Equal(Enumerable.Range(0, 8), plan.Writes.Select(w => w.Index));
        Assert.Equal(ChannelRole.Primary, plan.Writes[0].Role);
        Assert.Equal("Verein", plan.Writes[0].Settings.Name);
        Assert.Equal(ChannelRole.Secondary, plan.Writes[1].Role);
        Assert.Equal("Mesh Hessen", plan.Writes[1].Settings.Name);            // moved up: no gap
        Assert.All(plan.Writes.Skip(2), w =>
        {
            Assert.Equal(ChannelRole.Disabled, w.Role);
            Assert.Equal(new ChannelSettings(), w.Settings);
        });
        // lost: the old default primary, "Alt" and "Weg"; "Mesh Hessen" stays (same name and key)
        Assert.Equal(new[] { 0, 2, 3 }, plan.Lost.Select(c => c.Index));
        Assert.Equal(new[] { ChannelSetPlan.SkipReason.Placeholder, ChannelSetPlan.SkipReason.DuplicateInLink }, plan.Skipped.Select(s => s.Reason));
    }

    [Fact]
    public void Replace_RefusesNine_NoChannel_AndALongName()
    {
        var device = Device();
        var nine = Enumerable.Range(0, 9).Select(i => Settings($"K{i}", Key32)).ToList();
        Assert.Equal(ChannelSetPlan.Refusal.TooManyChannels, ChannelSetPlan.Replace(device, nine, Lora(), null).Refusal);
        Assert.False(ChannelSetPlan.Replace(device, nine, Lora(), null).CanApply);

        Assert.Equal(ChannelSetPlan.Refusal.None, ChannelSetPlan.Replace(device, nine.Take(8).ToList(), Lora(), null).Refusal);
        Assert.Equal(ChannelSetPlan.Refusal.NoChannels, ChannelSetPlan.Replace(device, new List<ChannelSettings>(), Lora(), null).Refusal);
        Assert.Equal(ChannelSetPlan.Refusal.NameTooLong,
            ChannelSetPlan.Replace(device, new[] { Settings("Ein viel zu langer Name", Key32) }, Lora(), null).Refusal);
        Assert.Equal(ChannelSetPlan.Refusal.BadKeyLength,
            ChannelSetPlan.Replace(device, new[] { Settings("Kurz", new byte[7]) }, Lora(), null).Refusal);
    }

    [Fact]
    public void AReplacedLoRaConfig_KeepsTheDevicesTransmitPowerAndMqttConsent()
    {
        var current = Lora();
        current.TxPower = 14;
        current.ConfigOkToMqtt = true;
        var incoming = new LoRaConfig { UsePreset = true, ModemPreset = ModemPreset.LongFast, Region = RegionCode.Us, HopLimit = 5, TxEnabled = true, TxPower = 30 };

        var written = ChannelSetPlan.LoraForReplace(incoming, current);
        Assert.Equal(RegionCode.Us, written.Region);
        Assert.Equal(ModemPreset.LongFast, written.ModemPreset);
        Assert.Equal(5u, written.HopLimit);
        Assert.Equal(14, written.TxPower);                       // a link does not raise a power limit
        Assert.True(written.ConfigOkToMqtt);                     // nor decide about MQTT
        Assert.Equal(30, incoming.TxPower);                      // the link's own object is left alone
    }

    [Fact]
    public void AShareLink_HoldsTheChosenChannelsInSlotOrder_AndLoRaOnlyWhenItReplaces()
    {
        var device = Device(("Mesh Hessen", Key32), ("Notfall", Key16));
        var replace = ChannelSetPlan.ForShare(new[] { device[2], device[0] }, Lora(), add: false);
        Assert.Equal(new[] { "", "Notfall" }, replace.Settings.Select(s => s.Name));
        Assert.NotNull(replace.LoraConfig);

        var add = ChannelSetPlan.ForShare(new[] { device[1] }, Lora(), add: true);
        Assert.Single(add.Settings);
        Assert.Null(add.LoraConfig);
        Assert.Empty(ChannelSetPlan.ForShare(new[] { device[7] }, Lora(), add: true).Settings);     // a switched-off slot is no channel
    }

    // ── identity: name plus key ──────────────────────────────────────────────

    [Fact]
    public void AChannelIsNamePlusKey_AsTheFirmwareHashesIt()
    {
        var lora = Lora(ModemPreset.LongFast);
        // unnamed = the preset's name; the one-byte shorthand = the spelled-out default key
        var spelledOut = Convert.FromHexString("d4f1bb3a20290759f0bcffabcf4e6901");
        Assert.Equal(ChannelEdit.Identity("", new byte[] { 1 }, lora), ChannelEdit.Identity("LongFast", spelledOut, lora));
        Assert.NotEqual(ChannelEdit.Identity("", new byte[] { 1 }, lora), ChannelEdit.Identity("", new byte[] { 2 }, lora));
        Assert.Equal("d4f1bb3a20290759f0bcffabcf4e6902", Convert.ToHexString(ChannelEdit.ExpandKey(new byte[] { 2 })).ToLowerInvariant());
        Assert.Empty(ChannelEdit.ExpandKey(new byte[] { 0 }));                    // one byte 0: no encryption
        Assert.NotEqual(ChannelEdit.Identity("A", Key32, lora), ChannelEdit.Identity("B", Key32, lora));
        Assert.NotEqual(ChannelEdit.Identity("A", Key32, lora), ChannelEdit.Identity("a", Key32, lora));    // the hash is over the bytes
        Assert.Equal("LongMod", ChannelEdit.EffectiveName("", Lora(ModemPreset.LongModerate)));
        Assert.Equal("Custom", ChannelEdit.EffectiveName(null, new LoRaConfig { UsePreset = false }));
        Assert.DoesNotContain("0102", ChannelEdit.Identity("A", Key32, lora).ToString());     // an identity in a log shows no key
    }

    [Fact]
    public void TwoListEntriesThatShareAKey_DoNotBlockEachOther()
    {
        string key = Convert.ToBase64String(Key32);
        var bb = new CsvChannelEntry { Name = "BB-Mesh", Psk = key };
        var bw = new CsvChannelEntry { Name = "BWMesh", Psk = key };
        var device = new[] { ("LongFast", "AQ=="), ("BB-Mesh", key) };

        Assert.True(CsvChannelEntry.IsOnDevice(bb, device));
        Assert.False(CsvChannelEntry.IsOnDevice(bw, device));                     // same key, another name: another channel
        Assert.False(CsvChannelEntry.IsOnDevice(new CsvChannelEntry { Name = "BB-Mesh", Psk = Convert.ToBase64String(Key16) }, device));
        // the default key in both spellings is one key
        Assert.True(CsvChannelEntry.IsOnDevice(new CsvChannelEntry { Name = "LongFast", Psk = "1PG7OiApB1nwvP+rz05pAQ==" }, device));

        var tooLong = new CsvChannelEntry { Name = "Ortsverband Süd", Psk = key };
        Assert.True(tooLong.NameTooLong);
        Assert.False(tooLong.CanAdd);
        Assert.True(bw.CanAdd);
        bb.OnDevice = true;
        Assert.False(bb.CanAdd);
    }

    // ── editing a channel ────────────────────────────────────────────────────

    [Fact]
    public void AnEdit_ChangesNameKeyAndLinks_AndKeepsEverythingElse()
    {
        var raw = new Channel
        {
            Index = 2,
            Role = ChannelRole.Secondary,
            Settings = new ChannelSettings
            {
                Name = "Alt", Psk = ByteString.CopyFrom(Key16), Id = 0xCAFEBABE, UplinkEnabled = true, UseAead = true,
                ModuleSettings = new ModuleSettings { PositionPrecision = 13, IsMuted = true },
            },
        };
        var before = raw.Clone();

        var edited = ChannelEdit.WithNameKeyAndLinks(raw, "Neu", Key32, uplink: false, downlink: true);

        Assert.Equal(before, raw);                                               // the device's own proto is untouched
        Assert.Equal(2, edited.Index);
        Assert.Equal(ChannelRole.Secondary, edited.Role);
        Assert.Equal("Neu", edited.Settings.Name);
        Assert.Equal(Key32, edited.Settings.Psk.ToByteArray());
        Assert.False(edited.Settings.UplinkEnabled);
        Assert.True(edited.Settings.DownlinkEnabled);
        Assert.Equal(13u, edited.Settings.ModuleSettings.PositionPrecision);      // module_settings stay
        Assert.True(edited.Settings.ModuleSettings.IsMuted);
        Assert.Equal(0xCAFEBABEu, edited.Settings.Id);                            // the firmware never reads or rewrites id
        Assert.True(edited.Settings.UseAead);
    }

    [Fact]
    public void AnEdit_RefusesALongNameAndAnImpossibleKey()
    {
        var raw = Slot(1, ChannelRole.Secondary, Settings("Alt", Key16));
        Assert.Throws<ArgumentException>(() => ChannelEdit.WithNameKeyAndLinks(raw, "Zwölf Zeichen", Key32, false, false));
        Assert.Throws<ArgumentException>(() => ChannelEdit.WithNameKeyAndLinks(raw, "Kurz", new byte[20], false, false));
        Assert.True(ChannelEdit.NameFits("Elf Zeichen"));                         // 11 bytes
        Assert.False(ChannelEdit.NameFits("Zwölf Zeiche"));                       // 12 characters, 13 bytes
        Assert.False(ChannelEdit.NameFits("Größenwahn!"));                        // 11 characters, 13 bytes
        Assert.Equal(13, ChannelEdit.NameBytes("Größenwahn!"));
    }

    // ── the kinds of key the dialog offers ───────────────────────────────────

    [Fact]
    public void NoEncryption_IsAChoiceOfItsOwn_NeverAnEmptyField()
    {
        // an empty field with "own key" chosen is a missing key, not "no encryption"
        Assert.Equal(ChannelKeyChoice.KeyError.Missing, ChannelKeyChoice.Resolve(ChannelKeyOption.Aes256, "  ", null, false, out _));
        Assert.Equal(ChannelKeyChoice.KeyError.NotBase64, ChannelKeyChoice.Resolve(ChannelKeyOption.Aes256, "kein base64!", null, false, out _));
        Assert.Equal(ChannelKeyChoice.KeyError.WrongLength, ChannelKeyChoice.Resolve(ChannelKeyOption.Aes256, "AQ==", null, false, out _));
        Assert.Equal(ChannelKeyChoice.KeyError.Missing, ChannelKeyChoice.Resolve(ChannelKeyOption.Aes128, null, null, false, out _));

        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.Aes256, Convert.ToBase64String(Key32), null, false, out var own));
        Assert.Equal(Key32, own);
        // the text decides between the two lengths, not the list entry
        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.Aes256, Convert.ToBase64String(Key16), null, false, out var shorter));
        Assert.Equal(Key16, shorter);

        // the explicit choice: one byte 0, which also switches a secondary channel's encryption off
        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.None, "", null, false, out var none));
        Assert.Equal(new byte[] { 0 }, none);
        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.Default, "", null, false, out var standard));
        Assert.Equal(new byte[] { 1 }, standard);
        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.PrimaryKey, "ignored", null, false, out var borrowed));
        Assert.Empty(borrowed);
    }

    [Fact]
    public void AnUnchangedChoice_KeepsTheKeyTheChannelHas()
    {
        // a default-key variant (one byte 2) stays what it is when the user only renames the channel
        var variant = new byte[] { 2 };
        Assert.Equal(ChannelKeyOption.Default, ChannelKeyChoice.OptionOf(variant, isPrimary: false));
        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.Default, "", variant, false, out var kept));
        Assert.Equal(variant, kept);

        // an unencrypted primary is stored without a key; it stays that way
        Assert.Equal(ChannelKeyOption.None, ChannelKeyChoice.OptionOf(Array.Empty<byte>(), isPrimary: true));
        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.None, "", Array.Empty<byte>(), true, out var plain));
        Assert.Empty(plain);

        // the same empty key on a secondary means "the key of the primary", which is not "none"
        Assert.Equal(ChannelKeyOption.PrimaryKey, ChannelKeyChoice.OptionOf(Array.Empty<byte>(), isPrimary: false));
        Assert.Equal(ChannelKeyChoice.KeyError.None, ChannelKeyChoice.Resolve(ChannelKeyOption.None, "", Array.Empty<byte>(), false, out var off));
        Assert.Equal(new byte[] { 0 }, off);

        Assert.Equal(ChannelKeyOption.Aes128, ChannelKeyChoice.OptionOf(Key16, false));
        Assert.Equal(ChannelKeyOption.Aes256, ChannelKeyChoice.OptionOf(Key32, false));
        Assert.Equal(16, ChannelKeyChoice.Generate(ChannelKeyOption.Aes128).Length);
        Assert.Equal(32, ChannelKeyChoice.Generate(ChannelKeyOption.Aes256).Length);
        Assert.NotEqual(ChannelKeyChoice.Generate(ChannelKeyOption.Aes256), ChannelKeyChoice.Generate(ChannelKeyOption.Aes256));
    }

    // ── on the wire ──────────────────────────────────────────────────────────

    private static (FakeConnectionService Fake, MeshtasticProtocolService Service) Wire()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake) { ChannelWriteSettleMs = 0 };
        // the write path must not wait for a session key no device will send
        typeof(MeshtasticProtocolService).GetField("_sessionPasskey", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(svc, new byte[] { 1, 2, 3, 4 });
        return (fake, svc);
    }

    private static List<AdminMessage> AdminMessages(FakeConnectionService fake) =>
        fake.Written.Select(frame =>
        {
            Assert.Equal(0x94, frame[0]);
            Assert.Equal(0xC3, frame[1]);
            var data = ToRadio.Parser.ParseFrom(frame.AsSpan(4).ToArray()).Packet.Decoded;
            Assert.Equal(PortNum.AdminApp, data.Portnum);
            return AdminMessage.Parser.ParseFrom(data.Payload);
        }).ToList();

    [Fact]
    public async Task AnImportIsWrittenInsideOneTransaction_AndTheRestartIsAnnounced()
    {
        var (fake, svc) = Wire();
        int? restartIn = null;
        svc.LocalRestartExpected += (_, seconds) => restartIn = seconds;

        var plan = ChannelSetPlan.Replace(Device(("Alt", Key16)),
            new[] { Settings("Verein", Key32), Settings("Notfall", Key16) }, Lora(), Lora(ModemPreset.LongFast));
        var lora = ChannelSetPlan.LoraForReplace(Lora(ModemPreset.LongFast), Lora());

        await svc.ApplyChannelSetAsync(plan.Writes, lora);

        var sent = AdminMessages(fake);
        Assert.Equal(11, sent.Count);                                            // begin, eight slots, LoRa, commit
        Assert.True(sent[0].BeginEditSettings);
        Assert.All(sent.Skip(1).Take(8), m => Assert.Equal(AdminMessage.PayloadVariantOneofCase.SetChannel, m.PayloadVariantCase));
        Assert.Equal(Enumerable.Range(0, 8), sent.Skip(1).Take(8).Select(m => m.SetChannel.Index));
        Assert.Equal(ChannelRole.Primary, sent[1].SetChannel.Role);
        Assert.Equal("Verein", sent[1].SetChannel.Settings.Name);
        Assert.Equal(Key32, sent[1].SetChannel.Settings.Psk.ToByteArray());
        Assert.Equal(ChannelRole.Disabled, sent[8].SetChannel.Role);
        Assert.Equal(ModemPreset.LongFast, sent[9].SetConfig.Lora.ModemPreset);
        Assert.True(sent[10].CommitEditSettings);
        Assert.All(sent, m => Assert.Equal(new byte[] { 1, 2, 3, 4 }, m.SessionPasskey.ToByteArray()));

        Assert.Equal(MeshtasticProtocolService.FirmwareRebootSeconds, restartIn);  // the commit restarts the node
        // the service's own picture of the channels follows what was written
        Assert.Equal("Verein", svc.GetRawChannel(0)!.Settings.Name);
        Assert.Equal(ChannelRole.Disabled, svc.GetRawChannel(3)!.Role);
    }

    [Fact]
    public async Task AnAdd_WritesOnlyTheNewSlots_AndNoLoRaConfig()
    {
        var (fake, svc) = Wire();
        var plan = ChannelSetPlan.Add(Device(("Mesh Hessen", Key32)), new[] { Settings("Notfall", Key16) }, Lora());

        await svc.ApplyChannelSetAsync(plan.Writes, lora: null);

        var sent = AdminMessages(fake);
        Assert.Equal(new[]
        {
            AdminMessage.PayloadVariantOneofCase.BeginEditSettings, AdminMessage.PayloadVariantOneofCase.SetChannel,
            AdminMessage.PayloadVariantOneofCase.CommitEditSettings,
        }, sent.Select(m => m.PayloadVariantCase));
        Assert.Equal(2, sent[1].SetChannel.Index);
        Assert.Equal(ChannelRole.Secondary, sent[1].SetChannel.Role);
    }

    [Fact]
    public async Task AnEditedChannelGoesOutWhole_AndALongNameNeverReachesTheNode()
    {
        var (fake, svc) = Wire();
        var raw = Slot(1, ChannelRole.Secondary, Settings("Alt", Key16, precision: 13));
        raw.Settings.Id = 77;

        await svc.WriteChannelAsync(ChannelEdit.WithNameKeyAndLinks(raw, "Neu", Key32, uplink: true, downlink: false));

        var sent = Assert.Single(AdminMessages(fake));
        Assert.Equal(1, sent.SetChannel.Index);
        Assert.Equal("Neu", sent.SetChannel.Settings.Name);
        Assert.Equal(13u, sent.SetChannel.Settings.ModuleSettings.PositionPrecision);
        Assert.Equal(77u, sent.SetChannel.Settings.Id);
        Assert.True(sent.SetChannel.Settings.UplinkEnabled);
        Assert.Equal("Neu", svc.GetRawChannels().Single(c => c.Index == 1).Settings.Name);

        fake.Written.Clear();
        var tooLong = Slot(2, ChannelRole.Secondary, Settings("Ein viel zu langer Name", Key32));
        await Assert.ThrowsAsync<ArgumentException>(() => svc.WriteChannelAsync(tooLong));
        await Assert.ThrowsAsync<ArgumentException>(() => svc.ApplyChannelSetAsync(new[] { tooLong }, null));
        Assert.Empty(fake.Written);                                              // not even the "begin" went out
    }

    // ── the windows ──────────────────────────────────────────────────────────

    [Fact]
    public void TheShareWindow_ShowsALinkThatReadsBack_AndSaysThatItHoldsTheKeys()
    {
        var device = Device(("Mesh Hessen", Key32), ("Notfall", Key16));
        WpfTestApp.Run(() =>
        {
            var window = new ChannelShareWindow(device, Lora());
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse(window.CurrentLink, out var parsed));
                Assert.False(parsed!.Add);
                Assert.Equal(3, parsed.Set.Settings.Count);
                Assert.NotNull(parsed.Set.LoraConfig);

                var texts = Logical<System.Windows.Controls.TextBlock>(window).Select(t => t.Text).ToList();
                Assert.Contains(texts, t => TestLoc.Has(t, "StrMwShareKeyWarning"));
                Assert.NotNull(Logical<System.Windows.Controls.Image>(window).Single().Source);

                // without the primary the link can only add: no LoRa part, and the box is forced
                // the channel boxes carry "slot · name"; the one other box is the "for adding only" switch
                var boxes = Logical<System.Windows.Controls.CheckBox>(window)
                    .Where(b => b.Content is string text && text.Length > 0 && char.IsDigit(text[0])).ToList();
                Assert.Equal(3, boxes.Count);
                boxes[0].IsChecked = false;
                Assert.Equal(ChannelSetUrl.Error.None, ChannelSetUrl.TryParse(window.CurrentLink, out var addOnly));
                Assert.True(addOnly!.Add);
                Assert.Null(addOnly.Set.LoraConfig);
                Assert.Equal(new[] { "Mesh Hessen", "Notfall" }, addOnly.Set.Settings.Select(s => s.Name));

                foreach (var box in boxes) box.IsChecked = false;
                Assert.Equal(string.Empty, window.CurrentLink);                   // nothing chosen: no link, no picture
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void TheImportWindow_ShowsThePlanBeforeAnythingIsWritten_AndAnAddLinkPreselectsAdd()
    {
        var device = Device(("Mesh Hessen", Key32));
        var set = new ChannelSet { LoraConfig = Lora(ModemPreset.LongFast) };
        set.Settings.Add(Settings("Verein", Key32));
        set.Settings.Add(Settings("Mesh Hessen", Key32));

        WpfTestApp.Run(() =>
        {
            // a full link: replace is preselected, and the plan names what is lost
            var full = new ChannelImportWindow(device, Lora(), ChannelSetUrl.Build(set, add: false));
            full.Show();
            try
            {
                full.UpdateLayout();
                Assert.True(full.IsReplace);
                Assert.True(full.Plan!.CanApply);
                Assert.Equal(8, full.Plan.Writes.Count);
                Assert.Equal(new[] { 0 }, full.Plan.Lost.Select(c => c.Index));
                Assert.Null(full.LoraToWrite);                                    // LoRa only when the box is ticked
            }
            finally { full.Close(); }

            var add = new ChannelImportWindow(device, Lora(), ChannelSetUrl.Build(set, add: true));
            add.Show();
            try
            {
                add.UpdateLayout();
                Assert.False(add.IsReplace);
                var write = Assert.Single(add.Plan!.Writes);                      // "Mesh Hessen" is there already
                Assert.Equal(2, write.Index);
                Assert.Equal("Verein", write.Settings.Name);
                Assert.Null(add.LoraToWrite);
            }
            finally { add.Close(); }

            var broken = new ChannelImportWindow(device, Lora(), "https://example.org/");
            broken.Show();
            try
            {
                broken.UpdateLayout();
                Assert.Null(broken.Plan);
            }
            finally { broken.Close(); }
        });
    }

    [Fact]
    public void TheChannelDialog_WarnsOnThePrimary_AndShowsAKeyFieldOnlyForAKeyOfOnesOwn()
    {
        WpfTestApp.Run(() =>
        {
            // a new secondary channel: an own key is preselected, nothing warns
            var add = new AddChannelWindow();
            add.Show();
            try
            {
                add.UpdateLayout();
                var kinds = Logical<System.Windows.Controls.ComboBox>(add).Single();
                Assert.Equal("Aes256", ((System.Windows.Controls.ComboBoxItem)kinds.SelectedItem).Tag);
                var keyBox = Logical<System.Windows.Controls.TextBox>(add).Last();
                Assert.True(keyBox.IsVisible);
                Assert.DoesNotContain(Logical<System.Windows.Controls.Border>(add), b => b.IsVisible && b.Child is System.Windows.Controls.TextBlock t
                    && TestLoc.Has(t.Text, "StrMwChEditPrimaryWarning"));

                // "no encryption" is an entry of the list; choosing it hides the key field and shows the warning
                kinds.SelectedItem = kinds.Items.Cast<System.Windows.Controls.ComboBoxItem>().Single(i => (string)i.Tag == "None");
                add.UpdateLayout();
                Assert.False(keyBox.IsVisible);
                Assert.Contains(Logical<System.Windows.Controls.TextBlock>(add), t => t.IsVisible && TestLoc.Has(t.Text, "StrMwChKeyNoneHint"));
            }
            finally { add.Close(); }

            // the primary with the default key: the warning is there, "key of the primary" is not offered
            var edit = new AddChannelWindow("", new byte[] { 1 }, isPrimary: true, uplink: true, downlink: false);
            edit.Show();
            try
            {
                edit.UpdateLayout();
                Assert.Contains(Logical<System.Windows.Controls.Border>(edit), b => b.IsVisible && b.Child is System.Windows.Controls.TextBlock t
                    && TestLoc.Has(t.Text, "StrMwChEditPrimaryWarning"));
                var kinds = Logical<System.Windows.Controls.ComboBox>(edit).Single();
                Assert.Equal("Default", ((System.Windows.Controls.ComboBoxItem)kinds.SelectedItem).Tag);
                var borrowed = kinds.Items.Cast<System.Windows.Controls.ComboBoxItem>().Single(i => (string)i.Tag == "PrimaryKey");
                Assert.Equal(System.Windows.Visibility.Collapsed, borrowed.Visibility);
                Assert.True(edit.Uplink);
                Assert.False(edit.Downlink);
                Assert.Contains(Logical<System.Windows.Controls.TextBlock>(edit), t => t.Text.StartsWith("0 / 11", StringComparison.Ordinal));
            }
            finally { edit.Close(); }
        });
    }

    private static IEnumerable<T> Logical<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var deeper in Logical<T>(child)) yield return deeper;
        }
    }
}
