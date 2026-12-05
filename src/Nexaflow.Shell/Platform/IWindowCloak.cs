namespace Nexaflow.Shell.Platform;

/// <summary>
/// Hides a window from sight while it is shown as far as the window system and Avalonia are concerned — it lays out and draws —
/// and keeps it from being activated: what a resident app's ready window is while it waits to be claimed.
/// </summary>
public interface IWindowCloak
{
    /// <summary>Hides the window from the screen and from the window switcher, or shows it again.</summary>
    void Cloak(bool cloaked);

    /// <summary>Lets the window be activated, or stops it: neither a click nor a control taking focus as it loads makes it the
    /// foreground window.</summary>
    void AllowActivation(bool allowed);
}
