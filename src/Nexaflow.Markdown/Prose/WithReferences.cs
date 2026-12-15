using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Prose;

/// <summary>
/// Reads the links a markdown document writes by name — <c>[text][name]</c>, <c>[name][]</c>, <c>[name]</c>, and a picture
/// written the same way — and the abbreviations it uses, by what the document defines (<see cref="LinkTargets"/>, told by
/// <see cref="WithTargets"/> before this runs).
///
/// <para>
/// A block's words are read on their own, and a definition is written somewhere else — so the reading of a block cannot tell
/// a link by name from a few words in brackets. It reads them as CommonMark does where nothing is defined, and keeps on the
/// words the list it matched them from, with the names its brackets wait on (<see cref="MarkdownDelimiters"/>). Where the
/// document defines one of those names, the words are matched again here from that same list, with the names known — the
/// same matching, so a link by name is read exactly as CommonMark reads it, emphasis round it and brackets before it and all.
/// Words whose brackets wait on nothing the document defines are left as they were read.
/// </para>
/// <para>
/// An abbreviation is a whole word, or words, the document says it stands for something: starting where a word does, and
/// ending where the words do, a space does or punctuation does. Each is made a piece of its own holding what it stands for.
/// </para>
/// <para>
/// <strong>Told what changed, it works over only the pieces the change reached</strong> (<see cref="SyntaxChange"/>). Every other of the
/// tree's own pieces is what it made of that piece before, so long as the document still answers what that piece asked as it did then:
/// each name asked again — so whoever keeps what the stages made knows still what it turns on (<see cref="LinkTargets.Answered"/>) — and
/// every abbreviation the document defines. Where any answers otherwise, the tree is worked over whole.
/// </para>
/// </summary>
/// <param name="targets">What the document defines.</param>
/// <param name="memory">What it keeps of what it made, to follow a change from — none, and every tree is worked over whole.</param>
public sealed class WithReferences(LinkTargets targets, StageMemory? memory = null) : IAstStage
{
    /// <inheritdoc/>
    public string Name => "markdown:references";

    /// <inheritdoc/>
    public ContentNode Run(ContentNode tree)
    {
        var abbreviations = this.Abbreviations(out var every);
        var asked = new List<Asked>();
        var made = new ContentNode[tree.Children.Count];

        for (var at = 0; at < made.Length; at++) made[at] = this.Piece(tree.Children[at], at, abbreviations, asked);

        return this.Kept(SyntaxChange.Remade(tree, made), asked, every);
    }

    /// <summary>
    /// The tree worked over, told <paramref name="change"/> since the one it worked over last: each of its own pieces the change reached
    /// worked over again, and every other what it made of it before, where the document answers all it asked as it did.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change) => memory is null
        ? new StagedTree(this.Run(tree), null)
        : memory.Staged(typeof(WithReferences), tree, change, this.Run,
                        (was, made) => memory.Recalled<Asking>(typeof(Asking), made) is { } kept ? this.Followed(tree, was, made, change!, kept) : null);

    /// <summary>What the stage asked the document to make a tree: the names each of the tree's own pieces asked, and every abbreviation it defined.</summary>
    private sealed record Asking(Asked[] Asked, IReadOnlyList<LinkTarget> Abbreviations);

    /// <summary>A name the tree's own piece <paramref name="Piece"/> asked the document about, and what it answered.</summary>
    private readonly record struct Asked(int Piece, string Name, LinkTarget? Answer);

    /// <summary>The questions the piece being worked over asks, where they are being kept.</summary>
    private (List<Asked> Asked, int Piece)? _asking;

    /// <summary>
    /// <paramref name="tree"/> as <paramref name="change"/> leaves it, from <paramref name="was"/>, of which this made <paramref name="made"/>
    /// asking <paramref name="kept"/> — or null where the document answers any of that otherwise now.
    /// </summary>
    private StagedTree? Followed(ContentNode tree, ContentNode was, ContentNode made, SyntaxChange change, Asking kept)
    {
        var abbreviations = this.Abbreviations(out var every);
        if (!Alike(every, kept.Abbreviations)) return null;

        // What every piece the change left asked, asked again where that piece now stands — and the whole worked over where it answers otherwise.
        var asked = new List<Asked>(kept.Asked.Length);

        foreach (var (piece, name, answer) in kept.Asked)
        {
            if (SyntaxChange.Standing(change.Children, piece) is not (>= 0 and var stands)) continue;
            if (!LinkTargets.Means(this.Named(name), answer)) return null;

            asked.Add(new Asked(stands, name, answer));
        }

        var count = asked.Count;
        if (SyntaxChange.Followed(tree.Children, was.Children, made.Children, change.Children,
                                  (at, now, _, _, _) => this.Piece(now, at, abbreviations, asked)) is not { } pieces) return null;

        // What the pieces worked over asked, among what the others asked, in the order the pieces stand.
        if (asked.Count > count) asked.Sort(static (one, other) => one.Piece.CompareTo(other.Piece));

        return new StagedTree(this.Kept(SyntaxChange.Remade(tree, pieces), asked, every), change.From(made));
    }

