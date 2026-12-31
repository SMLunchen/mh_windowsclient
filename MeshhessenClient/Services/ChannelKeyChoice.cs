using System.Security.Cryptography;

namespace MeshhessenClient.Services;

/// <summary>The kinds of channel key the channel dialog offers.</summary>
public enum ChannelKeyOption
{
    /// <summary>A key of one's own, 32 bytes.</summary>
    Aes256,
    /// <summary>A key of one's own, 16 bytes.</summary>
    Aes128,
    /// <summary>The publicly known default key (one byte, "AQ==").</summary>
    Default,
    /// <summary>Secondary channel without a key of its own: the firmware uses the key of the primary.</summary>
    PrimaryKey,
    /// <summary>No encryption. Has to be chosen; an empty key field never means this.</summary>
    None,
}

/// <summary>
/// From the dialog's choice and key text to the bytes that are written, and back. The firmware's rules
/// (Channels::getKey): no bytes on the primary = no encryption, no bytes on a secondary = the key of the
/// primary, one byte 0 = no encryption, one byte n = the default key (variant n), 16 or 32 bytes = AES.
/// </summary>
public static class ChannelKeyChoice
{
    public enum KeyError { None, Missing, NotBase64, WrongLength }

    /// <summary>The option a stored key stands for.</summary>
    public static ChannelKeyOption OptionOf(byte[]? psk, bool isPrimary) => (psk?.Length ?? 0) switch
    {
        0 => isPrimary ? ChannelKeyOption.None : ChannelKeyOption.PrimaryKey,
        1 => psk![0] == 0 ? ChannelKeyOption.None : ChannelKeyOption.Default,
        16 => ChannelKeyOption.Aes128,
        _ => ChannelKeyOption.Aes256,
    };

    public static bool NeedsKeyText(ChannelKeyOption option) => option is ChannelKeyOption.Aes256 or ChannelKeyOption.Aes128;

    public static byte[] Generate(ChannelKeyOption option)
    {
        var key = new byte[option == ChannelKeyOption.Aes128 ? 16 : 32];
        RandomNumberGenerator.Fill(key);
        return key;
    }

    /// <summary>
    /// The bytes to write for a choice. A key of one's own comes from <paramref name="keyText"/> (Base64,
    /// 16 or 32 bytes; which of the two is the text's business, not the option's). For the other options
    /// the channel's present key is kept when it already means the same (a default-key variant such as
    /// one byte 2 stays what it is), otherwise the plain form is written: one byte 1 for the default key,
    /// one byte 0 for no encryption, nothing for "key of the primary".
    /// </summary>
    public static KeyError Resolve(ChannelKeyOption option, string? keyText, byte[]? original, bool isPrimary, out byte[] psk)
    {
        psk = Array.Empty<byte>();
        if (NeedsKeyText(option))
        {
            keyText = keyText?.Trim();
            if (string.IsNullOrEmpty(keyText)) return KeyError.Missing;
            byte[] bytes;
            try { bytes = Convert.FromBase64String(keyText); }
            catch (FormatException) { return KeyError.NotBase64; }
            if (bytes.Length is not (16 or 32)) return KeyError.WrongLength;
            psk = bytes;
            return KeyError.None;
        }

        if (original != null && OptionOf(original, isPrimary) == option)
        {
            psk = (byte[])original.Clone();
            return KeyError.None;
        }
        psk = option switch
        {
            ChannelKeyOption.Default => ChannelEdit.DefaultKeyMarker,
            ChannelKeyOption.None => ChannelEdit.NoEncryptionMarker,
            _ => Array.Empty<byte>(),          // PrimaryKey
        };
        return KeyError.None;
    }
}
