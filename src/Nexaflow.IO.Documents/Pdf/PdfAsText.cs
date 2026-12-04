using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.CrossReference;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf;

/// <summary>
/// A PDF written out as the text the engine reads it in (the <c>pdf</c> language, <c>Nexaflow.Markdown.Pdf</c>): every object
/// a page draws with, in PDF's own syntax, a character to each byte.
/// <para>
/// <strong>What it says, in the order it is shown.</strong> First <c>%%Shared</c>: the document's catalog and every object
/// the pages reach that is not itself a page — fonts, forms, patterns, annotations. Then each page, <c>%%Page</c> and its
/// number, in the order it is read: the page's object, with what it inherits from the page tree said on it, and the streams
/// it is drawn from. So a page is one stretch of the text, and moving a page is moving its stretch.
/// </para>
/// <para>
/// <strong>What is drawn is written as it reads; what is data is not written at all.</strong> A stream holding operators —
/// a page's contents, a form, a tiling pattern's cell, a Type 3 glyph — is written decoded, its <c>/Filter</c> gone and its
/// <c>/Length</c> what it decoded to. Any other stream — a picture, a font program, a colour profile, a sampled function — is
/// written as its dictionary marked <c>/Held true</c>, with no data: its bytes are the document's to hand over when they are
/// asked for (<see cref="PdfTextDocument.Held"/>), so a scanned document is not written out a second time.
/// </para>
/// <para>
/// Objects keep their numbers, so a reference in the text names the object it names in the file.
/// </para>
/// </summary>
public static class PdfAsText
{
    /// <summary>What the text starts with: which reading of a PDF it is.</summary>
    public const string Header = "%NFPDF-1";

    /// <summary>The line that opens the objects the pages share.</summary>
    public const string Shared = "%%Shared";

    /// <summary>What the line opening each page starts with, its number after it.</summary>
    public const string Page = "%%Page ";

    /// <summary>The key a stream written without its data is marked with.</summary>
    public const string HeldKey = "Held";

    /// <summary>The keys a page takes from the page tree above it where it does not say them itself (ISO 32000-1, 7.7.3.4).</summary>
    private static readonly string[] Inherited = ["Resources", "MediaBox", "CropBox", "Rotate"];

    /// <summary>What says how a page is shown: its boxes and its rotation.</summary>
    private static readonly string[] Shown = ["MediaBox", "CropBox", "Rotate"];

    /// <summary><paramref name="document"/> written out as text — see <see cref="PdfAsText"/>.</summary>
    public static PdfTextDocument Read(PdfDocument document, CancellationToken ct) => Text(document, null, ct);

    /// <summary>
    /// <paramref name="document"/> written out as text to be joined into another's (<c>PdfPageEdits.Inserted</c>): every stream of it
    /// written without its data held by <paramref name="heldBy"/>, the streams of the document it joins, as one added there (<c>/Held</c>
    /// and a number). Its bytes are copied, so the text says the same once <paramref name="document"/> is closed. See <see cref="PdfAsText"/>.
    /// </summary>
    public static PdfTextDocument Read(PdfDocument document, PdfHeldStreams heldBy, CancellationToken ct) => Text(document, heldBy, ct);

