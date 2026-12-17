using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Xunit;

namespace MeshhessenClient.Tests;

/// <summary>The channel list behind "From list...": reading the CSV, filtering, and the display helpers.
/// Plus the tooltip text of the mesh health score, which names parts without data.</summary>
public class ChannelBrowserListTests
{
    private const string Csv = """
        Bundesland;Name;PSK;MQTT_enabled;Bemerkung
        Hessen;Mesh Hessen;+uTMEaOR7hkqaXv+DROOEd5BhvAIQY/CZ/Hr4soZcOU=;true;
        Hessen;HessenTest;kjp6baIF6IjlCzCclbazHVMscV0J7JYHMmSY4xOlPbY=;;zum Testen
        Bayern;Aburg;1PG7OiApB1nwvP+rz05pAQ==;TRUE;Aschaffenburg
        kaputt;nur zwei
        """;

    [Fact]
    public void Parse_SkipsHeaderAndShortLines()
    {
        var entries = CsvChannelEntry.Parse(Csv);
        Assert.Equal(3, entries.Count);
        Assert.Equal("Mesh Hessen", entries[0].Name);
        Assert.Equal("Hessen", entries[0].Bundesland);
        Assert.Equal("zum Testen", entries[1].Bemerkung);
    }

    [Fact]
    public void Parse_AcceptsAByteOrderMark()
    {
        var entries = CsvChannelEntry.Parse((char)0xFEFF + Csv);
        Assert.Equal(3, entries.Count);
    }

    [Fact]
    public void DisplayHelpers_MqttAndKindOfKey()
    {
        var entries = CsvChannelEntry.Parse(Csv);
        Assert.True(entries[0].MqttOn);
        Assert.False(entries[1].MqttOn);
        Assert.True(entries[2].MqttOn);                              // case does not matter
        Assert.Equal(ChannelKeyKind.Aes256, entries[0].KeyKind);
        Assert.Equal(ChannelKeyKind.Default, entries[2].KeyKind);    // the spelled-out default key
    }

    [Fact]
    public void Filter_ByRegionAndSearchText()
    {
        var entries = CsvChannelEntry.Parse(Csv);
        Assert.Equal(2, CsvChannelEntry.Filter(entries, "Hessen", "").Count);
        Assert.Single(CsvChannelEntry.Filter(entries, "", "aschaffen"));    // note, case-insensitive
        Assert.Single(CsvChannelEntry.Filter(entries, "Hessen", "test"));
        Assert.Empty(CsvChannelEntry.Filter(entries, "Bayern", "hessen"));
        Assert.Equal(3, CsvChannelEntry.Filter(entries, "", "  ").Count);
    }

    // ── Mesh health tooltip ──────────────────────────────────────────────────

    private static string Loc(string key) => key switch
    {
        "StrMeshHealthScore"        => "Mesh Health",
        "StrMeshSumNoData"          => "no data",
        "StrMeshSumPathCost"        => "Path cost: {0:0.00}",
        "StrMeshSumRouteChange"     => "Route changes: {0:0.00}/h",
        "StrMeshSumNoTraceroute"    => "Paths: none",
        "StrMeshSumRxBaseline"      => "Baseline ({0}): {1:0.0}",
        "StrMeshSumRxCurrent"       => "Current: {0:0.0} ({1}%)",
        "StrMeshSumRxUnknown"       => "Reception: unknown",
        "StrMeshSumChanUtil"        => "Channel: {0:F1}%",
        "StrMeshSumChanUtilNodes"   => "({0} nodes)",
        "StrMeshSumChanUtilUnknown" => "Channel: unknown",
        "StrMeshSumCoverage"        => "data coverage {0} %",
        "StrMeshSumMissing"         => "Without data: {0}",
        "StrMeshSumScope"           => "Describes the surroundings of the connected node.",
        "StrMeshSumBasis"           => "Data basis: {0:0.#} days, {1} direct neighbours",
        "StrMeshSumSince"           => "Evaluated from {0:yyyy-MM-dd} on",
        "StrMeshPartRadio"          => "radio",
        "StrMeshPartDuty"           => "own airtime",
        "StrTelDayLabel"            => "day",
        "StrTelNightLabel"          => "night",
        _ => key,
    };

    [Fact]
    public void Summary_NamesPartsWithoutData()
    {
        var text = MeshHealthText.Summary(new MeshHealthScore { State = LedState.NoData }, Loc);
        Assert.Contains("Mesh Health: no data", text);
        Assert.Contains("Paths: none", text);
        Assert.Contains("Reception: unknown", text);
        Assert.Contains("Channel: unknown", text);
        Assert.DoesNotContain("0%", text);
    }

    [Fact]
    public void Summary_UsesTheBaselineOfTheCurrentPeriod()
    {
        var health = new MeshHealthScore
        {
            State = LedState.Good, Score = 88, RxKnown = true, RxScore = 0.5f, CurrentRxPerHour = 20,
            DayRxPerHour = 100, NightRxPerHour = 40, IsDay = false,
        };
        var text = MeshHealthText.Summary(health, Loc);
        // By night the night baseline is the yardstick, even though a day baseline exists.
        Assert.Contains("Baseline (night): " + 40.0.ToString("0.0"), text);
        Assert.DoesNotContain("(day)", text);
        Assert.Contains("Mesh Health: 88%", text);
    }

    [Fact]
    public void Summary_ShowsTheDataCoverageNextToTheScore()
    {
        var health = new MeshHealthScore
        {
            State = LedState.Good, Score = 94, Coverage = 0.35f,
            MissingParts = { "StrMeshPartRadio", "StrMeshPartDuty" },
        };
        var text = MeshHealthText.Summary(health, Loc);
        Assert.StartsWith("Mesh Health: 94% · data coverage 35 %", text);
        Assert.Contains("Without data: radio, own airtime", text);
        Assert.EndsWith("Describes the surroundings of the connected node.", text);
        Assert.Equal(35, MeshHealthText.CoveragePercent(health));

        // What the value stands on, and the notice when the window was cut at a change of radio settings.
        health.ObservedDays = 80.4f; health.DirectNeighbors = 34;
        health.AnalysisSinceUtc = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        text = MeshHealthText.Summary(health, Loc);
        Assert.Contains("Data basis: " + 80.4f.ToString("0.#") + " days, 34 direct neighbours", text);
        Assert.Contains("Evaluated from 2026-12-01 on", text);

        // Without any data there is neither a score nor a coverage to show.
        Assert.Equal("Mesh Health: no data", MeshHealthText.ScoreLine(new MeshHealthScore { State = LedState.NoData }, Loc));
    }
}
