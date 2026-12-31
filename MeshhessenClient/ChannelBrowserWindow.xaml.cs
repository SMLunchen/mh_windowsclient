using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MeshhessenClient.Models;

namespace MeshhessenClient;

public class CsvChannelEntry
{
    public string Bundesland { get; set; } = "";
    public string Name { get; set; } = "";
    public string Psk { get; set; } = "";
    public string MqttEnabled { get; set; } = "";
    public string Bemerkung { get; set; } = "";

    // ---- Display helpers for the channel browser ----

    /// <summary>The list recommends MQTT uplink and downlink for this channel.</summary>
    public bool MqttOn => MqttEnabled.Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Kind of key, by the same rule as the Channels tab.</summary>
    public ChannelKeyKind KeyKind => ChannelInfo.ClassifyKey(Psk);

    /// <summary>The connected device already has this channel: the same name and the same key.
    /// A channel is both together; two entries that share a key are two channels.</summary>
    public bool OnDevice { get; set; }

    /// <summary>The name has more than eleven bytes: the firmware cannot store it, and a cut name would
    /// be another channel. Such an entry is shown but cannot be added.</summary>
    public bool NameTooLong => !Services.ChannelEdit.NameFits(Name);

    /// <summary>The entry can be added to the device.</summary>
    public bool CanAdd => !OnDevice && !NameTooLong;

    /// <summary>True when <paramref name="deviceChannels"/> (name and Base64 key of each channel on the
    /// device) holds this entry's channel. Keys are compared as the firmware uses them, so "AQ==" and the
    /// spelled-out default key are the same key.</summary>
    public static bool IsOnDevice(CsvChannelEntry entry, IEnumerable<(string Name, string Psk)> deviceChannels)
    {
        if (!TryKey(entry.Psk, out var key)) return false;
        string wanted = Convert.ToHexString(Services.ChannelEdit.ExpandKey(key));
        return deviceChannels.Any(c => string.Equals(c.Name, entry.Name, StringComparison.Ordinal)
            && TryKey(c.Psk, out var theirs)
            && Convert.ToHexString(Services.ChannelEdit.ExpandKey(theirs)) == wanted);
    }

