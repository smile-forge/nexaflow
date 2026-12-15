using System.Runtime.InteropServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Odt;

/// <summary>
/// Reads an OpenDocument text — its styles part followed by its content part, as a package is handed to a page, or a flat document whole —
/// into the tree its stages work over: XML as it is written, every element, attribute, run of text, reference, comment and instruction a
/// piece standing where it was read from.
///
/// <para>
/// <strong>The parser only copies, and says nothing of meaning.</strong> What an element is to a document — a paragraph, a style, a frame —
/// which namespace a prefix names, which spaces a paragraph draws: all of it is the stages' (<see cref="Stages.OdtStages"/>). What the
/// parser knows is how XML is spelled: where a tag opens and closes, which characters are an attribute's value, and the character a
/// reference spells, which it hangs beneath the reference as the syntax of the language says it.
/// </para>
/// <para>
/// <strong>Nothing is refused.</strong> A part is read even half-written: an element left open is closed where what holds it closes, a tag
/// closing nothing is itself and says so, and a character that starts nothing is held as written with the reason.
/// </para>
/// </summary>
public sealed class OdtParser : SourceParser
{
    /// <summary>The word naming what a document is written in — what its root says it is (<see cref="BlockNode"/>).</summary>
    public const string Language = "odt";

    /// <summary>
    /// A parse for one document, which reads again only what a change reached — every other piece handed back as it was read, moved along where
    /// the change came before it — telling what it read again (<see cref="ContentParse.Change"/>).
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

    /// <summary><paramref name="source"/> as the XML it is written as.</summary>
    public static ContentNode Parse(string? source) => new OdtReading(source ?? string.Empty).Read();

    /// <summary>The document read from <paramref name="before"/> read again as <paramref name="now"/>, what changed between them found by comparing them.</summary>
    private static ContentParse Reread(ContentNode read, string before, string now)
    {
        var shortest = Math.Min(before.Length, now.Length);
        var head = 0;
        while (head < shortest && before[head] == now[head]) head++;

        var tail = 0;
        while (tail < shortest - head && before[before.Length - 1 - tail] == now[now.Length - 1 - tail]) tail++;

        return Reread(read, head, before.Length - tail, now.Length - before.Length, ContentDocument.Of(now)) ?? ContentParse.Of(Parse(now));
    }

    /// <summary>
    /// The document <paramref name="read"/> was read as, read again once the characters it read from <paramref name="changedFrom"/> up to
    /// <paramref name="changedTo"/> were written over, leaving <paramref name="now"/> <paramref name="by"/> characters longer: only the innermost
    /// stretch of parts the change reached read again, from the characters where they are held, every other piece kept as it was and what follows
    /// moved along — told with what changed, the parts down to that stretch (<see cref="SyntaxChange"/>), so the stages and the builder work from
    /// there; or null where no stretch short of the whole reads on its own as it would where it stands, and all of it is to be read again. A
    /// change wholly past where a reading that stopped stopped reads nothing: what is not read stands for as many characters as it now holds.
    /// </summary>
    private static ContentParse? Reread(ContentNode read, int changedFrom, int changedTo, int by, IContentCharacters now)
    {
        if (OdtReading.UnreadFrom(read) is { } unread && changedFrom >= unread)
        {
            var (tree, change) = Unread(read, 0, by, now);
            return new ContentParse(tree) { Change = new SyntaxChange(read, [change]) };
        }

        return Within(read, 0, 0, 0, [], changedFrom, changedTo, by, now) is { } within
            ? new ContentParse(read.With(within.Parts)) { Change = new SyntaxChange(read, [within.Change]) }
            : null;
    }

    /// <summary>
    /// <paramref name="node"/>, standing at <paramref name="stands"/>, a reading that stopped, with what it has not read — the last thing it holds, as deep
    /// as that stands — standing for <paramref name="by"/> characters more of <paramref name="now"/>: and what changed among its children, down to it.
    /// </summary>
    private static (ContentNode Node, ChildChange Change) Unread(ContentNode node, int stands, int by, IContentCharacters now)
    {
        var children = node.Children;
        var at = children.Count - 1;
        var last = children[at];
        var start = stands + node.Width - last.Width;

        if (last.Kind == Kinds.Unreached)
        {
            var unread = ContentNode.Leaf(Kinds.Unreached, now, start, last.Width + by, Roles.Trivia, last.Offset);
            return (node.With(Spliced(children, at, at, [unread], by)), ChildChange.Spliced(at, 1, 1));
        }

        var (held, change) = Unread(last, start, by, now);
        return (node.With(Spliced(children, at, at, [held], by)), ChildChange.Inside(at, [change]));
    }

