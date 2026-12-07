using MeshhessenClient.Models;

namespace MeshhessenClient.Tests;

/// <summary>#101: the styled reaction tooltip renders one line per emoji (chip order, senders by name).</summary>
public class ReactionLinesTests
{
    [Fact]
    public void Lines_follow_the_chip_order_and_name_the_senders()
    {
        var m = new MessageItem();
        m.AddReaction("☁️", 3);
        m.AddReaction("👍", 1, "Anna");
        m.AddReaction("👍", 2, "Max");

        Assert.Equal("👍 ×2  ☁️", m.ReactionsDisplay);
        Assert.Equal(2, m.ReactionLines.Count);
        Assert.Equal("👍", m.ReactionLines[0].Emoji);
        Assert.Equal("Anna, Max", m.ReactionLines[0].Names);
        Assert.Equal(2, m.ReactionLines[0].Count);
        Assert.Equal("☁️", m.ReactionLines[1].Emoji);
        Assert.Equal("!00000003", m.ReactionLines[1].Names);   // no name known → node id
        Assert.Equal("👍  Anna, Max\n☁️  !00000003", m.ReactionsTooltip);
    }

    [Fact]
    public void A_repeated_reaction_from_the_same_sender_is_not_counted_twice()
    {
        var m = new MessageItem();
        m.AddReaction("👍", 1, "Anna");
        m.AddReaction("👍", 1, "Anna");
        Assert.Equal(1, m.ReactionLines[0].Count);
        Assert.Equal("Anna", m.ReactionLines[0].Names);
    }
}
