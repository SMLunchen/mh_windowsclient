using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using RoutingErrorText = MeshhessenClient.Models.RoutingErrorText;
using ThemeKeys = MeshhessenClient.Services.Theme;

namespace MeshhessenClient;

/// <summary>
/// The state of each page, and what differs for a remote node.
///
/// Our own node is read completely when the window opens: the questions go over the cable and cost nothing.
/// A remote node is read page by page: a page is asked for when it is opened (or all of them with "read all
/// pages"), a banner above the page says whether it is read, being read, could not be read (and why) or has
/// to be read again, and a page that is not read is locked and never written.
///
/// The window follows the connection of the client: for our own node through
/// <see cref="RebindProtocolService"/> and <see cref="NotifyDisconnected"/>, for a remote node through its
/// <see cref="RemoteAdminSession"/>. Neither sends anything by itself.
/// </summary>
public partial class NodeConfigWindow
{
    public enum PageState
    {
        /// <summary>Not asked for yet.</summary>
        NotRead,
        Reading,
        Read,
        /// <summary>Asked for, no usable answer: the page shows no values of the node.</summary>
        Failed,
        /// <summary>Was read, but has to be read again (reconnect, or it was written).</summary>
        Stale,
        /// <summary>The target's firmware does not have this page.</summary>
        Unsupported,
    }

    private readonly Dictionary<string, PageState> _pageState = new();
    /// <summary>Why a page is Failed (a sentence) or Stale (a string key).</summary>
    private readonly Dictionary<string, string> _pageNote = new();
    private readonly Dictionary<string, TextBlock> _navMarks = new();

    private bool _busy;            // an operation of this window runs
    private bool _linkDown;        // our own node: the client lost it
    private bool _localStale;      // our own node: the client reconnected, what is shown may be older
    private bool _navReady;        // the window itself has selected its first page
    private bool _deviceGone;      // switched off or reset to factory settings from here
    private bool _restartExpected; // our own node: a save was committed, the node restarts and the client reconnects
    private string? _pageWanted;   // the page the user opened while something else was running
    private int _generation;       // counts up with every change of the connection

    /// <summary>Every question and message of the window goes through here (tests answer them): text,
    /// title, buttons, icon.</summary>
    public Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult> Dialog { get; set; }

    private MessageBoxResult DefaultDialog(string text, string title, MessageBoxButton buttons, MessageBoxImage icon) =>
        // a question with a warning sign has "No" as the answer of the Enter key
        buttons != MessageBoxButton.OK && icon == MessageBoxImage.Warning
            ? MessageBox.Show(this, text, title, buttons, icon, MessageBoxResult.No)
            : MessageBox.Show(this, text, title, buttons, icon);

    private void Tell(string text, string title, MessageBoxImage icon = MessageBoxImage.Information) =>
        Dialog(text, title, MessageBoxButton.OK, icon);

    private bool AskYes(string text, string title, MessageBoxImage icon = MessageBoxImage.Question) =>
        Dialog(text, title, MessageBoxButton.YesNo, icon) == MessageBoxResult.Yes;

    /// <summary>A remote node is read page by page; our own node all at once.</summary>
    private bool PageByPage => !_target.IsLocal;

    private RemoteAdminSession? Session => (_target as RemoteNodeConfigTarget)?.Session;

    private bool Connected => _target.IsLocal ? !_linkDown : _target.IsConnected;

    private bool Busy => _busy || (Session?.IsBusy ?? false);

    private string? SelectedPage => (NavList.SelectedItem as ListBoxItem)?.Tag as string;

    private PageState StateOf(string page) => _pageState.TryGetValue(page, out var state) ? state : PageState.NotRead;

    /// <summary>The state of a page by name (NotRead, Reading, Read, Failed, Stale, Unsupported).</summary>
    public string PageStateName(string page) => StateOf(page).ToString();

    /// <summary>Opens a page, as a click in the navigation does.</summary>
    public void OpenPage(string page) => SelectPanel(page);

    /// <summary>The node this window works on, for the title and the questions.</summary>
    private string TargetLabel
    {
        get
        {
            string id = "!" + _target.NodeNum.ToString("x8");
            string? name = (_target as RemoteNodeConfigTarget)?.DisplayName;
            return string.IsNullOrWhiteSpace(name) ? id : $"{name} ({id})";
        }
    }

