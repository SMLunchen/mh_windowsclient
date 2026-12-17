using System.Globalization;
using MeshhessenClient.Models;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>Display helpers of the channel list: kind of key, masked key, position precision.</summary>
public class ChannelDisplayTests
{
    private static string B64(int length, byte fill = 0x5A) =>
        Convert.ToBase64String(Enumerable.Repeat(fill, length).ToArray());

    [Theory]
    [InlineData(null, ChannelKeyKind.None)]
    [InlineData("", ChannelKeyKind.None)]
    [InlineData("AA==", ChannelKeyKind.None)]      // one byte 0: encryption switched off
    [InlineData("AQ==", ChannelKeyKind.Default)]   // the default key
    [InlineData("Ag==", ChannelKeyKind.Default)]   // "simple1": default key with the last byte bumped
    [InlineData("not base64 !", ChannelKeyKind.Other)]
    public void ClassifyKey_ShortAndBrokenKeys(string? psk, ChannelKeyKind expected) =>
        Assert.Equal(expected, ChannelInfo.ClassifyKey(psk));

    [Fact]
    public void ClassifyKey_ByLength()
    {
        Assert.Equal(ChannelKeyKind.Aes128, ChannelInfo.ClassifyKey(B64(16)));
        Assert.Equal(ChannelKeyKind.Aes256, ChannelInfo.ClassifyKey(B64(32)));
        Assert.Equal(ChannelKeyKind.Other, ChannelInfo.ClassifyKey(B64(8)));
    }

    [Fact]
    public void ClassifyKey_SpelledOutDefaultKeyIsStillPublic()
    {
        // The expanded form of AQ== (firmware Channels.h, defaultpsk) and its "simple" variant.
        Assert.Equal(ChannelKeyKind.Default, ChannelInfo.ClassifyKey("1PG7OiApB1nwvP+rz05pAQ=="));
        Assert.Equal(ChannelKeyKind.Default, ChannelInfo.ClassifyKey("1PG7OiApB1nwvP+rz05pAg=="));
    }

    [Fact]
    public void KeyKind_SecondaryWithoutKeyUsesThePrimaryKey()
    {
        Assert.Equal(ChannelKeyKind.Inherited, new ChannelInfo { Role = "Secondary", Psk = "" }.KeyKind);
        Assert.Equal(ChannelKeyKind.None, new ChannelInfo { Role = "Primary", Psk = "" }.KeyKind);
        // An explicit zero byte switches encryption off for a secondary channel as well.
        Assert.Equal(ChannelKeyKind.None, new ChannelInfo { Role = "Secondary", Psk = "AA==" }.KeyKind);
        Assert.Equal(ChannelKeyKind.Aes256, new ChannelInfo { Role = "Secondary", Psk = B64(32) }.KeyKind);
    }

    [Theory]
    [InlineData("Primary", true)]
    [InlineData("PRIMARY", true)]
    [InlineData("Secondary", false)]
    [InlineData("", false)]
    public void IsPrimary_FollowsTheRoleName(string role, bool expected) =>
        Assert.Equal(expected, new ChannelInfo { Role = role }.IsPrimary);

    [Fact]
    public void PskMasked_HidesTheKeyLength()
    {
        var shortKey = new ChannelInfo { Psk = "AQ==" };
        var longKey = new ChannelInfo { Psk = B64(32) };
        Assert.Equal(shortKey.PskMasked, longKey.PskMasked);
        Assert.DoesNotContain("AQ", shortKey.PskMasked);
        Assert.True(shortKey.HasPsk);
        Assert.Equal("", new ChannelInfo().PskMasked);
        Assert.False(new ChannelInfo().HasPsk);
    }

    [Theory]
    [InlineData(0u, "Off")]
    [InlineData(13u, "Approx")]
    [InlineData(31u, "Approx")]
    [InlineData(32u, "Exact")]
    public void PositionKind_SplitsOffExactAndBlurred(uint bits, string expected) =>
        Assert.Equal(expected, new ChannelInfo { PositionPrecision = bits }.PositionKind);

    [Fact]
    public void PrecisionText_NamesTheBlurRadius()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        var de = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal("", ChannelInfo.PrecisionText(0, en));
        Assert.Equal("", ChannelInfo.PrecisionText(32, en));
        Assert.Equal("≈ 23 km", ChannelInfo.PrecisionText(10, en));
        Assert.Equal("≈ 2.9 km", ChannelInfo.PrecisionText(13, en));
        Assert.Equal("≈ 2,9 km", ChannelInfo.PrecisionText(13, de));
        Assert.Equal("≈ 360 m", ChannelInfo.PrecisionText(16, en));
        Assert.Equal("≈ 50 m", ChannelInfo.PrecisionText(19, en));
    }
}
