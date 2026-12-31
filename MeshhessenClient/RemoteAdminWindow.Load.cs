using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using Theme = MeshhessenClient.Services.Theme;   // Meshtastic.Protobufs has a Theme too

namespace MeshhessenClient;

// Reading the sections. A section is "read" only when its answer came; a timeout or a refusal leaves the tab
// disabled with the reason and a button to try again, and the section is never written by a save.
public partial class RemoteAdminWindow
{
    private readonly record struct ReadOutcome(bool Ok, string? Reason = null, bool Unsupported = false);

    private ReadOutcome Failed<T>(RemoteRead<T> read) where T : class =>
        new(false, FailureText(read.Failure == RemoteFailure.None ? RemoteFailure.Timeout : read.Failure, read.Error, read.Detail));

    /// <summary>Reads one section again, whatever its state (used by the banner button, "reload tab" and tests).</summary>
    public Task ReloadSectionAsync(string section) => RunAsync(() => ReadSectionAsync(section));

    /// <summary>Reads one section and sets its state. Runs inside <see cref="RunAsync"/>.</summary>
    private async Task<bool> ReadSectionAsync(string section, bool keepStatus = false)
    {
        if (!_session.IsConnected || !_targetReached) return false;
        int generation = _session.Generation;
        SetState(section, SectionState.Reading);
        if (!keepStatus) SetStatus("StrRemoteAdminLoading", Theme.LedInfo);

        ReadOutcome outcome = section switch
        {
            RemoteSection.Owner => await ReadOwnerAsync(),
            RemoteSection.Device => await ReadConfigAsync(AdminMessage.Types.ConfigType.DeviceConfig,
                c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Device ? c.Device : null,
                d => { _read.Device = d; ApplyDeviceConfig(d); }),
            RemoteSection.Position => await ReadPositionAsync(generation),
            RemoteSection.Lora => await ReadConfigAsync(AdminMessage.Types.ConfigType.LoraConfig,
                c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Lora ? c.Lora : null,
                l => { _read.Lora = l; ApplyLoraConfig(l); }),
            RemoteSection.Bluetooth => await ReadConfigAsync(AdminMessage.Types.ConfigType.BluetoothConfig,
                c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Bluetooth ? c.Bluetooth : null,
                b => { _read.Bluetooth = b; ApplyBluetoothConfig(b); }),
            RemoteSection.Network => await ReadConfigAsync(AdminMessage.Types.ConfigType.NetworkConfig,
                c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Network ? c.Network : null,
                n => { _read.Network = n; ApplyNetworkConfig(n); }),
            RemoteSection.Display => await ReadConfigAsync(AdminMessage.Types.ConfigType.DisplayConfig,
                c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Display ? c.Display : null,
                d => { _read.Display = d; ApplyDisplayConfig(d); }),
            RemoteSection.Security => await ReadConfigAsync(AdminMessage.Types.ConfigType.SecurityConfig,
                c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Security ? c.Security : null,
                s => { _read.Security = s; ApplySecurityConfig(s); }),
            RemoteSection.Channels => await ReadChannelsAsync(),
            RemoteSection.MeshBeacon => await ReadMeshBeaconAsync(),
            _ => new ReadOutcome(false),
        };

        if (_closed) return false;
        if (generation != _session.Generation)
        {
            // the client's connection changed while we waited: what came (if anything) belongs to the old one
            if (_state[section] == SectionState.Reading) SetState(section, SectionState.Stale, "StrRa2BannerReconnect");
            return false;
        }

        if (outcome.Unsupported) SetState(section, SectionState.Unsupported);
        else if (outcome.Ok) SetState(section, SectionState.Read);
        else SetState(section, SectionState.Failed, outcome.Reason);

        if (!keepStatus)
        {
            if (outcome.Ok) SetIdleStatus();
            else SetStatusText(string.Format(Loc("StrRa2StatusReadFailed"), Loc(RemoteSection.LabelKey(section))), Theme.LedAlert);
        }
        return outcome.Ok;
    }

