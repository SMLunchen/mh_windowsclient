using System.Windows;
using System.Windows.Controls;
using MeshhessenClient.Services;
using ThemeKeys = MeshhessenClient.Services.Theme;

namespace MeshhessenClient;

/// <summary>
/// Adds a secondary channel or edits an existing one: name, kind of key, the key itself and the MQTT
/// uplink/downlink. "No encryption" and the public default key are choices of their own with a warning;
/// an empty key field never switches encryption off by accident.
/// </summary>
public partial class AddChannelWindow : Window
{
    private readonly bool _isPrimary;
    private readonly bool _editing;
    private readonly byte[]? _originalPsk;
    private readonly string _originalName = string.Empty;
    private bool _loading = true;

    public string ChannelName => ChannelNameTextBox.Text.Trim();

    /// <summary>The key bytes to write, valid after the dialog closed with OK.</summary>
    public byte[] Psk { get; private set; } = Array.Empty<byte>();
    public string PskBase64 => Convert.ToBase64String(Psk);
    public bool Uplink => UplinkCheckBox.IsChecked == true;
    public bool Downlink => DownlinkCheckBox.IsChecked == true;

    private static string Loc(string key) => Application.Current?.TryFindResource(key) as string ?? key;

    /// <summary>New secondary channel.</summary>
    public AddChannelWindow()
    {
        InitializeComponent();
        SelectOption(ChannelKeyOption.Aes256);
        _loading = false;
        UpdateNameBytes();
        UpdateKeyUi();
    }

    /// <summary>Edit an existing channel. <paramref name="psk"/> is the key the node has now.</summary>
    public AddChannelWindow(string name, byte[] psk, bool isPrimary, bool uplink, bool downlink)
    {
        InitializeComponent();
        _editing = true;
        _isPrimary = isPrimary;
        _originalPsk = (byte[])psk.Clone();
        _originalName = name;
        Title = Loc("StrMwChEditTitle");
        ChannelNameTextBox.Text = name;
        UplinkCheckBox.IsChecked = uplink;
        DownlinkCheckBox.IsChecked = downlink;
        if (isPrimary)
        {
            PrimaryWarningBorder.Visibility = Visibility.Visible;
            NameHintText.Visibility = Visibility.Visible;
            KeyKindPrimaryItem.Visibility = Visibility.Collapsed;      // the primary has no other key to borrow
        }
        var option = ChannelKeyChoice.OptionOf(psk, isPrimary);
        SelectOption(option);
        if (ChannelKeyChoice.NeedsKeyText(option)) PskTextBox.Text = Convert.ToBase64String(psk);
        _loading = false;
        UpdateNameBytes();
        UpdateKeyUi();
    }

    private ChannelKeyOption SelectedOption =>
        Enum.TryParse<ChannelKeyOption>((KeyKindComboBox.SelectedItem as ComboBoxItem)?.Tag as string, out var o)
            ? o : ChannelKeyOption.Aes256;

    private void SelectOption(ChannelKeyOption option)
    {
        foreach (ComboBoxItem item in KeyKindComboBox.Items)
            if (item.Tag as string == option.ToString()) { KeyKindComboBox.SelectedItem = item; return; }
    }

    private void ChannelName_TextChanged(object sender, TextChangedEventArgs e) => UpdateNameBytes();

    private void UpdateNameBytes()
    {
        if (NameBytesText == null) return;
        int bytes = ChannelEdit.NameBytes(ChannelName);
        NameBytesText.Text = string.Format(Loc("StrMwChNameBytes"), bytes, ChannelEdit.MaxNameBytes);
        NameBytesText.SetResourceReference(TextBlock.ForegroundProperty,
            bytes > ChannelEdit.MaxNameBytes ? ThemeKeys.Alert : ThemeKeys.TextMuted);
    }

    private void KeyKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        UpdateKeyUi();
    }

    /// <summary>A pasted key decides between the two lengths by itself.</summary>
    private void Psk_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || !ChannelKeyChoice.NeedsKeyText(SelectedOption)) return;
        try
        {
            int length = Convert.FromBase64String(PskTextBox.Text.Trim()).Length;
            var fits = length == 16 ? ChannelKeyOption.Aes128 : length == 32 ? ChannelKeyOption.Aes256 : SelectedOption;
            if (fits != SelectedOption)
            {
                _loading = true;
                SelectOption(fits);
                _loading = false;
                UpdateKeyUi();
            }
        }
        catch (FormatException) { /* still typing */ }
    }

    private void UpdateKeyUi()
    {
        if (KeyHintText == null) return;
        var option = SelectedOption;
        bool own = ChannelKeyChoice.NeedsKeyText(option);
        PskLabel.Visibility = PskRow.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        (string text, string colour) = option switch
        {
            ChannelKeyOption.Default => (Loc("StrMwChKeyDefaultHint"), ThemeKeys.Warn),
            ChannelKeyOption.None => (Loc("StrMwChKeyNoneHint"), ThemeKeys.Alert),
            ChannelKeyOption.PrimaryKey => (Loc("StrMwChKeyPrimaryHint"), ThemeKeys.TextMuted),
            _ => (Loc("StrMwChKeyOwnHint"), ThemeKeys.TextMuted),
        };
        KeyHintText.Text = text;
        KeyHintText.SetResourceReference(TextBlock.ForegroundProperty, colour);
    }

    private void GeneratePsk_Click(object sender, RoutedEventArgs e)
    {
        var option = SelectedOption;
        if (!ChannelKeyChoice.NeedsKeyText(option)) return;
        PskTextBox.Text = Convert.ToBase64String(ChannelKeyChoice.Generate(option));
    }

    private void Warn(string key) =>
        MessageBox.Show(this, Loc(key), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private void OK_Click(object sender, RoutedEventArgs e)
    {
        // A primary may go without a name: it then carries the name of the modem preset.
        if (string.IsNullOrWhiteSpace(ChannelName) && !_isPrimary)
        {
            Warn("StrAddChannelNeedName");
            return;
        }

        // Firmware limit is 11 UTF-8 BYTES, not characters: umlauts and emoji count more than once.
        // Refused, never cut: a cut name is another channel.
        if (!ChannelEdit.NameFits(ChannelName))
        {
            Warn("StrChannelNameTooLong");
            return;
        }

        var option = SelectedOption;
        switch (ChannelKeyChoice.Resolve(option, PskTextBox.Text, _originalPsk, _isPrimary, out var psk))
        {
            case ChannelKeyChoice.KeyError.Missing: Warn("StrAddChannelNeedPsk"); return;
            case ChannelKeyChoice.KeyError.NotBase64: Warn("StrAddChannelPskInvalid"); return;
            case ChannelKeyChoice.KeyError.WrongLength: Warn("StrMwChKeyLength"); return;
        }

        if (option == ChannelKeyOption.None
            && MessageBox.Show(this, Loc("StrMwChKeyNoneConfirm"), Loc("StrMwChKeyNone"),
                   MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        // Changing the name or key of the primary cuts the node off from everyone who keeps the old one.
        bool identityChanged = !psk.AsSpan().SequenceEqual(_originalPsk ?? Array.Empty<byte>())
                               || ChannelName != _originalName;
        if (_editing && _isPrimary && identityChanged
            && MessageBox.Show(this, Loc("StrMwChEditPrimaryConfirm"), Loc("StrMwChEditTitle"),
                   MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        Psk = psk;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
