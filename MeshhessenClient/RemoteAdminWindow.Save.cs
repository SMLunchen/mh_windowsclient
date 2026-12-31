using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;
using Theme = MeshhessenClient.Services.Theme;   // Meshtastic.Protobufs has a Theme too

namespace MeshhessenClient;

// Saving. RemoteAdminPlan decides what is written (complete sections that differ from what was read, nothing
// else); this part asks the questions, sends through the session and says what the target answered.
public partial class RemoteAdminWindow
{
    private async void SaveButton_Click(object sender, RoutedEventArgs e) => await RunAsync(SaveCoreAsync);

    /// <summary>What the Save button does.</summary>
    public Task SaveNowAsync() => RunAsync(SaveCoreAsync);

    /// <summary>The tabs as plain values; a section that is not read gives no form and is never written.</summary>
    private RemoteAdminForms ReadForms()
    {
        bool Is(string section) => _state[section] == SectionState.Read;
        return new RemoteAdminForms
        {
            Owner = Is(RemoteSection.Owner)
                ? new OwnerForm(OwnerShortName.Text, OwnerLongName.Text, OwnerLicensed.IsChecked == true) : null,
            Device = Is(RemoteSection.Device)
                ? new DeviceForm(GetComboTag(DeviceRoleCombo), DeviceNodeInfoInterval.Text) : null,
            Position = Is(RemoteSection.Position)
                ? new PositionForm(GetComboTag(PosGpsMode), GetComboTag(PosBroadcastInterval), PosBroadcastSmart.IsChecked == true,
                    PosGpsUpdateInterval.Text, PosFixedEnabled.IsChecked == true, PosFixedLat.Text, PosFixedLon.Text, PosFixedAlt.Text)
                : null,
            Lora = Is(RemoteSection.Lora)
                ? new LoraForm(GetComboTag(LoraRegionCombo), GetComboTag(LoraPresetCombo), LoraHopLimit.Text, LoraTxPower.Text,
                    LoraTxEnabled.IsChecked == true)
                : null,
            Bluetooth = Is(RemoteSection.Bluetooth)
                ? new BluetoothForm(BtEnabled.IsChecked == true, GetComboTag(BtModeCombo), BtPin.Text) : null,
            Network = Is(RemoteSection.Network)
                ? new NetworkForm(WifiEnabled.IsChecked == true, WifiSsid.Text, WifiPsk.Password, EthEnabled.IsChecked == true, NtpServer.Text)
                : null,
            Display = Is(RemoteSection.Display)
                ? new DisplayForm(DisplayTimeout.Text, DisplayFlipScreen.IsChecked == true, GetComboTag(DisplayUnitsCombo),
                    GetComboTag(OledTypeCombo))
                : null,
            Security = Is(RemoteSection.Security)
                ? new SecurityForm(SecAdminKey1.Text, SecAdminKey2.Text, SecAdminKey3.Text,
                    SecAdminChannelEnabled.IsChecked == true, SecIsManaged.IsChecked == true, SecSerialEnabled.IsChecked == true,
                    SecDebugLogEnabled.IsChecked == true, GetComboTag(SecSignaturePolicyCombo))
                : null,
            MeshBeacon = Is(RemoteSection.MeshBeacon)
                ? new MeshBeaconForm(RaMbListen.IsChecked == true, RaMbBroadcast.IsChecked == true, RaMbLegacySplit.IsChecked == true,
                    RaMbMessage.Text, RaMbInterval.Text,
                    RaMbOfferChannelCombo.SelectedItem is ComboBoxItem { Tag: int offer } ? offer : -2,
                    GetComboTag(RaMbOfferPresetCombo), RaMbOfferSlot.Text)
                : null,
        };
    }

    private byte[]? OwnPublicKey()
    {
        try { return _session.Service.GetOwnPublicKey(); }
        catch { return null; }
    }

    private string Names(IEnumerable<string> sections) =>
        string.Join(", ", sections.Select(s => Loc(RemoteSection.LabelKey(s))));