    /// <summary>Reads every section that is not read yet, one after the other. The first one that does not
    /// answer stops the run with a question: a path that swallowed one request will swallow the next nine as
    /// well, each with a full timeout.</summary>
    private async Task ReadAllAsync()
    {
        string[] order =
        {
            RemoteSection.Owner, RemoteSection.Device, RemoteSection.Position, RemoteSection.Lora,
            RemoteSection.Bluetooth, RemoteSection.Network, RemoteSection.Display, RemoteSection.Security,
            RemoteSection.Channels,
            RemoteSection.MeshBeacon,   // after the channels, so the offer-channel list is filled
        };
        for (int i = 0; i < order.Length; i++)
        {
            string section = order[i];
            if (_state[section] is SectionState.Read or SectionState.Unsupported) continue;
            string label = Loc(RemoteSection.LabelKey(section));
            SetStatusStep(label, i + 1, order.Length);
            bool ok = await ReadSectionAsync(section, keepStatus: true);
            if (_closed || !_session.IsConnected) { if (!_closed) SetIdleStatus(); return; }
            if (!ok)
            {
                string reason = _stateNote.GetValueOrDefault(section, "");
                SetStatusText(string.Format(Loc("StrRa2StatusReadFailed"), label), Theme.LedAlert);
                if (Ask(string.Format(Loc("StrRa2LoadAllStopped"), label, reason), MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
            }
            await Task.Delay(200);
        }

        int failed = _state.Values.Count(s => s == SectionState.Failed);
        if (failed > 0) SetStatusText(string.Format(Loc("StrRa2StatusSomeFailed"), failed), Theme.LedAlert);
        else SetIdleStatus();
    }

    // ===== The sections =====

    private async Task<ReadOutcome> ReadOwnerAsync()
    {
        var read = await _session.GetOwnerAsync();
        if (!read.Ok) return Failed(read);
        _read.Owner = read.Value;
        ApplyOwner(read.Value!);
        return new(true);
    }

    private async Task<ReadOutcome> ReadConfigAsync<T>(AdminMessage.Types.ConfigType type, Func<Config, T?> pick, Action<T> apply)
        where T : class
    {
        var read = await _session.GetConfigAsync(type);
        if (!read.Ok) return Failed(read);
        var section = pick(read.Value!);
        if (section == null) return new(false, Loc("StrRa2ReasonWrongAnswer"));
        apply(section);
        return new(true);
    }

    private async Task<ReadOutcome> ReadPositionAsync(int generation)
    {
        var outcome = await ReadConfigAsync(AdminMessage.Types.ConfigType.PositionConfig,
            c => c.PayloadVariantCase == Config.PayloadVariantOneofCase.Position ? c.Position : null,
            p => { _read.Position = p; ApplyPositionConfig(p); });
        if (!outcome.Ok) return outcome;

        // Same as Android: the coordinates come from the node's position in the node list, not from the
        // section. For a node with a fixed position that we have no position of yet, ask for one
        // (CLI: --request-position) and wait a little.
        bool missing = (_targetNode.Latitude is null or 0.0) && (_targetNode.Longitude is null or 0.0);
        if (missing && _read.Position?.FixedPosition == true)
        {
            try
            {
                await _session.Service.RequestNodeInfoAsync(_targetNode.NodeId, MeshtasticProtocolService.InfoRequestType.Position);
                var deadline = DateTime.UtcNow.AddMilliseconds(Math.Min(_session.RequestTimeoutMs, 15000));
                while (DateTime.UtcNow < deadline && generation == _session.Generation && !_closed)
                {
                    if (_targetNode.Latitude is double lat && _targetNode.Longitude is double lon && (lat != 0 || lon != 0))
                        break;
                    await Task.Delay(250);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RemoteAdmin] Position request failed: {ex.Message}");
            }
            if (_closed || generation != _session.Generation) return outcome;
            ApplyFixedCoordsFromNode();
        }
        return outcome;
    }

    private async Task<ReadOutcome> ReadMeshBeaconAsync()
    {
        // the module exists from firmware 2.8 on: no round trip to an older target
        if (!FirmwareCaps.AtLeast(_session.FirmwareVersion, 2, 8))
        {
            RaMbUnsupportedText.Visibility = Visibility.Visible;
            return new(true, Unsupported: true);
        }
        var read = await _session.GetModuleConfigAsync((AdminMessage.Types.ModuleConfigType)16);   // MESHBEACON
        if (!read.Ok) return Failed(read);
        if (read.Value!.PayloadVariantCase != ModuleConfig.PayloadVariantOneofCase.MeshBeacon)
            return new(false, Loc("StrRa2ReasonWrongAnswer"));
        _read.MeshBeacon = read.Value.MeshBeacon;
        ApplyMeshBeaconConfig(_read.MeshBeacon);
        return new(true);
    }

    /// <summary>All eight channels. Stops at the first one that does not answer; the rows after it show
    /// "not read" with their own button.</summary>
    private async Task<ReadOutcome> ReadChannelsAsync()
    {
        ChannelsPanel.Children.Clear();
        Array.Clear(_read.Channels);
        for (int i = 0; i < _read.Channels.Length; i++)
        {
            var outcome = await ReadChannelAsync(i);
            if (!outcome.Ok)
            {
                for (int rest = i + 1; rest < _read.Channels.Length; rest++) AddOrUpdateChannelRow(rest, null);
                return outcome;
            }
            if (i < _read.Channels.Length - 1) await Task.Delay(180);
        }
        return new(true);
    }

    /// <summary>One channel. The answer belongs to this request by its id, so a late answer for another
    /// channel can no longer land in this row.</summary>
    private async Task<ReadOutcome> ReadChannelAsync(int index)
    {
        var read = await _session.GetChannelAsync(index);
        if (!read.Ok)
        {
            _read.Channels[index] = null;
            AddOrUpdateChannelRow(index, null);
            return new(false, $"{string.Format(Loc("StrChannelNumbered"), index)}: {Failed(read).Reason}");
        }
        _read.Channels[index] = read.Value;
        AddOrUpdateChannelRow(index, read.Value);
        return new(true);
    }

    private async Task ReloadSingleChannelAsync(int index)
    {
        if (!_session.IsConnected || !_targetReached) return;
        int generation = _session.Generation;
        SetStatus("StrRemoteAdminLoading", Theme.LedInfo);
        var outcome = await ReadChannelAsync(index);
        if (_closed || generation != _session.Generation) return;
        if (_read.Channels.All(c => c != null)) SetState(RemoteSection.Channels, SectionState.Read);
        else if (!outcome.Ok) SetState(RemoteSection.Channels, SectionState.Failed, outcome.Reason);
        if (outcome.Ok) SetIdleStatus();
        else SetStatusText(string.Format(Loc("StrRa2StatusReadFailed"), Loc("StrRaTabChannels")), Theme.LedAlert);
    }

    // ===== Section to form =====

    private void ApplyOwner(User u)
    {
        OwnerShortName.Text = u.ShortName ?? "";
        OwnerLongName.Text  = u.LongName  ?? "";
        OwnerLicensed.IsChecked = u.IsLicensed;
    }

    private void ApplyDeviceConfig(DeviceConfig d)
    {
        SelectComboByTag(DeviceRoleCombo, (int)d.Role);
        DeviceNodeInfoInterval.Text = d.NodeInfoBroadcastSecs.ToString(CultureInfo.InvariantCulture);
    }

    private void ApplyPositionConfig(PositionConfig p)
    {
        SelectComboByTag(PosGpsMode, (int)p.GpsMode);
        EnsureBroadcastIntervalItems();
        SelectBroadcastIntervalSecs(p.PositionBroadcastSecs);
        PosBroadcastSmart.IsChecked = p.PositionBroadcastSmartEnabled;
        PosGpsUpdateInterval.Text = p.GpsUpdateInterval.ToString(CultureInfo.InvariantCulture);
        PosFixedEnabled.IsChecked = p.FixedPosition;
        // Android: lat/lon/alt come from the NodeDB entry for this node, not from PositionConfig.
        ApplyFixedCoordsFromNode();
    }

    /// <summary>Shows the node's coordinates as we know them and remembers what is shown: a save writes a
    /// fixed position only when these three fields were changed.</summary>
    private void ApplyFixedCoordsFromNode()
    {
        if (_targetNode.Latitude is double lat && _targetNode.Longitude is double lon && (lat != 0 || lon != 0))
        {
            // Proto stores 1e-7° → up to 7 decimal places (matches Android UI).
            PosFixedLat.Text = lat.ToString("0.#######", CultureInfo.InvariantCulture);
            PosFixedLon.Text = lon.ToString("0.#######", CultureInfo.InvariantCulture);
            PosFixedAlt.Text = (_targetNode.Altitude ?? 0).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            PosFixedLat.Text = "";
            PosFixedLon.Text = "";
            PosFixedAlt.Text = "";
        }
        _read.FixedLatitude = PosFixedLat.Text;
        _read.FixedLongitude = PosFixedLon.Text;
        _read.FixedAltitude = PosFixedAlt.Text;
    }

    private void ApplyLoraConfig(LoRaConfig l)
    {
        SelectComboByTag(LoraRegionCombo, (int)l.Region);
        SelectComboByTag(LoraPresetCombo, (int)l.ModemPreset);
        LoraHopLimit.Text  = l.HopLimit.ToString(CultureInfo.InvariantCulture);
        LoraTxPower.Text   = l.TxPower.ToString(CultureInfo.InvariantCulture);
        LoraTxEnabled.IsChecked = l.TxEnabled;
    }

    private void ApplyBluetoothConfig(BluetoothConfig b)
    {
        BtEnabled.IsChecked = b.Enabled;
        SelectComboByTag(BtModeCombo, (int)b.Mode);
        BtPin.Text = b.FixedPin.ToString(CultureInfo.InvariantCulture);
    }

    private void ApplyNetworkConfig(NetworkConfig n)
    {
        WifiEnabled.IsChecked  = n.WifiEnabled;
        WifiSsid.Text          = n.WifiSsid ?? "";
        WifiPsk.Password       = n.WifiPsk  ?? "";
        EthEnabled.IsChecked   = n.EthEnabled;
        NtpServer.Text         = n.NtpServer ?? "";
    }

    private void ApplyDisplayConfig(DisplayConfig d)
    {
        DisplayTimeout.Text  = d.ScreenOnSecs.ToString(CultureInfo.InvariantCulture);
        DisplayFlipScreen.IsChecked = d.FlipScreen;
        SelectComboByTag(DisplayUnitsCombo, (int)d.Units);
        SelectComboByTag(OledTypeCombo, (int)d.Oled);
    }

    private void ApplySecurityConfig(SecurityConfig s)
    {
        // keys as Base64, the form the Meshtastic apps show
        SecPublicKey.Text = s.PublicKey != null && s.PublicKey.Length > 0
            ? Convert.ToBase64String(s.PublicKey.ToByteArray())
            : string.Empty;

        var keys = s.AdminKey.ToList();
        SecAdminKey1.Text = keys.Count > 0 ? Convert.ToBase64String(keys[0].ToByteArray()) : string.Empty;
        SecAdminKey2.Text = keys.Count > 1 ? Convert.ToBase64String(keys[1].ToByteArray()) : string.Empty;
        SecAdminKey3.Text = keys.Count > 2 ? Convert.ToBase64String(keys[2].ToByteArray()) : string.Empty;

        SecAdminChannelEnabled.IsChecked = s.AdminChannelEnabled;
        SecIsManaged.IsChecked           = s.IsManaged;
        SecSerialEnabled.IsChecked       = s.SerialEnabled;
        SecDebugLogEnabled.IsChecked     = s.DebugLogApiEnabled;
        SelectComboByTag(SecSignaturePolicyCombo, (int)s.PacketSignaturePolicy);
    }

    private void ApplyMeshBeaconConfig(MeshBeaconConfig c)
    {
        RaMbUnsupportedText.Visibility = Visibility.Collapsed;
        RaMbListen.IsChecked      = (c.Flags & 1) != 0;
        RaMbBroadcast.IsChecked   = (c.Flags & 2) != 0;
        RaMbLegacySplit.IsChecked = (c.Flags & 4) != 0;
        RaMbMessage.Text  = c.BroadcastMessage ?? "";
        // the value as the node holds it: 0 is its default, and an unchanged field writes nothing
        RaMbInterval.Text = c.BroadcastIntervalSecs.ToString(CultureInfo.InvariantCulture);
        RaMbOfferSlot.Text = c.HasBroadcastOfferFrequencySlot
            ? c.BroadcastOfferFrequencySlot.ToString(CultureInfo.InvariantCulture) : string.Empty;
        SelectComboByTag(RaMbOfferPresetCombo, c.HasBroadcastOfferPreset ? (int)c.BroadcastOfferPreset : -1);

        // Offer channel: "unchanged" keeps whatever is set (channels tab may not be
        // loaded); explicit picks come from the remote channel table once loaded.
        RaMbOfferChannelCombo.Items.Clear();
        string current = string.IsNullOrEmpty(c.BroadcastOfferChannel?.Name)
            ? Loc("StrNcMbOfferChannelNone")
            : c.BroadcastOfferChannel!.Name;
        RaMbOfferChannelCombo.Items.Add(new ComboBoxItem
        {
            Content = string.Format(Loc("StrRaMbOfferUnchanged"), current), Tag = -2
        });
        RaMbOfferChannelCombo.Items.Add(new ComboBoxItem { Content = Loc("StrNcMbOfferChannelNone"), Tag = -1 });
        for (int i = 0; i < 8; i++)
        {
            var ch = _read.Channels[i];
            if (ch == null || ch.Role == ChannelRole.Disabled) continue;
            var name = string.IsNullOrEmpty(ch.Settings?.Name) ? string.Format(Loc("StrChannelNumbered"), i) : ch.Settings!.Name;
            RaMbOfferChannelCombo.Items.Add(new ComboBoxItem { Content = $"{i}: {name}", Tag = i });
        }
        RaMbOfferChannelCombo.SelectedIndex = 0;
    }

    private void PopulateFavoriteNodeCombo()
    {
        FavoriteNodeCombo.Items.Clear();
        var nodes = _session.Service.GetKnownNodes()
            .Where(kv => kv.Key != _targetNode.NodeId)
            .OrderBy(kv => kv.Value.Name);
        foreach (var kv in nodes)
            FavoriteNodeCombo.Items.Add(new ComboBoxItem
            {
                Tag     = kv.Key,
                Content = $"{kv.Value.Name}  (!{kv.Key:x8})"
            });
        if (FavoriteNodeCombo.Items.Count > 0)
            FavoriteNodeCombo.SelectedIndex = 0;
    }

    private void AddOrUpdateChannelRow(int index, Channel? ch)
    {
        // Remove old row for this index if present
        var old = ChannelsPanel.Children.OfType<Border>()
            .FirstOrDefault(b => b.Tag is int t && t == index);
        if (old != null) ChannelsPanel.Children.Remove(old);

        var border = new Border
        {
            Tag = index,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 6, 0, 6),
            Margin  = new Thickness(0, 0, 0, 2)
        };
        border.SetResourceReference(Border.BorderBrushProperty, Theme.Border);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });

