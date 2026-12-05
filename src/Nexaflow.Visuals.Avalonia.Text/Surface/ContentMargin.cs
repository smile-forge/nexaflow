using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// Something drawn beside a surface's page in step with the lines on it — their numbers, a breakpoint, a fold's handle, a line picked out — one
/// of a stack the surface keeps on each side of the page (<see cref="NexaTextSurface.LeadingMargins"/>, <see cref="NexaTextSurface.TrailingMargins"/>).
///
/// <para>
/// <strong>The lines are the engine's; what stands beside them is the margin's.</strong> Which lines stand on the page, and where their rows
/// are, only what laid them can say (<see cref="NexaTextSurface.LinesShown"/>). Nothing of a margin is in the content, so nothing in it is a
/// place for a caret, a stretch to pick out or copy, or something a search finds. What it draws for a line, and what a press on one means, are
/// its own — and a margin that picks lines out asks the surface to, so what is picked out is the content's.
/// </para>
/// <para>
/// The surface says when the lines on its page may have moved — scrolled, laid again, written in — and the margin is measured and drawn again
/// from where they now stand, each line's top counted from the margin's own.
/// </para>
/// </summary>
public abstract class ContentMargin : Control
{
    protected ContentMargin() => ClipToBounds = true;

    /// <summary>The surface it stands beside, or null while it stands beside none.</summary>
    protected NexaTextSurface? Surface { get; private set; }

    /// <summary>Stands beside <paramref name="surface"/>, or beside none.</summary>
    internal void Beside(NexaTextSurface? surface)
    {
        Surface = surface;
        LinesMoved();
    }

    /// <summary>The lines on the page may have moved, or what is written changed: measured and drawn again.</summary>
    internal void LinesMoved()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    public sealed override void Render(DrawingContext context)
    {
        if (Surface is not { } surface) return;

        // Where the surface's top stands in this margin's own frame, which is where its lines are counted from.
        var shift = Shift(surface);

        Draw(context, [.. surface.LinesShown().Select(line => line with { Top = line.Top + shift })]);
    }

    /// <summary>What it draws for <paramref name="lines"/>, the lines on the page, each line's top in this margin's own frame.</summary>
    protected abstract void Draw(DrawingContext drawing, IReadOnlyList<ShownLine> lines);

    /// <summary>The line on the page standing at <paramref name="y"/> in this margin's own frame, its top in that frame — or null where none does.</summary>
    protected ShownLine? LineAt(double y)
    {
        if (Surface is not { } surface) return null;

        var shift = Shift(surface);

        foreach (var line in surface.LinesShown())
            if (y >= line.Top + shift && y < line.Top + shift + line.Height) return line with { Top = line.Top + shift };

        return null;
    }

    /// <summary>How far down this margin's frame the surface's top stands.</summary>
    private double Shift(NexaTextSurface surface) => surface.TranslatePoint(default, this)?.Y ?? 0;
}
