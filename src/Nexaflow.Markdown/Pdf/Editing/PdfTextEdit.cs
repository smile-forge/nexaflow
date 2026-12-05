using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// One edit of a PDF written as text, gathered before anything is written — entries of objects' dictionaries given new values,
/// objects written anew or taken out, objects added to what the pages share, and the pages in the order they are to stand — and
/// then said as one change (<see cref="Change"/>) whose writes never overlap.
/// <para>
/// <strong>What stays, stays where it is.</strong> The longest run of pages already in their order is left in place, only the
/// lines opening them numbered again; every other page is taken out and written again where it now goes — its own stretch of the
/// document, shared rather than copied, with whatever this edit writes inside it.
/// </para>
/// <para>
/// <strong>What an edit leaves alone is not written.</strong> An object whose value reads the same once its entries are set is
/// left as it was, so an edit's writes are only what it changes.
/// </para>
/// </summary>
internal sealed class PdfTextEdit
{
    private readonly Dictionary<long, Dictionary<string, string?>> _entries = [];
    private readonly Dictionary<long, string> _bodies = [];
    private readonly HashSet<long> _removed = [];
    private readonly List<ContentDocument> _added = [];

    private readonly HashSet<long> _shared = [];
    private readonly List<(long Copy, long Of, IReadOnlyDictionary<string, string?> Sets)> _copies = [];
    private HashSet<long> _lifted = [];

    private readonly List<PdfInsertedDocument> _inserted = [];
    private IReadOnlyList<PdfPageText>? _pages;
    private long _next;

    public PdfTextEdit(ContentDocument document, PdfObjects objects)
    {
        Document = document;
        Objects = objects;
        _next = objects.Highest + 1;
    }

    /// <summary>The text as it stands.</summary>
    public ContentDocument Document { get; }

    /// <summary>Its objects, where each stands.</summary>
    public PdfObjects Objects { get; }

    /// <summary>
    /// Gives <paramref name="key"/> of object <paramref name="number"/>'s dictionary <paramref name="value"/>, as PDF spells it
    /// (<see cref="PdfWritten"/>) — or takes the entry out, for null.
    /// </summary>
    public void Set(long number, string key, string? value)
    {
        if (!_entries.TryGetValue(number, out var entries)) _entries[number] = entries = new Dictionary<string, string?>(StringComparer.Ordinal);
        entries[key] = value;
    }

    /// <summary>Writes object <paramref name="number"/>'s value anew as <paramref name="body"/>; a stream it holds stays as it is.</summary>
    public void Replace(long number, string body) => _bodies[number] = body;

    /// <summary>Takes object <paramref name="number"/> out of the text, and the line it ends.</summary>
    public void Remove(long number) => _removed.Add(number);

    /// <summary>
    /// Adds an object holding <paramref name="body"/> — and, where it is a stream, <paramref name="stream"/>'s operators — to what the
    /// pages share; the number it is given.
    /// </summary>
    public long Add(string body, string? stream = null)
    {
        var number = _next++;
        _added.Add(ContentDocument.Of(PdfWritten.Object(number, body, stream)));
        return number;
    }

    /// <summary>
    /// Puts object <paramref name="number"/> among what the pages share, where it is written in a page's own stretch — a page's content
    /// stream another page, or a form, now draws too — keeping its number, so whatever names it names it still; nothing, where it is
    /// shared already.
    /// </summary>
    public void Share(long number) => _shared.Add(number);

    /// <summary>
    /// Adds a copy of object <paramref name="number"/> as this edit leaves it, with <paramref name="sets"/> given its dictionary, to what
    /// the pages share; the number it is given. A stream is copied with what it is drawn with; one whose data is held (<c>/Held</c>) is
    /// no object to copy, its data being the original's alone.
    /// </summary>
    /// <exception cref="ArgumentException">The object is held, or the text has no such object.</exception>
    public long Copy(long number, IReadOnlyDictionary<string, string?> sets)
    {
        if (Objects.Object(number)?.Part(Roles.Body) is not { } body) throw new ArgumentException($"The text has no object {number} to copy.", nameof(number));
        if (PdfValues.Entry(body, Held) is not null) throw new ArgumentException($"Object {number}'s data is held, so it is shared rather than copied.", nameof(number));

        var copy = _next++;
        _copies.Add((copy, number, sets));
        return copy;
    }

    /// <summary>
    /// Another PDF's text — <paramref name="text"/>, as <see cref="PdfParser"/> reads one — joined into this one: numbered past every
    /// object this edit has numbered, what its pages share written among what this document's pages share once the change is said, and
    /// its pages where <see cref="Arrange"/> puts them (<see cref="PageText"/>). What is set of its objects is written in them.
    /// </summary>
    public PdfInsertedDocument Insert(string text)
    {
        var inserted = new PdfInsertedDocument(text, _next - 1);
        _next = Math.Max(_next, inserted.Highest + 1);
        _inserted.Add(inserted);
        return inserted;
    }