        void AddCell(int col, string text, bool bold = false, string? fgKey = null)
        {
            var tb = new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            };
            if (fgKey != null) tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            Grid.SetColumn(tb, col);
            grid.Children.Add(tb);
        }

        if (ch == null)
        {
            AddCell(0, index.ToString(), true, Theme.Alert);
            AddCell(1, "—", fgKey: Theme.Alert);
            AddCell(2, Loc("StrRemoteAdminChannelFailed"), fgKey: Theme.Alert);
            AddCell(3, "", fgKey: Theme.Alert);
        }
        else
        {
            var name = ch.Settings?.Name ?? "";
            var psk  = ch.Settings?.Psk != null ? Convert.ToBase64String(ch.Settings.Psk.ToByteArray()) : "";
            var role = ch.Role.ToString();
            AddCell(0, index.ToString(), true);
            AddCell(1, role);
            AddCell(2, name);
            AddCell(3, psk.Length > 0 ? $"PSK: {psk[..Math.Min(16, psk.Length)]}…" : Loc("StrRaNoPsk"));
        }

        // Per-channel reload button
        var reloadBtn = new Button
        {
            Content = "⟳",
            Width = 24,
            Height = 22,
            FontSize = 13,
            Padding = new Thickness(0),
            ToolTip = Loc("StrRemoteAdminChannelReload"),
            Tag = index,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        reloadBtn.Click += async (_, _) => await RunAsync(() => ReloadSingleChannelAsync(index));
        Grid.SetColumn(reloadBtn, 4);
        grid.Children.Add(reloadBtn);

        border.Child = grid;

        // Insert at correct position (by index order)
        int insertPos = ChannelsPanel.Children.Count;
        for (int i = 0; i < ChannelsPanel.Children.Count; i++)
        {
            if (ChannelsPanel.Children[i] is Border b && b.Tag is int t && t > index)
            {
                insertPos = i;
                break;
            }
        }
        ChannelsPanel.Children.Insert(insertPos, border);
    }

    /// <summary>Populate 3–24 h choices (Tag = seconds). Keeps a one-off item if the node
    /// already has a non-hour value so we don't silently rewrite it on save.</summary>
    private void EnsureBroadcastIntervalItems()
    {
        if (PosBroadcastInterval.Items.Count > 0) return;
        for (int h = 3; h <= 24; h++)
        {
            PosBroadcastInterval.Items.Add(new ComboBoxItem
            {
                Tag = (h * 3600).ToString(),
                Content = string.Format(Loc("StrRaPosBroadcastIntervalHours"), h)
            });
        }
    }

    private void SelectBroadcastIntervalSecs(uint secs)
    {
        EnsureBroadcastIntervalItems();

        // Drop any previous "current custom" entry (not a clean 3–24 h option).
        for (int i = PosBroadcastInterval.Items.Count - 1; i >= 0; i--)
        {
            if (PosBroadcastInterval.Items[i] is ComboBoxItem { Tag: string ts } &&
                long.TryParse(ts, out long tagSecs) &&
                (tagSecs < 3 * 3600 || tagSecs > 24 * 3600 || tagSecs % 3600 != 0))
            {
                PosBroadcastInterval.Items.RemoveAt(i);
            }
        }

        foreach (ComboBoxItem item in PosBroadcastInterval.Items)
        {
            if (item.Tag is string ts && long.TryParse(ts, out long tagSecs) && tagSecs == secs)
            {
                PosBroadcastInterval.SelectedItem = item;
                return;
            }
        }

        // Non-standard value from the node — keep it selectable until the user picks hours.
        var custom = new ComboBoxItem
        {
            Tag = secs.ToString(),
            Content = string.Format(Loc("StrRaPosBroadcastIntervalCustom"), secs)
        };
        PosBroadcastInterval.Items.Insert(0, custom);
        PosBroadcastInterval.SelectedItem = custom;
    }
}
