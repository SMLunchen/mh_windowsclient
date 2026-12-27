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

    /// <summary>
    /// The newest <paramref name="count"/> of the given rows, oldest first, with the second the selection
    /// ends in complete (so it can be longer than asked for). Rows of several files of one channel are
    /// merged with this; each file has to deliver its own newest <paramref name="count"/> with complete
    /// seconds, then the result is exactly the newest of the channel.
    /// </summary>
    public static List<MessageDbEntry> NewestCompleteSeconds(IEnumerable<MessageDbEntry> rows, int count)
    {
        var newestFirst = rows.OrderByDescending(e => e.Timestamp).ToList();   // stable: ties keep the order they came in
        if (newestFirst.Count > count && count > 0)
        {
            long edge = newestFirst[count - 1].Timestamp;
            int take = count;
            while (take < newestFirst.Count && newestFirst[take].Timestamp == edge) take++;
            newestFirst.RemoveRange(take, newestFirst.Count - take);
        }
        else if (count <= 0) newestFirst.Clear();
        return InTimeOrder(newestFirst);
    }

    /// <summary>Oldest first; rows of one second in the order they were stored. A stable sort on purpose:
    /// List.Sort is not, and it shuffled the messages of a reconnect backlog, which all carry the same second.</summary>
    public static List<MessageDbEntry> InTimeOrder(IEnumerable<MessageDbEntry> rows)
        => rows.OrderBy(e => e.Timestamp).ThenBy(e => e.Id).ToList();
}

/// <summary>
/// How far back each conversation has been read from the database without a gap. The next page of a
/// conversation continues below this mark. The mark used to be "the oldest message on screen", which is
/// something else: a message the node delivered late with its real time, or a row from a second file of
/// the channel, sits far below the loaded range, and the pager then skipped everything in between.
/// </summary>
public sealed class HistoryCursors
{
    private readonly Dictionary<string, long> _oldest = new();

    public static string Channel(int index) => $"ch:{index}";
    public static string Dm(uint partner) => $"dm:{partner}";
    public static string For(MessageDbEntry e) => e.PartnerId != 0 ? Dm(e.PartnerId) : Channel(e.ChannelIndex);

    /// <summary>Load rows older than this. Nothing read yet: everything, newest first.</summary>
    public long Before(string context) => _oldest.TryGetValue(context, out var t) ? t : long.MaxValue;

    /// <summary>Rows that were read from the database for their conversations, each as a gapless range up to now
    /// or up to the mark so far.</summary>
    public void Loaded(IEnumerable<MessageDbEntry> rows)
    {
        foreach (var e in rows)
        {
            var ctx = For(e);
            if (!_oldest.TryGetValue(ctx, out var t) || e.Timestamp < t) _oldest[ctx] = e.Timestamp;
        }
    }

    public void Clear() => _oldest.Clear();
}
