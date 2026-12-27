using System.IO;
using System.Windows;
using MeshhessenClient.Services;

namespace MeshhessenClient;

public partial class MigrationProgressWindow : Window
{
    private static string Loc(string key) => Application.Current?.Resources[key] as string ?? key;

    public MigrationProgressWindow()
    {
        InitializeComponent();
    }

    public async Task RunMigrationAsync(string tileDir)
    {
        var cts = new CancellationTokenSource();

        var progress = new Progress<(int done, int total, string status)>(p =>
        {
            MigrationProgress.Maximum = p.total;
            MigrationProgress.Value = p.done;
            StatusText.Text = p.total > 0
                ? string.Format(Loc("StrMigProgress"), p.done, p.total, p.status)
                : Loc("StrMigRunning");
        });

        try
        {
            await TileMigrationService.MigrateTilesAsync(tileDir, progress, cts.Token);
            StatusText.Text = Loc("StrMigDone");
            await Task.Delay(1000);  // Kurz anzeigen
            Close();
        }
        catch (Exception ex)
        {
            Logger.Error($"[Migration] {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrMigError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }
}
