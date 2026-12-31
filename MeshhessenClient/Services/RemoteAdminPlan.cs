using System.Globalization;
using Google.Protobuf;
using MeshhessenClient.Models;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

// What the tabs of the remote administration window show, as plain values. A combo box gives the number of
// its selected item, or null when nothing is selected (the value that was read is then kept).
public sealed record OwnerForm(string ShortName, string LongName, bool Licensed);
public sealed record DeviceForm(int? Role, string NodeInfoSecs);
public sealed record PositionForm(int? GpsMode, int? BroadcastSecs, bool Smart, string GpsUpdateSecs,
    bool FixedEnabled, string Latitude, string Longitude, string Altitude);
public sealed record LoraForm(int? Region, int? Preset, string HopLimit, string TxPower, bool TxEnabled);
public sealed record BluetoothForm(bool Enabled, int? Mode, string Pin);
public sealed record NetworkForm(bool WifiEnabled, string Ssid, string Psk, bool EthEnabled, string NtpServer);
public sealed record DisplayForm(string ScreenOnSecs, bool Flip, int? Units, int? Oled);
public sealed record SecurityForm(string AdminKey1, string AdminKey2, string AdminKey3,
    bool AdminChannel, bool Managed, bool Serial, bool DebugLog, int? SignaturePolicy);
/// <param name="OfferChannel">-2 keep the offer as it is, -1 no offer, 0 to 7 the channel with that index.</param>
public sealed record MeshBeaconForm(bool Listen, bool Broadcast, bool LegacySplit, string Message, string IntervalSecs,
    int OfferChannel, int? OfferPreset, string OfferSlot);

/// <summary>The forms of the sections that were read; null for a section that was not.</summary>
public sealed class RemoteAdminForms
{
    public OwnerForm? Owner { get; set; }
    public DeviceForm? Device { get; set; }
    public PositionForm? Position { get; set; }
    public LoraForm? Lora { get; set; }
    public BluetoothForm? Bluetooth { get; set; }
    public NetworkForm? Network { get; set; }
    public DisplayForm? Display { get; set; }
    public SecurityForm? Security { get; set; }
    public MeshBeaconForm? MeshBeacon { get; set; }
}

/// <summary>The sections of the remote administration window, by the name used in code.</summary>
public static class RemoteSection
{
    public const string Owner = "owner", Device = "device", Position = "position", Lora = "lora",
        Bluetooth = "bluetooth", Network = "network", Display = "display", Channels = "channels",
        Security = "security", MeshBeacon = "meshbeacon";

    /// <summary>In the order of the tabs.</summary>
    public static readonly string[] All =
        { Owner, Device, Position, Lora, Bluetooth, Network, Display, Channels, Security, MeshBeacon };

    /// <summary>The string key of the tab header.</summary>
    public static string LabelKey(string section) => section switch
    {
        Owner => "StrRaTabOwner", Device => "StrRaTabDevice", Position => "StrRaTabPosition", Lora => "StrRaTabLora",
        Bluetooth => "StrRaTabBluetooth", Network => "StrRaTabNetwork", Display => "StrRaTabDisplay",
        Channels => "StrRaTabChannels", Security => "StrRaTabSecurity", MeshBeacon => "StrRaTabMeshBeacon",
        _ => section,
    };
}

/// <summary>What was read from the target, section by section. Null: not read (or not read again yet).</summary>
public sealed class RemoteAdminSections
{
    public User? Owner { get; set; }
    public DeviceConfig? Device { get; set; }
    public PositionConfig? Position { get; set; }
    public LoRaConfig? Lora { get; set; }
    public BluetoothConfig? Bluetooth { get; set; }
    public NetworkConfig? Network { get; set; }
    public DisplayConfig? Display { get; set; }
    public SecurityConfig? Security { get; set; }
    public MeshBeaconConfig? MeshBeacon { get; set; }
    public Channel?[] Channels { get; } = new Channel?[8];

    /// <summary>The coordinates of the fixed position as the tab showed them when Position was read.</summary>
    public string FixedLatitude { get; set; } = "";
    public string FixedLongitude { get; set; } = "";
    public string FixedAltitude { get; set; } = "";

    public bool Has(string section) => section switch
    {
        RemoteSection.Owner => Owner != null, RemoteSection.Device => Device != null,
        RemoteSection.Position => Position != null, RemoteSection.Lora => Lora != null,
        RemoteSection.Bluetooth => Bluetooth != null, RemoteSection.Network => Network != null,
        RemoteSection.Display => Display != null, RemoteSection.Security => Security != null,
        RemoteSection.MeshBeacon => MeshBeacon != null,
        RemoteSection.Channels => Channels.All(c => c != null),
        _ => false,
    };

