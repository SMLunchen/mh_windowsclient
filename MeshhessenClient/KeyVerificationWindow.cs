using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Guides the user through the device's manual key verification, in either role. We started it: wait for
/// the other node, type its security number, compare the code. Another node started it: show our security
/// number, then compare the code. The device times a session out after 60 seconds without progress, so
/// every phase carries the same deadline; closing the window cancels the session on the device.
/// </summary>
public class KeyVerificationWindow : Window
{
    private enum Phase { Requesting, EnterNumber, Checking, ShowNumber, Compare, Done, Failed }

    /// <summary>The device's own idle timeout (KEY_VERIFICATION_TIMEOUT_SECS).</summary>
    private static readonly TimeSpan SessionTimeout = TimeSpan.FromSeconds(60);
    /// <summary>Checking the number is local to the device; no "final" notice shortly after means it did not match.</summary>
    private static readonly TimeSpan NumberCheckTimeout = TimeSpan.FromSeconds(6);

    private readonly MeshtasticProtocolService _svc;
    private readonly uint _remoteId;
    private string _remoteName;
    private Phase _phase = Phase.Requesting;
    private ulong _nonce;
    private uint _number;
    private readonly DispatcherTimer _deadline = new();

    private readonly TextBlock _lead;
    private readonly TextBlock _big;
    private readonly TextBox _numberBox;
    private readonly TextBlock _hint;
    private readonly ProgressBar _busy;
    private readonly Button _primary;
    private readonly Button _secondary;
    private readonly Button _close;

    /// <summary>Raised after the user accepted. NodeId is 0 when another node started the verification:
    /// the device then names the node only by its long name.</summary>
    public event Action<uint, string>? Verified;

    /// <summary>True once the session ended, successfully or not: a new handshake needs a new window.</summary>
    public bool IsFinished => _phase is Phase.Done or Phase.Failed;

    private static string Loc(string key) =>
        Application.Current.TryFindResource(key) as string ?? key;

    private string Loc(string key, params object[] args)
    {
        var format = Loc(key);
        try { return string.Format(format, args); }
        catch (FormatException) { return format; }
    }

    /// <param name="remoteId">The node to verify, or 0 when the session did not start in this client.</param>
    public KeyVerificationWindow(MeshtasticProtocolService svc, uint remoteId, string remoteName)
    {
        _svc = svc;
        _remoteId = remoteId;
        _remoteName = remoteName;

        Title = Loc("StrKvTitle");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, true);

        var panel = new StackPanel { Margin = new Thickness(20) };

        _lead = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(_lead);

