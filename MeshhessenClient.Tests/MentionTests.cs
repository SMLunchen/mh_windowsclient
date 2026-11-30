using MeshhessenClient.Models;

namespace MeshhessenClient.Tests;

/// <summary>
/// @mentions use the Android/cross-platform wire token "@!xxxxxxxx" (meshtastic/design#21): the node id, not the
/// name, so every client detects it identically; the apps render it as the name.
/// </summary>
public class MentionTests
{
    [Fact]
    public void Wire_token_is_the_hex_id()
    {
        Assert.Equal("@!ffccee11", Mention.Format(0xffccee11));
        Assert.True(Mention.TryParseId("!ffccee11", out var id));
        Assert.Equal(0xffccee11u, id);
        Assert.False(Mention.TryParseId("!ffccee1", out _));
    }

    [Theory]
    [InlineData("hallo @!ffccee11 wie gehts", 0xffccee11u, true)]
    [InlineData("HALLO @!FFCCEE11", 0xffccee11u, true)]           // case-insensitive
    [InlineData("@!ffccee11a ist länger", 0xffccee11u, false)]    // boundary: a longer id is a different node
    [InlineData("mail@!ffccee11", 0xffccee11u, true)]             // the token itself needs no leading space
    [InlineData("@!ffccee11", 0x11223344u, false)]
    [InlineData("", 0xffccee11u, false)]
    [InlineData("@!ffccee11", 0u, false)]
    public void Mentions_node_honours_the_token_boundary(string text, uint nodeId, bool expected)
        => Assert.Equal(expected, Mention.MentionsNode(text, nodeId));

    [Fact]
    public void Token_at_caret_finds_the_mention_being_typed()
    {
        Assert.Equal((0, "ra"), Mention.TokenAtCaret("@ra", 3));
        Assert.Equal((6, "Ge"), Mention.TokenAtCaret("Hallo @Ge", 9));
        Assert.Equal((6, ""), Mention.TokenAtCaret("Hallo @", 7));
        Assert.Null(Mention.TokenAtCaret("mail@host", 9));          // '@' inside a word is not a mention
        Assert.Null(Mention.TokenAtCaret("Hallo @Ge x", 11));       // caret past the token (whitespace)
        Assert.Null(Mention.TokenAtCaret("", 0));
    }

    [Fact]
    public void Candidates_match_short_name_long_name_words_and_id_and_skip_ourselves()
    {
        var nodes = new[]
        {
            new NodeInfo { NodeId = 0x11, ShortName = "ME", LongName = "Me Node", Name = "Me Node" },
            new NodeInfo { NodeId = 0xaabbccdd, ShortName = "GEO", LongName = "Georg Dach", Name = "Georg Dach", LastSeenDateTime = DateTime.Now },
            new NodeInfo { NodeId = 0x22334455, ShortName = "RS", LongName = "Ralf Solar", Name = "Ralf Solar", LastSeenDateTime = DateTime.Now.AddHours(-1) },
        };
        Assert.Equal(new uint[] { 0xaabbccdd, 0x22334455 }, Mention.Candidates(nodes, "", 0x11).Select(n => n.NodeId));
        Assert.Equal(0xaabbccddu, Assert.Single(Mention.Candidates(nodes, "ge", 0x11)).NodeId);     // short name / long-name word
        Assert.Equal(0x22334455u, Assert.Single(Mention.Candidates(nodes, "sol", 0x11)).NodeId);    // second word of the long name
        Assert.Equal(0xaabbccddu, Assert.Single(Mention.Candidates(nodes, "!aabb", 0x11)).NodeId);  // id prefix
        Assert.Empty(Mention.Candidates(nodes, "me", 0x11));                                        // never ourselves
    }
}