    /// <summary>Forgets a section: it has to be read again before it can be shown or written.</summary>
    public void Forget(string section)
    {
        switch (section)
        {
            case RemoteSection.Owner: Owner = null; break;
            case RemoteSection.Device: Device = null; break;
            case RemoteSection.Position: Position = null; break;
            case RemoteSection.Lora: Lora = null; break;
            case RemoteSection.Bluetooth: Bluetooth = null; break;
            case RemoteSection.Network: Network = null; break;
            case RemoteSection.Display: Display = null; break;
            case RemoteSection.Security: Security = null; break;
            case RemoteSection.MeshBeacon: MeshBeacon = null; break;
            case RemoteSection.Channels: Array.Clear(Channels); break;
        }
    }

    public void ForgetAll()
    {
        foreach (var section in RemoteSection.All) Forget(section);
    }
}

/// <summary>A string key inside the arguments of a <see cref="RemoteFieldError"/>: the window puts the text
/// of the current language there.</summary>
public readonly record struct LocKey(string Key);

/// <summary>An input that stops the save: the key of the message and what goes into its placeholders.</summary>
public sealed record RemoteFieldError(string Section, string MessageKey, object[] Args);

public enum RemoteReboot
{
    /// <summary>The target applies the change without a restart.</summary>
    Never,
    /// <summary>The firmware decides; this client cannot tell for this firmware version.</summary>
    Maybe,
    /// <summary>The target restarts.</summary>
    Always,
}

/// <summary>What a save would send.</summary>
public sealed class RemoteAdminPlanResult
{
    /// <summary>The complete messages, in the order they go out.</summary>
    public List<RemoteWrite> Writes { get; } = new();
    /// <summary>Sections that differ from what was read and are written.</summary>
    public List<string> Changed { get; } = new();
    /// <summary>Sections that were read and are the same as on the target: not written.</summary>
    public List<string> Unchanged { get; } = new();
    /// <summary>Sections that were never read: not written.</summary>
    public List<string> NotRead { get; } = new();
    /// <summary>Set when an input stops the save; <see cref="Writes"/> is then empty.</summary>
    public RemoteFieldError? Error { get; set; }

    /// <summary>The owner is switched to licensed (ham) operation.</summary>
    public bool EnablesLicensed { get; set; }
    /// <summary>An admin key the target holds today is missing from the new list.</summary>
    public bool RemovesAdminKey { get; set; }
    /// <summary>The removed key is the public key of the node this client is connected to.</summary>
    public bool RemovesOwnAdminKey { get; set; }
    /// <summary>The device role changes: the firmware then sets other sections to that role's defaults.</summary>
    public bool RoleChanged { get; set; }
    /// <summary>Region or modem preset change: the target answers on the new radio settings.</summary>
    public bool RadioChanged { get; set; }
    /// <summary>The fixed position that is written, for the node list of the client.</summary>
    public (double Latitude, double Longitude, int Altitude)? NewFixedPosition { get; set; }

    /// <summary>A change that can end this client's access goes out alone and without begin/commit: once the
    /// target has taken it, it no longer accepts the commit.</summary>
    public bool MustGoAlone => EnablesLicensed || RemovesOwnAdminKey;

    /// <summary>More than one message goes inside begin/commit; a single one goes on its own, as the
    /// Android app writes a page.</summary>
    public bool UsesTransaction => Writes.Count > 1;

    public RemoteReboot Reboot { get; set; } = RemoteReboot.Never;
}

/// <summary>
/// Turns the forms of the remote administration window into the messages a save sends.
///
/// A section is written as its complete message: the message that was read, with every value of its tab put
/// in. It is written when that complete message differs from the one that was read, and only then; a section
/// that was never read is never written. The Position tab is written as the Android app writes it: when the
/// coordinates or the "fixed" switch changed, set_fixed_position (or remove_fixed_position) goes first and
/// the whole position section follows, also when the section itself is the same.
///
/// Numbers are checked before anything is sent: a field that is no number, or a changed value outside what
/// the firmware takes, stops the save and names the field. A value that is still the one that was read is
/// never refused, whatever it is.
/// </summary>
public static class RemoteAdminPlan
{
    private sealed class FieldException : Exception
    {
        public RemoteFieldError Error { get; }
        public FieldException(RemoteFieldError error) => Error = error;
    }

