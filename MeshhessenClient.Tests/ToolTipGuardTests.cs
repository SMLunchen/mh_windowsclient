using System.ComponentModel;
using System.Runtime.CompilerServices;
using MeshhessenClient.Services;

namespace MeshhessenClient.Tests;

/// <summary>
/// Closing the floating map window while a map tooltip was open ended the session (2026-12-16): WPF kept
/// the tooltip's "safe area" bound to the destroyed window and threw on every mouse move.
/// <see cref="ToolTipGuard"/> closes tooltips before the map changes windows and recognises the fault.
/// The tooltip service only opens "its" tooltips on real mouse or keyboard input, so the close itself is
/// checked against the running app (hover, close the window, move the mouse), not here.
/// </summary>
public class ToolTipGuardTests
{
    // Stands in for WPF's internal class of the same name: the guard recognises the fault by this frame.
    private static class PopupControlService
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ScreenToClient(int nativeError) => throw new Win32Exception(nativeError);
    }

    private static Exception Caught(Action act)
    {
        try { act(); }
        catch (Exception ex) { return ex; }
        throw new InvalidOperationException("no exception");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowElsewhere() => throw new Win32Exception(1400);

    [Fact]
    public void Invalid_window_handle_from_the_tooltip_service_is_recognised()
    {
        Assert.True(ToolTipGuard.IsStaleToolTipFault(Caught(() => PopupControlService.ScreenToClient(1400))));
    }

    [Fact]
    public void Other_faults_are_left_to_the_normal_handling()
    {
        Assert.False(ToolTipGuard.IsStaleToolTipFault(Caught(() => PopupControlService.ScreenToClient(5))));   // access denied
        Assert.False(ToolTipGuard.IsStaleToolTipFault(Caught(ThrowElsewhere)));                                // same code, other origin
        Assert.False(ToolTipGuard.IsStaleToolTipFault(new Win32Exception(1400)));                              // never thrown: no stack
        Assert.False(ToolTipGuard.IsStaleToolTipFault(new InvalidOperationException("PopupControlService")));
        Assert.False(ToolTipGuard.IsStaleToolTipFault(null));
    }

    /// <summary>The guard calls an internal WPF method. If a runtime update renames it, this test fails and
    /// the guard needs another way in; without it the crash would come back unnoticed.</summary>
    [Fact]
    public void The_running_wpf_version_still_offers_the_dismiss_call()
    {
        WpfTestApp.Run(() =>
        {
            Assert.True(ToolTipGuard.CanDismiss);
            Assert.True(ToolTipGuard.DismissOpenToolTips());   // nothing open: must still succeed quietly
        });
    }
}
