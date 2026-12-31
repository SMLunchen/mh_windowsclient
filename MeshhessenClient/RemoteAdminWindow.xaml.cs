using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Mapsui.Tiling.Layers;
using Meshtastic.Protobufs;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using ModelNodeInfo = MeshhessenClient.Models.NodeInfo;
using RoutingErrorText = MeshhessenClient.Models.RoutingErrorText;
using Theme = MeshhessenClient.Services.Theme;   // Meshtastic.Protobufs has a Theme too

namespace MeshhessenClient;

/// <summary>
/// Remote administration of another node. The window is the form: what goes over the air lives in
/// <see cref="RemoteAdminSession"/> (requests, passkey, writes) and <see cref="RemoteAdminPlan"/> (which
/// sections a save writes). Parts: this file (state of the sections, connecting, reconnect),
/// RemoteAdminWindow.Load.cs (reading), RemoteAdminWindow.Save.cs (saving),
/// RemoteAdminWindow.Control.cs (single actions).
/// </summary>
public partial class RemoteAdminWindow : Window
{
    private readonly RemoteAdminSession _session;
    private readonly ModelNodeInfo _targetNode;
    private readonly Func<(double lat, double lon)?>? _mapCenterProvider;
    private readonly Func<TileLayer>? _tileLayerFactory;
    private bool _isFavorite;
    private bool _uiReady;
    private bool _lazyMode = true;
    private bool _busy;
    private bool _closed;
    /// <summary>The target answered the metadata request at least once.</summary>
    private bool _targetReached;

    /// <summary>What was read from the target; a section that is not in here is never written.</summary>
    private readonly RemoteAdminSections _read = new();

    private enum SectionState
    {
        /// <summary>Not asked for yet.</summary>
        NotRead,
        Reading,
        Read,
        /// <summary>Asked for, no usable answer: the tab shows no values of the node.</summary>
        Failed,
        /// <summary>Was read, but has to be read again (reconnect, or it was written).</summary>
        Stale,
        /// <summary>The target's firmware does not have this section.</summary>
        Unsupported,
    }

    private readonly Dictionary<string, SectionState> _state = RemoteSection.All.ToDictionary(s => s, _ => SectionState.NotRead);
    /// <summary>Why a section is Failed (a readable reason) or Stale (a string key).</summary>
    private readonly Dictionary<string, string> _stateNote = new();

    /// <summary>Every question and message of the window goes through here (tests answer them).</summary>
    public Func<string, MessageBoxButton, MessageBoxImage, MessageBoxResult> Dialog { get; set; }

    public RemoteAdminWindow(
        MeshtasticProtocolService svc,
        ModelNodeInfo targetNode,
        int timeoutMs = 30000,
        bool isFavorite = false,
        Func<(double lat, double lon)?>? mapCenterProvider = null,
        Func<TileLayer>? tileLayerFactory = null)
    {
        InitializeComponent();
        Dialog = (text, buttons, icon) => MessageBox.Show(this, text, Loc("StrRemoteAdminTitle"), buttons, icon);
        string deprecated = Loc("StrDeprecated");
        ModemPresetInfo.MarkDeprecated(LoraPresetCombo, deprecated);
        ProtoEnumInfo.MarkDeprecated<Region>(LoraRegionCombo, deprecated);
        // every role and display type the protobufs know, so a value another client set is never missing
        ProtoEnumInfo.Fill<Role>(DeviceRoleCombo, deprecated);
        ProtoEnumInfo.Fill<DisplayConfig.Types.OledType>(OledTypeCombo, deprecated, prefix: "OLED_");

        _session = new RemoteAdminSession(svc, targetNode.NodeId, timeoutMs);
        _targetNode = targetNode;
        _isFavorite = isFavorite;
        _mapCenterProvider = mapCenterProvider;
        _tileLayerFactory = tileLayerFactory;

        NodeNameLabel.Text = targetNode.Name;
        NodeIdLabel.Text = targetNode.Id;
        TimeoutBox.Text = (timeoutMs / 1000).ToString();
        _uiReady = true;
        UpdateFavoriteButton();
        PopulateFavoriteNodeCombo();
        UpdateControls();

        // The settings window opened from here works on the same session: one operation at a time for both,
        // and what one of them writes makes the other read again.
        _session.BusyChanged += OnSessionBusyChanged;
        _session.WrittenBy += OnSessionWrittenBy;

        Loaded += async (_, _) => await RunAsync(ConnectAndLoadCoreAsync);

        // Win32 quirk (same as TelemetryWindow): when the ACTIVE owned window is
        // destroyed, Windows may activate-and-minimize past the owner — activating
        // the owner BEFORE destruction keeps the main window in front (issue #53).
        Closing += (_, _) => { try { Owner?.Activate(); } catch { } };
        Closed += (_, _) =>
        {
            _closed = true;
            _session.BusyChanged -= OnSessionBusyChanged;
            _session.WrittenBy -= OnSessionWrittenBy;
            try { _session.NotifyDisconnected(); } catch { /* nothing may wait for a closed window */ }
        };
    }