    private static FieldException Stop(string section, string messageKey, params object[] args) =>
        new(new RemoteFieldError(section, messageKey, args));

    public static RemoteAdminPlanResult Build(RemoteAdminSections read, RemoteAdminForms forms,
        string? firmwareVersion, byte[]? ownPublicKey)
    {
        var plan = new RemoteAdminPlanResult();
        try
        {
            Owner(plan, read, forms, firmwareVersion);
            Device(plan, read, forms);
            Position(plan, read, forms);
            Lora(plan, read, forms, firmwareVersion);
            Bluetooth(plan, read, forms);
            Network(plan, read, forms);
            Display(plan, read, forms);
            Security(plan, read, forms, ownPublicKey);
            MeshBeacon(plan, read, forms);
            plan.Reboot = RebootFor(plan, read, firmwareVersion);
        }
        catch (FieldException stop)
        {
            plan.Error = stop.Error;
            plan.Writes.Clear();
            plan.Changed.Clear();
        }
        return plan;
    }

    /// <summary>Byte for byte the same message.</summary>
    public static bool Same(IMessage a, IMessage b) => a.ToByteString().Equals(b.ToByteString());

    private static bool Missing(RemoteAdminPlanResult plan, string section, object? read, object? form)
    {
        if (read != null && form != null) return false;
        plan.NotRead.Add(section);
        return true;
    }

    private static void Add(RemoteAdminPlanResult plan, string section, IMessage loaded, IMessage changed, Func<AdminMessage> write)
    {
        if (Same(loaded, changed)) { plan.Unchanged.Add(section); return; }
        plan.Changed.Add(section);
        plan.Writes.Add(new RemoteWrite(RemoteSection.LabelKey(section), write()));
    }

    // ── Numbers ──────────────────────────────────────────────────────────────