    /// <summary><paramref name="document"/> written out as text, its streams held by <paramref name="heldBy"/> where it is given, else by the document.</summary>
    private static PdfTextDocument Text(PdfDocument document, PdfHeldStreams? heldBy, CancellationToken ct)
    {
        var scanner = document.Structure.TokenScanner;
        var writing = new Writing(scanner, heldBy, ct);

        var pages = writing.Pages(document.Structure.Catalog.CatalogDictionary);

        var trailer = document.Structure.Trailer;
        writing.Catalog(trailer.Root, document.Structure.Catalog.CatalogDictionary);
        if (trailer.Info is { } info) writing.Reach(info);
        writing.ShareRepeatedContents(pages);
        foreach (var page in pages)
            writing.Reach(page.Dictionary, skipping: "Contents");

        var text = new StringBuilder();
        text.Append(Header).Append('\n').Append(Shared).Append('\n');
        WriteTrailer(text, trailer);
        writing.WriteShared(text);

        for (var at = 0; at < pages.Count; at++)
        {
            ct.ThrowIfCancellationRequested();
            text.Append(Page).Append((at + 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
            writing.WritePage(text, pages[at]);
        }

        return new PdfTextDocument(text.ToString(), pages.Count, writing.Held);
    }

    /// <summary>
    /// What the document says of itself, first among the shared, in PDF's words: <c>trailer</c>, then the catalog it is read from
    /// and the dictionary describing it.
    /// </summary>
    private static void WriteTrailer(StringBuilder text, TrailerDictionary trailer)
    {
        var said = new Dictionary<NameToken, IToken> { [NameToken.Create("Root")] = new IndirectReferenceToken(trailer.Root) };
        if (trailer.Info is { } info) said[NameToken.Create("Info")] = info;

        text.Append(TrailerKeyword).Append('\n');
        PdfSyntax.Write(new DictionaryToken(said), text);
        text.Append('\n');
    }

    /// <summary>The keyword the document's own description is written after.</summary>
    public const string TrailerKeyword = "trailer";

    /// <summary>One page as the page tree holds it: its object, with what it inherits said on it.</summary>
    private sealed record PageObject(IndirectReference Reference, DictionaryToken Dictionary);

    /// <summary>
    /// One writing of one document: the objects found to write, and how each is written — a stream written without its data held by
    /// <paramref name="heldBy"/> where it is given.
    /// </summary>
    private sealed class Writing(IPdfTokenScanner scanner, PdfHeldStreams? heldBy, CancellationToken ct)
    {
        /// <summary>Every object written in the shared section, by number, with whether a stream of it is drawn from.</summary>
        private readonly SortedDictionary<long, (IndirectReference Reference, bool Drawn)> _shared = [];

        /// <summary>The objects that are pages, or the tree they hang in: never written among the shared.</summary>
        private readonly HashSet<IndirectReference> _tree = [];

        /// <summary>What the streams written out whole are decoded through.</summary>
        private readonly PdfFilterProvider _filters = new();

        /// <summary>The streams written without their data.</summary>
        public HashSet<long> Held { get; } = [];

        /// <summary>The document's pages, in order, from the catalog's page tree — a broken branch read past, a loop read once.</summary>
        public List<PageObject> Pages(DictionaryToken catalog)
        {
            var pages = new List<PageObject>();
            if (!catalog.Data.TryGetValue("Pages", out var root) || root is not IndirectReferenceToken { Data: var at }) return pages;

            Walk(at, new Dictionary<string, IToken>(), pages);
            return pages;
        }

        private void Walk(IndirectReference at, Dictionary<string, IToken> inherited, List<PageObject> pages)
        {
            ct.ThrowIfCancellationRequested();
            if (!_tree.Add(at) || Resolved(at) is not DictionaryToken node) return;

            var type = node.Data.TryGetValue("Type", out var named) && named is NameToken name ? name.Data : null;
            var isPage = type == "Page" || (type is null && !node.Data.ContainsKey("Kids"));

            if (isPage)
            {
                var said = new Dictionary<string, IToken>(StringComparer.Ordinal);
                foreach (var (key, value) in node.Data)
                    if (key != "Parent") said[key] = value;

                foreach (var key in Inherited)
                    if (!said.ContainsKey(key) && inherited.TryGetValue(key, out var value)) said[key] = value;

                // How the page is shown is written as it is, never as a reference, so its size is read from its own stretch.
                foreach (var key in Shown)
                    if (said.TryGetValue(key, out var value) && Direct(value) is { } direct) said[key] = direct;

                // The streams it is drawn from are named on the page itself, never through an array held apart: that array is no
                // object the text writes, and a page naming it would be drawn from nothing.
                if (said.TryGetValue("Contents", out var contents) && contents is IndirectReferenceToken && Resolved(contents) is ArrayToken streams)
                    said["Contents"] = streams;

                pages.Add(new PageObject(at, new DictionaryToken(said.ToDictionary(pair => NameToken.Create(pair.Key), pair => pair.Value))));
                return;
            }

            var passed = new Dictionary<string, IToken>(inherited, StringComparer.Ordinal);
            foreach (var key in Inherited)
                if (node.Data.TryGetValue(key, out var value)) passed[key] = value;

            if (node.Data.TryGetValue("Kids", out var kids) && Resolved(kids) is ArrayToken children)
                foreach (var kid in children.Data)
                    if (kid is IndirectReferenceToken { Data: var child }) Walk(child, passed, pages);
        }

        /// <summary><paramref name="token"/> with any reference it is, or any its items are, followed to what it names.</summary>
        private IToken? Direct(IToken token) => Resolved(token) switch
        {
            ArrayToken array => new ArrayToken([.. array.Data.Select(item => Resolved(item) ?? item)]),
            var found => found,
        };

        /// <summary>
        /// The catalog, among the shared, and everything it reaches but the page tree — which is not written: the pages are, in order,
        /// each where it is shown.
        /// </summary>
        public void Catalog(IndirectReference at, DictionaryToken catalog)
        {
            _shared[Key(at)] = (at, false);
            Reach(catalog, skipping: "Pages");
        }

        /// <summary>
        /// Puts among the shared, drawn, a content stream more than one page is drawn from — so it is written once, as every object
        /// is, and each page that draws it names it.
        /// </summary>
        public void ShareRepeatedContents(IEnumerable<PageObject> pages)
        {
            var seen = new HashSet<IndirectReference>();
            foreach (var page in pages)
                foreach (var at in Contents(page))
                    if (!seen.Add(at)) _shared[Key(at)] = (at, true);
        }

        /// <summary>The streams a page is drawn from, in order.</summary>
        private IEnumerable<IndirectReference> Contents(PageObject page)
        {
            if (!page.Dictionary.Data.TryGetValue("Contents", out var contents)) yield break;

            IEnumerable<IToken> streams = Resolved(contents) is ArrayToken array ? array.Data : [contents];
            foreach (var stream in streams)
                if (stream is IndirectReferenceToken { Data: var at }) yield return at;
        }

        /// <summary>Finds every object <paramref name="token"/> reaches, and it.</summary>
        public void Reach(IToken token) => Reach(token, drawn: false, under: null);

        /// <summary>Finds every object <paramref name="token"/> reaches, but what is under <paramref name="skipping"/> at its top.</summary>
        public void Reach(DictionaryToken token, string skipping)
        {
            foreach (var (key, value) in token.Data)
                if (key != skipping) Reach(value, drawn: false, under: key);
        }

        /// <param name="drawn">Whether a stream <paramref name="token"/> is, or names, is drawn from.</param>
        /// <param name="under">The key <paramref name="token"/> is the value of, which says what the streams it holds are for.</param>
        private void Reach(IToken token, bool drawn, string? under)
        {
            switch (token)
            {
                case IndirectReferenceToken { Data: var at }:
                    if (_tree.Contains(at) || _shared.ContainsKey(Key(at))) return;
                    if (Resolved(at) is not { } found) return;
                    if (found is DictionaryToken node && IsPageTree(node)) return;

                    _shared[Key(at)] = (at, drawn || Drawn(found));
                    Reach(found, drawn: false, under);
                    return;

                case StreamToken stream:
                    Reach(stream.StreamDictionary, drawn: false, under: null);
                    return;

                case DictionaryToken dictionary:
                    // A Type 3 font's glyphs are drawn, and so are an annotation's appearances — straight under /AP, or under one
                    // of its states.
                    var holdsDrawn = under is "CharProcs" or "AP" or AppearanceStates;
                    var below = under == "AP" ? AppearanceStates : null;

                    foreach (var (key, value) in dictionary.Data)
                        if (key is not ("Parent" or "P") || value is not IndirectReferenceToken { Data: var up } || !IsPageOrTree(up))
                            Reach(value, drawn: holdsDrawn, under: below ?? key);
                    return;

                case ArrayToken array:
                    foreach (var item in array.Data) Reach(item, drawn, under);
                    return;
            }
        }

        /// <summary>What the dictionaries under an appearance's /N, /R or /D are reached under: each of its values is a state's appearance.</summary>
        private const string AppearanceStates = "\0AP states";

        /// <summary>Whether a stream is drawn from — operators, not data: a form, or a tiling pattern's cell.</summary>
        private static bool Drawn(IToken token) =>
            token is StreamToken { StreamDictionary: var dictionary }
            && ((dictionary.Data.TryGetValue("Subtype", out var subtype) && subtype is NameToken { Data: "Form" })
                || (dictionary.Data.TryGetValue("PatternType", out var kind) && kind is NumericToken { Int: 1 }));

        private bool IsPageOrTree(IndirectReference at) => _tree.Contains(at) || (Resolved(at) is DictionaryToken dictionary && IsPageTree(dictionary));

        private static bool IsPageTree(DictionaryToken dictionary) =>
            dictionary.Data.TryGetValue("Type", out var type) && type is NameToken { Data: "Page" or "Pages" };

        public void WriteShared(StringBuilder text)
        {
            foreach (var (_, (at, drawn)) in _shared)
            {
                ct.ThrowIfCancellationRequested();
                if (Resolved(at) is { } found) WriteObject(text, at, found, drawn);
            }
        }

        public void WritePage(StringBuilder text, PageObject page)
        {
            WriteObject(text, page.Reference, page.Dictionary, drawn: false);

            foreach (var at in Contents(page))
                if (!_shared.ContainsKey(Key(at)) && Resolved(at) is StreamToken found)
                    WriteObject(text, at, found, drawn: true);
        }

        private void WriteObject(StringBuilder text, IndirectReference at, IToken found, bool drawn)
        {
            text.Append(at.ObjectNumber.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(at.Generation.ToString(CultureInfo.InvariantCulture)).Append(" obj\n");

            if (found is StreamToken stream)
            {
                if (drawn && Decoded(stream) is { } bytes)
                {
                    var said = stream.StreamDictionary.Data
                        .Where(pair => pair.Key is not ("Filter" or "DecodeParms" or "DL" or "Length"))
                        .ToDictionary(pair => NameToken.Create(pair.Key), pair => pair.Value);
                    said[NameToken.Create("Length")] = new NumericToken(bytes.Length);

                    PdfSyntax.Write(new DictionaryToken(said), text);
                    text.Append("\nstream\n").Append(Encoding.Latin1.GetString(bytes)).Append("\nendstream");
                }
                else
                {
                    var said = stream.StreamDictionary.Data.ToDictionary(pair => NameToken.Create(pair.Key), pair => pair.Value);
                    if (heldBy is not null)
                    {
                        said[NameToken.Create(HeldKey)] = new NumericToken(heldBy.Add(stream.Data.ToArray()));
                    }
                    else
                    {
                        said[NameToken.Create(HeldKey)] = BooleanToken.True;
                        Held.Add(Key(at));
                    }

                    PdfSyntax.Write(new DictionaryToken(said), text);
                }
            }
            else if (found is DictionaryToken { Data: var said } && said.TryGetValue("Type", out var type) && type is NameToken { Data: "Catalog" })
            {
                // The catalog without its page tree, which the pages written in order stand for.
                PdfSyntax.Write(new DictionaryToken(said.Where(pair => pair.Key != "Pages").ToDictionary(pair => NameToken.Create(pair.Key), pair => pair.Value)), text);
            }
            else
            {
                PdfSyntax.Write(found, text);
            }

            text.Append("\nendobj\n");
        }

        /// <summary>A drawn stream's operators, or null where its filters cannot be undone.</summary>
        private byte[]? Decoded(StreamToken stream)
        {
            try { return stream.Decode(_filters).ToArray(); }
            catch (Exception failure) when (failure is not OperationCanceledException) { return null; }
        }

        private IToken? Resolved(IToken token) => token is IndirectReferenceToken { Data: var at } ? Resolved(at) : token;

        private IToken? Resolved(IndirectReference at)
        {
            try { return scanner.Get(at)?.Data; }
            catch (Exception failure) when (failure is not OperationCanceledException) { return null; }
        }

        private static long Key(IndirectReference at) => at.ObjectNumber;
    }
}

/// <summary>A PDF as text (<see cref="PdfAsText"/>).</summary>
/// <param name="Text">The text, a character to each byte.</param>
/// <param name="Pages">How many pages it holds.</param>
/// <param name="Held">The numbers of the streams written without their data, which the document hands over when asked.</param>
public sealed record PdfTextDocument(string Text, int Pages, IReadOnlySet<long> Held);
