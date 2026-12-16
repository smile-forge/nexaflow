namespace Nexaflow.Shell.Platform;

/// <summary>
/// Screen readers answered by Nexaflow's own bridge rather than by Avalonia's: every control as Avalonia's bridge gives it, and the
/// text surfaces read as documents a range at a time, which Avalonia's bridge has no pattern for.
/// </summary>
public interface IAccessibilityBridge
{
    /// <summary>
    /// Answers for every top level the app opens from now on — its windows, and the popups its menus, flyouts and drop-downs open
    /// in. Called once, on the UI thread, before the first window.
    /// </summary>
    void FollowEveryTopLevel();
}
