using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// What a document's pages are drawn with, served to the engine's pdf language (<see cref="IPdfResources"/>) from the document as its
/// text now stands — one for each document, asked for with <see cref="Of"/>.
/// <para>
/// <strong>The text is the document.</strong> PdfPig reads every object through a scanner over the text (<see cref="PdfTextScanner"/>),
/// the streams the text holds without their data handed over from where they are held (<see cref="PdfHeldStreams"/>) — so a page
/// moved, an object added, a picture put in place of another is read as it now is. Which text that is the stage drawing it says
/// (<see cref="Reading"/>); where an object already read reads otherwise there, everything read from the old text is let go and read
/// again from the new.
/// </para>
/// <para>
/// A question names what it asks about as the text writes it — <c>6 0 R</c>, <c>[/ICCBased 7 0 R]</c> — and that text is read back
/// into PdfPig's own values (<see cref="PdfKeyTokens"/>) and answered by PdfPig: a font, a colour space, a shading or a mask read once
/// and kept under the words it was asked by. PdfPig reads one question at a time, so the document is read one question at a time
/// (<see cref="ReadingLock"/>); a question already answered reads nothing.
/// </para>
/// <para>
/// A picture is decoded off the asking thread: asked for the first time it is answered null, decoded in the background, and
/// <see cref="Arrived"/> raised once it is ready (<see cref="PdfDecodedPictures"/>). Only the reading of its dictionary takes the
/// document; its samples are decoded and coloured without it, so no question waits on a picture.
/// </para>
/// </summary>
public sealed class PdfDocumentResources : IPdfResources
{
    /// <summary>How many bytes of decoded pictures one document keeps before the least lately drawn are let go.</summary>
    private const long PictureBudget = 256L * 1024 * 1024;

    private static readonly ConditionalWeakTable<PdfHeldStreams, PdfDocumentResources> Served = new();

    /// <summary>The name a value asked about is given in the resource dictionary made to ask PdfPig about it.</summary>
    private static readonly NameToken Asked = NameToken.Create("Asked");

    private static readonly NameToken FontCategory = NameToken.Create("Font");
    private static readonly NameToken PictureCategory = NameToken.Create("XObject");
    private static readonly NameToken SpaceCategory = NameToken.Create("ColorSpace");
    private static readonly NameToken ShadingCategory = NameToken.Create("Shading");
    private static readonly NameToken StateCategory = NameToken.Create("ExtGState");
    private static readonly NameToken SoftMask = NameToken.Create("SMask");
    private static readonly NameToken InlineSpace = NameToken.Create("CS");
    private static readonly NameToken InlineSpaceWritten = NameToken.Create("ColorSpace");

    private static readonly DictionaryToken NoResources = new(new Dictionary<NameToken, IToken>());

