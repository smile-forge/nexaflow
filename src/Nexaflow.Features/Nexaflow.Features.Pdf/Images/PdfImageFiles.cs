using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

using Nexaflow.Features.Pdf.Editing;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Features.Pdf.Images;

/// <summary>A picture file of one of a document's images: its bytes, its extension, and when it last changed, local time.</summary>
internal sealed record PdfImageFile(byte[] Bytes, string Extension, DateTime Modified);

/// <summary>
/// A document's images as picture files: each named for its object in the document's text, read as the document now draws it — the JPEG
/// it holds as it is, or the image decoded to a PNG with its transparency — and replaced by an edit of the text, which undo takes back as
/// any other.
/// <para>
/// An image is one of the document's while a page of it draws it. Image masks and images written inline are not files.
/// </para>
/// </summary>
internal sealed partial class PdfImageFiles : IDisposable
{
    /// <summary>How many bytes of files read from the document are kept, so a listing and the reads after it decode each once.</summary>
    private const long KeptBytes = 64L * 1024 * 1024;

    private readonly PdfDocumentSession _session;
    private readonly Func<Func<Task>, Task> _onUi;
    private readonly DateTime _opened = DateTime.Now;
    private readonly Lock _gate = new();

    /// <summary>Files made, newest first, each with the image's object as written when it was made.</summary>
    private readonly LinkedList<(long Image, string Written, PdfImageFile File)> _kept = new();
    private long _keptBytes;

    /// <summary>Each image served as a file, and its object as written when it was: what a change to it is told by.</summary>
    private readonly Dictionary<long, string> _served = [];

    /// <summary>When each image changed since the document was opened.</summary>
    private readonly Dictionary<long, DateTime> _modified = [];

    /// <summary>
    /// Each picture being put in place of an image, as the file it was: read back as that file once the document draws it, rather than
    /// as the image decoded and written again.
    /// </summary>
    private readonly Dictionary<long, PdfImageFile> _replacing = [];

    /// <param name="session">The document whose images these are.</param>
    /// <param name="onUi">Runs an edit of the document on the thread its edits are made on.</param>
    public PdfImageFiles(PdfDocumentSession session, Func<Func<Task>, Task> onUi)
    {
        _session = session;
        _onUi = onUi;
        _session.Text.Changed += OnTextChanged;
    }

    /// <summary>A picture was put in place of an image served as a file, or taken out again by undo. Raised on the thread pool.</summary>
    public event Action? ImagesChanged;

    /// <summary>The document's images are no longer followed.</summary>
    public void Dispose() => _session.Text.Changed -= OnTextChanged;

    /// <summary>What the file of <paramref name="image"/> is called: <c>image-12.png</c> for object 12.</summary>
    public string NameOf(long image, string extension) => string.Create(CultureInfo.InvariantCulture, $"image-{image}") + extension;

