using System.Windows;
using System.Windows.Controls;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>What the target can do (firmware version, modules left out of its build), the lists that are
/// filled in code, and the device actions in the footer: restart, switch off, the two factory resets.</summary>
public partial class NodeConfigWindow
{
    // ========== Lists filled in code ==========

    private readonly Dictionary<ComboBoxItem, string> _presetNames = new();

    private void InitStaticLists()
    {
        string deprecated = Loc("StrDeprecated");

        // Entries the firmware still knows but no longer honours stay in the lists (a node may have them)
        // and say what they are. REPEATER and ROUTER_CLIENT are turned into CLIENT by the firmware.
        MarkItems(RoleComboBox, deprecated, 3, 4);
        MarkItems(RebroadcastComboBox, deprecated, 1);          // ALL_SKIP_DECODING
        MarkItems(LoraRegionComboBox, deprecated, 15);          // UA_868
        MarkItems(AuBitrateCombo, deprecated, 7, 8);            // CODEC2_700, CODEC2_700B

        foreach (var item in LoraPresetComboBox.Items.OfType<ComboBoxItem>())
            _presetNames[item] = item.Content as string ?? string.Empty;

        // Position flags: which optional fields a position packet carries
        (uint Bit, string Key)[] flags =
        {
            (PositionFlagBits.Altitude, "StrNcPosFlagAltitude"),
            (PositionFlagBits.AltitudeMsl, "StrNcPosFlagAltitudeMsl"),
            (PositionFlagBits.GeoidalSeparation, "StrNcPosFlagGeoidal"),
            (PositionFlagBits.Dop, "StrNcPosFlagDop"),
            (PositionFlagBits.Hvdop, "StrNcPosFlagHvdop"),
            (PositionFlagBits.SatInView, "StrNcPosFlagSats"),
            (PositionFlagBits.SeqNo, "StrNcPosFlagSeqNo"),
            (PositionFlagBits.Timestamp, "StrNcPosFlagTimestamp"),
            (PositionFlagBits.Heading, "StrNcPosFlagHeading"),
            (PositionFlagBits.Speed, "StrNcPosFlagSpeed"),
        };
        PositionFlagsPanel.Children.Clear();
        foreach (var (bit, key) in flags)
        {
            var box = new CheckBox { Tag = bit, Margin = new Thickness(0, 2, 18, 2), MinWidth = 200 };
            box.SetResourceReference(ContentControl.ContentProperty, key);
            PositionFlagsPanel.Children.Add(box);
        }

        // What a turn or a press of the rotary encoder sends (CannedMessageConfig.InputEventChar)
        (int Value, string Name)[] events =
        {
            (0, "NONE"), (17, "UP"), (18, "DOWN"), (19, "LEFT"), (20, "RIGHT"), (10, "SELECT"), (27, "BACK"), (24, "CANCEL"),
        };
        foreach (var combo in new[] { CmEventCwCombo, CmEventCcwCombo, CmEventPressCombo })
        {
            combo.Items.Clear();
            foreach (var (value, name) in events)
                combo.Items.Add(new ComboBoxItem { Content = name, Tag = value.ToString() });
            combo.SelectedIndex = 0;
        }
    }

