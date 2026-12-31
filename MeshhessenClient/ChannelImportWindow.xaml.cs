using System.Text;
using System.Windows;
using System.Windows.Controls;
using Meshtastic.Protobufs;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using ThemeKeys = MeshhessenClient.Services.Theme;

namespace MeshhessenClient;

/// <summary>
/// Takes a channel link (pasted, or read from a QR code in a picture file), shows what it holds and what
/// would be written, and hands the plan back. Nothing is written here: the caller applies
/// <see cref="Plan"/> and <see cref="LoraToWrite"/> after the dialog closed with OK.
/// </summary>
public partial class ChannelImportWindow : Window
{
    private readonly IReadOnlyList<Channel> _current;
    private readonly LoRaConfig? _currentLora;
    private readonly List<(CheckBox Box, TextBlock Note, ChannelSettings Settings)> _rows = new();
    private ChannelSetUrl.Parsed? _parsed;
    private bool _building;

    /// <summary>What to write; set when the dialog closed with OK.</summary>
    public ChannelSetPlan.Result? Plan { get; private set; }
    /// <summary>The LoRa config to write with it, or null when LoRa stays untouched.</summary>
    public LoRaConfig? LoraToWrite { get; private set; }
    public bool IsReplace => ReplaceRadio.IsChecked == true;

    private static string Loc(string key) => Application.Current?.TryFindResource(key) as string ?? key;

    public ChannelImportWindow(IReadOnlyList<Channel> current, LoRaConfig? currentLora, string? link = null)
    {
        InitializeComponent();
        _current = current;
        _currentLora = currentLora;
        if (!string.IsNullOrWhiteSpace(link)) LinkTextBox.Text = link;
    }

    private void Link_TextChanged(object sender, TextChangedEventArgs e) => ReadLink();

