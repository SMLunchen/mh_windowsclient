using System.IO;
using System.Text;

namespace MeshhessenClient.Services;

/// <summary>
/// A text log that rolls over by size: when the file reaches the limit it becomes generation 1
/// ("name.1.log"), the older generations move up by one and the oldest is deleted. The log therefore has an
/// upper bound on disk and still reaches back several files.
///
/// Before this class the application log grew without bound while the program ran (a kiosk or wall
/// monitor runs for weeks) and was deleted as a whole at the next start once it had passed 5 MB. The lines
/// that explain a crash in a long session went with it.
///
/// Not thread-safe: the caller serialises access (<see cref="Logger"/> holds a lock).
/// </summary>
public sealed class RollingLogFile : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    private readonly long _maxBytes;
    private readonly int _keptGenerations;
    private StreamWriter? _writer;
    private long _length;
    // A viewer can hold the file so that it cannot be renamed. Then the log keeps growing and the next
    // attempt to roll waits until this length, instead of failing again on every line.
    private long _retryRollAt;

    public string FilePath { get; }

    public RollingLogFile(string filePath, long maxBytes, int keptGenerations)
    {
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (keptGenerations < 0) throw new ArgumentOutOfRangeException(nameof(keptGenerations));
        FilePath = filePath;
        _maxBytes = maxBytes;
        _keptGenerations = keptGenerations;
        if (File.Exists(FilePath) && new FileInfo(FilePath).Length >= _maxBytes)
            Roll();
        Open();
    }

    /// <summary>"dir\name.log", 2 → "dir\name.2.log".</summary>
    public static string GenerationPath(string filePath, int generation) =>
        Path.Combine(Path.GetDirectoryName(filePath) ?? "",
                     $"{Path.GetFileNameWithoutExtension(filePath)}.{generation}{Path.GetExtension(filePath)}");

    public void WriteLine(string line)
    {
        if (_writer == null) return;
        _writer.WriteLine(line);
        _length += Utf8NoBom.GetByteCount(line) + Environment.NewLine.Length;
        if (_length >= _maxBytes && _length >= _retryRollAt)
        {
            Close();
            Roll();
            Open();
        }
    }

    private void Open()
    {
        // Others may read while we write; a second writer gets a sharing violation (see Logger).
        var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
        _length = stream.Length;
        _writer = new StreamWriter(stream, Utf8NoBom) { AutoFlush = true };
        // Still over the limit after a roll: the rename was blocked. Try again a little later.
        _retryRollAt = _length >= _maxBytes ? _length + Math.Max(_maxBytes / 5, 1) : 0;
    }

    private void Close()
    {
        try { _writer?.Dispose(); } catch { }
        _writer = null;
    }

    private void Roll()
    {
        if (_keptGenerations == 0)
        {
            TryDelete(FilePath);
            return;
        }
        TryDelete(GenerationPath(FilePath, _keptGenerations));
        for (int generation = _keptGenerations - 1; generation >= 1; generation--)
            TryMove(GenerationPath(FilePath, generation), GenerationPath(FilePath, generation + 1));
        TryMove(FilePath, GenerationPath(FilePath, 1));
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryMove(string from, string to)
    {
        try { if (File.Exists(from)) File.Move(from, to, overwrite: true); } catch { }
    }

    public void Dispose() => Close();
}
