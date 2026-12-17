using System.Text;
using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// The application log used to grow without bound during a session and was deleted as a whole at the next
/// start once it had passed 5 MB. <see cref="RollingLogFile"/> bounds it and keeps the history in generations.
/// </summary>
public sealed class RollingLogFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh-rolling-" + Guid.NewGuid().ToString("N"));
    private string LogPath => Path.Combine(_dir, "client.log");
    private string Gen(int n) => RollingLogFile.GenerationPath(LogPath, n);

    public RollingLogFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static string Line(int n) => $"line {n:D4} " + new string('x', 80);

    /// <summary>Reads a log that is still open for writing, the way a viewer does.</summary>
    private static string[] ReadWhileOpen(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public void Generation_names_sit_next_to_the_log()
    {
        Assert.Equal(Path.Combine(_dir, "client.2.log"), Gen(2));
    }

    [Fact]
    public void A_small_log_stays_in_one_file()
    {
        using (var log = new RollingLogFile(LogPath, maxBytes: 10_000, keptGenerations: 3))
            for (int i = 0; i < 10; i++) log.WriteLine(Line(i));

        Assert.Equal(10, File.ReadAllLines(LogPath).Length);
        Assert.False(File.Exists(Gen(1)));
    }

    [Fact]
    public void A_full_file_becomes_generation_one_and_nothing_is_lost()
    {
        using (var log = new RollingLogFile(LogPath, maxBytes: 1_000, keptGenerations: 3))
            for (int i = 0; i < 25; i++) log.WriteLine(Line(i));

        Assert.True(File.Exists(Gen(1)));
        var all = new List<string>();
        for (int g = 3; g >= 1; g--)
            if (File.Exists(Gen(g))) all.AddRange(File.ReadAllLines(Gen(g)));
        all.AddRange(File.ReadAllLines(LogPath));
        Assert.Equal(Enumerable.Range(0, 25).Select(Line), all);             // complete and in order, oldest file first
        Assert.True(new FileInfo(Gen(1)).Length is >= 1_000 and < 1_200);    // rolled right after the limit
    }

    [Fact]
    public void Only_the_configured_number_of_generations_is_kept()
    {
        using (var log = new RollingLogFile(LogPath, maxBytes: 500, keptGenerations: 2))
            for (int i = 0; i < 100; i++) log.WriteLine(Line(i));

        Assert.True(File.Exists(Gen(1)));
        Assert.True(File.Exists(Gen(2)));
        Assert.False(File.Exists(Gen(3)));
        long total = new[] { LogPath, Gen(1), Gen(2) }.Sum(p => new FileInfo(p).Length);
        Assert.True(total < 3 * 700, $"log files hold {total} bytes");       // bounded: three files of roughly the limit
        Assert.Contains(Line(99), File.ReadAllLines(LogPath).Append(File.ReadAllLines(Gen(1)).Last()));
    }

    [Fact]
    public void An_existing_log_is_continued_and_an_oversized_one_is_rolled_at_start()
    {
        File.WriteAllText(LogPath, "from the last session" + Environment.NewLine, new UTF8Encoding(false));
        using (var log = new RollingLogFile(LogPath, maxBytes: 10_000, keptGenerations: 3))
            log.WriteLine("next session");
        Assert.Equal(new[] { "from the last session", "next session" }, File.ReadAllLines(LogPath));

        File.WriteAllText(LogPath, new string('y', 20_000));
        using (var log = new RollingLogFile(LogPath, maxBytes: 10_000, keptGenerations: 3))
            log.WriteLine("fresh file");
        Assert.Equal(new[] { "fresh file" }, File.ReadAllLines(LogPath));
        Assert.Equal(20_000, new FileInfo(Gen(1)).Length);                    // the old content is kept, not deleted
    }

    [Fact]
    public void A_second_writer_is_refused_and_readers_are_welcome()
    {
        using var first = new RollingLogFile(LogPath, 10_000, 3);
        first.WriteLine("hello");

        Assert.ThrowsAny<IOException>(() => new RollingLogFile(LogPath, 10_000, 3));
        using var reader = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Assert.True(reader.Length > 0);
    }

    [Fact]
    public void Logging_goes_on_when_the_file_cannot_be_renamed()
    {
        using var log = new RollingLogFile(LogPath, maxBytes: 500, keptGenerations: 2);
        // A viewer that holds the file without allowing a rename or delete.
        using (new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            for (int i = 0; i < 20; i++) log.WriteLine(Line(i));
            Assert.False(File.Exists(Gen(1)));
            Assert.Equal(20, ReadWhileOpen(LogPath).Length);                  // nothing dropped while blocked
        }
        for (int i = 20; i < 40; i++) log.WriteLine(Line(i));
        Assert.True(File.Exists(Gen(1)));                                     // rolled once the viewer was gone
    }

    [Theory]
    [InlineData("a\r\nb\r\nc\r\n", 3, 2, "b\r\nc\r\n")]
    [InlineData("a\r\nb\r\nc\r\n", 3, 3, "a\r\nb\r\nc\r\n")]
    [InlineData("a\r\nb\r\nc\r\n", 3, 5, "a\r\nb\r\nc\r\n")]
    [InlineData("a\r\nb\r\nc\r\n", 3, 0, "")]
    [InlineData("", 4, 2, "")]
    public void The_log_view_drops_its_oldest_lines(string text, int counted, int keep, string expected) =>
        Assert.Equal(expected, LogViewText.KeepLastLines(text, counted, keep));

    [Fact]
    public void The_log_view_never_cuts_inside_a_line()
    {
        // The caller counted 5 lines, the text has only 2 line breaks (a miscount): keep nothing rather than half a line.
        Assert.Equal("", LogViewText.KeepLastLines("first\r\nsecond\r\n", 5, 1));
    }
}
