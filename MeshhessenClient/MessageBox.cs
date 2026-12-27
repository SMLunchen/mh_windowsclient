// Message boxes of the client: a window of our own instead of the one Windows draws.
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MeshhessenClient.Services;
using ThemeKeys = MeshhessenClient.Services.Theme;

namespace MeshhessenClient;

/// <summary>
/// Stands in for <see cref="System.Windows.MessageBox"/> everywhere in the client: a class of this name in
/// the client's own namespace wins over the one from <c>System.Windows</c>, so every existing
/// <c>MessageBox.Show(…)</c> call lands here without being touched. The box Windows draws follows neither
/// the colour scheme nor the text size; this one is an ordinary window of the client and does both.
/// Same overloads, same results, same behaviour: OK only closes with OK, a Yes/No box cannot be closed
/// without an answer, the default button takes Enter, Ctrl+C copies the text.
/// </summary>
public static class MessageBox
{
    public static MessageBoxResult Show(string messageBoxText) =>
        Show(null, messageBoxText, string.Empty, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(string messageBoxText, string caption) =>
        Show(null, messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button) =>
        Show(null, messageBoxText, caption, button, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon) =>
        Show(null, messageBoxText, caption, button, icon, MessageBoxResult.None);

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon,
        MessageBoxResult defaultResult) =>
        Show(null, messageBoxText, caption, button, icon, defaultResult);

