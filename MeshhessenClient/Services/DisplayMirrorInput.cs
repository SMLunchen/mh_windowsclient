using System.Windows.Input;

namespace MeshhessenClient.Services;

/// <summary>
/// Maps PC input onto the device's input events for the display mirror's remote control (as the Android
/// app's mirror does): arrow keys / Enter / Esc are navigation codes, typed text and Backspace / Tab travel
/// as characters (ANYKEY + kb_char), a click on the mirrored image is a touch at panel coordinates.
/// </summary>
public static class DisplayMirrorInput
{
    /// <summary>LVGL's backspace and next-focus key values, sent as characters so a text field deletes /
    /// moves on instead of the UI navigating back.</summary>
    public const uint CharBackspace = 8, CharTab = 9;

    /// <summary>Navigation event for a key, or null when the key is not one.</summary>
    public static uint? NavigationEvent(Key key) => key switch
    {
        Key.Up     => MeshtasticProtocolService.InputUp,
        Key.Down   => MeshtasticProtocolService.InputDown,
        Key.Left   => MeshtasticProtocolService.InputLeft,
        Key.Right  => MeshtasticProtocolService.InputRight,
        Key.Enter  => MeshtasticProtocolService.InputSelect,
        Key.Escape => MeshtasticProtocolService.InputBack,
        _ => null,
    };

    /// <summary>Character a control key stands for (Backspace, Tab), or null.</summary>
    public static uint? ControlChar(Key key) => key switch
    {
        Key.Back => CharBackspace,
        Key.Tab  => CharTab,
        _ => null,
    };

    /// <summary>Unicode code points of typed text, surrogate pairs joined, control characters dropped
    /// (Enter, Backspace and Tab also raise text input — they are sent from the key event already).</summary>
    public static IEnumerable<uint> CodePoints(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        for (int i = 0; i < text.Length; i++)
        {
            int cp;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }
            else cp = text[i];
            if (cp >= 32 && cp != 127) yield return (uint)cp;
        }
    }

    /// <summary>Scale a position on the rendered (scaled) mirror image back to panel pixels, clamped to the
    /// panel. Null when the image has no size yet.</summary>
    public static (uint X, uint Y)? ToPanel(double x, double y, double renderWidth, double renderHeight, int panelWidth, int panelHeight)
    {
        if (renderWidth <= 0 || renderHeight <= 0 || panelWidth <= 0 || panelHeight <= 0) return null;
        int px = (int)(x / renderWidth * panelWidth);
        int py = (int)(y / renderHeight * panelHeight);
        return ((uint)Math.Clamp(px, 0, panelWidth - 1), (uint)Math.Clamp(py, 0, panelHeight - 1));
    }
}
