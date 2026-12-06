using Avalonia.Controls;

using Nexaflow.Features.Markdown.ViewModels;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Markdown.Views;

/// <summary>
/// Holds the two halves of a Markdown page at the same place in the document. In the split, whichever one the reader moves says which
/// character it now starts at, and the other is put there too; across a change of view, the halves that arrive are put where the reader was.
/// A place in the source is what carries across, since it is the only thing the two agree on — ten lines of a diagram's source are one
/// picture, and a paragraph that wraps twice in the raw box wraps once in the rendered one.
/// </summary>
/// <param name="source">The raw source half.</param>
/// <param name="rendered">The rendered half.</param>
/// <param name="page">The page both stand on, whose layout passes the halves' moves come out of.</param>
internal sealed class SplitPairing(NexaTextSurface source, NexaTextSurface rendered, Control page)
{
    /// <summary>Whether a half is being put where the other one stands, so its own report is not read as the reader moving.</summary>
    private bool _pairing;

    /// <summary>Whether the half of the split the reader moved last is the raw box.</summary>
    public bool LedBySource { get; private set; }

    /// <summary>
    /// A half moved: in the split, the other is put beside it. A move this made itself is not the reader's, and is passed over.
    /// </summary>
    /// <param name="fromSource">Which half moved.</param>
    /// <param name="split">Whether both halves are showing.</param>
    public void Moved(bool fromSource, bool split)
    {
        if (_pairing || !split) return;

        LedBySource = fromSource;

        var at = fromSource ? source.ShownFrom : rendered.ShownFrom;
        if (at >= 0) WhilePairing(() => PutBeside(at, fromSource));
    }

    /// <summary>
    /// Where the reader is, as a place in the source: the top of whichever half is showing — in the split, the one they moved last — or -1
    /// where it has no layout to be anywhere in. Read before a change of view lays the halves out again.
    /// </summary>
    public int ReaderAt(MarkdownViewMode laidOut) => laidOut switch
    {
        MarkdownViewMode.Source => source.ShownFrom,
        MarkdownViewMode.Split when LedBySource => source.ShownFrom,
        _ => rendered.ShownFrom,
    };

    /// <summary>
    /// Puts the halves a change of view has just shown at <paramref name="at"/>, where the reader was before it — a half that has been out of
    /// sight, or laid again at another width, is otherwise wherever it was left, which is usually the top. In the split the half the reader
    /// came from is put there and the other beside it.
    /// </summary>
    /// <param name="at">Where the reader was, as a place in the source.</param>
    /// <param name="fromSource">Whether the reader came from the raw box rather than the rendered half.</param>
    /// <param name="mode">What is showing now.</param>
    public void ArriveAt(int at, bool fromSource, MarkdownViewMode mode)
    {
        if (at < 0) return;

        WhilePairing(() =>
        {
            switch (mode)
            {
                case MarkdownViewMode.Source:
                    source.ShowFrom(at);
                    break;

                case MarkdownViewMode.Rendered:
                    rendered.ShowFrom(at);
                    break;

                default:
                    LedBySource = fromSource;
                    if (fromSource) source.ShowFrom(at);
                    else            rendered.ShowFrom(at);

                    PutBeside(at, fromSource);
                    break;
            }
        });
    }

    /// <summary>Puts the half that did not move beside <paramref name="at"/>, where the one that did now stands.</summary>
    private void PutBeside(int at, bool fromSource)
    {
        var block = rendered.BlockAt(at);
        var mine = fromSource ? source.ShowsAtOnce(block) : rendered.ShowsWhole(block);
        var theirs = fromSource ? rendered.ShowsWhole(block) : source.ShowsAtOnce(block);

        // Lines carry across while both halves show the block as lines. Where one of them draws it far bigger than the other writes it — a
        // diagram a page and a half tall from ten lines of source — no place inside it answers to a place inside the other, and only its
        // edges mean anything to both.
        if (!mine && theirs)
        {
            // What the reader wants beside a drawing they are partway down is the whole of the short source it was made from, however far
            // into it they have read.
            at = block.Start;
        }
        else if (mine && !theirs && at > block.Start)
        {
            // And the other way about: past the first line of that source, the drawing it makes is behind the reader, so what both halves can
            // still mean is the block after it.
            if (rendered.BlockAfter(at) is { Length: > 0 } next) at = next.Start;
        }

        if (fromSource) rendered.ShowFrom(at);
        else            source.ShowFrom(at);
    }

    /// <summary>Moves a half while holding the halves apart, so the report its move makes is not read as the reader moving it.</summary>
    private void WhilePairing(Action move)
    {
        _pairing = true;
        try
        {
            move();
        }
        finally
        {
            // The half just moved says so on the layout pass that move causes, and that report is this one's own doing rather than the
            // reader's: the halves let go of each other once that pass is done.
            NextLayout.Then(page, () => _pairing = false);
        }
    }
}
