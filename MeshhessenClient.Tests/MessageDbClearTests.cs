using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// "Clear message DB" (user report, 2026-12): the button emptied only the file named after the channel's
/// current name. A channel keeps its messages in several files, one per (index, name at storage time):
/// a message that arrived before the channel list was loaded sits under the placeholder name. The view
/// loads all files, so the "cleared" messages were back after the next start.
/// </summary>
public class MessageDbClearTests : IDisposable
{
    private const uint A = 0xA1;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"mh_msgclear_{Guid.NewGuid():N}");
    private readonly MessageDbManager _mgr;
    private uint _id = 1;

    public MessageDbClearTests() => _mgr = new MessageDbManager(_dir);

    public void Dispose()
    {
        _mgr.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private void Store(int index, string name, string text, DateTime? at = null) =>
        _mgr.InsertChannelMessage(index, name, new MessageItem
        {
            Id = _id++, FromId = A, ToId = 0xFFFFFFFF, Message = text, Channel = index.ToString(),
            ChannelName = name, SortTime = at ?? DateTime.Now,
        });

    private List<MessageDbEntry> All() => _mgr.LoadAllChannelMessagesNewest(100);

    [Fact]
    public void ClearChannel_EmptiesEveryFileOfThatChannel()
    {
        Store(1, "Kanal 1", "arrived before the channel list");
        Store(1, "Mesh Hessen", "arrived after it");
        Store(1, "Alter Name", "from before a rename");
        Store(2, "HessenTest", "another channel");
        Assert.Equal(4, Directory.GetFiles(_dir, "channel_*.db").Length);

        int deleted = _mgr.ClearChannelDb(1, "Mesh Hessen");

        Assert.Equal(3, deleted);
        var left = All();
        Assert.Single(left);
        Assert.Equal("another channel", left[0].Message);
    }

    [Fact]
    public void ClearChannel_DoesNotTouchAChannelWhoseIndexOnlyStartsTheSame()
    {
        Store(1, "Mesh Hessen", "channel 1");
        Store(10, "Zehn", "channel 10");
        Assert.Equal(1, _mgr.ClearChannelDb(1, "Mesh Hessen"));
        Assert.Equal("channel 10", Assert.Single(All()).Message);
    }

    [Fact]
    public void ClearChannel_OlderThanKeepsTheRecentOnes()
    {
        Store(1, "Kanal 1", "old", DateTime.Now.AddDays(-40));
        Store(1, "Mesh Hessen", "older", DateTime.Now.AddDays(-100));
        Store(1, "Mesh Hessen", "recent", DateTime.Now.AddDays(-2));

        Assert.Equal(2, _mgr.ClearChannelDb(1, "Mesh Hessen", olderThanDays: 30));
        Assert.Equal("recent", Assert.Single(All()).Message);
    }

    [Fact]
    public void ClearAll_ReportsHowManyMessagesWent()
    {
        Store(0, "ShortSlow", "a");
        Store(1, "Kanal 1", "b");
        Store(1, "Mesh Hessen", "c");
        _mgr.InsertDmMessage(A, new MessageItem { Id = 90, FromId = A, ToId = 0x11, Message = "dm" });

        Assert.Equal(3, _mgr.ClearAllChannelDbs());
        Assert.Empty(All());
        Assert.Equal(1, _mgr.ClearAllDms());
        Assert.Equal(0, _mgr.ClearAllDms());
    }

    [Fact]
    public void ClearChannel_WithoutAnyFileDeletesNothing()
    {
        Assert.Equal(0, _mgr.ClearChannelDb(3, "Nie benutzt"));
        Assert.Empty(Directory.GetFiles(_dir, "channel_*.db"));   // and creates no file
    }

    [Fact]
    public void LoadBefore_ReadsEveryFileOfTheChannel()
    {
        var t0 = DateTime.Now.AddHours(-10);
        Store(1, "Kanal 1", "first", t0);
        Store(1, "Mesh Hessen", "second", t0.AddHours(1));
        Store(1, "Kanal 1", "third", t0.AddHours(2));
        Store(2, "HessenTest", "other channel", t0.AddHours(1));

        long before = new DateTimeOffset(DateTime.Now).ToUnixTimeSeconds();
        var older = _mgr.LoadChannelMessagesBefore(1, "Mesh Hessen", before, 2);

        // The newest two of the channel, oldest first, whichever file they are in.
        Assert.Equal(new[] { "second", "third" }, older.Select(e => e.Message).ToArray());
    }
}
