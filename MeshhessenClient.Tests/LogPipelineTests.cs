using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// Log levels: by default the log holds events, warnings and errors. Detail lines are held back, and the
/// last ones are written as context when a warning or error follows, so a problem still arrives with the
/// lines that led up to it. With the verbose switch every line is written at once, as it always was.
/// </summary>
public class LogPipelineTests
{
    private readonly List<string> _lines = new();      // the file
    private readonly List<string> _view = new();       // the Debug tab
    private DateTime _now = new(2026, 12, 16, 22, 0, 0);

    private LogPipeline Pipeline() => new(_lines.Add, () => _now, _view.Add);
    private void Tick(double seconds) => _now = _now.AddSeconds(seconds);

    [Fact]
    public void Each_line_carries_time_and_level()
    {
        var log = Pipeline();
        log.Write(LogLevel.Info, "connected");
        log.Write(LogLevel.Warn, "slow answer");
        log.Write(LogLevel.Error, "gone");

        Assert.Equal(new[]
        {
            "[2026-12-16 22:00:00.000] INF connected",
            "[2026-12-16 22:00:00.000] WRN slow answer",
            "[2026-12-16 22:00:00.000] ERR gone",
        }, _lines);
    }

    [Fact]
    public void Detail_lines_stay_out_of_the_default_log()
    {
        var log = Pipeline();
        for (int i = 0; i < 50; i++) log.Write(LogLevel.Debug, $"position of node {i}");
        log.Write(LogLevel.Info, "init complete");

        Assert.Equal(new[] { "[2026-12-16 22:00:00.000] INF init complete" }, _lines);
        Assert.Equal(50, log.PendingContext);
    }

    [Fact]
    public void A_warning_brings_the_detail_that_led_up_to_it()
    {
        var log = Pipeline();
        log.Write(LogLevel.Debug, "request sent");
        Tick(2);
        log.Write(LogLevel.Debug, "no answer yet");
        Tick(3);
        log.Write(LogLevel.Warn, "timeout");

        Assert.Equal(new[]
        {
            "[2026-12-16 22:00:05.000] INF --- 2 detail line(s) from before (warning below) ---",
            "[2026-12-16 22:00:00.000] CTX request sent",          // with the time it happened
            "[2026-12-16 22:00:02.000] CTX no answer yet",
            "[2026-12-16 22:00:05.000] WRN timeout",
        }, _lines);
        Assert.Equal(0, log.PendingContext);
    }

    [Fact]
    public void Context_is_written_once_and_only_the_newest_lines_are_kept()
    {
        var log = Pipeline();
        for (int i = 0; i < LogPipeline.ContextCapacity + 40; i++) log.Write(LogLevel.Debug, $"d{i}");
        log.Write(LogLevel.Error, "failed");

        Assert.Equal(LogPipeline.ContextCapacity + 2, _lines.Count);                     // header + context + the error
        Assert.EndsWith("CTX d40", _lines[1]);                                           // the 40 oldest fell out
        Assert.EndsWith($"CTX d{LogPipeline.ContextCapacity + 39}", _lines[^2]);
        Assert.EndsWith("ERR failed", _lines[^1]);

        _lines.Clear();
        Tick(60);
        log.Write(LogLevel.Error, "failed again");
        Assert.Single(_lines);                                                           // nothing left to repeat
    }

    [Fact]
    public void A_burst_of_warnings_does_not_turn_the_log_verbose()
    {
        var log = Pipeline();
        log.Write(LogLevel.Debug, "a");
        log.Write(LogLevel.Warn, "first");                 // writes "a" as context
        int afterFirst = _lines.Count;

        for (int i = 0; i < 20; i++)
        {
            Tick(1);
            log.Write(LogLevel.Debug, $"detail {i}");
            log.Write(LogLevel.Warn, $"warning {i}");
        }
        Assert.Equal(afterFirst + 20, _lines.Count);       // 20 seconds: only the warnings themselves
        Assert.Equal(20, log.PendingContext);

        Tick(LogPipeline.ContextInterval.TotalSeconds);
        log.Write(LogLevel.Warn, "later");
        Assert.Contains(_lines, l => l.EndsWith("CTX detail 0"));    // the held lines follow with the next flush
        Assert.Equal(0, log.PendingContext);
    }

    [Fact]
    public void The_live_view_gets_every_line_at_once_and_no_repeats()
    {
        var log = Pipeline();
        log.Write(LogLevel.Debug, "packet 1");
        log.Write(LogLevel.Info, "event");
        Tick(1);
        log.Write(LogLevel.Debug, "packet 2");
        log.Write(LogLevel.Warn, "timeout");

        Assert.Equal(new[]
        {
            "[2026-12-16 22:00:00.000] DBG packet 1",
            "[2026-12-16 22:00:00.000] INF event",
            "[2026-12-16 22:00:01.000] DBG packet 2",
            "[2026-12-16 22:00:01.000] WRN timeout",
        }, _view);                                              // in order, detail included, context not repeated
        Assert.Contains("[2026-12-16 22:00:00.000] CTX packet 1", _lines);
        Assert.DoesNotContain(_lines, l => l.Contains(" DBG "));
    }

    [Fact]
    public void Info_lines_do_not_trigger_context()
    {
        var log = Pipeline();
        log.Write(LogLevel.Debug, "detail");
        log.Write(LogLevel.Info, "event");

        Assert.Single(_lines);
        Assert.Equal(1, log.PendingContext);
    }

    [Fact]
    public void The_verbose_switch_writes_everything_at_once()
    {
        var log = Pipeline();
        log.Write(LogLevel.Debug, "held");
        log.Verbose = true;                                // what was held appears: the user asked for detail
        log.Write(LogLevel.Debug, "live");
        log.Write(LogLevel.Warn, "warning");

        Assert.Equal(new[]
        {
            "[2026-12-16 22:00:00.000] INF --- 1 detail line(s) from before (verbose log switched on) ---",
            "[2026-12-16 22:00:00.000] CTX held",
            "[2026-12-16 22:00:00.000] DBG live",
            "[2026-12-16 22:00:00.000] WRN warning",
        }, _lines);

        log.Verbose = false;
        log.Write(LogLevel.Debug, "held again");
        Assert.Equal(4, _lines.Count);
    }
}
