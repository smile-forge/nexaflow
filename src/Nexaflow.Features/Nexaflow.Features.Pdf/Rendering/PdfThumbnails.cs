using System.Windows.Media.Imaging;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.Markdown.Pdf;

namespace Nexaflow.Features.Pdf.Rendering;

/// <summary>
/// The pictures of the Pages tab. A page is asked for as its row comes into view and forgotten as it leaves; pictures are drawn one at
/// a time, the latest asked for first — the rows the reader has scrolled to, not those they scrolled past — from the pages as they now
/// stand (<see cref="PdfPagePainter"/>). A picture is kept by what the page is drawn from (<see cref="PdfPageFacts.Look"/>), so a page
/// moved keeps its picture and one edited is drawn again, for as long as the pictures kept fit their budget.
/// </summary>
internal sealed class PdfThumbnails : IDisposable
{
    /// <summary>What the pictures kept may take, in bytes.</summary>
    private const long Budget = 32L * 1024 * 1024;

    private readonly PdfDocumentSession _session;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<(int Look, int Width), LinkedListNode<Kept>> _kept = new();
    private readonly LinkedList<Kept> _recent = new();
    private readonly List<(PdfPageThumbnail Page, int Width)> _waiting = new();

    /// <summary>The rows in view, and how wide each wants its picture.</summary>
    private readonly Dictionary<PdfPageThumbnail, int> _shown = new(ReferenceEqualityComparer.Instance);

    private long _bytes;
    private bool _drawing;

    /// <param name="session">The document whose pages are pictured, as they now stand.</param>
    public PdfThumbnails(PdfDocumentSession session)
    {
        _session = session;
    }

    /// <summary>
    /// <paramref name="page"/>'s row came into view, wanting its picture <paramref name="width"/> pixels wide: given at once when one is
    /// kept, else once it is drawn.
    /// </summary>
    public void Realized(PdfPageThumbnail page, int width)
    {
        _shown[page] = width;
        Request(page, width);
    }

    /// <summary>The page's row left view: it is not drawn unless it comes back.</summary>
    public void Unrealized(PdfPageThumbnail page)
    {
        _shown.Remove(page);
        Cancel(page);
    }

    /// <summary>
    /// <paramref name="page"/> is drawn from something else now (<see cref="PdfPageThumbnail.Look"/>): its picture is drawn again, if
    /// its row is in view.
    /// </summary>
    public void Restated(PdfPageThumbnail page)
    {
        if (_shown.TryGetValue(page, out var width)) Request(page, width);
    }

    /// <summary>The page is gone: it is not drawn.</summary>
    public void Forget(PdfPageThumbnail page) => Unrealized(page);

    public void Dispose() => _lifetime.Cancel();

    private void Request(PdfPageThumbnail page, int width)
    {
        if (_kept.TryGetValue((page.Look, width), out var kept))
        {
            _recent.Remove(kept);
            _recent.AddFirst(kept);
            page.Picture = kept.Value.Picture;
            return;
        }

        Cancel(page);
        _waiting.Add((page, width));
        _ = DrawAsync();
    }

    private void Cancel(PdfPageThumbnail page) => _waiting.RemoveAll(waiting => ReferenceEquals(waiting.Page, page));

    private async Task DrawAsync()
    {
        if (_drawing) return;
        _drawing = true;
        try
        {
            while (_waiting.Count > 0 && !_lifetime.IsCancellationRequested)
            {
                var (page, width) = _waiting[^1];
                _waiting.RemoveAt(_waiting.Count - 1);

                var pages = _session.Pages;

                // Drawn as the pages now stand only where the page is still the one asked for, drawn as it was asked.
                var look = page.Look;
                if (page.Id is not { } id || pages.IndexOfPage(id) is not { } index || pages.Look(index) != look) continue;

                BitmapSource? picture;
                try
                {
                    picture = await PdfPagePainter.PaintedAsync(_session, pages, index, width, _lifetime.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (InvalidOperationException)
                {
                    continue;   // the document can no longer be read
                }

                if (picture is null) continue;
                Keep((look, width), picture);
                if (page.Look == look) page.Picture = picture;
            }
        }
        finally
        {
            _drawing = false;
        }
    }

    private void Keep((int Look, int Width) key, BitmapSource picture)
    {
        if (_kept.Remove(key, out var old))
        {
            _recent.Remove(old);
            _bytes -= old.Value.Bytes;
        }

        var kept = new Kept(key, picture, (long)picture.PixelWidth * picture.PixelHeight * 4);
        _kept[key] = _recent.AddFirst(kept);
        _bytes += kept.Bytes;

        while (_bytes > Budget && _recent.Last is { } oldest && oldest != _recent.First)
        {
            _recent.RemoveLast();
            _kept.Remove(oldest.Value.Key);
            _bytes -= oldest.Value.Bytes;
        }
    }

    private sealed record Kept((int Look, int Width) Key, BitmapSource Picture, long Bytes);
}
