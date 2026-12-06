using Avalonia.Controls;

namespace Nexaflow.Features.Markdown.Views;

/// <summary>
/// Work the Markdown page puts off until the next layout pass has placed what was just shown — a half just given its column has no layout to
/// be anywhere in, nor to take the focus or bring a match onto, until then. A feature has no dispatcher of its own to post to; its view has
/// this.
/// </summary>
internal static class NextLayout
{
    /// <summary>Runs <paramref name="action"/> once, after <paramref name="control"/>'s next layout pass — asked for here, so there is one.</summary>
    public static void Then(Control control, Action action)
    {
        void Once(object? sender, EventArgs e)
        {
            control.LayoutUpdated -= Once;
            action();
        }

        control.LayoutUpdated += Once;
        control.InvalidateArrange();
    }
}
