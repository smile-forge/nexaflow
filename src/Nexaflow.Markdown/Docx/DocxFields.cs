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
        this.Read(part, uses, recalled, whole);

        if (uses.Count == 0 && AsTheyWere(recalled))
        {
            // Nothing in the story is a field's: every block read whole is kept as itself.
            foreach (var (block, (before, after)) in whole) memory?.Keep(typeof(DocxFields), block, new FieldsAs(before, after, block));
            return part;
        }

        return AstRewrite.Each(part,
            node => node is DocxRun run && uses.TryGetValue(run, out var use) ? run.InField(use) : node,
            block => recalled.TryGetValue(block, out var kept) ? kept : Spanned(block, uses),
            (block, fields) =>
            {
                if (whole.TryGetValue(block, out var counted)) memory?.Keep(typeof(DocxFields), block, new FieldsAs(counted.Before, counted.After, fields));
                else if (memory is not null && block.IsOrigin) memory.Keep(typeof(DocxFields), block, new FieldsIn(RolesIn(block, uses), fields));
            });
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

    private void Read(ContentNode part, Dictionary<DocxRun, DocxFieldUse> uses, Dictionary<ContentNode, ContentNode> recalled, Dictionary<ContentNode, (int Before, int After)> whole)
    {
        var open = new Stack<Open>();
        var count = 0;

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

        // A field never ended reads as far as the story goes.
        while (open.TryPop(out var unended)) Close(unended);
    }
}
