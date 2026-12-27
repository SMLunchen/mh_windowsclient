using System.IO;
using System.IO.Compression;
using System.Windows;
using MeshhessenClient.Services;

namespace MeshhessenClient;

public partial class ZipImportWindow : Window
{
    private static string Loc(string key) => Application.Current?.Resources[key] as string ?? key;

    public ZipImportWindow()
    {
        InitializeComponent();
    }

    public async Task<bool> ImportFromZipAsync(string zipPath, string tileDir)
    {
        FileNameText.Text = string.Format(Loc("StrZipFileName"), Path.GetFileName(zipPath));

        var cts = new CancellationTokenSource();

        try
        {
            await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(zipPath);
                var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) && e.Name.EndsWith(".png")).ToList();

                if (entries.Count == 0)
                {
                    Dispatcher.Invoke(() => MessageBox.Show(Loc("StrZipNoPng"), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Warning));
                    return;
                }

                // Detect source folder from first entry
                var firstEntry = entries[0];
                var firstPath = firstEntry.FullName.Replace('\\', '/');
                string? detectedSource = null;

                if (firstPath.StartsWith("osm/")) detectedSource = "osm";
                else if (firstPath.StartsWith("osmtopo/")) detectedSource = "osmtopo";
                else if (firstPath.StartsWith("osmdark/")) detectedSource = "osmdark";

                if (detectedSource == null)
                {
                    Dispatcher.Invoke(() => MessageBox.Show(
                        Loc("StrZipUnknownSource"),
                        Loc("StrError"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning));
                    return;
                }

                var targetDir = Path.Combine(tileDir, detectedSource);
                Logger.Info($"[Zip Import] Detected source: {detectedSource}, target: {targetDir}");

                var total = entries.Count;
                var done = 0;

                foreach (var entry in entries)
                {
                    if (cts.Token.IsCancellationRequested)
                        break;

                    try
                    {
                        // Remove source prefix from path
                        var relativePath = entry.FullName.Replace('\\', '/');
                        if (relativePath.StartsWith(detectedSource + "/"))
                        {
                            relativePath = relativePath.Substring(detectedSource.Length + 1);
                        }

                        var targetPath = Path.Combine(targetDir, relativePath);
                        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

                        entry.ExtractToFile(targetPath, overwrite: true);

                        done++;
                        if (done % 50 == 0 || done == total)
                        {
                            Dispatcher.Invoke(() =>
                            {
                                ImportProgress.Maximum = total;
                                ImportProgress.Value = done;
                                StatusText.Text = string.Format(Loc("StrZipProgress"), done, total);
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"[Zip Import] Failed to extract {entry.FullName}: {ex.Message}");
                    }
                }

                Dispatcher.Invoke(() =>
                {
                    ImportProgress.Value = total;
                    StatusText.Text = string.Format(Loc("StrZipDone"), done);
                });

                Logger.Info($"[Zip Import] Completed: {done} tiles imported to {detectedSource}");
            }, cts.Token);

            await Task.Delay(1500);  // Kurz anzeigen
            Close();
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"[Zip Import] {ex.Message}");
            MessageBox.Show(string.Format(Loc("StrZipError"), ex.Message), Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
            return false;
        }
    }
}
