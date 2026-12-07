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
