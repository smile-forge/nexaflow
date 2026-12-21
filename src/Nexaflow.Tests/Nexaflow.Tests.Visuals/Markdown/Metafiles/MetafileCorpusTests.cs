using System.Diagnostics;
using System.Globalization;
using System.Text;

using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Metafiles;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Markdown.Metafiles;

/// <summary>
/// Every metafile the Word corpus holds, played by our player and held against GDI+'s playing of it — Windows' own, which is what Word
/// draws EMF+ with and GDI's records like. Two rasterisers never agree on a pixel, so the score is how many small cells of the two
/// pictures come out alike, and it ranks: what scores lowest is what to look at next.
///
/// <para>
/// Opt-in, and local: <c>NEXAFLOW_METAFILE_CORPUS</c> names a folder holding <c>files\</c> — the metafiles — and <c>gdiplus\</c>, a PNG of
/// each — its own name with <c>.png</c> after it — as GDI+ plays it onto white at 96 to the inch, with <c>refs.csv</c> giving each one's size. What this writes goes beside them:
/// <c>results\summary.txt</c>, <c>results\metafiles.csv</c>, and for each below the bar <c>results\pages\</c> — ours, a grey gutter, GDI+'s.
/// </para>
/// </summary>
[TestClass]
[TestCategory("UI")]
[NoCoverage("opt-in sweep over an external corpus of metafiles")]
public class MetafileCorpusTests
{
    /// <summary>A cell's side, in pixels: small enough to see a line missing, large enough that antialiasing washes out.</summary>
    private const int Cell = 5;

    /// <summary>How far a cell's average may stray, out of 255 a channel, and still be alike.</summary>
    private const int Alike = 24;

    /// <summary>At or above this a metafile is drawn as GDI+ draws it; below it, it is drawn out for somebody to look at.</summary>
    private const double Bar = 0.90;

    [TestMethod]
    public void EveryCorpusMetafile_IsDrawnAsGdiPlusDrawsIt()
    {
        var root = Environment.GetEnvironmentVariable("NEXAFLOW_METAFILE_CORPUS");
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) Assert.Inconclusive("NEXAFLOW_METAFILE_CORPUS names no corpus folder");

        var only = Environment.GetEnvironmentVariable("NEXAFLOW_METAFILE_CORPUS_ONLY")?.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var sizes = File.ReadLines(Path.Combine(root, "gdiplus", "refs.csv")).Skip(1).Select(line => line.Split(','))
                        .Where(cells => cells.Length >= 4 && cells[3] == "ok")
                        .ToDictionary(cells => cells[0], cells => (Width: int.Parse(cells[1], CultureInfo.InvariantCulture), Height: int.Parse(cells[2], CultureInfo.InvariantCulture)));

        var results = Path.Combine(root, "results");
        var pages = Path.Combine(results, "pages");
        Directory.CreateDirectory(pages);
        foreach (var stale in Directory.GetFiles(pages, "*.png")) File.Delete(stale);

        var rows = new List<(string Name, double Likeness, double Milliseconds, string Note)>();
        foreach (var file in Directory.GetFiles(Path.Combine(root, "files")).OrderBy(path => path, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (only is not null && !only.Contains(name)) continue;
            if (!sizes.TryGetValue(name, out var size)) continue;

            var bytes = File.ReadAllBytes(file);
            var timer = Stopwatch.StartNew();
            var laid = MetafilePictures.Laid(AvaloniaMedium.OnThisThread, bytes);
            var laying = timer.Elapsed.TotalMilliseconds;
            using var ours = laid is { } picture ? Painted(picture, size.Width, size.Height) : Blank(size.Width, size.Height);
            timer.Stop();

            using var theirs = SKBitmap.Decode(Path.Combine(root, "gdiplus", name + ".png"));
            var likeness = theirs is null ? 0 : Likeness(ours, theirs);
            rows.Add((name, likeness, timer.Elapsed.TotalMilliseconds, laid is null ? "not laid" : $"laid in {laying:0} ms"));

            if (likeness < Bar && theirs is not null) Beside(ours, theirs, Path.Combine(pages, name + ".png"));
            if (only is not null && laid is { } named) File.WriteAllText(Path.Combine(results, name + ".tree.txt"), Described(named.Tree.Root));
        }

        var ranked = rows.OrderBy(row => row.Likeness).ToList();
        var csv = new StringBuilder("name,likeness,ms,note\n");
        foreach (var (name, likeness, milliseconds, note) in ranked)
            csv.Append(CultureInfo.InvariantCulture, $"{name},{likeness:0.000},{milliseconds:0.0},{note}\n");
        File.WriteAllText(Path.Combine(results, "metafiles.csv"), csv.ToString());

        var scores = rows.Select(row => row.Likeness).Order().ToList();
        string Quantile(double at) => scores.Count == 0 ? "-" : scores[(int)Math.Min(scores.Count - 1, at * scores.Count)].ToString("0.000", CultureInfo.InvariantCulture);
        var summary = $"metafiles: {rows.Count}, at or above {Bar:0.00}: {rows.Count(row => row.Likeness >= Bar)}, not laid: {rows.Count(row => row.Note == "not laid")}\n"
                      + $"likeness median {Quantile(0.5)}, p25 {Quantile(0.25)}, p10 {Quantile(0.1)}\n"
                      + $"EMF median {Median(rows, ".emf")}, WMF median {Median(rows, ".wmf")}\n";
        File.WriteAllText(Path.Combine(results, "summary.txt"), summary);
        Console.WriteLine(summary);
    }