    private static uint Number(string section, string fieldKey, string text, uint loaded, uint min, uint max, bool zeroToo = false)
    {
        string range = (zeroToo && min > 0 ? "0, " : "") + $"{min}–{max}";
        if (!uint.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint value))
            throw Stop(section, "StrRa2ErrNumber", new LocKey(RemoteSection.LabelKey(section)), new LocKey(fieldKey), text ?? "", range);
        bool allowed = (value >= min && value <= max) || (zeroToo && value == 0);
        if (value != loaded && !allowed)
            throw Stop(section, "StrRa2ErrNumber", new LocKey(RemoteSection.LabelKey(section)), new LocKey(fieldKey), text ?? "", range);
        return value;
    }

    private static int SignedNumber(string section, string fieldKey, string text, int loaded, int min, int max)
    {
        string range = $"{min}–{max}";
        if (!int.TryParse((text ?? "").Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ||
            (value != loaded && (value < min || value > max)))
            throw Stop(section, "StrRa2ErrNumber", new LocKey(RemoteSection.LabelKey(section)), new LocKey(fieldKey), text ?? "", range);
        return value;
    }

    /// <summary>Latitude or longitude, with a decimal point or the decimal comma of the current language.</summary>
    public static bool TryParseCoordinate(string? text, out double value)
    {
        string s = (text ?? "").Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }

    private static double Coordinate(string fieldKey, string text, double limit)
    {
        if (!TryParseCoordinate(text, out double value) || double.IsNaN(value) || value < -limit || value > limit)
            throw Stop(RemoteSection.Position, "StrRa2ErrNumber", new LocKey("StrRaTabPosition"), new LocKey(fieldKey), text ?? "",
                $"-{limit.ToString(CultureInfo.InvariantCulture)}–{limit.ToString(CultureInfo.InvariantCulture)}");
        return value;
    }

    // ── Sections ─────────────────────────────────────────────────────────────

    private static void Owner(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms, string? firmware)
    {
        if (Missing(plan, RemoteSection.Owner, read.Owner, forms.Owner)) return;
        var loaded = read.Owner!;
        var form = forms.Owner!;
        var owner = loaded.Clone();
        owner.ShortName = form.ShortName.Trim();
        owner.LongName = form.LongName.Trim();
        owner.IsLicensed = form.Licensed;

        // the firmware ignores an empty name and refuses one of blanks only (AdminModule, set_owner)
        if ((owner.LongName.Length == 0 && loaded.LongName.Length > 0) || (owner.ShortName.Length == 0 && loaded.ShortName.Length > 0))
            throw Stop(RemoteSection.Owner, "StrRa2ErrNameEmpty");
        // limits are UTF-8 bytes on the wire and the TARGET's firmware decides: 2.8 cuts long names at 24
        int longMax = FirmwareCaps.AtLeast(firmware, 2, 8) ? Utf8Text.LongNameMaxBytes : Utf8Text.LongNameMaxBytesLegacy;
        if (owner.LongName != loaded.LongName && Utf8Text.ByteCount(owner.LongName) > longMax)
            throw Stop(RemoteSection.Owner, "StrLongNameTooLong", longMax);
        if (owner.ShortName != loaded.ShortName && Utf8Text.ByteCount(owner.ShortName) > Utf8Text.ShortNameMaxBytes)
            throw Stop(RemoteSection.Owner, "StrShortNameTooLong");

        if (owner.IsLicensed && !loaded.IsLicensed) plan.EnablesLicensed = true;
        Add(plan, RemoteSection.Owner, loaded, owner, () => new AdminMessage { SetOwner = owner });
    }

    private static void Device(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms)
    {
        if (Missing(plan, RemoteSection.Device, read.Device, forms.Device)) return;
        var loaded = read.Device!;
        var form = forms.Device!;
        var device = loaded.Clone();
        if (form.Role is int role) device.Role = (Role)role;
        // below one hour the firmware stores one hour, also for 0 (AdminModule, min_node_info_broadcast_secs)
        device.NodeInfoBroadcastSecs = Number(RemoteSection.Device, "StrRaDeviceNodeInfoInterval",
            form.NodeInfoSecs, loaded.NodeInfoBroadcastSecs, 3600, uint.MaxValue, zeroToo: true);
        if (device.Role != loaded.Role) plan.RoleChanged = true;
        Add(plan, RemoteSection.Device, loaded, device, () => new AdminMessage { SetConfig = new Config { Device = device } });
    }

    private static void Position(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms)
    {
        if (Missing(plan, RemoteSection.Position, read.Position, forms.Position)) return;
        var loaded = read.Position!;
        var form = forms.Position!;
        var position = loaded.Clone();
        if (form.GpsMode is int mode) position.GpsMode = (GpsMode)mode;
        if (form.BroadcastSecs is int secs) position.PositionBroadcastSecs = (uint)secs;
        position.PositionBroadcastSmartEnabled = form.Smart;
        position.GpsUpdateInterval = Number(RemoteSection.Position, "StrRaPosGpsUpdateInterval",
            form.GpsUpdateSecs, loaded.GpsUpdateInterval, 0, uint.MaxValue);
        position.FixedPosition = form.FixedEnabled;

        string lat = (form.Latitude ?? "").Trim(), lon = (form.Longitude ?? "").Trim(), alt = (form.Altitude ?? "").Trim();
        bool edited = lat != read.FixedLatitude.Trim() || lon != read.FixedLongitude.Trim() || alt != read.FixedAltitude.Trim();
        bool wasFixed = loaded.FixedPosition;
        AdminMessage? fixedWrite = null;
        if (form.FixedEnabled)
        {
            if (lat.Length == 0 && lon.Length == 0)
            {
                // "fixed" without coordinates would make the node send whatever position it last had
                if (!wasFixed) throw Stop(RemoteSection.Position, "StrRa2ErrFixedNeedsCoords");
            }
            else if (edited || !wasFixed)
            {
                double latitude = Coordinate("StrRaPosLat", lat, 90);
                double longitude = Coordinate("StrRaPosLon", lon, 180);
                if (latitude == 0 && longitude == 0) throw Stop(RemoteSection.Position, "StrRa2ErrFixedNeedsCoords");
                int altitude = alt.Length == 0 ? 0 : SignedNumber(RemoteSection.Position, "StrRaPosAlt", alt, int.MinValue, -1000, 100000);
                fixedWrite = new AdminMessage
                {
                    SetFixedPosition = new Position
                    {
                        LatitudeI = (int)Math.Round(latitude * 1e7),
                        LongitudeI = (int)Math.Round(longitude * 1e7),
                        Altitude = altitude,
                        Time = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    },
                };
                plan.NewFixedPosition = (latitude, longitude, altitude);
            }
        }
        else if (wasFixed)
        {
            fixedWrite = new AdminMessage { RemoveFixedPosition = true };
        }

        if (fixedWrite == null && Same(loaded, position))
        {
            plan.Unchanged.Add(RemoteSection.Position);
            return;
        }
        // Android's position page: the fixed position first, then the whole section, whenever the page changed
        plan.Changed.Add(RemoteSection.Position);
        if (fixedWrite != null) plan.Writes.Add(new RemoteWrite("StrRaTabPosition", fixedWrite));
        plan.Writes.Add(new RemoteWrite("StrRaTabPosition", new AdminMessage { SetConfig = new Config { Position = position } }));
    }

    private static void Lora(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms, string? firmware)
    {
        if (Missing(plan, RemoteSection.Lora, read.Lora, forms.Lora)) return;
        var loaded = read.Lora!;
        var form = forms.Lora!;
        var lora = loaded.Clone();
        if (form.Region is int region) lora.Region = (Region)region;
        if (form.Preset is int preset) lora.ModemPreset = (ModemPreset)preset;
        lora.HopLimit = Number(RemoteSection.Lora, "StrRaLoraHopLimit", form.HopLimit, loaded.HopLimit, 0, 7);
        lora.TxPower = SignedNumber(RemoteSection.Lora, "StrRaLoraTxPower", form.TxPower, loaded.TxPower, 0, 30);
        lora.TxEnabled = form.TxEnabled;

        bool radioChanged = lora.Region != loaded.Region || lora.ModemPreset != loaded.ModemPreset;
        if (radioChanged && FirmwareCaps.AtLeast(firmware, 2, 8))
        {
            bool? licensed = forms.Owner?.Licensed ?? read.Owner?.IsLicensed;
            switch (RemoteLoraRules.Check((int)lora.Region, (int)lora.ModemPreset, lora.UsePreset, licensed))
            {
                case RemoteLoraRules.Verdict.PresetNotAllowed:
                    throw Stop(RemoteSection.Lora, "StrRa2ErrPreset", RemoteLoraRules.PresetName((int)lora.ModemPreset),
                        RemoteLoraRules.RegionName((int)lora.Region), RemoteLoraRules.AllowedPresetNames((int)lora.Region));
                case RemoteLoraRules.Verdict.NeedsLicensed:
                    throw Stop(RemoteSection.Lora, "StrRa2ErrRegionLicensed", RemoteLoraRules.RegionName((int)lora.Region));
                case RemoteLoraRules.Verdict.LicenceUnknown:
                    throw Stop(RemoteSection.Lora, "StrRa2ErrRegionOwnerUnknown", RemoteLoraRules.RegionName((int)lora.Region));
            }
        }
        if (radioChanged) plan.RadioChanged = true;
        Add(plan, RemoteSection.Lora, loaded, lora, () => new AdminMessage { SetConfig = new Config { Lora = lora } });
        if (!plan.Changed.Contains(RemoteSection.Lora)) plan.RadioChanged = false;
    }

    private static void Bluetooth(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms)
    {
        if (Missing(plan, RemoteSection.Bluetooth, read.Bluetooth, forms.Bluetooth)) return;
        var loaded = read.Bluetooth!;
        var form = forms.Bluetooth!;
        var bluetooth = loaded.Clone();
        bluetooth.Enabled = form.Enabled;
        if (form.Mode is int mode) bluetooth.Mode = (BluetoothConfig.Types.PairingMode)mode;
        bool fixedPin = bluetooth.Mode == BluetoothConfig.Types.PairingMode.FixedPin;
        // a PIN that goes with a newly chosen "fixed PIN" mode is checked even when the number itself is the old one
        uint pinAsRead = fixedPin && bluetooth.Mode != loaded.Mode ? uint.MaxValue : loaded.FixedPin;
        bluetooth.FixedPin = fixedPin
            ? Number(RemoteSection.Bluetooth, "StrRaBtPin", form.Pin, pinAsRead, 100000, 999999)
            : Number(RemoteSection.Bluetooth, "StrRaBtPin", form.Pin, loaded.FixedPin, 0, 999999);
        Add(plan, RemoteSection.Bluetooth, loaded, bluetooth, () => new AdminMessage { SetConfig = new Config { Bluetooth = bluetooth } });
    }

    private static void Network(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms)
    {
        if (Missing(plan, RemoteSection.Network, read.Network, forms.Network)) return;
        var loaded = read.Network!;
        var form = forms.Network!;
        var network = loaded.Clone();
        network.WifiEnabled = form.WifiEnabled;
        network.WifiSsid = form.Ssid.Trim();
        // a remote node answers with the placeholder "sekrit" for the password and keeps its own when it gets
        // that word back (AdminModule, writeSecret): unchanged stays unchanged
        network.WifiPsk = form.Psk;
        network.EthEnabled = form.EthEnabled;
        network.NtpServer = form.NtpServer.Trim();
        Add(plan, RemoteSection.Network, loaded, network, () => new AdminMessage { SetConfig = new Config { Network = network } });
    }

    private static void Display(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms)
    {
        if (Missing(plan, RemoteSection.Display, read.Display, forms.Display)) return;
        var loaded = read.Display!;
        var form = forms.Display!;
        var display = loaded.Clone();
        display.ScreenOnSecs = Number(RemoteSection.Display, "StrRaDisplayTimeout", form.ScreenOnSecs, loaded.ScreenOnSecs, 0, uint.MaxValue);
        display.FlipScreen = form.Flip;
        if (form.Units is int units) display.Units = (DisplayConfig.Types.DisplayUnits)units;
        if (form.Oled is int oled) display.Oled = (DisplayConfig.Types.OledType)oled;
        Add(plan, RemoteSection.Display, loaded, display, () => new AdminMessage { SetConfig = new Config { Display = display } });
    }

    private static void Security(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms, byte[]? ownPublicKey)
    {
        if (Missing(plan, RemoteSection.Security, read.Security, forms.Security)) return;
        var loaded = read.Security!;
        var form = forms.Security!;
        var security = loaded.Clone();
        security.AdminChannelEnabled = form.AdminChannel;
        security.IsManaged = form.Managed;
        security.SerialEnabled = form.Serial;
        security.DebugLogApiEnabled = form.DebugLog;
        if (form.SignaturePolicy is int policy)
            security.PacketSignaturePolicy = (SecurityConfig.Types.PacketSignaturePolicy)policy;

        var loadedKeys = loaded.AdminKey.ToList();
        var keys = new List<ByteString>();
        string[] texts = { form.AdminKey1, form.AdminKey2, form.AdminKey3 };
        for (int i = 0; i < texts.Length; i++)
        {
            string text = (texts[i] ?? "").Trim();
            if (text.Length == 0) continue;
            // the key as it was read and shown stays as it is
            if (i < loadedKeys.Count && text == Convert.ToBase64String(loadedKeys[i].ToByteArray()))
            {
                keys.Add(loadedKeys[i]);
                continue;
            }
            // anything else must be a key: a typo used to drop the key and could end remote access for good
            if (KeyText.Parse(text, out var key) != KeyText.Kind.Valid || key.All(b => b == 0))
                throw Stop(RemoteSection.Security, "StrRa2ErrAdminKey", new LocKey($"StrNcSecAdminKey{i + 1}"));
            keys.Add(ByteString.CopyFrom(key));
        }
        var held = loadedKeys.Where(k => k.Length > 0).ToList();
        if (!keys.SequenceEqual(held))
        {
            security.AdminKey.Clear();
            security.AdminKey.AddRange(keys);
        }

        bool written = !Same(loaded, security);
        var removed = held.Where(k => !keys.Contains(k)).ToList();
        if (written && removed.Count > 0)
        {
            plan.RemovesAdminKey = true;
            plan.RemovesOwnAdminKey = ownPublicKey is { Length: 32 } &&
                removed.Any(k => k.Span.SequenceEqual(ownPublicKey));
        }
        Add(plan, RemoteSection.Security, loaded, security, () => new AdminMessage { SetConfig = new Config { Security = security } });
    }

    private static void MeshBeacon(RemoteAdminPlanResult plan, RemoteAdminSections read, RemoteAdminForms forms)
    {
        if (Missing(plan, RemoteSection.MeshBeacon, read.MeshBeacon, forms.MeshBeacon)) return;
        var loaded = read.MeshBeacon!;
        var form = forms.MeshBeacon!;
        var beacon = loaded.Clone();
        uint flags = loaded.Flags & ~7u;   // bits this window does not show stay
        if (form.Listen) flags |= 1;
        if (form.Broadcast) flags |= 2;
        if (form.LegacySplit) flags |= 4;
        beacon.Flags = flags;

        string message = form.Message.Trim();
        if (message != (loaded.BroadcastMessage ?? "") && Utf8Text.ByteCount(message) > 60)
            throw Stop(RemoteSection.MeshBeacon, "StrNcMbMessageTooLong");
        beacon.BroadcastMessage = message;
        // 0 is the firmware's default (one hour); anything else below one hour it raises to one hour
        beacon.BroadcastIntervalSecs = Number(RemoteSection.MeshBeacon, "StrNcMbInterval",
            form.IntervalSecs, loaded.BroadcastIntervalSecs, 3600, uint.MaxValue, zeroToo: true);

        if (form.OfferPreset is int offerPreset)
        {
            if (offerPreset >= 0) beacon.BroadcastOfferPreset = (ModemPreset)offerPreset;
            else beacon.ClearBroadcastOfferPreset();
        }

        if (form.OfferSlot.Trim().Length == 0)
            beacon.ClearBroadcastOfferFrequencySlot();
        else
            beacon.BroadcastOfferFrequencySlot = Number(RemoteSection.MeshBeacon, "StrNcMbOfferSlot", form.OfferSlot,
                loaded.HasBroadcastOfferFrequencySlot ? loaded.BroadcastOfferFrequencySlot : uint.MaxValue, 0, uint.MaxValue - 1);

        if (form.OfferChannel == -1)
            beacon.BroadcastOfferChannel = null;
        else if (form.OfferChannel >= 0 && form.OfferChannel < read.Channels.Length &&
                 read.Channels[form.OfferChannel]?.Settings is { } offer)
            beacon.BroadcastOfferChannel = new ChannelSettings { Name = offer.Name, Psk = offer.Psk };
        // -2: the offer stays as it was read

        Add(plan, RemoteSection.MeshBeacon, loaded, beacon,
            () => new AdminMessage { SetModuleConfig = new ModuleConfig { MeshBeacon = beacon } });
    }

    /// <summary>Does the target restart after this save? Inside begin/commit always: the commit saves and
    /// restarts (firmware <c>AdminModule</c>, commit_edit_settings). A single message follows
    /// <c>handleSetConfig</c> / <c>handleSetOwner</c> / <c>handleSetModuleConfig</c> of firmware 2.8; for
    /// older firmware the sections that restarted only sometimes are reported as "maybe".</summary>
    private static RemoteReboot RebootFor(RemoteAdminPlanResult plan, RemoteAdminSections read, string? firmware)
    {
        if (plan.Writes.Count == 0) return RemoteReboot.Never;
        if (plan.Writes.Count > 1) return RemoteReboot.Always;
        var write = plan.Writes[0].Message;
        bool known = FirmwareCaps.AtLeast(firmware, 2, 8);
        RemoteReboot Quiet() => known ? RemoteReboot.Never : RemoteReboot.Maybe;
        switch (write.PayloadVariantCase)
        {
            case AdminMessage.PayloadVariantOneofCase.SetOwner:
                return RemoteReboot.Always;
            case AdminMessage.PayloadVariantOneofCase.SetModuleConfig:
                return write.SetModuleConfig.PayloadVariantCase == ModuleConfig.PayloadVariantOneofCase.MeshBeacon
                    ? RemoteReboot.Never : RemoteReboot.Always;
            case AdminMessage.PayloadVariantOneofCase.SetConfig:
                var config = write.SetConfig;
                switch (config.PayloadVariantCase)
                {
                    case Config.PayloadVariantOneofCase.Device:
                        return config.Device.Role != read.Device?.Role ? RemoteReboot.Always : Quiet();
                    case Config.PayloadVariantOneofCase.Display:
                        var was = read.Display;
                        return was == null || config.Display.ScreenOnSecs != was.ScreenOnSecs ||
                               config.Display.FlipScreen != was.FlipScreen || config.Display.Oled != was.Oled
                            ? RemoteReboot.Always : Quiet();
                    case Config.PayloadVariantOneofCase.Lora:
                        return Quiet();
                    default:
                        return RemoteReboot.Always;   // position, network, Bluetooth, security
                }
            default:
                return RemoteReboot.Maybe;
        }
    }
}

