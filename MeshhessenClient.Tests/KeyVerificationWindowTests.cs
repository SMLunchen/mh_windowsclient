using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Google.Protobuf;
using MeshhessenClient.Models;
using MeshhessenClient.Services;
using Meshtastic.Protobufs;
using VerifyMessage = Meshtastic.Protobufs.KeyVerificationAdmin.Types.MessageType;

namespace MeshhessenClient.Tests;

/// <summary>
/// The key verification dialog cannot be exercised against two radios in CI, so its state machine is driven
/// here with the handshake steps the device would report: what the user sees in each phase and what the
/// dialog tells the device in return.
/// </summary>
public class KeyVerificationWindowTests
{
    private const byte Start1 = 0x94;
    private const byte Start2 = 0xC3;
    private const uint Me = 0x11, A = 0xA1;

    private static (MeshtasticProtocolService svc, FakeConnectionService fake) Setup()
    {
        var fake = new FakeConnectionService(ConnectionType.Tcp);
        var svc = new MeshtasticProtocolService(fake);
        var payload = new FromRadio { MyInfo = new MyNodeInfo { MyNodeNum = Me } }.ToByteArray();
        var frame = new byte[4 + payload.Length];
        frame[0] = Start1;
        frame[1] = Start2;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        Array.Copy(payload, 0, frame, 4, payload.Length);
        fake.Receive(frame);
        return (svc, fake);
    }