    /// <summary>
    /// The parts of <paramref name="node"/> once the change was written into it, and what changed among them: the one part standing wholly round the
    /// change, where one does, with the change written into it in turn; else the stretch of its parts the change reached, read again on its own — or
    /// null where that stretch does not read on its own as it would where it stands, so what holds <paramref name="node"/> must read it again.
    /// <paramref name="node"/> stands at <paramref name="stands"/>, its offset counted from <paramref name="shift"/>, inside the elements named by
    /// <paramref name="open"/>, in the origin starting at <paramref name="frame"/>. A part moved along that is an origin is the part it was.
    /// </summary>
    private static (ContentList<ContentNode> Parts, ChildChange Change)? Within(ContentNode node, int stands, int shift, int frame, List<string> open, int changedFrom,
                                                                         int changedTo, int by, IContentCharacters now)
    {
        var children = node.Children;
        var within = node.IsOrigin ? stands : frame;

        var (first, last) = (-1, -1);
        var (from, to) = (0, 0);

        // Only the parts from the first reaching the change on are placed: those before it end before it.
        foreach (var (child, start, counted, index) in node.PartsPlacedFrom(stands, shift, changedFrom))
        {
            var end = start + child.Width;

            // What a reading that stopped has not read, the last thing the text holds — reached into from what was read, the whole is read again.
            if (child.Kind == Kinds.Unreached)
            {
                if (changedTo > start) return null;
                break;
                }

            // One element standing wholly round the change, its first and last characters untouched: the change is written into it.
            if (child.Kind == OdtKinds.Element && start < changedFrom && changedTo < end)
            {
                open.Add(OdtReading.NameOf(child));
                var inner = Within(child, start, counted, within, open, changedFrom, changedTo, by, now);
                open.RemoveAt(open.Count - 1);

                if (inner is { } held) return (Spliced(children, index, index, [child.With(held.Parts)], by), ChildChange.Inside(index, [held.Change]));

                (first, last, from, to) = (index, index, start, end);
                break;
            }

            // Every part the change touches, or that it is written beside.
            if (end >= changedFrom && start <= changedTo)
            {
                if (first < 0) (first, from) = (index, start);
                (last, to) = (index, end);
            }
        }

        if (first < 0) return null;

        // Characters standing either side of the stretch run on into what is read again, as they would in a reading of the whole.
        while (first > 0 && children[first - 1].Kind == OdtKinds.Text) from -= children[--first].Width;
        while (last + 1 < children.Count && children[last + 1].Kind == OdtKinds.Text) to += children[++last].Width;

        // What is read again is what the node holds between its tags: a stretch reaching one of them is read again with the node, whole.
        for (var at = first; at <= last; at++)
            if (children[at].Kind == OdtKinds.Tag) return null;

        var again = OdtReading.Again(now.Slice(from, to + by - from), open, within - from);
        return again is null ? null : (Spliced(children, first, last, again, by), ChildChange.Spliced(first, last - first + 1, again.Count));
    }

    /// <summary>
    /// <paramref name="children"/> with those from <paramref name="first"/> to <paramref name="last"/> replaced by <paramref name="read"/>, and those after
    /// moved along by <paramref name="by"/> — every run of them the change does not reach shared, and a run none of which names a place passed over.
    /// </summary>
    private static ContentList<ContentNode> Spliced(ContentList<ContentNode> children, int first, int last, IReadOnlyList<ContentNode> read, int by)
    {
        ReadOnlySpan<ContentNode> made = read switch
        {
            ContentNode[] held => held,
            List<ContentNode> held => CollectionsMarshal.AsSpan(held),
            _ => [.. read],
        };

        return children.Spliced(first, last - first + 1, made).MovedAlong(first + made.Length, by);
    }

    /// <summary>
    /// <paramref name="source"/> read and worked over by the stages that say what everything is, how it is set, which spaces it draws and how its
    /// lists are numbered — what an edit, the assistant and a search read it as, with nothing laid out.
    /// </summary>
    internal static ContentNode Worked(string? source) =>
        new AstPipeline([new Stages.ResolveNames(), new Stages.ResolveStyles(), new Stages.ReadSpaces(), new Stages.NumberLists()]).Run(Parse(source));

    /// <summary>
    /// The words an OpenDocument draws as plain text — what a reader of it reads, for whatever wants its words without drawing them: a paragraph
    /// to a line, its references read as what they spell, none of its XML.
    /// </summary>
    public static string Text(string? source) => Nexaflow.Markdown.Engine.DrawnText.Of(Worked(source)).Text;

