using Avalonia;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Notebook.Views;

/// <summary>
/// What a "?" search found in one cell, marked on the text surface drawing it: the spans of the cell's source it matched, the first of them
/// the one looked at where the cell is the one the search stands on. Marking moves nothing — the page goes to a match only when the search
/// steps onto it.
/// <para>
/// The list reuses a cell's controls for another cell as it scrolls, handing them a new document as it does; the marks are put back on
/// whatever document the surface is then showing, so a reused surface never keeps the last cell's marks or loses its own.
/// </para>
/// </summary>
public sealed class CellMarks
{
    private CellMarks() { }

    /// <summary>The spans to mark, in the source's offsets; empty or unset marks nothing.</summary>
    public static readonly AttachedProperty<IReadOnlyList<(int Offset, int Length)>?> SpansProperty =
        AvaloniaProperty.RegisterAttached<CellMarks, NexaTextSurface, IReadOnlyList<(int Offset, int Length)>?>("Spans");

    /// <summary>Whether the cell is the one the search stands on, so its first match is the one looked at.</summary>
    public static readonly AttachedProperty<bool> IsCurrentProperty =
        AvaloniaProperty.RegisterAttached<CellMarks, NexaTextSurface, bool>("IsCurrent");

    static CellMarks()
    {
        SpansProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => Mark(surface));
        IsCurrentProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) => Mark(surface));
        NexaTextSurface.DocumentProperty.Changed.AddClassHandler<NexaTextSurface>((surface, _) =>
        {
            if (surface.IsSet(SpansProperty)) Mark(surface);
        });
    }

    public static IReadOnlyList<(int Offset, int Length)>? GetSpans(NexaTextSurface surface) => surface.GetValue(SpansProperty);

    public static void SetSpans(NexaTextSurface surface, IReadOnlyList<(int Offset, int Length)>? spans) => surface.SetValue(SpansProperty, spans);

    public static bool GetIsCurrent(NexaTextSurface surface) => surface.GetValue(IsCurrentProperty);

    public static void SetIsCurrent(NexaTextSurface surface, bool current) => surface.SetValue(IsCurrentProperty, current);

    private static void Mark(NexaTextSurface surface)
    {
        if (GetSpans(surface) is not { Count: > 0 } spans)
        {
            surface.Stop();
            return;
        }

        surface.ShowFound([.. spans.Select(span => (span.Offset, span.Length))], GetIsCurrent(surface) ? 0 : -1);
    }
}
