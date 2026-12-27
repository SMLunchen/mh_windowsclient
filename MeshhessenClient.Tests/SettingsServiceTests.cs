using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// Round-trip tests for the INI persistence. Save/Load use the process base
/// directory, so these run sequentially within one class (xUnit default) and
/// no other test class touches the file.
/// </summary>
public class SettingsServiceTests
{
    [Fact]
    public void RoundTrip_ScalarsSurviveSaveAndLoad()
    {
        var original = new AppSettings
        {
            DarkMode = true,
            StationName = "TestStation",
            ShowEncryptedMessages = true,
            MyLatitude = 51.1234567,
            MyLongitude = 8.7654321,
            LastTcpHost = "10.0.0.5",
            LastTcpPort = 5555,
            MapSource = "osmtopo",
            Language = "en",
            TelemetryRetentionDays = 365,
            NodeKeyMismatchAction = PskMismatchAction.Ask,
            SignalWeatherWindowHours = 12,
            PositionHistoryHours = 48,
            MapMode = "online-own",
            EnableMessageDb = false,                 // guards the "save during load" regression
            MapRenderMode = "vector",
            MapOverlays = "emergency",
            VirtualNodeEnabled = true,
            VirtualNodePort = 4405,
        };

        SettingsService.Save(original);
        var loaded = SettingsService.Load();

        Assert.Equal(original.DarkMode, loaded.DarkMode);
        Assert.Equal(original.StationName, loaded.StationName);
        Assert.Equal(original.ShowEncryptedMessages, loaded.ShowEncryptedMessages);
        Assert.Equal(original.MyLatitude, loaded.MyLatitude, 6);
        Assert.Equal(original.MyLongitude, loaded.MyLongitude, 6);
        Assert.Equal(original.LastTcpHost, loaded.LastTcpHost);
        Assert.Equal(original.LastTcpPort, loaded.LastTcpPort);
        Assert.Equal(original.MapSource, loaded.MapSource);
        Assert.Equal(original.Language, loaded.Language);
        Assert.Equal(original.TelemetryRetentionDays, loaded.TelemetryRetentionDays);
        Assert.Equal(original.NodeKeyMismatchAction, loaded.NodeKeyMismatchAction);
        Assert.Equal(original.SignalWeatherWindowHours, loaded.SignalWeatherWindowHours);
        Assert.Equal(original.PositionHistoryHours, loaded.PositionHistoryHours);
        Assert.Equal(original.MapMode, loaded.MapMode);
        Assert.Equal(original.EnableMessageDb, loaded.EnableMessageDb);
        Assert.Equal(original.MapRenderMode, loaded.MapRenderMode);
        Assert.Equal(original.MapOverlays, loaded.MapOverlays);
        Assert.Equal(original.VirtualNodeEnabled, loaded.VirtualNodeEnabled);
        Assert.Equal(original.VirtualNodePort, loaded.VirtualNodePort);
    }

    [Fact]
    public void RoundTrip_EnableMessageDbFalse_StaysFalse()
    {
        // Explicit regression guard: a stored false must not flip to the record default (true).
        SettingsService.Save(new AppSettings { EnableMessageDb = false });
        Assert.False(SettingsService.Load().EnableMessageDb);

        SettingsService.Save(new AppSettings { EnableMessageDb = true });
        Assert.True(SettingsService.Load().EnableMessageDb);
    }

    [Fact]
    public void RoundTrip_DictionariesSurvive()
    {
        var original = new AppSettings
        {
            NodeColors = new() { [0xDEADBEEF] = "#FF8800" },
            NodeNotes = new() { [0x12345678] = "hello world" },
            PinnedNodes = new() { [0xAABBCCDD] = true },
            FavoriteNodes = new() { [0x11223344] = true },
            NodeStationNames = new() { [0x55667788] = "Node A" },
            HiddenDmPartners = new() { [0x00ABCDEF] = 1_700_000_000L },
        };

        SettingsService.Save(original);
        var loaded = SettingsService.Load();

        Assert.Equal("#FF8800", loaded.NodeColors[0xDEADBEEF]);
        Assert.Equal("hello world", loaded.NodeNotes[0x12345678]);
        Assert.True(loaded.PinnedNodes[0xAABBCCDD]);
        Assert.True(loaded.FavoriteNodes[0x11223344]);
        Assert.Equal("Node A", loaded.NodeStationNames[0x55667788]);
        Assert.Equal(1_700_000_000L, loaded.HiddenDmPartners[0x00ABCDEF]);
    }