    private string ErrorText(RemoteFieldError error) =>
        string.Format(Loc(error.MessageKey), error.Args.Select(a => a is LocKey key ? Loc(key.Key) : a).ToArray());

    /// <summary>The lines every save ends with: what was written, what was left alone because it is the same
    /// as on the node, and what was left alone because it was never read.</summary>
    private string Summary(IEnumerable<string> written, RemoteAdminPlanResult plan, List<string> notRead)
    {
        var lines = new List<string>();
        var done = written.ToList();
        if (done.Count > 0) lines.Add(string.Format(Loc("StrRa2SumWritten"), Names(done)));
        if (plan.Unchanged.Count > 0) lines.Add(string.Format(Loc("StrRa2SumUnchanged"), Names(plan.Unchanged)));
        if (notRead.Count > 0) lines.Add(string.Format(Loc("StrRa2SumNotRead"), Names(notRead)));
        return string.Join("\n", lines);
    }

    private string RebootLine(RemoteAdminPlanResult plan) => Loc(plan.Reboot switch
    {
        RemoteReboot.Always => "StrRa2RebootAlways",
        RemoteReboot.Maybe => "StrRa2RebootMaybe",
        _ => "StrRa2RebootNever",
    });

    private static string SectionOf(RemoteWrite write) =>
        RemoteSection.All.FirstOrDefault(s => RemoteSection.LabelKey(s) == write.Label) ?? write.Label;

