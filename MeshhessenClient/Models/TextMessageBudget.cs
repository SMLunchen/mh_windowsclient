using Google.Protobuf;
using Meshtastic.Protobufs;

namespace MeshhessenClient.Models;

/// <summary>Size budget of a text message. The firmware refuses a packet whose encoded Data proto exceeds
/// DATA_PAYLOAD_LEN (233 bytes) with a TooLarge NAK; the Android app checks exactly that bound on the whole
/// encoded Data (<c>CommandSenderImpl.sendData</c>). Characters are not bytes: umlauts take 2, Hebrew and
/// Cyrillic 2 per letter, most emoji 4 — a 200-character box could hold a 400-byte message (#98).</summary>
public static class TextMessageBudget
{
    /// <summary>Constants.DATA_PAYLOAD_LEN — the encoded Data proto must fit this.</summary>
    public const int MaxPayloadBytes = 233;
    private const int PortAndLengthBytes = 5;   // portnum (tag + value) + payload tag + two-byte length varint (≥ 128)
    private const int ReplyIdBytes = 5;         // reply_id is fixed32 (tag + 4)

    public static int BytesOf(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : System.Text.Encoding.UTF8.GetByteCount(text);

    /// <summary>Text bytes that fit one packet (228, or 223 when the message is a reply).</summary>
    public static int MaxTextBytes(uint replyId = 0) =>
        MaxPayloadBytes - PortAndLengthBytes - (replyId != 0 ? ReplyIdBytes : 0);

    /// <summary>Exact size of the Data proto the client would send.</summary>
    public static int EncodedSize(string? text, uint replyId = 0) => new Data
    {
        Portnum = PortNum.TextMessageApp,
        Payload = ByteString.CopyFromUtf8(text ?? string.Empty),
        ReplyId = replyId,
    }.CalculateSize();

    public static bool Fits(string? text, uint replyId = 0) => EncodedSize(text, replyId) <= MaxPayloadBytes;
}