/// <summary>
/// Which modem presets a region takes, as firmware 2.8 checks them (<c>RadioInterface.cpp</c>: the preset
/// lists of the region profiles, <c>checkConfigRegion</c>, <c>checkOrClampConfigLora</c>). A LoRa section a
/// remote node finds invalid is dropped as a whole while the write is still acknowledged
/// (<c>AdminModule::handleSetConfig</c>, "Invalid LoRa config from another node, rejecting changes"), so the
/// client has to refuse it before it is sent.
/// </summary>
public static class RemoteLoraRules
{
    public enum Verdict { Ok, PresetNotAllowed, NeedsLicensed, LicenceUnknown }

    private static readonly int[] Standard = { 0, 1, 3, 4, 5, 6, 7, 8, 9, 16 };   // PRESETS_STD
    private static readonly int[] Eu868 = { 0, 1, 3, 4, 5, 6, 7 };                // PRESETS_EU_868
    private static readonly int[] Unset = { 0 };                                  // PRESETS_UNDEF
    private static readonly int[] Lite = { 10, 11 };                              // PRESETS_LITE
    private static readonly int[] Narrow = { 12, 13 };                            // PRESETS_NARROW
    private static readonly int[] Tiny = { 14, 15 };                              // PRESETS_TINY

    // regions of the firmware's table with the standard profile
    private static readonly HashSet<int> StandardRegions = new()
        { 1, 2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26 };

