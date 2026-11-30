using System.Collections.Generic;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What a paint of the content draws, in the content's own units: the laid tree, and everything drawn over it — what is being carried and
/// where it would land, the corner of the block the pointer is over, the carets, the marks, the waves under what could not be read — each
/// asked only of the stretch near what is painted. Whatever draws the content reads this and nothing under it.
/// </summary>
public sealed class ContentFrame
{
    private readonly ContentEngine _engine;

    internal ContentFrame(ContentEngine engine) => _engine = engine;

    /// <summary>What is laid out. Always something: a builder always makes a layout.</summary>
    public Laid Laid => _engine.Laid;

    /// <summary>
    /// The content laid as <paramref name="state"/> has it — with nothing picked out or shown as typed, a picture of it as it reads — through
    /// the engine's own runner, so a language that falls over costs the drawing rather than whatever asked.
    /// </summary>
    public Laid LaidOut(EditState state, bool? readOnly = null) => _engine.LaidOut(state, readOnly);

    /// <summary>What the content would read as once what is being carried is let go, and where in it what was carried stands; null when nothing is.</summary>
    public (Laid Laid, int Start, int End)? Preview => _engine.Preview;

    /// <summary>The pieces of the preview that are what is being carried, to be drawn in the accent.</summary>
    public IEnumerable<LayoutPiece> PiecesCarried() => _engine.PiecesCarried();

    /// <summary>Where what is being carried would go into stands, where its language outlines that rather than showing the result.</summary>
    public LayoutRect? Marking => _engine.Marking;

    /// <summary>The buttons in the corner of the block the pointer is over, or null where there are none.</summary>
    public Laid? Corner => _engine.Corner;

    /// <summary>Whether the pointer is on the corner's buttons: drawn whole while it is, and faint otherwise.</summary>
    public bool PointerOnCorner => _engine.PointerOnCorner;

    /// <summary>What of content a binding supplied is picked out, piece by piece — it stands for no source, so it is washed as it is drawn.</summary>
    public IReadOnlyList<LayoutPiece> PickedWhole => _engine.PickedWhole;

    /// <summary>Whether a caret is drawn at all: something holds it and may be written in.</summary>
    public bool ShowsCaret => _engine.ShowsCaret;

    /// <summary>Where the carets stand: where something carried would land, and one on every line of a block of columns.</summary>
    public IReadOnlyList<LayoutRect> CaretsShown() => _engine.CaretsShown();

    /// <summary>
    /// The stretch of the source drawn near <paramref name="painted"/>, what marks and rows are asked about; null where nothing says what is
    /// painted, or nothing laid stands near it yet.
    /// </summary>
    public (int Start, int End)? NearScreen(LayoutRect? painted) => _engine.NearScreen(painted);

    /// <summary>The rows the lines from <paramref name="from"/> to <paramref name="to"/> stand in, near what is painted: where each starts and how tall it is.</summary>
    public IReadOnlyList<(double Top, double Tall)> RowsOfLines(int from, int to, (int Start, int End) near) => _engine.RowsOfLines(from, to, near);

    /// <summary>The marks laid over the view of the document near what is painted, or null where there are none.</summary>
    public IReadOnlyList<ContentMark>? MarksNear((int Start, int End) near) => _engine.MarksNear(near);

    /// <summary>The waves under what could not be read near <paramref name="near"/>: how bad each is, and the runs it lies under.</summary>
    public IReadOnlyList<ShownWave> WavesNear(LayoutRect? near) => _engine.WavesNear(near);
}
