using System.Text;

namespace Nexaflow.Markdown.Layout;

/// <summary>
/// How a piece is painted beyond the marks it holds: turned, scaled, snapped to a pixel grid, clipped, faded, masked, blended, and
/// kept as a picture once painted. A side table, null for nearly every piece.
/// </summary>
/// <param name="Turn">How the piece is turned inside whatever holds it, applied in order about its own anchor.</param>
/// <param name="Snap">The pixel grid the piece's edges land on, in its own frame.</param>
/// <param name="Kept">Where the piece's picture is kept once painted.</param>
/// <param name="Scale">How much larger than it was laid out the piece is drawn, inside any turn.</param>
/// <param name="Clip">The only part of the piece that shows, in its own frame.</param>
/// <param name="Opacity">How strongly the piece shows, from 0 to 1.</param>
/// <param name="Mask">How strongly each part shows, as the alpha of an ink laid over it.</param>
/// <param name="Blend">
/// How the piece is put onto what is already drawn under it: over it, as nearly everything is, or blended with it as the mode
/// says — every pixel of the piece worked out from its own colour and the colour under it.
/// </param>
/// <param name="Isolated">
/// Whether what a piece inside blends with stops here: true where only what this piece itself draws counts as being under it,
/// and nothing drawn before it does — a page, whatever else is drawn beside it. The root of a tree always is.
/// </param>
public sealed record LayoutPaint(IReadOnlyList<LayoutTurn>? Turn = null, LayoutGuides? Snap = null, LayoutKept? Kept = null,
                                   double Scale = 1, LayoutShape? Clip = null, double Opacity = 1, LayoutInk? Mask = null,
                                   LayoutBlend Blend = LayoutBlend.Normal, bool Isolated = false)
{
    public bool Matters => Turn is { Count: > 0 } || Snap is not null || Kept is not null || Scale != 1 || Clip is not null
                           || Opacity < 1 || Mask is not null || Blend != LayoutBlend.Normal || Isolated;

    public bool Applies => Turn is { Count: > 0 } || Scale != 1;

    /// <summary>How what the piece holds is turned and scaled about its anchor, as one matrix — or null where it is neither.</summary>
    public LayoutMatrix? Applied
    {
        get
        {
            if (!Applies) return null;

            var applied = LayoutMatrix.Identity;
            if (Scale != 1) applied = LayoutMatrix.Scaling(Scale, Scale);

            if (Turn is { } turns)
                for (var at = turns.Count - 1; at >= 0; at--) applied *= turns[at].Matrix;

            return applied;
        }
    }
}

/// <summary>
/// How a piece is put onto what is drawn under it (<see cref="LayoutPaint.Blend"/>): the modes every page-description language
/// shares, worked on each colour the piece draws, <c>B(under, own)</c>.
/// </summary>
public enum LayoutBlend
{
    /// <summary>Its own colour, over what is under it.</summary>
    Normal,

    /// <summary>The two multiplied: never lighter than either.</summary>
    Multiply,

    /// <summary>The two inverted, multiplied and inverted back: never darker than either.</summary>
    Screen,

    /// <summary>Multiplied or screened as what is under it is dark or light.</summary>
    Overlay,

    /// <summary>The darker of the two.</summary>
    Darken,

    /// <summary>The lighter of the two.</summary>
    Lighten,

    /// <summary>What is under it brightened to show its own colour.</summary>
    ColorDodge,

    /// <summary>What is under it darkened to show its own colour.</summary>
    ColorBurn,

    /// <summary>Multiplied or screened as its own colour is dark or light.</summary>
    HardLight,

    /// <summary>Darkened or lightened as its own colour is dark or light, softly.</summary>
    SoftLight,

    /// <summary>The darker taken from the lighter.</summary>
    Difference,

    /// <summary>Like <see cref="Difference"/>, lower in contrast.</summary>
    Exclusion,

    /// <summary>Its own hue, with the saturation and luminosity of what is under it.</summary>
    Hue,

    /// <summary>Its own saturation, with the hue and luminosity of what is under it.</summary>
    Saturation,

    /// <summary>Its own hue and saturation, with the luminosity of what is under it.</summary>
    Color,

    /// <summary>Its own luminosity, with the hue and saturation of what is under it.</summary>
    Luminosity,
}

