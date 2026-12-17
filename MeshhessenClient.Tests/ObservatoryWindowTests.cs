using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MeshhessenClient.Services;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The observatory window on a small recorded mesh: it must come up, show its figures, the list
/// "needs attention", a selected node with its links, and what a failure would cut off. Texts are the
/// German ones of the test application. MH_OBS_WINDOW_PNG = file renders the window for inspection.
/// </summary>
public class ObservatoryWindowTests : IDisposable
{
    private const uint Me = 0x11, R1 = 0x21, R2 = 0x22, X = 0x31, Y = 0x32, Mq = 0x41;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_obswin_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;

    public ObservatoryWindowTests()
    {
        _db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = Me };
        var now = DateTime.UtcNow;
        uint pid = 1;
        foreach (uint n in new[] { R1, R2, X, Y })
            _db.InsertPacketRx(n, pid++, now.AddHours(-2), 3f, -95, hopCount: n is R1 or R2 ? 0 : 1, wantAck: false, viaMqtt: false, rxNode: Me);
        _db.InsertPacketRx(Mq, pid++, now.AddHours(-2), 0f, 0, hopCount: 3, wantAck: false, viaMqtt: true, rxNode: Me);
        _db.UpsertRfLink(Me, R1, 6f, "rx", now.AddHours(-1));
        _db.UpsertRfLink(Me, R2, -9f, "rx", now.AddHours(-1));
        _db.UpsertRfLink(R1, Me, 4f, "neighborinfo", now.AddHours(-3));
        _db.UpsertRfLink(X, R1, -2f, "neighborinfo", now.AddHours(-3));      // X reports its neighbours: R1 only
        _db.UpsertRfLink(R1, Y, 1f, "traceroute", now.AddHours(-4));
    }

    public void Dispose()
    {
        _db.Dispose();
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    private static void Pump(Func<bool> until, int timeoutMs = 15000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!until() && DateTime.UtcNow < end)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
        Assert.True(until(), "the window did not finish in time");
    }

    private static List<string> Texts(DependencyObject root)
    {
        var list = new List<string>();
        void Walk(DependencyObject o)
        {
            if (o is TextBlock { Text.Length: > 0 } tb) list.Add(tb.Text);
            if (o is ContentControl { Content: string s } && s.Length > 0) list.Add(s);
            int n = VisualTreeHelper.GetChildrenCount(o);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(o, i));
        }
        Walk(root);
        return list;
    }

    private ObservatoryContext Context() => new(Me, new[]
    {
        new GraphNodeInput(Me, "Mein Node", "ICH", "CLIENT", 50.10, 8.60, 32),
        new GraphNodeInput(R1, "Relais Feldberg", "RLF", "ROUTER", 50.23, 8.46, 15),
        new GraphNodeInput(R2, "Relais Süd", "RLS", "CLIENT", 50.02, 8.75, 13),
        new GraphNodeInput(X, "Xaver", "XAV", "CLIENT", 50.35, 8.30, 15),
        new GraphNodeInput(Y, "Yvonne", "YVO", "CLIENT_MUTE"),
    }, HopLimit: 3, ShortHours: 6, LongDays: 7, new Dictionary<uint, string> { [R1] = "Relais Feldberg" });

    [Fact]
    public void TheWindowShowsFiguresFindingsSelectionAndAFailure()
    {
        WpfTestApp.Run(() =>
        {
            // level ground at 200 m instead of the terrain tiles of the map server
            var win = new MeshObservatoryWindow(_db, Context, () => null, windowDays: 7, onlineOn: false,
                terrainLoader: (_, _, _, _) => Task.FromResult<Func<double, double, double?>?>((_, _) => 200.0)) { Width = 1240, Height = 800 };
            ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(win, false);   // the test application has no theme
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.UpdateLayout();

                var texts = Texts(win);
                Assert.Contains("Mesh Observatory", texts);
                Assert.Contains("4", texts);                                        // four radio links: Me-R1, Me-R2, R1-X, R1-Y
                Assert.Contains(texts, t => t.StartsWith("1 in beide Richtungen belegt"));
                Assert.Contains(texts, t => t.Contains("4 über Funk") && t.Contains("1 nur über MQTT"));
                Assert.Contains(texts, t => t.StartsWith("Relais Feldberg: 2 Nodes"));  // the relay with X and Y behind it
                Assert.Contains(texts, t => t.StartsWith("Aus."));                  // the online source is off
                Assert.Contains("Ein Node kam nur über MQTT an", texts);
                Assert.Contains(texts, t => t.StartsWith("Klicke einen Node"));

                win.ShowNode(R1);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Relais Feldberg", texts);
                Assert.Contains(texts, t => t.Contains("!00000021") && t.Contains("über Funk gehört"));
                Assert.Contains(texts, t => t.StartsWith("Position auf etwa 7"));    // 15 bits: about 730 m
                Assert.Contains("Direkter Nachbar deines Nodes", texts);
                Assert.Contains("Bekannte Strecken: 3", texts);
                Assert.Contains(texts, t => t.StartsWith("beide Richtungen") && t.Contains("eigener Empfang") && t.Contains("NeighborInfo"));
                Assert.Contains("Ausfall simulieren", texts);

                win.ShowFailureOf(R1);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Fällt Relais Feldberg aus, verlieren 2 Nodes"));
                Assert.Contains(texts, t => t.StartsWith("Belegt: 1 von 2"));
                Assert.Contains("Simulation beenden", texts);

                win.ShowCriticalNodes();                                            // the tile "critical nodes"
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Kritische Nodes: 1", texts);
                Assert.Contains(texts, t => t.StartsWith("belegt · 2 Nodes hängen daran"));
                Assert.DoesNotContain("Simulation beenden", texts);

                win.ShowNode(Y);                                                    // a node without a position that does not relay
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Position unbekannt"));
                Assert.Contains(texts, t => t.StartsWith("Leitet nicht weiter"));
                Assert.Contains(texts, t => t.StartsWith("Eine Weiterleitung bis zu dir"));
                Assert.DoesNotContain("Simulation beenden", texts);                 // choosing another node ends the simulation

                // ── layers ──
                win.SetLayer(ObservatoryLayer.Coverage);                            // Y is still selected: no position, so only the hint
                win.UpdateLayout();
                Assert.Contains(Texts(win), t => t.StartsWith("Wähle einen Node mit bekannter Position"));
                var coverage = win.ShowCoverageOfAsync(R1);
                Pump(() => coverage.IsCompleted);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Berechnete Funkversorgung", texts);
                Assert.Contains(texts, t => t.StartsWith("Fläche plausibel:"));
                Assert.Contains(texts, t => t.StartsWith("Antennenhöhe nicht bekannt"));
                Assert.Contains(texts, t => t.Contains("gemessene"));     // aligned with measurements, or said that it could not be
                Assert.Contains(texts, t => t.StartsWith("Gemessen: 3 beobachtete Strecken"));
                Assert.Contains(texts, t => t.StartsWith("Berechnet, nicht gemessen"));

                win.SetLayer(ObservatoryLayer.Planning);
                win.UpdateLayout();
                Assert.Contains(Texts(win), t => t.StartsWith("Klicke auf die Karte, um einen Node zu planen"));
                var plan = win.PlaceNodeAsync(50.30, 8.40);                         // between the relay and Xaver
                Pump(() => plan.IsCompleted);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Geplanter Node", texts);
                Assert.Contains(texts, t => t.StartsWith("Antennenhöhe über Grund: 10 m"));
                Assert.Contains(texts, t => t.StartsWith("Berechnete Strecken:"));
                Assert.Contains(texts, t => t.StartsWith("Relais Feldberg ·") && t.Contains("plausibel"));
                // The planned node only reaches us through the relay, so the relay stays critical: nothing is
                // claimed as resolved, and everything it reaches was reachable before.
                Assert.DoesNotContain(texts, t => t.StartsWith("Nicht mehr kritisch"));
                Assert.Contains("Kein Node wird neu erreichbar.", texts);
                Assert.Contains("Planung entfernen", texts);

                // a second click on the map moves the planned node; a node clicked in between shows its details,
                // and the next click on the bare map brings the planning panel back
                var again = win.PlaceNodeAsync(50.12, 8.62);
                Pump(() => again.IsCompleted);
                win.ShowNode(R1);
                var third = win.PlaceNodeAsync(50.11, 8.61);                        // next to our own node
                Pump(() => third.IsCompleted);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Geplanter Node", texts);
                Assert.Contains(texts, t => t.StartsWith("Mein Node ·") && t.Contains("plausibel"));

                win.SetLayer(ObservatoryLayer.Critical);
                win.UpdateLayout();
                Assert.Contains("Kritische Nodes: 1", Texts(win));

                // several nodes at once (Ctrl+click): their joint failure
                win.SetLayer(ObservatoryLayer.Topology);
                win.ShowFailureOf(new[] { R1, R2 });
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("2 Nodes ausgewählt", texts);
                Assert.Contains(texts, t => t.StartsWith("Fallen diese 2 Nodes aus, verlieren 2 weitere"));
                Assert.Contains("Auswahl aufheben", texts);

                // a site set by hand for the node that sends no position
                _db.SetSitePin(Y, 50.26, 8.52);
                var pinned = win.RefreshAsync();
                Pump(() => pinned.IsCompleted);
                win.ShowNode(Y);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Standort von dir gesetzt"));
                Assert.Contains("Gesetzten Standort entfernen", texts);
                win.SetLayer(ObservatoryLayer.Topology);
                win.UpdateLayout();
                Assert.DoesNotContain("Geplanter Node", Texts(win));

                var png = Environment.GetEnvironmentVariable("MH_OBS_WINDOW_PNG");
                if (!string.IsNullOrEmpty(png))
                {
                    win.ShowFailureOf(R1);
                    win.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    var rtb = new RenderTargetBitmap((int)Math.Ceiling(win.ActualWidth), (int)Math.Ceiling(win.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(win);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    using var fs = File.Create(png);
                    enc.Save(fs);
                }
            }
            finally { win.Close(); }
        });
    }
}
