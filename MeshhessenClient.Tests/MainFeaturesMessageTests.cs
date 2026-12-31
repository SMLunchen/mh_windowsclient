using MeshhessenClient.Models;
using MeshhessenClient.Services;
using NodeInfo = MeshhessenClient.Models.NodeInfo;

namespace MeshhessenClient.Tests;

/// <summary>
/// Messages of this round: the search over all stored conversations, muting a channel or a DM partner,
/// the "unmessagable" flag of a node and the look-up of the Store &amp; Forward history request.
/// </summary>
public class MainFeaturesMessageTests : IDisposable
{
    private const uint Alice = 0xA1, Bob = 0xB2, Me = 0x01;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"mh_msgsearch_{Guid.NewGuid():N}");
    private readonly MessageDbManager _mgr;
    private uint _id = 1;
    private readonly DateTime _t0 = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Local);

    public MainFeaturesMessageTests() => _mgr = new MessageDbManager(_dir);

    public void Dispose()
    {
        _mgr.Dispose();
        TestDb.ReleaseDir(_dir);
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private void Channel(int index, string name, string from, string text, int minute, bool encrypted = false) =>
        _mgr.InsertChannelMessage(index, name, new MessageItem
        {
            Id = _id++, From = from, FromId = Alice, ToId = 0xFFFFFFFF, Message = text, Channel = index.ToString(),
            ChannelName = name, SortTime = _t0.AddMinutes(minute), IsEncrypted = encrypted,
        });

    private void Dm(uint partner, string from, string text, int minute, bool own = false) =>
        _mgr.InsertDmMessage(partner, new MessageItem
        {
            Id = _id++, From = from, FromId = own ? Me : partner, ToId = own ? partner : Me, Message = text,
            SortTime = _t0.AddMinutes(minute),
        });

    // ── search ───────────────────────────────────────────────────────────────

    [Fact]
    public void Search_FindsTextAndSenderNames_InEveryChannelAndConversation_NewestFirst()
    {
        Channel(0, "LongFast", "Alice", "Antenne steht wieder", 1);
        Channel(1, "Mesh Hessen", "Bob", "Wer hat eine ANTENNE übrig?", 5);
        Channel(1, "Kanal 1", "Carol", "ältere Datei desselben Kanals, Antenne", 2);      // a second file of slot 1
        Dm(Bob, "Bob", "die antenne kommt morgen", 9);
        Dm(Alice, "Ich", "an Alice: ohne das Wort", 10, own: true);
        Channel(0, "LongFast", "Antennenbauer", "ganz anderer Text", 3);                  // the sender name matches

        var hits = _mgr.Search("antenne");

        Assert.Equal(new[]
        {
            "die antenne kommt morgen",                    // minute 9, direct message
            "Wer hat eine ANTENNE übrig?",                 // 5
            "ganz anderer Text",                           // 3, found by its sender name
            "ältere Datei desselben Kanals, Antenne",      // 2
            "Antenne steht wieder",                        // 1
        }, hits.Select(h => h.Message));
        Assert.Equal(Bob, hits[0].PartnerId);
        Assert.Equal(0u, hits[1].PartnerId);
        Assert.Equal(1, hits[1].ChannelIndex);
        Assert.Equal("Mesh Hessen", hits[1].ChannelName);
        Assert.Equal(new DateTimeOffset(_t0.AddMinutes(5)).ToUnixTimeSeconds(), hits[1].Timestamp);

        Assert.Equal(2, _mgr.Search("antenne", limit: 2).Count);                           // the newest two
        Assert.Empty(_mgr.Search("gibt es nicht"));
        Assert.Empty(_mgr.Search("   "));
    }

    [Fact]
    public void Search_IgnoresCase_AlsoForUmlauts()
    {
        Channel(0, "LongFast", "Jürgen", "ÜBERTRAGUNG läuft", 1);
        Channel(0, "LongFast", "Bob", "Größe passt", 2);

        Assert.Single(_mgr.Search("übertragung"));
        Assert.Single(_mgr.Search("LÄUFT"));
        Assert.Single(_mgr.Search("GRÖSSE".Replace("SS", "ß")));          // "GRÖßE"
        Assert.Single(_mgr.Search("jürgen"));                             // the sender, lower case
        Assert.Single(_mgr.Search("JÜRGEN"));
    }

    [Theory]
    [InlineData("100%", "Akku 100% voll")]
    [InlineData("%", "Akku 100% voll")]
    [InlineData("a_b", "Datei a_b.txt")]
    [InlineData("_", "Datei a_b.txt")]
    [InlineData("geht's", "Wie geht's dir?")]
    [InlineData("'", "Wie geht's dir?")]
    [InlineData(@"C:\temp", @"Pfad C:\temp\log")]
    [InlineData("'; DROP TABLE messages; --", "Robert'; DROP TABLE messages; --")]
    public void Search_TakesSpecialCharactersLiterally(string needle, string expected)
    {
        Channel(0, "LongFast", "Alice", "Akku 100% voll", 1);
        Channel(0, "LongFast", "Alice", "Akku 100 Prozent voll", 2);          // "100%" must not match this
        Channel(0, "LongFast", "Alice", "Datei a_b.txt", 3);
        Channel(0, "LongFast", "Alice", "Datei aXb.txt", 4);                  // "a_b" must not match this
        Channel(0, "LongFast", "Alice", "Wie geht's dir?", 5);
        Channel(0, "LongFast", "Alice", @"Pfad C:\temp\log", 6);
        Channel(0, "LongFast", "Alice", "Robert'; DROP TABLE messages; --", 7);

        var hits = _mgr.Search(needle);
        Assert.Contains(hits, h => h.Message == expected);
        if (needle is "100%" or "a_b" or "geht's" or @"C:\temp") Assert.Single(hits);
        Assert.Equal(7, _mgr.LoadAllChannelMessagesNewest(100).Count);        // and the table is still there
    }

    [Fact]
    public void LikePattern_EscapesTheWildcardsAndTheEscapeCharacter()
    {
        Assert.Equal("%abc%", MessageDatabaseService.LikePattern("ABC"));
        Assert.Equal(@"%100\%%", MessageDatabaseService.LikePattern("100%"));
        Assert.Equal(@"%a\_b%", MessageDatabaseService.LikePattern("a_b"));
        Assert.Equal(@"%c:\\temp%", MessageDatabaseService.LikePattern(@"C:\temp"));
        Assert.Equal("%'%", MessageDatabaseService.LikePattern("'"));         // the quote is the parameter's business
    }

    [Fact]
    public void Search_LeavesOutMessagesThatAreStillEncrypted()
    {
        Channel(0, "LongFast", "Alice", "geheimer Platzhalter", 1, encrypted: true);
        Channel(0, "LongFast", "Alice", "geheimer Klartext", 2);
        Assert.Equal(new[] { "geheimer Klartext" }, _mgr.Search("geheimer").Select(h => h.Message));
    }

    [Fact]
    public void TheStretchBetweenAHitAndTheLoadedHistory_IsReadWithoutAGap()
    {
        for (int minute = 0; minute < 10; minute++) Channel(2, "Verein", "Alice", $"Nachricht {minute}", minute);
        Channel(2, "Kanal 2", "Alice", "aus der zweiten Datei", 4);
        Channel(3, "Anderer", "Alice", "anderer Kanal", 4);
        long At(int minute) => new DateTimeOffset(_t0.AddMinutes(minute)).ToUnixTimeSeconds();

        var range = _mgr.LoadChannelMessagesRange(2, At(3), At(7));           // from the hit (minute 3) up to what is loaded (7)

        Assert.Equal(new[] { "Nachricht 3", "Nachricht 4", "Nachricht 5", "Nachricht 6", "aus der zweiten Datei" },
            range.Select(r => r.Message).OrderBy(m => m, StringComparer.Ordinal));
        Assert.DoesNotContain(range, r => r.Message is "Nachricht 7" or "Nachricht 2" or "anderer Kanal");
        Assert.True(range.Zip(range.Skip(1)).All(p => p.First.Timestamp <= p.Second.Timestamp));     // oldest first

        Dm(Bob, "Bob", "eins", 1);
        Dm(Bob, "Bob", "zwei", 2);
        Dm(Alice, "Alice", "fremd", 2);
        Assert.Equal(new[] { "zwei" }, _mgr.LoadDmConversationRange(Bob, At(2), At(5)).Select(r => r.Message));
    }

    [Fact]
    public void ASearchHit_ShowsItsTextOnOneLine()
    {
        Assert.Equal("erste Zeile  zweite", MessageSearchHit.OneLine("erste Zeile\r\nzweite"));
        Assert.Equal(new string('x', 160) + "…", MessageSearchHit.OneLine(new string('x', 400)));
        Assert.Equal(string.Empty, MessageSearchHit.OneLine(null));
    }

    // ── mute ─────────────────────────────────────────────────────────────────

    [Fact]
    public void AMuteEndsByItself_AndOneWithoutEndStays()
    {
        var now = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var mutes = new MuteList(now: () => now);

        mutes.MuteChannel("Mesh Hessen", MuteList.DurationOf("8h"));
        mutes.MuteChannel("Verein", MuteList.DurationOf("week"));
        mutes.MuteDm(Bob, MuteList.DurationOf("forever"));
        Assert.True(mutes.IsChannelMuted("Mesh Hessen"));
        Assert.True(mutes.IsChannelMuted("Verein"));
        Assert.True(mutes.IsDmMuted(Bob));
        Assert.False(mutes.IsChannelMuted("LongFast"));
        Assert.False(mutes.IsChannelMuted("mesh hessen"));                    // a channel goes by its exact name
        Assert.False(mutes.IsDmMuted(Alice));
        Assert.False(mutes.IsChannelMuted(null));

        now = now.AddHours(7).AddMinutes(50);                                 // inside the eight hours
        Assert.True(mutes.IsChannelMuted("Mesh Hessen"));
        Assert.False(mutes.PruneExpired());

        now = now.AddMinutes(20);                                             // ten minutes past
        Assert.False(mutes.IsChannelMuted("Mesh Hessen"));
        Assert.True(mutes.IsChannelMuted("Verein"));
        Assert.True(mutes.PruneExpired());                                    // something to store
        Assert.DoesNotContain("Mesh Hessen", mutes.Channels.Keys);
        Assert.False(mutes.PruneExpired());

        now = now.AddDays(7);
        Assert.False(mutes.IsChannelMuted("Verein"));
        Assert.True(mutes.IsDmMuted(Bob));                                    // "until I switch it on again"
        now = now.AddYears(5);
        Assert.True(mutes.IsDmMuted(Bob));
        Assert.Equal(MuteList.Forever, mutes.DmPartners[Bob]);

        Assert.True(mutes.UnmuteDm(Bob));
        Assert.False(mutes.IsDmMuted(Bob));
        Assert.False(mutes.UnmuteDm(Bob));
    }

    [Fact]
    public void StoredMutes_ComeBackAsTheyWere_AndFollowANodeToItsNewNumber()
    {
        var now = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var first = new MuteList(now: () => now);
        first.MuteChannel("Mesh Hessen", TimeSpan.FromHours(8));
        first.MuteDm(Bob, null);

        var restored = new MuteList(first.Channels, first.DmPartners, () => now.AddHours(1));
        Assert.True(restored.IsChannelMuted("Mesh Hessen"));
        Assert.True(restored.IsDmMuted(Bob));
        Assert.Equal(now.AddHours(8).ToUnixTimeSeconds(), restored.Channels["Mesh Hessen"]);

        var later = new MuteList(first.Channels, first.DmPartners, () => now.AddHours(9));      // after a restart, past the time
        Assert.False(later.IsChannelMuted("Mesh Hessen"));

        Assert.True(restored.MoveDm(Bob, 0xB3));
        Assert.False(restored.IsDmMuted(Bob));
        Assert.True(restored.IsDmMuted(0xB3));
        Assert.False(restored.MoveDm(Alice, 0xA2));                           // nothing to move

        // the copies handed out are copies
        first.Channels["Fremd"] = 0;
        Assert.False(first.IsChannelMuted("Fremd"));
    }

    [Fact]
    public void AMutedPartner_DoesNotOpenTheDmWindow_ButTheUnreadCounterCounts()
    {
        WpfTestApp.Run(() =>
        {
            var window = new DirectMessagesWindow(new MeshtasticProtocolService(new FakeConnectionService()), Me)
            {
                AutoPopup = true,                              // the global switch says "open by itself"
                IsPartnerMuted = id => id == Bob,
            };
            try
            {
                int unread = -1;
                window.UnreadCountChanged += count => unread = count;

                window.AddOrUpdateMessage(new MessageItem
                {
                    Id = 4711, From = "Bob", FromId = Bob, ToId = Me, Message = "hörst du mich?", SortTime = DateTime.Now,
                });
                // AddOrUpdateMessage queues its work: let the queue run
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { },
                    System.Windows.Threading.DispatcherPriority.ContextIdle);

                Assert.False(window.IsVisible);                // not opened
                Assert.Equal(1, window.TotalUnreadCount);      // but counted
                Assert.Equal(1, unread);
                // and the tab says that the partner is muted
                var titles = Logical<System.Windows.Controls.TextBlock>(window).Select(t => t.Text).ToList();
                Assert.Contains(titles, t => t.StartsWith("🔕", StringComparison.Ordinal) && t.Contains("Bob"));
            }
            finally { window.Close(); }
        });
    }

    private static IEnumerable<T> Logical<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var deeper in Logical<T>(child)) yield return deeper;
        }
    }

    // ── members other parts of the round add, looked up by name ──────────────

    [Fact]
    public void Unmessagable_IsReadFromTheNodeWhenTheModelCarriesIt()
    {
        var node = new NodeInfo { NodeId = Alice };
        Assert.False(LateBound.IsUnmessagable(node));
        Assert.False(LateBound.IsUnmessagable(null));

        var flag = typeof(NodeInfo).GetProperty("IsUnmessagable");
        if (flag == null) return;                                             // the model does not carry it yet
        flag.SetValue(node, true);
        Assert.True(LateBound.IsUnmessagable(node));
    }

    private sealed class WithHistory
    {
        public int Calls;
        public Task RequestStoreForwardHistoryAsync() { Calls++; return Task.CompletedTask; }
    }

    private enum Outcome { Sent, NoServerKnown }

    private sealed class WithOptionalParameters
    {
        public (uint Server, int Minutes)? Asked;
        public Task<Outcome> RequestStoreForwardHistoryAsync(uint server = 7, int minutes = 120)
        {
            Asked = (server, minutes);
            return Task.FromResult(Outcome.NoServerKnown);
        }
    }

    private sealed class WithAsyncBody
    {
        public async Task RequestStoreForwardHistoryAsync() => await Task.Yield();
    }

    private sealed class WithRequiredParameter
    {
        public Task RequestStoreForwardHistoryAsync(uint server) => Task.CompletedTask;
    }

    [Fact]
    public async Task TheHistoryRequest_IsFoundByName_AndIsNoButtonWhenItIsMissing()
    {
        var plain = new WithHistory();
        var request = LateBound.StoreForwardHistoryRequest(plain);
        Assert.NotNull(request);
        Assert.Null(await request!());                                        // a plain Task answers nothing
        Assert.Equal(1, plain.Calls);
        Assert.Null(await LateBound.StoreForwardHistoryRequest(new WithAsyncBody())!());

        var optional = new WithOptionalParameters();
        string? outcome = await LateBound.StoreForwardHistoryRequest(optional)!();
        Assert.Equal((7u, 120), optional.Asked);                              // optional parameters keep their defaults
        Assert.Equal("NoServerKnown", outcome);                               // the outcome by its name

        // the real service of this build, if it has the request: it answers with an outcome, never silently
        var real = LateBound.StoreForwardHistoryRequest(new MeshtasticProtocolService(new FakeConnectionService()));
        if (real != null) Assert.False(string.IsNullOrEmpty(await real()));

        Assert.Null(LateBound.StoreForwardHistoryRequest(new WithRequiredParameter()));     // we would not know what to pass
        Assert.Null(LateBound.StoreForwardHistoryRequest(new object()));
        Assert.Null(LateBound.StoreForwardHistoryRequest(null));
    }
}
