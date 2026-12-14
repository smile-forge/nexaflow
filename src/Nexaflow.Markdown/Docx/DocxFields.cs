using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// A field (ISO/IEC 29500-1 17.16): what its instruction says — its kind, its arguments and its switches — and whether what it shows is
/// worked out where it is laid (a page's number) or is the result Word saved with it.
/// </summary>
internal sealed record DocxField(string Instruction)
{
    /// <summary>Its kind: the instruction's first word, in capitals — <c>PAGE</c>, <c>HYPERLINK</c>, <c>TOC</c>.</summary>
    public string Kind { get; } = Words(Instruction).FirstOrDefault()?.ToUpperInvariant() ?? string.Empty;

    /// <summary>What its instruction says after its kind, each word or quoted run of words read: arguments and switches alike, in order.</summary>
    public IReadOnlyList<string> Arguments { get; } = [.. Words(Instruction).Skip(1)];

    /// <summary>Whether what it shows is worked out where it is laid, from where that is: the number of the page, of the pages, of the section.</summary>
    public bool Dynamic => Kind is "PAGE" or "NUMPAGES" or "SECTIONPAGES" or "SECTION";

    /// <summary>What follows the switch <paramref name="name"/> — <c>\*</c>, <c>\l</c> — or null where it does not write it.</summary>
    public string? Switch(string name)
    {
        for (var at = 0; at < Arguments.Count; at++)
            if (string.Equals(Arguments[at], name, StringComparison.OrdinalIgnoreCase))
                return at + 1 < Arguments.Count && !Arguments[at + 1].StartsWith('\\') ? Arguments[at + 1] : string.Empty;

        return null;
    }

    /// <summary>The first argument that is no switch, nor the word following one that takes one.</summary>
    public string? Argument
    {
        get
        {
            for (var at = 0; at < Arguments.Count; at++)
            {
                if (Arguments[at].StartsWith('\\'))
                {
                    if (Arguments[at].Length == 2 && Arguments[at][1] is '*' or '#' or '@' or 'l' or 'o' or 't' or 'n' or 'p' or 's' or 'b' or 'f') at++;
                    continue;
                }

                return Arguments[at];
            }

            return null;
        }
    }

    /// <summary>The number <paramref name="number"/> written as the field's format switch (<c>\* roman</c>, <c>\* ALPHABETIC</c>) says.</summary>
    public string Formatted(int number, string usual)
    {
        var format = Switch("\\*");
        return format switch
        {
            "roman" => DocxNumbering.Written(number, "lowerRoman"),
            "ROMAN" or "Roman" => DocxNumbering.Written(number, "upperRoman"),
            "alphabetic" => DocxNumbering.Written(number, "lowerLetter"),
            "ALPHABETIC" or "Alphabetic" => DocxNumbering.Written(number, "upperLetter"),
            "Arabic" or "arabic" => DocxNumbering.Written(number, "decimal"),
            "Ordinal" or "ordinal" => DocxNumbering.Written(number, "ordinal"),
            "CardText" or "cardtext" => DocxNumbering.Written(number, "cardinalText"),
            "OrdText" or "ordtext" => DocxNumbering.Written(number, "ordinalText"),
            "Hex" or "hex" => DocxNumbering.Written(number, "hex"),
            _ => DocxNumbering.Written(number, usual),
        };
    }

    /// <summary>An instruction's words: each run of what is not white space, or a run of words in quotes, its quotes and escapes read.</summary>
    private static IEnumerable<string> Words(string instruction)
    {
        var at = 0;
        while (at < instruction.Length)
        {
            while (at < instruction.Length && char.IsWhiteSpace(instruction[at])) at++;
            if (at >= instruction.Length) yield break;

            var word = new StringBuilder();
            if (instruction[at] == '"')
            {
                at++;
                while (at < instruction.Length && instruction[at] != '"')
                {
                    if (instruction[at] == '\\' && at + 1 < instruction.Length && instruction[at + 1] is '"' or '\\') at++;
                    word.Append(instruction[at++]);
                }

                at++;
            }
            else
                while (at < instruction.Length && !char.IsWhiteSpace(instruction[at])) word.Append(instruction[at++]);

            yield return word.ToString();
        }
    }

