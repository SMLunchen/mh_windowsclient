using System.ComponentModel;
using System.Globalization;

namespace MeshhessenClient.Models;

public class ChannelInfo : INotifyPropertyChanged
{
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Psk { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool Downlink { get; set; }
    public bool Uplink { get; set; }
    public uint PositionPrecision { get; set; }

    /// <summary>"1 · Mesh Hessen": name with its slot, for lists where two channels may share a name
    /// or where the slot matters (request over channel, issue #114).</summary>
    public string IndexedName => string.IsNullOrWhiteSpace(Name) ? Index.ToString() : $"{Index} · {Name}";

    /// <summary>ChannelSettings.use_aead (FW 2.8, experimental): AES-CCM with auth tag
    /// instead of plain CTR. Shown as a shield badge in the channel list.</summary>
    public bool UseAead { get; set; }

    // ---- Display helpers for the Channels tab (computed, the fields above stay the source) ----

    /// <summary>Role arrives as the enum name ("Primary", "Secondary").</summary>
    public bool IsPrimary => string.Equals(Role, "Primary", StringComparison.OrdinalIgnoreCase);

    /// <summary>What kind of key the channel uses. A secondary channel without a key of its own
    /// uses the key of the primary channel (firmware Channels::getKey), it is not unencrypted.</summary>
    public ChannelKeyKind KeyKind =>
        string.IsNullOrEmpty(Psk) && !IsPrimary ? ChannelKeyKind.Inherited : ClassifyKey(Psk);

    /// <summary>Fixed-length placeholder for the key column: the length of the real key stays hidden.</summary>
    public string PskMasked => string.IsNullOrEmpty(Psk) ? "" : new string('•', 12);

    public bool HasPsk => !string.IsNullOrEmpty(Psk);

    /// <summary>"Off" (0 bits), "Exact" (32 bits) or "Approx" (everything between).</summary>
    public string PositionKind => PositionPrecision == 0 ? "Off" : PositionPrecision >= 32 ? "Exact" : "Approx";

    /// <summary>Radius the position is blurred to, for example "≈ 2,9 km" or "≈ 360 m". Empty for off and exact.</summary>
    public string PositionPrecisionText => PrecisionText(PositionPrecision, CultureInfo.CurrentCulture);

    // The key every Meshtastic device knows (firmware Channels.h, defaultpsk). The one-byte keys
    // 1..255 expand to it, with the last byte bumped by (index - 1).
    private static readonly byte[] DefaultPsk =
    {
        0xd4, 0xf1, 0xbb, 0x3a, 0x20, 0x29, 0x07, 0x59, 0xf0, 0xbc, 0xff, 0xab, 0xcf, 0x4e, 0x69, 0x01
    };

    /// <summary>Firmware rule (Channels.cpp): no key = no encryption, one byte = the publicly known default
    /// key or one of its variants (byte 0 = encryption off), 16 bytes = AES-128, 32 bytes = AES-256.
    /// A 16-byte key that spells out the default key counts as public too (channelFileUsesPublicKey).</summary>
    public static ChannelKeyKind ClassifyKey(string? pskBase64)
    {
        if (string.IsNullOrWhiteSpace(pskBase64)) return ChannelKeyKind.None;
        byte[] key;
        try { key = Convert.FromBase64String(pskBase64); }
        catch (FormatException) { return ChannelKeyKind.Other; }
        return key.Length switch
        {
            0 => ChannelKeyKind.None,
            1 => key[0] == 0 ? ChannelKeyKind.None : ChannelKeyKind.Default,
            16 => key.AsSpan(0, 15).SequenceEqual(DefaultPsk.AsSpan(0, 15)) ? ChannelKeyKind.Default : ChannelKeyKind.Aes128,
            32 => ChannelKeyKind.Aes256,
            _ => ChannelKeyKind.Other
        };
    }

    public static string PrecisionText(uint bits, CultureInfo culture)
    {
        if (bits == 0 || bits >= 32) return string.Empty;
        double km = Services.TriangulationService.PrecisionBitsToKm((int)bits);
        if (km >= 10) return "≈ " + km.ToString("0", culture) + " km";
        if (km >= 1) return "≈ " + km.ToString("0.0", culture) + " km";
        return "≈ " + (Math.Round(km * 1000 / 10) * 10).ToString("0", culture) + " m";
    }

    // Unread counter for the conversation sidebar (WhatsApp-style badge).
    private int _unread;
    public int Unread
    {
        get => _unread;
        set
        {
            if (_unread == value) return;
            _unread = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Unread)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnreadText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasUnread)));
        }
    }
    public string UnreadText => _unread > 99 ? "99+" : _unread.ToString();
    public bool HasUnread => _unread > 0;

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Kind of channel key, see <see cref="ChannelInfo.ClassifyKey"/>.</summary>
public enum ChannelKeyKind
{
    /// <summary>No key: packets go out unencrypted.</summary>
    None,
    /// <summary>The publicly known default key (AQ==) or one of its variants.</summary>
    Default,
    /// <summary>Secondary channel without a key of its own: uses the key of the primary channel.</summary>
    Inherited,
    Aes128,
    Aes256,
    /// <summary>Unusual length or not valid Base64.</summary>
    Other
}