    private async Task SaveCoreAsync()
    {
        var plan = RemoteAdminPlan.Build(_read, ReadForms(), _session.FirmwareVersion, OwnPublicKey());
        var notRead = plan.NotRead.Where(s => _state[s] != SectionState.Unsupported).ToList();

        if (plan.Error is { } error)
        {
            // an input that cannot be written as shown stops the save before anything is sent
            int tab = Array.IndexOf(TabSections, error.Section);
            if (tab >= 0) MainTabs.SelectedIndex = tab;
            Tell(ErrorText(error) + "\n\n" + Loc("StrRa2NothingSent"), MessageBoxImage.Warning);
            return;
        }
        if (plan.Writes.Count == 0)
        {
            // no begin, no commit: a commit would make the target save and restart for nothing
            SetStatus("StrRa2StatusNothingChanged", Theme.LedOk);
            Tell((Loc("StrRa2NothingChanged") + "\n\n" + Summary(Array.Empty<string>(), plan, notRead)).TrimEnd());
            return;
        }

        // A change that can end our access has to be the only one: once the target has taken it, it no
        // longer accepts the commit that would save the others.
        if (plan.MustGoAlone && plan.Changed.Count > 1)
        {
            Tell(Loc(plan.EnablesLicensed ? "StrRa2AloneLicensed" : "StrRa2AloneAdminKey"), MessageBoxImage.Warning);
            return;
        }
        if (plan.EnablesLicensed && Ask(Loc("StrRa2AskLicensed"), MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (plan.RemovesOwnAdminKey)
        {
            if (Ask(Loc("StrRa2AskRemoveOwnKey"), MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        }
        else if (plan.RemovesAdminKey && OwnPublicKey() == null)
        {
            if (Ask(Loc("StrRa2AskRemoveKey"), MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        }

        SetStatus("StrRemoteAdminSaving", Theme.LedWarn);
        if (plan.UsesTransaction)
            ReportBatch(plan, await _session.SaveAsync(plan.Writes), notRead);
        else
            ReportSingle(plan, await _session.SendActionAsync(plan.Writes[0].Message,
                maxPasskeyAge: MeshtasticProtocolService.RemoteSessionMaxAgeForSave), notRead);
    }

    /// <summary>What the node holds after a write is not what the form shows: the firmware corrects values,
    /// and a new role or licensed operation changes other sections too. Whatever was sent is read again
    /// before it can be edited or saved once more.</summary>
    private void AfterWrite(RemoteAdminPlanResult plan, Func<string, bool> sent)
    {
        if (plan.RoleChanged && sent(RemoteSection.Device))
        {
            MarkStale(RemoteSection.Owner, "StrRa2BannerSideEffect");
            MarkStale(RemoteSection.Position, "StrRa2BannerSideEffect");
        }
        if (plan.EnablesLicensed && sent(RemoteSection.Owner))
        {
            MarkStale(RemoteSection.Security, "StrRa2BannerSideEffect");
            MarkStale(RemoteSection.Channels, "StrRa2BannerSideEffect");
        }
        if (plan.NewFixedPosition is { } fix && sent(RemoteSection.Position))
        {
            // as the Android app does after set_fixed_position
            _targetNode.Latitude = fix.Latitude;
            _targetNode.Longitude = fix.Longitude;
            _targetNode.Altitude = fix.Altitude;
        }
        foreach (var section in plan.Changed.Where(sent))
            MarkStale(section, "StrRa2BannerWritten");
        // the settings window on the same session shows these sections too
        if (plan.Changed.Any(sent)) _session.NotifyWritten(this);
    }

    private string Appendix(RemoteAdminPlanResult plan, IEnumerable<string> written, List<string> notRead, bool applied)
    {
        string text = "\n\n" + Summary(written, plan, notRead);
        if (applied)
        {
            text += "\n\n" + RebootLine(plan);
            // an ACK from firmware before 2.8.3 only proves arrival: it acknowledged refused writes as well
            if (!FirmwareCaps.NaksRefusedAdminWrites(_session.FirmwareVersion))
                text += "\n\n" + Loc("StrRaSaveLegacyNote");
        }
        return text.TrimEnd();
    }

    /// <summary>One section went out on its own, the way the Android app writes a page.</summary>
    private void ReportSingle(RemoteAdminPlanResult plan, RemoteWriteResult result, List<string> notRead)
    {
        if (_closed) return;
        var write = plan.Writes[0];
        string label = Loc(write.Label);
        var none = Array.Empty<string>();
        switch (result.State)
        {
            case RemoteWriteState.Acknowledged:
                AfterWrite(plan, _ => true);
                SetStatus("StrRemoteAdminSaved", Theme.LedOk);
                Tell(Loc("StrRaSaveConfirmedMsg") + Appendix(plan, plan.Changed, notRead, applied: true));
                break;
            case RemoteWriteState.NoAnswer:
                AfterWrite(plan, _ => true);
                SetStatus("StrRaSaveUnconfirmed", Theme.LedWarn);
                Tell(string.Format(Loc("StrRaSaveUnconfirmedMsg"), label) +
                     (plan.RadioChanged ? "\n\n" + Loc("StrRa2RadioChangedNote") : "") +
                     Appendix(plan, none, notRead, applied: false), MessageBoxImage.Warning);
                break;
            case RemoteWriteState.Refused:
                SetStatus("StrRemoteAdminRejected", Theme.LedAlert);
                Tell(string.Format(Loc("StrRaWriteRefused"), label, RefusalText(result.Error)) + "\n\n" + Loc("StrRa2NothingWritten") +
                     Appendix(plan, none, notRead, applied: false), MessageBoxImage.Warning);
                break;
            default:
                ReportNotSent(result);
                break;
        }
    }

    /// <summary>A write that never left: no passkey, no connection, or our own node did not take the packet.</summary>
    private void ReportNotSent(RemoteWriteResult result)
    {
        if (_closed) return;
        switch (result.State)
        {
            case RemoteWriteState.NoSession:
                SetStatus("StrRa2StatusNotSent", Theme.LedAlert);
                Tell(string.Format(Loc("StrRa2NoSession"),
                    FailureText(result.Session.Failure, result.Session.Error, result.Session.Detail)) + "\n\n" + Loc("StrRa2NothingWritten"),
                    MessageBoxImage.Warning);
                break;
            case RemoteWriteState.NotConnected:
                SetIdleStatus();
                Tell(Loc("StrRa2ReasonNotConnected") + "\n\n" + Loc("StrRa2NothingWritten"), MessageBoxImage.Warning);
                break;
            default:
                SetStatus("StrRemoteAdminError", Theme.LedAlert);
                Tell($"{Loc("StrRa2ErrOperation")}\n{result.Detail}", MessageBoxImage.Error);
                break;
        }
    }

    /// <summary>Several sections went out inside begin/commit: say what the target did with each of them.</summary>
    private void ReportBatch(RemoteAdminPlanResult plan, RemoteSaveResult result, List<string> notRead)
    {
        if (_closed) return;
        var none = Array.Empty<string>();
        switch (result.Stage)
        {
            case RemoteSaveStage.NotConnected:
            case RemoteSaveStage.SessionFailed:
                ReportNotSent(result.Begin.State == RemoteWriteState.None ? new RemoteWriteResult(RemoteWriteState.NotConnected) : result.Begin);
                return;
            case RemoteSaveStage.BeginRefused:
                SetStatus("StrRemoteAdminRejected", Theme.LedAlert);
                Tell(string.Format(Loc("StrRaWriteRefused"), Loc("StrRaWriteBegin"), RefusalText(result.Begin.Error)) +
                     "\n\n" + Loc("StrRa2NothingWritten"), MessageBoxImage.Warning);
                return;
            case RemoteSaveStage.BeginUnanswered:
                SetStatus("StrRaSaveUnconfirmed", Theme.LedWarn);
                Tell(Loc("StrRa2BeginUnanswered") + "\n\n" + Loc("StrRa2NothingWritten"), MessageBoxImage.Warning);
                return;
        }

        // from here on packets with settings went out
        var sentSections = result.Writes.Select(w => SectionOf(w.Write)).Distinct().ToList();
        var refusedSections = result.Writes.Where(w => w.Result.State == RemoteWriteState.Refused)
            .Select(w => SectionOf(w.Write)).ToHashSet();
        AfterWrite(plan, s => sentSections.Contains(s) && !refusedSections.Contains(s));

        if (result.Stage is RemoteSaveStage.Interrupted or RemoteSaveStage.SendFailed)
        {
            SetStatus("StrRemoteAdminError", Theme.LedAlert);
            Tell(string.Format(Loc("StrRa2SaveInterrupted"), sentSections.Count > 0 ? Names(sentSections) : "–") +
                 (string.IsNullOrEmpty(result.Detail) ? "" : "\n" + result.Detail), MessageBoxImage.Warning);
            return;
        }

        var parts = result.Writes.Select(w => (Label: Loc(w.Write.Label), w.Result))
            .Append((Label: Loc("StrRaWriteCommit"), Result: result.Commit)).ToList();
        var refused = parts.Where(p => p.Result.State == RemoteWriteState.Refused)
            .Select(p => $"• {p.Label}: {RefusalText(p.Result.Error)}").Distinct().ToList();
        var silent = parts.Where(p => p.Result.State != RemoteWriteState.Refused && !p.Result.IsAcknowledged)
            .Select(p => p.Label).Distinct().ToList();
        var written = sentSections.Where(s => !refusedSections.Contains(s)).ToList();

        if (refused.Count > 0)
        {
            SetStatus("StrRemoteAdminRejected", Theme.LedAlert);
            Tell(string.Format(Loc("StrRaSaveRefused"), string.Join("\n", refused)) +
                 Appendix(plan, written, notRead, applied: false), MessageBoxImage.Warning);
        }
        else if (silent.Count > 0)
        {
            SetStatus("StrRaSaveUnconfirmed", Theme.LedWarn);
            Tell(string.Format(Loc("StrRaSaveUnconfirmedMsg"), string.Join(", ", silent)) +
                 (plan.RadioChanged ? "\n\n" + Loc("StrRa2RadioChangedNote") : "") +
                 Appendix(plan, written, notRead, applied: false), MessageBoxImage.Warning);
        }
        else
        {
            SetStatus("StrRemoteAdminSaved", Theme.LedOk);
            Tell(Loc("StrRaSaveConfirmedMsg") + Appendix(plan, written, notRead, applied: true));
        }
    }
}
