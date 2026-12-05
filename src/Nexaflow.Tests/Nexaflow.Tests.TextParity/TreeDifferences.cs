using Nexaflow.Markdown.Layout;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// The pieces and marks of one sample where the two sides' laid trees stand furthest apart, written out side by side — what the
/// <c>trees</c> verb prints, to read why two trees part rather than only that they do.
/// </summary>
internal static class TreeDifferences
{
    /// <summary>
    /// The <paramref name="most"/> pairs of matching edges standing further apart than <paramref name="past"/> pixels — worst first, or in the order
    /// the trees paint them where <paramref name="inOrder"/>, so the first piece to move is read before everything it carried with it.
    /// </summary>
    public static IEnumerable<string> Of(LaidSnapshot wpf, LaidSnapshot avalonia, double past, int most, bool inOrder)
    {
        var found = new List<(double Apart, string Said)>();
        var count = Math.Min(wpf.Entries.Count, avalonia.Entries.Count);

        for (var at = 0; at < count; at++)
        {
            var (left, right) = (wpf.Entries[at], avalonia.Entries[at]);
            if (left.Kind != right.Kind || left.Marks.Count != right.Marks.Count)
            {
                found.Add((double.PositiveInfinity, $"piece {at}: {left.Kind}/{left.Marks.Count} against {right.Kind}/{right.Marks.Count} — {Words(left)} | {Words(right)}"));
                break;
            }

            Add(at, left.Kind, "box", left.Box, right.Box, null);
            for (var mark = 0; mark < left.Marks.Count; mark++)
                Add(at, left.Kind, left.Marks[mark].Kind, left.Marks[mark].Covers, right.Marks[mark].Covers, left.Marks[mark].Words ?? right.Marks[mark].Words);
        }

        var ordered = inOrder ? found : (IEnumerable<(double Apart, string Said)>)found.OrderByDescending(pair => pair.Apart);
        return ordered.Take(most).Select(pair => pair.Said);

        void Add(int at, string kind, string what, LayoutRect a, LayoutRect b, string? words)
        {
            if (a.IsEmpty && b.IsEmpty) return;

            var apart = a.IsEmpty || b.IsEmpty
                ? double.PositiveInfinity
                : Math.Max(Math.Max(Math.Abs(a.Left - b.Left), Math.Abs(a.Top - b.Top)), Math.Max(Math.Abs(a.Right - b.Right), Math.Abs(a.Bottom - b.Bottom)));
            if (apart <= past) return;

            found.Add((apart, $"piece {at} {kind} {what}{(words is null ? "" : $" \"{Short(words)}\"")}: WPF {Rect(a)} Avalonia {Rect(b)} — {apart:0.###} px"));
        }
    }

    private static string Words(LaidSnapshot.Entry entry) => string.Join(" ", entry.Marks.Select(mark => mark.Words).OfType<string>().Select(Short));

    private static string Short(string words) => (words.Length <= 50 ? words : words[..50] + "…").ReplaceLineEndings("⏎").Replace("\t", "⇥");

    private static string Rect(LayoutRect rect) => rect.IsEmpty ? "empty" : $"({rect.X:0.###}, {rect.Y:0.###}, {rect.Width:0.###}×{rect.Height:0.###})";
}