    private static bool TryKey(string? base64, out byte[] key)
    {
        key = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(base64)) return true;
        try { key = Convert.FromBase64String(base64.Trim()); return true; }
        catch (FormatException) { return false; }
    }

    /// <summary>
    /// Reads the channel list: one channel per line, fields separated by semicolons
    /// (region; name; key; MQTT; note), first line = header. Lines with fewer than three fields are skipped.
    /// </summary>
    public static List<CsvChannelEntry> Parse(string csv)
    {
        var entries = new List<CsvChannelEntry>();
        var lines = csv.TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines.Skip(1))
        {
            var parts = line.Trim().Split(';');
            if (parts.Length < 3) continue;
            entries.Add(new CsvChannelEntry
            {
                Bundesland = parts[0].Trim(),
                Name = parts[1].Trim(),
                Psk = parts[2].Trim(),
                MqttEnabled = parts.Length > 3 ? parts[3].Trim() : "",
                Bemerkung = parts.Length > 4 ? parts[4].Trim() : ""
            });
        }
        return entries;
    }

    /// <summary>Region filter (empty = all) and a search over name, region and note.</summary>
    public static List<CsvChannelEntry> Filter(IEnumerable<CsvChannelEntry> entries, string region, string search)
    {
        search = search.Trim();
        return entries
            .Where(e => string.IsNullOrEmpty(region) || e.Bundesland == region)
            .Where(e => search.Length == 0
                || e.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.Bundesland.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.Bemerkung.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}

public partial class ChannelBrowserWindow : Window
{
    private List<CsvChannelEntry> _allEntries = new();
    private readonly List<(string Name, string Psk)> _channelsOnDevice;
    private string _sourceText = "";
    public CsvChannelEntry? SelectedChannel { get; private set; }

    private static string Loc(string key) => Application.Current.TryFindResource(key) as string ?? key;

    /// <param name="channelsOnDevice">Name and key (Base64) of the channels the connected device already
    /// has. Rows with the same name and key are marked and cannot be added a second time.</param>
    public ChannelBrowserWindow(IEnumerable<(string Name, string Psk)>? channelsOnDevice = null)
    {
        InitializeComponent();
        _channelsOnDevice = (channelsOnDevice ?? Enumerable.Empty<(string, string)>()).ToList();
        Loaded += async (_, _) => await LoadChannelsAsync();
    }

    private async Task LoadChannelsAsync()
    {
        string? csvContent = null;

        // Try online first
        try
        {
            using var http = new HttpClient();
            http.Timeout = TimeSpan.FromSeconds(5);
            csvContent = await http.GetStringAsync(
                "https://raw.githubusercontent.com/SMLunchen/mh_windowsclient/master/CHANNELS.csv");
            _sourceText = Loc("StrCbSourceOnline");
            Services.Logger.Info("Channel list loaded from GitHub");
        }
        catch
        {
            Services.Logger.Warn("GitHub download failed, using embedded CHANNELS.csv");
        }

        // Fallback: embedded resource
        if (csvContent == null)
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream("MeshhessenClient.CHANNELS.csv");
            if (stream == null)
            {
                MessageBox.Show(Loc("StrCbLoadFailed"), Loc("StrError"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            using var reader = new StreamReader(stream);
            csvContent = await reader.ReadToEndAsync();
            _sourceText = Loc("StrCbSourceOffline");
        }

        _allEntries = CsvChannelEntry.Parse(csvContent);
        foreach (var entry in _allEntries)
            entry.OnDevice = CsvChannelEntry.IsOnDevice(entry, _channelsOnDevice);
        PopulateBundeslandFilter();
        ApplyFilter();
    }

    private void PopulateBundeslandFilter()
    {
        BundeslandFilterComboBox.Items.Clear();
        BundeslandFilterComboBox.Items.Add(Loc("StrCbAllRegions"));   // index 0 = no filter

        var bundeslaender = _allEntries.Select(e => e.Bundesland).Distinct().OrderBy(b => b);
        foreach (var bl in bundeslaender)
            BundeslandFilterComboBox.Items.Add(bl);

        BundeslandFilterComboBox.SelectedIndex = 0;
    }

    private void BundeslandFilter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void SearchText_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        var region = BundeslandFilterComboBox.SelectedIndex > 0
            ? BundeslandFilterComboBox.SelectedItem as string ?? ""
            : "";
        var filtered = CsvChannelEntry.Filter(_allEntries, region, SearchTextBox.Text);

        ChannelListView.ItemsSource = filtered;
        EmptyText.Visibility = filtered.Count == 0 && _allEntries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = string.Format(Loc("StrCbStatus"), filtered.Count, _allEntries.Count, _sourceText);
        UpdateAddButton();
    }

    private void ChannelListView_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateAddButton();

    /// <summary>Adding needs a selected row that the device does not have yet and whose name it can store.</summary>
    private void UpdateAddButton() =>
        AddButton.IsEnabled = ChannelListView.SelectedItem is CsvChannelEntry { CanAdd: true };

    private void ChannelListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double click on a row, not on the header or the empty area below the rows.
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(ChannelListView, source) is ListViewItem
            && AddButton.IsEnabled)
            AddSelected_Click(sender, e);
    }

    private void AddSelected_Click(object sender, RoutedEventArgs e)
    {
        if (ChannelListView.SelectedItem is not CsvChannelEntry entry)
        {
            MessageBox.Show(Loc("StrChSelectFirst"), Loc("StrHint"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (entry.OnDevice)
        {
            MessageBox.Show(Loc("StrMwChExists"), Loc("StrHint"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (entry.NameTooLong)
        {
            MessageBox.Show(Loc("StrChannelNameTooLong"), Loc("StrError"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SelectedChannel = entry;
        DialogResult = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
