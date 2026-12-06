using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>
/// Work a view puts off until it can be done: until the next layout pass has placed what was just shown — a field still
/// hidden cannot take the focus, a row not yet made cannot be scrolled to — or until the UI thread is free of whatever
/// callback the platform is in now. A feature has no dispatcher of its own to post to; its view has these.
/// </summary>
internal static class Deferred
{
    /// <summary>Runs <paramref name="action"/> once, after <paramref name="control"/>'s next layout pass.</summary>
    public static void AfterLayout(Control control, Action action)
    {
        void Once(object? sender, EventArgs e)
        {
            control.LayoutUpdated -= Once;
            action();
        }

        control.LayoutUpdated += Once;
        control.InvalidateArrange();
    }

    /// <summary>
    /// Runs <paramref name="action"/> as soon as the UI thread is free of what it is in now — a platform callback, say,
    /// that must return before anything is asked of the user. A timer rather than the next frame: an idle window draws no
    /// next frame until something else changes on screen.
    /// </summary>
    public static void Soon(Action action)
        => DispatcherTimer.RunOnce(action, TimeSpan.FromMilliseconds(1), DispatcherPriority.Input);
}
