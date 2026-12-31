using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>What a number box of the Settings tab holds, and what is stored for it.</summary>
public static class ClientSettingNumber
{
    /// <summary>
    /// The value to store for the text of a number box: the number when it lies in
    /// <paramref name="min"/>..<paramref name="max"/>, the nearest limit when it lies outside, and
    /// <paramref name="fallback"/> when the text is no whole number. <paramref name="corrected"/> tells
    /// that the stored value is not what was typed, so the caller can show the real value and say so.
    /// <paramref name="zeroMeansOff"/>: 0 is kept as it is (a switch-off value below the range).
    /// </summary>
    public static int Resolve(string? text, int min, int max, int fallback, out bool corrected, bool zeroMeansOff = false)
    {
        text = text?.Trim();
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int typed)
            && !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out typed))
        {
            corrected = true;
            return fallback;
        }
        int stored = zeroMeansOff && typed == 0 ? 0 : Math.Clamp(typed, min, max);
        corrected = stored != typed;
        return stored;
    }

    /// <summary>The drift limit the protocol service works with: it compares "drift &gt; limit", so the
    /// setting's 0 ("no drift check") becomes a limit no drift reaches.</summary>
    public static int DriftLimitFor(int settingSeconds) => settingSeconds <= 0 ? int.MaxValue : settingSeconds;

    public const int TimeSyncDriftMin = 60;
    public const int TimeSyncDriftMax = 86400;
}

/// <summary>Rules of the kiosk lock that have to hold wherever a setting is applied.</summary>
public static class KioskRules
{
    /// <summary>Admin commands of Virtual Node clients are blocked while the kiosk lock is on, whatever the
    /// plain setting says, and by the setting alone while it is off.</summary>
    public static bool BlockVirtualNodeAdmin(bool kioskLocked, bool blockAdminSetting) => kioskLocked || blockAdminSetting;
}

/// <summary>
/// The client's own settings, the part the user gets to see: a save that failed, a settings file that
/// could not be read, number boxes that show what was really stored, the question on exit when something
/// is unsaved, and the time-sync limit on every protocol service.
/// </summary>
public partial class MainWindow
{
    // Set once LoadSettings has put the stored settings into _currentSettings.
    private bool _settingsLoadedOnce;

    /// <summary>A control that stores itself when it changes may do so now: the stored settings are
    /// loaded (before that _currentSettings is a placeholder of defaults, and saving it would wipe the
    /// file: controls fire their events while the window is being built), and LoadSettings is not just
    /// filling the controls.</summary>
    private bool MaySaveSetting => _settingsLoadedOnce && !_suppressDirtyTracking;

    /// <summary>Called once from the constructor, after LoadSettings.</summary>
    private void InitSettingsFeedback()
    {
        // Most saves happen on the side (a window moved, a filter changed): a failure there shows in the
        // status bar. The "Save settings" button asks for the result itself and shows a dialog.
        SettingsService.SaveFailed += reason => Dispatcher.BeginInvoke(() =>
            UpdateStatusBar(string.Format(Loc("StrMwSettingsSaveFailedStatus"), reason)));

        Loaded += (_, _) =>
        {
            if (SettingsService.LastLoadProblem is not { } problem) return;
            string text = string.Format(Loc("StrMwSettingsUnreadable"), SettingsService.IniFilePath, problem.Message)
                + Environment.NewLine + Environment.NewLine
                + (problem.BackupPath != null
                    ? string.Format(Loc("StrMwSettingsUnreadableCopy"), problem.BackupPath)
                    : Loc("StrMwSettingsUnreadableNoCopy"));
            MessageBox.Show(this, text, Loc("StrMwSettingsUnreadableTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        };
    }

    /// <summary>Saves and tells the user when it failed. True when the file was written.</summary>
    private bool SaveSettingsOrTell(AppSettings settings)
    {
        if (SettingsService.Save(settings)) return true;
        MessageBox.Show(this, string.Format(Loc("StrMwSettingsSaveFailed"), SettingsService.IniFilePath, SettingsService.LastSaveError),
            Loc("StrError"), MessageBoxButton.OK, MessageBoxImage.Error);
        return false;
    }

    /// <summary>The value stored for a number box. A correction is noted with the box's label, and the
    /// box is set to the stored value by <see cref="ShowStoredNumbers"/>.</summary>
    private int StoredNumber(TextBox? box, string labelKey, int min, int max, int fallback,
        List<(TextBox Box, int Stored)> shown, List<string> corrections, bool zeroMeansOff = false)
    {
        if (box == null) return fallback;
        int stored = ClientSettingNumber.Resolve(box.Text, min, max, fallback, out bool corrected, zeroMeansOff);
        shown.Add((box, stored));
        if (corrected)
            corrections.Add(string.Format(Loc("StrMwSettingsCorrectedLine"), Loc(labelKey).TrimEnd(':', ' '), box.Text.Trim(), stored));
        return stored;
    }

    /// <summary>Puts the stored values into the number boxes, so the tab shows what applies.</summary>
    private void ShowStoredNumbers(List<(TextBox Box, int Stored)> shown)
    {
        bool before = _suppressDirtyTracking;
        _suppressDirtyTracking = true;
        try
        {
            foreach (var (box, stored) in shown)
                box.Text = stored.ToString(CultureInfo.CurrentCulture);
        }
        finally { _suppressDirtyTracking = before; }
    }

    /// <summary>The time-sync limit of the settings on the protocol service in use. Called for every
    /// service instance (a new one is created on each connect) and after the settings were saved.</summary>
    private void ApplyTimeDriftThreshold()
    {
        if (_protocolService != null)
            _protocolService.TimeDriftThresholdSeconds = ClientSettingNumber.DriftLimitFor(_currentSettings.TimeSyncDriftThresholdSeconds);
    }

    /// <summary>Before the window closes: unsaved changes on the Settings tab are asked about. Returns
    /// false when the user wants to stay.</summary>
    private bool ConfirmCloseWithUnsavedSettings()
    {
        if (!_settingsDirty) return true;
        var answer = MessageBox.Show(this, Loc("StrMwSettingsUnsavedOnExit"), Loc("StrMwSettingsUnsavedTitle"),
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes)
        {
            SaveSettings_Click(this, new RoutedEventArgs());
            if (_settingsDirty) return false;                // saving failed or was refused: stay
        }
        return true;
    }
}