    private static KeyVerificationAdmin LastRequest(FakeConnectionService fake) =>
        AdminMessage.Parser.ParseFrom(
            ToRadio.Parser.ParseFrom(fake.Written[^1].AsSpan(4).ToArray()).Packet.Decoded.Payload).KeyVerification;

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private static string VisibleText(Window w) => string.Join("\n",
        Descendants<TextBlock>(w).Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text));

    private static List<Button> VisibleButtons(Window w) =>
        Descendants<Button>(w).Where(b => b.Visibility == Visibility.Visible).ToList();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void Started_here_asks_for_the_number_then_for_the_code_comparison()
    {
        WpfTestApp.Run(() =>
        {
            var (svc, fake) = Setup();
            var w = new KeyVerificationWindow(svc, A, "Anna");
            (uint Id, string Name)? verified = null;
            w.Verified += (id, name) => verified = (id, name);

            w.StartAsync().GetAwaiter().GetResult();
            Assert.Equal((VerifyMessage.InitiateVerification, A), (LastRequest(fake).MessageType, LastRequest(fake).RemoteNodenum));
            Assert.Contains("Anna", VisibleText(w));
            Assert.Single(VisibleButtons(w));                                  // only "cancel" while waiting

            // The other node answered: the number box appears.
            w.OnEvent(new KeyVerificationEvent(KeyVerificationStep.NumberRequest, 77, "Anna", 0, true, null));
            var box = Descendants<TextBox>(w).Single();
            Assert.Equal(Visibility.Visible, box.Visibility);
            Assert.True(box.IsEnabled);

            // The number goes to the device as typed; leading zeros need not be entered (000 012).
            int sentBefore = fake.Written.Count;
            box.Text = "12";
            Click(VisibleButtons(w)[0]);
            Assert.Equal(sentBefore + 1, fake.Written.Count);
            Assert.Equal((VerifyMessage.ProvideSecurityNumber, 77UL, 12u),
                (LastRequest(fake).MessageType, LastRequest(fake).Nonce, LastRequest(fake).SecurityNumber));

            // A step of another session is ignored.
            w.OnEvent(new KeyVerificationEvent(KeyVerificationStep.Final, 9999, "Mallory", 0, true, "XXXX YYYY"));
            Assert.DoesNotContain("XXXX YYYY", VisibleText(w));

            // The device accepted the number and delivers the code.
            w.OnEvent(new KeyVerificationEvent(KeyVerificationStep.Final, 77, "Anna", 0, true, "CCCC DDDD"));
            Assert.Contains("CCCC DDDD", VisibleText(w));
            var buttons = VisibleButtons(w);
            Assert.Equal(3, buttons.Count);                                    // match, differ, cancel

            Click(buttons[0]);
            Assert.Equal((VerifyMessage.DoVerify, 77UL), (LastRequest(fake).MessageType, LastRequest(fake).Nonce));
            Assert.True(w.IsFinished);
            Assert.Equal((A, "Anna"), verified);

            // A finished dialog has nothing to cancel on the device.
            int sentAfter = fake.Written.Count;
            w.Close();
            Assert.Equal(sentAfter, fake.Written.Count);
        });
    }

    [Fact]
    public void Empty_number_is_not_sent()
    {
        WpfTestApp.Run(() =>
        {
            var (svc, fake) = Setup();
            var w = new KeyVerificationWindow(svc, A, "Anna");
            w.OnEvent(new KeyVerificationEvent(KeyVerificationStep.NumberRequest, 77, "Anna", 0, true, null));
            int sentBefore = fake.Written.Count;
            Descendants<TextBox>(w).Single().Text = "";
            Click(VisibleButtons(w)[0]);
            Assert.Equal(sentBefore, fake.Written.Count);
            Assert.False(w.IsFinished);
            w.Close();
        });
    }

    [Fact]
    public void Started_by_the_other_node_shows_our_number_and_lets_the_user_reject()
    {
        WpfTestApp.Run(() =>
        {
            var (svc, fake) = Setup();
            var w = new KeyVerificationWindow(svc, 0, "?");
            bool verified = false;
            w.Verified += (_, _) => verified = true;

            w.OnEvent(new KeyVerificationEvent(KeyVerificationStep.NumberInform, 55, "Ben", 42_001, false, null));
            var text = VisibleText(w);
            Assert.Contains("042 001", text);
            Assert.Contains("Ben", text);                                      // the device's name for the node
            Assert.Single(VisibleButtons(w));

            w.OnEvent(new KeyVerificationEvent(KeyVerificationStep.Final, 55, "Ben", 0, false, "01oo 24PO"));
            Assert.Contains("01oo 24PO", VisibleText(w));
            Assert.DoesNotContain("042 001", VisibleText(w));

            Click(VisibleButtons(w)[1]);                                       // "codes differ"
            Assert.Equal(VerifyMessage.DoNotVerify, LastRequest(fake).MessageType);
            Assert.True(w.IsFinished);
            Assert.False(verified);
            w.Close();
        });
    }

    [Fact]
    public void Closing_an_open_session_cancels_it_on_the_device()
    {
        WpfTestApp.Run(() =>
        {
            var (svc, fake) = Setup();
            var w = new KeyVerificationWindow(svc, 0, "?");
            w.OnEvent(new KeyVerificationEvent(KeyVerificationStep.NumberInform, 55, "Ben", 42_001, false, null));
            w.Close();
            Assert.Equal((VerifyMessage.DoNotVerify, 55UL), (LastRequest(fake).MessageType, LastRequest(fake).Nonce));
        });
    }

    [Fact]
    public void Missing_code_and_refusal_are_said_plainly()
    {
        WpfTestApp.Run(() =>
        {
            var (svc, _) = Setup();

            // We started it, but the client holds no key for the other node: no code can be computed.
            var noCode = new KeyVerificationWindow(svc, A, "Anna");
            noCode.OnEvent(new KeyVerificationEvent(KeyVerificationStep.NumberRequest, 77, "Anna", 0, true, null));
            noCode.OnEvent(new KeyVerificationEvent(KeyVerificationStep.Final, 77, "Anna", 0, true, null));
            Assert.Equal(3, VisibleButtons(noCode).Count);                     // the user can still decide
            Assert.False(noCode.IsFinished);
            noCode.Close();

            var licensed = new KeyVerificationWindow(svc, A, "Anna");
            licensed.OnEvent(new KeyVerificationEvent(KeyVerificationStep.Unavailable, 0, "", 0, false, null));
            Assert.True(licensed.IsFinished);
            Assert.Single(VisibleButtons(licensed));
            licensed.Close();
        });
    }

    [Fact]
    public void Firmware_assistant_has_the_bootloader_controls()
    {
        WpfTestApp.Run(() =>
        {
            var w = new FirmwareUpdateWindow(new NoDeviceHost());
            foreach (var name in new[] { "DevBootloaderLabel", "DevBootloaderText", "BootloaderOfferBox", "BootloaderWarnBox", "Esp32SerialText" })
                Assert.NotNull(w.FindName(name));
            // No device, no bootloader row: the screen stays as it was before the field existed.
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)w.FindName("DevBootloaderText")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)w.FindName("BootloaderOfferBox")).Visibility);
            w.Close();
        });
    }

    private sealed class NoDeviceHost : IFirmwareUpdateHost
    {
        public MeshtasticProtocolService? Protocol => null;
        public bool IsConnected => false;
        public ConnectionParameters? ConnectionParams => null;
        public Task DisconnectForFirmwareUpdateAsync() => Task.CompletedTask;
        public void ReconnectAfterFirmwareUpdate() { }
        public void SetAutoReconnectSuppressed(bool suppressed) { }
    }
}