    /// <summary>The image a file named <paramref name="name"/> is, whatever its extension; false for a name no image has.</summary>
    public bool TryParse(string name, out long image)
    {
        image = 0;
        var match = NamePattern().Match(Path.GetFileNameWithoutExtension(name));
        return match.Success && long.TryParse(match.Groups["object"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out image);
    }

    [GeneratedRegex(@"^image-(?<object>\d{1,18})$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>Every image the document's pages draw, once each, in the order the pages first draw them.</summary>
    public Task<IReadOnlyList<long>> AllAsync(CancellationToken ct)
    {
        var pages = _session.Pages;
        return Task.Run<IReadOnlyList<long>>(async () =>
        {
            var all = new List<long>();
            var seen = new HashSet<long>();
            for (var index = 0; index < pages.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var picture in await _session.PicturesAsync(pages, index, ct).ConfigureAwait(false))
                    if (seen.Add(picture.Image)) all.Add(picture.Image);
            }

            return all;
        }, ct);
    }

    /// <summary>The file of <paramref name="image"/> as the document now draws it; null when no page of it draws the image.</summary>
    public Task<PdfImageFile?> FileAsync(long image, CancellationToken ct)
    {
        var pages = _session.Pages;
        var held = _session.Held;
        return Task.Run(async () =>
        {
            if (pages.Objects.Object(image) is not { } written) return null;

            var said = written.Print();
            if (Kept(image, said) is { } kept) return kept;
            if (await this.FirstDrawnAsync(pages, image, ct).ConfigureAwait(false) is not { } picture) return null;

            DateTime modified;
            lock (_gate) modified = _modified.GetValueOrDefault(image, _opened);

            var file = PlainJpeg(written, image, held) is { } jpeg
                ? new PdfImageFile(jpeg, ".jpg", modified)
                : new PdfImageFile(Png(picture), ".png", modified);
            Keep(image, said, file);
            return file;
        }, ct);
    }

    /// <summary><paramref name="picture"/>, a JPEG or PNG file, put in the place of <paramref name="image"/> — an edit of the document.</summary>
    /// <exception cref="InvalidDataException">The bytes are no JPEG or PNG file this machine can decode.</exception>
    /// <exception cref="InvalidOperationException">The document is no longer open.</exception>
    /// <exception cref="PdfEditRefusedException">The file is open for writing elsewhere, or the document changed while the picture was put in.</exception>
    public async Task ReplaceAsync(long image, byte[] picture, CancellationToken ct)
    {
        var held = _session.Held;
        var pages = _session.Pages;
        // Decoded and held off the thread the edit is made on.
        var replacement = await Task.Run(() => PdfHeldPictures.Replacement(held, picture), ct).ConfigureAwait(false);

        // Followed from before the edit, so the change it makes is seen, and the file put in is what reads back.
        var said = await Task.Run(() => pages.Objects.Object(image)?.Print(), ct).ConfigureAwait(false);
        lock (_gate)
        {
            if (said is not null) _served.TryAdd(image, said);
            _replacing[image] = new PdfImageFile(picture, IsJpeg(picture) ? ".jpg" : ".png", DateTime.Now);
        }

        try
        {
            await _onUi(() => _session.ReplaceImageAsync(image, replacement)).ConfigureAwait(false);
        }
        catch
        {
            lock (_gate) _replacing.Remove(image);
            throw;
        }
    }

    /// <summary>
    /// After an edit: an image served as a file whose object is written otherwise now — a picture put in its place, or taken out again —
    /// has changed, and every watch is told. A picture put in is read back as the file it was.
    /// </summary>
    private void OnTextChanged(object? sender, ContentSourceChange change)
    {
        var pages = _session.Pages;
        _ = Task.Run(() =>
        {
            Dictionary<long, string> served;
            lock (_gate) served = new(_served);
            if (served.Count == 0) return;

            var changed = false;
            foreach (var (image, said) in served)
            {
                var now = pages.Objects.Object(image)?.Print();
                if (now == said) continue;

                changed = true;
                PdfImageFile? put;
                lock (_gate)
                {
                    _modified[image] = DateTime.Now;
                    if (now is null) _served.Remove(image);
                    else _served[image] = now;
                    _replacing.Remove(image, out put);
                }

                if (put is not null && now is not null) Cache(image, now, put);
            }

            if (changed) ImagesChanged?.Invoke();
        });
    }

    /// <summary>The picture <paramref name="image"/> is drawn as, on the first page of <paramref name="pages"/> that draws it; null where none does.</summary>
    private async Task<PdfRaster?> FirstDrawnAsync(PdfPageFacts pages, long image, CancellationToken ct)
    {
        for (var index = 0; index < pages.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var picture in await _session.PicturesAsync(pages, index, ct).ConfigureAwait(false))
                if (picture.Image == image) return picture.Picture;
        }

        return null;
    }

    /// <summary>
    /// The JPEG file the document holds for image <paramref name="image"/>, written as <paramref name="written"/>, when it is one a picture
    /// file can be as it is: encoded with DCT alone, in grey or RGB, with no mask or decode array of its own. Null for any other image.
    /// </summary>
    private static byte[]? PlainJpeg(ContentNode written, long image, PdfHeldStreams held)
    {
        var dictionary = written.Part(Roles.Body);
        var filter = PdfValues.Entry(dictionary, "Filter");
        var dct = PdfValues.Name(filter) == "DCTDecode"
                  || PdfValues.Items(filter).ToList() is [var only] && PdfValues.Name(only) == "DCTDecode";
        if (!dct || PdfValues.Entry(dictionary, "SMask") is not null || PdfValues.Entry(dictionary, "Mask") is not null
            || PdfValues.Entry(dictionary, "Decode") is not null)
            return null;
        if (PdfValues.Name(PdfValues.Entry(dictionary, "ColorSpace")) is not ("DeviceRGB" or "DeviceGray")) return null;

        var generation = PdfValues.Number(written.Part(PdfRoles.Generation)) is { } said and >= 0 ? (int)said : 0;
        var bytes = held.Bytes(PdfValues.Entry(dictionary, PdfAsText.HeldKey), image, generation);
        return IsJpeg(bytes) ? bytes : null;
    }

    /// <summary>Whether <paramref name="bytes"/> open as a JPEG file does: its start-of-image marker, then another marker.</summary>
    private static bool IsJpeg(byte[]? bytes) => bytes is { Length: >= 3 } && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    /// <summary><paramref name="picture"/> written as a PNG, its transparency kept.</summary>
    private static byte[] Png(PdfRaster picture) => AvaloniaPainter.Png(picture.Pixels);

    private PdfImageFile? Kept(long image, string written)
    {
        lock (_gate)
        {
            for (var node = _kept.First; node is not null; node = node.Next)
            {
                if (node.Value.Image != image || node.Value.Written != written) continue;
                _kept.Remove(node);
                _kept.AddFirst(node);
                _served[image] = written;
                return node.Value.File;
            }
        }

        return null;
    }

    /// <summary><paramref name="file"/>, served as image <paramref name="image"/> while its object is written as <paramref name="written"/>.</summary>
    private void Keep(long image, string written, PdfImageFile file)
    {
        lock (_gate) _served[image] = written;
        Cache(image, written, file);
    }

    /// <summary><paramref name="file"/> kept as image <paramref name="image"/> while its object is written as <paramref name="written"/>.</summary>
    private void Cache(long image, string written, PdfImageFile file)
    {
        lock (_gate)
        {
            if (_kept.Any(entry => entry.Image == image && entry.Written == written)) return;
            _kept.AddFirst((image, written, file));
            _keptBytes += file.Bytes.Length;
            while (_keptBytes > KeptBytes && _kept.Count > 1)
            {
                _keptBytes -= _kept.Last!.Value.File.Bytes.Length;
                _kept.RemoveLast();
            }
        }
    }
}
