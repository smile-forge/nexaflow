using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// Every formula of a document's stories — its body, headers and footers, notes, comments, the text boxes in any of them — worked out
/// (Office Math, ISO/IEC 29500-1 22.1): each paragraph of formulas and each formula made a node of the document's own
/// (<see cref="DocxMathNode"/>) saying whether it stands apart and is set as a display and how it stands on its line; each part of its
/// structure and each of their arguments one carrying what its properties say (<see cref="DocxMathElement"/>); each run one carrying the look
/// its <c>w:rPr</c> comes to through the styles and how its maths properties set it (<see cref="DocxMathRun"/>) — all set as the document's
/// settings for formulas (<c>m:mathPr</c>) say.
/// </summary>
internal sealed class DocxMath(StageMemory? memory = null) : IAstStage
{
    public static DocxMath Instance { get; } = new();

    public string Name => "docx:math";

    /// <summary>Where a formula stands: in which document, set by which settings, in a paragraph of which style.</summary>
    /// <remarks>It carries where the document keeps its stages' work (<see cref="StageMemory"/>), so a block worked over before is found again.</remarks>
    private sealed record Place(DocxFacts Facts, DocxMathSettings Settings, string? ParagraphStyle, StageMemory? Memory);

    /// <summary>The roots of the parts that hold text.</summary>
    private static readonly HashSet<string> Stories = new(StringComparer.Ordinal)
    {
        "document", "hdr", "ftr", "footnotes", "endnotes", "comments", "glossaryDocument",
    };

    /// <summary>The parts of a formula's structure, each by what its properties are called.</summary>
    private static readonly Dictionary<string, string> Properties = new(StringComparer.Ordinal)
    {
        ["f"] = "fPr", ["rad"] = "radPr", ["nary"] = "naryPr", ["sSub"] = "sSubPr", ["sSup"] = "sSupPr", ["sSubSup"] = "sSubSupPr",
        ["sPre"] = "sPrePr", ["d"] = "dPr", ["m"] = "mPr", ["acc"] = "accPr", ["bar"] = "barPr", ["box"] = "boxPr",
        ["borderBox"] = "borderBoxPr", ["groupChr"] = "groupChrPr", ["limLow"] = "limLowPr", ["limUpp"] = "limUppPr",
        ["func"] = "funcPr", ["eqArr"] = "eqArrPr", ["phant"] = "phantPr",
    };

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var facts = document.Facts;
        var settings = SettingsOf(document);
        var parts = document.Children;
        ContentNode[]? made = null;

        for (var at = 0; at < parts.Count; at++)
        {
            var part = parts[at];
            if (DocxParts.Root(part) is not { Space: DocxSpaces.W } root || !Stories.Contains(root.Local)) continue;

            var walked = DocxKeeping.Part(memory, typeof(DocxMath), part, (facts, settings), () => Walked(part, new Place(facts, settings, null, memory)));
            if (ReferenceEquals(walked, part)) continue;

            made ??= [.. parts];
            made[at] = walked;
        }

