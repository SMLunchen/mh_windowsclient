using System.Reflection;
using System.Windows;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Members other parts of this round add (NodeInfo.IsUnmessagable,
/// MeshtasticProtocolService.RequestStoreForwardHistoryAsync), looked up by name at run time: the main
/// window builds and runs whether or not they are there yet.
/// </summary>
public static class LateBound
{
    private static readonly PropertyInfo? UnmessagableProperty =
        typeof(NodeInfo).GetProperty("IsUnmessagable", BindingFlags.Public | BindingFlags.Instance);

    /// <summary>The node advertises "unmessagable" (User.is_unmessagable). False while the model does not
    /// carry the flag.</summary>
    public static bool IsUnmessagable(NodeInfo? node) =>
        node != null && UnmessagableProperty?.PropertyType == typeof(bool) && (bool)UnmessagableProperty.GetValue(node)!;

    public const string StoreForwardMethodName = "RequestStoreForwardHistoryAsync";

    /// <summary>The protocol service's history request as a delegate, or null when this build has none.
    /// Parameters with a default value are left at their default. The delegate gives back what the
    /// request answered, as text (the name of an outcome such as "Sent" or "NoServerKnown"), or null when
    /// the method answers nothing.</summary>
    public static Func<Task<string?>>? StoreForwardHistoryRequest(object? protocolService)
    {
        var method = protocolService?.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == StoreForwardMethodName && typeof(Task).IsAssignableFrom(m.ReturnType))
            .Where(m => m.GetParameters().All(p => p.IsOptional))
            .OrderBy(m => m.GetParameters().Length)
            .FirstOrDefault();
        if (method == null) return null;
        var arguments = method.GetParameters().Select(_ => Type.Missing).ToArray();
        return async () =>
        {
            var task = (Task)method.Invoke(protocolService, BindingFlags.OptionalParamBinding | BindingFlags.InvokeMethod, null, arguments, null)!;
            await task;
            return method.ReturnType.IsGenericType
                ? task.GetType().GetProperty("Result")?.GetValue(task)?.ToString()
                : null;
        };
    }
}

/// <summary>
/// Small things around direct messages: the question before a DM goes to a node that says it takes none,
/// and the request for the Store &amp; Forward history.
/// </summary>
public partial class MainWindow
{
    // ── unmessagable nodes ───────────────────────────────────────────────────

    private readonly HashSet<uint> _unmessagableConfirmed = new();

    /// <summary>Before a DM goes to a node that says it takes none: ask, once per node and session. The
    /// firmware delivers the message all the same; there is just nobody to read it (a router, a sensor).</summary>
    private bool ConfirmDmToUnmessagable(uint nodeId)
    {
        var node = _allNodes.FirstOrDefault(n => n.NodeId == nodeId);
        if (!LateBound.IsUnmessagable(node) || _unmessagableConfirmed.Contains(nodeId)) return true;
        var answer = MessageBox.Show(string.Format(Loc("StrMwUnmessagableAsk"), node!.Name), Loc("StrHint"),
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return false;
        _unmessagableConfirmed.Add(nodeId);
        return true;
    }

    // ── Store & Forward history ──────────────────────────────────────────────

    private void InitStoreForwardButton()
    {
        // No button that cannot do anything: it only shows when the protocol service offers the request
        if (StoreForwardHistoryButton != null)
            StoreForwardHistoryButton.Visibility =
                LateBound.StoreForwardHistoryRequest(_protocolService) != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void StoreForwardHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_connectionService?.IsConnected != true || _protocolService == null)
        {
            MessageBox.Show(Loc("StrFwErrNotConnected"), Loc("StrHint"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var request = LateBound.StoreForwardHistoryRequest(_protocolService);
        if (request == null)
        {
            UpdateStatusBar(Loc("StrMwSfUnavailable"));
            return;
        }
        try
        {
            StoreForwardHistoryButton.IsEnabled = false;
            // The outcome by its name: the request is another part's, known here only at run time
            string? outcome = await request();
            UpdateStatusBar(outcome switch
            {
                null or "Sent" or "True" => Loc("StrMwSfRequested"),
                "NoServerKnown" => Loc("StrMwSfNoServer"),
                "NotConnected" => Loc("StrFwErrNotConnected"),
                _ => string.Format(Loc("StrMwSfNotSent"), outcome),
            });
        }
        catch (Exception ex)
        {
            var reason = (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message;
            Logger.Warn($"[S&F] history request failed: {reason}");
            UpdateStatusBar(string.Format(Loc("StrMwSfFailed"), reason));
        }
        finally
        {
            StoreForwardHistoryButton.IsEnabled = true;
        }
    }
}
