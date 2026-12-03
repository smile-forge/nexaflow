using System.Diagnostics;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Geometry;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.Outline.Destinations;
using UglyToad.PdfPig.Parser;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// The way into what PdfPig reads a document with — its scanner, its store of loaded resources, its filters and its content
/// parser — which it gives only to a page factory. Registered on a document (<see cref="Into"/>), PdfPig makes it with the very
/// ones its own pages are read with, and <see cref="PdfDocumentResources"/> asks them about fonts, pictures, colour spaces and
/// shadings a page names. It makes no page: its page kind (<see cref="Unmade"/>) cannot be asked for from outside it.
/// </summary>
internal sealed class PdfResourceHook(
    IPdfTokenScanner pdfScanner,
    IResourceStore resourceStore,
    ILookupFilterProvider filterProvider,
    IPageContentParser pageContentParser,
    ParsingOptions parsingOptions)
    : BasePageFactory<PdfResourceHook.Unmade>(pdfScanner, resourceStore, filterProvider, pageContentParser, parsingOptions)
{
    /// <summary>The hook into <paramref name="document"/>'s reading, registered on it as a page factory.</summary>
    public static PdfResourceHook Into(PdfDocument document)
    {
        PdfResourceHook? hooked = null;
        document.AddPageFactory<Unmade, PdfResourceHook>(made => hooked = made);
        return hooked ?? throw new InvalidOperationException("PdfPig registered the page factory without making it.");
    }

    protected override Unmade ProcessPage(
        int pageNumber,
        DictionaryToken dictionary,
        NamedDestinations namedDestinations,
        MediaBox mediaBox,
        CropBox cropBox,
        UserSpaceUnit userSpaceUnit,
        PageRotationDegrees rotation,
        TransformationMatrix initialMatrix,
        IReadOnlyList<IGraphicsStateOperation> operations,
        CancellationToken token) =>
        throw new UnreachableException("Nothing outside the hook can name its page kind, so no page of it is ever asked for.");

    /// <summary>The page kind the hook is registered under: one nothing makes.</summary>
    public sealed class Unmade
    {
        private Unmade()
        {
        }
    }
}
