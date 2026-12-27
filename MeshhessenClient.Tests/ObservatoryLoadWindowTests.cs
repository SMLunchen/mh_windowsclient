using System.Windows;
using MeshhessenClient.Services;
using MeshhessenClient.Services.Observatory;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>
/// The observatory window on a mesh with a hub: two groups of five behind A and B, the short way between
/// them over a router (A–Hub–B), a long way round over four nodes. Nobody hangs on the hub alone, so it
/// is not "critical", and still it carries the mesh. The window has to say so: in the list of the layer,
/// in "needs attention", in the node's card and in the failure simulation.
/// </summary>
public class ObservatoryLoadWindowTests : IDisposable
{
    private const uint A = 0x100, B = 0x200, Hub = 0x300, Me = 0x111;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mh_obsload_{Guid.NewGuid():N}.db");
    private readonly TelemetryDatabaseService _db;
    private readonly List<GraphNodeInput> _nodes = new();

    public ObservatoryLoadWindowTests()
    {
        _db = new TelemetryDatabaseService(_dbPath) { OwnNodeId = Me };
        var now = DateTime.UtcNow;
        uint pid = 1;
        void Node(uint id, string name, string? role = null)
        {
            _nodes.Add(new GraphNodeInput(id, name, name, role));
            if (id != Me) _db.InsertPacketRx(id, pid++, now.AddHours(-2), 2f, -100, hopCount: 2, wantAck: false, viaMqtt: false, rxNode: Me);
        }
        void Link(uint observer, uint neighbor) => _db.UpsertRfLink(observer, neighbor, 1f, "traceroute", now.AddHours(-1));
        Node(A, "Alpha"); Node(B, "Bravo"); Node(Hub, "Hub", "ROUTER");
        Link(A, Hub); Link(Hub, B);
        for (uint i = 1; i <= 4; i++) Node(0x400 + i, $"Umweg {i}");
        Link(A, 0x401); Link(0x401, 0x402); Link(0x402, 0x403); Link(0x403, 0x404); Link(0x404, B);
        for (uint i = 1; i <= 5; i++)
        {
            Node(0x110 + i, i == 1 ? "Mein Node" : $"Links {i}"); Link(0x110 + i, A);
            Node(0x210 + i, $"Rechts {i}"); Link(0x210 + i, B);
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        TestDb.Release(_dbPath);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }

    [Fact]
    public void ANodeThatCarriesTheMeshIsNamedEverywhere_AndItsFailureShowsWhoFallsOutOfTheHopLimit()
    {
        WpfTestApp.Run(() =>
        {
            var win = new MeshObservatoryWindow(_db, () => new ObservatoryContext(Me, _nodes, HopLimit: 3, ShortHours: 6, LongDays: 7, new Dictionary<uint, string>()),
                () => null, windowDays: 7, onlineOn: false,
                terrainLoader: (_, _, _, _) => Task.FromResult<Func<double, double, double?>?>((_, _) => 200.0)) { Width = 1240, Height = 800 };
            ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(win, false);
            win.Show();
            try
            {
                var done = win.RefreshAsync();
                ObservatoryWindowTests.Pump(() => done.IsCompleted && ObservatoryWindowTests.Texts(win).Contains("Funkstrecken"));
                win.UpdateLayout();
                var texts = ObservatoryWindowTests.Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Hub trägt ") && t.EndsWith("% der Verbindungen im Mesh"));          // needs attention
                Assert.Contains(texts, t => t.StartsWith("Rolle Router. Fällt der Node aus"));
                Assert.Contains(texts, t => t.Contains("tragend"));                                                           // the tile

                win.ShowCriticalNodes();
                win.UpdateLayout();
                texts = ObservatoryWindowTests.Texts(win);
                Assert.Contains(texts, t => t.StartsWith("Kritische Nodes:"));                                                // Alpha and Bravo: five nodes hang on each
                Assert.Contains(texts, t => t.StartsWith("Tragende Nodes:"));
                Assert.Contains(texts, t => t.StartsWith("Router · trägt ") && t.EndsWith("% der Verbindungen"));             // the hub: a router, and not critical
                Assert.Contains(texts, t => t.StartsWith("trägt ") && t.Contains("5 Nodes hängen ganz an ihm"));              // Alpha: carries and is critical

                win.ShowFailureOf(Hub);
                win.UpdateLayout();
                texts = ObservatoryWindowTests.Texts(win);
                Assert.Contains("Fällt Hub aus, wird nach den bekannten Strecken niemand abgetrennt.", texts);
                Assert.Contains(texts, t => t.StartsWith("7 Nodes bleiben verbunden, aber nur noch über mehr Weiterleitungen, als das gewählte Hop-Limit (3) erlaubt."));
                Assert.Contains(texts, t => t.StartsWith("Im ganzen Mesh trägt der Node"));
                Assert.Contains(texts, t => t.StartsWith("Trägt ") && t.EndsWith("gerechnet mit Hop-Limit 3."));               // the node's card
                Assert.Contains(texts, t => t.Contains("!00000300") && t.Contains("Router"));

                // The hop limit of the computation can be chosen. With 7 the long way round over the four nodes is
                // allowed: the hub carries nothing any more, and its failure leaves everyone within reach.
                int chosen = 0;
                win.HopLimitChanged += h => chosen = h;
                var wide = win.SetHopLimitAsync(7);
                ObservatoryWindowTests.Pump(() => wide.IsCompleted && !ObservatoryWindowTests.Texts(win).Any(t => t.StartsWith("Hub trägt ")));
                win.UpdateLayout();
                Assert.Equal(7, chosen);
                texts = ObservatoryWindowTests.Texts(win);
                Assert.Contains("Fällt Hub aus, bleibt nach den bekannten Strecken alles erreichbar.", texts);                  // the simulation followed
                Assert.DoesNotContain(texts, t => t.Contains("bleiben verbunden, aber nur noch"));
                Assert.DoesNotContain(texts, t => t.StartsWith("Trägt "));
                Assert.Equal("7", (ObservatoryWindowTests.Find<System.Windows.Controls.ComboBox>(win, c => c.Items.Count == 5 && c.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: 7 })
                    ?.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content as string);

                // with 4 hops one more link is allowed: B is back within reach, the nodes behind it are not
                var four = win.SetHopLimitAsync(4);
                ObservatoryWindowTests.Pump(() => four.IsCompleted && ObservatoryWindowTests.Texts(win).Any(t => t.Contains("Hop-Limit (4)")));
                Assert.Contains(ObservatoryWindowTests.Texts(win), t => t.Contains("bleiben verbunden") && t.Contains("als das gewählte Hop-Limit (4) erlaubt"));
            }
            finally { win.Close(); }
        });
    }
}
