using Nexaflow.Visuals.Avalonia.Common.Input;

namespace Nexaflow.Visuals.Avalonia.Common.Theming;

/// <summary>
/// Whether controls move to show what changed — a selection's wash fading in, a sort's chevron turning, columns sliding aside
/// for one being dragged. The system's own setting (<see cref="SystemInput"/>) decides it until something sets it, so a reader
/// who has turned animation off sees none here either; a test, or the shell, may set it outright. A plain switch with a
/// <see cref="Changed"/> event, as <see cref="BackgroundAnimationPolicy"/> is for scenes: controls follow it live.
/// </summary>
public static class MotionPolicy
{
    private static bool? _enabled;

    /// <summary>Raised when <see cref="Enabled"/> changes.</summary>
    public static event EventHandler? Changed;

    /// <summary>Whether controls animate their changes.</summary>
    public static bool Enabled
    {
        get => _enabled ??= SystemInput.Current.AnimatesChanges;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>
    /// How long a small change takes to show: long enough to be seen as a movement, short enough never to stand between a
    /// reader and what they asked for.
    /// </summary>
    public static TimeSpan Brief { get; } = TimeSpan.FromMilliseconds(120);
}
