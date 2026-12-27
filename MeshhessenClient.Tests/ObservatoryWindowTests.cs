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

    internal static void Pump(Func<bool> until, int timeoutMs = 15000)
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

    internal static List<string> Texts(DependencyObject root)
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

    private MeshObservatoryWindow Window(Func<ObservatoryContext> context, Func<uint, bool>? requestPosition = null,
        Func<double, double, bool?>? forest = null, PlanTerrain? fineTerrain = null, BuildingMap? buildings = null)
    {
        // level ground at 200 m instead of the terrain tiles of the map server
        var win = new MeshObservatoryWindow(_db, context, () => null, windowDays: 7, onlineOn: false,
            terrainLoader: (_, _, _, _) => Task.FromResult<Func<double, double, double?>?>((_, _) => 200.0),
            requestPosition: requestPosition,
            forestLoader: forest == null ? null : (_, _, _, _) => Task.FromResult<Func<double, double, bool?>?>(forest),
            planTerrainLoader: fineTerrain == null ? null : (_, _, _, _) => Task.FromResult<PlanTerrain?>(fineTerrain),
            buildingLoader: buildings == null ? null : (_, _) => Task.FromResult<BuildingMap?>(buildings)) { Width = 1240, Height = 800 };
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(win, false);   // the test application has no theme
        return win;
    }

    internal static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        if (root is T hit && match(hit)) return hit;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
            if (Find(VisualTreeHelper.GetChild(root, i), match) is T found) return found;
        return null;
    }

    [Fact]
    public void NodesWithoutAPositionAreListedInsteadOfDrawn_AndTheirPositionCanBeAskedFor()
    {
        WpfTestApp.Run(() =>
        {
            var asked = new List<uint>();
            bool connected = false;
            var nodes = Context().LiveNodes.ToList();
            var win = Window(() => Context() with { LiveNodes = nodes }, id => { if (!connected) return false; asked.Add(id); return true; });
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.UpdateLayout();
                // Yvonne sends no position: a note on the map instead of a dot next to the relay
                Assert.Contains("1 Node ohne Position · anzeigen", Texts(win));

                win.ShowUnlocated();
                win.UpdateLayout();
                var texts = Texts(win);
                Assert.Contains("Ohne Position: 1", texts);
                Assert.Contains("Yvonne", texts);
                Assert.Contains("über Funk gehört · Strecken: 1", texts);
                Assert.Contains("Online-Quelle einschalten …", texts);

                var again = win.RefreshAsync();                                     // the list is still there after a refresh
                Pump(() => again.IsCompleted);
                win.UpdateLayout();
                Assert.Contains("Ohne Position: 1", Texts(win));

                win.ShowNode(Y);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Position unbekannt"));
                Assert.Contains(texts, t => t.StartsWith("Kennt die Hessen-Karte den Node"));
                Assert.Contains("Position anfragen", texts);
                Assert.Contains("Standort setzen", texts);

                win.AskPosition(Y);                                                 // no connection: nothing goes out, and the window says so
                win.UpdateLayout();
                Assert.Empty(asked);
                Assert.Contains(Texts(win), t => t.StartsWith("Nicht gesendet"));

                connected = true;
                win.AskPosition(Y);
                win.UpdateLayout();
                Assert.Equal(new[] { Y }, asked);                                   // one request, on the click
                texts = Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Position angefragt um"));
                Assert.DoesNotContain("Position anfragen", texts);                  // not a second one while the first is under way
                Assert.DoesNotContain(texts, t => t.StartsWith("Nicht gesendet"));

                // the answer arrives: the node list of the main window carries the position now
                int i = nodes.FindIndex(n => n.Id == Y);
                nodes[i] = nodes[i] with { Lat = 50.26, Lon = 8.52, PrecisionBits = 16 };
                var answered = win.RefreshAsync();
                Pump(() => answered.IsCompleted);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.DoesNotContain(texts, t => t.Contains("ohne Position"));
                Assert.Contains(texts, t => t.StartsWith("Position auf etwa"));
                Assert.DoesNotContain(texts, t => t.StartsWith("Position angefragt"));
                Assert.DoesNotContain("Position anfragen", texts);
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void SwitchingTheOnlineSourceOffKeepsItsData_DeletingIsAButtonOfItsOwn()
    {
        // one download of the map in the store: a gateway that heard a node this client never heard
        long t = (long)(DateTime.UtcNow.AddHours(-1) - DateTime.UnixEpoch).TotalSeconds;
        string file = "{\"2748\":{\"longName\":\"Karten-Gateway\",\"shortName\":\"KGW\",\"latitude\":502000000,\"longitude\":86000000,\"lastMapReport\":" + t + "," +
            "\"neighbors\":{\"2749\":{\"snr\":-4,\"src\":\"gw\",\"updated\":" + t + "}}},\"2749\":{\"longName\":\"Nur auf der Karte\",\"latitude\":503000000,\"longitude\":87000000}}";
        _db.StoreMapSnapshot(MeshMapImportService.SourceId, MeshMapSnapshot.Parse(System.Text.Encoding.UTF8.GetBytes(file), DateTime.UtcNow), DateTime.UtcNow);
        WpfTestApp.Run(() =>
        {
            var win = Window(Context);                                              // the source is off
            int asked = 0;
            win.ClearStoredRequested += () => asked++;
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.UpdateLayout();
                Button Clear() => Find<Button>(win, b => b.Content as string == "Gespeicherte Kartendaten löschen …")!;
                Assert.Contains("Aus. Die geladenen Kartendaten bleiben gespeichert und sind ausgeblendet.", Texts(win));
                Assert.Equal(Visibility.Visible, Clear().Visibility);
                Assert.DoesNotContain(Texts(win), x => x.Contains("weitere nur aus der Karte"));   // the map's two nodes are hidden

                win.SetOnlineState(true, null);                                     // on: the stored data is back at once, no download needed
                Pump(() => Texts(win).Any(x => x.Contains("2 weitere nur aus der Karte")));
                win.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, Clear().Visibility);

                win.SetOnlineState(false, null);                                    // off again: hidden, not deleted
                Pump(() => Clear().Visibility == Visibility.Visible);
                Assert.True(_db.HasExternalData(MeshMapImportService.SourceId));
                Clear().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Equal(1, asked);                                             // the window only asks its owner, who confirms and deletes

                _db.ClearExternalData(MeshMapImportService.SourceId);
                win.MapDataCleared();
                Pump(() => Clear().Visibility == Visibility.Collapsed);
                Assert.Contains(Texts(win), x => x.StartsWith("Aus. Das Observatory zeigt nur"));
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void APlannedNodeAmongBuildingsLosesItsLinks_TheResultSaysWhatItRestsOn_AndTheSwitchTakesItOut()
    {
        WpfTestApp.Run(() =>
        {
            // a town around the site, most of it without heights, 14 m on record in its north; the node on an open square of 40 m
            var (lat, lon) = ObservatoryBuiltTests.TileCentre(50.30, 8.60);
            var town = ObservatoryBuiltTests.Town(lat, lon, (east, north) => Math.Sqrt(east * east + north * north) < 40 ? (byte)0
                : north > 300 ? (byte)14 : VectorTileBuilt.UnknownHeight);
            var win = Window(Context, buildings: town);
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.SetLayer(ObservatoryLayer.Planning);
                var plan = win.PlaceNodeAsync(lat, lon);
                Pump(() => plan.IsCompleted);
                win.UpdateLayout();
                var texts = Texts(win);
                Assert.Contains("Bebauung aus der Karte einrechnen", texts);
                Assert.Contains("Bebauung um den Standort: zu einer Gegenstelle auf gleicher Höhe je nach Richtung bis 20 dB Abzug, im Mittel 20 dB. In 0 von 72 Richtungen ist der Weg frei. Zu höher gelegenen Gegenstellen ist es weniger.", texts);
                Assert.Contains(texts, t => t.StartsWith("Gebäude aus der Karte im Umkreis von 1000 m.") && t.EndsWith("für sie gelten 14 m, die übliche Höhe der anderen."));
                Assert.DoesNotContain(texts, t => t.StartsWith("Relais Feldberg ·") && t.Contains("plausibel"));   // 13 km from under the roofs
                Assert.Contains(texts, t => t.Contains("Bebauung und Wald zählen nur an geplanten Standorten."));

                // without the buildings the same site reaches the relay
                var roofs = Find<CheckBox>(win, c => c.Content as string == "Bebauung aus der Karte einrechnen")!;
                roofs.IsChecked = false;
                Pump(() => Texts(win).Any(t => t.StartsWith("Relais Feldberg ·") && t.Contains("plausibel · Marge +")));
                Assert.DoesNotContain(Texts(win), t => t.StartsWith("Bebauung um den Standort") || t.StartsWith("Keine Gebäudedaten"));
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void APlannedNodeInAForestIsRecognisedFromTheMap_AndAConnectionBetweenTwoNodesIsProposed()
    {
        WpfTestApp.Run(() =>
        {
            // forest west of 8.50° E by the map; Xaver's antenna is on record at the map, ours is not
            var nodes = Context().LiveNodes.Select(n => n.Id == X ? n with { Antenna = new NodeAntenna("rundstrahler", 6, 14, "outdoor", null, null) } : n).ToList();
            var win = Window(() => Context() with { LiveNodes = nodes }, forest: (_, lon) => lon < 8.50);
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.SetLayer(ObservatoryLayer.Planning);
                var plan = win.PlaceNodeAsync(50.30, 8.40);                         // in the forest, antenna at 10 m
                Pump(() => plan.IsCompleted);
                win.UpdateLayout();
                var texts = Texts(win);
                Assert.Contains("Wald aus der Karte einrechnen", texts);
                Assert.Contains("Sendeleistung", texts);
                Assert.Contains("Gelände: 90-m-Raster (SRTM). Das feine Gelände war nicht abrufbar.", texts);   // no fine terrain in this test
                Assert.Contains(texts, t => t.StartsWith("Leistungsbilanz: ShortSlow als Bezug, Empfindlichkeit -124 dBm, Sendeleistung 22 dBm, Kabel 0 dB."));
                Assert.Contains(texts, t => t.StartsWith("Laut Karte steht der Standort im Wald. Die Antenne liegt unter den Baumkronen"));
                Assert.DoesNotContain(texts, t => t.StartsWith("Relais Feldberg ·") && t.Contains("plausibel"));   // 11 km through the trees: no longer plausible

                var open = win.PlaceNodeAsync(50.30, 8.60);                         // east of the forest
                Pump(() => open.IsCompleted);
                win.UpdateLayout();
                Assert.Contains("Laut Karte kein Wald am Standort.", Texts(win));
                Assert.Contains(Texts(win), t => t.StartsWith("Relais Feldberg ·") && t.Contains("plausibel · Marge +"));   // every computed link with its margin

                // the two ends of a connection can be chosen by a button and two clicks; nothing else has to be known
                win.SetLayer(ObservatoryLayer.Topology);
                win.SetLayer(ObservatoryLayer.Planning);
                Assert.Contains("Zwei Nodes verbinden …", Texts(win));
                win.BeginRoutePick();
                Assert.Contains("Verbindung planen: Klicke den ersten Node an. Esc bricht ab.", Texts(win));
                win.PickNode(R2);
                Assert.Contains("Von Relais Süd aus: Klicke jetzt den zweiten Node an. Esc bricht ab.", Texts(win));
                win.PickNode(R2);                                                   // the same node again is no second end
                Assert.Contains("Von Relais Süd aus: Klicke jetzt den zweiten Node an. Esc bricht ab.", Texts(win));
                win.PickNode(R1);
                Pump(() => Texts(win).Contains("Verbindung Relais Süd ↔ Relais Feldberg"));

                // a connection between our node and Xaver, 34 km apart: proposals to choose from
                var route = win.PlanRouteAsync(Me, X);
                Pump(() => route.IsCompleted);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Verbindung Mein Node ↔ Xaver", texts);
                Assert.Contains(texts, t => t.StartsWith("Luftlinie 3"));
                Assert.Contains("Neue Nodes: 2 m Antennenhöhe, 2 dBi rundum. Die Werte stellst du darunter ein.", texts);
                Assert.Contains("Neue Nodes", texts);                               // their settings, right in the panel
                Assert.Contains("Xaver: Antenne laut Karte 14 m über Grund, 6 dBi", texts);
                Assert.Contains("Mein Node: keine Antennenhöhe bekannt, gerechnet mit 2 m und 2 dBi. Ein Klick trägt sie ein.", texts);

                // "my new nodes hang at 12 m": set in the panel of the connection, which is then computed again
                var mast = Find<Slider>(win, s => s.Maximum == 40);
                Assert.NotNull(mast);
                mast!.Value = 12;
                Pump(() => Texts(win).Contains("Neue Nodes: 12 m Antennenhöhe, 2 dBi rundum. Die Werte stellst du darunter ein."));
                Assert.Contains(Texts(win), t => t.StartsWith("Antennenhöhe über Grund: 12 m"));
                mast = Find<Slider>(win, s => s.Maximum == 40);                     // the panel was built again
                mast!.Value = 2;
                Pump(() => Texts(win).Contains("Neue Nodes: 2 m Antennenhöhe, 2 dBi rundum. Die Werte stellst du darunter ein."));

                // the height and gain of an end can be entered by hand; the connection is computed again with them
                var entered = win.SetAntennaAsync(Me, 12, 5.5);
                Pump(() => entered.IsCompleted);
                win.UpdateLayout();
                // the gain is written the way Windows writes numbers: "5,5" at home, "5.5" on the en-US CI runner
                string gain = $"{5.5:0.#} dBi";
                Assert.Contains($"Mein Node: Antenne von dir eingetragen, 12 m über Grund, {gain}", Texts(win));
                win.ShowNode(Me);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains(texts, t => t.Contains(gain) && t.Contains("12 m") && t.EndsWith("von dir eingetragen"));
                Assert.Contains("Antenne eintragen …", texts);
                var removed = win.SetAntennaAsync(Me, null, null);                  // and taken back
                Pump(() => removed.IsCompleted);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Mein Node: keine Antennenhöhe bekannt, gerechnet mit 2 m und 2 dBi. Ein Klick trägt sie ein.", texts);
                Assert.Contains(texts, t => t.StartsWith("1 · Wenigste neue Nodes"));
                Assert.Contains(texts, t => t.StartsWith("Keine neuen Nodes · Weiterleitungen: 1"));        // the known way over the relay
                Assert.Contains(texts, t => t.StartsWith("Mein Node → Relais Feldberg ·") && t.Contains("beobachtet"));
                Assert.Contains(texts, t => t.StartsWith("Marge heißt"));
                Assert.Contains(texts, t => t.StartsWith("Leistungsbilanz:"));
                Assert.Contains("Verbindungsplanung entfernen", texts);
                Assert.DoesNotContain("Geplanter Node", texts);                     // the single planned node made way

                // the proposal without existing nodes: new sites with coordinates to take along
                int own = -1;
                for (int k = 1; k < 4 && own < 0; k++) { win.SelectRoute(k); win.UpdateLayout(); if (Texts(win).Any(t => t.StartsWith("Neu 1: 5"))) own = k; }
                Assert.True(own > 0, "a proposal with a new site");
                // the coverage of its new nodes comes by itself, as a surface on the map and a line in the proposal
                Pump(() => Texts(win).Any(t => t.StartsWith("Funkversorgung der Nodes zwischen den beiden Enden: plausibel")));
                Assert.Contains("Neu 1: 5", win.RouteCoordinates(own));
                Assert.StartsWith("Mein Node: 50.10000, 8.60000", win.RouteCoordinates(own));    // the whole chain, from end to end
                Assert.EndsWith("Xaver: 50.35000, 8.30000", win.RouteCoordinates(own));

                // the chain over the existing relay: that node is listed, copied and covered like a new one
                win.SelectRoute(0);
                Pump(() => Texts(win).Any(t => t.StartsWith("Funkversorgung der Nodes zwischen den beiden Enden: plausibel")));
                texts = Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Relais Feldberg: 50.23000, 8.46000") && t.EndsWith("besteht schon"));
                Assert.Equal(new[] { "Mein Node: 50.10000, 8.60000", "Relais Feldberg: 50.23000, 8.46000", "Xaver: 50.35000, 8.30000" },
                    win.RouteCoordinates(0).Split(Environment.NewLine));
                Assert.Contains("Koordinaten kopieren", texts);

                // a click beside the chain does not throw the planned connection away
                win.ClickMap(50.05, 8.90);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains("Verbindung Mein Node ↔ Xaver", texts);
                Assert.DoesNotContain("Geplanter Node", texts);
                win.ShowNode(R2);                                                   // looking at a node, then clicking beside it: back at the connection
                win.ClickMap(50.05, 8.90);
                win.UpdateLayout();
                Assert.Contains("Verbindung Mein Node ↔ Xaver", Texts(win));
                Assert.Contains("Koordinaten kopieren", Texts(win));
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void APlanNamesTheTerrainItWasComputedWith_AndCarriesTheAttributionOfCopernicus()
    {
        WpfTestApp.Run(() =>
        {
            // the tile server delivers the 30 m model: a plateau, 50 m higher than the coarse grid says
            var win = Window(Context, fineTerrain: new PlanTerrain((_, _) => 250.0, null, Copernicus: true, Ground: false));
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.SetLayer(ObservatoryLayer.Planning);
                var plan = win.PlaceNodeAsync(50.30, 8.40);
                Pump(() => plan.IsCompleted);
                win.UpdateLayout();
                Assert.Contains(Texts(win), t => t.StartsWith("Gelände: Copernicus 30 m, ein Oberflächenmodell. Produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014")
                    && t.EndsWith("provided under COPERNICUS by the European Union and ESA; all rights reserved."));
                var route = win.PlanRouteAsync(Me, X);
                Pump(() => route.IsCompleted);
                win.UpdateLayout();
                Assert.Contains(Texts(win), t => t.StartsWith("Gelände: Copernicus 30 m"));
            }
            finally { win.Close(); }
        });
        WpfTestApp.Run(() =>
        {
            // the ground model of Hesse with Copernicus around it
            var win = Window(Context, fineTerrain: new PlanTerrain((_, _) => 250.0, (_, _) => 0, Copernicus: true, Ground: true));
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.SetLayer(ObservatoryLayer.Planning);
                var plan = win.PlaceNodeAsync(50.30, 8.40);
                Pump(() => plan.IsCompleted);
                win.UpdateLayout();
                Assert.Contains(Texts(win), t => t.StartsWith("Gelände: Bodenmodell Hessen (ATKIS-DGM1, HVBG)") && t.Contains("Produced using Copernicus WorldDEM-30"));
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void ADirectionalAntennaThatPointsAtAHill_IsToldSo()
    {
        WpfTestApp.Run(() =>
        {
            // a ridge 200 m high, three kilometres east of the planned site
            var win = new MeshObservatoryWindow(_db, Context, () => null, windowDays: 7, onlineOn: false,
                terrainLoader: (_, _, _, _) => Task.FromResult<Func<double, double, double?>?>((_, lon) => lon is > 8.44 and < 8.46 ? 400.0 : 200.0)) { Width = 1240, Height = 800 };
            ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(win, false);
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.SetLayer(ObservatoryLayer.Planning);
                var plan = win.PlaceNodeAsync(50.30, 8.40);
                Pump(() => plan.IsCompleted);
                Find<CheckBox>(win, c => c.Content as string == "Richtantenne")!.IsChecked = true;
                Pump(() => Texts(win).Any(t => t.StartsWith("Richtantenne nach N,")));
                Assert.DoesNotContain(Texts(win), t => t.StartsWith("In Richtung der Antenne steht Gelände im Weg"));   // north is open
                Find<Slider>(win, s => s.Maximum == 355)!.Value = 90;                // now it points at the ridge
                Pump(() => Texts(win).Any(t => t.StartsWith("In Richtung der Antenne steht Gelände im Weg: nach 10 km kostet es etwa")));
                Assert.Contains(Texts(win), t => t.StartsWith("Richtantenne nach O, Öffnungswinkel 60°") && t.Contains("mit 20 dB weniger"));
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void APlannedNodeCanCarryADirectionalAntenna()
    {
        WpfTestApp.Run(() =>
        {
            var win = Window(Context);
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                Pump(() => done.IsCompleted && Texts(win).Contains("Funkstrecken"));
                win.SetLayer(ObservatoryLayer.Planning);
                var plan = win.PlaceNodeAsync(50.30, 8.40);
                Pump(() => plan.IsCompleted);
                win.UpdateLayout();
                Assert.DoesNotContain(Texts(win), t => t.StartsWith("Richtantenne nach"));

                var box = Find<CheckBox>(win, c => c.Content as string == "Richtantenne");
                Assert.NotNull(box);
                box!.IsChecked = true;
                Pump(() => Texts(win).Any(t => t.StartsWith("Richtantenne nach N, Öffnungswinkel 60°")));
                win.UpdateLayout();
                var texts = Texts(win);
                Assert.Contains("Öffnungswinkel", texts);
                Assert.Contains("Ausrichtung: 0° (N)", texts);
                Assert.Contains(texts, t => t.StartsWith("Berechnete Strecken:"));
            }
            finally { win.Close(); }
        });
    }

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

                // our own node can fail as well: the rest is then looked at from the best connected node that stays
                win.ShowNode(Me);
                win.UpdateLayout();
                Assert.Contains("Ausfall simulieren", Texts(win));
                win.ShowFailureOf(Me);
                win.UpdateLayout();
                texts = Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Fällt Mein Node aus"));
                Assert.Contains(texts, t => t.StartsWith("Dein eigener Node ist dabei ausgefallen. Gesehen wird deshalb von Relais Feldberg aus"));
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
                Assert.Contains(texts, t => t.StartsWith("Antennenhöhe über Grund: 2 m"));          // a node set out in the open
                Assert.Contains(texts, t => t.StartsWith("Berechnete Strecken:"));
                Assert.Contains(texts, t => t.StartsWith("Relais Feldberg ·") && t.Contains("plausibel"));
                // The planned node only reaches us through the relay, so the relay stays critical: nothing is
                // claimed as resolved, and everything it reaches was reachable before.
                Assert.DoesNotContain(texts, t => t.StartsWith("Nicht mehr kritisch"));
                Assert.Contains("Kein Node wird neu erreichbar.", texts);
                Assert.Contains("Planung entfernen", texts);
                // the site can be taken along: shown, and copied by a button, in the form maps take whatever the language
                Assert.Equal("50.30000, 8.40000", win.PlanCoordinates());
                Assert.Contains("Standort: 50.30000, 8.40000", texts);
                Assert.Contains("Koordinaten kopieren", texts);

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
