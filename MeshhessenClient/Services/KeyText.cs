using Org.BouncyCastle.Crypto.Parameters;

namespace MeshhessenClient.Services;

/// <summary>
/// The private key of a node as a person types or pastes it. The client shows keys as Base64, like the
/// Meshtastic apps do; the command line tool writes <c>base64:…</c>, and some notes hold the 64 hex digits.
/// All three are read here. Until 1.7.4.5 the field showed Base64 and the save path only understood hex, so
/// a key typed in the form it was shown in was dropped without a word.
/// </summary>
public static class KeyText
{
    public const int KeyLength = 32;

    /// <summary>What the text in the key field means.</summary>
    public enum Kind { Empty, Valid, Invalid }

    /// <summary>Reads a 32-byte key from Base64 (with or without padding, also the URL-safe alphabet and the
    /// <c>base64:</c> prefix) or from 64 hex digits (with spaces, colons, dashes or a <c>0x</c> prefix).</summary>
    public static Kind Parse(string? text, out byte[] key)
    {
        key = Array.Empty<byte>();
        string s = (text ?? string.Empty).Trim();
        if (s.Length == 0) return Kind.Empty;

        if (s.StartsWith("base64:", StringComparison.OrdinalIgnoreCase)) s = s["base64:".Length..].Trim();

        // Hex first: 64 hex digits are also valid Base64 characters, but would decode to 48 bytes
        string hex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s;
        hex = new string(hex.Where(c => c is not (' ' or ':' or '-')).ToArray());
        if (hex.Length == KeyLength * 2 && hex.All(Uri.IsHexDigit))
        {
            key = Convert.FromHexString(hex);
            return Kind.Valid;
        }

        string b64 = new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace('-', '+').Replace('_', '/');
        b64 = b64.TrimEnd('=');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        try
        {
            var bytes = Convert.FromBase64String(b64);
            if (bytes.Length != KeyLength) return Kind.Invalid;
            key = bytes;
            return Kind.Valid;
        }
        catch (FormatException)
        {
            return Kind.Invalid;
        }
    }

    /// <summary>What the key field means next to the key the node has.</summary>
    public enum Edit { Unchanged, Invalid, Changed }

    /// <summary>Compares the text of the key field with the key the node reported. An empty field and the
    /// node's own key (in any spelling) are no change; a key of 32 zero bytes is the firmware's "no key" and
    /// refused like any text that is no key.</summary>
    public static Edit EditOf(string? fieldText, byte[]? loadedKey, out byte[] newKey)
    {
        newKey = Array.Empty<byte>();
        switch (Parse(fieldText, out var typed))
        {
            case Kind.Empty:
                return Edit.Unchanged;
            case Kind.Invalid:
                return Edit.Invalid;
        }
        if (typed.All(b => b == 0)) return Edit.Invalid;
        if (loadedKey is { Length: KeyLength } && Clamp(typed).AsSpan().SequenceEqual(Clamp(loadedKey))) return Edit.Unchanged;
        newKey = typed;
        return Edit.Changed;
    }

    /// <summary>The key as Curve25519 uses it: the three lowest bits and the highest bit cleared, the second
    /// highest set. The firmware stores a key in this form, so a key typed in comes back from the node with
    /// up to two bytes changed and is still the same key (seen on a RAK3312 with firmware 2.8.3).</summary>
    public static byte[] Clamp(byte[] key)
    {
        var clamped = (byte[])key.Clone();
        if (clamped.Length != KeyLength) return clamped;
        clamped[0] &= 248;
        clamped[31] &= 127;
        clamped[31] |= 64;
        return clamped;
    }

    /// <summary>Puts a new private key into a security configuration, together with the public key that
    /// belongs to it.</summary>
    public static void ApplyTo(SecurityConfig security, byte[] newPrivateKey)
    {
        security.PrivateKey = Google.Protobuf.ByteString.CopyFrom(newPrivateKey);
        security.PublicKey = PublicKeyFor(newPrivateKey) is { } pub
            ? Google.Protobuf.ByteString.CopyFrom(pub)
            : Google.Protobuf.ByteString.Empty;
    }

    /// <summary>The Curve25519 public key that belongs to <paramref name="privateKey"/>, or null when the key
    /// is not 32 bytes. The firmware derives the same value (<c>CryptoEngine::regeneratePublicKey</c>).
    /// Sending the pair together matters since firmware 2.8: a set with a private key and the OLD public key
    /// keeps that public key, and the node then announces a key it cannot answer for.</summary>
    public static byte[]? PublicKeyFor(byte[]? privateKey)
    {
        if (privateKey is not { Length: KeyLength }) return null;
        try { return new X25519PrivateKeyParameters(privateKey, 0).GeneratePublicKey().GetEncoded(); }
        catch { return null; }
    }
}
