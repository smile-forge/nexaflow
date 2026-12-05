using System.Collections.Concurrent;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// Where each object of a PDF written as text stands, kept beside the reading's units (<see cref="IReadingSyntax"/>), so a page
/// finds an object it names wherever it is written — among what the pages share, or on another page — and a link finds the page
/// an object is written on.
///
/// <para>
/// The text is looked through only when an object is first asked for, a line at a time: a line opening <c>N G obj</c> starts an
/// object, a line opening <c>%%Page</c> a page, and a line saying <c>stream</c> is followed by operations until one opening
/// <c>endstream</c>, which no line inside them is taken to open. An object is read, on its own, only when asked for, and kept.
/// </para>
/// </summary>
public sealed class PdfObjects : IReadingSyntax
{
    private readonly IContentCharacters _characters;
    private readonly Lazy<Index> _index;
    private readonly ConcurrentDictionary<long, ContentNode?> _read = new();
    private readonly Lazy<long?> _root;

    private PdfObjects(IContentCharacters characters)
    {
        _characters = characters;
        _index = new Lazy<Index>(Indexed, LazyThreadSafetyMode.ExecutionAndPublication);
        _root = new Lazy<long?>(Rooted, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The objects of the reading <paramref name="characters"/> hold.</summary>
    public static PdfObjects Of(IContentCharacters characters) => new(characters);

    /// <summary>The objects once the reading's characters from <paramref name="from"/> to <paramref name="to"/> were written over.</summary>
    public IReadingSyntax Edited(int from, int to, int by, IContentCharacters edited) => new PdfObjects(edited);

    /// <summary>
    /// The object numbered <paramref name="number"/>, read on its own — its pieces placed from the start of the object, since it is
    /// no part of whatever asked for it — or null where no object has that number.
    /// </summary>
    public ContentNode? Object(long number) => _read.GetOrAdd(number, Read);

    /// <summary>The page, counted from one, the object numbered <paramref name="number"/> is written on — or null where it is written on none.</summary>
    public int? PageNumber(long number)
    {
        var index = _index.Value;
        if (!index.At.TryGetValue(number, out var start)) return null;

        var before = Array.BinarySearch(index.Pages, start);
        if (before < 0) before = ~before - 1;

        return before >= 0 ? index.PageNumbers[before] : null;
    }

    /// <summary>The document's catalog — the object its <c>trailer</c> names its root — or null where it names none.</summary>
    public ContentNode? Catalog() => Root is { } number ? Object(number)?.Part(Roles.Body) : null;

    /// <summary>The number of the document's catalog — the object its <c>trailer</c> names its root — or null where it names none.</summary>
    public long? Root => _root.Value;

    /// <summary>How many pages the text holds: how many lines open one.</summary>
    public int PageCount => _index.Value.Pages.Length;

    /// <summary>
    /// Where page <paramref name="index"/>, counted from nought, stands: from the line opening it to the line opening the next, or to
    /// the end of the text.
    /// </summary>
    public (int Start, int End) PageStretch(int index)
    {
        var pages = _index.Value.Pages;
        return (pages[index], index + 1 < pages.Length ? pages[index + 1] : _characters.Length);
    }

    /// <summary>Where what the pages share ends: where the first page opens, or the end of the text where none does.</summary>
    public int SharedEnd => _index.Value.Pages is [var first, ..] ? first : _characters.Length;

    /// <summary>Where the object numbered <paramref name="number"/> is written — the first, where it is written twice — or null.</summary>
    public int? Start(long number) => _index.Value.At.TryGetValue(number, out var start) ? start : null;

    /// <summary>The highest number an object is written with — nought where none is — so every number after it names no object.</summary>
    public long Highest => _index.Value.Highest;

    /// <summary>
    /// The object that is page <paramref name="index"/>, counted from nought: the first in its stretch that says it is a page, or the
    /// first in it where none says so — null for a stretch holding no object.
    /// </summary>
    public long? PageObject(int index)
    {
        var index_ = _index.Value;
        var (start, end) = PageStretch(index);
        var at = Array.BinarySearch(index_.Starts, start);
        if (at < 0) at = ~at;

        long? first = null;
        for (; at < index_.Starts.Length && index_.Starts[at] < end; at++)
        {
            var number = index_.Numbers[at];
            if (index_.At[number] != index_.Starts[at]) continue;

            first ??= number;
            if (PdfValues.Name(PdfValues.Entry(Object(number)?.Part(Roles.Body), "Type")) == "Page") return number;
        }

        return first;
    }

    private long? Rooted()
    {
        var index = _index.Value;
        if (index.Trailer is not { } at) return null;

        var next = Array.FindIndex(index.Starts, start => start > at);
        var end = next >= 0 ? index.Starts[next] : _characters.Length;

        var trailer = PdfParser.Parse(_characters.Slice(at, end - at)).SelfAndDescendants().FirstOrDefault(static part => part.Kind == PdfKinds.Trailer);
        return PdfValues.Reference(PdfValues.Entry(trailer?.Children.FirstOrDefault(static part => part.Kind == PdfKinds.Dictionary), "Root"));
    }

    private ContentNode? Read(long number)
    {
        var index = _index.Value;
        if (!index.At.TryGetValue(number, out var start)) return null;

        var next = Array.BinarySearch(index.Starts, start) + 1;
        var end = next < index.Starts.Length ? index.Starts[next] : _characters.Length;

        return PdfParser.ObjectAt(_characters.Slice(start, end - start), 0);
    }

    /// <summary>
    /// What one look through the text found: every object's start by number — the first written where a number is written twice —
    /// every start in order and the number written there, where each page starts and its number, where the trailer stands, and the
    /// highest number written.
    /// </summary>
    private sealed record Index(Dictionary<long, int> At, int[] Starts, long[] Numbers, int[] Pages, int[] PageNumbers, int? Trailer, long Highest);

    private Index Indexed()
    {
        var at = new Dictionary<long, int>();
        var starts = new List<int>();
        var written = new List<long>();
        var highest = 0L;
        var pages = new List<int>();
        var numbers = new List<int>();
        int? trailer = null;
        var streaming = false;
        var length = _characters.Length;

        for (var line = 0; ; line++)
        {
            var start = _characters.OffsetOf(line);
            if (start < 0 || start >= length || (line > 0 && start == 0)) break;

            var head = _characters.Slice(start, Math.Min(32, length - start));

            if (streaming)
            {
                if (head.StartsWith("endstream", StringComparison.Ordinal)) streaming = false;
                continue;
            }

            if (head.StartsWith("stream", StringComparison.Ordinal) && (head.Length == 6 || head[6] is '\r' or '\n'))
            {
                streaming = true;
                continue;
            }

            if (head.StartsWith("trailer", StringComparison.Ordinal)) trailer ??= start;

            if (head.StartsWith(PdfParsing.PageMarker, StringComparison.Ordinal)
                && int.TryParse(Line(head.AsSpan(PdfParsing.PageMarker.Length)), out var page))
            {
                pages.Add(start);
                numbers.Add(page);
                continue;
            }

            if (Opens(head) is { } number)
            {
                at.TryAdd(number, start);
                starts.Add(start);
                written.Add(number);
                highest = Math.Max(highest, number);
            }
        }

        return new Index(at, [.. starts], [.. written], [.. pages], [.. numbers], trailer, highest);
    }

    /// <summary>What <paramref name="text"/> says before its line ends.</summary>
    private static ReadOnlySpan<char> Line(ReadOnlySpan<char> text) => text.IndexOfAny('\r', '\n') is var end and >= 0 ? text[..end] : text;

    /// <summary>The number of the object <paramref name="head"/> opens — <c>N G obj</c> at its start — or null.</summary>
    private static long? Opens(string head)
    {
        var at = 0;
        var number = Digits(head, ref at);
        if (number is null || !Space(head, ref at) || Digits(head, ref at) is null || !Space(head, ref at)) return null;
        if (string.CompareOrdinal(head, at, "obj", 0, 3) != 0) return null;

        return at + 3 >= head.Length || head[at + 3] is ' ' or '\r' or '\n' or '\t' or '<' or '[' or '(' or '/' ? number : null;

        static long? Digits(string head, ref int at)
        {
            var start = at;
            while (at < head.Length && char.IsAsciiDigit(head[at])) at++;

            return at > start && long.TryParse(head.AsSpan(start, at - start), out var value) ? value : null;
        }

        static bool Space(string head, ref int at)
        {
            var start = at;
            while (at < head.Length && head[at] is ' ' or '\t') at++;

            return at > start;
        }
    }
}
