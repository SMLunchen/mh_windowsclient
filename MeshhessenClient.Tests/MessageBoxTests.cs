using System.Windows;
using ClientMessageBox = MeshhessenClient.MessageBox;

namespace MeshhessenClient.Tests;

/// <summary>
/// The client's own message box takes the place of the one Windows draws (which follows neither colour
/// scheme nor text size). It has to answer exactly as the original does, because about 150 existing calls
/// rely on it: which buttons a kind of box has, what Enter and closing the box mean.
/// </summary>
public class MessageBoxTests
{
    [Fact]
    public void Each_kind_of_box_has_the_buttons_of_the_original()
    {
        Assert.Equal(new[] { MessageBoxResult.OK },
            ClientMessageBox.ButtonsOf(MessageBoxButton.OK).Select(b => b.Result));
        Assert.Equal(new[] { MessageBoxResult.OK, MessageBoxResult.Cancel },
            ClientMessageBox.ButtonsOf(MessageBoxButton.OKCancel).Select(b => b.Result));
        Assert.Equal(new[] { MessageBoxResult.Yes, MessageBoxResult.No },
            ClientMessageBox.ButtonsOf(MessageBoxButton.YesNo).Select(b => b.Result));
        Assert.Equal(new[] { MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel },
            ClientMessageBox.ButtonsOf(MessageBoxButton.YesNoCancel).Select(b => b.Result));
    }

    /// <summary>Esc and the close button: OK for a box with only OK, Cancel where there is one, and no way
    /// out of a Yes/No box. A question that deletes something must not be answered by closing it.</summary>
    [Fact]
    public void Closing_a_box_answers_as_the_original_does()
    {
        static MessageBoxResult? Closing(MessageBoxButton kind)
        {
            var cancel = ClientMessageBox.ButtonsOf(kind).Where(b => b.IsCancel).ToList();
            return cancel.Count == 0 ? null : cancel.Single().Result;
        }

        Assert.Equal(MessageBoxResult.OK, Closing(MessageBoxButton.OK));
        Assert.Equal(MessageBoxResult.Cancel, Closing(MessageBoxButton.OKCancel));
        Assert.Equal(MessageBoxResult.Cancel, Closing(MessageBoxButton.YesNoCancel));
        Assert.Null(Closing(MessageBoxButton.YesNo));
    }

    [Fact]
    public void Enter_presses_the_named_button_or_the_first()
    {
        Assert.Equal(MessageBoxResult.Yes, ClientMessageBox.DefaultOf(MessageBoxButton.YesNo, MessageBoxResult.None));
        Assert.Equal(MessageBoxResult.No, ClientMessageBox.DefaultOf(MessageBoxButton.YesNo, MessageBoxResult.No));
        Assert.Equal(MessageBoxResult.OK, ClientMessageBox.DefaultOf(MessageBoxButton.OK, MessageBoxResult.Cancel));   // not a button of this box
        Assert.Equal(MessageBoxResult.Cancel, ClientMessageBox.DefaultOf(MessageBoxButton.OKCancel, MessageBoxResult.Cancel));
    }

    [Fact]
    public void Signs_take_their_colour_from_the_vocabulary_and_the_button_texts_exist_in_both_languages()
    {
        Assert.Null(ClientMessageBox.SignOf(MessageBoxImage.None));
        foreach (var icon in new[] { MessageBoxImage.Error, MessageBoxImage.Warning, MessageBoxImage.Information, MessageBoxImage.Question })
        {
            var sign = ClientMessageBox.SignOf(icon);
            Assert.NotNull(sign);
            Assert.Contains(sign!.Value.ColorKey, MeshhessenClient.Services.Theme.AllKeys);
        }
        Assert.Equal(MeshhessenClient.Services.Theme.Alert, ClientMessageBox.SignOf(MessageBoxImage.Stop)!.Value.ColorKey);
        Assert.Equal(MeshhessenClient.Services.Theme.Warn, ClientMessageBox.SignOf(MessageBoxImage.Exclamation)!.Value.ColorKey);

        string root = AppContext.BaseDirectory;
        var dir = new DirectoryInfo(root);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MeshhessenClient.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        foreach (var language in new[] { "de", "en" })
        {
            string dictionary = File.ReadAllText(Path.Combine(dir!.FullName, "MeshhessenClient", "Resources", $"Strings.{language}.xaml"));
            foreach (var kind in Enum.GetValues<MessageBoxButton>())
                foreach (var (_, labelKey, _) in ClientMessageBox.ButtonsOf(kind))
                    Assert.Contains($"x:Key=\"{labelKey}\"", dictionary);
        }
    }
}
