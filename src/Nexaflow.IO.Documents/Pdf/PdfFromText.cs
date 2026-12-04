using System.Globalization;
using System.IO.Compression;
using System.Text;
using Nexaflow.IO.Documents.Pdf.Resources;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pdf;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf;

/// <summary>
/// The PDF file a text in the engine's <c>pdf</c> language says — <see cref="PdfAsText"/> the other way: every object as the text
/// writes it, and the pages in the order their stretches stand, so whatever was done to the text — a page moved, split, turned, a
/// picture replaced — is what the file says.
/// <para>
/// <strong>What was drawn is packed again; what was held is handed back.</strong> A stream written as its operators is compressed
/// (<c>/FlateDecode</c>). A stream written <c>/Held</c> takes its bytes, packed as they were, from where they are held
/// (<see cref="PdfHeldStreams"/>), and its dictionary keeps the filters that unpack them.
/// </para>
/// <para>
/// <strong>What nothing reaches is left out.</strong> Only the objects the trailer and the pages reach are written, so a page taken
/// out of the text takes with it whatever only it drew with.
/// </para>
/// <para>
/// <strong>The page tree is made from the pages' order.</strong> The text holds no page tree — each page says what it inherited — so
/// one is written, flat, its kids the pages in the order their stretches stand, and the catalog is made to name it. Where an object's
/// number is written twice, the first is the one written, as the engine reads it (<see cref="PdfObjects"/>).
/// </para>
/// <para>
/// Nothing is refused: an object the text cannot say as a value is written as it is spelled, and a held stream with nothing held
/// for it is written empty.
/// </para>
/// </summary>
public static class PdfFromText
{
    private static readonly NameToken TypeKey = NameToken.Create("Type");
    private static readonly NameToken PagesKey = NameToken.Create("Pages");
    private static readonly NameToken KidsKey = NameToken.Create("Kids");
    private static readonly NameToken CountKey = NameToken.Create("Count");
    private static readonly NameToken ParentKey = NameToken.Create("Parent");
    private static readonly NameToken LengthKey = NameToken.Create("Length");
    private static readonly NameToken FilterKey = NameToken.Create("Filter");
    private static readonly NameToken HeldKey = NameToken.Create(PdfAsText.HeldKey);
    private static readonly NameToken SizeKey = NameToken.Create("Size");
    private static readonly NameToken Flate = NameToken.Create("FlateDecode");

    /// <summary>What a stream written as its operators no longer says once it is packed again.</summary>
    private static readonly string[] Unpacked = ["Filter", "DecodeParms", "DL", "Length"];

    /// <summary>What the trailer of a file read before says that this file does not: where an older one was, and how it was locked.</summary>
    private static readonly string[] Superseded = ["Size", "Prev", "XRefStm", "Encrypt"];

    /// <summary>Writes the PDF <paramref name="text"/> says into <paramref name="into"/>, its held streams from <paramref name="held"/>.</summary>
    public static void Write(string text, PdfHeldStreams held, Stream into, CancellationToken ct)
    {
        var read = Read(PdfParser.Parse(text));
        var catalog = read.Trailer is { } said && PdfValues.Reference(PdfValues.Entry(said, "Root")) is { } root ? root : (long?)null;
        var tree = read.Objects.Count == 0 ? 1 : read.Objects.Max(static written => written.Number) + 1;

        var reached = Reached(read);
        var file = new Output(into);
        file.Text("%PDF-1.7\n%âãÏÓ\n");

        var offsets = new SortedDictionary<long, (long Offset, int Generation)>();
        foreach (var written in read.Objects)
        {
            ct.ThrowIfCancellationRequested();
            if (!reached.Contains(written.Number)) continue;

            offsets[written.Number] = (file.Position, written.Generation);
            WriteObject(file, written, held, read.Pages.Contains(written) ? tree : null, written.Number == catalog ? tree : null);
        }

        offsets[tree] = (file.Position, 0);
        WritePageTree(file, tree, read.Pages);

        var size = tree + 1;
        var table = file.Position;
        file.Text($"xref\n0 {size.ToString(CultureInfo.InvariantCulture)}\n0000000000 65535 f \n");
        for (var number = 1L; number < size; number++)
            file.Text(offsets.TryGetValue(number, out var at)
                ? $"{at.Offset:D10} {at.Generation:D5} n \n"
                : "0000000000 65535 f \n");

        file.Text("trailer\n");
        file.Text(Said(Trailer(read.Trailer, size)));
        file.Text($"\nstartxref\n{table.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");
    }

