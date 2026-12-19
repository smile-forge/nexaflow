using Avalonia.Input;
using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Common.Input;

/// <summary>
/// The system's answer every control reads, installed by the app before its first window is built. Until one is — in a test
/// host, or on a system the app has no answer from — a notch scrolls three lines, controls animate, no drag is known to be
/// made with the right button, no modifier is held, and no native key has a name.
/// </summary>
public static class SystemInput
{
    /// <summary>The answer controls read.</summary>
    public static ISystemInput Current { get; private set; } = Unanswered.Instance;

    /// <summary>Installs <paramref name="system"/>'s answer, before anything reads it.</summary>
    public static void Use(ISystemInput system)
    {
        ArgumentNullException.ThrowIfNull(system);
        Current = system;
    }

    /// <summary>What a control does with no system to ask.</summary>
    private sealed class Unanswered : ISystemInput
    {
        public static readonly Unanswered Instance = new();

        public int WheelScrollLines => 3;
        public bool AnimatesChanges => true;
        public bool IsRightButtonHeld => false;
        public KeyModifiers HeldModifiers => KeyModifiers.None;
        public Key KeyFromNativeCode(int nativeKey, int keyData) => Key.None;
        public void TakeKeyboardBack(TopLevel window) { }
    }
}