    /// <summary>Page <paramref name="index"/> of <paramref name="inserted"/> as this edit leaves it: its objects, the page's first.</summary>
    public string PageText(PdfInsertedDocument inserted, int index) => Joined(inserted.PageObjects[index]);

    /// <summary>A number no object of the text has, for an object this edit writes into a page of its own (<see cref="PdfPageText.Written"/>).</summary>
    public long Number() => _next++;

    /// <summary>The pages as they are to stand, in order.</summary>
    public void Arrange(IReadOnlyList<PdfPageText> pages) => _pages = pages;

    /// <summary>Everything gathered, as one change to the text — or null where it changes nothing.</summary>
    /// <exception cref="ArgumentException">A page is kept twice, or a page the text does not hold is kept.</exception>
    public ContentChange? Change()
    {
        _lifted = [.. _shared.Where(number => !_removed.Contains(number) && Objects.Start(number) is { } start && start >= Objects.SharedEnd)];

        var added = new List<ContentDocument>(_inserted.Count + _added.Count);
        foreach (var inserted in _inserted) added.Add(ContentDocument.Of(Joined(inserted.Shared)));
        added.AddRange(_added);
        foreach (var (copy, of, sets) in _copies) added.AddRange(Copied(copy, of, sets));
        foreach (var number in _lifted.Order()) added.AddRange(Lifted(number));

        var ops = new List<Op>();
        if (added.Count > 0) ops.Add(Op.Writing(Objects.SharedEnd, Objects.SharedEnd, added));

        var objectOps = new List<Op>();
        foreach (var number in _entries.Keys.Concat(_bodies.Keys).Concat(_removed).Concat(_lifted).Distinct())
            if (ObjectOp(number) is { } op) objectOps.Add(op);

        ops.AddRange(_pages is null ? objectOps : Arranged(objectOps, _pages));

        var merged = Merged(ops);
        var writes = merged.Where(static op => op.End > op.Start || op.Written.Count > 0).Select(Written).Where(static write => write.Length > 0 || write.WrittenLength > 0).ToList();
        if (writes.Count == 0) return null;

        var change = new ContentChange(writes, 0);
        return change with { Caret = change.Carried(writes[0].Start) };
    }

    // ── Objects ─────────────────────────────────────────────────────────────

    /// <summary>What is written of object <paramref name="number"/>: taken out with its line, or its value said again — or nothing.</summary>
    private Op? ObjectOp(long number)
    {
        if (Objects.Start(number) is not { } start || Objects.Object(number) is not { } written) return null;

        if (_removed.Contains(number) || _lifted.Contains(number))
        {
            var end = start + written.Width;
            if (end < Document.Length && Document.Slice(end, 1) == "\r") end++;
            if (end < Document.Length && Document.Slice(end, 1) == "\n") end++;
            return new Op(start, end);
        }

        if (written.Part(Roles.Body) is not { } body || Said(number, body) is not { } text) return null;

        var from = start + (body.Offset ?? 0);
        return Op.Writing(from, from + body.Width, ContentDocument.Of(text));
    }

    /// <summary>Object <paramref name="number"/>'s value <paramref name="body"/> as this edit says it — null where it says it as it was.</summary>
    private string? Said(long number, ContentNode body)
    {
        var said = body.Print();
        var replaced = _bodies.GetValueOrDefault(number);
        var text = replaced ?? said;
        if (_entries.TryGetValue(number, out var entries)) text = PdfDictionaryText.With(replaced is null ? body : Reread(replaced), entries);
        return text == said ? null : text;
    }

    /// <summary>
    /// Object <paramref name="number"/> written whole, as this edit leaves it, numbered <paramref name="as"/> and given
    /// <paramref name="sets"/> — what is written after its value, its stream, shared from the text — and the line it ends.
    /// </summary>
    private List<ContentDocument> Written(long number, long @as, IReadOnlyDictionary<string, string?>? sets)
    {
        var start = Objects.Start(number)!.Value;
        var written = Objects.Object(number)!;
        var body = written.Part(Roles.Body)!;
        var from = start + (body.Offset ?? 0);
        var end = start + written.Width;

        var value = Said(number, body);
        if (sets is not null) value = PdfDictionaryText.With(value is null ? body : Reread(value), sets);

        var pieces = new List<ContentDocument>();
        if (@as == number && value is null)
        {
            pieces.Add(Document.Stretch(start, end - start));
        }
        else
        {
            pieces.Add(@as == number ? Document.Stretch(start, from - start) : ContentDocument.Of(Header(@as, start, from)));
            pieces.Add(value is null ? Document.Stretch(from, body.Width) : ContentDocument.Of(value));
            if (end > from + body.Width) pieces.Add(Document.Stretch(from + body.Width, end - from - body.Width));
        }

        pieces.Add(ContentDocument.Of("\n"));
        return pieces;
    }

