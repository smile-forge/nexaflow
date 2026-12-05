using Nexaflow.Markdown.Layout;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// A laid tree as it stands on the page, whichever medium laid it: every piece in the order it is painted, with where it stands and
/// what it marks — so two media's trees can be laid side by side and read for where they part.
/// </summary>
internal sealed record LaidSnapshot(IReadOnlyList<LaidSnapshot.Entry> Entries, double Width, double Height)
{
    /// <summary>One piece: how deep it is held, what kind it is, where it stands on the page, and what it marks there.</summary>
    internal sealed record Entry(int Depth, string Kind, LayoutRect Box, IReadOnlyList<Marked> Marks);

    /// <summary>One mark: what kind it is, how far it reaches on the page, and the words it sets where it sets any.</summary>
    internal sealed record Marked(string Kind, LayoutRect Covers, string? Words);

    public static LaidSnapshot Of(LayoutPiece root, double width, double height)
    {
        var entries = new List<Entry>();
        Walk(root, LayoutMatrix.Identity, 0, entries);

        return new LaidSnapshot(entries, width, height);
    }

    private static void Walk(LayoutPiece piece, LayoutMatrix holder, int depth, List<Entry> into)
    {
        if (!piece.Exists) return;

        var placed = piece.Painting?.Applied ?? LayoutMatrix.Identity;
        var frame = placed * LayoutMatrix.Translation(piece.Offset.X, piece.Offset.Y) * holder;

        var marks = new List<Marked>(piece.Marks.Length);
        foreach (var mark in piece.Marks)
            marks.Add(new Marked(mark.GetType().Name, Placed(mark.Covers, frame), mark is TextMark text ? text.Glyphs.Text : null));

        into.Add(new Entry(depth, piece.Kind, Placed(piece.Box, frame), marks));

        foreach (var child in piece.DrawnChildren) Walk(child, frame, depth + 1, into);
    }

    private static LayoutRect Placed(LayoutRect rect, LayoutMatrix frame) => rect.IsEmpty ? rect : LayoutRect.Transform(rect, frame);

    /// <summary>
    /// Where two snapshots part: whether they hold the same pieces and marks in the same order, the first place they do not, how far
    /// apart the furthest pair of edges stands, and how many runs of words are set differently.
    /// </summary>
    public static LayoutAgreement Compare(LaidSnapshot wpf, LaidSnapshot avalonia)
    {
        var (worst, worstAt, words, pieces) = (0.0, (string?)null, 0, Math.Min(wpf.Entries.Count, avalonia.Entries.Count));
        string? parted = null;

        for (var at = 0; at < pieces; at++)
        {
            var (left, right) = (wpf.Entries[at], avalonia.Entries[at]);
            if (left.Kind != right.Kind || left.Depth != right.Depth || left.Marks.Count != right.Marks.Count)
            {
                parted ??= $"piece {at}: {left.Kind} (depth {left.Depth}, {left.Marks.Count} marks) against {right.Kind} (depth {right.Depth}, {right.Marks.Count} marks)";
                break;
            }

            Further(left.Box, right.Box, $"piece {at} {left.Kind}");

            for (var mark = 0; mark < left.Marks.Count; mark++)
            {
                var (a, b) = (left.Marks[mark], right.Marks[mark]);
                if (a.Kind != b.Kind)
                {
                    parted ??= $"piece {at} {left.Kind} mark {mark}: {a.Kind} against {b.Kind}";
                    continue;
                }

                if (!string.Equals(a.Words, b.Words, StringComparison.Ordinal)) words++;
                Further(a.Covers, b.Covers, $"piece {at} {left.Kind} {a.Kind}{(a.Words is { } said ? $" \"{Shortened(said)}\"" : "")}");
            }
        }

        if (parted is null && wpf.Entries.Count != avalonia.Entries.Count)
            parted = $"{wpf.Entries.Count} pieces against {avalonia.Entries.Count}";

        return new LayoutAgreement(parted is null, parted, worst, worstAt, words, wpf.Entries.Count, avalonia.Entries.Count,
                                   Math.Abs(wpf.Height - avalonia.Height));

        void Further(LayoutRect a, LayoutRect b, string where)
        {
            if (a.IsEmpty || b.IsEmpty)
            {
                if (a.IsEmpty != b.IsEmpty && worst < double.PositiveInfinity) (worst, worstAt) = (double.PositiveInfinity, $"{where}: one side covers nothing");
                return;
            }

            var apart = Math.Max(Math.Max(Math.Abs(a.Left - b.Left), Math.Abs(a.Top - b.Top)), Math.Max(Math.Abs(a.Right - b.Right), Math.Abs(a.Bottom - b.Bottom)));
            if (apart > worst) (worst, worstAt) = (apart, where);
        }
    }

    private static string Shortened(string words) => words.Length <= 40 ? words.ReplaceLineEndings(" ") : words[..40].ReplaceLineEndings(" ") + "…";
}

/// <summary>How far two laid trees agree.</summary>
/// <param name="Same">Whether they hold the same pieces and marks, in the same order.</param>
/// <param name="Parted">Where they first part, where they do.</param>
/// <param name="Furthest">How far apart, in device-independent pixels, the furthest pair of matching edges stands.</param>
/// <param name="FurthestAt">Which edges those are.</param>
/// <param name="WordsDiffering">How many runs of words set different text — a line broken in another place.</param>
internal sealed record LayoutAgreement(bool Same, string? Parted, double Furthest, string? FurthestAt, int WordsDiffering, int WpfPieces, int AvaloniaPieces,
                                       double HeightApart);