    /// <summary>
    /// A parse the engine reads the document through where its characters are held, as one unit, since every page stands where the pages before
    /// it end: read from its start only as far as the first pages want — stopping before a block of its text once it has read a stretch of them,
    /// what it has not read held as one leaf the text holds (<see cref="ContentParse.ReadTo"/>) — and read on from the tree it stopped in as the
    /// reader comes to more (<see cref="ContentStretch.ReadingOn"/>); after a change only what the change reached, from what it was read as and
    /// where the change wrote. Read whole where asked to read all of it at once.
    /// </summary>
    public static Func<ContentStretch, ContentParse> InPlace() => static stretch =>
    {
        if (stretch.From != 0) return new ContentParse(new BlockNode(Language, [])) { NeedsMore = true };

        // Read on from where it stopped; where that tree does not stop as a reading of this parser stops, the rest is read whole, so reading on ends.
        if (stretch.ReadingOn is { } on)
            return OdtReading.OnFromWhereItStopped(on.Tree, on.ReadTo, stretch.Characters, stretch.SoftMaxLength) is { } further
                ? new ContentParse(further.Tree) { Change = further.Change, ReadTo = further.ReadTo }
                : ContentParse.Of(Parse(stretch.Characters.Slice(0, stretch.Characters.Length)));

        if (stretch is { ReadingOn: null, ReadBefore: { } before, WrittenSince: { } written }
            && Reread(before, written.From, written.To, written.By, stretch.Characters) is { } again)
            return again with { ReadTo = OdtReading.UnreadFrom(again.Tree) };

        if (stretch.SoftMaxLength == int.MaxValue)
            return stretch.Ends ? ContentParse.Of(Parse(stretch.Window)) : new ContentParse(new BlockNode(Language, [])) { NeedsMore = true };

        var (tree, readTo) = OdtReading.StoppingInTheText(stretch.Characters, stretch.SoftMaxLength);
        return new ContentParse(tree) { ReadTo = readTo };
    };

    /// <summary>The root parser of <paramref name="source"/>, shown as <paramref name="reading"/> says: it holds the source, and writes every change to it.</summary>
    public OdtParser(ContentDocument source, SourceReading reading) : base(source, reading)
    {
    }

    /// <inheritdoc/>
    protected override ContentChange? AsSpelled(ContentChange change) => change;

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

/// <summary>What a piece of an OpenDocument's source is, as XML spells it.</summary>
public static class OdtKinds
{
    /// <summary>An element: its opening tag, what it holds, and its closing tag where it has one.</summary>
    public const string Element = "odt-element";

    /// <summary>A tag: <c>&lt;text:p …&gt;</c>, <c>&lt;/text:p&gt;</c> or <c>&lt;text:s/&gt;</c> — <see cref="Roles.Open"/> or <see cref="Roles.Close"/> to its element.</summary>
    public const string Tag = "odt-tag";

    /// <summary>A tag's or an attribute's name, as written, prefix and all.</summary>
    public const string Name = "odt-name";

    /// <summary>An attribute: the space before it, its name, the sign and its quoted value.</summary>
    public const string Attribute = "odt-attribute";

    /// <summary>What an attribute's quotes hold.</summary>
    public const string Value = "odt-value";

    /// <summary>Characters standing for themselves.</summary>
    public const string Text = "odt-text";

    /// <summary><c>&amp;amp;</c>, <c>&amp;#233;</c> — a character spelled by a reference, the character it spells hung beneath it.</summary>
    public const string Reference = "odt-reference";

    /// <summary><c>&lt;![CDATA[ … ]]&gt;</c> — characters standing for themselves, whatever they are.</summary>
    public const string CData = "odt-cdata";

    /// <summary><c>&lt;!-- … --&gt;</c>.</summary>
    public const string Comment = "odt-comment";

    /// <summary><c>&lt;?xml … ?&gt;</c> and any other processing instruction.</summary>
    public const string Instruction = "odt-instruction";

    /// <summary><c>&lt;!DOCTYPE … &gt;</c> and any other declaration.</summary>
    public const string Declaration = "odt-declaration";

    /// <summary>The marks a tag or an attribute is made with: <c>&lt;</c>, <c>&lt;/</c>, <c>&gt;</c>, <c>/&gt;</c>, <c>=</c>, a quote.</summary>
    public const string Mark = "odt-mark";

    /// <summary>A paragraph's characters drawn as they are written — what its spaces stage cut a run into (<see cref="Stages.ReadSpaces"/>).</summary>
    public const string Words = "odt-words";

    /// <summary>
    /// White space in a paragraph, drawn as one space — or, in <see cref="Roles.Silent"/>, as nothing: at its start, after another space or at
    /// its end.
    /// </summary>
    public const string Gap = "odt-gap";
}

/// <summary>The roles an OpenDocument's pieces play that XML has a word for.</summary>
public static class OdtRoles
{
    /// <summary>The character a reference spells, hung beneath it.</summary>
    public const string Spelled = "odt-spelled";
}
