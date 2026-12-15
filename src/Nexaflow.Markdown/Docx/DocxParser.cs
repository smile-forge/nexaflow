using System.Runtime.InteropServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// Reads a Word document (<c>.docx</c>) as the text it is held as (<see cref="DocxPackageText"/>): every XML part of the package one after
/// another, each behind the line naming it — the same way a PDF is held as text, so the text is the only truth and a change to the
/// document is a change to it.
///
/// <para>
/// <strong>The parser only copies.</strong> It knows the syntax and nothing else: where a part starts and what it is called, and inside
/// each part the markup — an element's tags, the characters between them, a reference to a character, a comment. Every character is a
/// leaf at the offset it was read from, so the tree prints back as exactly what was written. What a <c>w:p</c> or a <c>w:rPr</c>
/// <em>means</em> — a paragraph, a run's look — is the stages' to work out (<see cref="DocxFormatting"/>); what an element is called and what
/// its attributes say is spelled here, read on demand from its tag (<see cref="DocxMarkup"/>).
/// </para>
/// <para>
/// Nothing is refused. Markup that does not read — a tag never closed, an end tag with no start — is held as written, saying why, and the
/// rest reads on round it.
/// </para>
/// <para>
/// <strong>A part written as it was is read as it was.</strong> A parse for one document (<see cref="Parsing"/>) keeps the parts it read
/// and hands back every one standing outside the stretch a change wrote over, moved along by what the change added — so typing in the
/// body reads the body and none of the styles, numbering or headers beside it.
/// </para>
/// </summary>
public sealed class DocxParser : SourceParser
{
    /// <summary>The word naming what a document is written in — what its root says it is (<see cref="BlockNode"/>).</summary>
    public const string Language = "docx";

    /// <summary>
    /// A parse for one document, which reads again only the parts a change reached — every other part handed back as it was read, moved
    /// along where the change came before it — and says what it read again (<see cref="ContentParse.Change"/>).
    /// </summary>
    public static Func<string, ContentParse> Parsing()
    {
        string? last = null;
        ContentNode? read = null;

        return source =>
        {
            if (read is not null && last is not null)
            {
                if (string.Equals(source, last, StringComparison.Ordinal)) return ContentParse.Of(read) with { Change = new SyntaxChange(read, []) };

                var again = Reread(read, last, source);
                (read, last) = (again.Tree, source);
                return again;
            }

            read = Parse(source);
            last = source;
            return ContentParse.Of(read);
        };
    }

    /// <summary>
    /// A package read where its characters are held, as one unit: read from its start only as far as the first pages want — stopping before a block of
    /// the main document's body once it has read a stretch of them, what it has not read held as one leaf among the body's blocks, before the body's own
    /// section, which is read where it stands at the package's end (<see cref="ContentParse.ReadTo"/>) — and read on from the tree it stopped in as the
    /// reader comes to more (<see cref="ContentStretch.ReadingOn"/>); after a change only where the change reached, from what it was read as and where the
    /// change wrote, never a copy of every character — saying what it read again. Read whole where asked to read all of it at once.
    /// </summary>
    public static Func<ContentStretch, ContentParse> InPlace() => static stretch =>
    {
        if (stretch.From != 0) return new ContentParse(new BlockNode(Language, [], DocxKinds.Package, offset: 0)) { NeedsMore = true };

        if (stretch.ReadingOn is { } on)
            return DocxReading.OnFromWhereItStopped(on.Tree, on.ReadTo, stretch.Characters, stretch.SoftMaxLength) is { } further
                ? new ContentParse(further.Tree) { Change = further.Change, ReadTo = further.ReadTo }
                : ContentParse.Of(Parse(stretch.Characters.Slice(0, stretch.Characters.Length)));

        if (stretch is { ReadBefore: { } before, WrittenSince: { } written })
        {
            if (DocxReading.Unread(before) is null) return Reread(before, written.From, written.To, written.By, stretch.Characters);
            if (Unreached(before, written.From, written.To, written.By, stretch.Characters) is { } again) return again with { ReadTo = DocxReading.UnreadFrom(again.Tree) };
        }

        if (stretch.SoftMaxLength == int.MaxValue)
            return stretch.Ends ? ContentParse.Of(Parse(stretch.Window)) : new ContentParse(new BlockNode(Language, [], DocxKinds.Package, offset: 0)) { NeedsMore = true };

        var (tree, readTo) = DocxReading.StoppingInTheBody(stretch.Characters, stretch.SoftMaxLength);
        return new ContentParse(tree) { ReadTo = readTo };
    };

