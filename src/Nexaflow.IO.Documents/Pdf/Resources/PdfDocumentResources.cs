using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Util;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// What a document's pages are drawn with, served to the engine's pdf language (<see cref="IPdfResources"/>) from the document
/// they were read out of — one for each <see cref="PdfDocument"/>, asked for with <see cref="Of"/>.
/// <para>
/// A question names what it asks about as the document's text writes it — <c>6 0 R</c>, <c>[/ICCBased 7 0 R]</c> — and that text
/// is read back into the document's own values (<see cref="PdfKeyTokens"/>) and answered by PdfPig: a font, a colour space, a
/// shading or a function read once and kept under the words it was asked by. PdfPig reads a document through one scanner and one
/// store of loaded resources, neither safe for two threads at once, so the document is read one question at a time
/// (<see cref="Reading"/>); a question already answered reads nothing.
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

    private static readonly ConditionalWeakTable<PdfDocument, PdfDocumentResources> Served = new();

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

    private readonly PdfResourceHook _hook;
    private readonly PdfResourceProcessor _processor;
    private readonly ConcurrentDictionary<string, PdfDocumentFont?> _fonts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ColorSpaceDetails?> _spaces = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PdfSmooth?> _shadings = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]?> _transfers = new(StringComparer.Ordinal);
    private readonly PdfDecodedPictures _pictures = new(PictureBudget);

    private PdfDocumentResources(PdfDocument document)
    {
        _hook = PdfResourceHook.Into(document);
        _processor = new PdfResourceProcessor(_hook);
        _pictures.Decoded += (_, _) => Arrived?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc/>
    /// <remarks>Raised on the thread the picture was decoded on.</remarks>
    public event EventHandler? Arrived;

    /// <summary>Taken while the document is read: PdfPig's scanner and its store of loaded resources serve one thread at a time.</summary>
    internal Lock Reading { get; } = new();

    /// <summary>The document's objects, read only while <see cref="Reading"/> is held.</summary>
    internal UglyToad.PdfPig.Tokenization.Scanner.IPdfTokenScanner Scanner => _hook.PdfScanner;

    /// <summary>What <paramref name="document"/>'s pages are drawn with: one for each document, however often it is asked for.</summary>
    public static PdfDocumentResources Of(PdfDocument document) => Served.GetValue(document, static read => new PdfDocumentResources(read));

    /// <inheritdoc/>
    public IPdfFont? Font(string font) => _fonts.GetOrAdd(font, static (written, self) => self.ReadFont(written), this);

    /// <inheritdoc/>
    public PdfRaster? Picture(string picture) =>
        _pictures.Kept(new PdfPictureKey(picture, null, null), static (key, self) => self.DecodeNamed(key), this);

    /// <inheritdoc/>
    public PdfRaster? Inline(string dictionary, string data, string? colourSpace) =>
        _pictures.Kept(new PdfPictureKey(dictionary, data, colourSpace), static (key, self) => self.DecodeInline(key), this);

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
    internal (LayoutVector Origin, double Advance) Measured(IToken font, byte[] code)
    {
        lock (Reading)
        {
            try
            {
                return Asking(Named(FontCategory, Asked, font), () => _processor.Measure(Asked, code));
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return default;
            }
        }
    }

    private PdfDocumentFont? ReadFont(string written)
    {
        lock (Reading)
        {
            if (PdfKeyTokens.Read(written) is not { } value) return null;

            try
            {
                var font = Asking(Named(FontCategory, Asked, value), () => _hook.ResourceStore.GetFont(Asked));
                return font is null ? null : new PdfDocumentFont(this, font, value, Resolved(value) as DictionaryToken);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return null;
            }
        }
    }

    private PdfRaster? DecodeNamed(PdfPictureKey key)
    {
        IPdfImage? image;
        lock (Reading)
        {
            // A picture a page names is an object of its own: the store finds it by its reference.
            if (PdfKeyTokens.Read(key.Written) is not IndirectReferenceToken reference) return null;
            image = Asking(Named(PictureCategory, Asked, reference), () => _processor.Named(Asked));
        }

        return image is null ? null : PdfPictureDecoding.Decode(image);
    }

    private PdfRaster? DecodeInline(PdfPictureKey key)
    {
        IPdfImage? image;
        lock (Reading)
        {
            if (PdfKeyTokens.Read(key.Written) is not DictionaryToken dictionary) return null;

            var properties = dictionary.Data.ToDictionary(static entry => NameToken.Create(entry.Key), static entry => entry.Value);
            var data = Encoding.Latin1.GetBytes(key.Data ?? string.Empty);

            // A colour space the picture names from the page's resources is put back under the name it gave it.
            var resources = key.Space is { } written && PdfKeyTokens.Read(written) is { } space && SpaceName(dictionary) is { } name
                ? Named(SpaceCategory, name, space)
                : NoResources;
            image = Asking(resources, () => _processor.Inline(properties, data));
        }

        return image is null ? null : PdfPictureDecoding.Decode(image);
    }

    private ColorSpaceDetails? ReadSpace(string written)
    {
        lock (Reading)
        {
            if (PdfKeyTokens.Read(written) is not { } value) return null;

            try
            {
                var details = value is NameToken name && Device(name) is { } device
                    ? _hook.ResourceStore.GetDeviceColorSpaceDetails(device)
                    : Asking(Named(SpaceCategory, Asked, value), () => _hook.ResourceStore.GetColorSpaceDetails(Asked, null));
                return details is UnsupportedColorSpaceDetails ? null : details;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return null;
            }
        }
    }

    private PdfSmooth? ReadShading(string written)
    {
        lock (Reading)
        {
            if (PdfKeyTokens.Read(written) is not { } value) return null;

            try
            {
                // Asked as a page names it: PdfPig reads a shading only out of the resources it is named in.
                var read = Asking(Named(ShadingCategory, Asked, value), () => _hook.ResourceStore.GetShading(Asked));
                return read is null ? null : PdfSmoothReading.Read(read);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return null;
            }
        }
    }

    private byte[]? ReadTransfer(string written)
    {
        lock (Reading)
        {
            if (PdfKeyTokens.Read(written) is not { } mask) return null;

            try
            {
                // Asked as a page sets it: PdfPig reads a soft mask, and the function it transfers through, only as a graphics state sets it.
                var state = new DictionaryToken(new Dictionary<NameToken, IToken> { [SoftMask] = mask });
                var function = Asking(Named(StateCategory, Asked, state), () => _processor.Transfer(Asked));
                return function is null ? null : PdfTransferLevels.Of(function);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// <paramref name="ask"/> answered with <paramref name="resources"/> loaded into PdfPig's store — the way it is asked about a
    /// font, a picture or a colour space a page names — and taken out again after.
    /// </summary>
    private T Asking<T>(DictionaryToken resources, Func<T> ask)
    {
        _hook.ResourceStore.LoadResourceDictionary(resources);
        try
        {
            return ask();
        }
        finally
        {
            _hook.ResourceStore.UnloadResourceDictionary();
        }
    }

    /// <summary>A resource dictionary naming <paramref name="value"/> <paramref name="name"/> in <paramref name="category"/>.</summary>
    private static DictionaryToken Named(NameToken category, NameToken name, IToken value) => new(new Dictionary<NameToken, IToken>
    {
        [category] = new DictionaryToken(new Dictionary<NameToken, IToken> { [name] = value }),
    });

    /// <summary>The value <paramref name="value"/> is, its reference followed; null where it names nothing.</summary>
    private IToken? Resolved(IToken value) => value is IndirectReferenceToken reference ? _hook.PdfScanner.Get(reference.Data)?.Data : value;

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
}