    [Fact]
    public void RoundTrip_WindowPlacementSurvives()
    {
        var original = new AppSettings
        {
            WindowLeft = -1280.5,
            WindowTop = 40,
            WindowWidth = 1400.25,
            WindowHeight = 860,
            WindowMaximized = true,
        };

        SettingsService.Save(original);
        var loaded = SettingsService.Load();

        Assert.Equal(original.WindowLeft, loaded.WindowLeft, 2);
        Assert.Equal(original.WindowTop, loaded.WindowTop, 2);
        Assert.Equal(original.WindowWidth, loaded.WindowWidth, 2);
        Assert.Equal(original.WindowHeight, loaded.WindowHeight, 2);
        Assert.True(loaded.WindowMaximized);

        SettingsService.Save(new AppSettings());
        var fresh = SettingsService.Load();
        Assert.True(double.IsNaN(fresh.WindowLeft));
        Assert.False(fresh.WindowMaximized);
    }

    [Fact]
    public void RoundTrip_EchoAndMapWindowPlacementSurvive()
    {
        var original = new AppSettings
        {
            EchoWindowLeft = 12.5,
            EchoWindowTop = 80,
            EchoWindowWidth = 640,
            EchoWindowHeight = 500,
            EchoWindowMaximized = false,
            EchoWindowOpen = true,
            MapWindowLeft = 2000,
            MapWindowTop = -20,
            MapWindowWidth = 1100.5,
            MapWindowHeight = 760,
            MapWindowMaximized = true,
            MapWindowOpen = true,
        };

        SettingsService.Save(original);
        var loaded = SettingsService.Load();

        Assert.Equal(original.EchoWindowLeft, loaded.EchoWindowLeft, 2);
        Assert.Equal(original.EchoWindowTop, loaded.EchoWindowTop, 2);
        Assert.Equal(original.EchoWindowWidth, loaded.EchoWindowWidth, 2);
        Assert.Equal(original.EchoWindowHeight, loaded.EchoWindowHeight, 2);
        Assert.False(loaded.EchoWindowMaximized);
        Assert.True(loaded.EchoWindowOpen);
        Assert.Equal(original.MapWindowLeft, loaded.MapWindowLeft, 2);
        Assert.Equal(original.MapWindowTop, loaded.MapWindowTop, 2);
        Assert.Equal(original.MapWindowWidth, loaded.MapWindowWidth, 2);
        Assert.Equal(original.MapWindowHeight, loaded.MapWindowHeight, 2);
        Assert.True(loaded.MapWindowMaximized);
        Assert.True(loaded.MapWindowOpen);

        SettingsService.Save(new AppSettings());
        var fresh = SettingsService.Load();
        Assert.True(double.IsNaN(fresh.EchoWindowLeft));
        Assert.True(double.IsNaN(fresh.MapWindowLeft));
        Assert.False(fresh.EchoWindowMaximized);
        Assert.False(fresh.MapWindowMaximized);
        Assert.False(fresh.EchoWindowOpen);
        Assert.False(fresh.MapWindowOpen);
    }

    /// <summary>Network nodes (#113) and the own-position source (#107). Lives here and not next to the other
    /// tests of those issues because of the rule above: only this class touches the settings file.</summary>
    [Fact]
    public void RoundTrip_NetworkNodesAndPositionSourceSurvive()
    {
        var original = new AppSettings
        {
            OwnPositionSource = "node",
            TcpRecentHosts = new() { new("192.168.1.50", 4403, "Dach"), new("meshnode.local", 4404) },
            TcpFavoriteHosts = new() { new("10.0.0.2", 4403, "Turm | Nord"), new("fe80::1", 4403, "v6") },
        };
        SettingsService.Save(original);
        var loaded = SettingsService.Load();

        Assert.Equal("node", loaded.OwnPositionSource);
        Assert.Equal(original.TcpRecentHosts, loaded.TcpRecentHosts);             // order is part of the meaning
        Assert.Equal(original.TcpFavoriteHosts, loaded.TcpFavoriteHosts);

        SettingsService.Save(new AppSettings());
        var fresh = SettingsService.Load();
        Assert.Equal("client", fresh.OwnPositionSource);
        Assert.Empty(fresh.TcpRecentHosts);
        Assert.Empty(fresh.TcpFavoriteHosts);
    }

