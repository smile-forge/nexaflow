using Avalonia.Input;
using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Common.Input;

/// <summary>
/// What the user's operating system answers about input and motion that Avalonia does not: how far a notch of the wheel
/// scrolls, whether windows animate what changes in them, and whether the button the user knows as the right one is held — a
/// drag's own event says which keys are down but not which button drags; and the keyboard as a native control in a page hands it
/// over — a key in the system's own code, and the modifiers held with it, which its own report leaves out. The app hands its
/// system's answer to <see cref="SystemInput.Use"/> as it starts.
/// </summary>
public interface ISystemInput
{
    /// <summary>The lines a notch of the wheel scrolls, or -1 for a page at a time.</summary>
    int WheelScrollLines { get; }

    /// <summary>Whether the user lets windows animate what changes in them.</summary>
    bool AnimatesChanges { get; }

    /// <summary>Whether the button the user knows as the right one is down, wherever the physical buttons are swapped.</summary>
    bool IsRightButtonHeld { get; }

    /// <summary>The modifier keys down now, as the keyboard has them while the key being handled is pressed.</summary>
    KeyModifiers HeldModifiers { get; }

    /// <summary>
    /// A key as this system's own code names it — on Windows a virtual-key code and the key data that came with it — named as
    /// Avalonia names it; <see cref="Key.None"/> for one it has no name for. A native control hosted in a page, such as a browser,
    /// hands over its keys so.
    /// </summary>
    Key KeyFromNativeCode(int nativeKey, int keyData);

    /// <summary>
    /// Gives the keyboard back to <paramref name="window"/> itself from a native window hosted in it, such as a browser: the system
    /// keeps sending keys to the hosted window the person last typed in, however Avalonia moves its own focus, until it is told.
    /// </summary>
    void TakeKeyboardBack(TopLevel window);
}
