using System.Globalization;
using System.Text.RegularExpressions;
using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// The client's own settings, the parts that need no settings file (those live in SettingsServiceTests,
/// the one class that may touch the file): number boxes, the time-sync limit, the note encoding, the
/// kiosk rule for the Virtual Node, and that every protocol service instance gets its settings.
/// </summary>
public class MainFeaturesSettingsTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static string App(string file) => File.ReadAllText(Path.Combine(RepoRoot, "MeshhessenClient", file));

    // ── number boxes ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("12", 12, false)]
    [InlineData(" 12 ", 12, false)]
    [InlineData("0", 1, true)]            // below the range: the lower limit
    [InlineData("-5", 1, true)]
    [InlineData("9999", 720, true)]       // above: the upper limit
    [InlineData("abc", 6, true)]          // no number: the fallback
    [InlineData("", 6, true)]
    [InlineData("3.5", 6, true)]
    public void ANumberBox_StoresWhatFits_AndSaysWhenItCorrected(string typed, int stored, bool corrected)
    {
        Assert.Equal(stored, ClientSettingNumber.Resolve(typed, 1, 720, 6, out bool wasCorrected));
        Assert.Equal(corrected, wasCorrected);
    }

    [Theory]
    [InlineData("0", 0, false)]           // 0 = no drift check, kept as it is
    [InlineData("300", 300, false)]
    [InlineData("60", 60, false)]
    [InlineData("59", 60, true)]          // below one minute: raised, and said
    [InlineData("1", 60, true)]
    [InlineData("-10", 60, true)]
    [InlineData("100000", 86400, true)]
    [InlineData("x", 300, true)]
    public void TheTimeSyncBox_TakesZeroAsOff_AndOtherwiseAtLeastAMinute(string typed, int stored, bool corrected)
    {
        Assert.Equal(stored, ClientSettingNumber.Resolve(typed, ClientSettingNumber.TimeSyncDriftMin,
            ClientSettingNumber.TimeSyncDriftMax, 300, out bool wasCorrected, zeroMeansOff: true));
        Assert.Equal(corrected, wasCorrected);
    }

    [Fact]
    public void TheDriftLimitOfTheService_IsOutOfReachWhenTheCheckIsOff()
    {
        // the service compares "drift > limit": with the setting's 0 every packet would have triggered a sync
        Assert.Equal(int.MaxValue, ClientSettingNumber.DriftLimitFor(0));
        Assert.Equal(300, ClientSettingNumber.DriftLimitFor(300));
        Assert.Equal(60, ClientSettingNumber.DriftLimitFor(60));

        var service = new MeshtasticProtocolService(new FakeConnectionService());
        service.TimeDriftThresholdSeconds = ClientSettingNumber.DriftLimitFor(0);
        Assert.False(Math.Abs(86400 * 365) > service.TimeDriftThresholdSeconds);
    }

    [Fact]
    public void EveryProtocolServiceInstance_GetsTheTimeSyncLimit()
    {
        // The service is created anew on every connect, in three places. Each of them calls
        // WireSharedProtocolEvents, and that is where the limit is set: not once in the constructor.
        string main = App("MainWindow.xaml.cs");
        int created = Regex.Matches(main, @"_protocolService = new MeshtasticProtocolService\(").Count;
        int wired = Regex.Matches(main, @"\bWireSharedProtocolEvents\(\);").Count;
        Assert.Equal(3, created);
        Assert.Equal(created, wired);

        string shared = App("MainWindow.DeviceNotice.cs");
        int method = shared.IndexOf("private void WireSharedProtocolEvents()", StringComparison.Ordinal);
        int end = shared.IndexOf("\n    }", method, StringComparison.Ordinal);
        Assert.Contains("ApplyTimeDriftThreshold();", shared[method..end]);

        // and nobody sets the raw setting on the service any more (0 would mean "always")
        Assert.DoesNotContain("TimeDriftThresholdSeconds = _currentSettings.TimeSyncDriftThresholdSeconds", main);
    }

    // ── notes ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("einzeilig")]
    [InlineData("zwei\r\nZeilen")]
    [InlineData("Unix\nZeilen\n\nmit Leerzeile")]
    [InlineData(@"Pfad C:\neu\ordner")]
    [InlineData(@"schon \n im Text")]
    [InlineData(@"endet mit \")]
    [InlineData(@"\\server\freigabe")]
    [InlineData("Language=xx\r\nStationName=Gekapert")]
    public void ANote_IsOneLineInTheFile_AndComesBackAsItWas(string note)
    {
        string stored = SettingsService.EncodeNote(note);
        Assert.DoesNotContain('\n', stored);
        Assert.DoesNotContain('\r', stored);
        // line breaks come back as this system's line break, everything else unchanged
        string expected = note.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        Assert.Equal(expected, SettingsService.DecodeNote(stored));
    }

    [Fact]
    public void ANoteWithoutEscapes_IsLeftAlone()
    {
        Assert.Equal("plain", SettingsService.DecodeNote("plain"));
        Assert.Equal(string.Empty, SettingsService.DecodeNote(null));
        Assert.Equal(string.Empty, SettingsService.EncodeNote(null));
        Assert.Equal(@"a\tb", SettingsService.DecodeNote(@"a\tb"));          // an escape this version does not know stays
    }

    // ── kiosk ────────────────────────────────────────────────────────────────

    [Fact]
    public void WhileTheKioskLockIsOn_VirtualNodeClientsStayBlockedFromAdmin()
    {
        Assert.True(KioskRules.BlockVirtualNodeAdmin(kioskLocked: true, blockAdminSetting: false));
        Assert.True(KioskRules.BlockVirtualNodeAdmin(kioskLocked: true, blockAdminSetting: true));
        Assert.True(KioskRules.BlockVirtualNodeAdmin(kioskLocked: false, blockAdminSetting: true));
        Assert.False(KioskRules.BlockVirtualNodeAdmin(kioskLocked: false, blockAdminSetting: false));

        // every place that sets the block goes through the rule: a settings save or a Virtual Node
        // control used to write the plain setting and lifted the block while locked
        foreach (var file in new[] { "MainWindow.xaml.cs", "MainWindow.Kiosk.cs" })
        {
            foreach (Match assignment in Regex.Matches(App(file), @"BlockAdminCommands\s*=\s*([^;\r\n]+)"))
            {
                string value = assignment.Groups[1].Value;
                Assert.True(value.Contains("EffectiveVirtualNodeBlockAdmin") || value.Contains("_kioskLocked"),
                    $"{file}: the Virtual Node admin block is set without the kiosk rule: {value}");
            }
        }
    }

    [Fact]
    public void SettingsThatApplyAtOnce_AreStoredAtOnce_AndDoNotCountAsUnsaved()
    {
        string main = App("MainWindow.xaml.cs");
        string kiosk = App("MainWindow.Kiosk.cs");
        int listStart = main.IndexOf("_dirtyExemptControls = new()", StringComparison.Ordinal);
        string exempt = main[listStart..main.IndexOf("};", listStart, StringComparison.Ordinal)];

        // handler name, control: each handler saves, and its control is off the "unsaved" list
        foreach (var (source, handler, control) in new[]
                 {
                     (kiosk, "private void ThemeMode_Changed(", "ThemeModeComboBox"),
                     (kiosk, "private void UiScale_Changed(", "UiScaleComboBox"),
                     (main, "private void FancyNodeList_Changed(", "FancyNodeListCheckBox"),
                     (main, "private void ShowEncryptedMessagesChanged(", "ShowEncryptedMessagesCheckBox"),
                     (main, "private void DmInline_Changed(", "DmInlineCheckBox"),
                     (main, "private void LanguageComboBox_SelectionChanged(", "LanguageComboBox"),
                 })
        {
            int start = source.IndexOf(handler, StringComparison.Ordinal);
            Assert.True(start >= 0, handler);
            int next = source.IndexOf("\n    private ", start + 10, StringComparison.Ordinal);
            string body = source[start..(next > start ? next : source.Length)];
            Assert.True(body.Contains("SettingsService.Save("), $"{handler} applies at once and must store at once");
            Assert.True(body.Contains("_suppressDirtyTracking") || body.Contains("MaySaveSetting"),
                $"{handler} must not save while the settings are being loaded");
            Assert.Contains("\"" + control + "\"", exempt);
        }

        // the signal-colour box of the Nodes tab: stored when it changes, both flags restored at start
        int snr = main.IndexOf("private void SnrColor_Changed(", StringComparison.Ordinal);
        Assert.Contains("SettingsService.Save(", main[snr..main.IndexOf("\n    private ", snr + 10, StringComparison.Ordinal)]);
        Assert.Contains("Models.NodeInfo.ShowSignalColors = settings.FancyNodeListColorful;", main);
        Assert.Contains("SnrColorCheckBox.IsChecked = settings.FancyNodeListColorful;", main);
    }

    [Fact]
    public void TheHintNextToTheTimeSyncBox_SaysWhatTheBoxDoes()
    {
        foreach (var language in new[] { "de", "en" })
        {
            string strings = File.ReadAllText(Path.Combine(RepoRoot, "MeshhessenClient", "Resources", $"Strings.{language}.xaml"));
            var hint = Regex.Match(strings, "x:Key=\"StrTimeSyncDriftZero\"[^>]*>([^<]*)<").Groups[1].Value;
            Assert.Contains("0 =", hint);
            Assert.Contains(ClientSettingNumber.TimeSyncDriftMin.ToString(CultureInfo.InvariantCulture), hint);
            Assert.Contains(ClientSettingNumber.TimeSyncDriftMax.ToString(CultureInfo.InvariantCulture), hint);
            // and the retention settings say when they act
            Assert.Contains("x:Key=\"StrMwRetentionAtStart\"", strings);
        }
        Assert.Equal(3, Regex.Matches(App("MainWindow.xaml"), "StrMwRetentionAtStart").Count);     // telemetry, messages, position history
    }
}