    /// <summary><paramref name="made"/>, kept with what was asked to make it, for the next tree to follow from.</summary>
    private ContentNode Kept(ContentNode made, List<Asked> asked, IReadOnlyList<LinkTarget> every)
    {
        memory?.Keep(typeof(Asking), made, new Asking([.. asked], every));
        return made;
    }

    /// <summary>The tree's own piece standing <paramref name="at"/> worked over, every name it asks about put in <paramref name="asked"/>.</summary>
    private ContentNode Piece(ContentNode piece, int at, Dictionary<char, List<(string Name, string Meaning)>>? abbreviations, List<Asked> asked)
    {
        _asking = (asked, at);

        try
        {
            var linked = this.Linked(piece);

            return abbreviations is not null && Abbreviated(linked, abbreviations) is [var only] ? only : linked;
        }
        finally
        {
            _asking = null;
        }
    }

    /// <summary>Whether two answers to every abbreviation a document defines say the same: what each is called and stands for, in the same order.</summary>
    private static bool Alike(IReadOnlyList<LinkTarget> one, IReadOnlyList<LinkTarget> other)
    {
        if (one.Count != other.Count) return false;

        for (var at = 0; at < one.Count; at++)
            if (!LinkTargets.Means(one[at], other[at])) return false;

        return true;
    }

    // ── Links ────────────────────────────────────────────────────────────────

    /// <summary>The walk, made once for the whole tree rather than once for every piece it goes into.</summary>
    private Func<ContentNode, ContentNode>? _linked;

    /// <summary>A piece with every run of words in it matched again where a link in it waits on a name the document defines.</summary>
    private ContentNode Linked(ContentNode node)
    {
        if (node.IsLeaf || node.IsDerived || Elsewhere(node)) return node;

        node = Each(node, _linked ??= this.Linked);

        return node.Kind == Kinds.Words ? this.Matched(node) : node;
    }

    /// <summary>A piece with <paramref name="of"/> applied to each of its parts — itself, where none of them changed.</summary>
    private static ContentNode Each(ContentNode node, Func<ContentNode, ContentNode> of)
    {
        ContentNode[]? parts = null;

        for (var at = 0; at < node.Children.Count; at++)
        {
            var child = node.Children[at];
            var now = of(child);

            if (parts is null && !ReferenceEquals(now, child)) parts = [.. node.Children];
            if (parts is not null) parts[at] = now;
        }

        return parts is null ? node : node.With(parts);
    }

    /// <summary>
    /// Whether a piece is written in something whose characters hold no link by name: another language a fence or a formula
    /// holds, code, raw HTML, front matter.
    /// </summary>
    private static bool Elsewhere(ContentNode node) =>
        node is BlockNode { Language: not MarkdownParser.Language }
        || node.Kind is MarkdownKinds.Code or MarkdownKinds.Html or MarkdownKinds.FrontMatter;

    /// <summary>
    /// A run of words with every stretch whose links wait on a name the document defines matched again — each list it was read
    /// from, last first, so the stretches before it stay where they stand — and the list let go once it is answered.
    /// </summary>
    private ContentNode Matched(ContentNode words)
    {
        List<ContentNode>? parts = null;
        List<ContentNode>? answered = null;

        for (var at = words.Children.Count - 1; at >= 0; at--)
        {
            if (words.Children[at] is not { IsDerived: true, Held: MarkdownDelimiters list } held || !list.Answered(this.Defined)) continue;

            parts ??= [.. words.Children];
            parts.RemoveRange(list.First, list.Count);
            parts.InsertRange(list.First, list.Again(words.Offset ?? 0, this.Defined));

            (answered ??= []).Add(held);
        }

        if (parts is null) return words;

        parts.RemoveAll(part => answered!.Exists(held => ReferenceEquals(held, part)));
        return words.With(parts);
    }

    /// <summary>
    /// The definition a link by <paramref name="name"/> — folded as labels are compared — goes where it says, or null where nothing defines it;
    /// kept with the piece asking, where one is.
    /// </summary>
    private LinkTarget? Defined(string name)
    {
        var answer = this.Named(name);
        if (_asking is (var asked, var piece)) asked.Add(new Asked(piece, name, answer));

        return answer;
    }

