namespace MeshhessenClient.Services;

/// <summary>How much a log line matters. The order is the order of importance.</summary>
public enum LogLevel
{
    /// <summary>Detail for troubleshooting: one line per packet, node or step. Held back unless the user
    /// asked for the verbose log, and written after the fact when a warning or error follows.</summary>
    Debug,
    /// <summary>What the program did and what changed: connected, configuration loaded, a request sent.</summary>
    Info,
    /// <summary>Unexpected but handled: a timeout, a refusal, a fallback.</summary>
    Warn,
    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>
/// Decides what becomes of a log line: written now, kept as context, or dropped.
///
/// The log used to hold every line, about a third of it per-node chatter of the connection set-up. With
/// levels the default log carries what happened (<see cref="LogLevel.Info"/> and above). Detail lines are
/// not lost: the last <see cref="ContextCapacity"/> stay in memory, and when a warning or an error is
/// logged they are written first, marked <c>CTX</c> and with their own time stamps. A problem therefore
/// still arrives with the lines that led up to it. With <see cref="Verbose"/> on, every line is written at
/// once, as before.
///
/// The live view (Debug tab) is a second output and always gets every line the moment it is logged: watching
/// the traffic scroll by works as it always did, the levels only slim the file.
///
/// Not thread-safe: <see cref="Logger"/> serialises access.
/// </summary>
public sealed class LogPipeline
{
    /// <summary>Detail lines kept for the next warning or error.</summary>
    public const int ContextCapacity = 300;
    /// <summary>Context is written at most this often, so a burst of warnings does not turn the log verbose.</summary>
    public static readonly TimeSpan ContextInterval = TimeSpan.FromSeconds(30);

    private readonly Action<string> _write;
    private readonly Action<string>? _view;
    private readonly Func<DateTime> _now;
    private readonly Queue<(DateTime Time, string Message)> _context = new();
    private DateTime _lastContext = DateTime.MinValue;
    private bool _verbose;

    /// <param name="write">The record: the log file.</param>
    /// <param name="now">Clock, for tests.</param>
    /// <param name="view">The live view: every line at once, never the after-the-fact context.</param>
    public LogPipeline(Action<string> write, Func<DateTime>? now = null, Action<string>? view = null)
    {
        _write = write;
        _view = view;
        _now = now ?? (() => DateTime.Now);
    }

    /// <summary>Write detail lines at once instead of holding them back. Switching it on writes what is
    /// being held: whoever asks for detail wants to see what just happened.</summary>
    public bool Verbose
    {
        get => _verbose;
        set
        {
            if (value && !_verbose) FlushContext("verbose log switched on");
            _verbose = value;
        }
    }

    /// <summary>Detail lines currently held back.</summary>
    public int PendingContext => _context.Count;

    public void Write(LogLevel level, string message)
    {
        var now = _now();
        string line = Format(now, Tag(level), message);
        _view?.Invoke(line);
        if (level == LogLevel.Debug && !_verbose)
        {
            _context.Enqueue((now, message));
            if (_context.Count > ContextCapacity) _context.Dequeue();
            return;
        }
        if (level >= LogLevel.Warn && _context.Count > 0 && now - _lastContext >= ContextInterval)
        {
            _lastContext = now;
            FlushContext(level == LogLevel.Error ? "error below" : "warning below");
        }
        _write(line);
    }

    private void FlushContext(string reason)
    {
        if (_context.Count == 0) return;
        _write(Format(_now(), "INF", $"--- {_context.Count} detail line(s) from before ({reason}) ---"));
        while (_context.Count > 0)
        {
            var (time, message) = _context.Dequeue();
            _write(Format(time, "CTX", message));
        }
    }

    public static string Tag(LogLevel level) => level switch
    {
        LogLevel.Debug => "DBG",
        LogLevel.Info => "INF",
        LogLevel.Warn => "WRN",
        _ => "ERR",
    };

    /// <summary>"[2026-12-16 22:59:24.635] INF message". The level has a fixed width so the text lines up.</summary>
    public static string Format(DateTime time, string tag, string message) =>
        $"[{time:yyyy-MM-dd HH:mm:ss.fff}] {tag} {message}";
}