    /// <summary>One object as the text writes it: its number, generation, value and the operators of the stream it holds, if any.</summary>
    private sealed record Written(long Number, int Generation, ContentNode? Body, ContentNode? Stream);

    /// <summary>What the text says: its objects, each number once, the pages among them in order, and the trailer.</summary>
    private sealed record Reading(List<Written> Objects, List<Written> Pages, ContentNode? Trailer);

    private static Reading Read(ContentNode root)
    {
        var objects = new List<Written>();
        var pages = new List<Written>();
        var numbered = new HashSet<long>();
        ContentNode? trailer = null;

        foreach (var section in root.SelfAndDescendants())
        {
            if (section.Kind is not (PdfKinds.Shared or PdfKinds.Page)) continue;

            // What the pages share holds no page; a page's stretch holds its page first, then the streams it is drawn from.
            var pageFound = section.Kind != PdfKinds.Page;
            foreach (var part in section.Children)
            {
                if (part.Kind == PdfKinds.Trailer)
                {
                    trailer ??= part.Children.FirstOrDefault(static value => value.Kind == PdfKinds.Dictionary);
                    continue;
                }

                if (part.Kind != PdfKinds.Object || Numbered(part) is not { } written || !numbered.Add(written.Number)) continue;
                objects.Add(written);

                if (!pageFound && PdfValues.Name(PdfValues.Entry(written.Body, "Type")) == "Page")
                {
                    pages.Add(written);
                    pageFound = true;
                }
            }
        }

        return new Reading(objects, pages, trailer);
    }

    /// <summary><paramref name="written"/> as an object, or null where it says no number.</summary>
    private static Written? Numbered(ContentNode written)
    {
        if (PdfValues.Number(written.Part(PdfRoles.ObjectNumber)) is not { } number || number < 1 || number != Math.Floor(number)) return null;

        var generation = PdfValues.Number(written.Part(PdfRoles.Generation)) is { } said && said >= 0 ? (int)said : 0;
        var stream = written.Children.FirstOrDefault(static part => part.Kind == PdfKinds.Stream)?.Part(Roles.Body);

        return new Written((long)number, generation, written.Part(Roles.Body), stream);
    }

    /// <summary>
    /// The objects the file holds: those the trailer and the pages reach, every reference followed — so what nothing reaches any more, a
    /// page taken out and whatever only it drew with, is left out.
    /// </summary>
    private static HashSet<long> Reached(Reading read)
    {
        var written = new Dictionary<long, Written>();
        foreach (var each in read.Objects) written.TryAdd(each.Number, each);

        var reached = new HashSet<long>();
        var waiting = new Stack<long>();

        Reach(read.Trailer);
        foreach (var page in read.Pages)
            if (reached.Add(page.Number))
                waiting.Push(page.Number);

        while (waiting.TryPop(out var number)) Reach(written[number].Body);

        return reached;

        void Reach(ContentNode? value)
        {
            if (value is null) return;

            foreach (var part in value.SelfAndDescendants())
                if (PdfValues.Reference(part) is { } number && written.ContainsKey(number) && reached.Add(number))
                    waiting.Push(number);
        }
    }

