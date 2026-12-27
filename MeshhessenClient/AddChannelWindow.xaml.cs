using System.Security.Cryptography;
using System.Windows;

namespace MeshhessenClient;

public partial class AddChannelWindow : Window
{
    public string ChannelName => ChannelNameTextBox.Text.Trim();
    public string PskBase64 => PskTextBox.Text.Trim();

    public AddChannelWindow()
    {
        InitializeComponent();
    }

    public AddChannelWindow(string name, string pskBase64) : this()
    {
        ChannelNameTextBox.Text = name;
        PskTextBox.Text = pskBase64;
        ChannelNameTextBox.IsReadOnly = true;
        PskTextBox.IsReadOnly = true;
    }

    private void GeneratePsk_Click(object sender, RoutedEventArgs e)
    {
        var psk = new byte[32];
        RandomNumberGenerator.Fill(psk);
        PskTextBox.Text = Convert.ToBase64String(psk);
    }

    private void OK_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ChannelName))
        {
            MessageBox.Show((string)FindResource("StrAddChannelNeedName"), (string)FindResource("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Firmware limit is 11 UTF-8 BYTES, not characters — MaxLength=11 on the box
        // stops the plain case, umlauts/emoji (multi-byte) must be caught here.
        if (System.Text.Encoding.UTF8.GetByteCount(ChannelName) > Services.ChannelEdit.MaxNameBytes)
        {
            MessageBox.Show((string)FindResource("StrChannelNameTooLong"),
                (string)FindResource("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(PskBase64))
        {
            MessageBox.Show((string)FindResource("StrAddChannelNeedPsk"), (string)FindResource("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var bytes = Convert.FromBase64String(PskBase64);
            if (bytes.Length != 32 && bytes.Length != 16 && bytes.Length != 1 && bytes.Length != 0)
            {
                MessageBox.Show((string)FindResource("StrAddChannelPskLength"), (string)FindResource("StrError"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        catch (FormatException)
        {
            MessageBox.Show((string)FindResource("StrAddChannelPskInvalid"), (string)FindResource("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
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