    private static void MarkItems(ComboBox combo, string word, params int[] tags)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
            if (item.Tag is string s && int.TryParse(s, out int tag) && tags.Contains(tag) && item.Content is string name)
                item.Content = $"{name} ({word})";
    }

    private string PresetName(int preset) =>
        LoraPresetComboBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == preset.ToString()) is { } item &&
        _presetNames.TryGetValue(item, out var name) ? name : preset.ToString();

    private string RegionName(int region) =>
        LoraRegionComboBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == region.ToString())?.Content as string
        ?? region.ToString();

    /// <summary>Which presets each region allows on the target. Our own node says so itself in its
    /// handshake (firmware 2.8). A remote node cannot: for one that runs firmware 2.8 or later the table of
    /// that firmware is used (<see cref="RemoteLoraRules"/>), because a LoRa section a remote node finds
    /// invalid is dropped as a whole while the write is still acknowledged.</summary>
    private Meshtastic.Protobufs.LoRaRegionPresetMap? PresetMap =>
        _target.RegionPresets ?? (!_target.IsLocal && FirmwareCaps.AtLeast(_target.FirmwareVersion, 2, 8) ? RemoteLoraRules.PresetMap() : null);

    /// <summary>Marks the presets the chosen region does not allow and says what the firmware would do with
    /// the selected one. The rule comes from the node itself (firmware 2.8); without it nothing is marked.</summary>
    private void UpdatePresetLegality()
    {
        if (_target == null || LoraPresetRegionHint == null || LoraPresetComboBox == null || LoraRegionComboBox == null) return;
        var map = PresetMap;
        int region = GetComboBoxTag(LoraRegionComboBox);
        string notHere = Loc("StrNcPresetNotInRegion");
        foreach (var item in LoraPresetComboBox.Items.OfType<ComboBoxItem>())
        {
            if (!_presetNames.TryGetValue(item, out var name)) continue;   // an entry added for an unknown value
            bool legal = item.Tag is not string s || !int.TryParse(s, out int preset) || RegionPresetRules.IsLegal(map, region, preset);
            item.Content = legal ? name : $"{name} ({notHere})";
        }

        var lines = new List<string>();
        int selected = GetComboBoxTag(LoraPresetComboBox);
        if (LoraUsePresetCheckBox.IsChecked == true && LoraPresetComboBox.SelectedItem != null &&
            !RegionPresetRules.IsLegal(map, region, selected))
        {
            string fallback = RegionPresetRules.DefaultPreset(map, region) is { } d ? PresetName(d) : "?";
            lines.Add(Loc("StrNcPresetIllegalHint", PresetName(selected), RegionName(region), fallback));
        }
        if (RegionPresetRules.LicensedOnly(map, region) && IsLicensedCheckBox.IsChecked != true)
            lines.Add(Loc("StrNcRegionNeedsLicense", RegionName(region)));
        LoraPresetRegionHint.Text = string.Join("\n", lines);
        LoraPresetRegionHint.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ========== What the target has ==========

    private readonly HashSet<string> _pagesNotLoaded = new();

    private bool PageIsLoaded(string page) => !_pagesNotLoaded.Contains(page);

    /// <summary>Pages of modules the firmware build was compiled without, and pages that need a newer
    /// firmware, are greyed out and not asked for; things that only make sense on our own node are hidden
    /// for any other.</summary>
    private void ApplyTargetCapabilities()
    {
        _pagesNotLoaded.Clear();
        string? fw = _target.FirmwareVersion;
        uint excluded = _target.Metadata?.ExcludedModules ?? 0;
        bool has28 = FirmwareCaps.AtLeast(fw, 2, 8);

        foreach (var item in NavList.Items.OfType<ListBoxItem>())
        {
            if (item.Tag is not string page) continue;
            bool notInBuild = ExcludedModuleBits.IsExcluded(excluded, page);
            bool tooOld = !has28 && page is "MeshBeacon" or "Tak" or "TrafficManagement";
            if (notInBuild || tooOld) _pagesNotLoaded.Add(page);
            item.Opacity = notInBuild ? 0.45 : 1.0;
            item.ToolTip = notInBuild ? Loc("StrNcModuleNotInBuild") : null;
            if (notInBuild && _panels.TryGetValue(page, out var panel)) panel.IsEnabled = false;
            // a remote node: such a page is never asked for and says why in the banner
            if (PageByPage && (notInBuild || tooOld))
            {
                _pageState[page] = PageState.Unsupported;
                if (notInBuild) _pageNote[page] = "StrNcModuleNotInBuild"; else _pageNote.Remove(page);
            }
            else if (PageByPage && StateOf(page) == PageState.Unsupported)
            {
                _pageState[page] = PageState.NotRead;
            }
        }
        MbUnsupportedText.Visibility  = has28 ? Visibility.Collapsed : Visibility.Visible;
        TakUnsupportedText.Visibility = has28 ? Visibility.Collapsed : Visibility.Visible;
        TmUnsupportedText.Visibility  = has28 ? Visibility.Collapsed : Visibility.Visible;
        if (NavItem("TrafficManagement") is { } traffic)
            traffic.Visibility = has28 ? Visibility.Visible : Visibility.Collapsed;

        // only on our own node
        bool local = _target.IsLocal;
        MqttTestButton.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        UseCurrentPosButton.Visibility = local && _myPosProvider != null ? Visibility.Visible : Visibility.Collapsed;
    }

    // ========== NodeDB reset ==========

    private async void NodeDbReset_Click(object sender, RoutedEventArgs e)
    {
        if (!Connected || Busy) return;
        var dlg = new NodeDbResetDialog(showInternalOption: _target.IsLocal) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        try
        {
            // nodedb_reset value == keepFavorites (firmware: resetNodes(keepFavorites)).
            // The checkbox asks to WIPE favorites, so keepFavorites = !WipeFavorites.
            var result = await _target.ResetNodeDbAsync(keepFavorites: !dlg.WipeFavorites);
            if (!ActionAccepted(result)) return;

            // Optionally also drop our own in-memory node cache.
            if (dlg.ResetInternalDb && _target is LocalNodeConfigTarget own)
                own.Service.ClearKnownNodes();

            UpdateStatus(Loc("StrNcNodeDbResetSent"));
            Logger.Info($"NodeDB reset sent (wipeFavorites={dlg.WipeFavorites}, resetInternal={dlg.ResetInternalDb})");
        }
        catch (Exception ex)
        {
            Tell(Loc("StrErrorDetail", ex.Message), Loc("StrError"), MessageBoxImage.Error);
        }
    }

    // ========== Device actions ==========

    /// <summary>Seconds the node waits before it restarts or switches off: time for the answer to get out.</summary>
    public const int ActionDelaySeconds = 5;

    private void DeviceActions_Click(object sender, RoutedEventArgs e)
    {
        DeviceActionsMenu.PlacementTarget = DeviceActionsButton;
        DeviceActionsMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        DeviceActionsMenu.IsOpen = true;
    }

    private bool Confirm(string titleKey, string text) => AskYes(text, Loc(titleKey), MessageBoxImage.Warning);

    private bool ActionAccepted(ConfigWriteResult result)
    {
        if (!result.Failed) return true;
        string reason = WriteReason(result);
        UpdateStatus(Loc("StrNcActionRefused", reason));
        Tell(Loc("StrNcActionRefused", reason), Loc("StrError"), MessageBoxImage.Error);
        return false;
    }

    /// <summary>Runs a device action after the question(s); says what happens and closes the window when the
    /// node's settings are gone or the node is.</summary>
    private async System.Threading.Tasks.Task RunDeviceActionAsync(string name, Func<System.Threading.Tasks.Task<ConfigWriteResult>> send,
        string doneKey, bool closeAfter)
    {
        if (!Connected || Busy) return;
        try
        {
            var result = await send();
            if (!ActionAccepted(result)) return;
            Logger.Info($"NodeConfigWindow: {name} sent to !{_target.NodeNum:x8}");
            UpdateStatus(Loc(doneKey));
            if (closeAfter)
            {
                _deviceGone = true;
                UpdateControls();
                Tell(Loc(doneKey), Loc("StrNcDeviceActions"));
                Close();
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"NodeConfigWindow: {name} failed: {ex.Message}");
            Tell(Loc("StrErrorDetail", ex.Message), Loc("StrError"), MessageBoxImage.Error);
        }
    }

    private async void DeviceReboot_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("StrNcActionReboot", Loc("StrNcConfirmReboot"))) return;
        await RunDeviceActionAsync("reboot", () => _target.RebootAsync(ActionDelaySeconds), "StrNcRebootSent", closeAfter: false);
    }

    private async void DeviceShutdown_Click(object sender, RoutedEventArgs e)
    {
        // Without a power switch or a power chip the firmware cannot bring the device back by a key press
        if (_target.Metadata?.CanShutdown != true)
        {
            Tell(Loc("StrNcShutdownNotPossible"), Loc("StrNcActionShutdown"));
            return;
        }
        if (!Confirm("StrNcActionShutdown", Loc("StrNcConfirmShutdown"))) return;
        await RunDeviceActionAsync("shutdown", () => _target.ShutdownAsync(ActionDelaySeconds), "StrNcShutdownSent", closeAfter: true);
    }

    private async void DeviceFactoryConfig_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("StrNcActionFactoryConfig", Loc("StrNcConfirmFactoryConfig"))) return;
        await RunDeviceActionAsync("factory_reset_config", () => _target.FactoryResetConfigAsync(), "StrNcFactoryResetSent", closeAfter: true);
    }

    private async void DeviceFactoryDevice_Click(object sender, RoutedEventArgs e)
    {
        string numberLine = FirmwareCaps.AtLeast(_target.FirmwareVersion, 2, 8, 3)
            ? Loc("StrNcFactoryDeviceNumberMoves", "!" + _target.NodeNum.ToString("x8"))
            : Loc("StrNcFactoryDeviceNumberStays");
        if (!Confirm("StrNcActionFactoryDevice", Loc("StrNcConfirmFactoryDevice") + "\n\n" + numberLine)) return;
        // asked twice: nothing brings the key back
        if (!Confirm("StrNcActionFactoryDevice", Loc("StrNcConfirmFactoryDeviceAgain"))) return;
        await RunDeviceActionAsync("factory_reset_device", () => _target.FactoryResetDeviceAsync(), "StrNcFactoryResetSent", closeAfter: true);
    }
}
