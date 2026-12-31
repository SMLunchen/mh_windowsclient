using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Google.Protobuf;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using Kind = Meshtastic.Protobufs.AdminMessage.PayloadVariantOneofCase;
using CfgType = Meshtastic.Protobufs.AdminMessage.Types.ConfigType;
using ModType = Meshtastic.Protobufs.AdminMessage.Types.ModuleConfigType;

namespace MeshhessenClient.Tests;

/// <summary>
/// The node settings window for a remote node, against the scripted node: opening it sends nothing, a page
/// is read when it is opened, a page that is not read is locked and never written, one changed section goes
/// out whole and alone, several inside begin and commit, a refusal and a silence are told apart, the private
/// key stays where it is, and after the client reconnected nothing is sent by itself. At the end: our own
/// node, whose window follows the protocol service of the client.
/// </summary>
public class RemoteNodeSettingsWindowTests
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

    private static void Idle(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        Pump(() => watch.ElapsedMilliseconds >= milliseconds);
    }

    private static string Text(string key) => (string)Application.Current.FindResource(key);

    private sealed class Rig
    {
        public required NodeConfigWindow Window;
        public required RemoteNodeSettingsLink Link;
        public required RemoteAdminSession Session;
        public required RemoteNodeConfigTarget Target;
        /// <summary>Every question and message the window showed.</summary>
        public readonly List<string> Dialogs = new();
        public Func<string, MessageBoxResult> Answer = _ => MessageBoxResult.Yes;

        public RemoteAdmin2Target Node => Link.Node;
        public T Get<T>(string name) where T : class => Window.FindName(name) as T ?? throw new InvalidOperationException(name);
        public string State(string page) => Window.PageStateName(page);
        public string Banner => Get<TextBlock>("PageBannerText").Text;

        /// <summary>Opens a page as a click in the navigation does and waits until it is read (or failed).</summary>
        public void Read(string page)
        {
            Window.OpenPage(page);
            if (State(page) is "NotRead" or "Stale" or "Failed") Wait(Window.ReadPageAsync(page));
            Pump(() => State(page) is "Read" or "Failed");
        }

        public void Toggle(string name)
        {
            var box = Get<CheckBox>(name);
            box.IsChecked = box.IsChecked != true;
        }

        public void Save() => Wait(Window.SaveNowAsync());

        /// <summary>Answers of the node are not meant to come: do not hold the test up.</summary>
        public void Impatient(int milliseconds = 300)
        {
            Session.RequestTimeoutMs = milliseconds;
            Session.MinAckTimeout = TimeSpan.FromMilliseconds(milliseconds);
        }
    }

    /// <summary>The settings window for the scripted remote node, shown, on a session that has the node's
    /// metadata (the remote administration window fetches it before it offers the settings window).</summary>
    private static void WithWindow(Action<Rig> body, Action<RemoteNodeSettingsLink>? prepare = null) => WpfTestApp.Run(() =>
    {
        var link = new RemoteNodeSettingsLink();
        prepare?.Invoke(link);
        var session = new RemoteAdminSession(link.NewService(), RemoteAdmin2Target.Node, 8000);
        Wait(session.GetMetadataAsync());
        var target = new RemoteNodeConfigTarget(session, "Berg Nord");
        var window = new NodeConfigWindow(target);
        var rig = new Rig { Window = window, Link = link, Session = session, Target = target };
        window.Dialog = (text, _, buttons, _) =>
        {
            rig.Dialogs.Add(text);
            return buttons == MessageBoxButton.OK ? MessageBoxResult.OK : rig.Answer(text);
        };
        window.Show();
        try
        {
            body(rig);
        }
        finally
        {
            window.Close();
            link.Dispose();
        }
    });

    // ── opening ─────────────────────────────────────────────────────────────

    [Fact]
    public void Opening_the_window_for_a_remote_node_sends_nothing_until_a_page_is_opened()
    {
        WithWindow(rig =>
        {
            int before = rig.Node.Received.Count;   // the metadata request of the session
            Idle(300);
            Assert.Equal(before, rig.Node.Received.Count);

            // it says whose settings these are, and that nothing of the node is on the page yet
            Assert.Contains("Berg Nord", rig.Window.Title);
            Assert.Contains("entfernter Node", rig.Window.Title);
            Assert.Equal(Visibility.Visible, rig.Get<Border>("RemoteTargetBar").Visibility);
            Assert.Contains("Berg Nord (!00000042)", rig.Get<TextBlock>("RemoteTargetTitle").Text);
            Assert.Contains("2.8.3", rig.Get<TextBlock>("RemoteTargetTitle").Text);
            Assert.Equal("NotRead", rig.State("User"));
            Assert.Equal(Text("StrRnPageNotRead"), rig.Banner);
            Assert.Equal(Text("StrRa2ReadNow"), rig.Get<Button>("PageBannerButton").Content);
            Assert.False(rig.Get<ScrollViewer>("PanelUser").IsEnabled);        // nobody edits the XAML defaults
            Assert.False(rig.Get<Button>("SaveButton").IsEnabled);
            // what only makes sense on our own node is gone; restart and resets are on the "Control" tab
            Assert.Equal(Visibility.Collapsed, rig.Get<Button>("MqttTestButton").Visibility);
            Assert.Equal(Visibility.Collapsed, rig.Get<Button>("UseCurrentPosButton").Visibility);
            Assert.Equal(Visibility.Collapsed, rig.Get<Button>("DeviceActionsButton").Visibility);
            Assert.Equal(Visibility.Collapsed, rig.Get<Button>("NodeDbResetButton").Visibility);
            Assert.Equal(Visibility.Collapsed, rig.Get<StackPanel>("SecPrivKeyPanel").Visibility);
            Assert.Equal(Visibility.Visible, rig.Get<TextBlock>("SecPrivKeyRemoteNote").Visibility);
            Assert.Equal(Visibility.Visible, rig.Get<Button>("LoadAllButton").Visibility);

            // opening a page reads that page, and only that one
            rig.Window.OpenPage("Device");
            Pump(() => rig.State("Device") == "Read");
            Assert.Equal(before + 1, rig.Node.Received.Count);
            Assert.Equal(1, rig.Link.ConfigGets(CfgType.DeviceConfig));
            Assert.True(rig.Get<ScrollViewer>("PanelDevice").IsEnabled);
            Assert.True(rig.Get<Button>("SaveButton").IsEnabled);
            Assert.Equal(Visibility.Collapsed, rig.Get<Border>("PageBanner").Visibility);
            Assert.Equal("NotRead", rig.State("Lora"));

            // coming back to a page that is read asks nothing again
            rig.Window.OpenPage("User");
            Pump(() => rig.State("User") == "Read");
            rig.Window.OpenPage("Device");
            Idle(200);
            Assert.Equal(1, rig.Link.ConfigGets(CfgType.DeviceConfig));
            Assert.Empty(rig.Node.Writes);
        });
    }

    [Fact]
    public void A_page_that_does_not_answer_says_so_and_can_be_tried_again()
    {
        WithWindow(rig =>
        {
            rig.Link.Silent = m => m.PayloadVariantCase == Kind.GetConfigRequest && m.GetConfigRequest == CfgType.PowerConfig;
            rig.Session.RequestTimeoutMs = 1000;     // the limit is the session's, not the 8 s of a cable
            var watch = Stopwatch.StartNew();
            rig.Window.OpenPage("Power");
            Pump(() => rig.State("Power") == "Failed");
            Assert.True(watch.ElapsedMilliseconds >= 900, "the page gave up before the session's time limit");

            Assert.False(rig.Get<ScrollViewer>("PanelPower").IsEnabled);
            Assert.Contains("konnte nicht gelesen werden", rig.Banner);
            Assert.Contains("keine Antwort innerhalb von 1 s", rig.Banner);
            Assert.Equal(Text("StrRa2TryAgain"), rig.Get<Button>("PageBannerButton").Content);
            rig.Session.RequestTimeoutMs = 8000;
            // a page that failed waits for its button: looking at it again sends nothing
            int gets = rig.Link.ConfigGets(CfgType.PowerConfig);
            rig.Window.OpenPage("User");
            Pump(() => rig.State("User") == "Read");
            rig.Window.OpenPage("Power");
            Idle(200);
            Assert.Equal(gets, rig.Link.ConfigGets(CfgType.PowerConfig));

            // a refusal is told apart from silence
            rig.Link.Silent = null;
            rig.Node.Refuse = m => m.PayloadVariantCase == Kind.GetConfigRequest && m.GetConfigRequest == CfgType.PowerConfig
                ? Routing.Types.Error.AdminPublicKeyUnauthorized : null;
            Wait(rig.Window.ReadPageAsync("Power"));
            Assert.Equal("Failed", rig.State("Power"));
            Assert.Contains("ADMIN_PUBLIC_KEY_UNAUTHORIZED", rig.Banner);
            Assert.DoesNotContain("keine Antwort", rig.Banner);

            rig.Node.Refuse = null;
            Wait(rig.Window.ReadPageAsync("Power"));
            Assert.Equal("Read", rig.State("Power"));
            Assert.True(rig.Get<ScrollViewer>("PanelPower").IsEnabled);
        });
    }

    // ── saving ──────────────────────────────────────────────────────────────

    [Fact]
    public void One_changed_module_section_goes_out_whole_and_alone()
    {
        WithWindow(rig =>
        {
            rig.Read("Mqtt");
            rig.Read("Device");
            rig.Read("Telemetry");
            var expected = rig.Link.Modules[ModType.MqttConfig].Clone();
            expected.Mqtt.TlsEnabled = false;
            rig.Toggle("MqttTlsCheckBox");

            rig.Save();
            // no begin, no commit, no other section: as the Android app writes a page
            var write = Assert.Single(rig.Node.Writes);
            Assert.Equal(Kind.SetModuleConfig, write.PayloadVariantCase);
            Assert.Equal(expected.ToByteArray(), write.SetModuleConfig.ToByteArray());   // every other field as the node had it

            string question = rig.Dialogs[0];
            Assert.Contains("Berg Nord (!00000042)", question);
            Assert.Contains(Text("StrNcNavMqtt"), question);
            Assert.Contains("startet danach neu", question);
            string report = rig.Dialogs[^1];
            Assert.Contains("Der Node hat alle Änderungen bestätigt.", report);
            Assert.Contains("Geschrieben: " + Text("StrNcNavMqtt"), report);
            Assert.Contains("Unverändert, nicht geschrieben: " + Text("StrNcNavDevice") + ", " + Text("StrNcNavTelemetry"), report);
            Assert.Contains("Nicht gelesen, nicht geschrieben: " + Text("StrNcNavUser"), report);

            // what was written has to be read again before it is edited further
            Assert.Equal("Stale", rig.State("Mqtt"));
            Assert.False(rig.Get<ScrollViewer>("PanelMqtt").IsEnabled);
            Assert.Equal("Read", rig.State("Device"));
            // and a second save has nothing to do
            rig.Save();
            Assert.Single(rig.Node.Writes);
        });
    }

    [Fact]
    public void A_page_that_was_not_read_is_never_written()
    {
        WithWindow(rig =>
        {
            rig.Link.Silent = m => m.PayloadVariantCase == Kind.GetConfigRequest && m.GetConfigRequest == CfgType.NetworkConfig;
            rig.Read("Telemetry");
            rig.Session.RequestTimeoutMs = 300;
            rig.Read("Network");
            Assert.Equal("Failed", rig.State("Network"));
            rig.Session.RequestTimeoutMs = 8000;

            // the controls of pages that were never read, or failed, hold whatever the XAML put there
            rig.Get<TextBox>("LongNameTextBox").Text = "Jemand anders";
            rig.Get<TextBox>("WifiSsidTextBox").Text = "Falsch";
            rig.Toggle("LedHeartbeatCheckBox");
            rig.Toggle("SecDebugLogCheckBox");
            rig.Toggle("Ch1Uplink");
            rig.Toggle("DeviceTelemetryEnabledCheckBox");

            rig.Save();
            var write = Assert.Single(rig.Node.Writes);
            Assert.Equal(ModuleConfig.PayloadVariantOneofCase.Telemetry, write.SetModuleConfig.PayloadVariantCase);
            Assert.Contains(Text("StrNcNavNetwork"), rig.Dialogs[^1].Split('\n').Single(l => l.StartsWith("Nicht gelesen")));
        });
    }

    [Fact]
    public void Saving_without_a_change_sends_nothing()
    {
        WithWindow(rig =>
        {
            foreach (var page in new[] { "User", "Device", "Lora", "Position", "Power", "Security", "Mqtt", "Serial", "ExtNotif", "CannedMsg", "MeshBeacon", "Channels" })
                rig.Read(page);
            Assert.All(new[] { "User", "Lora", "Power", "ExtNotif", "Channels" }, p => Assert.Equal("Read", rig.State(p)));
            Assert.Equal(8, rig.Link.Count(Kind.GetChannelRequest));
            Assert.Equal(1, rig.Link.Count(Kind.GetRingtoneRequest));               // read with its page, not before
            Assert.Equal(1, rig.Link.Count(Kind.GetCannedMessageModuleMessagesRequest));
            Assert.Equal(rig.Link.Ringtone, rig.Get<TextBox>("EnRingtoneTextBox").Text);

            rig.Save();
            Assert.Empty(rig.Node.Writes);   // no begin, no commit, no restart of the node
            Assert.StartsWith(Text("StrNcNothingChanged"), rig.Dialogs[^1]);
        });
    }

    [Fact]
    public void Several_changed_pages_go_inside_begin_and_commit_each_after_the_answer_to_the_one_before()
    {
        WithWindow(rig =>
        {
            rig.Read("Device");
            rig.Read("Mqtt");
            rig.Read("Lora");
            rig.Toggle("LedHeartbeatCheckBox");
            rig.Toggle("MqttTlsCheckBox");
            rig.Get<TextBox>("HopLimitTextBox").Text = "4";

            rig.Save();
            var writes = rig.Node.Writes;
            Assert.Equal(new[] { Kind.BeginEditSettings, Kind.SetConfig, Kind.SetModuleConfig, Kind.SetConfig, Kind.CommitEditSettings },
                writes.Select(w => w.PayloadVariantCase));
            Assert.Equal(Config.PayloadVariantOneofCase.Device, writes[1].SetConfig.PayloadVariantCase);
            Assert.Equal(Config.PayloadVariantOneofCase.Lora, writes[3].SetConfig.PayloadVariantCase);   // LoRa late, as on our own node
            Assert.Equal(4u, writes[3].SetConfig.Lora.HopLimit);
            Assert.Equal(rig.Node.Lora.ChannelNum, writes[3].SetConfig.Lora.ChannelNum);
            Assert.Contains("Mehrere Seiten gehen zusammen hinaus", rig.Dialogs[0]);
            Assert.Contains("Der Node hat alle Änderungen bestätigt.", rig.Dialogs[^1]);
            Assert.All(new[] { "Device", "Mqtt", "Lora" }, p => Assert.Equal("Stale", rig.State(p)));
        });
    }

    [Fact]
    public void A_refusal_and_a_silence_are_shown_as_what_they_are()
    {
        WithWindow(rig =>
        {
            rig.Read("Mqtt");
            rig.Read("Device");

            // refused: the node said no, nothing was written, the page stays as it was read
            rig.Node.Refuse = m => m.PayloadVariantCase == Kind.SetModuleConfig ? Routing.Types.Error.BadRequest : null;
            rig.Toggle("MqttTlsCheckBox");
            rig.Save();
            Assert.Equal(Kind.SetModuleConfig, Assert.Single(rig.Node.Writes).PayloadVariantCase);
            string refused = rig.Dialogs[^1];
            Assert.Contains("Der Node hat abgelehnt: " + Text("StrNcNavMqtt"), refused);
            Assert.Contains("BAD_REQUEST", refused);
            Assert.Contains("Es wurde nichts geschrieben.", refused);
            Assert.DoesNotContain("keine Bestätigung", refused);
            Assert.Equal("Read", rig.State("Mqtt"));

            // silence: it went out, whether it arrived is not known, and the page has to be read again
            rig.Node.Refuse = null;
            rig.Link.Silent = m => m.PayloadVariantCase == Kind.SetConfig;
            rig.Impatient();
            rig.Toggle("MqttTlsCheckBox");           // back to what the node holds
            rig.Toggle("LedHeartbeatCheckBox");
            rig.Save();
            string silent = rig.Dialogs[^1];
            Assert.Contains("kam keine Bestätigung vom Node: " + Text("StrNcNavDevice"), silent);
            Assert.DoesNotContain("abgelehnt", silent);
            Assert.DoesNotContain("alle Änderungen bestätigt", silent);
            Assert.Equal("Stale", rig.State("Device"));
            Assert.Equal("Read", rig.State("Mqtt"));
        });
    }

    [Fact]
    public void A_refusal_half_way_stops_the_rest_and_commits_what_the_node_acknowledged()
    {
        WithWindow(rig =>
        {
            rig.Read("Device");
            rig.Read("Mqtt");
            rig.Read("Lora");
            rig.Toggle("LedHeartbeatCheckBox");
            rig.Toggle("MqttTlsCheckBox");
            rig.Get<TextBox>("HopLimitTextBox").Text = "4";
            rig.Node.Refuse = m => m.PayloadVariantCase == Kind.SetModuleConfig ? Routing.Types.Error.BadRequest : null;

            rig.Save();
            // LoRa is not sent any more; the open edit is not left behind
            Assert.Equal(new[] { Kind.BeginEditSettings, Kind.SetConfig, Kind.SetModuleConfig, Kind.CommitEditSettings },
                rig.Node.Writes.Select(w => w.PayloadVariantCase));
            string report = rig.Dialogs[^1];
            Assert.Contains("Der Node hat „" + Text("StrNcNavMqtt") + "“ abgelehnt", report);
            Assert.Contains("Vom Node bestätigt: " + Text("StrNcNavDevice") + ".", report);
            Assert.Contains("Nicht mehr gesendet: " + Text("StrNcNavLora") + ".", report);
            Assert.Contains("Der Abschluss wurde bestätigt", report);
            Assert.Equal("Stale", rig.State("Device"));
            Assert.Equal("Read", rig.State("Mqtt"));     // refused: the node holds what was read
            Assert.Equal("Read", rig.State("Lora"));
        });
    }

    [Fact]
    public void A_begin_that_is_not_answered_sends_nothing_else()
    {
        WithWindow(rig =>
        {
            rig.Read("Device");
            rig.Read("Mqtt");
            rig.Toggle("LedHeartbeatCheckBox");
            rig.Toggle("MqttTlsCheckBox");
            rig.Link.Silent = m => m.PayloadVariantCase == Kind.BeginEditSettings;
            rig.Impatient();

            rig.Save();
            Assert.Equal(Kind.BeginEditSettings, Assert.Single(rig.Node.Writes).PayloadVariantCase);
            Assert.Contains(Text("StrRa2BeginUnanswered"), rig.Dialogs[^1]);
            Assert.Contains("Es wurde nichts geschrieben.", rig.Dialogs[^1]);
            Assert.Equal("Read", rig.State("Device"));
        });
    }

    [Fact]
    public void The_private_key_is_never_sent_for_a_remote_security_write()
    {
        WithWindow(rig =>
        {
            rig.Read("Security");
            // not shown, not kept in the box, even from a node that hands it out against the firmware's rule
            Assert.Equal("", rig.Get<TextBox>("SecPrivKeyBox").Text);
            Assert.Equal(Convert.ToBase64String(RemoteAdmin2Target.Key(0x50)), rig.Get<TextBox>("SecPublicKeyTextBox").Text);

            // a key typed into the hidden box changes nothing either
            rig.Get<TextBox>("SecPrivKeyBox").Text = Convert.ToBase64String(RemoteAdmin2Target.Key(0x20));
            rig.Toggle("SecDebugLogCheckBox");
            rig.Save();

            var written = Assert.Single(rig.Node.Writes).SetConfig.Security;
            Assert.True(written.PrivateKey.IsEmpty);
            Assert.True(written.DebugLogApiEnabled);
            Assert.Equal(rig.Node.Security.PublicKey, written.PublicKey);
            Assert.Equal(rig.Node.Security.SerialEnabled, written.SerialEnabled);
            Assert.DoesNotContain(rig.Dialogs, d => d.Contains("Identität") || d.Contains("privaten Schlüssel"));
        }, link => link.Node.Security.PrivateKey = ByteString.CopyFrom(RemoteAdmin2Target.Key(0x10)));
    }

    [Fact]
    public void Licensed_operation_on_a_remote_node_is_only_saved_alone()
    {
        WithWindow(rig =>
        {
            rig.Read("User");
            rig.Read("Device");
            rig.Toggle("IsLicensedCheckBox");
            rig.Toggle("LedHeartbeatCheckBox");

            rig.Save();
            Assert.Empty(rig.Node.Writes);
            Assert.Equal(Text("StrRa2AloneLicensed"), rig.Dialogs[^1]);

            // alone: asked with what it means for remote administration, then one set_owner, no begin, no commit
            rig.Toggle("LedHeartbeatCheckBox");
            rig.Dialogs.Clear();
            rig.Answer = text => text == Text("StrRa2AskLicensed") ? MessageBoxResult.No : MessageBoxResult.Yes;
            rig.Save();
            Assert.Empty(rig.Node.Writes);
            Assert.Equal(Text("StrRa2AskLicensed"), Assert.Single(rig.Dialogs));

            rig.Answer = _ => MessageBoxResult.Yes;
            rig.Save();
            var write = Assert.Single(rig.Node.Writes);
            Assert.Equal(Kind.SetOwner, write.PayloadVariantCase);
            Assert.True(write.SetOwner.IsLicensed);
            Assert.Equal("Berg Nord", write.SetOwner.LongName);
            // what the firmware changes with it has to be read again
            Assert.Equal("Stale", rig.State("User"));
        });
    }

    [Fact]
    public void A_preset_the_region_does_not_take_is_refused_before_anything_is_sent()
    {
        WithWindow(rig =>
        {
            rig.Read("Lora");
            var presets = rig.Get<ComboBox>("LoraPresetComboBox");
            var turbo = presets.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == "8");   // SHORT_TURBO, not in EU_868
            Assert.Contains(Text("StrNcPresetNotInRegion"), (string)turbo.Content);              // marked from the firmware's table
            presets.SelectedItem = turbo;

            rig.Save();
            Assert.Empty(rig.Node.Writes);
            Assert.Contains("EU_868", rig.Dialogs[^1]);
            Assert.Contains("nicht erlaubt", rig.Dialogs[^1]);
        });
    }

    [Fact]
    public void A_channel_row_of_a_remote_node_writes_that_nodes_own_channel()
    {
        WithWindow(rig =>
        {
            rig.Read("Channels");
            Assert.Equal(Visibility.Visible, rig.Get<TextBlock>("ChannelsRemoteNote").Visibility);
            Assert.Equal("Nord", rig.Get<TextBlock>("Ch1Name").Text);
            rig.Toggle("Ch1Uplink");

            rig.Save();
            var write = Assert.Single(rig.Node.Writes);
            Assert.Equal(Kind.SetChannel, write.PayloadVariantCase);
            Assert.Equal(1, write.SetChannel.Index);
            Assert.Equal("Nord", write.SetChannel.Settings.Name);                 // name, key and role untouched
            Assert.Equal(ByteString.CopyFrom(1), write.SetChannel.Settings.Psk);
            Assert.Equal(Channel.Types.Role.Secondary, write.SetChannel.Role);
            Assert.True(write.SetChannel.Settings.UplinkEnabled);
            Assert.Contains("ohne Neustart", rig.Dialogs[0]);
        });
    }

    [Fact]
    public void A_channel_list_that_was_not_read_completely_is_not_written_and_goes_on_where_it_stopped()
    {
        WithWindow(rig =>
        {
            rig.Link.Silent = m => m.PayloadVariantCase == Kind.GetChannelRequest && m.GetChannelRequest == 3;
            rig.Session.RequestTimeoutMs = 1500;
            rig.Read("Channels");
            Assert.Equal("Failed", rig.State("Channels"));
            Assert.Equal(3, rig.Link.Count(Kind.GetChannelRequest));     // stopped at the first that does not answer
            rig.Session.RequestTimeoutMs = 8000;
            rig.Toggle("Ch1Uplink");
            rig.Read("Telemetry");
            rig.Toggle("DeviceTelemetryEnabledCheckBox");
            rig.Save();
            Assert.Equal(Kind.SetModuleConfig, Assert.Single(rig.Node.Writes).PayloadVariantCase);

            rig.Link.Silent = null;
            Wait(rig.Window.ReadPageAsync("Channels"));
            Assert.Equal("Read", rig.State("Channels"));
            Assert.Equal(3 + 6, rig.Link.Count(Kind.GetChannelRequest)); // the two rows it had are not asked again
        });
    }

    [Fact]
    public void The_ringtone_goes_out_as_its_own_message()
    {
        WithWindow(rig =>
        {
            rig.Read("ExtNotif");
            rig.Get<TextBox>("EnRingtoneTextBox").Text = "a:d=4,o=5,b=100:c";
            rig.Save();
            var write = Assert.Single(rig.Node.Writes);
            Assert.Equal(Kind.SetRingtoneMessage, write.PayloadVariantCase);
            Assert.Equal("a:d=4,o=5,b=100:c", write.SetRingtoneMessage);
            Assert.Equal("Stale", rig.State("ExtNotif"));
        });
    }

    [Fact]
    public void Reading_all_pages_stops_at_the_first_that_does_not_answer()
    {
        WithWindow(rig =>
        {
            rig.Node.Refuse = m => m.PayloadVariantCase == Kind.GetConfigRequest && m.GetConfigRequest == CfgType.PositionConfig
                ? Routing.Types.Error.NoResponse : null;
            rig.Answer = text => text.Contains("weitermachen") ? MessageBoxResult.No : MessageBoxResult.Yes;
            Wait(rig.Window.LoadAllAsync());

            Assert.Equal("Read", rig.State("User"));
            Assert.Equal("Read", rig.State("Lora"));
            Assert.Equal("Failed", rig.State("Position"));
            Assert.Equal("NotRead", rig.State("Power"));       // not walked through with a timeout each
            Assert.Equal(0, rig.Link.Count(Kind.GetChannelRequest));
            Assert.Contains(rig.Dialogs, d => d.Contains("Anfragen über das Mesh"));
            Assert.Contains(rig.Dialogs, d => d.Contains("„" + Text("StrNcNavPosition") + "“ konnte nicht gelesen werden"));

            // going on reads what is missing, and nothing twice
            rig.Node.Refuse = null;
            rig.Answer = _ => MessageBoxResult.Yes;
            Wait(rig.Window.LoadAllAsync());
            Assert.All(new[] { "Position", "Power", "Mqtt", "TrafficManagement", "Channels" }, p => Assert.Equal("Read", rig.State(p)));
            Assert.Equal(1, rig.Link.Count(Kind.GetOwnerRequest));
            Assert.Equal(1, rig.Link.ConfigGets(CfgType.LoraConfig));
            Assert.Equal(8, rig.Link.Count(Kind.GetChannelRequest));
            Assert.Empty(rig.Node.Writes);
        });
    }

    // ── the connection of the client ────────────────────────────────────────

    [Fact]
    public void After_the_client_reconnected_nothing_is_sent_by_itself()
    {
        WithWindow(rig =>
        {
            rig.Read("Device");
            rig.Read("Mqtt");
            rig.Toggle("MqttTlsCheckBox");           // a change that was not saved yet
            int before = rig.Node.Received.Count;

            rig.Session.NotifyDisconnected();
            Assert.False(rig.Get<Button>("SaveButton").IsEnabled);
            Assert.False(rig.Get<Button>("LoadAllButton").IsEnabled);
            Assert.False(rig.Get<ScrollViewer>("PanelDevice").IsEnabled);
            Assert.Equal(Text("StrRa2BannerDisconnected"), rig.Banner);
            rig.Save();
            Wait(rig.Window.ReadPageAsync("Device"));
            rig.Window.OpenPage("Lora");
            Idle(200);
            Assert.Equal(before, rig.Node.Received.Count);

            rig.Session.Rebind(rig.Link.NewService());
            Assert.Equal("Stale", rig.State("Device"));
            Assert.Equal("Stale", rig.State("Mqtt"));
            Assert.Equal("NotRead", rig.State("Power"));
            Assert.False(rig.Get<ScrollViewer>("PanelMqtt").IsEnabled);             // read again first
            rig.Window.OpenPage("Mqtt");
            Assert.Equal(Text("StrRnPageReconnect"), rig.Banner);
            Assert.Equal(Text("StrRa2ReadAgain"), rig.Get<Button>("PageBannerButton").Content);
            Idle(300);
            Assert.Equal(before, rig.Node.Received.Count);                          // not a single packet on its own

            // what was read before the reconnect is not written, changed or not
            rig.Dialogs.Clear();
            rig.Save();
            Assert.Equal(before, rig.Node.Received.Count);
            Assert.Empty(rig.Node.Writes);

            // and reading again works on the new service
            Wait(rig.Window.ReadPageAsync("Mqtt"));
            Assert.Equal("Read", rig.State("Mqtt"));
            Assert.True(rig.Get<CheckBox>("MqttTlsCheckBox").IsChecked);            // the node's value again
            rig.Toggle("MqttTlsCheckBox");
            rig.Save();
            Assert.Equal(Kind.SetModuleConfig, Assert.Single(rig.Node.Writes).PayloadVariantCase);
        });
    }

    [Fact]
    public void The_remote_administration_window_and_the_settings_window_share_one_session()
    {
        WpfTestApp.Run(() =>
        {
            var link = new RemoteNodeSettingsLink();
            var node = new MeshhessenClient.Models.NodeInfo { NodeId = RemoteAdmin2Target.Node, Id = "!00000042", Name = "Berg Nord" };
            var admin = new RemoteAdminWindow(link.NewService(), node, 8000);
            admin.Dialog = (_, buttons, _) => buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.No;   // "load all": no
            NodeConfigWindow? settings = null;
            try
            {
                Assert.False(((Button)admin.FindName("AllSettingsButton")).IsEnabled);   // not before the node answered
                Wait(admin.ConnectAndLoadAsync());
                Assert.True(((Button)admin.FindName("AllSettingsButton")).IsEnabled);
                Wait(admin.ReloadSectionAsync(RemoteSection.Device));
                Assert.Equal("Read", admin.SectionStateName(RemoteSection.Device));

                int before = link.Node.Received.Count;
                settings = admin.CreateSettingsWindow();
                Assert.Same(settings, admin.CreateSettingsWindow());
                settings.Dialog = (_, _, buttons, _) => buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Yes;
                settings.Show();
                Idle(200);
                Assert.Equal(before, link.Node.Received.Count);                          // opening it sends nothing
                Assert.Contains("Berg Nord", settings.Title);

                settings.OpenPage("Mqtt");
                Pump(() => settings.PageStateName("Mqtt") == "Read");

                // one operation at a time for both windows: while the settings window waits for a page,
                // the remote administration window starts nothing
                link.Silent = m => m.PayloadVariantCase == Kind.GetConfigRequest && m.GetConfigRequest == CfgType.PowerConfig;
                admin.Session.RequestTimeoutMs = 60000;      // it waits until the test ends the wait
                settings.OpenPage("Power");
                Pump(() => link.ConfigGets(CfgType.PowerConfig) == 1);
                Assert.True(admin.Session.IsBusy);
                Assert.False(((Button)admin.FindName("RefreshButton")).IsEnabled);
                Wait(admin.ReloadSectionAsync(RemoteSection.Owner));
                Wait(admin.SaveNowAsync());
                Assert.Equal(0, link.Count(Kind.GetOwnerRequest));

                // the settings window follows the session of the window that opened it: the client loses
                // its node (what waits ends at once), connects again, and nothing is sent by itself
                before = link.Node.Received.Count;
                admin.NotifyDisconnected();
                Pump(() => !admin.Session.IsBusy);
                Assert.False(((Button)settings.FindName("SaveButton")).IsEnabled);
                admin.RebindProtocolService(link.NewService());
                Assert.Equal("Stale", settings.PageStateName("Mqtt"));
                Assert.NotEqual("Read", settings.PageStateName("Power"));
                Assert.True(((Button)admin.FindName("RefreshButton")).IsEnabled);
                Idle(200);
                Assert.Equal(before, link.Node.Received.Count);
                admin.Session.RequestTimeoutMs = 8000;
                link.Silent = null;

                // what one window writes, the other has to read again
                Wait(admin.ReloadSectionAsync(RemoteSection.Device));
                Assert.Equal("Read", admin.SectionStateName(RemoteSection.Device));
                settings.OpenPage("Device");
                Pump(() => settings.PageStateName("Device") == "Read");
                var led = (CheckBox)settings.FindName("LedHeartbeatCheckBox");
                led.IsChecked = led.IsChecked != true;
                Wait(settings.SaveNowAsync());
                Assert.Equal(Kind.SetConfig, Assert.Single(link.Node.Writes).PayloadVariantCase);
                Assert.Equal("Stale", admin.SectionStateName(RemoteSection.Device));
                Assert.Equal("Stale", settings.PageStateName("Device"));
            }
            finally
            {
                settings?.Close();
                admin.Close();
                link.Dispose();
            }
        });
    }

    // ── our own node follows the protocol service of the client ─────────────

    private static List<AdminMessage> LocalAdmin(FakeConnectionService connection) =>
        connection.Written.Select(frame => ToRadio.Parser.ParseFrom(frame.AsSpan(4).ToArray()))
            .Where(r => r.PayloadVariantCase == ToRadio.PayloadVariantOneofCase.Packet && r.Packet.Decoded?.Portnum == PortNum.AdminApp)
            .Select(r => AdminMessage.Parser.ParseFrom(r.Packet.Decoded.Payload)).ToList();

    [Fact]
    public void The_window_for_our_own_node_goes_on_with_the_new_protocol_service_after_a_reconnect()
    {
        WpfTestApp.Run(() =>
        {
            var node = FakeNodeConfigTarget.Full();
            var window = new NodeConfigWindow(node);
            var dialogs = new List<string>();
            window.Dialog = (text, _, buttons, _) => { dialogs.Add(text); return buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Yes; };
            window.Show();
            try
            {
                var save = (Button)window.FindName("SaveButton");
                Pump(() => save.IsEnabled);
                Assert.Equal(Visibility.Collapsed, ((Border)window.FindName("PageBanner")).Visibility);
                Assert.Equal(Visibility.Collapsed, ((Border)window.FindName("RemoteTargetBar")).Visibility);
                Assert.Equal(Visibility.Visible, ((Button)window.FindName("DeviceActionsButton")).Visibility);

                // the client lost its node: nothing is sent, the form stays as it is
                ((TextBox)window.FindName("LongNameTextBox")).Text = "Relais Süd";
                window.NotifyDisconnected();
                Assert.False(save.IsEnabled);
                Assert.False(((Button)window.FindName("DeviceActionsButton")).IsEnabled);
                Assert.Equal(Text("StrRnLocalDisconnected"), ((TextBlock)window.FindName("PageBannerText")).Text);
                Assert.True(((ScrollViewer)window.FindName("PanelUser")).IsEnabled);
                Wait(window.SaveNowAsync());
                Assert.Empty(node.Writes);
                Assert.Empty(dialogs);
                Assert.Equal("Relais Süd", ((TextBox)window.FindName("LongNameTextBox")).Text);

                // the client is back with a new protocol service: the window writes through that one
                var connection = new FakeConnectionService();
                var service = new MeshtasticProtocolService(connection);
                connection.Receive(RemoteAdmin2Target.Frame(new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = RemoteAdmin2Target.Me } }));
                // the node's passkey, as any admin answer of our own node carries it
                connection.Receive(RemoteAdmin2Target.Frame(new FromRadio
                {
                    Packet = new MeshPacket
                    {
                        From = RemoteAdmin2Target.Me, To = RemoteAdmin2Target.Me, Id = 77,
                        Decoded = new Data
                        {
                            Portnum = PortNum.AdminApp,
                            Payload = new AdminMessage
                            {
                                SessionPasskey = ByteString.CopyFrom(1, 2, 3, 4, 5, 6, 7, 8),
                                GetConfigResponse = new Config { Sessionkey = new Config.Types.SessionkeyConfig() },
                            }.ToByteString(),
                        },
                    },
                }));
                int sentBefore = connection.Written.Count;
                window.RebindProtocolService(service);
                Assert.Equal(sentBefore, connection.Written.Count);                  // the rebind itself sends nothing
                Assert.True(save.IsEnabled);
                Assert.Equal(Text("StrRnLocalStale"), ((TextBlock)window.FindName("PageBannerText")).Text);
                Assert.Equal(Text("StrRa2ReadAgain"), ((Button)window.FindName("PageBannerButton")).Content);

                Wait(window.SaveNowAsync());
                Assert.Empty(node.Writes);                                           // not into the target of the old connection
                var admin = LocalAdmin(connection);
                Assert.Equal(new[] { Kind.BeginEditSettings, Kind.SetOwner, Kind.CommitEditSettings },
                    admin.Where(m => m.PayloadVariantCase != Kind.GetConfigRequest).Select(m => m.PayloadVariantCase));
                Assert.Equal("Relais Süd", admin.Single(m => m.PayloadVariantCase == Kind.SetOwner).SetOwner.LongName);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Reading_our_own_node_again_never_throws_unsaved_changes_away_without_asking()
    {
        WpfTestApp.Run(() =>
        {
            var node = FakeNodeConfigTarget.Full();
            var window = new NodeConfigWindow(node);
            var dialogs = new List<string>();
            var answer = MessageBoxResult.No;
            window.Dialog = (text, _, buttons, _) => { dialogs.Add(text); return buttons == MessageBoxButton.OK ? MessageBoxResult.OK : answer; };
            window.Show();
            try
            {
                Pump(() => ((Button)window.FindName("SaveButton")).IsEnabled);
                var name = (TextBox)window.FindName("LongNameTextBox");
                name.Text = "Relais Süd";
                int reads = node.Reads.Count;

                // "no": the change stays and nothing is asked of the node
                Wait(window.ReadAgainAsync());
                Assert.Contains(Text("StrNcNavUser"), Assert.Single(dialogs));
                Assert.Equal("Relais Süd", name.Text);
                Assert.Equal(reads, node.Reads.Count);

                // "yes": every page is read again and shows what the node holds
                answer = MessageBoxResult.Yes;
                Wait(window.ReadAgainAsync());
                Pump(() => ((Button)window.FindName("SaveButton")).IsEnabled);
                Assert.Equal("Relais Nord", name.Text);
                Assert.True(node.Reads.Count > reads + 20);
                Assert.Empty(node.Writes);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