    /// <summary>
    /// The package <paramref name="read"/> was read as so far — it stopped among the body's blocks — read again once the characters from
    /// <paramref name="changedFrom"/> up to <paramref name="changedTo"/> were written over, leaving <paramref name="now"/> <paramref name="by"/> characters
    /// longer: a change wholly within what it has not read reads nothing, that leaf standing for as many characters as it now holds; one before it or after
    /// it is read again as any change is, the leaf moved along; and one reaching into it from what was read is read from nothing — null.
    /// </summary>
    private static ContentParse? Unreached(ContentNode read, int changedFrom, int changedTo, int by, IContentCharacters now)
    {
        var (leaf, start, path) = DocxReading.Unread(read)!.Value;
        var end = start + leaf.Width;

        if (changedFrom >= start && changedTo <= end)
        {
            var (holder, at) = path[3];
            var made = holder.With(Moved(holder.Children, at, 1, [ContentNode.Leaf(Kinds.Unreached, now, start, leaf.Width + by, Roles.Trivia, leaf.Offset)], by));
            List<ChildChange> told = [ChildChange.Spliced(at, 1, 1)];

            for (var level = 2; level >= 0; level--)
            {
                (holder, at) = path[level];
                var children = Moved(holder.Children, at, 1, [made], by);
                made = level == 0 ? new BlockNode(Language, children, DocxKinds.Package, offset: 0) : holder.With(children);
                told = [ChildChange.Inside(at, told)];
            }

            return ContentParse.Of(made) with { Change = new SyntaxChange(read, told) };
        }

        if (changedTo > start && changedFrom < end) return null;

        return Inside(read, 0, 0, 0, 0, changedFrom, changedTo, by, now) is { } within
            ? ContentParse.Of(new BlockNode(Language, within.Children, DocxKinds.Package, offset: 0)) with { Change = new SyntaxChange(read, [within.Change]) }
            : null;
    }

    /// <summary><paramref name="source"/> — a package as its text — as the parts it holds.</summary>
    public static ContentNode Parse(string? source) => new DocxReading(source ?? string.Empty).Package();

    /// <summary>The package read from <paramref name="before"/> read again as <paramref name="now"/>, what changed between them found by comparing them.</summary>
    private static ContentParse Reread(ContentNode read, string before, string now)
    {
        var shortest = Math.Min(before.Length, now.Length);
        var head = 0;
        while (head < shortest && before[head] == now[head]) head++;

        var tail = 0;
        while (tail < shortest - head && before[before.Length - 1 - tail] == now[now.Length - 1 - tail]) tail++;

        return Reread(read, head, before.Length - tail, now.Length - before.Length, ContentDocument.Of(now));
    }

    /// <summary>
    /// The package <paramref name="read"/> was read as, read again once the characters it read from <paramref name="changedFrom"/> up to
    /// <paramref name="changedTo"/> were written over, leaving <paramref name="now"/> <paramref name="by"/> characters longer — reading only
    /// what the change reached, from the characters where they are held — and what it read again, where it read less than the whole.
    /// </summary>
    private static ContentParse Reread(ContentNode read, int changedFrom, int changedTo, int by, IContentCharacters now)
    {
        // A change inside one element is read again in that element alone: everything before it kept as it was read, everything after moved along.
        if (Inside(read, 0, 0, 0, 0, changedFrom, changedTo, by, now) is { } within)
            return ContentParse.Of(new BlockNode(Language, within.Children, DocxKinds.Package, offset: 0)) with { Change = new SyntaxChange(read, [within.Change]) };

        var parts = read.Children;
        var kept = new List<ContentNode>(parts.Count);
        var at = 0;
        var index = 0;

        // Parts ending before the change, and before the end of the line opening the next: a change to that line can make it open nothing, and
        // what follows it then belongs to the part before.
        while (index + 1 < parts.Count && parts[index].Kind == DocxKinds.Part && parts[index + 1].Kind == DocxKinds.Part
               && at + parts[index].Width + parts[index + 1].Children[0].Width <= changedFrom)
        {
            kept.Add(parts[index]);
            at += parts[index].Width;
            index++;
        }

        var rereadFrom = at;

        // Parts starting after the change, with room for a part's opening line the change may have reached into.
        var after = parts.Count;
        var afterStart = read.Width;
        while (after > index && afterStart - parts[after - 1].Width > changedTo && parts[after - 1].Kind == DocxKinds.Part)
        {
            after--;
            afterStart -= parts[after].Width;
        }

        var rereadTo = afterStart + by;
        if (rereadTo < rereadFrom) return ContentParse.Of(Parse(now.Slice(0, now.Length)));

        // The parts the change reached, read from their own characters, every offset counted from where they stand.
        var middle = new DocxReading(now.Slice(rereadFrom, rereadTo - rereadFrom), 0, rereadTo - rereadFrom, 0, -rereadFrom).Parts(first: rereadFrom == 0);
        kept.AddRange(middle);

        for (var later = after; later < parts.Count; later++) kept.Add(parts[later].FurtherOn(by));

        return ContentParse.Of(new BlockNode(Language, kept, DocxKinds.Package, offset: 0))
            with { Change = new SyntaxChange(read, [ChildChange.Spliced(index, after - index, middle.Count)]) };
    }