/// <summary>
/// The picture a piece was painted as, kept so it is not painted again — held only while something draws it. A picture on the page is
/// held by what the page is drawn as; one nothing draws any more, scrolled far away, is let go without anything having to go looking
/// for it, so a page of any length keeps pictures of what is near the screen and no more.
/// </summary>
public sealed class LayoutKept
{
    private (object With, WeakReference<object> Picture)[] _kept = [];

    /// <summary>
    /// The picture painted with <paramref name="with"/> — the ink words with none of their own are drawn in, and whatever else a painter draws
    /// differently for, said as one value — recorded by <paramref name="record"/> from <paramref name="state"/> where none is held: the state handed
    /// in, so a painter asking for a kept picture at every piece it passes makes nothing to ask with.
    /// </summary>
    public TPicture For<TState, TPicture>(object with, TState state, Func<TState, TPicture> record) where TPicture : class
    {
        foreach (var (kept, picture) in _kept)
            if (Equals(kept, with) && picture.TryGetTarget(out var held) && held is TPicture known) return known;

        var recorded = record(state);
        var keeping = (with, new WeakReference<object>(recorded));
        _kept = _kept.Length < 4 ? [.. _kept, keeping] : [keeping];

        return recorded;
    }

    /// <summary>Whether a picture of it is held.</summary>
    public bool Holds => _kept.Any(kept => kept.Picture.TryGetTarget(out _));
}

/// <summary>
/// A run of text as one piece, with a caret position between any two of its letters — what lets a label of a diagram, a cell of a
/// table or a word of a sentence be written in without a piece for every letter. The letters are asked of how it was set, so they
/// come out of it and never go in.
///
/// <para>
/// <see cref="Maps"/> is what makes a run editable. A run drawn as what was written has a character for every character of its
/// source, so a position in it is a position in the source; a run showing something worked out — a percentage, a number set to two
/// decimal places — has no such mapping, and a caret cannot go inside it until the content shows the source instead.
/// </para>
/// </summary>
/// <param name="Glyphs">The text as it was set, which is what it is drawn from and measured by.</param>
/// <param name="At">Where it was drawn, in its piece's own frame.</param>
/// <param name="Maps">Whether what is drawn is what was written, character for character.</param>
/// <param name="Writes">
/// Whether pressing it shows what was written so it can be typed into: true for a run that is a formatted view of its own source,
/// false for one that says something about a part rather than showing it, like the share of a pie a slice takes.
/// </param>
/// <param name="Letters">
/// Where each letter is written in the part, for a run that maps its letters to what was written but not one character apiece —
/// letters set by codes, or with something written between them; null where each letter is the character at its own place.
/// </param>
public sealed record LayoutWords(IShapedText Glyphs, LayoutPoint At, bool Maps, bool Writes = false, LayoutLetters? Letters = null)
{
    /// <summary>Where letter <paramref name="index"/> begins in the part the run stands for; past the last letter, where the last ends.</summary>
    public int WrittenFrom(int index) => Letters?.Start(index) ?? index;

    /// <summary>Where the letters before position <paramref name="index"/> end in the part the run stands for: where a caret put there is.</summary>
    public int WrittenTo(int index) => Letters?.End(index) ?? index;

    /// <summary>Where in the part the run stands for <paramref name="at"/> means, in its piece's own frame — as <see cref="IndexAt(LayoutPoint)"/>.</summary>
    public int WrittenAt(LayoutPoint at) => WrittenTo(IndexAt(at));

    /// <summary>The position a place in the part the run stands for is drawn at: after every letter written wholly before it.</summary>
    public int LettersBefore(int offset) => Letters?.Before(offset) ?? offset;

    /// <summary>How many of its letters begin before a place in the part the run stands for.</summary>
    public int LettersBegun(int offset) => Letters?.Begun(offset) ?? offset;

    /// <summary>What a stretch of the part the run stands for covers, in the piece's own frame: every letter it reaches into.</summary>
    public LayoutRect CoversWritten(int from, int to) => Covers(LettersBefore(from), LettersBegun(to));
    /// <summary>How many characters are drawn.</summary>
    public int Length => Glyphs.Text.Length;

    /// <summary>Which position <paramref name="x"/> means on the first line of the run, in characters from the start.</summary>
    public int IndexAt(double x) => IndexAt(new LayoutPoint(x, double.NegativeInfinity));

