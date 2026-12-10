using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Media.Png;

namespace Nexaflow.Features.Conversion.Pages;

/// <summary>Figures cut from the picture of their page, at its own resolution.</summary>
[LocalDiskOnly("page pictures in the reading's own folder in the app's cache")]
public static class PageFigures
{
    /// <summary>Each of <paramref name="figures"/> cut from the page in <paramref name="page"/> as a PNG; null for one
    /// too small to be a picture of anything.</summary>
    /// <param name="pictures">What reads the page's picture.</param>
    public static IReadOnlyList<byte[]?> Cut(IPictureDecoder pictures, string page, IReadOnlyList<PageBlock> figures)
    {
        var picture = pictures.DecodeRgb(File.ReadAllBytes(page));
        return [.. figures.Select(f => Cut(picture, f))];
    }

    private static byte[]? Cut(RgbPicture picture, PageBlock figure)
    {
        int left = (int)Math.Floor(figure.Left * picture.Width), top = (int)Math.Floor(figure.Top * picture.Height);
        int right = (int)Math.Ceiling(figure.Right * picture.Width), bottom = (int)Math.Ceiling(figure.Bottom * picture.Height);
        left = Math.Clamp(left, 0, picture.Width); right = Math.Clamp(right, left, picture.Width);
        top = Math.Clamp(top, 0, picture.Height); bottom = Math.Clamp(bottom, top, picture.Height);
        if (right - left < 8 || bottom - top < 8) return null;

        int width = right - left, height = bottom - top;
        var rgb = new byte[width * height * 3];
        for (int y = 0; y < height; y++)
            Buffer.BlockCopy(picture.Rgb, ((top + y) * picture.Width + left) * 3, rgb, y * width * 3, width * 3);
        return PngEncoder.EncodeRgb(rgb, width, height);
    }
    /// <summary>How much of a block must lie inside a figure for it to be a part of that figure.</summary>
    private const double Inside = 0.9;

    /// <summary>
    /// <paramref name="blocks"/> with each figure whole. The reading finds a figure and, as often, the parts inside it too — each
    /// panel, a label set under one, a letter naming it — and cut one by one they would stand as pictures of their own, the figure
    /// in pieces and its labels lost between them. A figure lying inside another is a part of it, and so is words read inside one,
    /// which the figure shows: both are left to it. Two figures each inside the other are one, the first read. And panels read one
    /// after another with nothing between them, under or over one caption, are that one figure — side by side or one above the
    /// other — cut as the box that holds them all.
    /// </summary>
    public static IReadOnlyList<PageBlock> Whole(IReadOnlyList<PageBlock> blocks)
    {
        var figures = Enumerable.Range(0, blocks.Count).Where(at => blocks[at].Kind == PageBlockKind.Figure).ToList();

        bool PartOfAFigure(int at) =>
            blocks[at].Kind is PageBlockKind.Figure or PageBlockKind.Text or PageBlockKind.Equation or PageBlockKind.Title
            && figures.Any(figure => figure != at && Within(blocks[at], blocks[figure])
                                     && (blocks[at].Kind != PageBlockKind.Figure || !Within(blocks[figure], blocks[at]) || figure < at));

        var kept = Enumerable.Range(0, blocks.Count).Where(at => !PartOfAFigure(at)).Select(at => blocks[at]).ToList();

        var whole = new List<PageBlock>(kept.Count);
        for (int at = 0; at < kept.Count; at++)
        {
            int end = at;
            while (kept[at].Kind == PageBlockKind.Figure && end + 1 < kept.Count && kept[end + 1].Kind == PageBlockKind.Figure) end++;

            bool captioned = end > at && (end + 1 < kept.Count && kept[end + 1].Kind == PageBlockKind.Caption || CaptionsFromAbove(kept, at));
            whole.Add(captioned ? Around(kept.Skip(at).Take(end - at + 1)) : kept[at]);
            if (captioned) at = end;
        }
        return whole;
    }

    /// <summary>
    /// The caption of the figure at <paramref name="figure"/> among <paramref name="blocks"/>, as read: the caption read right after
    /// it, or else one read right before it that captions no figure before that — or null where it has none.
    /// </summary>
    public static string? CaptionOf(IReadOnlyList<PageBlock> blocks, int figure)
    {
        if (figure + 1 < blocks.Count && blocks[figure + 1].Kind == PageBlockKind.Caption) return blocks[figure + 1].Content;
        return CaptionsFromAbove(blocks, figure) ? blocks[figure - 1].Content : null;
    }

    /// <summary>Whether the block read right before <paramref name="figure"/> is a caption over it, rather than the one under the figure before.</summary>
    private static bool CaptionsFromAbove(IReadOnlyList<PageBlock> blocks, int figure) =>
        figure > 0 && blocks[figure - 1].Kind == PageBlockKind.Caption && (figure < 2 || blocks[figure - 2].Kind != PageBlockKind.Figure);

    /// <summary>A figure as large as the box holding all of <paramref name="panels"/>.</summary>
    private static PageBlock Around(IEnumerable<PageBlock> panels)
    {
        var all = panels.ToList();
        return new PageBlock(PageBlockKind.Figure, all.Min(panel => panel.Left), all.Min(panel => panel.Top), all.Max(panel => panel.Right), all.Max(panel => panel.Bottom), "");
    }

    /// <summary>Whether at least <see cref="Inside"/> of <paramref name="part"/> lies inside <paramref name="whole"/>.</summary>
    private static bool Within(PageBlock part, PageBlock whole)
    {
        double area = (part.Right - part.Left) * (part.Bottom - part.Top);
        if (area <= 0) return false;

        double across = Math.Max(0, Math.Min(part.Right, whole.Right) - Math.Max(part.Left, whole.Left));
        double down = Math.Max(0, Math.Min(part.Bottom, whole.Bottom) - Math.Max(part.Top, whole.Top));
        return across * down / area >= Inside;
    }
}

