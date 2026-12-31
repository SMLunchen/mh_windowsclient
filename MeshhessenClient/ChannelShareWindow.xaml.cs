using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Meshtastic.Protobufs;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Shows the channel link and its QR code for all channels of the node or a chosen part of them. The link
/// holds the channel keys: the window says so, and nothing reaches the clipboard without a click.
/// </summary>
public partial class ChannelShareWindow : Window
{
    private readonly IReadOnlyList<Channel> _channels;
    private readonly LoRaConfig? _lora;
    private readonly List<(CheckBox Box, Channel Channel)> _checks = new();
    private BitmapSource? _picture;
    private bool _loading = true;

    /// <summary>The link the window shows right now (empty when no channel is ticked).</summary>
    public string CurrentLink { get; private set; } = string.Empty;

    private static string Loc(string key) => Application.Current?.TryFindResource(key) as string ?? key;

    /// <param name="channels">The node's channels as it reported them; switched-off slots are left out.</param>
    /// <param name="lora">The node's LoRa config; part of a link that replaces.</param>
    public ChannelShareWindow(IReadOnlyList<Channel> channels, LoRaConfig? lora)
    {
        InitializeComponent();
        _channels = channels.Where(c => c.Role != ChannelRole.Disabled).OrderBy(c => c.Index).ToList();
        _lora = lora;
        foreach (var channel in _channels)
        {
            var box = new CheckBox
            {
                Content = DescribeChannel(channel),
                IsChecked = true,
                Margin = new Thickness(0, 2, 0, 2),
            };
            box.Checked += Selection_Changed;
            box.Unchecked += Selection_Changed;
            _checks.Add((box, channel));
            ChannelChecks.Children.Add(box);
        }
        _loading = false;
        Rebuild();
    }

    private string DescribeChannel(Channel channel)
    {
        string name = ChannelEdit.EffectiveName(channel.Settings?.Name, _lora);
        string role = Loc(channel.Role == ChannelRole.Primary ? "StrMwSharePrimary" : "StrMwShareSecondary");
        return $"{channel.Index} · {name} ({role})";
    }

    private void Selection_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading) Rebuild();
    }

    /// <summary>The channels ticked, and whether the link has to be an "add" link: without the primary a
    /// link cannot replace a channel list (its first channel would become the primary).</summary>
    private (List<Channel> Chosen, bool Add) Selection()
    {
        var chosen = _checks.Where(c => c.Box.IsChecked == true).Select(c => c.Channel).ToList();
        bool hasPrimary = chosen.Any(c => c.Role == ChannelRole.Primary);
        return (chosen, AddLinkCheckBox.IsChecked == true || !hasPrimary);
    }

    private void Rebuild()
    {
        var (chosen, add) = Selection();
        bool forcedAdd = chosen.Count > 0 && !chosen.Any(c => c.Role == ChannelRole.Primary);
        AddLinkCheckBox.IsEnabled = !forcedAdd;
        ModeHintText.Text = Loc(forcedAdd ? "StrMwShareHintForcedAdd" : add ? "StrMwShareHintAdd" : "StrMwShareHintReplace");

        if (chosen.Count == 0)
        {
            CurrentLink = string.Empty;
            _picture = null;
            QrImage.Source = null;
            LinkTextBox.Text = string.Empty;
            EmptyText.Visibility = Visibility.Visible;
            CopyButton.IsEnabled = SaveButton.IsEnabled = false;
            return;
        }

        CurrentLink = ChannelSetUrl.Build(ChannelSetPlan.ForShare(chosen, _lora, add), add);
        LinkTextBox.Text = CurrentLink;
        EmptyText.Visibility = Visibility.Collapsed;
        CopyButton.IsEnabled = true;
        try
        {
            _picture = QrCodeImage.ToBitmap(QrCodeImage.Encode(CurrentLink), 8);
            QrImage.Source = _picture;
            SaveButton.IsEnabled = true;
            StatusText.Text = string.Empty;
        }
        catch (Exception ex)
        {
            // A link too long for a QR code: the text is still good
            Logger.Warn($"[Channels] QR code could not be built: {ex.Message}");
            _picture = null;
            QrImage.Source = null;
            SaveButton.IsEnabled = false;
            StatusText.Text = Loc("StrMwShareQrFailed");
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentLink.Length == 0) return;
        try
        {
            Clipboard.SetText(CurrentLink);
            StatusText.Text = Loc("StrMwShareCopied");
        }
        catch (Exception ex)
        {
            // The clipboard is a shared Windows resource; another program can hold it for a moment.
            Logger.Warn($"[Channels] Copying the channel link failed: {ex.Message}");
            StatusText.Text = Loc("StrMwShareCopyFailed");
        }
    }

    private void SavePicture_Click(object sender, RoutedEventArgs e)
    {
        if (_picture == null) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PNG (*.png)|*.png",
            FileName = "meshtastic-channels.png",
            AddExtension = true,
            DefaultExt = ".png",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            QrCodeImage.SavePng(_picture, dialog.FileName);
            StatusText.Text = Loc("StrMwShareSaved");
        }
        catch (Exception ex)
        {
            Logger.Error($"[Channels] Saving the QR picture failed: {ex.Message}");
            MessageBox.Show(this, string.Format(Loc("StrNcSaveError"), ex.Message), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
