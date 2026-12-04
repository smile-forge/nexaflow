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
/// asked for is read alone, where it stands, worked over and laid by the language's builder on its own — again, where it was drawn without
/// something its host was still bringing, once that has arrived — and let go of once another is asked for, so paper holds one page at a time
/// however long the content.
/// </summary>
public sealed partial class ContentEngine
{
    /// <summary>The content paper lays a page at a time, and the page it read last — null before a page is asked for.</summary>
    private PagedReading? _paged;

    /// <summary>How many pages <paramref name="document"/>, written in the paged language called <paramref name="named"/>, has.</summary>
    internal int PageCount(string? named, ContentDocument document) => this.Paged(Language(named), named, document).Count;

    /// <summary>
    /// Page <paramref name="page"/> of <paramref name="document"/>, counted from nought, read alone, worked over and laid at <paramref name="room"/>
    /// in <paramref name="style"/> as nobody writes in it. Where it was drawn without something its host was still bringing, it waits for that to
    /// arrive and is laid again, for as long as something does.
    /// </summary>
    internal Laid PageLaid(string? named, ContentDocument document, int page, LayoutStyle style, double room, CancellationToken ct)
    {
        var language = Language(named);
        var (window, unit) = this.Paged(language, named, document).Read(page);
        var read = window.Units[unit].Unit.Tree;
        var arrived = _inputs.Arrived;

        while (true)
        {
            this.LaidFrom(language, named, window, EditState.For(document), style, room, readOnly: true, new KeptInContent(window, document), _ => [unit]);

            var staged = window.Staged[read];
            var laid = staged.Laid?.Laid ?? throw new InvalidOperationException("A page asked for is laid.");

            if (language.Unsettled?.Invoke(staged.Tree) != true) return laid;

            // Waited for here: the printer asks for a sheet on its own thread and waits for it, and what the page waits for arrives without it.
            _inputs.SettledAsync(ct).GetAwaiter().GetResult();

            // Nothing has arrived since it was drawn: what it lacks cannot be read, and working it over again draws the same.
            if (_inputs.Arrived == arrived) return laid;

            arrived = _inputs.Arrived;
            staged.Stale = true;
        }
    }

    /// <summary>What paper reads <paramref name="document"/> as — what it read of it before, where that is of this version.</summary>
    private PagedReading Paged(ContentLanguage language, string? named, ContentDocument document)
    {
        if (_paged is { } paged && ReferenceEquals(paged.Language, language) && ReferenceEquals(paged.Document, document)) return paged;

        var paging = language.Paging ?? throw new InvalidOperationException("Only content whose reading is pages is laid a page at a time.");
        var parse = language.Windowed?.Invoke() ?? throw new InvalidOperationException("A language whose reading is pages reads a page at a time.");

        // What the language keeps of all of it, as the engine showing this version worked it out, where one has.
        var syntax = SyntaxOf(language, document) ?? language.Syntax?.Invoke(document);

        return _paged = new PagedReading(language, named ?? string.Empty, document, parse, syntax, paging, _targets, StretchLength);
    }

    /// <summary>
    /// Content whose reading is pages as paper reads it: a page at a time, each read alone where it is written, with what is before and after it
    /// skipped — the page read last kept, so laying it again reads nothing, and let go of once another is asked for.
    /// </summary>
    private sealed class PagedReading(ContentLanguage language, string named, ContentDocument document, Func<ContentStretch, ContentParse> parse,
                                      IReadingSyntax? syntax, ContentPaging paging, LinkTargets targets, int length)
    {
        /// <summary>The page read last, the reading of it, and which of the reading's units it is.</summary>
        private (int Page, ContentWindow Window, int Unit)? _read;

        public ContentLanguage Language => language;

        public ContentDocument Document => document;

        /// <summary>How many pages the content has, as its language tells it.</summary>
        public int Count { get; } = paging.Count(syntax);

        /// <summary>A reading of page <paramref name="page"/> alone, where it is written, and which of the reading's units the page is.</summary>
        public (ContentWindow Window, int Unit) Read(int page)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(page);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(page, this.Count);

            if (_read is { } read && read.Page == page) return (read.Window, read.Unit);

            var (start, _) = paging.Stretch(syntax, page);
            var units = ContentUnits.OneStretch(named, ContentUnit.Read(parse, document, start, length, null), start, document.Length, syntax);
            var window = new ContentWindow(language, document, units, parse) { Length = length, Targets = targets };
            var unit = units.IndexAt(start);

            _read = (page, window, unit);
            return (window, unit);
        }
    }
}
