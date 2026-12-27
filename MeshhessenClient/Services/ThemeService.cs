// Applies a colour scheme (ColorSchemes.cs) and the text size to the running client.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ModernWpf;

namespace MeshhessenClient.Services;

/// <summary>
/// Puts a <see cref="ColorScheme"/> on the UI library. Light, dark and "follow Windows" are the library's
/// own looks. A design adds two things: the library's palette (<see cref="ColorPaletteResources"/>, which
/// re-colours every brush of a look that is made of one of the palette colours), merged into the theme
/// dictionary of the look the design sits on, and the client's own theme colours from App.xaml, in a
/// dictionary at the end of the application resources. Everything bound with DynamicResource follows at
/// once, in every open window.
/// </summary>
public static class ThemeService
{
    private static readonly Dictionary<ApplicationTheme, ColorPaletteResources> _palettes = new();
    private static ResourceDictionary? _appColors;
    private static bool _accentHooked;

    /// <summary>The scheme that is applied.</summary>
    public static ColorScheme Current { get; private set; } = ColorSchemes.ByKey(ThemeModes.System)!;

    public static void Apply(string mode)
    {
        var scheme = ColorSchemes.ByKey(mode) ?? ColorSchemes.ByKey(ThemeModes.System)!;
        Current = scheme;

        // A design colours one look; the other look goes back to stock, so plain light and dark stay
        // what they were after a design has been tried.
        SetPalette(ApplicationTheme.Dark,  scheme.HasPalette && scheme.Dark == true  ? scheme : null);
        SetPalette(ApplicationTheme.Light, scheme.HasPalette && scheme.Dark == false ? scheme : null);
        SetAppColors(scheme.HasPalette ? scheme : null);
        if (!_accentHooked)
        {
            // "Follow Windows" and the stock looks use the accent set in Windows, which can change under us
            _accentHooked = true;
            ThemeManager.Current.ActualAccentColorChanged += (_, _) => SetAppColors(Current.HasPalette ? Current : null);
        }

        var manager = ThemeManager.Current;
        manager.AccentColor = scheme.Accent;                      // null = the accent colour of Windows
        manager.ApplicationTheme = scheme.Dark switch
        {
            true  => ApplicationTheme.Dark,
            false => ApplicationTheme.Light,
            null  => null,                                        // the library follows Windows, also later
        };
        Theme.RaiseChanged();                                     // whatever is drawn by hand draws again
    }

    private static void SetPalette(ApplicationTheme look, ColorScheme? scheme)
    {
        var target = PaletteOf(look);
        if (target == null) return;

        var palette = scheme == null ? new Dictionary<string, Color>() : ColorSchemes.Palette(scheme);
        target.BeginInit();
        foreach (var prop in typeof(ColorPaletteResources).GetProperties())
        {
            if (prop.PropertyType != typeof(Color?) || prop.Name == nameof(ColorPaletteResources.Accent)) continue;
            prop.SetValue(target, palette.TryGetValue(prop.Name, out var c) ? c : (Color?)null);
        }
        target.EndInit();                                          // rebuilds the brushes once
    }

    /// <summary>The palette of a look, created and merged into its theme dictionary on first use. Merged
    /// after the library's own colours there, so it wins over them.</summary>
    private static ColorPaletteResources? PaletteOf(ApplicationTheme look)
    {
        if (_palettes.TryGetValue(look, out var palette)) return palette;
        var themes = Application.Current?.Resources.MergedDictionaries.OfType<ThemeResources>().FirstOrDefault();
        if (themes == null || !themes.ThemeDictionaries.TryGetValue(look.ToString(), out var dictionary)) return null;

        palette = new ColorPaletteResources { TargetTheme = look };
        dictionary.MergedDictionaries.Add(palette);
        _palettes[look] = palette;
        return palette;
    }

    /// <summary>The client's own colours of a design. They cannot go into the theme dictionary of the look:
    /// its own entries (App.xaml) win over anything merged into it. As the last dictionary of the
    /// application resources they win over the whole theme.</summary>
    private static void SetAppColors(ColorScheme? scheme)
    {
        var resources = Application.Current?.Resources;
        if (resources == null) return;
        if (_appColors != null) resources.MergedDictionaries.Remove(_appColors);

        var colors = new ResourceDictionary();
        // In every look: the accent as an area, and lettering that reads on it. Bright accents (orange,
        // phosphor) get black lettering, the blue of Windows white.
        Color accent = scheme?.Accent ?? ThemeManager.Current.ActualAccentColor;
        colors[Theme.AccentFill] = Frozen(new SolidColorBrush(accent));
        colors[Theme.OnAccent] = Frozen(new SolidColorBrush(ColorSchemes.TextOn(accent)));
        if (scheme != null)
        {
            foreach (var (key, color) in ColorSchemes.AppColors(scheme))
                colors[key] = Frozen(new SolidColorBrush(color));
            foreach (var (key, color) in ColorSchemes.AppBorders(scheme))
                colors[key] = Frozen(new SolidColorBrush(color));
            foreach (var (key, (top, bottom)) in ColorSchemes.AppGradients(scheme))
                colors[key] = Frozen(new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1)));
        }
        resources.MergedDictionaries.Add(colors);
        _appColors = colors;
    }

    private static T Frozen<T>(T brush) where T : Freezable { brush.Freeze(); return brush; }
}

