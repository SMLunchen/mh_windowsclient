using MeshhessenClient.Models;

namespace MeshhessenClient.Tests;

/// <summary>
/// One packet carries 233 bytes of encoded Data (Constants.DATA_PAYLOAD_LEN) — the Android app checks the
/// same bound. The old 200-character cap counted characters: Hebrew, umlauts and emoji take 2–4 bytes each,
/// so a message could pass the box and come back as a TooLarge NAK (#98).
/// </summary>
public class TextMessageBudgetTests
{
    [Fact]
    public void Ascii_fits_up_to_228_bytes_without_a_reply()
    {
        Assert.Equal(228, TextMessageBudget.MaxTextBytes());
        Assert.True(TextMessageBudget.Fits(new string('a', 228)));
        Assert.Equal(233, TextMessageBudget.EncodedSize(new string('a', 228)));
        Assert.False(TextMessageBudget.Fits(new string('a', 229)));
    }

    [Fact]
    public void A_packet_with_an_authentication_tag_has_eight_bytes_less()
    {
        // Direct message (PKC) and AEAD channel: the firmware refuses the packet when
        // encoded Data + 16 (header) + 12 (tag) exceeds 255, and adds its two-byte bitfield first.
        Assert.Equal(220, TextMessageBudget.MaxTextBytes(authTag: true));
        Assert.True(TextMessageBudget.Fits(new string('a', 220), authTag: true));
        Assert.Equal(225, TextMessageBudget.EncodedSize(new string('a', 220)));
        Assert.True(TextMessageBudget.EncodedSize(new string('a', 220)) + 2 + 16 + 12 <= 255);
        Assert.False(TextMessageBudget.Fits(new string('a', 221), authTag: true));
        Assert.True(TextMessageBudget.Fits(new string('a', 221)));          // a channel message still fits

        Assert.Equal(215, TextMessageBudget.MaxTextBytes(replyId: 0x12345678, authTag: true));
        Assert.False(TextMessageBudget.Fits(new string('a', 216), replyId: 0x12345678, authTag: true));
    }

    [Fact]
    public void A_composed_emoji_takes_far_more_than_four_bytes()
    {
        Assert.Equal(4, TextMessageBudget.BytesOf("\U0001F44D"));                         // thumbs up
        Assert.Equal(8, TextMessageBudget.BytesOf("\U0001F44D\U0001F3FD"));               // with a skin tone
        Assert.Equal(8, TextMessageBudget.BytesOf("\U0001F1E9\U0001F1EA"));               // flag: two regional indicators
        Assert.Equal(25, TextMessageBudget.BytesOf("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466")); // family of four
    }

    [Fact]
    public void A_broadcast_is_signed_only_while_the_signature_fits()
    {
        // Data + bitfield (2) + signature field (66) + header (16) must stay within 255.
        int signed = TextMessageBudget.EncodedSize(new string('a', TextMessageBudget.MaxSignedTextBytes)) + 2 + 66 + 16;
        Assert.Equal(255, signed);
    }

    [Fact]
    public void A_reply_costs_five_bytes()
    {
        Assert.Equal(223, TextMessageBudget.MaxTextBytes(replyId: 0x12345678));
        Assert.True(TextMessageBudget.Fits(new string('a', 223), replyId: 0x12345678));
        Assert.False(TextMessageBudget.Fits(new string('a', 224), replyId: 0x12345678));
    }

    [Fact]
    public void Characters_are_not_bytes()
    {
        Assert.Equal(2, TextMessageBudget.BytesOf("ä"));
        Assert.Equal(4, TextMessageBudget.BytesOf("\U0001F600"));
        var hebrew = new string('ש', 115);            // 115 letters = 230 bytes: passed the old 200-character box
        Assert.Equal(230, TextMessageBudget.BytesOf(hebrew));
        Assert.False(TextMessageBudget.Fits(hebrew));
        Assert.True(TextMessageBudget.Fits(new string('ש', 114)));
    }

    [Fact]
    public void Empty_text_is_fine()
    {
        Assert.Equal(0, TextMessageBudget.BytesOf(null));
        Assert.True(TextMessageBudget.Fits(string.Empty));
    }
}
