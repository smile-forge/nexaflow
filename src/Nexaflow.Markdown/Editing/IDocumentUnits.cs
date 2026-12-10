using System.Text.RegularExpressions;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// A document as the assistant reads, finds and edits it: a run of units — lines of its source, or the paragraphs it draws — counted from
/// nought, each read as words on a line of its own; and every edit of them a change of its source made as the document's own edits are, so
/// it is taken back as they are.
/// <para>
/// Read once from the document as it is, and answering about that document only: an edit is a change of that source, made before anything
/// else is.
/// </para>
/// </summary>
public interface IDocumentUnits
{

    /// <summary>How many there are.</summary>
    int Count { get; }

    /// <summary>The document read a unit to a line.</summary>
    string Text { get; }

    /// <summary>The words of the unit at <paramref name="index"/>.</summary>
    string this[int index] { get; }

    /// <summary>The unit the character of the source at <paramref name="offset"/> is in: the last that starts at or before it.</summary>
    int UnitAt(int offset);

    /// <summary>
    /// The change that writes <paramref name="words"/> in place of the units from <paramref name="first"/> to <paramref name="last"/> — each
    /// line of them a unit, and nothing taking them away; or, where <paramref name="last"/> is one before <paramref name="first"/>, puts them
    /// before it (after the last, where <paramref name="first"/> is <see cref="Count"/>). Null where they are not there, or cannot be written
    /// there.
    /// </summary>
    ContentChange? Written(int first, int last, string words);

    /// <summary>
    /// The change that writes what <paramref name="pattern"/> finds in the units from <paramref name="first"/> to <paramref name="last"/> as
    /// <paramref name="replacement"/> says (a <see cref="Match.Result"/> pattern), and how many it wrote — no change where it wrote none.
    /// </summary>
    (ContentChange? Change, int Count) Replaced(Regex pattern, string replacement, int first, int last);
}
