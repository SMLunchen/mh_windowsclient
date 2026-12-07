using MeshhessenClient.Models;

namespace MeshhessenClient.Tests;

/// <summary>
/// Older history is paged in only when the user really scrolls up. A list that is not scrollable sits at
/// offset 0 forever; every layout pass used to re-trigger the load until the whole database was on screen
/// (messages from weeks ago appeared "on their own" after a start with a quiet channel).
/// </summary>
public class MessageHistoryTests
{
    [Fact]
    public void Not_scrollable_never_loads()
    {
        Assert.False(MessageHistory.ShouldLoadOlder(extentHeight: 300, viewportHeight: 600, verticalOffset: 0, verticalChange: 0));
        Assert.False(MessageHistory.ShouldLoadOlder(extentHeight: 600, viewportHeight: 600, verticalOffset: 0, verticalChange: -5));
    }

    [Fact]
    public void Scrolling_up_into_the_top_edge_loads()
    {
        Assert.True(MessageHistory.ShouldLoadOlder(extentHeight: 2000, viewportHeight: 600, verticalOffset: 4, verticalChange: -48));
    }

    [Fact]
    public void A_list_that_does_not_fill_the_viewport_gets_one_fill_page()
    {
        Assert.True(MessageHistory.NeedsFill(extentHeight: 300, viewportHeight: 600));
        Assert.True(MessageHistory.NeedsFill(extentHeight: 600, viewportHeight: 600));
        Assert.False(MessageHistory.NeedsFill(extentHeight: 601, viewportHeight: 600));
    }

    [Fact]
    public void Growth_from_a_prepend_or_a_scroll_down_does_not_load()
    {
        Assert.False(MessageHistory.ShouldLoadOlder(extentHeight: 2000, viewportHeight: 600, verticalOffset: 0, verticalChange: 0));   // layout pass
        Assert.False(MessageHistory.ShouldLoadOlder(extentHeight: 2000, viewportHeight: 600, verticalOffset: 5, verticalChange: 5));   // moving down
        Assert.False(MessageHistory.ShouldLoadOlder(extentHeight: 2000, viewportHeight: 600, verticalOffset: 400, verticalChange: -48)); // not at the top
    }
}