/// <summary>
/// Text size of the client. WPF has no setting for it, and the windows carry several hundred fixed font
/// sizes, so the size is a zoom on the content of every window: one shared transform on each window's
/// content, on context menus, tooltips and drop-downs (which live in windows of their own). Changing the
/// factor changes that one transform, and everything that is open follows.
/// </summary>
public static class UiScale
{
    private static readonly ScaleTransform _scale = new(1, 1);
    private static readonly ScaleTransform _inverse = new(1, 1);
    private static bool _hooked;
    // Smallest size each window was designed for (before any zoom)
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> _designMin = new();

    /// <summary>Current factor (1 = 100 %).</summary>
    public static double Factor => _scale.ScaleX;

    public static void Set(int percent)
    {
        double f = UiScales.Normalize(percent) / 100.0;
        _scale.ScaleX = _scale.ScaleY = f;
        _inverse.ScaleX = _inverse.ScaleY = 1 / f;
        if (Application.Current == null) return;
        foreach (Window window in Application.Current.Windows) FitMinimum(window);
    }

    /// <summary>The smallest size of a window grows with the text: what just fitted at 100 % would be cut
    /// off at 130 %. Never more than the screen offers.</summary>
    private static void FitMinimum(Window window)
    {
        var design = (Size)_designMin.GetValue(window, w => new Size(w.MinWidth, w.MinHeight));
        var area = SystemParameters.WorkArea;
        window.MinWidth = Math.Min(design.Width * Factor, area.Width);
        window.MinHeight = Math.Min(design.Height * Factor, area.Height);
    }

    /// <summary>Registers the handlers that put the zoom on every window and popup. Once, at start.</summary>
    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnWindowLoaded));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
            new RoutedEventHandler((s, _) => Zoom(s as FrameworkElement)));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent,
            new RoutedEventHandler((s, _) => Zoom(s as FrameworkElement)));
        // Drop-downs, submenus, flyouts: a Popup shows its child in a window of its own
        EventManager.RegisterClassHandler(typeof(Popup), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnPopupLoaded));
        // The raster map draws a bitmap of its own size. Zoomed it would be a stretched, blurred bitmap,
        // so it keeps its scale: the inverse transform on the control cancels the window's.
        EventManager.RegisterClassHandler(typeof(Mapsui.UI.Wpf.MapControl), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => { if (s is FrameworkElement map) map.LayoutTransform = _inverse; }));
    }

    private static void Zoom(FrameworkElement? element)
    {
        if (element != null && !ReferenceEquals(element.LayoutTransform, _scale)) element.LayoutTransform = _scale;
    }

    private static void OnPopupLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Popup popup) return;
        Zoom(popup.Child as FrameworkElement);
        popup.Opened -= OnPopupOpened;                             // the child can be set or replaced later
        popup.Opened += OnPopupOpened;
    }

    private static void OnPopupOpened(object? sender, EventArgs e) => Zoom((sender as Popup)?.Child as FrameworkElement);

    private static void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window) return;
        bool first = !ReferenceEquals((window.Content as FrameworkElement)?.LayoutTransform, _scale);
        Zoom(window.Content as FrameworkElement);
        if (first) FitWindow(window, Factor);      // before the minimum: a raised minimum widens the window by itself
        FitMinimum(window);
    }

    /// <summary>A dialog that opens centred in its design size grows or shrinks with the text, or its
    /// content would be cut off. Windows that place themselves (the main window, windows that remember
    /// their size) are left alone: their size is the user's.</summary>
    private static void FitWindow(Window window, double factor)
    {
        if (Math.Abs(factor - 1) < 0.001) return;
        if (window.WindowStartupLocation == WindowStartupLocation.Manual || window.WindowState != WindowState.Normal) return;
        var area = SystemParameters.WorkArea;

        if (window.SizeToContent is SizeToContent.Manual or SizeToContent.Height
            && !double.IsNaN(window.Width) && window.Width > 0)
        {
            double width = Math.Min(window.Width * factor, area.Width);
            window.Left -= (width - window.Width) / 2;
            window.Width = width;
        }
        if (window.SizeToContent is SizeToContent.Manual or SizeToContent.Width
            && !double.IsNaN(window.Height) && window.Height > 0)
        {
            double height = Math.Min(window.Height * factor, area.Height);
            window.Top -= (height - window.Height) / 2;
            window.Height = height;
        }
        // keep it on the screen
        if (window.Left < area.Left) window.Left = area.Left;
        if (window.Top < area.Top) window.Top = area.Top;
    }
}
