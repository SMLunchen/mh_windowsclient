using System.Runtime.CompilerServices;

namespace MeshhessenClient.Tests;

/// <summary>
/// xUnit 2.9 runs test methods on thread-pool threads. Many tests here block synchronously (SQLite, the WPF
/// dispatcher, bounded waits in the code under test), and a cold pool only adds about one thread per second
/// once all are blocked. On a small CI runner that starved pool work queued by the code under test. Raising
/// the minimum lets the pool create those threads at once.
/// </summary>
internal static class TestThreadPool
{
    [ModuleInitializer]
    internal static void Init()
    {
        ThreadPool.GetMinThreads(out int workers, out int io);
        ThreadPool.SetMinThreads(Math.Max(workers, 64), Math.Max(io, 64));

        // The CI runner is en-US, the developer machines are de-DE. A test that expects "5,5" is green at home
        // and red on the runner. MH_TEST_CULTURE=en-US runs the whole suite the way the runner sees it.
        string? culture = Environment.GetEnvironmentVariable("MH_TEST_CULTURE");
        if (!string.IsNullOrWhiteSpace(culture))
        {
            var info = System.Globalization.CultureInfo.GetCultureInfo(culture);
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = info;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = info;
        }
    }
}
