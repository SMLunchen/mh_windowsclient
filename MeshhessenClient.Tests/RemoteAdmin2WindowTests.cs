using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
// The main project maps these via global usings; the test project must name them explicitly.
using DisplayConfig = Meshtastic.Protobufs.Config.Types.DisplayConfig;
using Role = Meshtastic.Protobufs.Config.Types.DeviceConfig.Types.Role;
using Kind = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;

namespace MeshhessenClient.Tests;

/// <summary>
/// The remote administration window against a scripted target node: a section that was not read is not
/// editable and not saved, a save writes the sections that changed, and a reconnect of the client leaves a
/// window that says what to do instead of one that throws.
/// </summary>
public class RemoteAdmin2WindowTests
{
    /// <summary>Runs the dispatcher until <paramref name="done"/> holds (the window's awaits continue on it).</summary>
    private static void Pump(Func<bool> done, int timeoutMs = 20000)
    {
        var watch = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Background,
            (_, _) => { if (done() || watch.ElapsedMilliseconds > timeoutMs) frame.Continue = false; },
            Dispatcher.CurrentDispatcher);
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.True(done(), "the window did not get there in time");
    }

    private static void Wait(Task task) => Pump(() => task.IsCompleted);

    /// <summary>Lets the dispatcher run for a while.</summary>
    private static void Idle(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        Pump(() => watch.ElapsedMilliseconds >= milliseconds);
    }

    private sealed class Rig
    {
        public required RemoteAdminWindow Window;
        public required RemoteAdmin2Target Target;
        public required MeshtasticProtocolService Service;
        /// <summary>Every question and message the window showed.</summary>
        public readonly List<string> Dialogs = new();
        /// <summary>What a Yes/No question is answered with (default: the first is "load all": No).</summary>
        public Func<string, MessageBoxResult> Answer = _ => MessageBoxResult.No;

        public T Get<T>(string name) where T : class => (T)Window.FindName(name);
        public string State(string section) => Window.SectionStateName(section);
        public void SelectTab(string section) => Get<TabControl>("MainTabs").SelectedIndex = Array.IndexOf(RemoteSection.All, section);
    }

    /// <param name="timeoutMs">Generous: an answer is always meant to arrive. A test that wants silence
    /// makes the window impatient first (<see cref="Impatient"/>).</param>
    private static Rig Build(Action<RemoteAdmin2Target>? prepare = null, int timeoutMs = 8000)
    {
        var (svc, target) = RemoteAdmin2Target.Create();
        prepare?.Invoke(target);
        var node = new MeshhessenClient.Models.NodeInfo { NodeId = RemoteAdmin2Target.Node, Id = "!00000042", Name = "Berg Nord" };
        var window = new RemoteAdminWindow(svc, node, timeoutMs);
        var rig = new Rig { Window = window, Target = target, Service = svc };
        window.Dialog = (text, buttons, _) =>
        {
            rig.Dialogs.Add(text);
            return buttons == MessageBoxButton.OK ? MessageBoxResult.OK : rig.Answer(text);
        };
        return rig;
    }

    /// <summary>The next thing the target does not answer should not hold the test up.</summary>
    private static void Impatient(Rig rig, int milliseconds = 300) => rig.Window.Session.RequestTimeoutMs = milliseconds;

    /// <summary>Connects (metadata), declines "load all", and reads the named sections one by one.</summary>
    private static void Connect(Rig rig, params string[] sections)
    {
        Wait(rig.Window.ConnectAndLoadAsync());
        foreach (var section in sections)
            if (rig.State(section) != "Read") Wait(rig.Window.ReloadSectionAsync(section));
    }

    [Fact]
    public void Lists_hold_every_value_and_the_dead_check_boxes_are_gone()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build();
            var roles = rig.Get<ComboBox>("DeviceRoleCombo").Items.OfType<ComboBoxItem>().ToList();
            Assert.Equal(Enum.GetValues<Role>().Length, roles.Count);
            Assert.Contains(roles, i => (string)i.Content == "CLIENT_BASE");
            Assert.Contains(roles, i => (string)i.Content == "REPEATER (veraltet)");
            Assert.Contains(roles, i => (string)i.Content == "ROUTER_CLIENT (veraltet)");

            var oled = rig.Get<ComboBox>("OledTypeCombo").Items.OfType<ComboBoxItem>().ToList();
            Assert.Equal(Enum.GetValues<DisplayConfig.Types.OledType>().Length, oled.Count);
            Assert.Contains(oled, i => (string)i.Content == "SH1107_128_128");

            Assert.Contains(rig.Get<ComboBox>("LoraRegionCombo").Items.OfType<ComboBoxItem>(), i => (string)i.Content == "UA_868 (veraltet)");

            Assert.Null(rig.Window.FindName("DeviceSerialEnabled"));
            Assert.Null(rig.Window.FindName("DeviceDebugLog"));
            Assert.Null(rig.Window.FindName("WifiApMode"));
            // before the target answered nothing can be edited or saved
            Assert.False(rig.Get<Button>("SaveButton").IsEnabled);
            Assert.False(rig.Get<Panel>("OwnerPanel").IsEnabled);
        });
    }

    [Fact]
    public void Reading_everything_and_saving_without_a_change_sends_nothing()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build();
            rig.Answer = _ => MessageBoxResult.Yes;   // "load all"
            Wait(rig.Window.ConnectAndLoadAsync());
            Assert.All(RemoteSection.All, s => Assert.Equal("Read", rig.State(s)));
            Assert.Equal("Berg Nord", rig.Get<TextBox>("OwnerLongName").Text);
            Assert.Equal("0", rig.Get<TextBox>("RaMbInterval").Text);
            Assert.True(rig.Get<Panel>("NetworkPanel").IsEnabled);
            Assert.True(rig.Get<Button>("ShutdownButton").IsEnabled);

            int before = rig.Target.Received.Count;
            rig.Dialogs.Clear();
            Wait(rig.Window.SaveNowAsync());
            Assert.Equal(before, rig.Target.Received.Count);   // no begin, no commit, no restart of the target
            Assert.StartsWith("Nichts geändert", Assert.Single(rig.Dialogs));
        });
    }

    [Fact]
    public void One_changed_field_writes_its_section_whole_and_alone()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build();
            Connect(rig, RemoteSection.Owner, RemoteSection.Lora, RemoteSection.Network);
            rig.Get<TextBox>("OwnerLongName").Text = "Berg Süd";

            rig.Dialogs.Clear();
            Wait(rig.Window.SaveNowAsync());
            var write = Assert.Single(rig.Target.Writes);       // LoRa and network are not rewritten
            Assert.Equal(Kind.SetOwner, write.PayloadVariantCase);
            var expected = rig.Target.Owner.Clone();
            expected.LongName = "Berg Süd";
            Assert.Equal(expected, write.SetOwner);

            string report = Assert.Single(rig.Dialogs);
            Assert.Contains("Geschrieben: Besitzer", report);
            Assert.Contains("Unverändert, nicht geschrieben: LoRa, Netzwerk", report);
            Assert.Contains("Nicht gelesen, nicht geschrieben: Gerät, Position, Bluetooth, Anzeige, Sicherheit, Mesh Beacon", report);
            // what was written has to be read again before it is edited further
            Assert.Equal("Stale", rig.State(RemoteSection.Owner));
            Assert.False(rig.Get<Panel>("OwnerPanel").IsEnabled);
            Assert.Equal("Read", rig.State(RemoteSection.Lora));
        });
    }

    [Fact]
    public void Two_changed_sections_go_inside_begin_and_commit()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build();
            Connect(rig, RemoteSection.Owner, RemoteSection.Lora, RemoteSection.Display);
            rig.Get<TextBox>("OwnerShortName").Text = "BS";
            rig.Get<TextBox>("LoraHopLimit").Text = "4";

            Wait(rig.Window.SaveNowAsync());
            var writes = rig.Target.Writes;
            Assert.Equal(new[] { Kind.BeginEditSettings, Kind.SetOwner, Kind.SetConfig, Kind.CommitEditSettings },
                writes.Select(w => w.PayloadVariantCase));
            Assert.Equal(4u, writes[2].SetConfig.Lora.HopLimit);
            Assert.Equal(rig.Target.Lora.ChannelNum, writes[2].SetConfig.Lora.ChannelNum);
            Assert.Equal("Read", rig.State(RemoteSection.Display));
        });
    }

    [Fact]
    public void An_input_that_cannot_be_written_stops_the_save()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build();
            Connect(rig, RemoteSection.Owner, RemoteSection.Position);
            rig.Get<TextBox>("OwnerLongName").Text = "Berg Süd";
            rig.Get<TextBox>("PosGpsUpdateInterval").Text = "zwei Minuten";

            rig.Dialogs.Clear();
            Wait(rig.Window.SaveNowAsync());
            Assert.Empty(rig.Target.Writes);
            string message = Assert.Single(rig.Dialogs);
            Assert.Contains("GPS-Update-Intervall", message);
            Assert.Contains("zwei Minuten", message);
            Assert.Contains("Es wurde nichts gesendet.", message);
            Assert.Equal(Array.IndexOf(RemoteSection.All, RemoteSection.Position), rig.Get<TabControl>("MainTabs").SelectedIndex);
        });
    }

    [Fact]
    public void A_section_that_does_not_answer_is_shown_as_not_read_and_is_not_saved()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build(t => t.Drop = m => m.PayloadVariantCase == Kind.GetConfigRequest && (int)m.GetConfigRequest == 3);
            Connect(rig, RemoteSection.Owner);
            Impatient(rig);
            rig.SelectTab(RemoteSection.Network);
            Pump(() => rig.State(RemoteSection.Network) == "Failed");
            rig.Window.Session.RequestTimeoutMs = 8000;

            Assert.False(rig.Get<Panel>("NetworkPanel").IsEnabled);                  // nobody edits the XAML defaults
            Assert.Equal(Visibility.Visible, rig.Get<Border>("SectionBanner").Visibility);
            string banner = rig.Get<TextBlock>("SectionBannerText").Text;
            Assert.Contains("konnte nicht gelesen werden", banner);
            Assert.Contains("keine Antwort", banner);
            Assert.Equal("Erneut versuchen", rig.Get<Button>("SectionBannerButton").Content);
            Assert.NotEqual("Verbunden", rig.Get<TextBlock>("StatusLabel").Text);

            // a save leaves it alone and says so
            rig.Get<TextBox>("OwnerLongName").Text = "Berg Süd";
            rig.Dialogs.Clear();
            Wait(rig.Window.SaveNowAsync());
            Assert.Equal(Kind.SetOwner, Assert.Single(rig.Target.Writes).PayloadVariantCase);
            Assert.Contains("Netzwerk", rig.Dialogs.Single().Split('\n').Single(l => l.StartsWith("Nicht gelesen")));

            // "try again" reads it once the target answers
            rig.Target.Drop = null;
            Wait(rig.Window.ReloadSectionAsync(RemoteSection.Network));
            Assert.Equal("Read", rig.State(RemoteSection.Network));
            Assert.True(rig.Get<Panel>("NetworkPanel").IsEnabled);
            Assert.Equal("Huette", rig.Get<TextBox>("WifiSsid").Text);
        });
    }

    [Fact]
    public void Reading_everything_stops_at_the_first_section_that_does_not_answer()
    {
        WpfTestApp.Run(() =>
        {
            // LoRa (the fourth section) is refused
            var rig = Build(t => t.Refuse = m => m.PayloadVariantCase == Kind.GetConfigRequest && (int)m.GetConfigRequest == 5
                ? Routing.Types.Error.NoResponse : null);
            rig.Answer = text => text.StartsWith("Alle Einstellungen") ? MessageBoxResult.Yes : MessageBoxResult.No;
            Wait(rig.Window.ConnectAndLoadAsync());

            Assert.Equal("Read", rig.State(RemoteSection.Position));
            Assert.Equal("Failed", rig.State(RemoteSection.Lora));
            Assert.Equal("NotRead", rig.State(RemoteSection.Bluetooth));             // not walked through with a timeout each
            Assert.Equal("NotRead", rig.State(RemoteSection.Channels));
            Assert.Contains(rig.Dialogs, d => d.Contains("„LoRa“ konnte nicht gelesen werden") && d.Contains("weitermachen"));
            Assert.DoesNotContain(rig.Target.Kinds, k => k == Kind.GetChannelRequest);
        });
    }

    [Fact]
    public void While_one_read_runs_no_second_one_starts()
    {
        WpfTestApp.Run(() =>
        {
            // the device section takes its full timeout
            var rig = Build(t => t.Drop = m => m.PayloadVariantCase == Kind.GetConfigRequest && (int)m.GetConfigRequest == 0);
            Connect(rig, RemoteSection.Owner);
            Impatient(rig, 1500);
            int Gets() => rig.Target.Kinds.Count(k => k == Kind.GetConfigRequest);

            rig.SelectTab(RemoteSection.Device);
            Pump(() => Gets() == 1);
            // tabs are clicked through while it waits, and a list inside a tab changes its selection
            rig.SelectTab(RemoteSection.Position);
            rig.SelectTab(RemoteSection.Bluetooth);
            rig.Get<ComboBox>("PosGpsMode").SelectedIndex = 1;
            Idle(200);
            // All window tests share one UI thread, and another test's body can run inside this one's wait:
            // when that took longer than the device read's time limit, the next read has started rightly.
            if (rig.State(RemoteSection.Device) == "Reading") Assert.Equal(1, Gets());

            // when it is over, the tab that is open now is read; the one passed through is not
            Pump(() => rig.State(RemoteSection.Bluetooth) == "Read");
            Assert.Equal("Failed", rig.State(RemoteSection.Device));
            Assert.Equal("NotRead", rig.State(RemoteSection.Position));
            Assert.Equal(2, Gets());
        });
    }

    [Fact]
    public void Shutdown_is_offered_only_to_a_device_that_can_shut_down()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build(t => t.CanShutdown = false);
            Connect(rig);
            var shutdown = rig.Get<Button>("ShutdownButton");
            Assert.False(shutdown.IsEnabled);
            Assert.Contains("nicht herunterfahren", (string)shutdown.ToolTip);
            Assert.True(rig.Get<Button>("RebootButton").IsEnabled);
            Assert.True(rig.Get<Button>("FactoryResetDeviceButton").IsEnabled);
        });
    }

    [Fact]
    public void A_reconnect_of_the_client_leaves_a_window_that_can_go_on()
    {
        WpfTestApp.Run(() =>
        {
            var rig = Build();
            Connect(rig, RemoteSection.Owner, RemoteSection.Lora);
            rig.SelectTab(RemoteSection.Owner);   // a window that was never shown has no tab selected yet

            rig.Window.NotifyDisconnected();
            Assert.False(rig.Get<Button>("SaveButton").IsEnabled);
            Assert.False(rig.Get<Button>("RefreshButton").IsEnabled);
            Assert.False(rig.Get<Panel>("OwnerPanel").IsEnabled);
            Assert.False(rig.Get<Panel>("ControlPanel").IsEnabled);
            Assert.Contains("Keine Verbindung", rig.Get<TextBlock>("SectionBannerText").Text);
            // a save that is still asked for sends nothing and does not throw
            int before = rig.Target.Received.Count;
            Wait(rig.Window.SaveNowAsync());
            Wait(rig.Window.ReloadSectionAsync(RemoteSection.Owner));
            Assert.Equal(before, rig.Target.Received.Count);

            rig.Window.RebindProtocolService(rig.Target.NewService());
            Assert.Equal("Stale", rig.State(RemoteSection.Owner));
            Assert.Equal("Stale", rig.State(RemoteSection.Lora));
            Assert.Equal("NotRead", rig.State(RemoteSection.Device));
            Assert.False(rig.Get<Panel>("OwnerPanel").IsEnabled);                     // read again first
            Assert.True(rig.Get<Button>("RefreshButton").IsEnabled);
            Assert.Contains("neu verbunden", rig.Get<TextBlock>("SectionBannerText").Text);
            Assert.Equal(before, rig.Target.Received.Count);                          // nothing is sent on its own

            // the stale section is not written, and reading it again works on the new service
            rig.Dialogs.Clear();
            Wait(rig.Window.SaveNowAsync());
            Assert.Equal(before, rig.Target.Received.Count);
            Wait(rig.Window.ReloadSectionAsync(RemoteSection.Owner));
            Assert.Equal("Read", rig.State(RemoteSection.Owner));
            Assert.True(rig.Get<Panel>("OwnerPanel").IsEnabled);
        });
    }
}