    private static readonly HashSet<int> Ham20 = new() { 27, 28, 33 };            // ITU1_2M, ITU2_2M, ITU3_2M
    private static readonly HashSet<int> Ham100 = new() { 34, 35, 36, 37 };       // ITUx_70CM, ITU2_125CM

    /// <summary>The presets region <paramref name="region"/> takes, or null for a region this table does
    /// not hold (newer than this client, or one the firmware it was read from does not know).</summary>
    public static IReadOnlyList<int>? AllowedPresets(int region) => region switch
    {
        0 => Unset,
        3 => Eu868,
        29 => Lite,      // EU_866
        32 => Narrow,    // EU_N_868
        _ when Ham20.Contains(region) => Tiny,
        _ when Ham100.Contains(region) => Narrow,
        _ when StandardRegions.Contains(region) => Standard,
        _ => null,
    };

    /// <summary>Regions for licensed operators only.</summary>
    public static bool LicensedOnly(int region) => Ham20.Contains(region) || Ham100.Contains(region);

    /// <param name="licensed">Whether the target's owner is (or is being set to) licensed; null: not known.</param>
    public static Verdict Check(int region, int preset, bool usePreset, bool? licensed)
    {
        if (LicensedOnly(region))
        {
            if (licensed == null) return Verdict.LicenceUnknown;
            if (licensed == false) return Verdict.NeedsLicensed;
        }
        if (!usePreset) return Verdict.Ok;   // own bandwidth and spreading factor: the preset is not used
        var allowed = AllowedPresets(region);
        return allowed == null || allowed.Contains(preset) ? Verdict.Ok : Verdict.PresetNotAllowed;
    }