    private readonly PdfHeldStreams _held;
    private readonly ConcurrentDictionary<string, PdfDocumentFont?> _fonts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ColorSpaceDetails?> _spaces = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PdfSmooth?> _shadings = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]?> _transfers = new(StringComparer.Ordinal);
    private readonly PdfDecodedPictures _pictures = new(PictureBudget);

    /// <summary>PdfPig, reading the text it was last told of; null before it is told of any.</summary>
    private Read? _read;

    private PdfDocumentResources(PdfHeldStreams held)
    {
        _held = held;
        _pictures.Decoded += (_, _) => Arrived?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    /// <remarks>Raised on the thread the picture was decoded on.</remarks>
    public event EventHandler? Arrived;

    /// <inheritdoc/>
    public long PicturesArrived => _pictures.Arrived;

    /// <inheritdoc/>
    public Task SettledAsync(CancellationToken ct) => _pictures.SettledAsync(ct);

    /// <summary>Taken while the document is read: PdfPig's store of loaded resources and the scanner under it serve one thread at a time.</summary>
    internal Lock ReadingLock { get; } = new();

    /// <summary>What the text of <paramref name="document"/> is drawn with: one for each document, however often it is asked for.</summary>
    public static PdfDocumentResources Of(PdfDocument document) => Of(PdfHeldStreams.Of(document));

    /// <summary>What a text whose held streams are <paramref name="held"/> is drawn with: one for each, however often it is asked for.</summary>
    public static PdfDocumentResources Of(PdfHeldStreams held) => Served.GetValue(held, static streams => new PdfDocumentResources(streams));

    /// <inheritdoc/>
    public void Reading(PdfObjects objects)
    {
        lock (ReadingLock)
        {
            var catalog = objects.Catalog()?.Print();
            if (_read is { } read && read.Catalog == catalog && !read.Scanner.Reads(objects)) return;

            if (_read is not null)
            {
                _fonts.Clear();
                _spaces.Clear();
                _shadings.Clear();
                _transfers.Clear();
                _pictures.Clear();
            }

            var scanner = new PdfTextScanner(_held, new StackDepthGuard(PdfOpening.Options().MaxStackDepth));
            scanner.Reads(objects);
            var said = catalog is not null ? PdfKeyTokens.Read(catalog) as DictionaryToken : null;
            var reading = PdfResourceReading.Over(scanner, said ?? NoResources, PdfOpening.Options());
            _read = new Read(scanner, reading, new PdfResourceProcessor(reading), catalog);
        }
    }

    /// <inheritdoc/>
    public IPdfFont? Font(string font) => _fonts.GetOrAdd(font, static (written, self) => self.ReadFont(written), this);

    /// <inheritdoc/>
    public PdfRaster? Picture(string picture, long begun) =>
        _pictures.Kept(new PdfPictureKey(picture, null, null), begun, static (key, self) => self.DecodeNamed(key), this);

    /// <inheritdoc/>
    public PdfRaster? Inline(string dictionary, string data, string? colourSpace, long begun) =>
        _pictures.Kept(new PdfPictureKey(dictionary, data, colourSpace), begun, static (key, self) => self.DecodeInline(key), this);

    /// <inheritdoc/>
    public LayoutColor Colour(string space, ReadOnlySpan<double> components) =>
        _spaces.GetOrAdd(space, static (written, self) => self.ReadSpace(written), this) is { } details
            ? PdfScreenColours.Of(details, components)
            : PdfScreenColours.Black;

    /// <inheritdoc/>
    public PdfSmooth? Shading(string shading) => _shadings.GetOrAdd(shading, static (written, self) => self.ReadShading(written), this);

    /// <inheritdoc/>
    public byte[]? Transfer(string mask) => _transfers.GetOrAdd(mask, static (written, self) => self.ReadTransfer(written), this);

    /// <summary>
    /// How a code of the font <paramref name="font"/> is set top to bottom, worked out by setting it (<see cref="PdfResourceProcessor"/>):
    /// where its glyph stands from the pen, and how far down the pen then moves, both in ems.
    /// </summary>
    internal (LayoutVector Origin, double Advance) Measured(IToken font, byte[] code) =>
        Asking(read => read.Processor.Measure(Asked, code), read => Named(FontCategory, Asked, font), default((LayoutVector, double)));

    private PdfDocumentFont? ReadFont(string written)
    {
        if (PdfKeyTokens.Read(written) is not { } value) return null;

        return Asking(read => read.Reading.ResourceStore.GetFont(Asked) is { } font
                          ? new PdfDocumentFont(this, font, value, Resolved(read, value) as DictionaryToken, read.Reading.Scanner)
                          : null,
                      _ => Named(FontCategory, Asked, value), null);
    }

    private PdfRaster? DecodeNamed(PdfPictureKey key)
    {
        // A picture a page names is an object of its own: the store finds it by its reference.
        if (PdfKeyTokens.Read(key.Written) is not IndirectReferenceToken reference) return null;

        var image = Asking(read => read.Processor.Named(Asked), _ => Named(PictureCategory, Asked, reference), null);
        return image is null ? null : PdfPictureDecoding.Decode(image);
    }

    private PdfRaster? DecodeInline(PdfPictureKey key)
    {
        if (PdfKeyTokens.Read(key.Written) is not DictionaryToken dictionary) return null;

        var properties = dictionary.Data.ToDictionary(static entry => NameToken.Create(entry.Key), static entry => entry.Value);
        var data = Encoding.Latin1.GetBytes(key.Data ?? string.Empty);

        // A colour space the picture names from the page's resources is put back under the name it gave it.
        var resources = key.Space is { } written && PdfKeyTokens.Read(written) is { } space && SpaceName(dictionary) is { } name
            ? Named(SpaceCategory, name, space)
            : NoResources;

        var image = Asking(read => read.Processor.Inline(properties, data), _ => resources, null);
        return image is null ? null : PdfPictureDecoding.Decode(image);
    }

    private ColorSpaceDetails? ReadSpace(string written)
    {
        if (PdfKeyTokens.Read(written) is not { } value) return null;

        var details = value is NameToken name && Device(name) is { } device
            ? Asking(read => read.Reading.ResourceStore.GetDeviceColorSpaceDetails(device), _ => NoResources, null)
            : Asking(read => read.Reading.ResourceStore.GetColorSpaceDetails(Asked, null), _ => Named(SpaceCategory, Asked, value), null);

        return details is UnsupportedColorSpaceDetails ? null : details;
    }

    private PdfSmooth? ReadShading(string written)
    {
        if (PdfKeyTokens.Read(written) is not { } value) return null;

        // Asked as a page names it: PdfPig reads a shading only out of the resources it is named in.
        var read = Asking(read => read.Reading.ResourceStore.GetShading(Asked), _ => Named(ShadingCategory, Asked, value), null);
        return read is null ? null : PdfSmoothReading.Read(read);
    }

    private byte[]? ReadTransfer(string written)
    {
        if (PdfKeyTokens.Read(written) is not { } mask) return null;

        // Asked as a page sets it: PdfPig reads a soft mask, and the function it transfers through, only as a graphics state sets it.
        var state = new DictionaryToken(new Dictionary<NameToken, IToken> { [SoftMask] = mask });
        var function = Asking(read => read.Processor.Transfer(Asked), _ => Named(StateCategory, Asked, state), null);
        return function is null ? null : PdfTransferLevels.Of(function);
    }

    /// <summary>
    /// <paramref name="ask"/> answered with the resources <paramref name="resources"/> makes loaded into PdfPig's store — the way it is
    /// asked about a font, a picture or a colour space a page names — and taken out again after; <paramref name="none"/> where nothing
    /// has said which text to read, or PdfPig cannot answer.
    /// </summary>
    private T Asking<T>(Func<Read, T> ask, Func<Read, DictionaryToken> resources, T none)
    {
        lock (ReadingLock)
        {
            if (_read is not { } read) return none;

            read.Reading.ResourceStore.LoadResourceDictionary(resources(read));
            try
            {
                return ask(read);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return none;
            }
            finally
            {
                read.Reading.ResourceStore.UnloadResourceDictionary();
            }
        }
    }

    /// <summary>A resource dictionary naming <paramref name="value"/> <paramref name="name"/> in <paramref name="category"/>.</summary>
    private static DictionaryToken Named(NameToken category, NameToken name, IToken value) => new(new Dictionary<NameToken, IToken>
    {
        [category] = new DictionaryToken(new Dictionary<NameToken, IToken> { [name] = value }),
    });

    /// <summary>The value <paramref name="value"/> is, its reference followed; null where it names nothing.</summary>
    private static IToken? Resolved(Read read, IToken value) =>
        value is IndirectReferenceToken reference ? read.Reading.Scanner.Get(reference.Data)?.Data : value;

    /// <summary>The colour space an inline picture names by a resource's name, or null where it names a space of its own.</summary>
    private static NameToken? SpaceName(DictionaryToken dictionary) =>
        (dictionary.TryGet(InlineSpace, out var written) || dictionary.TryGet(InlineSpaceWritten, out written)) && written is NameToken name ? name : null;

    /// <summary>The device space <paramref name="name"/> is, by its name or an inline picture's abbreviation of it; null for any other.</summary>
    private static ColorSpace? Device(NameToken name) => name.Data switch
    {
        "DeviceGray" or "G" => ColorSpace.DeviceGray,
        "DeviceRGB" or "RGB" => ColorSpace.DeviceRGB,
        "DeviceCMYK" or "CMYK" => ColorSpace.DeviceCMYK,
        _ => null,
    };

    /// <summary>PdfPig reading one text: the scanner over it, what reads through the scanner, and the catalog it was made with.</summary>
    private sealed record Read(PdfTextScanner Scanner, PdfResourceReading Reading, PdfResourceProcessor Processor, string? Catalog);
}