    /// <summary>Writing keys and passwords to the log is the user's explicit choice: off unless saved as on.</summary>
    [Fact]
    public void RoundTrip_LoggingOfSecretsIsOffUnlessChosen()
    {
        Assert.False(new AppSettings().DebugLogSecrets);

        SettingsService.Save(new AppSettings { DebugLogSecrets = true, DebugSerial = false });
        var loaded = SettingsService.Load();
        Assert.True(loaded.DebugLogSecrets);
        Assert.False(loaded.DebugSerial);            // the two debug switches are independent

        SettingsService.Save(new AppSettings { DebugSerial = true });
        loaded = SettingsService.Load();
        Assert.False(loaded.DebugLogSecrets);
        Assert.True(loaded.DebugSerial);

        Assert.False(new AppSettings().LogVerbose);         // the slim log is the default
        SettingsService.Save(new AppSettings { LogVerbose = true });
        Assert.True(SettingsService.Load().LogVerbose);

        SettingsService.Save(new AppSettings());
    }

    /// <summary>The online source of the Mesh Observatory loads data from a server that covers Hesse only:
    /// it is off unless the user switched it on, and a damaged value never switches it on.</summary>
    [Fact]
    public void RoundTrip_TheObservatoryOnlineSourceIsOffUnlessChosen()
    {
        Assert.False(new AppSettings().ObservatoryOnlineSource);
        Assert.Equal(7, new AppSettings().ObservatoryWindowDays);

        SettingsService.Save(new AppSettings { ObservatoryOnlineSource = true, ObservatoryWindowDays = 30 });
        var loaded = SettingsService.Load();
        Assert.True(loaded.ObservatoryOnlineSource);
        Assert.Equal(30, loaded.ObservatoryWindowDays);

        SettingsService.Save(new AppSettings { ObservatoryWindowDays = 12 });        // not one of the offered periods
        loaded = SettingsService.Load();
        Assert.False(loaded.ObservatoryOnlineSource);
        Assert.Equal(7, loaded.ObservatoryWindowDays);

        // the hop limit of the computation: the firmware's default unless chosen, 3 to 7
        Assert.Equal(3, new AppSettings().ObservatoryHopLimit);
        SettingsService.Save(new AppSettings { ObservatoryHopLimit = 5 });
        Assert.Equal(5, SettingsService.Load().ObservatoryHopLimit);
        SettingsService.Save(new AppSettings { ObservatoryHopLimit = 9 });           // not a hop limit the window offers
        Assert.Equal(3, SettingsService.Load().ObservatoryHopLimit);

        SettingsService.Save(new AppSettings());
    }

    /// <summary>#130: light, dark or as Windows has it. The old switch only knew "dark" and "whatever Windows
    /// says": a file from before the choice keeps what its user saw, and the file still carries the old key
    /// for an older client version that reads it.</summary>
    [Fact]
    public void RoundTrip_TheColourSchemeSurvivesAndOldFilesKeepTheirLook()
    {
        Assert.Equal(ThemeModes.System, new AppSettings().Theme);
        Assert.Equal(ThemeModes.Dark, new AppSettings { DarkMode = true }.Theme);            // old file, switch on
        Assert.Equal(ThemeModes.System, new AppSettings { DarkMode = false }.Theme);         // old file, switch off
        Assert.Equal(ThemeModes.Light, new AppSettings { DarkMode = true, ThemeMode = "light" }.Theme);   // the choice wins
        Assert.Equal(ThemeModes.System, new AppSettings { ThemeMode = "purple" }.Theme);     // damaged value

        foreach (var scheme in ColorSchemes.All)                                              // the designs too
        {
            SettingsService.Save(new AppSettings { ThemeMode = scheme.Key });
            var loaded = SettingsService.Load();
            Assert.Equal(scheme.Key, loaded.Theme);
            Assert.Equal(scheme.Dark == true, loaded.DarkMode);                               // for older versions
        }

        // text size: one of the offered steps, anything else is 100 %
        Assert.Equal(100, new AppSettings().UiScalePercent);
        SettingsService.Save(new AppSettings { UiScalePercent = 130 });
        Assert.Equal(130, SettingsService.Load().UiScalePercent);
        SettingsService.Save(new AppSettings { UiScalePercent = 400 });
        Assert.Equal(100, SettingsService.Load().UiScalePercent);

        SettingsService.Save(new AppSettings { DarkMode = true });                            // as an old version wrote it
        Assert.Equal(ThemeModes.Dark, SettingsService.Load().Theme);

        SettingsService.Save(new AppSettings());
    }
}