    /// <summary>Whether <paramref name="other"/> is the same field: everything a field is follows from its instruction, so two with the same one are one.</summary>
    public bool Equals(DocxField? other) => other is not null && string.Equals(Instruction, other.Instruction, StringComparison.Ordinal);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Instruction);
}

/// <summary>What a run is to the field it stands in.</summary>
internal enum DocxFieldRole
{
    /// <summary>The run holding the mark that begins the field.</summary>
    Begin,

    /// <summary>A run of the field's instruction — nothing a reader reads.</summary>
    Instruction,

    /// <summary>The run holding the mark between the instruction and the result.</summary>
    Separate,

    /// <summary>A run of what the field shows.</summary>
    Result,

    /// <summary>The run holding the mark that ends the field.</summary>
    End,
}

/// <summary>Where a run stands in a field: which field, and what it is to it — and, for its result, whether it is the first run of it.</summary>
internal sealed record DocxFieldUse(DocxField Field, DocxFieldRole Role, int Index, bool First);

/// <summary>
/// Which runs of each story are a field's — its marks, its instruction, its result — read in the order the story is written, a field
/// begun in one paragraph ended in another (a table of contents) and fields inside fields as well; and the runs of a field written whole
/// (<c>w:fldSimple</c>) its result. Each such run carries what it is to its field (<see cref="DocxRun.Field"/>).
/// </summary>
internal sealed class DocxFields(StageMemory? memory = null) : IAstStage
{
    public static DocxFields Instance { get; } = new();

    public string Name => "docx:fields";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var parts = document.Children;
        ContentNode[]? made = null;

        for (var at = 0; at < parts.Count; at++)
        {
            var part = parts[at];
            var read = DocxKeeping.Part(memory, typeof(DocxFields), part, null, () => this.Fielded(part));
            if (ReferenceEquals(read, part)) continue;

            made ??= [.. parts];
            made[at] = read;
        }