    /// <summary>The line opening the object written from <paramref name="start"/>, its value from <paramref name="from"/>, again — numbered <paramref name="number"/>, its generation as it was.</summary>
    private string Header(long number, int start, int from)
    {
        var head = Document.Slice(start, from - start);
        var generation = head.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? "0";
        return number.ToString(CultureInfo.InvariantCulture) + " " + generation + " obj\n";
    }

    /// <summary>Objects of a document joined into this one, as this edit leaves them, each and the line it ends — those taken out left out.</summary>
    private string Joined(IEnumerable<ContentNode> objects)
    {
        var text = new StringBuilder();
        foreach (var written in objects)
        {
            if (PdfInsertedDocument.Number(written) is not { } number || _removed.Contains(number)) continue;

            var printed = written.Print();
            if (written.Part(Roles.Body) is not { } body || Said(number, body) is not { } said)
            {
                text.Append(printed);
            }
            else
            {
                var from = body.Offset ?? 0;
                text.Append(printed, 0, from).Append(said).Append(printed, from + body.Width, printed.Length - from - body.Width);
            }

            text.Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Object <paramref name="number"/>, written in a page's stretch, written again among what the pages share.</summary>
    private List<ContentDocument> Lifted(long number) => Written(number, number, null);

    /// <summary>Copy <paramref name="copy"/> of object <paramref name="of"/>, written among what the pages share.</summary>
    private List<ContentDocument> Copied(long copy, long of, IReadOnlyDictionary<string, string?> sets) => Written(of, copy, sets);

    /// <summary>The entry a stream whose data the text does not hold is marked with.</summary>
    internal const string Held = "Held";

    /// <summary><paramref name="body"/> read as a value, to set entries in.</summary>
    private static ContentNode Reread(string body) =>
        PdfParser.ObjectAt("0 0 obj\n" + body + "\nendobj\n", 0).Part(Roles.Body) ?? throw new ArgumentException("An object's value is written as PDF spells one.", nameof(body));

    // ── Pages ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The writes that put the pages in <paramref name="pages"/>'s order, <paramref name="objectOps"/> among them: those inside a page
    /// taken out are carried with it, the rest stand where they are.
    /// </summary>
    private List<Op> Arranged(List<Op> objectOps, IReadOnlyList<PdfPageText> pages)
    {
        var count = Objects.PageCount;
        var kept = pages.OfType<PdfPageText.Kept>().Select(static page => page.Index).ToList();
        if (kept.Any(index => index < 0 || index >= count) || kept.Distinct().Count() != kept.Count)
            throw new ArgumentException("A page is kept once, and only a page the text holds.", nameof(pages));

        var staying = Staying(kept);
        var result = new List<Op>();
        var taken = new Dictionary<int, List<Op>>();

        for (var index = 0; index < count; index++)
        {
            if (staying.Contains(index)) continue;

            var (start, end) = Objects.PageStretch(index);
            var within = objectOps.Where(op => op.Start >= start && op.Start < end && op.End <= end).ToList();
            objectOps.RemoveAll(within.Contains);
            taken[index] = within;
            result.Add(new Op(start, end));
        }

        var pending = new List<ContentDocument>();
        for (var at = 0; at < pages.Count; at++)
        {
            var number = at + 1;
            switch (pages[at])
            {
                case PdfPageText.Kept { Index: var index } when staying.Contains(index):
                    var (start, _) = Objects.PageStretch(index);
                    if (pending.Count > 0)
                    {
                        result.Add(Op.Writing(start, start, pending));
                        pending = [];
                    }

                    var (from, to) = MarkerNumber(start);
                    var said = number.ToString(CultureInfo.InvariantCulture);
                    if (Document.Slice(from, to - from) != said) result.Add(Op.Writing(from, to, ContentDocument.Of(said)));
                    break;

                case PdfPageText.Kept { Index: var index }:
                    pending.AddRange(Again(index, number, taken[index]));
                    break;

                case PdfPageText.Written { Text: var text }:
                    pending.Add(ContentDocument.Of(PdfWritten.PageMarker(number) + "\n" + text + (text.EndsWith('\n') ? "" : "\n")));
                    break;
            }
        }

        if (pending.Count > 0)
        {
            if (Document.Length > 0 && Document.Slice(Document.Length - 1, 1) is not "\n") pending.Insert(0, ContentDocument.Of("\n"));
            result.Add(Op.Writing(Document.Length, Document.Length, pending));
        }

        result.AddRange(objectOps);
        return result;
    }

    /// <summary>
    /// Page <paramref name="index"/> written again as page <paramref name="number"/>: its own stretch, shared, with <paramref name="within"/>
    /// written inside it and a line end closing it.
    /// </summary>
    private List<ContentDocument> Again(int index, int number, List<Op> within)
    {
        var (start, end) = Objects.PageStretch(index);
        var (_, lineEnd) = MarkerNumber(start);
        var pieces = new List<ContentDocument> { ContentDocument.Of(PdfWritten.PageMarker(number)) };

        var at = lineEnd;
        foreach (var op in within.OrderBy(static op => op.Start).ThenBy(static op => op.End))
        {
            if (op.Start > at) pieces.Add(Document.Stretch(at, op.Start - at));
            pieces.AddRange(op.Written);
            at = Math.Max(at, op.End);
        }

        if (end > at) pieces.Add(Document.Stretch(at, end - at));
        if (end > start && Document.Slice(end - 1, 1) is not "\n") pieces.Add(ContentDocument.Of("\n"));
        return pieces;
    }

    /// <summary>Where the number on the line opening a page at <paramref name="start"/> is written: from after the marker to the line's end.</summary>
    private (int From, int To) MarkerNumber(int start)
    {
        var from = Math.Min(start + PdfParsing.PageMarker.Length, Document.Length);
        var to = from;
        while (to < Document.Length && Document.Slice(to, 1) is not ("\n" or "\r")) to++;
        return (from, to);
    }

    /// <summary>The pages that stay where they are: the longest run of those kept, in the order kept, whose places in the text rise.</summary>
    private static HashSet<int> Staying(List<int> kept)
    {
        var tails = new List<int>();
        var tailAt = new List<int>();
        var before = new int[kept.Count];

        for (var at = 0; at < kept.Count; at++)
        {
            var place = tails.BinarySearch(kept[at]);
            if (place < 0) place = ~place;
            before[at] = place > 0 ? tailAt[place - 1] : -1;

            if (place == tails.Count)
            {
                tails.Add(kept[at]);
                tailAt.Add(at);
            }
            else
            {
                tails[place] = kept[at];
                tailAt[place] = at;
            }
        }

        var staying = new HashSet<int>();
        for (var at = tailAt.Count > 0 ? tailAt[^1] : -1; at >= 0; at = before[at]) staying.Add(kept[at]);
        return staying;
    }

    // ── Writes ──────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="ops"/> in the order of the text, those that meet joined into one — what is written at a place before what takes
    /// out the stretch starting there, in the order they were gathered.
    /// </summary>
    private static List<Op> Merged(List<Op> ops)
    {
        var ordered = ops.Select(static (op, at) => (op, at)).OrderBy(static pair => pair.op.Start).ThenBy(static pair => pair.op.End).ThenBy(static pair => pair.at).Select(static pair => pair.op);
        var merged = new List<Op>();

        foreach (var op in ordered)
        {
            if (merged.Count > 0 && op.Start <= merged[^1].End)
            {
                var last = merged[^1];
                if (op.Start < last.End) throw new InvalidOperationException("Two writes of one edit of a PDF's text overlap.");

                last.End = Math.Max(last.End, op.End);
                last.Written.AddRange(op.Written);
                continue;
            }

            merged.Add(op);
        }

        return merged;
    }

    /// <summary>One write: as a string where what it writes is short, shared from the document where it is long.</summary>
    private static ContentWrite Written(Op op)
    {
        var text = op.Written.Count == 0 ? ContentDocument.Empty : ContentDocument.Joined(op.Written);
        return text.Length < ContentDocument.FlatBelow
            ? new ContentWrite(op.Start, op.End - op.Start, text.ToString())
            : new ContentWrite(op.Start, op.End - op.Start, text);
    }

    /// <summary>A stretch of the text, from <see cref="Start"/> to <see cref="End"/>, and what is written over it.</summary>
    private sealed class Op(int start, int end)
    {
        public int Start { get; } = start;

        public int End { get; set; } = end;

        public List<ContentDocument> Written { get; } = [];

        public static Op Writing(int start, int end, ContentDocument written)
        {
            var op = new Op(start, end);
            op.Written.Add(written);
            return op;
        }

        public static Op Writing(int start, int end, IEnumerable<ContentDocument> written)
        {
            var op = new Op(start, end);
            op.Written.AddRange(written);
            return op;
        }
    }
}

/// <summary>A page as an edit of a PDF's text writes it (<see cref="PdfTextEdit.Arrange"/>): one the text holds, kept, or one written anew.</summary>
internal abstract record PdfPageText
{
    private PdfPageText()
    {
    }

    /// <summary>Page <paramref name="Index"/> of the text, counted from nought.</summary>
    public sealed record Kept(int Index) : PdfPageText;

    /// <summary>A page written anew: its objects, the page's own first, without the line that opens it.</summary>
    public sealed record Written(string Text) : PdfPageText;
}
