using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MeshhessenClient.Models;
using MeshhessenClient.Services;

namespace MeshhessenClient;

/// <summary>
/// Live mirror of the connected device's display (FW 2.8.3, local connection only).
/// Opening starts continuous mirroring (set_display_mirror=true); closing stops it. Frames arrive as
/// FromRadio.display_frame chunks and are reassembled/rendered by <see cref="DisplayMirrorAssembler"/> —
/// MONO_VLSB (optionally palette-colorized) and RGB565 dirty rects. The device answers the request with a
/// routing ACK or a NAK, which is shown instead of waiting forever. With "remote control" switched on, keys,
/// typed text and clicks are forwarded as AdminMessage.send_input_event (see <see cref="DisplayMirrorInput"/>).
/// </summary>
public class DisplayMirrorWindow : Window
{
    private readonly MeshtasticProtocolService _svc;
    private readonly DisplayMirrorAssembler _assembler = new();
    private DisplayMirrorAssembler.Palette? _palette;
    private readonly Image _image;
    private readonly TextBlock _waitText;
    private readonly TextBlock _hintText;
    private readonly ToggleButton _remoteToggle;
    private readonly List<Button> _navButtons = new();
    private WriteableBitmap? _bitmap;
    private bool _mirrorStarted;
    private bool _gotFrame;
    private bool _lastFrameRgb;
    private int _panelWidth, _panelHeight;

    private static string Loc(string key) =>
        Application.Current.TryFindResource(key) as string ?? key;