    /// <summary>
    /// One object: its value as written, or — where it holds a stream, is a page, or is the catalog — as read and said again with what
    /// the file needs of it: its stream's length and filter, the page tree it hangs in, the page tree it names.
    /// </summary>
    private static void WriteObject(Output file, Written written, PdfHeldStreams held, long? parent, long? pages)
    {
        file.Text($"{written.Number.ToString(CultureInfo.InvariantCulture)} {written.Generation.ToString(CultureInfo.InvariantCulture)} obj\n");

        var holding = written.Body is { } body ? PdfValues.Entry(body, PdfAsText.HeldKey) : null;
        var changes = written.Stream is not null || holding is not null || parent is not null || pages is not null;
        var value = changes && written.Body is { } read ? PdfKeyTokens.Read(read.Print()) as DictionaryToken : null;

        if (value is null)
        {
            file.Text(written.Body?.Print() ?? "null");
            file.Text("\nendobj\n");
            return;
        }

        var entries = value.Data.ToDictionary(static pair => NameToken.Create(pair.Key), static pair => pair.Value);
        if (parent is { } tree) entries[ParentKey] = new IndirectReferenceToken(new IndirectReference(tree, 0));
        if (pages is { } named) entries[PagesKey] = new IndirectReferenceToken(new IndirectReference(named, 0));

        byte[]? data = null;
        if (holding is not null)
        {
            data = held.Bytes(holding, written.Number, written.Generation) ?? [];
            entries.Remove(HeldKey);
        }
        else if (written.Stream is { } operations)
        {
            foreach (var key in Unpacked) entries.Remove(NameToken.Create(key));
            entries[FilterKey] = Flate;
            data = Packed(Operators(operations));
        }

        if (data is not null) entries[LengthKey] = new NumericToken(data.Length);

        file.Text(Said(new DictionaryToken(entries)));
        if (data is not null)
        {
            file.Text("\nstream\n");
            file.Bytes(data);
            file.Text("\nendstream");
        }

        file.Text("\nendobj\n");
    }

    /// <summary>The page tree: one node, its kids the pages in the order their stretches stand.</summary>
    private static void WritePageTree(Output file, long number, List<Written> pages)
    {
        var kids = pages.Select(static page => (IToken)new IndirectReferenceToken(new IndirectReference(page.Number, page.Generation))).ToList();
        var tree = new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [TypeKey] = PagesKey,
            [KidsKey] = new ArrayToken(kids),
            [CountKey] = new NumericToken(pages.Count),
        });

        file.Text($"{number.ToString(CultureInfo.InvariantCulture)} 0 obj\n");
        file.Text(Said(tree));
        file.Text("\nendobj\n");
    }

    /// <summary>The trailer the text writes, with this file's size and nothing of a file read before it.</summary>
    private static DictionaryToken Trailer(ContentNode? written, long size)
    {
        var entries = new Dictionary<NameToken, IToken>();
        if (written is not null && PdfKeyTokens.Read(written.Print()) is DictionaryToken said)
            foreach (var (key, value) in said.Data)
                if (!Superseded.Contains(key)) entries[NameToken.Create(key)] = value;

        entries[SizeKey] = new NumericToken(size);
        return new DictionaryToken(entries);
    }

    /// <summary>
    /// A stream's operators as bytes, a character to each: what the text holds between <c>stream</c> and <c>endstream</c>, less the
    /// line end the text set before <c>endstream</c>.
    /// </summary>
    internal static byte[] Operators(ContentNode operations)
    {
        var said = operations.Print();
        if (said.EndsWith("\r\n", StringComparison.Ordinal)) said = said[..^2];
        else if (said.EndsWith('\n') || said.EndsWith('\r')) said = said[..^1];

        return Encoding.Latin1.GetBytes(said);
    }

    /// <summary><paramref name="data"/> packed as <c>/FlateDecode</c> unpacks it: a zlib stream.</summary>
    internal static byte[] Packed(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(data);
        return packed.ToArray();
    }

    /// <summary><paramref name="token"/> in PDF's syntax.</summary>
    private static string Said(IToken token)
    {
        var text = new StringBuilder();
        PdfSyntax.Write(token, text);
        return text.ToString();
    }

    /// <summary>Where a file is written, a character of text to each byte, and how far into it the next byte goes.</summary>
    private sealed class Output(Stream into)
    {
        public long Position { get; private set; }

        public void Text(string said) => Bytes(Encoding.Latin1.GetBytes(said));

        public void Bytes(byte[] bytes)
        {
            into.Write(bytes);
            Position += bytes.Length;
        }
    }
}
