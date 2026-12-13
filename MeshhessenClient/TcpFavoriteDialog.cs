using System.Windows;
using System.Windows.Controls;

namespace MeshhessenClient;

/// <summary>Names a network address for the favourites of the connection bar, or removes it again.</summary>
public class TcpFavoriteDialog : Window
{
    private readonly TextBox _alias;

    /// <summary>The name the user gave; may be empty (the address then stands for itself).</summary>
    public string Alias => _alias.Text.Trim();

    /// <summary>True when the user chose to remove the favourite.</summary>
    public bool Remove { get; private set; }

    private static string Loc(string key) =>
        Application.Current.TryFindResource(key) as string ?? key;

    public TcpFavoriteDialog(string address, string currentAlias, bool isFavorite)
    {
        Title = Loc("StrTcpFavoriteTitle");
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ModernWpf.Controls.Primitives.WindowHelper.SetUseModernWindowStyle(this, true);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock
        {
            Text = address,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 12),
        });
        panel.Children.Add(new TextBlock
        {
            Text = Loc("StrTcpFavoriteAlias"),
            Opacity = 0.75,
            Margin = new Thickness(0, 0, 0, 4),
        });
        _alias = new TextBox { Text = currentAlias, MaxLength = 40, Padding = new Thickness(8) };
        panel.Children.Add(_alias);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        var save = new Button { Content = Loc("StrSave"), MinWidth = 90, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
        save.Click += (_, _) => { DialogResult = true; Close(); };
        buttons.Children.Add(save);
        if (isFavorite)
        {
            var remove = new Button { Content = Loc("StrTcpFavoriteRemove"), MinWidth = 90, Margin = new Thickness(0, 0, 10, 0) };
            remove.Click += (_, _) => { Remove = true; DialogResult = true; Close(); };
            buttons.Children.Add(remove);
        }
        buttons.Children.Add(new Button { Content = Loc("StrCancel"), MinWidth = 90, IsCancel = true });
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) => { _alias.Focus(); _alias.SelectAll(); };
    }
}
