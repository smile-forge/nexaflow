namespace Nexaflow.Markdown.Layout;

/// <summary>
/// The pages of a document laid as pages, put down a run of them at a time: each run its own tree, mounted where its first page stands. A run none
/// of whose pages is put together — a reader reaching none of them — holding the very pages it held the laying before, each standing as far below the
/// first as it stood, in the same look, is that run's tree mounted again; only a run a page is put together on, or whose pages the pouring made
/// otherwise, is laid. So a keystroke in a document of a thousand pages lays the run of pages the reader sees and mounts the rest, rather than opening
/// a page and its paper a thousand times.
///
/// <para>
/// A page is a piece of its run's tree, not the top of a tree of its own: what walks the laying walks a mounted tree's top as no piece of its own
/// (<see cref="LayoutPiece.Placed"/>), and a page must be found as the page it is, its paper said (<see cref="LayoutBuilder.PageOn"/>).
/// </para>
/// </summary>
internal sealed class PageRuns
{
    /// <summary>How many pages a run holds.</summary>
    public const int RunLength = 16;

    /// <summary>The kind of the piece a run of pages is laid in.</summary>
    public const string Kind = "page-run";

    /// <summary>Each run as last put down, in order.</summary>
    private readonly List<Run> _runs = [];

    /// <summary>
    /// Where a page stands — its top, in the laying's own frame — what it is, whether it is put together this time, and about how many pieces laying it
    /// puts down, so the run it is laid in is made the size it comes to.
    /// </summary>
    public readonly record struct Standing(object Page, double Top, bool Together, int Pieces);

    /// <summary>
    /// Puts down every one of <paramref name="count"/> pages into <paramref name="into"/>, each standing as <paramref name="standing"/> says, a run at a
    /// time: a run kept from the laying before mounted as it was, any other laid with <paramref name="page"/>, which lays the page at the index it is
    /// given — its whole piece, opened and closed — standing as far below the run's first page as it is given. <paramref name="look"/> is what every page
    /// not put together is drawn in, beside the page itself: a run drawn in another is laid again.
    /// </summary>
    public void PutDown(LayoutBuilder into, ILayoutMedium medium, int count, Func<int, Standing> standing, object? look,
                        Action<LayoutBuilder, int, double> page)
    {
        var runs = (count + RunLength - 1) / RunLength;

        for (var run = 0; run < runs; run++)
        {
            var first = run * RunLength;
            var length = Math.Min(RunLength, count - first);
            var top = standing(first).Top;

            if (run >= _runs.Count || !_runs[run].Holds(standing, first, length, top, look))
            {
                var laid = Run.Laid(medium, standing, first, length, top, look, page);
                if (run < _runs.Count) _runs[run] = laid;
                else _runs.Add(laid);
            }

            into.Mount(_runs[run].Mount, new LayoutPoint(0, top));
        }

        if (_runs.Count > runs) _runs.RemoveRange(runs, _runs.Count - runs);
    }

    /// <summary>A run as put down: the pages it holds, how far below its first each stands, the look it was drawn in, and its tree, mounted.</summary>
    private sealed class Run(object[] pages, double[] below, object? drawnIn, bool together, LayoutMount mount)
    {
        public LayoutMount Mount { get; } = mount;

        /// <summary>
        /// Whether it is the run of <paramref name="length"/> pages from <paramref name="first"/>, the first standing at <paramref name="top"/>, drawn in
        /// <paramref name="look"/>: none put together then or now, and each the very page it held, standing where it stood below the first.
        /// </summary>
        public bool Holds(Func<int, Standing> standing, int first, int length, double top, object? look)
        {
            if (together || pages.Length != length || !Equals(look, drawnIn)) return false;

            for (var at = 0; at < length; at++)
            {
                var now = standing(first + at);
                if (now.Together || !ReferenceEquals(now.Page, pages[at]) || now.Top - top != below[at]) return false;
            }

            return true;
        }

        /// <summary>The run of <paramref name="length"/> pages from <paramref name="first"/>, laid in a tree of its own, its first page's top at nought.</summary>
        public static Run Laid(ILayoutMedium medium, Func<int, Standing> standing, int first, int length, double top, object? look,
                               Action<LayoutBuilder, int, double> page)
        {
            var (pages, below, together) = (new object[length], new double[length], false);
            var pieces = 1;
            for (var at = 0; at < length; at++) pieces += standing(first + at).Pieces;

            var build = new LayoutBuilder(medium, pieces);
            build.Open(Kind, stops: LayoutStops.None);

            for (var at = 0; at < length; at++)
            {
                var now = standing(first + at);
                (pages[at], below[at]) = (now.Page, now.Top - top);
                together |= now.Together;

                page(build, first + at, below[at]);
            }

            build.Close();
            return new Run(pages, below, look, together, new LayoutMount(build.Seal()));
        }
    }
}