    /// <summary>The session below this window: requests, passkey and writes for the target node.</summary>
    public RemoteAdminSession Session => _session;

    private void TimeoutBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_uiReady) return;
        if (int.TryParse(TimeoutBox.Text, out int secs))
            _session.RequestTimeoutMs = Math.Clamp(secs, 5, 300) * 1000;
    }

    private string Loc(string key) =>
        Application.Current.TryFindResource(key) as string ?? key;

    private void UpdateFavoriteButton()
    {
        FavoriteButton.SetResourceReference(Control.ForegroundProperty, _isFavorite ? Theme.LedWarn : Theme.TextMuted);
        FavoriteButton.ToolTip = _isFavorite
            ? Loc("StrUnfavorite")
            : Loc("StrFavorite");
    }

    // ===== Status line =====

    /// <param name="dotKey">Colour key of the status lamp (Theme.Led…).</param>
    private void SetStatus(string textKey, string dotKey = Theme.LedOff) => SetStatusText(Loc(textKey), dotKey);

    private void SetStatusText(string text, string dotKey)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => SetStatusText(text, dotKey)); return; }
        StatusLabel.Text = text;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dotKey);
    }

    private void SetStatusStep(string name, int step, int total) =>
        SetStatusText($"{name} ({step}/{total})", Theme.LedInfo);

    /// <summary>The status when nothing runs: connected, not connected, or the target never answered.</summary>
    private void SetIdleStatus()
    {
        if (!_session.IsConnected) SetStatus("StrRa2StatusDisconnected", Theme.LedAlert);
        else if (!_targetReached) SetStatus("StrRemoteAdminTimeout", Theme.LedAlert);
        else SetStatus("StrRemoteAdminConnected", Theme.LedOk);
    }

    private MessageBoxResult Ask(string text, MessageBoxImage icon = MessageBoxImage.Question) =>
        Dialog(text, MessageBoxButton.YesNo, icon);

    private void Tell(string text, MessageBoxImage icon = MessageBoxImage.Information) =>
        Dialog(text, MessageBoxButton.OK, icon);

    // ===== One thing at a time =====

    /// <summary>Runs one operation that sends. While it runs nothing else is started: no second read when a
    /// tab is chosen, no save during a read. Whatever goes wrong in it ends as a message, never as an
    /// exception in an event handler (five of those were swallowed, the sixth ended the client).</summary>
    private async Task RunAsync(Func<Task> operation)
    {
        if (_busy || _closed) return;
        if (!_session.TryBeginOperation()) return;   // the settings window on this session is sending
        _busy = true;
        UpdateControls();
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            Logger.Error($"[RemoteAdmin] {ex.GetType().Name}: {ex.Message}");
            if (!_closed)
            {
                SetStatus("StrRemoteAdminError", Theme.LedAlert);
                Tell($"{Loc("StrRa2ErrOperation")}\n{ex.Message}", MessageBoxImage.Error);
            }
        }
        finally
        {
            _busy = false;
            _session.EndOperation();
            if (!_closed) UpdateControls();
        }
        if (!_closed) await ReadSelectedTabIfWantedAsync();
    }

    private void OnSessionBusyChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnSessionBusyChanged); return; }
        if (!_closed) UpdateControls();
    }

    /// <summary>The settings window wrote to the target: every section read here may be outdated.</summary>
    private void OnSessionWrittenBy(object source)
    {
        if (ReferenceEquals(source, this)) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnSessionWrittenBy(source)); return; }
        if (_closed) return;
        foreach (var section in RemoteSection.All) MarkStale(section, "StrRnPageOtherWindow");
    }

    // ===== All settings and modules =====

    private NodeConfigWindow? _settingsWindow;

    /// <summary>The settings window for the target, when it is open.</summary>
    public NodeConfigWindow? SettingsWindow => _settingsWindow;

    /// <summary>Creates the full settings window (every section, every module) for the same target on the
    /// same session, so the passkey, the request matching and the operation gate are shared. It is owned by
    /// this window and closes with it. Opening it sends nothing: its pages are read when they are opened.</summary>
    public NodeConfigWindow CreateSettingsWindow()
    {
        if (_settingsWindow != null) return _settingsWindow;
        var target = new RemoteNodeConfigTarget(_session, _targetNode.Name);
        var window = new NodeConfigWindow(target, _mapCenterProvider, null, _tileLayerFactory);
        window.Closed += (_, _) => { if (ReferenceEquals(_settingsWindow, window)) _settingsWindow = null; };
        _settingsWindow = window;
        return window;
    }

    private void AllSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            bool isNew = _settingsWindow == null;
            var window = CreateSettingsWindow();
            if (isNew)
            {
                window.Owner = this;
                window.Show();
            }
            window.Activate();
        }
        catch (Exception ex)
        {
            Logger.Error($"[RemoteAdmin] settings window could not be opened: {ex.Message}");
            Tell($"{Loc("StrRa2ErrOperation")}\n{ex.Message}", MessageBoxImage.Error);
        }
    }

    // ===== State of the sections =====

    private static readonly string?[] TabSections =
    {
        RemoteSection.Owner, RemoteSection.Device, RemoteSection.Position, RemoteSection.Lora,
        RemoteSection.Bluetooth, RemoteSection.Network, RemoteSection.Display, RemoteSection.Channels,
        RemoteSection.Security, RemoteSection.MeshBeacon, null,   // the last tab is "Control"
    };

    private static string? GetTabSection(int tabIndex) =>
        tabIndex >= 0 && tabIndex < TabSections.Length ? TabSections[tabIndex] : null;

    private string? SelectedSection => GetTabSection(MainTabs.SelectedIndex);

    private Panel PanelOf(string section) => section switch
    {
        RemoteSection.Owner => OwnerPanel, RemoteSection.Device => DevicePanel, RemoteSection.Position => PositionPanel,
        RemoteSection.Lora => LoraPanel, RemoteSection.Bluetooth => BluetoothPanel, RemoteSection.Network => NetworkPanel,
        RemoteSection.Display => DisplayPanel, RemoteSection.Channels => ChannelsPanel,
        RemoteSection.Security => SecurityPanel, _ => MeshBeaconPanel,
    };

    private void SetState(string section, SectionState state, string? note = null)
    {
        _state[section] = state;
        if (note != null) _stateNote[section] = note; else _stateNote.Remove(section);
        // Only what was read and still stands is kept. The channel list is filled row by row and keeps the
        // rows it has while one of them is read again or failed.
        bool keepsRows = section == RemoteSection.Channels && state is SectionState.Reading or SectionState.Failed;
        if (state != SectionState.Read && !keepsRows) _read.Forget(section);
        UpdateControls();
    }

    /// <summary>The state of a section by name (NotRead, Reading, Read, Failed, Stale, Unsupported).</summary>
    public string SectionStateName(string section) => _state[section].ToString();

    /// <summary>Marks a section that was read as "read again" and forgets its values.</summary>
    private void MarkStale(string section, string noteKey)
    {
        if (_state[section] is SectionState.NotRead or SectionState.Unsupported) return;
        SetState(section, SectionState.Stale, noteKey);
    }

    /// <summary>Enables what can be used right now and shows the state of the selected tab's section.</summary>
    private void UpdateControls()
    {
        bool connected = _session.IsConnected;
        bool idle = !_busy && !_session.IsBusy;
        string? selected = SelectedSection;

        // opening the settings window sends nothing, so it is offered as soon as the target has answered once
        AllSettingsButton.IsEnabled = _targetReached;
        RefreshButton.IsEnabled = connected && idle;
        ReloadTabButton.IsEnabled = connected && idle && _targetReached && selected != null;
        SaveButton.IsEnabled = connected && idle && _targetReached && _state.Values.Any(s => s == SectionState.Read);
        ControlPanel.IsEnabled = connected && idle && _targetReached;

        // nobody edits a tab that does not show the node's values
        foreach (var section in RemoteSection.All)
            PanelOf(section).IsEnabled = section == RemoteSection.Channels
                ? connected && idle && _targetReached
                : connected && _state[section] == SectionState.Read;

        bool canShutdown = _session.Metadata?.CanShutdown == true;
        ShutdownButton.IsEnabled = canShutdown;
        ShutdownButton.ToolTip = canShutdown ? null : Loc("StrRa2ShutdownUnavailable");
        ShutdownHint.Visibility = canShutdown ? Visibility.Collapsed : Visibility.Visible;

        UpdateBanner(selected);
    }

    private void UpdateBanner(string? section)
    {
        string? text = null, button = null;
        string colour = Theme.TextMuted;
        if (!_session.IsConnected)
        {
            text = Loc("StrRa2BannerDisconnected");
            colour = Theme.Alert;
        }
        else if (section != null && _targetReached)
        {
            switch (_state[section])
            {
                case SectionState.NotRead:
                    text = Loc("StrRa2BannerNotRead");
                    button = Loc("StrRa2ReadNow");
                    break;
                case SectionState.Reading:
                    text = Loc("StrRa2BannerReading");
                    break;
                case SectionState.Failed:
                    text = string.Format(Loc("StrRa2BannerFailed"), _stateNote.GetValueOrDefault(section, ""));
                    button = Loc("StrRa2TryAgain");
                    colour = Theme.Alert;
                    break;
                case SectionState.Stale:
                    text = Loc(_stateNote.GetValueOrDefault(section, "StrRa2BannerReconnect"));
                    button = Loc("StrRa2ReadAgain");
                    colour = Theme.Warn;
                    break;
            }
        }
        SectionBanner.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        SectionBannerText.Text = text ?? "";
        SectionBannerText.SetResourceReference(TextBlock.ForegroundProperty, colour);
        SectionBannerButton.Content = button ?? "";
        SectionBannerButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
        SectionBannerButton.IsEnabled = !_busy && !_session.IsBusy;
    }

    private async void SectionBannerButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSection is { } section)
            await RunAsync(() => ReadSectionAsync(section));
    }

    private async void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // a combo box inside a tab raises SelectionChanged too, and it bubbles up to here
        if (!ReferenceEquals(e.OriginalSource, MainTabs) || !_uiReady) return;
        UpdateControls();
        await ReadSelectedTabIfWantedAsync();
    }

    /// <summary>Reads the section of the selected tab when it was never asked for. While something else runs
    /// nothing is started; <see cref="RunAsync"/> comes back here when it is done. A section that failed or
    /// has to be read again waits for its button: no packet goes out that nobody asked for.</summary>
    private async Task ReadSelectedTabIfWantedAsync()
    {
        if (_busy || _session.IsBusy || _closed || !_lazyMode || !_targetReached || !_session.IsConnected) return;
        if (SelectedSection is { } section && _state[section] == SectionState.NotRead)
            await RunAsync(() => ReadSectionAsync(section));
    }

    // ===== Connect =====

    /// <summary>Asks the target for its metadata (is it reachable, does it let us in), then reads the
    /// sections: all of them or the selected tab, as the user chooses.</summary>
    public Task ConnectAndLoadAsync() => RunAsync(ConnectAndLoadCoreAsync);

    private async Task ConnectAndLoadCoreAsync()
    {
        SetStatus("StrRemoteAdminConnecting");
        _targetReached = false;
        MainTabs.IsEnabled = false;
        foreach (var section in RemoteSection.All) SetState(section, SectionState.NotRead);
        ChannelsPanel.Children.Clear();

        // the metadata answer also carries the session passkey
        var meta = await _session.GetMetadataAsync();
        if (!meta.Ok)
        {
            if (meta.Failure == RemoteFailure.NotConnected) { SetIdleStatus(); return; }
            SetStatus(meta.Failure == RemoteFailure.Refused ? "StrRemoteAdminRejected" : "StrRemoteAdminTimeout", Theme.LedAlert);
            string msg;
            if (meta.Failure == RemoteFailure.Refused)
            {
                msg = string.Format(Loc("StrRemoteAdminNakMsg"), RoutingErrorText.Describe(meta.Error));
                if (meta.Error == Routing.Types.Error.AdminPublicKeyUnauthorized)
                    msg += "\n\n" + Loc("StrRemoteAdminNakKeyHint");
                else if (meta.Error is Routing.Types.Error.PkiFailed or Routing.Types.Error.PkiUnknownPubkey)
                    msg += "\n\n" + Loc("StrRemoteAdminNakPkiHint");
                else if (meta.Error is Routing.Types.Error.MaxRetransmit or Routing.Types.Error.NoRoute)
                    msg += "\n\n" + Loc("StrRemoteAdminNakRadioHint");
            }
            else if (meta.Failure == RemoteFailure.SendFailed)
                msg = $"{Loc("StrRa2ErrOperation")}\n{meta.Detail}";
            else
                msg = Loc("StrRemoteAdminTimeoutMsg");
            Tell(msg, MessageBoxImage.Warning);
            return;
        }

        var metadata = meta.Value!;
        FirmwareLabel.Text = string.IsNullOrEmpty(metadata.FirmwareVersion) ? "-" : metadata.FirmwareVersion;
        HardwareLabel.Text = metadata.HwModel != HardwareModel.Unset ? metadata.HwModel.ToString() : "-";
        HopsLabel.Text = _targetNode.Snr != "-" ? _targetNode.Snr : "-";
        _targetReached = true;
        MainTabs.IsEnabled = true;
        UpdateControls();

        // load everything now, or page by page?
        if (Ask(Loc("StrRaLoadAllQuestion")) == MessageBoxResult.Yes)
        {
            _lazyMode = false;
            await ReadAllAsync();
            _lazyMode = true;   // what is still missing is read when its tab is opened
        }
        else
        {
            _lazyMode = true;
            if (SelectedSection is { } section) await ReadSectionAsync(section);
        }
    }

    // ===== Reconnect of the client =====

    /// <summary>The client connected to its own node again and has a new protocol service: go on with that
    /// one. What waited on the old one ends, the passkey is forgotten, and every section that was read has to
    /// be read again before it can be edited or saved. Nothing is sent from here.</summary>
    public void RebindProtocolService(MeshtasticProtocolService service)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => RebindProtocolService(service)); return; }
        if (_closed) return;
        _session.Rebind(service);
        foreach (var section in RemoteSection.All) MarkStale(section, "StrRa2BannerReconnect");
        PopulateFavoriteNodeCombo();
        SetStatus("StrRa2StatusReconnected", Theme.LedInfo);
        UpdateControls();
    }

    /// <summary>The client lost its own node: nothing can be sent until <see cref="RebindProtocolService"/>.</summary>
    public void NotifyDisconnected()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(NotifyDisconnected); return; }
        if (_closed) return;
        _session.NotifyDisconnected();
        SetStatus("StrRa2StatusDisconnected", Theme.LedAlert);
        UpdateControls();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _session.ForgetPasskey();
        await RunAsync(ConnectAndLoadCoreAsync);
    }

    private async void ReloadTabButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSection is { } section)
            await RunAsync(() => ReadSectionAsync(section));
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    // ===== Helpers =====

    private static void SelectComboByTag(ComboBox combo, int tagValue) =>
        Helpers.ComboTags.Select(combo, tagValue);

    private static int? GetComboTag(ComboBox combo)
    {
        if (combo.SelectedItem is ComboBoxItem item && item.Tag is string ts &&
            int.TryParse(ts, out int v))
            return v;
        return null;
    }

    /// <summary>Why a read or write got no usable answer, in the user's language.</summary>
    private string FailureText(RemoteFailure failure, Routing.Types.Error error, string? detail) => failure switch
    {
        RemoteFailure.Refused => RefusalText(error),
        RemoteFailure.NotConnected => Loc("StrRa2ReasonNotConnected"),
        RemoteFailure.SendFailed => detail ?? Loc("StrRemoteAdminError"),
        _ => string.Format(Loc("StrRa2ReasonTimeout"), _session.RequestTimeoutMs / 1000),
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

    private void PosPickFromMap_Click(object sender, RoutedEventArgs e)
    {
        double initLat = 50.5, initLon = 9.0;
        if (RemoteAdminPlan.TryParseCoordinate(PosFixedLat.Text, out var parsedLat) &&
            RemoteAdminPlan.TryParseCoordinate(PosFixedLon.Text, out var parsedLon) &&
            (parsedLat != 0 || parsedLon != 0))
        {
            initLat = parsedLat;
            initLon = parsedLon;
        }
        else if (_mapCenterProvider?.Invoke() is { } center)
        {
            initLat = center.lat;
            initLon = center.lon;
        }

        var picker = new MapPickerWindow(initLat, initLon, _tileLayerFactory) { Owner = this };
        if (picker.ShowDialog() == true && picker.SelectedPosition.HasValue)
        {
            var (lat, lon) = picker.SelectedPosition.Value;
            PosFixedLat.Text = lat.ToString("0.#######", CultureInfo.InvariantCulture);
            PosFixedLon.Text = lon.ToString("0.#######", CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(PosFixedAlt.Text))
                PosFixedAlt.Text = "0";
            PosFixedEnabled.IsChecked = true;
        }
    }
}