    /// <summary>
    /// The children of <paramref name="node"/> once the characters it read from <paramref name="changedFrom"/> up to
    /// <paramref name="changedTo"/> were written over, leaving the reading <paramref name="by"/> characters longer, and what changed among them
    /// — the innermost element standing wholly round the change read again on its own from <paramref name="now"/>, or, inside it, the run of
    /// what it holds the change reached, and what follows moved along — or null where no element of it stands wholly round the change, or
    /// what was read again does not read cleanly alone (<see cref="DocxReading.Element"/>, <see cref="DocxReading.Content"/>).
    /// <paramref name="node"/> stands at <paramref name="stands"/>, its offset counted from <paramref name="shift"/>; the elements it holds
    /// stand <paramref name="depth"/> inside their part's root, in the origin starting at <paramref name="frame"/>. A block moved along is the
    /// same block: it is an origin following the piece before it.
    /// </summary>
    private static (ContentList<ContentNode> Children, ChildChange Change)? Inside(ContentNode node, int stands, int shift, int depth, int frame, int changedFrom, int changedTo, int by, IContentCharacters now)
    {
        var children = node.Children;
        var within = node.IsOrigin ? stands : frame;

        // Only the children from the first reaching the change on are placed: those before it end before it.
        foreach (var (child, start, counted, index) in node.PartsPlacedFrom(stands, shift, changedFrom))
        {
            if (child.Kind is not (DocxKinds.Part or DocxKinds.Element)) continue;

            var end = start + child.Width;
            if (start >= changedFrom || changedTo >= end) continue;

            var deeper = child.Kind == DocxKinds.Part ? 0 : depth + 1;
            if (Inside(child, start, counted, deeper, within, changedFrom, changedTo, by, now) is { } inner)
                return (Moved(children, index, 1, [child.With(inner.Children)], by), ChildChange.Inside(index, [inner.Change]));

            var again = child.Kind == DocxKinds.Element
                ? new DocxReading(now.Slice(start, end + by - start), 0, end + by - start, depth, within - start, Holder(node)).Element()
                : null;

            return again is null ? null : (Moved(children, index, 1, [again], by), ChildChange.Spliced(index, 1, 1));
        }

        return node.Kind == DocxKinds.Element ? Among(node, stands, shift, depth, within, changedFrom, changedTo, by, now) : null;
    }

    /// <summary>
    /// The children of the element <paramref name="node"/>, no one of which stands wholly round the change, once it was written: the run of them
    /// it reached — with the characters either side, which read as one with what it wrote — read again on their own, and what changed among
    /// them; or null where that run takes in a tag of the element's own, or does not read cleanly alone. The rest as <see cref="Inside"/> says.
    /// </summary>
    private static (ContentList<ContentNode> Children, ChildChange Change)? Among(ContentNode node, int stands, int shift, int depth, int within, int changedFrom, int changedTo, int by, IContentCharacters now)
    {
        var children = node.Children;
        var (first, last, runStart, runEnd) = (-1, -1, 0, 0);

        // The children the change reached — or, where it only wrote between two of them, the place between them: none before the first reaching it.
        foreach (var (child, start, _, index) in node.PartsPlacedFrom(stands, shift, changedFrom))
        {
            var end = start + child.Width;

            if (start < changedTo && end > changedFrom)
            {
                if (first < 0) (first, runStart) = (index, start);
                (last, runEnd) = (index, end);
                continue;
            }

            if (first >= 0) break;
            if (changedFrom == changedTo && start == changedFrom)
            {
                (first, last, runStart, runEnd) = (index, index - 1, start, start);
                break;
            }
        }

        if (first < 0) return null;

        // Characters beside the run read as one with characters it writes, as they would in the whole of it.
        if (first > 0 && IsCharacters(children[first - 1]))
        {
            first--;
            runStart -= children[first].Width;
        }

        if (last + 1 < children.Count && IsCharacters(children[last + 1]))
        {
            last++;
            runEnd += children[last].Width;
        }

        // The element's own tags are what it is: a change reaching one reads the element again whole.
        if (first == 0 || (last == children.Count - 1 && children[last] is { Kind: DocxKinds.Tag, Role: Roles.Close })) return null;

        var length = runEnd + by - runStart;
        var read = new DocxReading(now.Slice(runStart, length), 0, length, depth, within - runStart, Holder(node)).Content();
        if (read is null) return null;

        var removed = last - first + 1;
        var characters = true;
        for (var at = first; at <= last; at++) characters &= IsCharacters(children[at]);
        foreach (var made in read) characters &= IsCharacters(made);

        return (Moved(children, first, removed, CollectionsMarshal.AsSpan(read), by), ChildChange.Spliced(first, removed, read.Count, characters ? DocxChange.Characters : null));
    }

