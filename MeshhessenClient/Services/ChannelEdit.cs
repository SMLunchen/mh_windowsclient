using Google.Protobuf;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Services;

/// <summary>What makes a channel the same channel on two devices: the name the firmware hashes and the
/// key it encrypts with (firmware Channels::generateHash). Two channels that share a key but differ in
/// name are different channels, and so are two with the same name and different keys.</summary>
public readonly record struct ChannelIdentity(string Name, string KeyHex)
{
    /// <summary>Never shows the key: an identity ends up in logs and test output.</summary>
    public override string ToString() => $"ChannelIdentity({Name}, key {KeyHex.Length / 2} bytes)";
}

/// <summary>
/// Builds channel write protos. AdminMessage.set_channel REPLACES the whole channel on
/// the device, so a partial edit must start from the device's own proto and change only
/// the edited fields — a message rebuilt from UI state wiped the channel names (#69).
/// </summary>
public static class ChannelEdit
{
    /// <summary>Firmware limit: ChannelSettings.name is max_size:12 in nanopb = 11 UTF-8
    /// bytes + NUL. A longer name makes the device reject the whole set_channel write.</summary>
    public const int MaxNameBytes = 11;

    /// <summary>The firmware's channel file has eight slots (MAX_NUM_CHANNELS); slot 0 is the primary.</summary>
    public const int MaxChannels = 8;

    /// <summary>One byte 1: the publicly known default key (firmware Channels.cpp, defaultpskIndex).</summary>
    public static byte[] DefaultKeyMarker => new byte[] { 1 };

    /// <summary>One byte 0: encryption off (firmware Channels::getKey, "pskIndex == 0"). Unlike an empty
    /// key this also holds for a secondary channel, where an empty key means "the key of the primary".</summary>
    public static byte[] NoEncryptionMarker => new byte[] { 0 };

    // firmware Channels.h, defaultpsk
    private static readonly byte[] DefaultPsk =
    {
        0xd4, 0xf1, 0xbb, 0x3a, 0x20, 0x29, 0x07, 0x59, 0xf0, 0xbc, 0xff, 0xab, 0xcf, 0x4e, 0x69, 0x01
    };

    /// <summary>Truncate <paramref name="name"/> to at most <see cref="MaxNameBytes"/> UTF-8
    /// bytes without splitting a character (grapheme clusters stay whole).</summary>
    public static string ClampName(string? name) => Utf8Text.Clamp(name, MaxNameBytes);

    public static int NameBytes(string? name) => System.Text.Encoding.UTF8.GetByteCount(name ?? string.Empty);

    /// <summary>The name fits into the firmware's field. A name that does not is refused, never cut: a cut
    /// name is another channel (the name is part of the channel hash).</summary>
    public static bool NameFits(string? name) => NameBytes(name) <= MaxNameBytes;

    /// <summary>Key lengths the firmware knows what to do with: none, the one-byte shorthand, AES-128, AES-256.</summary>
    public static bool IsValidKeyLength(int bytes) => bytes is 0 or 1 or 16 or 32;

    /// <summary>Clone <paramref name="raw"/> and apply only uplink/downlink/position
    /// precision; name, PSK, id and every other settings field stay untouched.</summary>
    public static Channel WithUplinkDownlinkPrecision(Channel raw, bool uplink, bool downlink, uint positionPrecision)
    {
        var ch = raw.Clone();
        ch.Settings ??= new ChannelSettings();
        ch.Settings.UplinkEnabled   = uplink;
        ch.Settings.DownlinkEnabled = downlink;
        ch.Settings.ModuleSettings ??= new ModuleSettings();
        ch.Settings.ModuleSettings.PositionPrecision = positionPrecision;
        return ch;
    }

    /// <summary>Clone <paramref name="raw"/> and apply name, key, uplink and downlink. Index, role,
    /// module_settings (position precision, mute), id and use_aead stay as the device has them: the firmware
    /// takes set_channel as the whole channel ("slam in the new settings", Channels::setChannel) and never
    /// reads or rewrites <c>id</c> itself. Throws when the name does not fit or the key has a length the
    /// firmware does not know.</summary>
    public static Channel WithNameKeyAndLinks(Channel raw, string name, byte[] psk, bool uplink, bool downlink)
    {
        name ??= string.Empty;
        psk ??= Array.Empty<byte>();
        if (!NameFits(name))
            throw new ArgumentException($"channel name has {NameBytes(name)} bytes, the firmware takes {MaxNameBytes}", nameof(name));
        if (!IsValidKeyLength(psk.Length))
            throw new ArgumentException($"channel key has {psk.Length} bytes; 0, 1, 16 or 32 are possible", nameof(psk));
        var ch = raw.Clone();
        ch.Settings ??= new ChannelSettings();
        ch.Settings.Name = name;
        ch.Settings.Psk = ByteString.CopyFrom(psk);
        ch.Settings.UplinkEnabled = uplink;
        ch.Settings.DownlinkEnabled = downlink;
        return ch;
    }

    /// <summary>The key the firmware really uses for a stored key (Channels::getKey): one byte n ≥ 1 is the
    /// default key with its last byte raised by n − 1, one byte 0 is no key. An empty key stays empty here;
    /// what it means depends on the role (primary: no encryption, secondary: the key of the primary).</summary>
    public static byte[] ExpandKey(byte[]? psk)
    {
        if (psk == null || psk.Length == 0) return Array.Empty<byte>();
        if (psk.Length != 1) return psk;
        if (psk[0] == 0) return Array.Empty<byte>();
        var key = (byte[])DefaultPsk.Clone();
        key[^1] = (byte)(key[^1] + psk[0] - 1);
        return key;
    }

    /// <summary>The name the firmware hashes: an unnamed channel goes by the display name of the modem
    /// preset (Channels::getName), "Custom" without a preset.</summary>
    public static string EffectiveName(string? name, LoRaConfig? lora)
    {
        if (!string.IsNullOrEmpty(name)) return name;
        if (lora == null) return "LongFast";
        if (!lora.UsePreset) return "Custom";
        // DisplayFormatters::getModemPresetDisplayName: the long names are the enum names in camel case,
        // with two exceptions (LONG_MODERATE, and VERY_LONG_SLOW which has no name any more)
        return (int)lora.ModemPreset switch
        {
            7 => "LongMod",
            2 => "Invalid",
            _ => lora.ModemPreset.ToString(),
        };
    }

    public static ChannelIdentity Identity(ChannelSettings? settings, LoRaConfig? lora) =>
        Identity(settings?.Name, settings?.Psk?.ToByteArray(), lora);

    public static ChannelIdentity Identity(string? name, byte[]? psk, LoRaConfig? lora) =>
        new(EffectiveName(name, lora), Convert.ToHexString(ExpandKey(psk)));

    /// <summary>No name and no key: padding in a channel list, not a channel somebody meant.</summary>
    public static bool IsPlaceholder(ChannelSettings? settings) =>
        settings == null || (string.IsNullOrWhiteSpace(settings.Name) && settings.Psk.Length == 0);
}
