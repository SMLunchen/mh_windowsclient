using Google.Protobuf;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Models;

/// <summary>Size budget of a text message. The firmware refuses a packet whose encoded Data proto exceeds
/// DATA_PAYLOAD_LEN (233 bytes) with a TooLarge NAK; the Android app checks exactly that bound on the whole
/// encoded Data (<c>CommandSenderImpl.sendData</c>). Characters are not bytes: umlauts take 2, Hebrew and
/// Cyrillic 2 per letter, a plain emoji 4 and a composed one (skin tone, family, flag) 8 to 25 — a
/// 200-character box could hold a 400-byte message (#98).
/// <para>A packet that carries an authentication tag has less room. A direct message is PKC encrypted
/// (AES-CCM), a channel with AEAD likewise; both add 12 bytes, and the firmware refuses the packet when
/// encoded Data + 16 bytes header + 12 bytes tag exceed the 255 bytes of a LoRa frame (Router.cpp,
/// perhapsEncode: MESHTASTIC_PKC_OVERHEAD / MESHTASTIC_AEAD_OVERHEAD). The firmware also adds its two-byte
/// bitfield to every Data it originates, so 225 bytes remain for what the client encodes. Up to 1.7.4.1
/// the client let a direct message of 221 to 228 bytes through to a TooLarge NAK (reproduced on a RAK3312
/// with firmware 2.8.3 on 2026-12-17: 221 and 225 bytes are refused).</para>
/// <para>A signature (XEdDSA, 64 bytes + 2 bytes field header) never shrinks the budget: the firmware
/// signs a broadcast only when the signed packet still fits, a longer one goes out unsigned.</para></summary>
public static class TextMessageBudget
{
    /// <summary>Constants.DATA_PAYLOAD_LEN — the encoded Data proto must fit this.</summary>
    public const int MaxPayloadBytes = 233;
    /// <summary>Room for the encoded Data of a packet with an authentication tag (PKC direct message,
    /// AEAD channel): 255 − 16 header − 12 tag − 2 bitfield.</summary>
    public const int MaxAuthPayloadBytes = 225;
    /// <summary>Text bytes up to which the firmware still signs a broadcast: 255 − 16 header − 66
    /// signature − 2 bitfield − 5 port and length.</summary>
    public const int MaxSignedTextBytes = 166;

    public static int PayloadLimit(bool authTag) => authTag ? MaxAuthPayloadBytes : MaxPayloadBytes;
    private const int PortAndLengthBytes = 5;   // portnum (tag + value) + payload tag + two-byte length varint (≥ 128)
    private const int ReplyIdBytes = 5;         // reply_id is fixed32 (tag + 4)

    public static int BytesOf(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : System.Text.Encoding.UTF8.GetByteCount(text);

    /// <summary>Text bytes that fit one packet: 228 on a channel, 220 with an authentication tag (direct
    /// message, AEAD channel); a reply costs 5 more.</summary>
    public static int MaxTextBytes(uint replyId = 0, bool authTag = false) =>
        PayloadLimit(authTag) - PortAndLengthBytes - (replyId != 0 ? ReplyIdBytes : 0);

    /// <summary>Exact size of the Data proto the client would send.</summary>
    public static int EncodedSize(string? text, uint replyId = 0) => new Data
    {
        Portnum = PortNum.TextMessageApp,
        Payload = ByteString.CopyFromUtf8(text ?? string.Empty),
        ReplyId = replyId,
    }.CalculateSize();

    public static bool Fits(string? text, uint replyId = 0, bool authTag = false) =>
        EncodedSize(text, replyId) <= PayloadLimit(authTag);
}