    /// <summary>
    /// Which position <paramref name="at"/> means, in characters from the start: on the line of letters it is level with, the nearer
    /// side of the letter under it — so pressing the left half of a letter puts the caret before it and the right half after it. Past
    /// the end of a line, the end of that line.
    /// </summary>
    public int IndexAt(LayoutPoint at)
    {
        var letters = new LayoutRect[Length];
        for (var index = 0; index < Length; index++) letters[index] = Box(index);
        if (letters.Length == 0) return 0;

        // A run broken to fit is set as several lines, and every letter on one stands at the same top.
        var line = letters.Min(letter => letter.Y);
        foreach (var letter in letters)
            if (letter.Y <= at.Y) line = Math.Max(line, letter.Y);

        var last = -1;
        for (var index = 0; index < letters.Length; index++)
        {
            var letter = letters[index];
            if (Math.Abs(letter.Y - line) > Level) continue;

            last = index;
            if (at.X > letter.Right) continue;
            return at.X <= letter.X + (letter.Width / 2) ? index : index + 1;
        }

        return last + 1;
    }

    /// <summary>How far apart two letters' tops can be and still be on one line.</summary>
    private const double Level = 0.5;

    /// <summary>Where the caret stands for a position, in the piece's own frame.</summary>
    public LayoutRect Caret(int index)
    {
        if (Length == 0) return new LayoutRect(At.X, At.Y, 0, Glyphs.Height);

        var at = Math.Clamp(index, 0, Length);
        var letter = Box(at == Length ? Length - 1 : at);
        return new LayoutRect(at == Length ? letter.Right : letter.X, letter.Y, 0, letter.Height);
    }

    /// <summary>What a stretch of it covers, in the piece's own frame — one rectangle round every line the stretch runs over.</summary>
    public LayoutRect Covers(int from, int to)
    {
        var start = Math.Clamp(Math.Min(from, to), 0, Length);
        var end = Math.Clamp(Math.Max(from, to), 0, Length);
        return end <= start ? LayoutRect.Empty : Glyphs.Covers(At, start, end - start);
    }

    /// <summary>
    /// The word around a position — what a double press picks out. Letters and digits together are a word, and anything else is a
    /// word of its own, which is what makes a press on a decimal point mean the point.
    /// </summary>
    public (int Start, int End) WordAt(int index)
    {
        var text = Glyphs.Text;
        if (text.Length == 0) return (0, 0);

        var at = Lead(text, Math.Clamp(index, 0, text.Length - 1));
        if (!Wordy(text, at) && at > 0 && Wordy(text, at - 1)) at = Lead(text, at - 1);

        if (!Wordy(text, at)) return (at, at + Width(text, at));

        var start = at;
        while (start > 0 && Wordy(text, start - 1)) start = Lead(text, start - 1);

        var end = at;
        while (end < text.Length && Wordy(text, end)) end += Width(text, end);

        return (start, end);
    }

    /// <summary>
    /// Whether the character at <paramref name="at"/> is a letter or a digit — taken whole where it is written as two halves, as a formula's
    /// italic letters are, so a word of them is a word and not a run of halves.
    /// </summary>
    private static bool Wordy(string text, int at)
    {
        at = Lead(text, at);
        return Rune.TryGetRuneAt(text, at, out var rune) ? Rune.IsLetterOrDigit(rune) : char.IsLetterOrDigit(text[at]);
    }

    /// <summary>Where the character <paramref name="at"/> is part of starts: the first of its two halves, where it is written as two.</summary>
    private static int Lead(string text, int at) =>
        char.IsLowSurrogate(text[at]) && at > 0 && char.IsHighSurrogate(text[at - 1]) ? at - 1 : at;

    /// <summary>How many characters the one starting <paramref name="at"/> is written as: two where it is two halves, else one.</summary>
    private static int Width(string text, int at) =>
        char.IsHighSurrogate(text[at]) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]) ? 2 : 1;

    /// <summary>Where one letter was drawn, in the piece's own frame.</summary>
    private LayoutRect Box(int index) =>
        Glyphs.LetterAt(index) is { IsEmpty: false } box
            ? new LayoutRect(box.X + At.X, box.Y + At.Y, box.Width, box.Height)
            : new LayoutRect(At.X, At.Y, 0, Glyphs.Height);
}
