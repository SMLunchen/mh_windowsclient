using System.Buffers.Binary;
using System.Security.Cryptography;

namespace MeshhessenClient.Models;

/// <summary>Where the device's manual key verification stands, as it reports it to the client.</summary>
public enum KeyVerificationStep
{
    /// <summary>Another node started a verification with us: show our security number, to be passed on outside the mesh.</summary>
    NumberInform,
    /// <summary>The other node answered our request: the user has to type its security number.</summary>
    NumberRequest,
    /// <summary>Both sides agree on the number: compare the verification code and accept or reject.</summary>
    Final,
    /// <summary>The device refuses the verification (licensed / ham mode has no PKI).</summary>
    Unavailable,
}

/// <summary>One step of the handshake (FromRadio.client_notification with a key-verification payload).
/// <paramref name="Code"/> is the 8-character verification code when the device delivered it, else null.</summary>
public sealed record KeyVerificationEvent(
    KeyVerificationStep Step, ulong Nonce, string RemoteName, uint SecurityNumber, bool IsSender, string? Code);

/// <summary>
/// The arithmetic of the firmware's KeyVerificationModule, mirrored so a headless initiating node can be
/// verified from the client: the device only announces "final confirmation" there, without the code.
/// hash1 = SHA256(securityNumber, nonce, initiatorNum, responderNum, initiatorKey, responderKey), all
/// integers little-endian as the firmware hashes them from memory; hash2 = SHA256(nonce, hash1).
/// </summary>
public static class KeyVerificationCode
{
    public const uint MaxSecurityNumber = 999_999;

    public static byte[] Hash1(uint securityNumber, ulong nonce, uint initiatorNum, uint responderNum,
        ReadOnlySpan<byte> initiatorKey, ReadOnlySpan<byte> responderKey)
    {
        Span<byte> head = stackalloc byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(head, securityNumber);
        BinaryPrimitives.WriteUInt64LittleEndian(head[4..], nonce);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], initiatorNum);
        BinaryPrimitives.WriteUInt32LittleEndian(head[16..], responderNum);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(head);
        sha.AppendData(initiatorKey);
        sha.AppendData(responderKey);
        return sha.GetHashAndReset();
    }

    public static byte[] Hash2(ulong nonce, ReadOnlySpan<byte> hash1)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(head, nonce);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(head);
        sha.AppendData(hash1);
        return sha.GetHashAndReset();
    }

    /// <summary>The code both devices show: 6 bits of bytes 0–3 and 5–8 of hash1 (byte 4 is skipped by the
    /// firmware), each as the character 48 + value, in two groups of four.</summary>
    public static string FromHash1(ReadOnlySpan<byte> hash1)
    {
        if (hash1.Length < 9) throw new ArgumentException("hash1 too short", nameof(hash1));
        Span<char> code = stackalloc char[9];
        for (int i = 0; i < 4; i++) code[i] = (char)((hash1[i] >> 2) + 48);
        code[4] = ' ';
        for (int i = 5; i < 9; i++) code[i] = (char)((hash1[i] >> 2) + 48);
        return new string(code);
    }

    /// <summary>The code for a verification we started, or null when a key is missing (the firmware then
    /// works with a key it learned during the handshake, which the client never sees).</summary>
    public static string? ForInitiator(uint securityNumber, ulong nonce, uint ownNum, uint remoteNum,
        byte[]? ownKey, byte[]? remoteKey)
    {
        if (ownKey is not { Length: 32 } || remoteKey is not { Length: 32 } || ownNum == 0 || remoteNum == 0)
            return null;
        return FromHash1(Hash1(securityNumber, nonce, ownNum, remoteNum, ownKey, remoteKey));
    }

    /// <summary>True for "XXXX XXXX" made of the characters the firmware can produce ('0' … 'o').</summary>
    public static bool IsCode(string? text)
    {
        if (text is not { Length: 9 } || text[4] != ' ') return false;
        for (int i = 0; i < 9; i++)
            if (i != 4 && (text[i] < '0' || text[i] > 'o')) return false;
        return true;
    }

    /// <summary>Reads the code from the firmware's English notice text ("… Verification: \nXXXX XXXX"),
    /// the only place the responding side delivers it. Null when the text carries none.</summary>
    public static string? FromNoticeText(string? message)
    {
        const string marker = "Verification:";
        if (string.IsNullOrEmpty(message)) return null;
        int at = message.LastIndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = message[(at + marker.Length)..].TrimStart(' ', '\r', '\n', '\t');
        if (rest.Length < 9) return null;
        var code = rest[..9];
        return IsCode(code) ? code : null;
    }

    /// <summary>"123 456", the way the device shows the security number.</summary>
    public static string FormatNumber(uint number) => $"{number / 1000:000} {number % 1000:000}";

    /// <summary>Accepts the number with or without the gap; 1 … 999999.</summary>
    public static bool TryParseNumber(string? text, out uint number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var digits = text.Replace(" ", "").Replace(" ", "").Replace("-", "");
        if (digits.Length is < 1 or > 6) return false;
        foreach (var c in digits)
            if (c < '0' || c > '9') return false;
        number = uint.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        return number >= 1 && number <= MaxSecurityNumber;
    }
}
