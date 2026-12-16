namespace Nexaflow.Visuals.Avalonia.Common.Input;

/// <summary>
/// What the user's operating system answers about input and motion that Avalonia does not: how far a notch of the wheel
/// scrolls, whether windows animate what changes in them, and whether the button the user knows as the right one is held — a
/// drag's own event says which keys are down but not which button drags. The app hands its system's answer to
/// <see cref="SystemInput.Use"/> as it starts.
/// </summary>
public interface ISystemInput
{
    /// <summary>The lines a notch of the wheel scrolls, or -1 for a page at a time.</summary>
    int WheelScrollLines { get; }

    /// <summary>Whether the user lets windows animate what changes in them.</summary>
    bool AnimatesChanges { get; }

    /// <summary>Whether the button the user knows as the right one is down, wherever the physical buttons are swapped.</summary>
    bool IsRightButtonHeld { get; }
}
