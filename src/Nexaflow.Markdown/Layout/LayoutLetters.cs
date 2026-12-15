namespace Nexaflow.Markdown.Layout;

/// <summary>
/// Where each letter of a run of text is written, for a run whose letters are not one character apiece of the part it stands for:
/// a letter set by an escape or a code several characters long, letters with brackets or spacing written between them, several
/// letters one code sets. For each letter, the stretch of the part it stands for, counted from the part's start — never a place in
/// the document, which moves as the document is written.
///
/// <para>
/// The stretches run in the order the letters do (<see cref="Continues"/>): a letter never stands before the one ahead of it, and
/// letters one code sets each stand for the whole of it. So every position between two letters is one place in the part, and
/// every place in the part is between two letters.
/// </para>
/// </summary>
public sealed class LayoutLetters
{
    private readonly int[] _from;
    private readonly int[] _to;

    /// <param name="from">Where each letter's stretch begins.</param>
    /// <param name="to">Where each ends.</param>
    public LayoutLetters(int[] from, int[] to)
    {
        if (from.Length != to.Length) throw new ArgumentException("Every letter's stretch has a beginning and an end.", nameof(to));

        for (var index = 0; index < from.Length; index++)
            if (to[index] < from[index] || (index > 0 && !Continues(from[index - 1], to[index - 1], from[index], to[index])))
                throw new ArgumentException($"Letter {index} is written before the letter ahead of it.", nameof(from));

        _from = from;
        _to = to;
    }

    /// <summary>
    /// Whether a letter written from <paramref name="from"/> to <paramref name="to"/> can follow one written from
    /// <paramref name="lastFrom"/> to <paramref name="lastTo"/>: after it, or set by the same code.
    /// </summary>
    public static bool Continues(int lastFrom, int lastTo, int from, int to) => from >= lastTo || (from == lastFrom && to == lastTo);

    /// <summary>How many letters there are.</summary>
    public int Count => _from.Length;

    /// <summary>Where letter <paramref name="index"/> begins; past the last, where the last ends.</summary>
    public int Start(int index) => Count == 0 ? 0 : index < Count ? _from[Math.Max(index, 0)] : _to[^1];

    /// <summary>Where the letters before position <paramref name="index"/> end; before the first, where the first begins.</summary>
    public int End(int index) => Count == 0 ? 0 : index > 0 ? _to[Math.Min(index, Count) - 1] : _from[0];

    /// <summary>How many letters are written wholly before <paramref name="offset"/>.</summary>
    public int Before(int offset) => Counted(_to, offset, reaching: true);

    /// <summary>How many letters begin before <paramref name="offset"/>.</summary>
    public int Begun(int offset) => Counted(_from, offset, reaching: false);

    /// <summary>How many of <paramref name="ordered"/> come before <paramref name="offset"/> — or reach it, where <paramref name="reaching"/>.</summary>
    private static int Counted(int[] ordered, int offset, bool reaching)
    {
        var (low, high) = (0, ordered.Length);
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            if (reaching ? ordered[middle] <= offset : ordered[middle] < offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>
    /// The place between letters one letter on from <paramref name="offset"/> — past every character the next letter is written as, and past every
    /// letter one code sets with it — or null past the last letter going forward, or before the first going back.
    /// </summary>
    public int? Next(int offset, bool forward)
    {
        if (Count == 0) return null;
        if (forward) return Before(offset) is var done && done < Count ? _to[done] : null;

        return Begun(offset) is var begun && begun > 0 ? _from[begun - 1] : null;
    }

    /// <summary>The place between letters nearest <paramref name="offset"/>, or null where it lies before the first letter or past the last.</summary>
    public int? Nearest(int offset)
    {
        if (Count == 0 || offset < _from[0] || offset > _to[^1]) return null;

        var done = Before(offset);
        var behind = done == 0 ? _from[0] : _to[done - 1];
        if (done == Count) return behind;

        return offset - behind <= _to[done] - offset ? behind : _to[done];
    }
}