    private static string Median(List<(string Name, double Likeness, double Milliseconds, string Note)> rows, string kind)
    {
        var scores = rows.Where(row => row.Name.EndsWith(kind, StringComparison.OrdinalIgnoreCase)).Select(row => row.Likeness).Order().ToList();
        return scores.Count == 0 ? "-" : scores[scores.Count / 2].ToString("0.000", CultureInfo.InvariantCulture);
    }

    /// <summary>The metafile painted onto white at the size GDI+ played it at.</summary>
    private static SKBitmap Painted((LayoutTree Tree, double Width, double Height) laid, int width, int height)
    {
        var scale = Math.Min(width / laid.Width, height / laid.Height);
        using var painted = AvaloniaPainter.Painted(laid.Tree.Root, new LayoutRect(0, 0, laid.Width, laid.Height), scale, Brushes.Black, Brushes.White);
        if (painted is null) return Blank(width, height);

        var bitmap = Blank(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.DrawImage(AvaloniaPicture.Of(painted).Image, 0, 0);
        return bitmap;
    }

    private static SKBitmap Blank(int width, int height)
    {
        var bitmap = new SKBitmap(new SKImageInfo(Math.Max(width, 1), Math.Max(height, 1), SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.White);
        return bitmap;
    }

    /// <summary>How many of the cells either picture inks come out alike in both: the white both leave is no evidence either way.</summary>
    private static double Likeness(SKBitmap ours, SKBitmap theirs)
    {
        var (width, height) = (Math.Min(ours.Width, theirs.Width), Math.Min(ours.Height, theirs.Height));
        int inked = 0, alike = 0;
        for (var top = 0; top < height; top += Cell)
            for (var left = 0; left < width; left += Cell)
            {
                var (a, aInk) = Average(ours, left, top, width, height);
                var (b, bInk) = Average(theirs, left, top, width, height);
                if (!aInk && !bInk) continue;

                inked++;
                if (Math.Abs(a.R - b.R) <= Alike && Math.Abs(a.G - b.G) <= Alike && Math.Abs(a.B - b.B) <= Alike) alike++;
            }

        return inked == 0 ? 1 : (double)alike / inked;
    }

    private static ((double R, double G, double B) Mean, bool Inked) Average(SKBitmap bitmap, int left, int top, int width, int height)
    {
        double r = 0, g = 0, b = 0;
        var count = 0;
        var inked = false;
        for (var y = top; y < Math.Min(top + Cell, height); y++)
            for (var x = left; x < Math.Min(left + Cell, width); x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                r += pixel.Red;
                g += pixel.Green;
                b += pixel.Blue;
                count++;
                if (pixel.Red < 240 || pixel.Green < 240 || pixel.Blue < 240) inked = true;
            }

        return ((r / count, g / count, b / count), inked);
    }

    /// <summary>Ours, a grey gutter, then GDI+'s, written as one PNG.</summary>
    private static void Beside(SKBitmap ours, SKBitmap theirs, string path)
    {
        const int Gutter = 8;
        using var both = new SKBitmap(ours.Width + Gutter + theirs.Width, Math.Max(ours.Height, theirs.Height));
        using (var canvas = new SKCanvas(both))
        {
            canvas.Clear(new SKColor(0x80, 0x80, 0x80));
            canvas.DrawBitmap(ours, 0, 0);
            canvas.DrawBitmap(theirs, ours.Width + Gutter, 0);
        }

        using var data = both.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    /// <summary>What a metafile was laid as, piece by piece: each piece's paint, and each mark where it stands — written for one looked at by name.</summary>
    private static string Described(LayoutPiece root)
    {
        var text = new StringBuilder();
        void Walk(LayoutPiece piece, string indent)
        {
            var paint = piece.Painting is { Matters: true } painting
                ? $" turns={painting.Turn?.Count ?? 0} clip={(painting.Clip is null ? "-" : painting.Clip.Bounds.ToString())} blend={painting.Blend}"
                : string.Empty;
            text.Append(CultureInfo.InvariantCulture, $"{indent}{piece.Kind}{paint}\n");
            foreach (var mark in piece.Marks.ToArray())
                text.Append(mark switch
                {
                    TextMark words => $"{indent}  words '{words.Glyphs.Text}' at {words.At.X:0.0},{words.At.Y:0.0}, {words.Glyphs.Width:0.0} by {words.Glyphs.Height:0.0}\n",
                    GeometryMark shape => $"{indent}  shape {shape.Shape.Bounds} fill={shape.Fill is not null} stroke={shape.Stroke is not null}\n",
                    _ => $"{indent}  {mark.GetType().Name} {mark.Covers}\n",
                });
            foreach (var child in piece.Children) Walk(child, indent + "  ");
        }

        Walk(root, string.Empty);
        return text.ToString();
    }
}
