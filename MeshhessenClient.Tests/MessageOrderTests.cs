using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// The chat history out of the database, in the order it happened and without holes. A user's channel
/// showed the first messages of the history directly above the newest ones, each block backwards
/// (2026-12-21). Four things came together:
/// the start messages were taken per database FILE, and a channel has two (messages that arrive before
/// the channel list is loaded go into "channel_0_Kanal_0.db"), so the oldest message on screen was weeks
/// older than the rest; the pager continued below "the oldest message on screen" and so skipped
/// everything in between; every page went into the list backwards; and a click on a channel copied the
/// list to the screen without sorting it. The last point lives in MainWindow (RebuildVisibleMessages is
/// the only place that fills the chat now); the other three are tested here.
/// </summary>
public class MessageOrderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"mh_order_{Guid.NewGuid():N}");
    private readonly MessageDbManager _mgr;
    private static readonly DateTime T0 = new(2026, 11, 30, 11, 0, 0, DateTimeKind.Local);
    private const uint Someone = 0xdc354e61;

    public MessageOrderTests() => _mgr = new MessageDbManager(_dir);

    public void Dispose()
    {
        _mgr.Dispose();
        TestDb.ReleaseDir(_dir);
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static long Unix(DateTime local) => new DateTimeOffset(local).ToUnixTimeSeconds();

    private void Store(string channelName, uint packetId, DateTime at) =>
        _mgr.InsertChannelMessage(0, channelName, new MessageItem
            { Id = packetId, FromId = Someone, ToId = 0xFFFFFFFF, Message = $"m{packetId}", SortTime = at });

    private static MessageDbEntry Row(long id, long ts, int channel = 0, uint partner = 0) =>
        new(id, ts, "n", Someone, 0xFFFFFFFF, (uint)id, "m", channel, "LongFast", false, false, 0, "", "", "", "", partner);

    /// <summary>Pages a channel the way the window does: start messages, then page by page below the mark.</summary>
    private List<uint> PageThroughChannel(int floor, int page)
    {
        var cursors = new HistoryCursors();
        var seen = new List<MessageDbEntry>();
        var start = _mgr.LoadAllChannelMessagesNewest(floor);
        cursors.Loaded(start);
        seen.AddRange(start);
        for (int guard = 0; guard < 200; guard++)
        {
            var older = _mgr.LoadChannelMessagesBefore(0, "LongFast", cursors.Before(HistoryCursors.Channel(0)), page);
            if (older.Count == 0) break;
            cursors.Loaded(older);
            seen.AddRange(older);
        }
        return MessageHistory.InTimeOrder(seen).Select(e => e.PacketId).ToList();
    }

    [Fact]
    public void AChannelWithTwoFiles_IsPagedWithoutAHole()
    {
        // what arrived before the channel list was there, on the first day
        for (uint i = 0; i < 5; i++) Store("Kanal 0", 1 + i, T0.AddMinutes(i));
        // the channel under its name, three weeks of it
        for (uint i = 0; i < 100; i++) Store("LongFast", 100 + i, T0.AddHours(5 + i * 5));

        // the start is the newest of the CHANNEL: nothing of the first day belongs to it
        var start = _mgr.LoadAllChannelMessagesNewest(20);
        Assert.Equal(20, start.Count);
        Assert.All(start, e => Assert.InRange(e.PacketId, 180u, 199u));

        var all = PageThroughChannel(floor: 20, page: 50);
        Assert.Equal(Enumerable.Range(1, 5).Concat(Enumerable.Range(100, 100)).Select(i => (uint)i), all);
    }

    [Fact]
    public void ASecondFullOfMessages_IsNeverCutInHalf()
    {
        // a reconnect backlog stored with one time, as older versions did: twelve rows in one second
        for (uint i = 0; i < 12; i++) Store("LongFast", 10 + i, T0);
        for (uint i = 0; i < 6; i++) Store("LongFast", 50 + i, T0.AddMinutes(1 + i));

        // a page that ends inside that second takes the whole second
        var page = _mgr.LoadChannelMessagesBefore(0, "LongFast", Unix(T0.AddMinutes(4)), 5);
        Assert.Equal(new uint[] { 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 50, 51, 52 }, page.Select(e => e.PacketId));

        // and paging in small steps reaches every row exactly once, in the order they were stored
        var all = PageThroughChannel(floor: 4, page: 4);
        Assert.Equal(Enumerable.Range(10, 12).Concat(Enumerable.Range(50, 6)).Select(i => (uint)i), all);
    }

    [Fact]
    public void RowsOfOneSecond_KeepTheOrderTheyWereStoredIn()
    {
        // List.Sort is not stable; question and answer of one second swapped places
        var rows = Enumerable.Range(1, 40).Select(i => Row(i, ts: 1000)).Reverse().ToList();
        Assert.Equal(Enumerable.Range(1, 40).Select(i => (long)i), MessageHistory.InTimeOrder(rows).Select(e => e.Id));
    }

    [Fact]
    public void NewestCompleteSeconds_TakesTheNewestAndFinishesTheLastSecond()
    {
        var rows = new[] { Row(1, 10), Row(2, 20), Row(3, 20), Row(4, 20), Row(5, 30), Row(6, 40) };
        Assert.Equal(new long[] { 5, 6 }, MessageHistory.NewestCompleteSeconds(rows, 2).Select(e => e.Id));
        Assert.Equal(new long[] { 2, 3, 4, 5, 6 }, MessageHistory.NewestCompleteSeconds(rows, 3).Select(e => e.Id));   // 20 is the edge: all three
        Assert.Equal(6, MessageHistory.NewestCompleteSeconds(rows, 50).Count);
        Assert.Empty(MessageHistory.NewestCompleteSeconds(rows, 0));
    }

    [Fact]
    public void TheMarkOfAConversation_IsWhatWasReadFromTheDatabase_PerConversation()
    {
        var c = new HistoryCursors();
        Assert.Equal(long.MaxValue, c.Before(HistoryCursors.Channel(0)));        // nothing read: start with the newest

        c.Loaded(new[] { Row(1, 500), Row(2, 400), Row(3, 900, channel: 1), Row(4, 700, partner: 0x42) });
        Assert.Equal(400, c.Before(HistoryCursors.Channel(0)));
        Assert.Equal(900, c.Before(HistoryCursors.Channel(1)));
        Assert.Equal(700, c.Before(HistoryCursors.Dm(0x42)));                    // a DM rides on channel 0 but is its own conversation
        Assert.Equal(long.MaxValue, c.Before(HistoryCursors.Dm(0x43)));

        c.Loaded(new[] { Row(5, 450) });                                          // never moves forward again
        Assert.Equal(400, c.Before(HistoryCursors.Channel(0)));

        c.Clear();
        Assert.Equal(long.MaxValue, c.Before(HistoryCursors.Channel(0)));
    }

    [Fact]
    public void ALateDeliveryWithItsRealTime_DoesNotMoveTheMark()
    {
        // The node hands over a message from last week after connecting. It is on screen with its real
        // time, far below everything loaded. The pager used to continue below IT and skipped the week.
        for (uint i = 0; i < 30; i++) Store("LongFast", 100 + i, T0.AddHours(i));
        var cursors = new HistoryCursors();
        cursors.Loaded(_mgr.LoadAllChannelMessagesNewest(5));
        long mark = cursors.Before(HistoryCursors.Channel(0));

        // (a live message is put into the list by the window; it never passes through Loaded)
        var next = _mgr.LoadChannelMessagesBefore(0, "LongFast", mark, 10);
        Assert.Equal(Enumerable.Range(115, 10).Select(i => (uint)i), next.Select(e => e.PacketId));
    }

    [Fact]
    public void DmStartMessages_FinishTheirLastSecondToo()
    {
        const uint partner = 0x97ff8680;
        for (uint i = 0; i < 4; i++)
            _mgr.InsertDmMessage(partner, new MessageItem { Id = 10 + i, FromId = partner, ToId = 1, Message = "x", SortTime = T0 });
        _mgr.InsertDmMessage(partner, new MessageItem { Id = 20, FromId = partner, ToId = 1, Message = "y", SortTime = T0.AddMinutes(1) });

        var start = _mgr.LoadDmNewestPerPartner(2);
        Assert.Equal(new uint[] { 10, 11, 12, 13, 20 }, start.Select(e => e.PacketId));
        Assert.Empty(_mgr.LoadDmConversationBefore(partner, start.Min(e => e.Timestamp), 50));
    }

    [Theory]
    [InlineData("channel_0_LongFast.db", 0)]
    [InlineData("channel_0_Kanal_0.db", 0)]
    [InlineData("channel_12_Mesh_Hessen.db", 12)]
    [InlineData("channel_0_.db", 0)]
    [InlineData("dm.db", -1)]
    [InlineData("channel_x_Name.db", -1)]
    public void TheChannelIndex_IsReadFromTheFileName(string file, int expected) =>
        Assert.Equal(expected, MessageDbManager.ChannelIndexOfFile(Path.Combine(@"C:\some\dir", file)));
}
