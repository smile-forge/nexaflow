using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// Content in a language whose reading is pages (<see cref="ContentLanguage.Paging"/>) laid for paper a page at a time. How many pages it has and
/// where each is written are told by the language from what it keeps of the whole reading, so nothing is read to count or find them. Each page
/// asked for is read alone, where it stands, worked over — again, where it was drawn without something its host was still bringing, once that
/// has arrived — and only then laid, once, by the language's builder on its own; and let go of once more pages than paper keeps (<see cref="PagesKept"/>)
/// have been asked for since, so paper holds a few pages at most however long the content.
/// </summary>
public sealed partial class ContentEngine
{
    /// <summary>The content paper lays a page at a time, and the page it read last — null before a page is asked for.</summary>
    private PagedReading? _paged;

    /// <summary>How many pages <paramref name="document"/>, written in the paged language called <paramref name="named"/>, has.</summary>
    internal int PageCount(string? named, ContentDocument document) => this.Paged(Language(named), named, document).Count;

    /// <summary>
    /// Page <paramref name="page"/> of <paramref name="document"/>, counted from nought, read alone, worked over and laid at <paramref name="room"/>
    /// in <paramref name="style"/> as nobody writes in it — laid once, when whatever it draws that its host was still bringing has arrived
    /// (<see cref="SettledPage"/>).
    /// </summary>
    internal Laid PageLaid(string? named, ContentDocument document, int page, LayoutStyle style, double room, CancellationToken ct)
    {
        var language = Language(named);
        var (window, unit) = this.SettledPage(language, named, document, page, style, ct);

        this.LaidFrom(language, named, window, new EditState(document.Length), style, room, readOnly: true, new KeptInContent(window, document), _ => [unit]);

        return window.Staged[window.Units[unit].Unit.Tree].Laid?.Laid ?? throw new InvalidOperationException("A page asked for is laid.");
    }

    /// <summary>
    /// Page <paramref name="page"/> of <paramref name="document"/>, counted from nought, read alone and worked over as nobody writes in it, whatever
    /// it draws that its host was still bringing arrived first (<see cref="SettledPage"/>), and laid nowhere — for what wants what a page draws
    /// rather than a picture of it.
    /// </summary>
    internal ContentReading PageWorkedOver(string? named, ContentDocument document, int page, CancellationToken ct)
    {
        var (window, unit) = this.SettledPage(Language(named), named, document, page, _style, ct);

        return PlacedIn(window, window.Staged[window.Units[unit].Unit.Tree], window.Listed[unit].Start);
    }

    /// <summary>
    /// Page <paramref name="page"/> of <paramref name="document"/> read alone and worked over in <paramref name="style"/> as nobody writes in it — and,
    /// where it was worked over without something its host was still bringing, waited for and worked over again for as long as something arrives,
    /// so whatever lays it lays it once, with everything it draws. The reading of the page, and which of its units the page is.
    /// </summary>
    private (ContentWindow Window, int Unit) SettledPage(ContentLanguage language, string? named, ContentDocument document, int page, LayoutStyle style,
                                                         CancellationToken ct)
    {
        var (window, unit) = this.Paged(language, named, document).Read(page);
        var read = window.Units[unit].Unit.Tree;
        var arrived = _inputs.Arrived;

        while (true)
        {
            this.Stage(window, language, [unit], this.ShowingFor(language, named, window, null, style, readOnly: true));

            var staged = window.Staged[read];
            if (language.Unsettled?.Invoke(staged.Tree) != true || !this.ArrivedSince(ref arrived, ct)) return (window, unit);

            staged.Stale = true;
        }
    }

    /// <summary>
    /// Waits, here, for what the host was asked to bring to arrive — whoever wants a page whole asks on a thread of its own and waits for it, and
    /// what the page waits for arrives without that thread — and says whether anything arrived since <paramref name="arrived"/>, moving it on.
    /// Nothing arriving means what was missing cannot be read, and working the page over again would draw the same.
    /// </summary>
    private bool ArrivedSince(ref long arrived, CancellationToken ct)
    {
        _inputs.SettledAsync(ct).GetAwaiter().GetResult();
        if (_inputs.Arrived == arrived) return false;

        arrived = _inputs.Arrived;
        return true;
    }

    /// <summary>
    /// How many pages paper keeps read, worked over and laid, the last asked for — one, for a printer taking its sheets in order; more where the
    /// same pages are asked for again, as pictures of them are and what they draw.
    /// </summary>
    internal int PagesKept { get; init; } = 1;

    /// <summary>What paper reads <paramref name="document"/> as — what it read of it before, where that is of this version.</summary>
    private PagedReading Paged(ContentLanguage language, string? named, ContentDocument document)
    {
        if (_paged is { } paged && ReferenceEquals(paged.Language, language) && ReferenceEquals(paged.Document, document)) return paged;

        var paging = language.Paging ?? throw new InvalidOperationException("Only content whose reading is pages is laid a page at a time.");
        var parse = language.Windowed?.Invoke() ?? throw new InvalidOperationException("A language whose reading is pages reads a page at a time.");

        // What the language keeps of all of it, as the engine showing this version worked it out, where one has.
        var syntax = SyntaxFor(language, document);

        return _paged = new PagedReading(language, named ?? string.Empty, document, parse, syntax, paging, _targets, StretchLength, Math.Max(1, this.PagesKept));
    }

    /// <summary>
    /// Content whose reading is pages as paper reads it: a page at a time, each read alone where it is written, with what is before and after it
    /// skipped — the last <paramref name="kept"/> asked for kept, with whatever was worked over and laid of them, so asking again reads nothing, and
    /// the one asked for longest ago let go of past them.
    /// </summary>
    private sealed class PagedReading(ContentLanguage language, string named, ContentDocument document, Func<ContentStretch, ContentParse> parse,
                                      IReadingSyntax? syntax, ContentPaging paging, LinkTargets targets, int length, int kept)
    {
        /// <summary>The pages read, the last asked for first, each with the reading of it and which of the reading's units it is.</summary>
        private readonly LinkedList<(int Page, ContentWindow Window, int Unit)> _read = new();

        public ContentLanguage Language => language;

        public ContentDocument Document => document;

        /// <summary>How many pages the content has, as its language tells it.</summary>
        public int Count { get; } = paging.Count(syntax);

        /// <summary>A reading of page <paramref name="page"/> alone, where it is written, and which of the reading's units the page is.</summary>
        public (ContentWindow Window, int Unit) Read(int page)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(page);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(page, this.Count);

            for (var node = _read.First; node is not null; node = node.Next)
            {
                if (node.Value.Page != page) continue;

                _read.Remove(node);
                _read.AddFirst(node);
                return (node.Value.Window, node.Value.Unit);
            }

            // Read to where the page ends in one go: a window shorter than the page would be read, found short and read again, larger, from the start.
            var (start, end) = paging.Stretch(syntax, page);
            var units = ContentUnits.OneStretch(named, ContentUnit.Read(parse, document, start, Math.Max(length, end - start), null), start, document.Length, syntax);
            var reading = new HeldParser(document, language, named, new ContentReader(parse, length), units);
            var window = new ContentWindow(language, reading) { Targets = targets };
            var unit = units.IndexAt(start);

            _read.AddFirst((page, window, unit));
            while (_read.Count > kept) _read.RemoveLast();

            return (window, unit);
        }
    }
}