    public DisplayMirrorWindow(MeshtasticProtocolService svc)
    {
        _svc = svc;
        Title = Loc("StrMirrorWindowTitle");
        Width = 620; Height = 460;
        MinWidth = 420; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, Theme.Bg);
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, true);
        Focusable = true;

        _image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(12) };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
        _image.MouseLeftButtonUp  += (_, e) => OnImageClick(e, MeshtasticProtocolService.InputUserPress);
        // A long press on a physical touch panel arrives as SELECT with coordinates; the right button stands in.
        _image.MouseRightButtonUp += (_, e) => OnImageClick(e, MeshtasticProtocolService.InputSelect);

        _waitText = new TextBlock
        {
            Text = Loc("StrMirrorWaiting"),
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        _waitText.SetResourceReference(TextBlock.ForegroundProperty, Theme.Brand);

        var screen = new Grid();
        screen.Children.Add(_image);
        screen.Children.Add(_waitText);

        // ── Toolbar: remote control ──
        _remoteToggle = new ToggleButton
        {
            Content = Loc("StrMirrorRemote"),
            ToolTip = Loc("StrMirrorRemoteTip"),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 12, 0),
            Focusable = false,
        };
        _remoteToggle.Checked   += (_, _) => UpdateRemoteState();
        _remoteToggle.Unchecked += (_, _) => UpdateRemoteState();

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 6),
        };
        bar.Children.Add(_remoteToggle);
        bar.Children.Add(NavButton("◀", MeshtasticProtocolService.InputLeft));
        bar.Children.Add(NavButton("▲", MeshtasticProtocolService.InputUp));
        bar.Children.Add(NavButton("▼", MeshtasticProtocolService.InputDown));
        bar.Children.Add(NavButton("▶", MeshtasticProtocolService.InputRight));
        bar.Children.Add(NavButton(Loc("StrMirrorSelect"), MeshtasticProtocolService.InputSelect, wide: true));
        bar.Children.Add(NavButton(Loc("StrMirrorBack"), MeshtasticProtocolService.InputBack, wide: true));
        var refresh = new Button
        {
            Content = Loc("StrMirrorRefresh"),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(12, 0, 0, 0),
            Focusable = false,
        };
        refresh.Click += async (_, _) =>
        {
            try { ShowOutcome(await _svc.RequestDisplayFrameAsync(), quietOnTimeout: true); }
            catch (Exception ex) { Logger.Error($"[DisplayMirror] frame request failed: {ex.Message}"); }
        };
        bar.Children.Add(refresh);

        _hintText = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(12, 0, 12, 8),
        };

        _hintText.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextMuted);

        var root = new DockPanel();
        DockPanel.SetDock(_hintText, Dock.Bottom);
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(_hintText);
        root.Children.Add(bar);
        root.Children.Add(screen);
        Content = root;
        UpdateRemoteState();

        _svc.DisplayFrameReceived   += OnFrameChunk;
        _svc.DisplayPaletteReceived += OnPaletteChunk;

        PreviewKeyDown   += OnPreviewKeyDown;
        PreviewTextInput += OnPreviewTextInput;

        // Win32 quirk (same as TelemetryWindow): activate the owner before the active owned
        // window is destroyed, or the main window can minimize to the taskbar.
        Closing += (_, _) => { try { Owner?.Activate(); } catch { } };

        Loaded += async (_, _) =>
        {
            Focus();
            try
            {
                var outcome = await _svc.SetDisplayMirrorAsync(true);
                // A refusal means nothing is armed; no answer at all still may be (firmware that predates the
                // ACK) — then the stream is torn down on close as before.
                _mirrorStarted = !outcome.IsNak;
                ShowOutcome(outcome, quietOnTimeout: false);
            }
            catch (Exception ex)
            {
                Logger.Error($"[DisplayMirror] start failed: {ex.Message}");
                _waitText.Text = ex.Message;
            }
        };
        Closed += async (_, _) =>
        {
            _svc.DisplayFrameReceived   -= OnFrameChunk;
            _svc.DisplayPaletteReceived -= OnPaletteChunk;
            if (_mirrorStarted)
            {
                try { await _svc.SetDisplayMirrorAsync(false, TimeSpan.FromSeconds(1)); }
                catch { /* device may already be gone */ }
            }
        };
    }

    private Button NavButton(string label, uint eventCode, bool wide = false)
    {
        var b = new Button
        {
            Content = label,
            MinWidth = wide ? 56 : 34,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(2, 0, 2, 0),
            Focusable = false,   // keys must keep going to the device, not to a focused button
        };
        b.Click += (_, _) => Send(eventCode);
        _navButtons.Add(b);
        return b;
    }

    private bool RemoteOn => _remoteToggle.IsChecked == true;

    /// <summary>The colour UI (the only RGB565 source) feeds taps to its own virtual pointer whether or not
    /// the panel has a touch layer; a monochrome BaseUI only reacts to taps on a real touch device.</summary>
    private bool TouchCapable => _svc.GetDisplayInfo()?.HasTouch == true || _lastFrameRgb;

    private void UpdateRemoteState()
    {
        foreach (var b in _navButtons) b.IsEnabled = RemoteOn;
        _hintText.SetResourceReference(TextBlock.ForegroundProperty, Theme.TextMuted);
        _hintText.Text = !RemoteOn ? Loc("StrMirrorHintOff")
                       : TouchCapable ? Loc("StrMirrorHintOnTouch")
                       : Loc("StrMirrorHintOn");
        if (RemoteOn) Focus();
    }

    /// <summary>What the device answered to a mirror request.</summary>
    private void ShowOutcome(AckOutcome outcome, bool quietOnTimeout)
    {
        string? problem = null;
        if (outcome.IsNak)
        {
            // NO_RESPONSE here means "every mirror slot is taken", not the generic wording.
            var reason = outcome.Error == Meshtastic.Protobufs.Routing.Types.Error.NoResponse
                ? Loc("StrMirrorBusy")
                : RoutingErrorText.Describe(outcome.Error);
            problem = string.Format(Loc("StrMirrorRefused"), reason);
        }
        else if (outcome.TimedOut && !quietOnTimeout && !_gotFrame)
            problem = Loc("StrMirrorNoAnswer");

        if (problem == null) return;
        if (_gotFrame)
        {
            _hintText.SetResourceReference(TextBlock.ForegroundProperty, Theme.Warn);
            _hintText.Text = problem;
        }
        else
        {
            _waitText.SetResourceReference(TextBlock.ForegroundProperty, Theme.Warn);
            _waitText.Text = problem;
        }
    }

    // ── Remote control ───────────────────────────────────────────────────────

    private void Send(uint eventCode, uint kbChar = 0, uint touchX = 0, uint touchY = 0)
    {
        if (!RemoteOn) return;
        _ = SendAsync(eventCode, kbChar, touchX, touchY);
    }

    private async Task SendAsync(uint eventCode, uint kbChar, uint touchX, uint touchY)
    {
        try { await _svc.SendInputEventAsync(eventCode, kbChar, touchX, touchY); }
        catch (Exception ex) { Logger.Error($"[DisplayMirror] input event failed: {ex.Message}"); }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!RemoteOn) return;
        // Ctrl/Alt chords stay with Windows (Alt+F4, Ctrl+C …) and never reach the device.
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (DisplayMirrorInput.NavigationEvent(key) is uint nav)
        {
            Send(nav);
            e.Handled = true;
        }
        else if (DisplayMirrorInput.ControlChar(key) is uint ch)
        {
            Send(MeshtasticProtocolService.InputAnyKey, ch);
            e.Handled = true;
        }
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!RemoteOn) return;
        foreach (var cp in DisplayMirrorInput.CodePoints(e.Text))
            Send(MeshtasticProtocolService.InputAnyKey, cp);
        e.Handled = true;
    }

    private void OnImageClick(MouseButtonEventArgs e, uint eventCode)
    {
        if (!RemoteOn || !TouchCapable || _panelWidth == 0) return;
        var pos = e.GetPosition(_image);
        if (DisplayMirrorInput.ToPanel(pos.X, pos.Y, _image.ActualWidth, _image.ActualHeight, _panelWidth, _panelHeight)
            is { } p)
        {
            Send(eventCode, 0, p.X, p.Y);
            e.Handled = true;
        }
    }

    // ── Frames ───────────────────────────────────────────────────────────────

    private void OnPaletteChunk(object? sender, Meshtastic.Protobufs.DisplayPalette chunk)
    {
        var complete = _assembler.HandlePaletteChunk(chunk);
        if (complete != null) _palette = complete;
    }

    private void OnFrameChunk(object? sender, Meshtastic.Protobufs.DisplayFrame chunk)
    {
        var frame = _assembler.HandleFrameChunk(chunk);
        if (frame == null) return;
        var pixels = DisplayMirrorAssembler.RenderBgra(frame, _palette);

        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (_bitmap == null || _bitmap.PixelWidth != frame.Width || _bitmap.PixelHeight != frame.Height)
                {
                    _bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null);
                    _image.Source = _bitmap;
                    Title = $"{Loc("StrMirrorWindowTitle")} – {frame.Width}×{frame.Height}";
                }
                _bitmap.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height),
                    pixels, frame.Width * 4, 0);
                _panelWidth = frame.Width;
                _panelHeight = frame.Height;
                bool firstFrame = !_gotFrame;
                bool formatChanged = _lastFrameRgb != frame.IsRgb565;
                _gotFrame = true;
                _mirrorStarted = true;   // frames prove the stream is armed, whatever the ACK said
                _lastFrameRgb = frame.IsRgb565;
                if (_waitText.Visibility != Visibility.Collapsed)
                    _waitText.Visibility = Visibility.Collapsed;
                if (firstFrame || formatChanged) UpdateRemoteState();
            }
            catch (Exception ex) { Logger.Error($"[DisplayMirror] render failed: {ex.Message}"); }
        });
    }
}