    /// <summary>Whether <paramref name="node"/> is characters between tags — written, by reference, or as they are.</summary>
    private static bool IsCharacters(ContentNode node) => node.Kind is DocxKinds.Text or DocxKinds.Reference or DocxKinds.CData;

    /// <summary>
    /// <paramref name="children"/> with <paramref name="removed"/> of them at <paramref name="at"/> replaced by <paramref name="made"/>, and those after
    /// moved along by <paramref name="by"/> — every run of them the change does not reach shared, and a run none of which names a place passed over.
    /// </summary>
    private static ContentList<ContentNode> Moved(ContentList<ContentNode> children, int at, int removed, ReadOnlySpan<ContentNode> made, int by) =>
        children.Spliced(at, removed, made).MovedAlong(at + made.Length, by);

    /// <summary>The name of <paramref name="node"/> as its start tag writes it, where it is an element — what an element read again inside it is held by.</summary>
    private static string? Holder(ContentNode node) =>
        node.Kind == DocxKinds.Element && node.Children is [{ Kind: DocxKinds.Tag } tag, ..] ? DocxMarkup.NameOf(tag.Text) : null;

    /// <summary>
    /// The words of a document as plain text — what a reader of it reads, for whatever wants its words without drawing them: each paragraph
    /// of its body a line, the cells of a table's row apart by tabs, none of its markup.
    /// </summary>
    public static string Text(string? source) => DocxWords.Of(Parse(source));

    /// <summary>The root parser of <paramref name="source"/>, shown as <paramref name="reading"/> says: it holds the source, and writes every change to it.</summary>
    public DocxParser(ContentDocument source, SourceReading reading) : base(source, reading)
    {
    }

    /// <inheritdoc/>
    protected override ContentChange? AsSpelled(ContentChange change) => DocxSpelling.Spell(change);

    /// <summary>What the document is counted as for a footer — the words and paragraphs it draws — kept for the version counted.</summary>
    private (long Version, SourceStats Stats)? _counted;

    /// <summary>
    /// The words and paragraphs the document draws: read from its drawn text once asked, and kept until it changes — so a footer asking once a run
    /// of changes has settled pays for one reading, not one a key.
    /// </summary>
    public override SourceStats Stats(int caret)
    {
        if (_counted is { } counted && counted.Version == this.Source.Version) return counted.Stats;

        var stats = WordsAndLines.OfDrawn(Text(this.Source.ToString()));
        _counted = (this.Source.Version, stats);
        return stats;
    }
}

/// <summary>What the pieces of a document held as text are, as written.</summary>
public static class DocxKinds
{
    /// <summary>The whole package: its parts, one after another.</summary>
    public const string Package = "docx-package";

    /// <summary>One part of the package: the line naming it, and what it holds.</summary>
    public const string Part = "docx-part";

    /// <summary>The line opening a part: <c>&lt;?docx-part /word/document.xml?&gt;</c>.</summary>
    public const string PartHeader = "docx-part-header";

    /// <summary>A part's name, as the package names it: <c>/word/document.xml</c>.</summary>
    public const string PartName = "docx-part-name";

    /// <summary>What a part's opening line says of how its bytes are written: <c>bom</c>, <c>utf-16</c>.</summary>
    public const string PartFlags = "docx-part-flags";

    /// <summary>An element: its start tag, what it holds and its end tag — or one tag that is both.</summary>
    public const string Element = "docx-element";

    /// <summary>A start tag, an end tag, or one tag that closes itself.</summary>
    public const string Tag = "docx-tag";

    /// <summary>Characters between tags.</summary>
    public const string Text = "docx-text";

    /// <summary><c>&amp;amp;</c>, <c>&amp;#x2014;</c> — one character, by its name or its number.</summary>
    public const string Reference = "docx-reference";

    /// <summary>Characters written as they are, in a <c>&lt;![CDATA[…]]&gt;</c> section.</summary>
    public const string CData = "docx-cdata";

    /// <summary>The declaration opening a part: <c>&lt;?xml version="1.0"?&gt;</c>.</summary>
    public const string Declaration = "docx-declaration";

    /// <summary>A processing instruction, or a document type — what a reader of the markup reads past.</summary>
    public const string Instruction = "docx-instruction";
}

/// <summary>
/// What a change to a document's tree is, as its parser says it (<see cref="ChildChange.Kind"/>) — what the run it names being made again
/// does not say by itself.
/// </summary>
internal enum DocxChange
{
    /// <summary>Only characters between tags were written: no tag, and so nothing any element says of itself, changed.</summary>
    Characters,
}