    public static MessageBoxResult Show(Window? owner, string messageBoxText) =>
        Show(owner, messageBoxText, string.Empty, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption) =>
        Show(owner, messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption, MessageBoxButton button) =>
        Show(owner, messageBoxText, caption, button, MessageBoxImage.None, MessageBoxResult.None);

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption, MessageBoxButton button,
        MessageBoxImage icon) =>
        Show(owner, messageBoxText, caption, button, icon, MessageBoxResult.None);

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption, MessageBoxButton button,
        MessageBoxImage icon, MessageBoxResult defaultResult)
    {
        var app = Application.Current;
        // No application (a test, a tool): the box of Windows is all there is
        if (app == null)
            return System.Windows.MessageBox.Show(messageBoxText, caption, button, icon, defaultResult);
        // Like the box of Windows this may be called from any thread
        if (!app.Dispatcher.CheckAccess())
            return app.Dispatcher.Invoke(() => Show(owner, messageBoxText, caption, button, icon, defaultResult));

        owner ??= OwnerFor(app);
        var dialog = new MessageDialog(messageBoxText ?? string.Empty, caption ?? string.Empty, button, icon, defaultResult);
        if (owner != null && owner.IsLoaded && owner.IsVisible)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar = true;      // nothing to hang on: keep it findable
            dialog.Topmost = true;
        }
        dialog.ShowDialog();
        return dialog.Result;
    }

    /// <summary>The window the box belongs to when the caller named none: the active one, else the main window.</summary>
    private static Window? OwnerFor(Application app)
    {
        foreach (Window window in app.Windows)
            if (window.IsActive && window is not MessageDialog) return window;
        return app.MainWindow is { IsLoaded: true } main ? main : null;
    }

    /// <summary>Order and meaning of the buttons of each kind of box. The first entry with
    /// <c>IsCancel</c> is what Esc and the close button answer; a box without one cannot be closed
    /// without an answer (Yes/No), as with the box of Windows.</summary>
    public static IReadOnlyList<(MessageBoxResult Result, string LabelKey, bool IsCancel)> ButtonsOf(MessageBoxButton button) =>
        button switch
        {
            MessageBoxButton.OKCancel => new[]
            {
                (MessageBoxResult.OK, "StrOk", false), (MessageBoxResult.Cancel, "StrCancel", true),
            },
            MessageBoxButton.YesNo => new[]
            {
                (MessageBoxResult.Yes, "StrYes", false), (MessageBoxResult.No, "StrNo", false),
            },
            MessageBoxButton.YesNoCancel => new[]
            {
                (MessageBoxResult.Yes, "StrYes", false), (MessageBoxResult.No, "StrNo", false),
                (MessageBoxResult.Cancel, "StrCancel", true),
            },
            // OK only: closing the box is the same as OK
            _ => new[] { (MessageBoxResult.OK, "StrOk", true) },
        };

    /// <summary>The button Enter presses: the one the caller named if the box has it, else the first.</summary>
    public static MessageBoxResult DefaultOf(MessageBoxButton button, MessageBoxResult wanted)
    {
        var buttons = ButtonsOf(button);
        return buttons.Any(b => b.Result == wanted) ? wanted : buttons[0].Result;
    }

    /// <summary>Sign and colour of a kind of message: glyph of the Windows symbol font and a key of the
    /// colour vocabulary, or null for a box without a sign.</summary>
    public static (string Glyph, string ColorKey)? SignOf(MessageBoxImage icon) => icon switch
    {
        MessageBoxImage.Error       => ("\uEA39", ThemeKeys.Alert),   // also Hand and Stop
        MessageBoxImage.Warning     => ("\uE7BA", ThemeKeys.Warn),    // also Exclamation
        MessageBoxImage.Information => ("\uE946", ThemeKeys.Info),    // also Asterisk
        MessageBoxImage.Question    => ("\uE9CE", ThemeKeys.Info),
        _ => null,
    };

    private sealed class MessageDialog : Window
    {
        private const double MinDialogWidth = 340, MaxDialogWidth = 620;
        private readonly bool _mustAnswer;
        private bool _answered;

        public MessageBoxResult Result { get; private set; }

        public MessageDialog(string text, string caption, MessageBoxButton button, MessageBoxImage icon, MessageBoxResult defaultResult)
        {
            ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, true);
            Title = caption;
            // Height follows the content, the width is set below from the measured content. With the
            // modern window style a window sized to its content in both directions comes out larger than
            // its content and shows a strip of the Windows frame.
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;

            var buttons = ButtonsOf(button);
            var cancel = buttons.FirstOrDefault(b => b.IsCancel);
            _mustAnswer = cancel.Result == MessageBoxResult.None;
            Result = cancel.Result;                                 // what closing without a click answers
            var preset = DefaultOf(button, defaultResult);

            var root = new Grid { Margin = new Thickness(20, 18, 20, 16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (SignOf(icon) is { } sign)
            {
                var glyph = new TextBlock
                {
                    Text = sign.Glyph,
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 30,
                    Margin = new Thickness(0, 0, 16, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                };
                glyph.SetResourceReference(TextBlock.ForegroundProperty, sign.ColorKey);
                root.Children.Add(glyph);
            }

            var message = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 520,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(message, 1);
            root.Children.Add(message);

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 20, 0, 0),
            };
            Grid.SetRow(row, 1);
            Grid.SetColumnSpan(row, 2);
            Button? first = null;
            foreach (var (result, labelKey, isCancel) in buttons)
            {
                var b = new Button
                {
                    MinWidth = 88,
                    Padding = new Thickness(16, 5, 16, 5),
                    Margin = new Thickness(8, 0, 0, 0),
                    IsDefault = result == preset,
                    IsCancel = isCancel,
                };
                b.SetResourceReference(ContentControl.ContentProperty, labelKey);
                var answer = result;
                b.Click += (_, _) => { Result = answer; _answered = true; Close(); };
                row.Children.Add(b);
                if (b.IsDefault) first = b;
            }
            root.Children.Add(row);
            Content = root;
            root.Measure(new Size(MaxDialogWidth, double.PositiveInfinity));
            Width = Math.Clamp(Math.Ceiling(root.DesiredSize.Width), MinDialogWidth, MaxDialogWidth);

            // Ctrl+C copies caption and text, as the box of Windows does
            InputBindings.Add(new KeyBinding(new CopyCommand($"{caption}\n{text}".Trim()), Key.C, ModifierKeys.Control));
            Loaded += (_, _) =>
            {
                first?.Focus();
                (icon switch
                {
                    MessageBoxImage.Error => SystemSounds.Hand,
                    MessageBoxImage.Warning => SystemSounds.Exclamation,
                    MessageBoxImage.Question => SystemSounds.Question,
                    MessageBoxImage.Information => SystemSounds.Asterisk,
                    _ => SystemSounds.Beep,
                }).Play();
            };
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Yes/No: no way out without an answer
            if (_mustAnswer && !_answered) e.Cancel = true;
            base.OnClosing(e);
        }

        private sealed class CopyCommand(string text) : ICommand
        {
            public event EventHandler? CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object? parameter) => true;
            public void Execute(object? parameter)
            {
                try { Clipboard.SetText(text); } catch { /* clipboard busy: nothing to do */ }
            }
        }
    }
}
