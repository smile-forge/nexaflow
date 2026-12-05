namespace Nexaflow.Shell.Platform;

/// <summary>
/// One window's placement as the user means it (<see cref="PlacementIntent"/>), kept current from what the window is told — a
/// drag or resize the user finished, a minimise, maximise or restore, the displays going and coming back — and acted on: opening
/// the window at a saved placement, and putting it back on its monitor once the displays return it.
/// <para>
/// Behind a seam because only the window system can say which moves were the user's: Avalonia reports where a window is, not
/// whether the user or the system put it there, and a monitor going to sleep moves every window on it.
/// </para>
/// </summary>
public interface IWindowPlacement
{
    /// <summary>Where the user means the window to be; null until it has been shown or opened at a placement.</summary>
    WindowPlacement? Intended { get; }

    /// <summary>Opens the window at <paramref name="placement"/>, fitted to the monitors attached, when it is first shown.
    /// Call before <c>Show</c>.</summary>
    void OpenAt(WindowPlacement placement);

    /// <summary>Sizes the window where <paramref name="placement"/> would open it — over the monitor's work area when it opens
    /// maximised — without showing or activating it: for a window built out of sight, which lays out at the size it will be
    /// shown at. Call before <c>Show</c>.</summary>
    void SizeUnseenAt(WindowPlacement placement);

    /// <summary>Shows the window at <paramref name="placement"/>, fitted to the monitors attached now.</summary>
    void ShowAt(WindowPlacement placement);
}