    // ========== One thing at a time ==========

    /// <summary>Runs one operation that sends. While it runs nothing else is started, in this window and,
    /// for a remote node, in the remote administration window on the same session. Whatever goes wrong ends
    /// as a message, never as an exception in an event handler.</summary>
    private async Task RunAsync(Func<Task> operation)
    {
        if (_closed || _busy) return;
        var session = Session;
        if (session != null && !session.TryBeginOperation()) return;
        _busy = true;
        UpdateControls();
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            Logger.Error($"NodeConfigWindow: {ex.GetType().Name}: {ex.Message}");
            if (!_closed)
            {
                UpdateStatus(Loc("StrErrorDetail", ex.Message));
                Tell(Loc("StrErrorDetail", ex.Message), Loc("StrError"), MessageBoxImage.Error);
            }
        }
        finally
        {
            _busy = false;
            session?.EndOperation();
            if (!_closed) UpdateControls();
        }
        if (!_closed) await ReadWantedPageAsync();
    }

    // ========== State of the pages ==========

    private void SetPageState(string page, PageState state, string? note = null)
    {
        _pageState[page] = state;
        if (note != null) _pageNote[page] = note; else _pageNote.Remove(page);
        // Only what was read and still stands is kept: a page in any other state has nothing that a save
        // could write. The channel list is read row by row and keeps the rows it has while the rest is read.
        bool keepsRows = page == "Channels" && state is PageState.Reading or PageState.Failed;
        if (state != PageState.Read && !keepsRows) ForgetPage(page);
        UpdateControls();
    }

    /// <summary>Marks a page that was read as "read again" and forgets its values.</summary>
    private void MarkStale(string page, string noteKey)
    {
        if (StateOf(page) is PageState.NotRead or PageState.Unsupported) return;
        SetPageState(page, PageState.Stale, noteKey);
    }

    /// <summary>Drops what was read for a page: nothing of it is written any more.</summary>
    private void ForgetPage(string page)
    {
        switch (page)
        {
            case "User": _loadedOwner = null; break;
            case "Device": _loadedDevice = null; break;
            case "Lora": _loadedLora = null; break;
            case "Position": _loadedPosition = null; _loadedFixedPosition = null; break;
            case "Power": _loadedPower = null; break;
            case "Network": _loadedNetwork = null; break;
            case "Display": _loadedDisplay = null; break;
            case "Bluetooth": _loadedBluetooth = null; break;
            case "Security": _loadedSecurity = null; break;
            case "Mqtt": _loadedMqtt = null; break;
            case "Telemetry": _loadedTelemetry = null; break;
            case "NeighborInfo": _loadedNeighborInfo = null; break;
            case "StoreForward": _loadedStoreForward = null; break;
            case "ExtNotif": _loadedExtNotif = null; _loadedRingtone = null; break;
            case "CannedMsg": _loadedCannedMsg = null; _loadedCannedMessages = null; break;
            case "RangeTest": _loadedRangeTest = null; break;
            case "Serial": _loadedSerial = null; break;
            case "MeshBeacon": _loadedMeshBeacon = null; break;
            case "Audio": _loadedAudio = null; break;
            case "RemoteHardware": _loadedRemoteHw = null; break;
            case "AmbientLighting": _loadedAmbient = null; break;
            case "DetectionSensor": _loadedDetection = null; break;
            case "Paxcounter": _loadedPaxcounter = null; break;
            case "Tak": _loadedTak = null; break;
            case "TrafficManagement": _loadedTraffic = null; break;
            case "Channels": Array.Clear(_loadedChannels); break;
        }
    }

    /// <summary>Enables what can be used right now and shows the state of the open page.</summary>
    private void UpdateControls()
    {
        if (_closed) return;
        bool connected = Connected, busy = Busy;
        if (PageByPage)
        {
            SaveButton.IsEnabled = connected && !busy && _pageState.Values.Any(s => s == PageState.Read);
            LoadAllButton.IsEnabled = connected && !busy;
            // nobody edits a page that does not show the node's values
            foreach (var (page, panel) in _panels)
                panel.IsEnabled = connected && StateOf(page) == PageState.Read;
        }
        else
        {
            SaveButton.IsEnabled = _loadingDone && !busy && !_linkDown && !_deviceGone;
            DeviceActionsButton.IsEnabled = NodeDbResetButton.IsEnabled = !busy && !_linkDown && !_deviceGone;
        }
        UpdateBanner();
        UpdateNavMarks();
    }

    private void UpdateBanner()
    {
        string? text = null, button = null;
        string colour = ThemeKeys.TextMuted;
        if (!Connected)
        {
            text = Loc(_target.IsLocal ? "StrRnLocalDisconnected" : "StrRa2BannerDisconnected");
            colour = ThemeKeys.Alert;
        }
        else if (PageByPage)
        {
            if (SelectedPage is { } page)
            {
                switch (StateOf(page))
                {
                    case PageState.NotRead:
                        text = Loc("StrRnPageNotRead");
                        button = Loc("StrRa2ReadNow");
                        break;
                    case PageState.Reading:
                        text = Loc("StrRnPageReading");
                        break;
                    case PageState.Failed:
                        text = Loc("StrRnPageFailed", _pageNote.GetValueOrDefault(page, Loc("StrNcNoAnswer")));
                        button = Loc("StrRa2TryAgain");
                        colour = ThemeKeys.Alert;
                        break;
                    case PageState.Stale:
                        text = Loc(_pageNote.GetValueOrDefault(page, "StrRnPageReconnect"));
                        button = Loc("StrRa2ReadAgain");
                        colour = ThemeKeys.Warn;
                        break;
                    case PageState.Unsupported:
                        if (_pageNote.TryGetValue(page, out var why)) text = Loc(why);
                        break;
                }
            }
        }
        else if (_localStale)
        {
            text = Loc("StrRnLocalStale");
            button = Loc("StrRa2ReadAgain");
            colour = ThemeKeys.Warn;
        }
        PageBanner.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        PageBannerText.Text = text ?? "";
        PageBannerText.SetResourceReference(TextBlock.ForegroundProperty, colour);
        PageBannerButton.Content = button ?? "";
        PageBannerButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
        PageBannerButton.IsEnabled = !Busy;
    }

    /// <summary>A small mark behind each page in the navigation of a remote node: read, to be read again,
    /// could not be read, being read. No mark: not read yet.</summary>
    private void UpdateNavMarks()
    {
        if (!PageByPage) return;
        foreach (var item in NavList.Items.OfType<ListBoxItem>())
        {
            if (item.Tag is not string page || item.Content is not DockPanel dock) continue;
            if (!_navMarks.TryGetValue(page, out var mark))
            {
                mark = new TextBlock { FontSize = 11, Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(mark, Dock.Right);
                dock.Children.Insert(Math.Max(0, dock.Children.Count - 1), mark);   // before the name, which fills the rest
                _navMarks[page] = mark;
            }
            var (glyph, colour, tip) = StateOf(page) switch
            {
                PageState.Read => ("✓", ThemeKeys.Ok, "StrRnMarkRead"),
                PageState.Reading => ("…", ThemeKeys.TextMuted, "StrRnPageReading"),
                PageState.Failed => ("✗", ThemeKeys.Alert, "StrRnMarkFailed"),
                PageState.Stale => ("!", ThemeKeys.Warn, "StrRnMarkStale"),
                _ => ("", ThemeKeys.TextMuted, ""),
            };
            mark.Text = glyph;
            mark.SetResourceReference(TextBlock.ForegroundProperty, colour);
            mark.ToolTip = tip.Length > 0 ? Loc(tip) : null;
        }
    }

    // ========== Reading a page ==========

    /// <summary>Reads one page and sets its state. Without the operation gate: callers run inside
    /// <see cref="RunAsync"/> (or, for our own node, inside the load of the whole window).</summary>
    private async Task<bool> ReadPageCoreAsync(string page)
    {
        if (!PageLoaders().TryGetValue(page, out var load) || !PageIsLoaded(page)) return false;
        int generation = _generation;
        SetPageState(page, PageState.Reading);
        bool ok;
        try { ok = await load(); }
        catch (Exception ex)
        {
            Logger.Warn($"NodeConfigWindow: page {page} not read: {ex.Message}");
            ok = false;
        }
        if (_closed) return false;
        if (generation != _generation)
        {
            // the connection changed while the page was read: whatever came in belongs to the old one
            ForgetPage(page);
            if (StateOf(page) == PageState.Reading) SetPageState(page, PageState.Stale, "StrRnPageReconnect");
            return false;
        }
        SetPageState(page, ok ? PageState.Read : PageState.Failed, ok ? null : ReadFailureText());
        return ok;
    }

    /// <summary>Reads a page of a remote node (the button in the banner, a click in the navigation).</summary>
    public Task ReadPageAsync(string page) => RunAsync(async () =>
    {
        if (!Connected) return;
        UpdateStatus(Loc("StrRnStatusReading", PageName(page)));
        bool ok = await ReadPageCoreAsync(page);
        if (_closed) return;
        UpdateStatus(ok ? Loc("StrRnStatusRead", PageName(page)) : Loc("StrRnStatusNotRead", PageName(page)));
    });

    /// <summary>Reads the page the user opened when it was never asked for. A page that failed or has to be
    /// read again waits for its button: no packet goes out that nobody asked for.</summary>
    private async Task ReadWantedPageAsync()
    {
        if (!PageByPage || !_navReady || _closed || Busy || !Connected) return;
        if (_pageWanted is { } page && page == SelectedPage && StateOf(page) == PageState.NotRead && PageIsLoaded(page))
        {
            _pageWanted = null;
            await ReadPageAsync(page);
        }
    }

    private async void PageBannerButton_Click(object sender, RoutedEventArgs e)
    {
        if (PageByPage)
        {
            if (SelectedPage is { } page) await ReadPageAsync(page);
        }
        else
        {
            await ReadAgainAsync();
        }
    }

    private async void LoadAll_Click(object sender, RoutedEventArgs e) => await LoadAllAsync();

    /// <summary>Reads every page of a remote node that is not read, one after the other. Stops at the first
    /// one that does not answer and asks whether to go on: a node out of reach is not walked through page
    /// by page with a timeout each.</summary>
    public Task LoadAllAsync() => RunAsync(async () =>
    {
        if (!PageByPage || !Connected) return;
        var pages = PageOrder.Where(p => PageIsLoaded(p) && StateOf(p) != PageState.Read).ToList();
        if (pages.Count == 0)
        {
            UpdateStatus(Loc("StrRnLoadAllNothing"));
            return;
        }
        // owner and sections one request each, the channel list eight, ringtone and canned messages one more
        int requests = pages.Count + (pages.Contains("Channels") ? 7 : 0) + pages.Count(p => p is "ExtNotif" or "CannedMsg");
        if (!AskYes(Loc("StrRnLoadAllAsk", TargetLabel, requests.ToString()), Loc("StrRnLoadAll"))) return;

        int read = 0;
        for (int i = 0; i < pages.Count; i++)
        {
            if (_closed || !Connected) break;
            UpdateStatus(Loc("StrRnStatusReadingOf", PageName(pages[i]), (i + 1).ToString(), pages.Count.ToString()));
            if (await ReadPageCoreAsync(pages[i])) { read++; continue; }
            if (_closed || !Connected) break;
            if (i < pages.Count - 1 &&
                !AskYes(Loc("StrRa2LoadAllStopped", PageName(pages[i]), _pageNote.GetValueOrDefault(pages[i], Loc("StrNcNoAnswer"))),
                    Loc("StrRnLoadAll"), MessageBoxImage.Warning))
                break;
        }
        if (!_closed) UpdateStatus(Loc("StrRnLoadAllDone", read.ToString(), pages.Count.ToString()));
    });

    /// <summary>Why the last read gave nothing, in the user's language.</summary>
    private string ReadFailureText()
    {
        if (_target.LastReadFailure is not { } failure)
            return Loc("StrRa2ReasonTimeout", ((int)_target.SectionTimeout.TotalSeconds).ToString());
        return FailureText(failure.Failure, failure.Error, failure.Detail, failure.TimeoutSeconds);
    }

    private string FailureText(RemoteFailure failure, Routing.Types.Error error, string? detail, int timeoutSeconds) => failure switch
    {
        RemoteFailure.Refused => RefusalText(error),
        RemoteFailure.NotConnected => Loc("StrRa2ReasonNotConnected"),
        RemoteFailure.SendFailed => detail ?? Loc("StrError"),
        _ => Loc("StrRa2ReasonTimeout", timeoutSeconds.ToString()),
    };

    /// <summary>Reason line for a refusal, with the hint that fits the error.</summary>
    private string RefusalText(Routing.Types.Error error)
    {
        var text = RoutingErrorText.Describe(error);
        if (error is Routing.Types.Error.PkiFailed or Routing.Types.Error.PkiUnknownPubkey)
            text += "\n" + Loc("StrRemoteAdminNakPkiHint");
        else if (error == Routing.Types.Error.AdminPublicKeyUnauthorized)
            text += "\n" + Loc("StrRemoteAdminNakKeyHint");
        return text;
    }

    /// <summary>Why a write was not taken, in the user's language.</summary>
    private string WriteReason(ConfigWriteResult result)
    {
        if (result.Remote is { } remote)
        {
            return remote.State switch
            {
                RemoteWriteState.Refused => RefusalText(remote.Error),
                RemoteWriteState.NoSession => Loc("StrRa2NoSession",
                    FailureText(remote.Session.Failure, remote.Session.Error, remote.Session.Detail, (int)_target.SectionTimeout.TotalSeconds)),
                RemoteWriteState.NotConnected => Loc("StrRa2ReasonNotConnected"),
                RemoteWriteState.SendFailed => remote.Detail ?? Loc("StrError"),
                _ => Loc("StrNcNoAnswer"),
            };
        }
        return string.IsNullOrWhiteSpace(result.Reason) ? Loc("StrNcNoAnswer") : result.Reason!;
    }

    // ========== What a remote node needs said ==========

    /// <summary>Title, the line that says whose settings these are, and the notes on pages that work
    /// differently for a node that is not on the cable.</summary>
    private void ApplyRemoteAppearance()
    {
        bool remote = !_target.IsLocal;
        RemoteTargetBar.Visibility = remote ? Visibility.Visible : Visibility.Collapsed;
        LoadAllButton.Visibility = remote ? Visibility.Visible : Visibility.Collapsed;
        // Restart, switch off and the resets of a remote node are on the "Control" tab of the remote
        // administration window, with the questions that say what they mean for a node out of reach.
        NodeDbResetButton.Visibility = DeviceActionsButton.Visibility = remote ? Visibility.Collapsed : Visibility.Visible;
        SecPrivKeyPanel.Visibility = remote ? Visibility.Collapsed : Visibility.Visible;
        SecPrivKeyRemoteNote.Visibility = remote ? Visibility.Visible : Visibility.Collapsed;
        WifiPskRemoteNote.Visibility = MqttPasswordRemoteNote.Visibility = remote ? Visibility.Visible : Visibility.Collapsed;
        ChannelsRemoteNote.Visibility = remote ? Visibility.Visible : Visibility.Collapsed;
        if (!remote) return;

        Title = Loc("StrRnWindowTitle", TargetLabel);
        string firmware = _target.FirmwareVersion is { Length: > 0 } fw ? ", " + Loc("StrRnTargetFirmware", fw) : "";
        RemoteTargetTitle.Text = Loc("StrRnTargetTitle", TargetLabel) + firmware;
    }

    // ========== Following the connection of the client ==========

    private void AttachSession()
    {
        if (Session is not { } session) return;
        session.BusyChanged += OnSessionBusyChanged;
        session.ConnectionChanged += OnSessionConnectionChanged;
        session.WrittenBy += OnSessionWrittenBy;
        Closed += (_, _) =>
        {
            session.BusyChanged -= OnSessionBusyChanged;
            session.ConnectionChanged -= OnSessionConnectionChanged;
            session.WrittenBy -= OnSessionWrittenBy;
        };
    }

    private void OnSessionBusyChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnSessionBusyChanged); return; }
        if (!_closed) UpdateControls();
    }

    /// <summary>The remote session lost its connection or was moved to a new one. Everything that was read
    /// belongs to the old one: after a reconnect each page has to be read again before it can be edited or
    /// saved. Nothing is sent from here.</summary>
    private void OnSessionConnectionChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnSessionConnectionChanged); return; }
        if (_closed) return;
        _generation++;
        _pageWanted = null;
        if (_target.IsConnected)
        {
            foreach (var page in _pageState.Keys.ToList()) MarkStale(page, "StrRnPageReconnect");
            UpdateStatus(Loc("StrRa2StatusReconnected"));
        }
        else
        {
            UpdateStatus(Loc("StrRa2StatusDisconnected"));
        }
        UpdateControls();
    }

    /// <summary>The remote administration window wrote to the node: what this window read may be outdated.</summary>
    private void OnSessionWrittenBy(object source)
    {
        if (ReferenceEquals(source, this)) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnSessionWrittenBy(source)); return; }
        if (_closed) return;
        foreach (var page in _pageState.Keys.ToList()) MarkStale(page, "StrRnPageOtherWindow");
    }

    /// <summary>
    /// The client connected to its own node again and has a new protocol service. For our own node the
    /// window goes on with that one; what it shows may be older than what the node holds now (the node
    /// usually restarted in between), so it offers "read again" and reads by itself the next time the window
    /// is activated, unless there are changes that were not saved. For a remote node nothing happens here:
    /// its session is moved by <see cref="RemoteAdminSession.Rebind"/>. Sends nothing.
    /// </summary>
    public void RebindProtocolService(MeshtasticProtocolService service)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => RebindProtocolService(service)); return; }
        if (_closed || !_target.IsLocal) return;
        _target = new LocalNodeConfigTarget(service);
        _generation++;
        _linkDown = false;
        _deviceGone = false;
        _restartExpected = false;
        _localStale = true;
        UpdateStatus(Loc("StrRnLocalStale"));
        UpdateControls();
    }

    /// <summary>The client lost its own node: saving and the device actions are off until
    /// <see cref="RebindProtocolService"/>; the form stays readable. For a remote node the session says so.</summary>
    public void NotifyDisconnected()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(NotifyDisconnected); return; }
        if (_closed || !_target.IsLocal) return;
        _generation++;
        _linkDown = true;
        UpdateStatus(Loc("StrRnLocalDisconnected"));
        UpdateControls();
    }

    private async void Window_Activated(object? sender, EventArgs e)
    {
        // our own node after a reconnect: read again without being asked, but never over unsaved changes
        if (_closed || !_target.IsLocal || !_localStale || _linkDown || _restartExpected || Busy || !_loadingDone) return;
        if (UnsavedPages().Count > 0) return;
        await ReadAgainAsync();
    }

    /// <summary>The pages whose form differs from what was read, by name. Empty when nothing was changed or
    /// the form cannot be read.</summary>
    private List<string> UnsavedPages()
    {
        try
        {
            var plan = BuildSavePlan(out var error);
            if (plan == null) return error != null ? new List<string> { PageName(error.Page) } : new List<string>();
            return plan.Sections.ToWrite.Select(s => s.Name).ToList();
        }
        catch (Exception ex)
        {
            Logger.Warn($"NodeConfigWindow: unsaved changes could not be determined: {ex.Message}");
            return new List<string>();
        }
    }

    /// <summary>Our own node: reads every page again after a reconnect. Changes that were not saved are
    /// only thrown away after a question. When the node does not answer yet (the client is still talking
    /// to it for its own start-up), nothing is changed and the offer stays.</summary>
    public Task ReadAgainAsync() => RunAsync(async () =>
    {
        if (!_target.IsLocal || _linkDown) return;
        var unsaved = UnsavedPages();
        if (unsaved.Count > 0 &&
            !AskYes(Loc("StrRnDiscardEdits", string.Join(", ", unsaved)), Loc("StrRa2ReadAgain"), MessageBoxImage.Warning))
            return;

        // one question first: a node that is not ready is not asked for 25 sections with a time limit each
        User? owner = null;
        try { owner = await _target.GetOwnerAsync(_target.SectionTimeout); }
        catch (Exception ex) { Logger.Warn($"NodeConfigWindow: node not ready after the reconnect: {ex.Message}"); }
        if (_closed) return;
        if (owner == null)
        {
            UpdateStatus(Loc("StrRnLocalNoAnswerYet"));
            return;
        }
        _localStale = false;
        await RequestAllConfigsAsync();
    });
}