        return made is null ? tree : document.With(made);
    }

    /// <summary>Every run of <paramref name="part"/> that is a field's carrying what it is to the field — the part itself where none is.</summary>
    private ContentNode Fielded(ContentNode part)
    {
        var uses = new Dictionary<DocxRun, DocxFieldUse>(ReferenceEqualityComparer.Instance);
        var recalled = new Dictionary<ContentNode, ContentNode>(ReferenceEqualityComparer.Instance);
        var whole = new Dictionary<ContentNode, (int Before, int After)>(ReferenceEqualityComparer.Instance);
        this.Read(part, uses, recalled, whole, 0);

        return this.Rewritten(part, uses, recalled, whole);
    }

    /// <summary>
    /// <paramref name="holder"/> with each run read as a field's carrying what it is to the field (<paramref name="uses"/>) — every block found again
    /// as it was kept (<paramref name="recalled"/>), and every block read whole kept with the counts it was read between (<paramref name="whole"/>).
    /// </summary>
    private ContentNode Rewritten(ContentNode holder, Dictionary<DocxRun, DocxFieldUse> uses, Dictionary<ContentNode, ContentNode> recalled,
                                  Dictionary<ContentNode, (int Before, int After)> whole)
    {
        if (uses.Count == 0 && AsTheyWere(recalled))
        {
            // Nothing in it is a field's: every block read whole is kept as itself.
            foreach (var (block, (before, after)) in whole) memory?.Keep(typeof(DocxFields), block, new FieldsAs(before, after, block));
            return holder;
        }

        return AstRewrite.Each(holder,
            node => node is DocxRun run && uses.TryGetValue(run, out var use) ? run.InField(use) : node,
            block => recalled.TryGetValue(block, out var kept) ? kept : Spanned(block, uses),
            (block, fields) =>
            {
                if (whole.TryGetValue(block, out var counted)) memory?.Keep(typeof(DocxFields), block, new FieldsAs(counted.Before, counted.After, fields));
                else if (memory is not null && block.IsOrigin) memory.Keep(typeof(DocxFields), block, new FieldsIn(RolesIn(block, uses), fields));
            });
    }

    /// <summary>
    /// The document with every field's runs read, told what changed in it since the document read last: each block the change reached read again on
    /// its own, from the count of fields it was read from — or followed down to the rows inside it the change reached — and every other as it was.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxFields), tree, change, this.Run, (was, made) =>
            SyntaxChange.Followed(document.Children, was.Children, made.Children, change!.Children, (_, part, stood, _, within) =>
                DocxKeeping.Followed(memory, typeof(DocxFields), part, stood, within, null,
                    fielded => this.FollowedHolder(part, stood!, fielded, within!), () => this.Fielded(part))) is { } parts
                ? new StagedTree(document.With(parts), change.From(made))
                : null);
    }

    /// <summary>
    /// What <see cref="Fielded"/> makes of <paramref name="node"/>, which holds blocks and stands for <paramref name="was"/> changed only within as
    /// <paramref name="within"/> says, followed from <paramref name="made"/>: each block the change reached followed (<see cref="FollowedBlock"/>), and
    /// every other as it was. Null where following cannot say what the change reaches.
    /// </summary>
    private ContentNode? FollowedHolder(ContentNode node, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within)
    {

        if (made.GetType() != node.GetType()) return null;

        var children = SyntaxChange.Followed(node.Children, was.Children, made.Children, within, (_, child, before, beforeMade, inside) =>
            inside is null || before is null || beforeMade is null ? (child.Kind == DocxKinds.Element ? null : child)
            : child.IsOrigin ? this.FollowedBlock(child, before, beforeMade, inside)
            : this.FollowedHolder(child, before, beforeMade, inside));

        return children is { } followedParts ? SyntaxChange.Remade(node, followedParts) : null;
    }

    /// <summary>
    /// What <see cref="Fielded"/> makes of <paramref name="block"/>, which stands for <paramref name="was"/> changed only within as
    /// <paramref name="within"/> says, followed from <paramref name="made"/>: down to the blocks inside it the change reached, where it reached only
    /// those — the rows of a table — else read again on its own from the count of fields it was read from. Null where it no longer reads on its own as
    /// it did: a field runs into it or out of it, or it holds another count of fields.
    /// </summary>
    private ContentNode? FollowedBlock(ContentNode block, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within)
    {
    if (memory is null) return null;


        // Characters written in a run's text change no field: every run stands in the field it stood in, as it was made.
        if (InText(block, within) && Written(block, was, made, within) is { } written)
        {
            if (memory.Recalled<FieldsAs>(typeof(DocxFields), was) is { } readWhole) memory.Keep(typeof(DocxFields), block, readWhole with { Made = written });
            else if (memory.Recalled<FieldsIn>(typeof(DocxFields), was) is { } spanned) memory.Keep(typeof(DocxFields), block, spanned with { Made = written });

            return written;
        }

        if (memory.Recalled<FieldsAs>(typeof(DocxFields), was) is not { } kept) return null;

        var inner = made.GetType() == block.GetType();
        foreach (var change in within) inner &= change.Within is not null && block.Children[change.At].IsOrigin;

        if (inner && SyntaxChange.Followed(block.Children, was.Children, made.Children, within, (_, child, before, beforeMade, inside) =>
                inside is not null && before is not null && beforeMade is not null ? this.FollowedBlock(child, before, beforeMade, inside)
                : child.Kind == DocxKinds.Element ? null : child) is { } children)
        {
            var followed = SyntaxChange.Remade(block, children);
            memory.Keep(typeof(DocxFields), block, new FieldsAs(kept.Before, kept.After, followed));
            return followed;
        }

        // Read again on its own, from the count it was read from: it is the same to the fields round it where it leaves the count as it did, with none open.
        var uses = new Dictionary<DocxRun, DocxFieldUse>(ReferenceEqualityComparer.Instance);
        var recalled = new Dictionary<ContentNode, ContentNode>(ReferenceEqualityComparer.Instance);
        var whole = new Dictionary<ContentNode, (int Before, int After)>(ReferenceEqualityComparer.Instance);
        var (count, open) = this.Read(block, uses, recalled, whole, kept.Before);
        if (open || count != kept.After) return null;

        var again = this.Rewritten(block, uses, recalled, whole);
        memory.Keep(typeof(DocxFields), block, new FieldsAs(kept.Before, kept.After, again));
        return again;
    }

    /// <summary>Whether all that changed in <paramref name="node"/>, as <paramref name="within"/> says, is characters written inside a run's text (<c>w:t</c>).</summary>
    private static bool InText(ContentNode node, IReadOnlyList<ChildChange> within)
    {
        foreach (var change in within)
        {
            if (change.Within is { } inner)
            {
                if (!InText(node.Children[change.At], inner)) return false;
            }
            else if (change.Kind is not DocxChange.Characters || node is not DocxElement { Space: DocxSpaces.W, Local: "t" }) return false;
        }

        return true;
    }

    /// <summary>
    /// <paramref name="node"/>, where only characters in its runs' text changed since <paramref name="was"/>, as it was made — <paramref name="made"/> —
    /// with each run the change reached standing in the field the run it stands for stood in.
    /// </summary>
    private static ContentNode? Written(ContentNode node, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within)
    {

        if (node is DocxRun run) return made is DocxRun { Field: { } use } ? run.InField(use) : run;
        if (made.GetType() != node.GetType()) return null;

        // A child standing for one that was — written in, or made again by a stage before as what it was — stands in the fields that one did.
        var children = SyntaxChange.Followed(node.Children, was.Children, made.Children, within, (_, child, before, beforeMade, inside) =>
            before is not null && beforeMade is not null ? Written(child, before, beforeMade, inside ?? []) : child.Kind == DocxKinds.Element ? null : child);

        return children is { } followedParts ? SyntaxChange.Remade(node, followedParts) : null;
    }

    /// <summary>
    /// A block a field runs into or out of — an entry of a table of contents — as it was made the last time its runs stood in the fields they
    /// stand in now: what it is made of is the block and what each of its runs is to its field, so where those are as they were it is the same
    /// block, handed back as the node it was, and whatever was laid for it is laid again from what was kept. Null where they are not.
    /// </summary>
    private ContentNode? Spanned(ContentNode block, Dictionary<DocxRun, DocxFieldUse> uses) =>
        memory?.Recalled<FieldsIn>(typeof(DocxFields), block) is { } kept && kept.Roles.SequenceEqual(RolesIn(block, uses)) ? kept.Made : null;

    /// <summary>What each run of <paramref name="block"/> is to the field it stands in, in the order they are written — null for one in none.</summary>
    private static DocxFieldUse?[] RolesIn(ContentNode block, Dictionary<DocxRun, DocxFieldUse> uses) =>
        [.. block.SelfAndDescendants().OfType<DocxRun>().Select(run => uses.TryGetValue(run, out var use) ? use : null)];

    /// <summary>Whether every block found again is the block it was found again for: one no field of its own made anything of.</summary>
    private static bool AsTheyWere(Dictionary<ContentNode, ContentNode> recalled)
    {
        foreach (var (block, kept) in recalled)
            if (!ReferenceEquals(block, kept)) return false;

        return true;
    }

    /// <summary>A block no field runs into or out of, with its runs' fields worked out, and how many fields stood before it and after it.</summary>
    private sealed record FieldsAs(int Before, int After, ContentNode Made);

    /// <summary>A block a field runs into or out of, as made with its runs standing in their fields as <paramref name="Roles"/> says.</summary>
    private sealed record FieldsIn(DocxFieldUse?[] Roles, ContentNode Made);

    /// <summary>A field being read: its instruction so far, the runs it holds and what each is to it.</summary>
    private sealed class Open(int index)
    {
        public int Index { get; } = index;

        public StringBuilder Instruction { get; } = new();

        public List<(DocxRun Run, DocxFieldRole Role)> Runs { get; } = [];

        public bool Separated { get; set; }
    }

    /// <summary>
    /// Reads <paramref name="part"/>'s fields, counting from <paramref name="count"/> fields before it: what each run is to its field, into
    /// <paramref name="uses"/>; each block found again as kept, into <paramref name="recalled"/>; each block read whole, with the counts it was read
    /// between, into <paramref name="whole"/>. Hands back the count it leaves, and whether a field it opened was left open.
    /// </summary>
    private (int Count, bool Open) Read(ContentNode part, Dictionary<DocxRun, DocxFieldUse> uses, Dictionary<ContentNode, ContentNode> recalled,
                                        Dictionary<ContentNode, (int Before, int After)> whole, int count)
    {
        var open = new Stack<Open>();

        // A block of a body no field runs into or out of is read whole: what its fields come to turns on it alone and on how many fields
        // stood before it, so one kept for the same count is taken as it was, and one read now is kept.
        void Walk(ContentNode node)
        {
            if (!node.IsOrigin || memory is null || open.Count > 0)
            {
                Visit(node);
                return;
            }

            if (memory.Recalled<FieldsAs>(typeof(DocxFields), node) is { } kept && kept.Before == count)
            {
                recalled[node] = kept.Made;
                count = kept.After;
                return;
            }

            var before = count;
            Visit(node);
            if (open.Count == 0) whole[node] = (before, count);
        }

        void Visit(ContentNode node)
        {
            switch (node)
            {
                case DocxRun run:
                    Run(run);
                    return;

                case DocxElement { Ignored: true }:
                    return;

                case DocxElement { Space: DocxSpaces.W, Local: "fldSimple" } simple:
                    var field = new DocxField(simple.Attribute(DocxSpaces.W, "instr") ?? string.Empty);
                    var first = true;
                    var index = count++;
                    foreach (var inner in simple.SelfAndDescendants())
                        if (inner is DocxRun result)
                        {
                            uses[result] = new DocxFieldUse(field, DocxFieldRole.Result, index, first);
                            first = false;
                        }

                    return;
            }

            foreach (var child in node.Children) Walk(child);
        }

        void Run(DocxRun run)
        {
            foreach (var piece in run.Elements())
            {
                if (piece.Space != DocxSpaces.W) continue;

                if (piece.Local == "fldChar")
                {
                    switch (piece.Attribute(DocxSpaces.W, "fldCharType"))
                    {
                        case "begin":
                            var begun = new Open(count++);
                            begun.Runs.Add((run, DocxFieldRole.Begin));
                            Instructs(run);
                            open.Push(begun);
                            return;

                        case "separate" when open.TryPeek(out var separating):
                            separating.Separated = true;
                            separating.Runs.Add((run, DocxFieldRole.Separate));
                            return;

                        case "end" when open.TryPop(out var ended):
                            ended.Runs.Add((run, DocxFieldRole.End));
                            Close(ended);
                            return;
                    }
                }
                else if (piece.Local == "instrText" && open.TryPeek(out var instructed) && !instructed.Separated)
                {
                    instructed.Instruction.Append(piece.Content());
                }
            }

            if (open.TryPeek(out var holder))
            {
                holder.Runs.Add((run, holder.Separated ? DocxFieldRole.Result : DocxFieldRole.Instruction));
                foreach (var outer in open)
                    if (!ReferenceEquals(outer, holder) && !outer.Separated) outer.Runs.Add((run, DocxFieldRole.Instruction));
            }
        }

        // Whatever is written inside a field's instruction — a field of its own, in an IF — is that instruction's, and no reader reads it.
        void Instructs(DocxRun run)
        {
            foreach (var outer in open)
                if (!outer.Separated) outer.Runs.Add((run, DocxFieldRole.Instruction));
        }

        void Close(Open ended)
        {
            var field = new DocxField(ended.Instruction.ToString());
            var first = true;
            foreach (var (run, role) in ended.Runs)
            {
                // What a field inside this one shows stays that field's — but inside this one's instruction, it is this one's instruction.
                if (uses.ContainsKey(run) && role != DocxFieldRole.Instruction) continue;

                uses[run] = new DocxFieldUse(field, role, ended.Index, role == DocxFieldRole.Result && first);
                if (role == DocxFieldRole.Result) first = false;
            }
        }

        Walk(part);
        var left = (count, open.Count > 0);

        // A field never ended reads as far as the story goes.
        while (open.TryPop(out var unended)) Close(unended);

        return left;
    }
}