    private void FromPicture_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = Loc("StrMwImportPictureFilter") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|*.*|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            string? text = QrCodeImage.DecodeFile(dialog.FileName);
            if (text == null)
            {
                MessageBox.Show(this, Loc("StrMwImportNoQr"), Loc("StrMwImportTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            LinkTextBox.Text = text;
        }
        catch (Exception ex)
        {
            Logger.Warn($"[Channels] Picture could not be read: {ex.Message}");
            MessageBox.Show(this, string.Format(Loc("StrMwImportPictureError"), ex.Message), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ReadLink()
    {
        var error = ChannelSetUrl.TryParse(LinkTextBox.Text, out _parsed);
        if (error != ChannelSetUrl.Error.None || _parsed == null)
        {
            _parsed = null;
            PreviewPanel.Visibility = Visibility.Collapsed;
            ApplyButton.IsEnabled = false;
            LinkStatusText.Text = Loc(error switch
            {
                ChannelSetUrl.Error.Empty => "StrMwImportEmpty",
                ChannelSetUrl.Error.NotAChannelLink => "StrMwImportNotALink",
                ChannelSetUrl.Error.NoChannels => "StrMwImportNoChannels",
                _ => "StrMwImportDamaged",
            });
            LinkStatusText.SetResourceReference(TextBlock.ForegroundProperty,
                error == ChannelSetUrl.Error.Empty ? ThemeKeys.TextMuted : ThemeKeys.Alert);
            return;
        }

        _building = true;
        LinkStatusText.Text = string.Format(Loc(_parsed.Add ? "StrMwImportReadAdd" : "StrMwImportRead"), _parsed.Set.Settings.Count);
        LinkStatusText.SetResourceReference(TextBlock.ForegroundProperty, ThemeKeys.Ok);

        _rows.Clear();
        ChannelRows.Children.Clear();
        for (int i = 0; i < _parsed.Set.Settings.Count; i++)
        {
            var settings = _parsed.Set.Settings[i];
            var box = new CheckBox { IsChecked = true, Content = DescribeChannel(settings, first: i == 0), Margin = new Thickness(0, 1, 0, 0) };
            box.Checked += Mode_Changed;
            box.Unchecked += Mode_Changed;
            var note = new TextBlock { Margin = new Thickness(28, 0, 0, 4), FontSize = 11, TextWrapping = TextWrapping.Wrap };
            note.SetResourceReference(TextBlock.ForegroundProperty, ThemeKeys.TextMuted);
            _rows.Add((box, note, settings));
            ChannelRows.Children.Add(box);
            ChannelRows.Children.Add(note);
        }

        var lora = _parsed.Set.LoraConfig;
        LoraText.Text = lora == null ? Loc("StrMwImportNoLora") : DescribeLora(lora);
        ReplaceLoraCheckBox.IsEnabled = lora != null;
        ReplaceLoraCheckBox.IsChecked = false;

        // An "add" link only appends. A full link is meant to be taken over, as in the Android app.
        ReplaceRadio.IsEnabled = !_parsed.Add;
        if (_parsed.Add || lora == null) AddRadio.IsChecked = true; else ReplaceRadio.IsChecked = true;

        PreviewPanel.Visibility = Visibility.Visible;
        _building = false;
        UpdatePlan();
    }

    private string DescribeChannel(ChannelSettings settings, bool first)
    {
        string name = string.IsNullOrEmpty(settings.Name) ? Loc("StrMwImportUnnamed") : settings.Name;
        var parts = new List<string> { name, KeyText(settings, first) };
        if (settings.UplinkEnabled) parts.Add(Loc("StrMwChUplink"));
        if (settings.DownlinkEnabled) parts.Add(Loc("StrMwChDownlink"));
        uint precision = settings.ModuleSettings?.PositionPrecision ?? 0;
        if (precision > 0)
        {
            string radius = ChannelInfo.PrecisionText(precision, System.Globalization.CultureInfo.CurrentCulture);
            parts.Add(string.Format(Loc("StrMwImportPosition"), radius.Length > 0 ? radius : Loc("StrMwImportPositionExact")));
        }
        return string.Join(" · ", parts);
    }

    /// <summary>The kind of key in words. The key itself is never shown.</summary>
    private static string KeyText(ChannelSettings settings, bool first)
    {
        byte[] psk = settings.Psk.ToByteArray();
        if (psk.Length == 0 && !first) return Loc("StrMwKeyKindPrimary");
        return Loc(ChannelInfo.ClassifyKey(Convert.ToBase64String(psk)) switch
        {
            ChannelKeyKind.None => "StrMwKeyKindNone",
            ChannelKeyKind.Default => "StrMwKeyKindDefault",
            ChannelKeyKind.Aes128 => "StrMwKeyKindAes128",
            ChannelKeyKind.Aes256 => "StrMwKeyKindAes256",
            _ => "StrMwKeyKindOther",
        });
    }

    internal static string DescribeLora(LoRaConfig lora)
    {
        var parts = new List<string> { $"{Loc("StrMwLoraRegion")}: {lora.Region}" };
        parts.Add(lora.UsePreset
            ? $"{Loc("StrMwLoraPreset")}: {lora.ModemPreset}"
            : string.Format(Loc("StrMwLoraCustom"), lora.Bandwidth, lora.SpreadFactor, lora.CodingRate));
        parts.Add($"{Loc("StrMwLoraHops")}: {lora.HopLimit}");
        parts.Add($"{Loc("StrMwLoraTx")}: {Loc(lora.TxEnabled ? "StrMwOn" : "StrMwOff")}");
        if (lora.ChannelNum != 0) parts.Add($"{Loc("StrMwLoraSlot")}: {lora.ChannelNum}");
        if (lora.OverrideFrequency != 0)
            parts.Add($"{Loc("StrMwLoraFrequency")}: {lora.OverrideFrequency.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture)} MHz");
        return string.Join(" · ", parts);
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_building && _parsed != null) UpdatePlan();
    }

    private string NameOf(ChannelSettings? settings, LoRaConfig? lora) => ChannelEdit.EffectiveName(settings?.Name, lora);

    private void UpdatePlan()
    {
        if (_parsed == null) return;
        bool replace = IsReplace;
        ReplaceLoraCheckBox.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        bool writeLora = replace && ReplaceLoraCheckBox.IsChecked == true && _parsed.Set.LoraConfig != null;
        var chosen = _rows.Where(r => r.Box.IsChecked == true).Select(r => r.Settings).ToList();
        var incomingLora = writeLora ? _parsed.Set.LoraConfig : null;

        var plan = replace
            ? ChannelSetPlan.Replace(_current, chosen, _currentLora, incomingLora)
            : ChannelSetPlan.Add(_current, chosen, _currentLora);
        Plan = plan;
        LoraToWrite = writeLora ? ChannelSetPlan.LoraForReplace(_parsed.Set.LoraConfig!, _currentLora) : null;

        foreach (var row in _rows)
        {
            var skip = plan.Skipped.FirstOrDefault(s => ReferenceEquals(s.Settings, row.Settings));
            row.Note.Text = skip == null ? string.Empty : Loc(skip.Reason switch
            {
                ChannelSetPlan.SkipReason.AlreadyOnDevice => "StrMwSkipOnDevice",
                ChannelSetPlan.SkipReason.DuplicateInLink => "StrMwSkipDuplicate",
                ChannelSetPlan.SkipReason.Placeholder => "StrMwSkipPlaceholder",
                ChannelSetPlan.SkipReason.NameTooLong => "StrMwSkipNameTooLong",
                ChannelSetPlan.SkipReason.BadKeyLength => "StrMwSkipBadKey",
                _ => "StrMwSkipNoSlot",
            });
            row.Note.Visibility = skip == null ? Visibility.Collapsed : Visibility.Visible;
        }

        var text = new StringBuilder();
        var nameLora = incomingLora ?? _currentLora;
        if (plan.Refusal != ChannelSetPlan.Refusal.None)
        {
            text.Append(Loc(plan.Refusal switch
            {
                ChannelSetPlan.Refusal.NoChannels => "StrMwPlanNoChannels",
                ChannelSetPlan.Refusal.TooManyChannels => "StrMwPlanTooMany",
                ChannelSetPlan.Refusal.NameTooLong => "StrMwPlanNameTooLong",
                _ => "StrMwPlanBadKey",
            }));
        }
        else if (!replace)
        {
            if (plan.Writes.Count == 0)
                text.Append(Loc("StrMwPlanNothingToAdd"));
            else
            {
                text.AppendLine(Loc("StrMwPlanAddHeader"));
                foreach (var w in plan.Writes)
                    text.AppendLine(string.Format(Loc("StrMwPlanSlot"), w.Index, NameOf(w.Settings, _currentLora)));
                text.Append(Loc("StrMwPlanAddKeeps"));
            }
        }
        else
        {
            text.AppendLine(Loc("StrMwPlanReplaceHeader"));
            foreach (var w in plan.Writes.Where(w => w.Role != ChannelRole.Disabled))
                text.AppendLine(string.Format(Loc(w.Index == 0 ? "StrMwPlanSlotPrimary" : "StrMwPlanSlot"), w.Index, NameOf(w.Settings, nameLora)));
            text.AppendLine(plan.Lost.Count == 0
                ? Loc("StrMwPlanNothingLost")
                : string.Format(Loc("StrMwPlanLost"), string.Join(", ", plan.Lost.Select(c => NameOf(c.Settings, _currentLora)))));
            text.Append(Loc(writeLora ? "StrMwPlanLoraReplaced" : "StrMwPlanLoraKept"));
        }
        PlanText.Text = text.ToString().TrimEnd();
        ApplyButton.IsEnabled = plan.CanApply;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is not { CanApply: true } plan) return;
        if (IsReplace)
        {
            // Replacing asks again and names what goes
            var lost = plan.Lost.Count == 0
                ? Loc("StrMwPlanNothingLost")
                : string.Format(Loc("StrMwPlanLost"), string.Join(", ", plan.Lost.Select(c => NameOf(c.Settings, _currentLora))));
            string question = string.Format(Loc("StrMwImportReplaceConfirm"), lost,
                Loc(LoraToWrite != null ? "StrMwPlanLoraReplaced" : "StrMwPlanLoraKept"));
            if (MessageBox.Show(this, question, Loc("StrMwImportTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning)
                != MessageBoxResult.Yes)
                return;
        }
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