        _big = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 34,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 12),
        };
        _big.SetResourceReference(TextBlock.ForegroundProperty, Theme.Brand);
        panel.Children.Add(_big);

        _numberBox = new TextBox
        {
            MaxLength = 7,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 26,
            Width = 190,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 12),
        };
        _numberBox.SetValue(ModernWpf.Controls.Primitives.ControlHelper.PlaceholderTextProperty, "000 000");
        _numberBox.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == ' ');
        panel.Children.Add(_numberBox);

        _busy = new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(_busy);

        _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 };
        panel.Children.Add(_hint);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0),
        };
        _primary = new Button { MinWidth = 120, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(12, 5, 12, 5) };
        _primary.Click += async (_, _) => await OnPrimaryAsync();
        _secondary = new Button { MinWidth = 120, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(12, 5, 12, 5) };
        _secondary.Click += async (_, _) => await FinishAsync(accept: false);
        _close = new Button { MinWidth = 100, Padding = new Thickness(12, 5, 12, 5), IsCancel = true };
        _close.Click += (_, _) => Close();
        buttons.Children.Add(_primary);
        buttons.Children.Add(_secondary);
        buttons.Children.Add(_close);
        panel.Children.Add(buttons);

        Content = panel;

        _deadline.Tick += (_, _) => OnDeadline();
        Closing += async (_, _) =>
        {
            _deadline.Stop();
            // Win32 quirk: activate the owner before an active owned window goes away, or the main
            // window can drop to the taskbar.
            try { Owner?.Activate(); } catch { }
            if (!IsFinished)
            {
                // The cancel path is valid at any point; without it the device stays busy for a minute.
                try { await _svc.FinishKeyVerificationAsync(_nonce, accept: false); }
                catch (Exception ex) { Logger.Error($"[KeyVerify] cancel failed: {ex.Message}"); }
            }
        };
        Render();
    }

    /// <summary>Starts a verification with the node this window was opened for.</summary>
    public async Task StartAsync()
    {
        SetPhase(Phase.Requesting);
        try
        {
            await _svc.StartKeyVerificationAsync(_remoteId);
        }
        catch (Exception ex)
        {
            Fail(Loc("StrKvSendFailed", ex.Message));
        }
    }

    /// <summary>Feeds a handshake step from the device into the dialog (UI thread).</summary>
    public void OnEvent(KeyVerificationEvent step)
    {
        if (IsFinished) return;
        // A step of another session (the device has a single slot, but a late notice can still arrive).
        if (_nonce != 0 && step.Nonce != 0 && step.Nonce != _nonce) return;
        if (!string.IsNullOrWhiteSpace(step.RemoteName) && step.RemoteName != "Unknown" && _remoteId == 0)
            _remoteName = step.RemoteName;

        switch (step.Step)
        {
            case KeyVerificationStep.Unavailable:
                Fail(Loc("StrKvLicensed"));
                break;

            case KeyVerificationStep.NumberRequest:
                _nonce = step.Nonce;
                SetPhase(Phase.EnterNumber);
                break;

            case KeyVerificationStep.NumberInform:
                _nonce = step.Nonce;
                _number = step.SecurityNumber;
                SetPhase(Phase.ShowNumber);
                break;

            case KeyVerificationStep.Final:
                _nonce = step.Nonce;
                string? code = step.Code;
                if (code == null && step.IsSender && _remoteId != 0 && _number != 0)
                    code = _svc.ComputeOutgoingVerificationCode(_remoteId, _nonce, _number);
                _big.Text = code ?? "";
                _codeKnown = code != null;
                SetPhase(Phase.Compare);
                break;
        }
    }

    private bool _codeKnown;

    private async Task OnPrimaryAsync()
    {
        switch (_phase)
        {
            case Phase.EnterNumber:
                if (!KeyVerificationCode.TryParseNumber(_numberBox.Text, out var number))
                {
                    _hint.Text = Loc("StrKvNumberInvalid");
                    _hint.SetResourceReference(TextBlock.ForegroundProperty, Theme.Alert);
                    _hint.Opacity = 1;
                    return;
                }
                _number = number;
                SetPhase(Phase.Checking);
                try { await _svc.ProvideSecurityNumberAsync(_nonce, number); }
                catch (Exception ex) { Fail(Loc("StrKvSendFailed", ex.Message)); }
                break;

            case Phase.Compare:
                await FinishAsync(accept: true);
                break;
        }
    }

    private async Task FinishAsync(bool accept)
    {
        if (_phase != Phase.Compare) return;
        _deadline.Stop();
        try
        {
            await _svc.FinishKeyVerificationAsync(_nonce, accept);
        }
        catch (Exception ex)
        {
            Fail(Loc("StrKvSendFailed", ex.Message));
            return;
        }
        if (accept)
        {
            _phase = Phase.Done;
            _lead.Text = Loc("StrKvDoneOk", _remoteName);
            Verified?.Invoke(_remoteId, _remoteName);
        }
        else
        {
            _phase = Phase.Failed;
            _lead.Text = Loc("StrKvDoneRejected");
        }
        Render();
    }

    private void OnDeadline()
    {
        _deadline.Stop();
        switch (_phase)
        {
            case Phase.Checking:
                // The firmware drops a wrong number without a word and keeps the session open.
                SetPhase(Phase.EnterNumber);
                _hint.Text = Loc("StrKvNumberWrong");
                _hint.SetResourceReference(TextBlock.ForegroundProperty, Theme.Alert);
                _hint.Opacity = 1;
                _numberBox.SelectAll();
                break;
            case Phase.Requesting:
                Fail(Loc("StrKvNoAnswer", _remoteName));
                break;
            case Phase.EnterNumber:
            case Phase.ShowNumber:
            case Phase.Compare:
                Fail(Loc("StrKvExpired"));
                break;
        }
    }

    private void Fail(string text)
    {
        _deadline.Stop();
        _phase = Phase.Failed;
        _lead.Text = text;
        Render();
    }

    private void SetPhase(Phase phase)
    {
        _phase = phase;
        _deadline.Stop();
        _deadline.Interval = phase == Phase.Checking ? NumberCheckTimeout : SessionTimeout;
        _deadline.Start();
        Render();
        if (phase == Phase.EnterNumber) Dispatcher.BeginInvoke(() => { _numberBox.Focus(); Keyboard.Focus(_numberBox); });
    }

    private void Render()
    {
        static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

        _hint.ClearValue(TextBlock.ForegroundProperty);
        _hint.Opacity = 0.75;
        switch (_phase)
        {
            case Phase.Requesting:
                _lead.Text = Loc("StrKvRequesting", _remoteName);
                _hint.Text = Loc("StrKvRequestingHint");
                break;
            case Phase.EnterNumber:
                _lead.Text = Loc("StrKvEnterNumber", _remoteName);
                _hint.Text = Loc("StrKvTimeoutHint");
                break;
            case Phase.Checking:
                _lead.Text = Loc("StrKvChecking");
                _hint.Text = "";
                break;
            case Phase.ShowNumber:
                _lead.Text = Loc("StrKvShowNumber", _remoteName);
                _big.Text = KeyVerificationCode.FormatNumber(_number);
                _hint.Text = Loc("StrKvShowNumberHint");
                break;
            case Phase.Compare:
                _lead.Text = Loc(_codeKnown ? "StrKvCompare" : "StrKvCodeUnknown", _remoteName);
                _hint.Text = Loc("StrKvCompareHint");
                break;
            case Phase.Done:
            case Phase.Failed:
                _hint.Text = "";
                break;
        }

        _big.Visibility = Show(_phase == Phase.ShowNumber || (_phase == Phase.Compare && _codeKnown));
        _numberBox.Visibility = Show(_phase is Phase.EnterNumber or Phase.Checking);
        _numberBox.IsEnabled = _phase == Phase.EnterNumber;
        _busy.Visibility = Show(_phase is Phase.Requesting or Phase.Checking);
        _hint.Visibility = Show(_hint.Text.Length > 0);

        _primary.Visibility = Show(_phase is Phase.EnterNumber or Phase.Compare);
        _primary.Content = Loc(_phase == Phase.Compare ? "StrKvAccept" : "StrKvSubmit");
        _primary.IsDefault = _phase == Phase.EnterNumber;
        _secondary.Visibility = Show(_phase == Phase.Compare);
        _secondary.Content = Loc("StrKvReject");
        _close.Content = Loc(IsFinished ? "StrClose" : "StrCancel");
    }
}
