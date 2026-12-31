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

    // ── every property: what is saved comes back ─────────────────────────────

    /// <summary>A value for every settings property that is not its default and that the file accepts.
    /// A new property without an entry here fails <see cref="RoundTrip_EveryPropertySurvivesSaveAndLoad"/>.</summary>
    private static readonly Dictionary<string, object> Samples = new()
    {
        ["DarkMode"] = true, ["ThemeMode"] = "dark", ["UiScalePercent"] = 130,
        ["StationName"] = "Funkbude 7", ["ShowEncryptedMessages"] = true,
        ["MyLatitude"] = 51.1234567, ["MyLongitude"] = 8.7654321, ["OwnPositionSource"] = "node",
        ["LastComPort"] = "COM7", ["LastTcpHost"] = "10.0.0.5", ["LastTcpPort"] = 5555,
        ["TcpRecentHosts"] = new List<MeshhessenClient.Models.TcpEndpoint> { new("192.168.1.50", 4403, "Dach") },
        ["TcpFavoriteHosts"] = new List<MeshhessenClient.Models.TcpEndpoint> { new("10.0.0.2", 4403, "Turm") },
        ["MeshStickApiPort"] = 4410, ["MeshStickMirrorRepo"] = "someone/fork", ["MapSource"] = "osmtopo",
        ["OSMTileUrl"] = "https://tiles.example/a/{z}/{x}/{y}.png",
        ["OSMTopoTileUrl"] = "https://tiles.example/b/{z}/{x}/{y}.png",
        ["OSMDarkTileUrl"] = "https://tiles.example/c/{z}/{x}/{y}.png",
        ["NodeColors"] = new Dictionary<uint, string> { [1] = "#FF8800" },
        ["NodeNotes"] = new Dictionary<uint, string> { [2] = "Zeile 1" + Environment.NewLine + "Zeile 2" },
        ["LogVerbose"] = true, ["DebugMessages"] = true, ["DebugSerial"] = true, ["DebugLogSecrets"] = true,
        ["DebugDevice"] = true, ["DebugBluetooth"] = true, ["DebugBleNodeLog"] = true, ["BleGentleMode"] = true,
        ["FunkEchoScopeTtl"] = 50, ["FunkEchoScopeBrightness"] = 60, ["FunkEchoScopeRouters"] = false,
        ["AlertBellSound"] = false, ["MessageToasts"] = false, ["DmStyle"] = "inline",
        ["HiddenDmPartners"] = new Dictionary<uint, long> { [3] = 1_700_000_000L },
        ["MutedChannels"] = new Dictionary<string, long> { ["Mesh = Hessen ä"] = 0, ["B"] = 1_900_000_000L },
        ["MutedDmPartners"] = new Dictionary<uint, long> { [4] = 0, [0xDEADBEEF] = 1_900_000_000L },
        ["DmAutoPopup"] = false, ["FunkEchoEnabled"] = false, ["FunkEchoTone"] = "factual",
        ["FunkEchoToasts"] = true, ["FunkEchoQuiet"] = true,
        ["ObservatoryOnlineSource"] = true, ["ObservatoryWindowDays"] = 30, ["ObservatoryHopLimit"] = 5,
        ["RadiationInSievert"] = true, ["Language"] = "en", ["EnableLocationLogging"] = true,
        ["PinnedNodes"] = new Dictionary<uint, bool> { [5] = true },
        ["FavoriteNodes"] = new Dictionary<uint, bool> { [6] = true },
        ["TelemetryRetentionDays"] = 365, ["NodeKeyMismatchAction"] = PskMismatchAction.Ask,
        ["SignalWeatherWindowHours"] = 12, ["SignalAntennaWindowDays"] = 14, ["PositionHistoryHours"] = 48,
        ["AutoTimeSyncOnConnect"] = false, ["TimeSyncDriftThresholdSeconds"] = 0,            // 0 = no drift check
        ["MapMode"] = "online-own", ["EnableMessageDb"] = false, ["MessageDbRetentionDays"] = 30,
        ["LastConnectionType"] = "Tcp", ["LastBtDevice"] = "Heltec_1234", ["RemoteAdminTimeoutSeconds"] = 45,
        ["VirtualNodeEnabled"] = true, ["VirtualNodePort"] = 4405, ["VirtualNodeBlockAdmin"] = true,
        ["AutoConnectOnStart"] = true, ["NodeFilterLastSeenMinutes"] = 60, ["NodeFilterHideMqtt"] = true,
        ["NodeFilterOnlyFavorites"] = true, ["NodeFilterOnlyDirect"] = true, ["NodeFilterShowIgnored"] = true,
        ["NodeStationNames"] = new Dictionary<uint, string> { [7] = "Node A" },
        ["FancyNodeList"] = true, ["FancyNodeListColorful"] = false,
        ["KioskModeEnabled"] = true, ["KioskPasswordHash"] = "c2FsdA==:aGFzaA==", ["KioskLockedFeatures"] = "TabNodes,Sos",
        ["MapRenderMode"] = "vector",
        ["VectorStyleOsmUrl"] = "https://v.example/osm.json", ["VectorStyleTopoUrl"] = "https://v.example/topo.json",
        ["VectorStyleDarkUrl"] = "https://v.example/dark.json",
        ["MapOverlays"] = "emergency", ["MapLegendVisible"] = false, ["Terrain3D"] = true, ["MapPrecisionCircles"] = true,
        ["ShowEnvironmentData"] = true, ["EnvBoxMode"] = "hover", ["EnvShowHeatmap"] = true,
        ["EnvMetric"] = "humidity", ["EnvDisabledNodes"] = "a1,b2",
        ["WindowLeft"] = 10.5, ["WindowTop"] = 20.0, ["WindowWidth"] = 800.0, ["WindowHeight"] = 600.0, ["WindowMaximized"] = true,
        ["EchoWindowLeft"] = 11.5, ["EchoWindowTop"] = 21.0, ["EchoWindowWidth"] = 640.0, ["EchoWindowHeight"] = 500.0,
        ["EchoWindowMaximized"] = true, ["EchoWindowOpen"] = true,
        ["MapWindowLeft"] = 12.5, ["MapWindowTop"] = 22.0, ["MapWindowWidth"] = 1100.0, ["MapWindowHeight"] = 760.0,
        ["MapWindowMaximized"] = true, ["MapWindowOpen"] = true,
    };

    private static IEnumerable<System.Reflection.PropertyInfo> StoredProperties() =>
        typeof(AppSettings).GetProperties().Where(p => p.CanWrite && p.Name != "EqualityContract");

    private static bool Same(object? a, object? b)
    {
        if (a is double x && b is double y) return Math.Abs(x - y) < 0.01 || (double.IsNaN(x) && double.IsNaN(y));
        if (a is string || b is string) return Equals(a, b);
        if (a is System.Collections.IDictionary da && b is System.Collections.IDictionary db)
            return da.Count == db.Count && da.Keys.Cast<object>().All(k => db.Contains(k) && Same(da[k], db[k]));
        if (a is System.Collections.IEnumerable ea && b is System.Collections.IEnumerable eb)
            return ea.Cast<object>().SequenceEqual(eb.Cast<object>());
        return Equals(a, b);
    }

    [Fact]
    public void RoundTrip_EveryPropertySurvivesSaveAndLoad()
    {
        var defaults = new AppSettings();
        var missing = StoredProperties().Select(p => p.Name).Where(n => !Samples.ContainsKey(n)).ToList();
        Assert.True(missing.Count == 0, "settings properties without a round-trip sample: " + string.Join(", ", missing));
        var stale = Samples.Keys.Where(n => StoredProperties().All(p => p.Name != n)).ToList();
        Assert.True(stale.Count == 0, "samples for properties that do not exist: " + string.Join(", ", stale));

        // one object with every sample: a property that only survives alone would hide a clash of keys
        var original = new AppSettings();
        foreach (var property in StoredProperties())
        {
            Assert.False(Same(property.GetValue(defaults), Samples[property.Name]),
                $"the sample of {property.Name} is its default: the round trip would prove nothing");
            property.SetValue(original, Samples[property.Name]);
        }

        try
        {
            Assert.True(SettingsService.Save(original));
            var loaded = SettingsService.Load();
            Assert.Null(SettingsService.LastLoadProblem);
            foreach (var property in StoredProperties())
                Assert.True(Same(Samples[property.Name], property.GetValue(loaded)),
                    $"{property.Name}: saved {Describe(Samples[property.Name])}, loaded {Describe(property.GetValue(loaded))}");
        }
        finally
        {
            SettingsService.Save(new AppSettings());
        }
    }

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string s => $"\"{s}\"",
        System.Collections.IDictionary d => "{" + string.Join(", ", d.Keys.Cast<object>().Select(k => $"{k}={d[k]}")) + "}",
        System.Collections.IEnumerable e => "[" + string.Join(", ", e.Cast<object>()) + "]",
        _ => value.ToString() ?? "",
    };

    // ── node notes with line breaks ──────────────────────────────────────────

    [Fact]
    public void RoundTrip_ANoteKeepsItsLines_AndALineOfItNeverBecomesASetting()
    {
        string nl = Environment.NewLine;
        string note = "Dach, Nordseite" + nl + "Language=xx" + nl + nl + "StationName=Gekapert" + nl + @"Pfad C:\node\neu";
        try
        {
            Assert.True(SettingsService.Save(new AppSettings
            {
                Language = "en",
                StationName = "Echt",
                NodeNotes = new() { [0x12345678] = note, [0x00000002] = "einzeilig" },
            }));

            // the note is one line of the file
            var lines = File.ReadAllLines(SettingsService.IniFilePath);
            Assert.Single(lines, l => l.StartsWith("NodeNote_12345678=", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.StartsWith("StationName=Gekapert", StringComparison.Ordinal));

            var loaded = SettingsService.Load();
            Assert.Equal(note, loaded.NodeNotes[0x12345678]);
            Assert.Equal("einzeilig", loaded.NodeNotes[0x00000002]);
            Assert.Equal("en", loaded.Language);                 // a line of the note did not override a setting
            Assert.Equal("Echt", loaded.StationName);
        }
        finally
        {
            SettingsService.Save(new AppSettings());
        }
    }

    [Fact]
    public void AFileOfAnOlderVersion_KeepsItsNotesAsTheyAre()
    {
        try
        {
            // no "NotesEncoding" line: the note was written as typed, a backslash is a backslash
            File.WriteAllLines(SettingsService.IniFilePath, new[]
            {
                "[App]",
                "Language=en",
                @"NodeNote_0000ABCD=Ordner C:\neu und \\server\n",
            });
            var loaded = SettingsService.Load();
            Assert.Equal(@"Ordner C:\neu und \\server\n", loaded.NodeNotes[0xABCD]);

            // saved by this version and read again: still the same text
            Assert.True(SettingsService.Save(loaded));
            Assert.Equal(@"Ordner C:\neu und \\server\n", SettingsService.Load().NodeNotes[0xABCD]);
        }
        finally
        {
            SettingsService.Save(new AppSettings());
        }
    }

    // ── a save that fails, a file that cannot be read ────────────────────────

    [Fact]
    public void AFailedSave_IsReported_AndLeavesTheOldFileWhole()
    {
        var realWrite = SettingsService.WriteLines;
        var failures = new List<string>();
        void OnFailed(string reason) => failures.Add(reason);
        try
        {
            Assert.True(SettingsService.Save(new AppSettings { StationName = "Vorher" }));
            Assert.Null(SettingsService.LastSaveError);
            string before = File.ReadAllText(SettingsService.IniFilePath);

            // the disk runs full in the middle of the write: half a file, then the error
            SettingsService.WriteLines = (path, lines) =>
            {
                File.WriteAllLines(path, lines.Take(3));
                throw new IOException("disk full");
            };
            SettingsService.SaveFailed += OnFailed;

            Assert.False(SettingsService.Save(new AppSettings { StationName = "Nachher" }));

            Assert.Equal("disk full", SettingsService.LastSaveError);
            Assert.Equal(new[] { "disk full" }, failures);
            Assert.Equal(before, File.ReadAllText(SettingsService.IniFilePath));       // not half a file, not the new one
            Assert.False(File.Exists(SettingsService.IniFilePath + ".tmp"));
            Assert.Equal("Vorher", SettingsService.Load().StationName);

            SettingsService.WriteLines = realWrite;
            Assert.True(SettingsService.Save(new AppSettings { StationName = "Nachher" }));
            Assert.Null(SettingsService.LastSaveError);
            Assert.Equal("Nachher", SettingsService.Load().StationName);
        }
        finally
        {
            SettingsService.SaveFailed -= OnFailed;
            SettingsService.WriteLines = realWrite;
            SettingsService.Save(new AppSettings());
        }
    }

    private static List<string> KeptCopies() =>
        Directory.GetFiles(Path.GetDirectoryName(SettingsService.IniFilePath)!, SettingsService.IniFileName + ".unreadable-*.bak").ToList();

    [Fact]
    public void AFileThatCannotBeRead_IsNotOverwrittenSilently_ACopyIsKept()
    {
        var realRead = SettingsService.ReadLines;
        foreach (var old in KeptCopies()) File.Delete(old);
        try
        {
            Assert.True(SettingsService.Save(new AppSettings { StationName = "Wertvoll", Language = "en" }));
            string content = File.ReadAllText(SettingsService.IniFilePath);

            SettingsService.ReadLines = _ => throw new IOException("sharing violation");
            var loaded = SettingsService.Load();

            // defaults for this run, the problem is named, and a copy of the file lies next to it
            Assert.Equal(new AppSettings().StationName, loaded.StationName);
            Assert.NotNull(SettingsService.LastLoadProblem);
            Assert.Equal("sharing violation", SettingsService.LastLoadProblem!.Message);
            Assert.NotNull(SettingsService.LastLoadProblem.BackupPath);
            Assert.Equal(content, File.ReadAllText(SettingsService.LastLoadProblem.BackupPath!));

            // the file is still unreadable when the first save comes: it is moved aside, not overwritten
            foreach (var old in KeptCopies()) File.Delete(old);
            Assert.True(SettingsService.Save(loaded with { StationName = "Neu" }));
            var copy = Assert.Single(KeptCopies());
            Assert.Equal(content, File.ReadAllText(copy));

            SettingsService.ReadLines = realRead;
            Assert.Equal("Neu", SettingsService.Load().StationName);
            Assert.Null(SettingsService.LastLoadProblem);                               // a good load clears it
        }
        finally
        {
            SettingsService.ReadLines = realRead;
            foreach (var old in KeptCopies()) File.Delete(old);
            SettingsService.Save(new AppSettings());
            SettingsService.Load();
        }
    }

    // ── entries of a newer version ───────────────────────────────────────────

    [Fact]
    public void KeysThisVersionDoesNotKnow_AreKept_RemovedListEntriesAreNot()
    {
        try
        {
            File.WriteAllLines(SettingsService.IniFilePath, new[]
            {
                "[App]",
                "StationName=Alt",
                "FutureFeatureMode=turbo",                        // written by a newer version
                "AnotherNewSwitch=True",
                "NodeNote_00000001=bleibt",
                "NodeNote_00000002=wird entfernt",
                "PinnedNode_00000003=true",
                "MuteChannel_41=0",                               // channel "A"
                "TileServerUrl=old.example",                      // a key of a very old version: read once, then gone
                "WindowLeft=10", "WindowTop=10", "WindowWidth=800", "WindowHeight=600", "WindowMaximized=False",
            });

            var loaded = SettingsService.Load();
            Assert.Equal(2, loaded.NodeNotes.Count);
            Assert.True(loaded.MutedChannels.ContainsKey("A"));

            // the user removes a note, a pin and a mute, and the window was never placed in this run
            var changed = loaded with
            {
                StationName = "Neu",
                NodeNotes = new() { [1] = "bleibt" },
                PinnedNodes = new(),
                MutedChannels = new(),
                WindowLeft = double.NaN,
            };
            Assert.True(SettingsService.Save(changed));

            var lines = File.ReadAllLines(SettingsService.IniFilePath);
            Assert.Contains("FutureFeatureMode=turbo", lines);
            Assert.Contains("AnotherNewSwitch=True", lines);
            Assert.Contains("StationName=Neu", lines);
            Assert.Single(lines, l => l.StartsWith("StationName=", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.StartsWith("NodeNote_00000002", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.StartsWith("PinnedNode_", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.StartsWith("MuteChannel_", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.StartsWith("TileServerUrl", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.StartsWith("WindowLeft", StringComparison.Ordinal));

            // and they survive the save after that too
            Assert.True(SettingsService.Save(SettingsService.Load()));
            Assert.Contains("FutureFeatureMode=turbo", File.ReadAllLines(SettingsService.IniFilePath));
        }
        finally
        {
            File.WriteAllLines(SettingsService.IniFilePath, new[] { "[App]" });         // drop the invented keys again
            SettingsService.Save(new AppSettings());
        }
    }

    // ── tile addresses ───────────────────────────────────────────────────────

    [Fact]
    public void TheBuiltInTileAddress_IsNotStoredAsTheUsersChoice_AnOwnOneIs_PerStyle()
    {
        var builtIn = new AppSettings();
        try
        {
            Assert.True(SettingsService.Save(new AppSettings { OSMTopoTileUrl = "https://my.example/topo/{z}/{x}/{y}.png" }));
            var lines = File.ReadAllLines(SettingsService.IniFilePath);
            Assert.Contains("OSMTileUrl=", lines);                                      // built-in: nothing stored
            Assert.Contains("OSMDarkTileUrl=", lines);
            Assert.Contains("OSMTopoTileUrl=https://my.example/topo/{z}/{x}/{y}.png", lines);
            Assert.Contains("VectorStyleOsmUrl=", lines);

            var loaded = SettingsService.Load();
            Assert.Equal(builtIn.OSMTileUrl, loaded.OSMTileUrl);                        // each style falls back to its own address
            Assert.Equal(builtIn.OSMDarkTileUrl, loaded.OSMDarkTileUrl);
            Assert.Equal("https://my.example/topo/{z}/{x}/{y}.png", loaded.OSMTopoTileUrl);
            Assert.Equal(builtIn.VectorStyleDarkUrl, loaded.VectorStyleDarkUrl);
            Assert.NotEqual(builtIn.OSMTileUrl, builtIn.OSMTopoTileUrl);
        }
        finally
        {
            SettingsService.Save(new AppSettings());
        }
    }

    // ── map layer: precision circles ─────────────────────────────────────────

    [Fact]
    public void RoundTrip_PrecisionCirclesAreOffUnlessChosen()
    {
        Assert.False(new AppSettings().MapPrecisionCircles);
        try
        {
            SettingsService.Save(new AppSettings { MapPrecisionCircles = true });
            Assert.True(SettingsService.Load().MapPrecisionCircles);
            SettingsService.Save(new AppSettings());
            Assert.False(SettingsService.Load().MapPrecisionCircles);

            File.WriteAllLines(SettingsService.IniFilePath, new[] { "[App]", "MapPrecisionCircles=vielleicht" });
            Assert.False(SettingsService.Load().MapPrecisionCircles);                   // a damaged value does not switch it on
        }
        finally
        {
            SettingsService.Save(new AppSettings());
        }
    }
}
