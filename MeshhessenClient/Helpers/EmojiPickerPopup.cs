using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace MeshhessenClient.Helpers;

/// <summary>The emoji picker (#92, #94): the full Emoji.Wpf catalogue (Unicode 15, the same data that renders the
/// bubbles) by category, a name search, the 32 quick reactions and the recently used ones. One popup for three
/// callers — the tap-back reaction on a message, and the 😀 button of the two message inputs.</summary>
public static class EmojiPickerPopup
{
    private const int MaxRecent = 24;
    private const int MaxSearchHits = 160;
    private static readonly List<string> Recent = new();

    public static Popup Show(UIElement? placementTarget, Func<string, string> loc, Action<string> onPick,
                             PlacementMode placement = PlacementMode.MousePoint)
    {
        var popup = new Popup
        {
            StaysOpen = false,
            AllowsTransparency = true,
            Placement = placement,
            PlacementTarget = placementTarget,
        };

        var border = new Border
        {
            Background = Res("SystemControlBackgroundChromeMediumLowBrush") ?? Brushes.White,
            BorderBrush = Res("SystemControlForegroundBaseLowBrush") ?? Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.3 },
            Width = 436,
        };

        var root = new DockPanel();
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 6), ToolTip = loc("StrEmojiSearch") };
        ModernWpf.Controls.Primitives.ControlHelper.SetPlaceholderText(search, loc("StrEmojiSearch"));
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);

        var tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(tabs, Dock.Top);
        root.Children.Add(tabs);

        var grid = new WrapPanel();
        var scroll = new ScrollViewer
        {
            Content = grid, Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        root.Children.Add(scroll);

        void Fill(IEnumerable<string> emojis)
        {
            grid.Children.Clear();
            foreach (var e in emojis)
            {
                var text = e;
                var btn = new Button
                {
                    Content = new Emoji.Wpf.TextBlock { Text = text, FontSize = 22, VerticalAlignment = VerticalAlignment.Center },
                    Padding = new Thickness(2), Margin = new Thickness(1), Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0), Cursor = Cursors.Hand, MinWidth = 38, MinHeight = 38,
                    ToolTip = NameOf(text),
                };
                btn.Click += (_, _) =>
                {
                    popup.IsOpen = false;
                    Remember(text);
                    onPick(text);
                };
                grid.Children.Add(btn);
            }
            scroll.ScrollToTop();
        }

        // Category buttons: recent · quick reactions · one per Emoji.Wpf group
        void AddTab(string glyph, string tip, Func<IEnumerable<string>> source)
        {
            var b = new Button
            {
                Content = new Emoji.Wpf.TextBlock { Text = glyph, FontSize = 16 },
                ToolTip = tip, Padding = new Thickness(3), Margin = new Thickness(0, 0, 2, 2),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, MinWidth = 32,
            };
            b.Click += (_, _) => { search.Text = string.Empty; Fill(source()); };
            tabs.Children.Add(b);
        }
        AddTab("\U0001F552", loc("StrEmojiRecent"), () => Recent.ToList());                 // 🕒
        AddTab("⚡", loc("StrEmojiQuick"), () => EmojiPalette.Reactions);               // ⚡
        foreach (var group in Catalog.Groups)
        {
            var g = group;
            AddTab(g.Icon, g.Name, () => g.Emojis);
        }

        search.TextChanged += (_, _) =>
        {
            var q = search.Text.Trim();
            if (q.Length == 0) { Fill(Recent.Count > 0 ? Recent.ToList() : EmojiPalette.Reactions); return; }
            Fill(Catalog.Search(q, MaxSearchHits));
        };

        Fill(Recent.Count > 0 ? Recent.ToList() : EmojiPalette.Reactions);
        border.Child = root;
        popup.Child = border;
        popup.IsOpen = true;
        popup.Opened += (_, _) => search.Focus();
        search.Focus();
        return popup;
    }

    private static void Remember(string emoji)
    {
        Recent.Remove(emoji);
        Recent.Insert(0, emoji);
        if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
    }

    private static Brush? Res(string key) => Application.Current?.TryFindResource(key) as Brush;

    private static string NameOf(string emoji) =>
        Emoji.Wpf.EmojiData.LookupByText.TryGetValue(emoji, out var e) ? e.Name : emoji;

    /// <summary>The Emoji.Wpf catalogue flattened to what the picker needs (base emoji only, no skin-tone variants).</summary>
    public static class Catalog
    {
        public sealed record Group(string Name, string Icon, IReadOnlyList<string> Emojis);

        private static IReadOnlyList<Group>? _groups;

        public static IReadOnlyList<Group> Groups => _groups ??= Emoji.Wpf.EmojiData.AllGroups
            .Select(g => new Group(g.Name, g.Icon, g.EmojiList.Select(e => e.Text).ToList()))
            .Where(g => g.Emojis.Count > 0)
            .ToList();

        public static int Count => Groups.Sum(g => g.Emojis.Count);

        /// <summary>Emoji whose (English) name contains <paramref name="query"/>, or the typed emoji itself.</summary>
        public static IReadOnlyList<string> Search(string query, int max)
        {
            var q = query.Trim();
            if (q.Length == 0) return Array.Empty<string>();
            var hits = new List<string>();
            foreach (var e in Emoji.Wpf.EmojiData.AllEmoji)
            {
                if (hits.Count >= max) break;
                if (e.Text == q || (e.Name?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                    hits.Add(e.Text);
            }
            return hits;
        }
    }
}
