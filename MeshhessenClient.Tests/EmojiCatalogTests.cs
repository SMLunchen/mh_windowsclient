using MeshhessenClient.Helpers;

namespace MeshhessenClient.Tests;

/// <summary>The picker (#92, #94) draws on the full Emoji.Wpf catalogue, not the 32 quick reactions.</summary>
public class EmojiCatalogTests
{
    [Fact]
    public void Catalogue_has_groups_and_well_over_a_thousand_emoji()
    {
        Assert.True(EmojiPickerPopup.Catalog.Groups.Count >= 8, $"groups: {EmojiPickerPopup.Catalog.Groups.Count}");
        Assert.True(EmojiPickerPopup.Catalog.Count > 1000, $"emoji: {EmojiPickerPopup.Catalog.Count}");
        Assert.All(EmojiPickerPopup.Catalog.Groups, g => Assert.False(string.IsNullOrEmpty(g.Icon)));
    }

    [Fact]
    public void Search_finds_by_english_name_and_by_the_emoji_itself()
    {
        Assert.Contains("\U0001F600", EmojiPickerPopup.Catalog.Search("grinning", 50));   // 😀
        Assert.Contains("\U0001FAE1", EmojiPickerPopup.Catalog.Search("salut", 50));      // 🫡 (Unicode 14)
        Assert.Equal(new[] { "\U0001F600" }, EmojiPickerPopup.Catalog.Search("\U0001F600", 50).Take(1));
        Assert.Empty(EmojiPickerPopup.Catalog.Search("   ", 50));
        Assert.True(EmojiPickerPopup.Catalog.Search("face", 10).Count <= 10);
    }
}
