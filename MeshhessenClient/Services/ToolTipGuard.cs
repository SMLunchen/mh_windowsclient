using System.ComponentModel;
using System.Reflection;
using System.Windows;

namespace MeshhessenClient.Services;

/// <summary>
/// Guard against a WPF fault (.NET 6 to 8, PopupControlService): an open tooltip keeps a "safe area" that is
/// bound to the window it was opened in. If the tooltip's owner element is moved into another window and the
/// first window is closed, the service still finds the owner alive and converts the mouse position against
/// the destroyed window. From then on every mouse move throws Win32Exception 1400 ("invalid window handle").
/// The client moves the whole map between the tab and its own window, so closing that window while one of
/// the map's tooltips was open ended the session: six of these in a row exceeded the limit for UI faults.
///
/// Two layers: <see cref="DismissOpenToolTips"/> is called before a tree changes windows, and the dispatcher
/// handler in <c>App</c> recognises the fault with <see cref="IsStaleToolTipFault"/> if it happens anyway.
/// A mouse click also clears the state, so the fault never lasts longer than until the next click.
/// </summary>
public static class ToolTipGuard
{
    private const int InvalidWindowHandle = 1400;

    // WPF has no public call for "close the current tooltip". The service and its method are internal;
    // ToolTipGuardTests fails if a runtime update renames them.
    private static readonly Lazy<(object? Service, MethodInfo? Dismiss)> Target = new(() =>
    {
        try
        {
            var type = typeof(FrameworkElement).Assembly.GetType("System.Windows.Controls.PopupControlService");
            var service = type?.GetProperty("Current", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null);
            var dismiss = type?.GetMethod("DismissToolTips", BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes);
            return (service, dismiss);
        }
        catch (Exception ex)
        {
            Logger.Error($"[ToolTipGuard] tooltip service not reachable: {ex.Message}");
            return (null, null);
        }
    });

    /// <summary>True when the internal call this guard relies on exists in the running WPF version.</summary>
    public static bool CanDismiss => Target.Value is { Service: not null, Dismiss: not null };

    /// <summary>Closes the tooltip that is open or about to open and forgets its safe area. UI thread only.
    /// Returns false when the WPF internals are not available; nothing is thrown either way.</summary>
    public static bool DismissOpenToolTips()
    {
        var (service, dismiss) = Target.Value;
        if (service == null || dismiss == null) return false;
        try
        {
            dismiss.Invoke(service, null);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"[ToolTipGuard] dismiss failed: {(ex.InnerException ?? ex).Message}");
            return false;
        }
    }

    /// <summary>The fault described on the class: an invalid window handle reported from inside the tooltip service.</summary>
    public static bool IsStaleToolTipFault(Exception? ex) =>
        ex is Win32Exception { NativeErrorCode: InvalidWindowHandle }
        && (ex.StackTrace?.Contains("PopupControlService", StringComparison.Ordinal) ?? false);
}
