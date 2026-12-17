using System.Diagnostics;
using System.IO;

namespace MeshhessenClient.Services;

/// <summary>
/// The application log: a text file next to the EXE, mirrored to the Debug tab through
/// <see cref="LogMessageReceived"/>.
/// <list type="bullet">
/// <item>Levels (<see cref="LogLevel"/>): <see cref="Debug"/>, <see cref="Info"/>, <see cref="Warn"/>,
/// <see cref="Error"/>. Detail lines are held back unless <see cref="Verbose"/> is on and are written as
/// context when a warning or error follows (<see cref="LogPipeline"/>).</item>
/// <item>Rolling by size (<see cref="RollingLogFile"/>): <see cref="MaxFileBytes"/> per file and
/// <see cref="KeptGenerations"/> older files, so the log is bounded and a long session keeps its history.</item>
/// <item>Every line is flushed at once: after a crash the last lines are on disk.</item>
/// <item>A second running instance cannot write the same file and logs to "meshhessen-client.pid1234.log".</item>
/// <item>Keys and passwords do not belong in this file. Code that could log them asks the protocol service
/// (<c>AdminPayloadForLog</c>), which only does so when the user switched that on.</item>
/// </list>
/// </summary>
public static class Logger
{
    public const long MaxFileBytes = 5 * 1024 * 1024;
    public const int KeptGenerations = 3;
    private const string FileName = "meshhessen-client.log";

    private static readonly object _lock = new();
    private static RollingLogFile? _file;
    private static readonly LogPipeline _pipeline = new(WriteToFile, view: ShowInLogView);

    // Event für UI-Updates: every line of every level, also the detail lines the file holds back.
    // Handlers run under the logger lock on the logging thread: they must not block.
    public static event EventHandler<string>? LogMessageReceived;

    static Logger()
    {
        try
        {
            string appPath = AppDomain.CurrentDomain.BaseDirectory;
            _file = OpenLog(Path.Combine(appPath, FileName))
                 ?? OpenLog(Path.Combine(appPath, $"meshhessen-client.pid{Environment.ProcessId}.log"));
            RemoveOldInstanceLogs(appPath);

            Info("=== Meshhessen Client gestartet ===");
            Info($"Version: {DescribeBuild()}");
            Info($"Log-Datei: {_file?.FilePath ?? "(keine: Ordner nicht beschreibbar)"}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Fehler beim Initialisieren des Loggers: {ex.Message}");
        }
    }

    private static RollingLogFile? OpenLog(string path)
    {
        try { return new RollingLogFile(path, MaxFileBytes, KeptGenerations); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Log file {path} not usable: {ex.Message}");
            return null;
        }
    }

    /// <summary>Logs of second instances carry the process id and are never reused. Remove those older than two weeks.</summary>
    private static void RemoveOldInstanceLogs(string directory)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "meshhessen-client.pid*.log"))
                if (File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-14))
                    File.Delete(path);
        }
        catch { }
    }

    /// <summary>The verbose log: detail lines are written at once (setting "Ausführliches Log").</summary>
    public static bool Verbose
    {
        get { lock (_lock) return _pipeline.Verbose; }
        set { lock (_lock) _pipeline.Verbose = value; }
    }

    /// <summary>Detail for troubleshooting: one line per packet, node or step.</summary>
    public static void Debug(string message) => Write(LogLevel.Debug, message);

    /// <summary>What the program did and what changed.</summary>
    public static void Info(string message) => Write(LogLevel.Info, message);

    /// <summary>Unexpected but handled.</summary>
    public static void Warn(string message) => Write(LogLevel.Warn, message);

    /// <summary>Something failed.</summary>
    public static void Error(string message) => Write(LogLevel.Error, message);

    /// <summary>A line without a level of its own counts as <see cref="Info"/>. Kept so that code written
    /// against the old logger, a contributed patch for example, still compiles. New code picks a level.</summary>
    public static void WriteLine(string message) => Write(LogLevel.Info, message);

    public static void Write(LogLevel level, string message)
    {
        lock (_lock)
        {
            try { _pipeline.Write(level, message); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Fehler beim Schreiben ins Log: {ex.Message}");
            }
        }
    }

    /// <summary>A line for the record. Runs under the lock.</summary>
    private static void WriteToFile(string logMessage)
    {
        try
        {
            _file?.WriteLine(logMessage);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Fehler beim Schreiben ins Log: {ex.Message}");
        }
    }

    /// <summary>Every line, the moment it is logged: debugger output and the Debug tab. Runs under the lock.</summary>
    private static void ShowInLogView(string logMessage)
    {
        try
        {
            // In Debug-Ausgabe schreiben (für Visual Studio / DebugView)
            System.Diagnostics.Debug.WriteLine(logMessage);
            // Event für UI-Update auslösen
            LogMessageReceived?.Invoke(null, logMessage);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Log listener failed: {ex.Message}");
        }
    }

    public static string? GetLogFilePath()
    {
        return _file?.FilePath;
    }

    /// <summary>App version, runtime and OS in one line — bug reports arrive as bare log files,
    /// and without this line nobody can tell which build produced them.</summary>
    public static string DescribeBuild()
    {
        try
        {
            var asm = System.Reflection.Assembly.GetEntryAssembly() ?? typeof(Logger).Assembly;
            var v = asm.GetName().Version;
            var ver = v == null ? "?" : "v" + v.ToString(v.Revision > 0 ? 4 : 3);
            return $"{ver} | {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} | " +
                   $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({(Environment.Is64BitProcess ? "x64" : "x86")})";
        }
        catch
        {
            return "?";
        }
    }

    /// <summary>Full exception dump (type, message, stack, inner chain) for the crash handlers.</summary>
    public static void WriteException(string context, Exception? ex)
    {
        Error($"[FATAL] {context}: {(ex == null ? "<no exception object>" : ex.ToString())}");
    }

    public static void Close()
    {
        lock (_lock)
        {
            try
            {
                Info("=== Meshhessen Client beendet ===");
                _file?.Dispose();
                _file = null;   // later lines (shutdown handlers) are dropped instead of hitting a closed file
            }
            catch
            {
                // Ignorieren
            }
        }
    }
}
