namespace MeshhessenClient.Models;

/// <summary>Rules for paging message history out of the database.</summary>
public static class MessageHistory
{
    /// <summary>Whether a scroll event means "the user pulled the list to the top": the content has to be
    /// scrollable at all — a short list (quiet channel, few messages in the 24 h window) sits at offset 0
    /// permanently, and every layout pass re-triggered the load until weeks-old messages were on screen
    /// "by themselves" — and the movement has to go upwards into the top edge.</summary>
    public static bool ShouldLoadOlder(double extentHeight, double viewportHeight, double verticalOffset,
                                      double verticalChange, double topEdge = 10)
        => extentHeight > viewportHeight + 0.5 && verticalChange < 0 && verticalOffset < topEdge;

    /// <summary>A list that does not even fill its viewport cannot be scrolled, so the scroll rule above can
    /// never fire on it: when such a conversation is opened, exactly one more page is pulled (bounded, not a loop).</summary>
    public static bool NeedsFill(double extentHeight, double viewportHeight)
        => extentHeight <= viewportHeight + 0.5;
}
