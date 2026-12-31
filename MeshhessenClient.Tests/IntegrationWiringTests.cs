using System.Text.RegularExpressions;

namespace MeshhessenClient.Tests;

/// <summary>
/// The glue between the packages of the round of 2026-12-31: what the protocol service learned to report
/// has to be heard by the main window on EVERY service instance (it is recreated on each connect), windows
/// that stay open across a reconnect have to be handed the new service, and names shown to the user have
/// to be names. These are checks of the wiring, by reading the sources: a missing line here is silent at
/// run time, nothing crashes, the feature just never shows.
/// </summary>
public class IntegrationWiringTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string App(string file) => File.ReadAllText(Path.Combine(Root(), "MeshhessenClient", file));

    /// <summary>Body of a method, from its signature to the next member at the same indentation.</summary>
    private static string Body(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{signature}' not found");
        int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        return source[start..end];
    }

    [Fact]
    public void The_new_events_are_wired_on_every_protocol_service_instance()
    {
        string shared = Body(App("MainWindow.DeviceNotice.cs"), "private void WireSharedProtocolEvents()");
        Assert.Contains("WireModuleEvents();", shared);
        Assert.Contains("NotifyProtocolServiceReplaced();", shared);
        Assert.Contains("ApplyTimeDriftThreshold();", shared);

        string module = Body(App("MainWindow.ModuleEvents.cs"), "private void WireModuleEvents()");
        foreach (var name in new[] { "PaxcountReceived", "MeshBeaconOfferReceived", "FirmwareBuildInfoReceived", "StoreForwardHistoryAnnounced" })
            Assert.Contains($"_protocolService.{name}", module);
    }

    [Fact]
    public void Windows_that_stay_open_follow_the_protocol_service()
    {
        string main = App("MainWindow.xaml.cs");
        Assert.Contains("FollowProtocolService(win, win.RebindProtocolService, win.NotifyDisconnected);", main);
        // both windows: remote administration and the settings of the own node
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(main,
            @"FollowProtocolService\(win, win\.RebindProtocolService, win\.NotifyDisconnected\);").Count);
        // told when the link to the own node drops
        Assert.Contains("NotifyProtocolLinkLost();", main);
    }

    [Fact]
    public void A_refused_request_is_named_in_words()
    {
        var texts = new Dictionary<string, string> { ["StrIwReqKindReaction"] = "Reaktion" };
        string? Find(string key) => texts.TryGetValue(key, out var v) ? v : null;
        Assert.Equal("Reaktion", MainWindow.RequestKindLabel("Reaction", Find));
        Assert.Equal("Traceroute", MainWindow.RequestKindLabel("Traceroute", Find));   // no text of its own: as it is

        // every kind the protocol service tracks beyond the old ones has a text in both languages
        foreach (var file in new[] { "Strings.de.xaml", "Strings.en.xaml" })
        {
            string strings = App(Path.Combine("Resources", file));
            foreach (var kind in new[] { "Reaction", "Waypoint", "StoreForwardHistory" })
                Assert.Contains($"x:Key=\"StrIwReqKind{kind}\"", strings);
        }
        // and the broadcast address is not shown as a node id
        Assert.Contains("var name = NodeLabel(e.DestId);", App("MainWindow.DeviceNotice.cs"));
    }

    [Fact]
    public void The_mesh_hessen_channel_is_recognised_by_name_and_key()
    {
        string main = App("MainWindow.xaml.cs");
        // the key alone is the same class of fault as two list entries sharing a key
        Assert.Empty(Regex.Matches(main, @"_channels\.Any\(c => c\.Psk == MeshHessenPsk\)"));
        Assert.Contains("c.Psk == MeshHessenPsk && c.Name == MeshHessenName", main);
    }

    [Fact]
    public void A_locked_waypoint_is_not_offered_for_deletion()
    {
        string map = App("MainWindow.Map.cs");
        int ask = map.IndexOf("CanModifyWaypoint(wp)", StringComparison.Ordinal);
        int remove = map.IndexOf("_waypoints.Remove(wp);", StringComparison.Ordinal);
        Assert.True(ask >= 0 && remove > ask, "the lock has to be asked before the local copy is dropped");
    }

    [Fact]
    public void The_precision_of_a_position_is_remembered_across_restarts()
    {
        // the device's node database does not keep it: a client that only knew what it heard in this
        // session showed no precision circles after a connect
        string path = Path.Combine(Path.GetTempPath(), $"mh_prec_{Guid.NewGuid():N}.db");
        try
        {
            var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
            using (var db = new MeshhessenClient.Services.TelemetryDatabaseService(path))
            {
                db.UpsertPositionPrecision(0xA1, 13, now.AddDays(-2));
                db.UpsertPositionPrecision(0xA1, 15, now.AddDays(-1));      // the newest packet counts
                db.UpsertPositionPrecision(0xB2, 0, now);                   // "not given" stores nothing
                db.UpsertPositionPrecision(0xC3, 14, now.AddDays(-40));     // as old as a forgotten position
            }
            using (var db = new MeshhessenClient.Services.TelemetryDatabaseService(path))
            {
                var known = db.GetPositionPrecisions(30, now);
                Assert.Equal(15, known[0xA1]);
                Assert.False(known.ContainsKey(0xB2));
                Assert.False(known.ContainsKey(0xC3));
            }
            string service = App(Path.Combine("Services", "MeshtasticProtocolService.cs"));
            Assert.Contains("_db.GetPositionPrecisions()", service);
            Assert.Contains("_db?.UpsertPositionPrecision(packet.From", service);
        }
        finally
        {
            TestDb.Release(path);
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void The_qr_library_is_named_on_the_info_tab()
    {
        Assert.Contains("ZXing.Net", App("MainWindow.xaml"));
        Assert.Contains("ZXing.Net", File.ReadAllText(Path.Combine(Root(), "MeshhessenClient", "MeshhessenClient.csproj")));
    }
}
