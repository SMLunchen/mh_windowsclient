using Microsoft.Data.Sqlite;

namespace MeshhessenClient.Tests;

/// <summary>
/// Releases the pooled SQLite handles of ONE test database so its file can be deleted.
/// The test classes used to call SqliteConnection.ClearAllPools() for that. xUnit runs test classes in
/// parallel, and ClearAllPools closes the pooled handles of every database in the process: a test in
/// another class that opened its connection at that moment failed with "Cannot access a disposed
/// object, 'SQLitePCL.sqlite3'". It showed up as a rare, wandering failure and got more frequent with
/// every new database test class.
/// </summary>
internal static class TestDb
{
    /// <summary>Both database services build their connection string exactly like this.</summary>
    public static void Release(params string[] dbPaths)
    {
        foreach (var path in dbPaths)
        {
            try
            {
                using var con = new SqliteConnection($"Data Source={path};");
                SqliteConnection.ClearPool(con);
            }
            catch { /* best effort */ }
        }
    }

    /// <summary>Every database file below a directory (message databases: one file per channel).</summary>
    public static void ReleaseDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Release(Directory.GetFiles(dir, "*.db", SearchOption.AllDirectories));
        }
        catch { /* best effort */ }
    }
}