    /// <summary>The preset the firmware falls back to in a region (the default of its table entry).</summary>
    public static int DefaultPreset(int region) => region switch
    {
        29 => 10,                               // EU_866: LITE_FAST
        32 => 13,                               // EU_N_868: NARROW_SLOW
        _ when Ham20.Contains(region) => 14,    // TINY_FAST
        _ when Ham100.Contains(region) => 13,   // NARROW_SLOW
        _ => 0,                                 // LONG_FAST
    };

    private static LoRaRegionPresetMap? _map;

    /// <summary>The table as the map our own node sends in its handshake (<c>FromRadio.region_presets</c>),
    /// for a remote node, which cannot send one. One difference on purpose: the firmware advertises the
    /// presets of all three EU 868 regions for each of them, because it swaps the region when a sibling's
    /// preset is chosen; here every region lists its own presets only, so the region written is the region
    /// the user sees.</summary>
    public static LoRaRegionPresetMap PresetMap()
    {
        if (_map != null) return _map;
        var map = new LoRaRegionPresetMap();
        var regions = new[] { 0, 3, 29, 32 }.Concat(Ham20).Concat(Ham100).Concat(StandardRegions).Distinct().OrderBy(r => r);
        foreach (int region in regions)
        {
            var group = new LoRaPresetGroup { DefaultPreset = (ModemPreset)DefaultPreset(region), LicensedOnly = LicensedOnly(region) };
            group.Presets.AddRange(AllowedPresets(region)!.Select(p => (ModemPreset)p));
            map.RegionGroups.Add(new LoRaRegionPresets { Region = (Region)region, GroupIndex = (uint)map.Groups.Count });
            map.Groups.Add(group);
        }
        return _map = map;
    }

    public static string RegionName(int region) => ProtoEnumInfo.WireName((Region)region);
    public static string PresetName(int preset) => ProtoEnumInfo.WireName((ModemPreset)preset);

    public static string AllowedPresetNames(int region) =>
        string.Join(", ", (AllowedPresets(region) ?? Array.Empty<int>()).Select(PresetName));
}
