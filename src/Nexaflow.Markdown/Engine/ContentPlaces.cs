using System.Collections.Generic;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// Going to a place in the content — a stretch of its source, a line, a heading, a reference somebody saved — and the blocks it is written
/// in, which two showings of one document agree about whatever else they disagree about.
/// <para>
/// <strong>Going somewhere is the engine's; bringing it onto a screen is whatever holds the content's.</strong> Content that scrolls itself
/// is moved by the engine; content shown whole says which stretch its holder must bring onto its screen (<see cref="ContentChanged.Bring"/>).
/// </para>
/// </summary>
public sealed class ContentPlaces
{
    private readonly ContentEngine _engine;

    internal ContentPlaces(ContentEngine engine) => _engine = engine;

    /// <summary>Picks out <paramref name="what"/>, where <paramref name="choose"/> says so, and brings it onto the page; false where nothing draws it.</summary>
    public bool Go((int Start, int Length) what, bool choose = true) => _engine.ShowPlace(what, choose);

    /// <summary>Goes to a line, counting from one — and to the whole of whatever drew it, where a line is inside a picture.</summary>
    public bool Line(int line) => _engine.GoToLine(line);

    /// <summary>
    /// Goes where a deep link leads (<see cref="ContentPath"/>) — a heading by the name it answers to, and what the link says under it in its
    /// section — or as far as it still does, and says whether the document had any of it.
    /// </summary>
    public bool Path(ContentPath path) => _engine.GoToPath(path);

    /// <summary>Every heading of the document's own laid, in the order written — what an outline of it lists.</summary>
    public IReadOnlyList<OutlineHeading> Headings => _engine.Headings;

    /// <summary>Goes to a heading a list of them handed on, wherever it now stands; false where no heading answers to it any more.</summary>
    public bool Heading(OutlineHeading heading) => _engine.ShowHeading(heading);

    /// <summary>Goes to the heading whose headings above it say <paramref name="titles"/>; false where there is none.</summary>
    public bool Titled(IReadOnlyList<string> titles) => _engine.ShowTitled(titles);

    /// <summary>Where a heading a list of them handed on now stands in the source, or null where no heading answers to it any more.</summary>
    public (int Start, int Length)? Placed(OutlineHeading heading) => _engine.Placed(heading);

    /// <summary>A deep link to what is in the middle of a page <paramref name="seen"/> large, to find it again later, after the document has been written in.</summary>
    public ContentPath Reference(LayoutSize seen) => _engine.ReferenceAt(seen);

    /// <summary>The block written at <paramref name="at"/> on the page, or null where no block is.</summary>
    public ContentPart? BlockAt(LayoutPoint at) => _engine.Blocked(at);

    /// <summary>The block holding <paramref name="offset"/> in the source, or null where no block holds it.</summary>
    public ContentPart? BlockAt(int offset) => _engine.Blocked(offset);

    /// <summary>The block after the one holding <paramref name="offset"/>, or null where none follows it.</summary>
    public ContentPart? BlockAfter(int offset) => _engine.BlockedAfter(offset);

    /// <summary>Where <paramref name="block"/> stands on the page.</summary>
    public LayoutRect Where(ContentPart block) => _engine.Where(block);
}