    /// <summary>What the document says a link by <paramref name="name"/> goes to.</summary>
    private LinkTarget? Named(string name) => targets.Named(MarkdownKinds.Reference, name);

    // ── Abbreviations ────────────────────────────────────────────────────────

    /// <summary>
    /// Every abbreviation the document defines, by its first character, longest first — the first definition of each — and, as
    /// <paramref name="every"/>, each as the document said it.
    /// </summary>
    private Dictionary<char, List<(string Name, string Meaning)>>? Abbreviations(out IReadOnlyList<LinkTarget> every)
    {
        Dictionary<char, List<(string Name, string Meaning)>>? by = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        every = [.. targets.Every(MarkdownKinds.Abbreviation)];

        foreach (var target in every)
        {
            if (target.Name.Length == 0 || !seen.Add(target.Name)) continue;

            by ??= [];
            if (!by.TryGetValue(target.Name[0], out var alike)) by[target.Name[0]] = alike = [];
            alike.Add((target.Name, target.Meaning));
        }

        if (by is null) return null;

        foreach (var alike in by.Values) alike.Sort((one, other) => other.Name.Length.CompareTo(one.Name.Length));

        return by;
    }

    /// <summary>A piece with every abbreviation in its words made a piece of its own: the piece itself where none is, or what stands in its place.</summary>
    private static IReadOnlyList<ContentNode> Abbreviated(ContentNode node, Dictionary<char, List<(string Name, string Meaning)>> abbreviations)
    {
        if (node.IsDerived) return [node];

        if (node.IsLeaf)
            return node is { Kind: MarkdownKinds.Word, Role: Roles.Element, Offset: not null } && Spelled(node, abbreviations) is { } said ? said : [node];

        // Nothing written in code, raw HTML or another language is an abbreviation.
        if (node.Kind is MarkdownKinds.Code or MarkdownKinds.Html or MarkdownKinds.Abbreviation || node is BlockNode { Language: not MarkdownParser.Language })
            return [node];

        List<ContentNode>? parts = null;

        for (var at = 0; at < node.Children.Count; at++)
        {
            var child = node.Children[at];
            var now = Abbreviated(child, abbreviations);

            if (parts is null && (now.Count != 1 || !ReferenceEquals(now[0], child))) parts = [.. node.Children.Take(at)];
            parts?.AddRange(now);
        }

        return parts is null ? [node] : [node.With(parts)];
    }

    /// <summary>
    /// A word with every abbreviation in it a piece of its own, or null where it holds none. One starts where the word does or
    /// after space in it, and ends where the word does or space does — or punctuation, so long as nothing but punctuation
    /// stands between it and the space.
    /// </summary>
    private static List<ContentNode>? Spelled(ContentNode word, Dictionary<char, List<(string Name, string Meaning)>> abbreviations)
    {
        var text = word.Text;
        var stands = word.Offset!.Value;
        List<ContentNode>? parts = null;
        var taken = 0;

        for (var at = 0; at < text.Length; at++)
        {
            var starts = at == 0 || char.IsWhiteSpace(text[at - 1]);
            if (!starts || !abbreviations.TryGetValue(text[at], out var alike)) continue;

            foreach (var (name, meaning) in alike)
            {
                var end = at + name.Length;
                if (end > text.Length || string.CompareOrdinal(text, at, name, 0, name.Length) != 0 || !Ends(text, end)) continue;

                parts ??= [];
                if (at > taken) parts.Add(Word(text[taken..at], stands + taken));

                parts.Add(ContentNode.Branch(MarkdownKinds.Abbreviation, [ContentNode.Leaf(MarkdownKinds.Word, name, Roles.Body, offset: stands + at)])
                                     .Holding(MarkdownKinds.Abbreviation, Roles.Tip, meaning));

                taken = end;
                at = end - 1;
                break;
            }
        }

        if (parts is null) return null;

        if (taken < text.Length) parts.Add(Word(text[taken..], stands + taken));

        return parts;
    }

    /// <summary>Whether an abbreviation ending at <paramref name="end"/> ends a word: nothing but punctuation up to the next space.</summary>
    private static bool Ends(string text, int end)
    {
        for (var at = end; at < text.Length && !char.IsWhiteSpace(text[at]); at++)
            if (!Punctuation(text[at])) return false;

        return true;
    }

    private static ContentNode Word(string text, int at) => ContentNode.Leaf(MarkdownKinds.Word, text, Roles.Element, offset: at);

    /// <summary>Whether a character is ASCII punctuation, which may end an abbreviation as a space may.</summary>
    private static bool Punctuation(char character) =>
        character is (>= '!' and <= '/') or (>= ':' and <= '@') or (>= '[' and <= '`') or (>= '{' and <= '~');
}