        return made is null ? tree : document.With(made);
    }

    /// <summary>How the document says its formulas are set: its settings' math properties.</summary>
    private static DocxMathSettings SettingsOf(DocxDocument document) =>
        DocxMathSettings.Of(DocxParts.Root(DocxParts.Find(document, document.Facts.Related("settings")))?.Child(DocxSpaces.M, "mathPr"));

    /// <summary>
    /// The document with every formula worked over, told what changed in it since the document it worked over last: each story the change reached
    /// followed down to the blocks it reached, and every other as it was — while its facts and settings are what they were.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxMath), tree, change, this.Run, (was, made) =>
        {
            if (was is not DocxDocument before || !ReferenceEquals(before.Facts, document.Facts)) return null;

            var facts = document.Facts;
            var settings = SettingsOf(document);
            var parts = SyntaxChange.Followed(document.Children, was.Children, made.Children, change!.Children, (_, part, stood, _, within) =>
            {
                if (DocxParts.Root(part) is not { Space: DocxSpaces.W } root || !Stories.Contains(root.Local)) return part;

                var place = new Place(facts, settings, null, memory);
                return DocxKeeping.Followed(memory, typeof(DocxMath), part, stood, within, (facts, settings),
                                            worked => Followed(part, stood!, worked, within!, place), () => Walked(part, place));
            });

            return parts is { } followedParts ? new StagedTree(document.With(followedParts), change.From(made)) : null;
        });
    }

    /// <summary>
    /// What <see cref="Walked"/> makes of <paramref name="node"/>, which stands for <paramref name="was"/> changed only among what it holds as
    /// <paramref name="within"/> says, followed from <paramref name="made"/>: down through what holds formulas, each block it reaches kept again
    /// — or null at a formula, worked over again whole.
    /// </summary>
    private static ContentNode? Followed(ContentNode node, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within, Place place)
    {
        switch (node)
        {
            case DocxElement { Ignored: true } or DocxMathNode or DocxElement { Space: DocxSpaces.M, Local: "oMathPara" or "oMath" }:
                return null;

            case DocxParagraph paragraph:
                place = place with { ParagraphStyle = paragraph.Look.Style };
                break;
        }

        if (made.GetType() != node.GetType() || place.Memory is not { } memory) return null;

        var children = SyntaxChange.Followed(node.Children, was.Children, made.Children, within, (_, child, before, beforeMade, inside) =>
        {
            if (inside is null || before is null || beforeMade is null || Followed(child, before, beforeMade, inside, place) is not { } again)
                return child.IsOrigin ? Kept(child, place, memory) : Walked(child, place);

            if (child.IsOrigin) memory.Keep(typeof(DocxMath), child, new WorkedAs(place, again));
            return again;
        });

        return children is { } followedParts ? SyntaxChange.Remade(node, followedParts) : null;
    }

    private static ContentNode Walked(ContentNode node, Place place) => node switch
    {
        DocxElement { Ignored: true } or DocxMathNode => node,
        DocxParagraph paragraph => Children(paragraph, place with { ParagraphStyle = paragraph.Look.Style }),
        DocxElement { Space: DocxSpaces.M, Local: "oMathPara" } math => Paragraph(math, place),
        DocxElement { Space: DocxSpaces.M, Local: "oMath" } math => Formula(math, place, apart: false, place.Settings.Justification),
        _ => Children(node, place),
    };

    private static ContentNode Children(ContentNode node, Place place)
    {
        if (node.IsLeaf) return node;

        var children = node.Children;
        ContentNode[]? made = null;

        for (var at = 0; at < children.Count; at++)
        {
            var walked = children[at].IsOrigin && place.Memory is { } kept ? Kept(children[at], place, kept) : Walked(children[at], place);
            if (ReferenceEquals(walked, children[at])) continue;

            made ??= [.. children];
            made[at] = walked;
        }

        return made is null ? node : node.With(made);
    }

    /// <summary>A block of a body with every formula in it worked over — kept, and found again for the same block in the same place.</summary>
    private static ContentNode Kept(ContentNode block, Place place, StageMemory memory)
    {
        if (memory.Recalled<WorkedAs>(typeof(DocxMath), block) is { } kept && kept.Place.Equals(place)) return kept.Made;

        var made = Walked(block, place);
        memory.Keep(typeof(DocxMath), block, new WorkedAs(place, made));
        return made;
    }

    /// <summary>A block as worked over, and the place it was worked over in.</summary>
    private sealed record WorkedAs(Place Place, ContentNode Made);

    /// <summary>A paragraph of formulas: each of its formulas standing apart, set as its properties justify it — else as the settings do.</summary>
    private static DocxMathNode Paragraph(DocxElement paragraph, Place place)
    {
        var justification = DocxMathValues.Value(paragraph.Child(DocxSpaces.M, "oMathParaPr"), "jc") is ("left" or "right" or "center" or "centerGroup") and var jc
            ? jc
            : place.Settings.Justification;

        var children = paragraph.Children;
        ContentNode[]? made = null;
        for (var at = 0; at < children.Count; at++)
        {
            var child = children[at];
            var typed = child is DocxElement { Ignored: false, Space: DocxSpaces.M, Local: "oMath" } formula and not DocxMathNode
                ? Formula(formula, place, apart: true, justification)
                : Walked(child, place);
            if (ReferenceEquals(typed, child)) continue;

            made ??= [.. children];
            made[at] = typed;
        }

        var inside = made is null ? paragraph : (DocxElement)paragraph.With(made);
        return new DocxMathNode(inside, apart: true, place.Settings.DisplayDefaults, justification, place.Settings, Look(place));
    }

    /// <summary>One formula, standing apart or in a line of text.</summary>
    private static DocxMathNode Formula(DocxElement formula, Place place, bool apart, string justification)
    {
        var look = Look(place);
        var inside = (DocxElement)TypedChildren(formula, place, look);
        return new DocxMathNode(inside, apart, apart && place.Settings.DisplayDefaults, justification, place.Settings, look);
    }

    /// <summary>The look of the text a formula stands in: what its paragraph's style and the document's defaults say.</summary>
    private static DocxRunLook Look(Place place) => place.Facts.Styles.Run(null, place.ParagraphStyle, null);

    /// <summary><paramref name="node"/> with every run and part of a formula's structure in it made the document's own.</summary>
    private static ContentNode Typed(ContentNode node, Place place, DocxRunLook control)
    {
        if (node is not DocxElement { Ignored: false } element || element is DocxMathRun or DocxMathElement or DocxMathNode) return node;

        if (element.Space == DocxSpaces.M)
        {
            if (element.Local == "r") return MathRun(element, place);
            if (element.Local == "oMath") return Formula(element, place, apart: false, place.Settings.Justification);
            if (Structure(element, place, control) is { } structure) return structure;
        }

        return TypedChildren(element, place, control);
    }

    private static ContentNode TypedChildren(ContentNode node, Place place, DocxRunLook control)
    {
        if (node.IsLeaf) return node;

        var children = node.Children;
        ContentNode[]? made = null;

        for (var at = 0; at < children.Count; at++)
        {
            var typed = Typed(children[at], place, control);
            if (ReferenceEquals(typed, children[at])) continue;

            made ??= [.. children];
            made[at] = typed;
        }

        return made is null ? node : node.With(made);
    }

    private static DocxMathRun MathRun(DocxElement run, Place place)
    {
        var look = place.Facts.Styles.Run(DocxRunLook.Of(run.Child(DocxSpaces.W, "rPr")), place.ParagraphStyle, null);
        return new DocxMathRun(run, look, DocxMathRunStyle.Of(run.Child(DocxSpaces.M, "rPr")));
    }

    /// <summary>A part of a formula's structure or one of its arguments, with what its properties say — or null for anything else.</summary>
    private static DocxMathElement? Structure(DocxElement element, Place place, DocxRunLook control)
    {
        var local = element.Local;
        DocxMathConstruct? construct;
        var own = control;

        if (local is "e" or "num" or "den" or "sub" or "sup" or "deg" or "lim" or "fName")
        {
            var size = DocxMathValues.Integer(element.Child(DocxSpaces.M, "argPr"), "argSz", 0);
            construct = new DocxMathArgument(local, Math.Clamp(size, -2, 2));
        }
        else if (local == "mr") construct = DocxMathMatrixRow.Instance;
        else if (Properties.TryGetValue(local, out var name))
        {
            var properties = element.Child(DocxSpaces.M, name);
            own = Control(properties, place) ?? control;
            construct = Construct(local, properties);
        }
        else return null;

        if (construct is null) return null;

        return new DocxMathElement((DocxElement)TypedChildren(element, place, own), construct, own);
    }

    /// <summary>What the control properties (<c>m:ctrlPr</c>) of <paramref name="properties"/> set marks in, through the styles — or null where it says nothing.</summary>
    private static DocxRunLook? Control(DocxElement? properties, Place place)
    {
        if (properties?.Child(DocxSpaces.M, "ctrlPr") is not { } control) return null;

        var written = control.Child(DocxSpaces.W, "rPr")
                      ?? control.Elements().Where(change => change.Space == DocxSpaces.W && change.Local is "ins" or "del")
                                .Select(change => change.Child(DocxSpaces.W, "rPr")).FirstOrDefault(found => found is not null);

        return written is { } followedParts ? place.Facts.Styles.Run(DocxRunLook.Of(followedParts), place.ParagraphStyle, null) : null;
    }

    /// <summary>What the properties <paramref name="p"/> of the part of a formula's structure <paramref name="local"/> say.</summary>
    private static DocxMathConstruct? Construct(string local, DocxElement? p) => local switch
    {
        "f" => new DocxMathFraction(DocxMathValues.Value(p, "type") is ("skw" or "lin" or "noBar") and var kind ? kind : "bar"),
        "rad" => new DocxMathRadical(DocxMathValues.Switch(p, "degHide", false)),
        "nary" => new DocxMathNary(
            DocxMathValues.Character(p, "chr", "\u222B"),
            DocxMathValues.Value(p, "limLoc") is ("undOvr" or "subSup") and var limits ? limits : null,
            DocxMathValues.Switch(p, "grow", false),
            DocxMathValues.Switch(p, "subHide", false),
            DocxMathValues.Switch(p, "supHide", false)),
        "sSub" or "sSup" or "sPre" => new DocxMathScripts(local, false),
        "sSubSup" => new DocxMathScripts(local, DocxMathValues.Switch(p, "alnScr", false)),
        "d" => new DocxMathDelimiter(
            DocxMathValues.Character(p, "begChr", "("),
            DocxMathValues.Character(p, "endChr", ")"),
            DocxMathValues.Character(p, "sepChr", "|"),
            DocxMathValues.Switch(p, "grow", true),
            DocxMathValues.Value(p, "shp") == "match"),
        "m" => Matrix(p),
        "acc" => new DocxMathAccent(DocxMathValues.Character(p, "chr", "\u0302")),
        "bar" => new DocxMathBar(DocxMathValues.Value(p, "pos") == "top"),
        "box" => new DocxMathBox(
            DocxMathValues.Switch(p, "opEmu", false),
            DocxMathValues.Switch(p, "noBreak", false),
            DocxMathValues.Switch(p, "diff", false),
            DocxMathValues.Switch(p, "aln", false),
            p?.Child(DocxSpaces.M, "brk") is not null),
        "borderBox" => new DocxMathBorderBox(
            DocxMathValues.Switch(p, "hideTop", false),
            DocxMathValues.Switch(p, "hideBot", false),
            DocxMathValues.Switch(p, "hideLeft", false),
            DocxMathValues.Switch(p, "hideRight", false),
            DocxMathValues.Switch(p, "strikeH", false),
            DocxMathValues.Switch(p, "strikeV", false),
            DocxMathValues.Switch(p, "strikeBLTR", false),
            DocxMathValues.Switch(p, "strikeTLBR", false)),
        "groupChr" => new DocxMathGroupCharacter(
            DocxMathValues.Character(p, "chr", "\u23DF"),
            DocxMathValues.Value(p, "pos") is "top" ? "top" : "bot",
            DocxMathValues.Value(p, "vertJc") is "top" ? "top" : "bot"),
        "limLow" => new DocxMathLimit(Lower: true),
        "limUpp" => new DocxMathLimit(Lower: false),
        "func" => DocxMathFunction.Instance,
        "eqArr" => new DocxMathEquationArray(
            DocxMathValues.Value(p, "baseJc") is ("top" or "bot") and var jc ? jc : "center",
            DocxMathValues.Switch(p, "maxDist", false),
            DocxMathValues.Switch(p, "objDist", false),
            Math.Clamp(DocxMathValues.Integer(p, "rSpRule", 0), 0, 4),
            Math.Max(0, DocxMathValues.Integer(p, "rSp", 0))),
        "phant" => new DocxMathPhantom(
            DocxMathValues.Switch(p, "show", true),
            DocxMathValues.Switch(p, "zeroWid", false),
            DocxMathValues.Switch(p, "zeroAsc", false),
            DocxMathValues.Switch(p, "zeroDesc", false),
            DocxMathValues.Switch(p, "transp", false)),
        _ => null,
    };

    /// <summary>What a matrix's properties (<c>m:mPr</c>) say, its columns' justifications read column by column from <c>m:mcs</c>.</summary>
    private static DocxMathMatrix Matrix(DocxElement? p)
    {
        var columns = new List<string>();
        if (p?.Child(DocxSpaces.M, "mcs") is { } spans)
            foreach (var span in spans.Elements(DocxSpaces.M, "mc"))
            {
                var properties = span.Child(DocxSpaces.M, "mcPr");
                var count = Math.Clamp(DocxMathValues.Integer(properties, "count", 1), 1, 64);
                var justification = DocxMathValues.Value(properties, "mcJc") is ("left" or "right" or "center") and var jc ? jc : "center";
                for (var at = 0; at < count; at++) columns.Add(justification);
            }

        return new DocxMathMatrix(
            DocxMathValues.Value(p, "baseJc") is ("top" or "bot") and var baseline ? baseline : "center",
            DocxMathValues.Switch(p, "plcHide", false),
            Math.Clamp(DocxMathValues.Integer(p, "rSpRule", 0), 0, 4),
            Math.Max(0, DocxMathValues.Integer(p, "rSp", 0)),
            Math.Clamp(DocxMathValues.Integer(p, "cGpRule", 0), 0, 4),
            Math.Max(0, DocxMathValues.Integer(p, "cGp", 0)),
            DocxValues.Twips(DocxMathValues.Value(p, "cSp")) ?? 0,
            columns.Count == 0 ? DocxMathColumns.None : new DocxMathColumns(columns));
    }
}
