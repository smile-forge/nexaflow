using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// A document read and worked over: the package it was read as, with what its parts say of the whole of it (<see cref="DocxFacts"/>) —
/// the stages' to hang, the builder's and the editing's to read (R7).
/// </summary>
internal sealed class DocxDocument : BlockNode
{
    public DocxDocument(BlockNode written, DocxFacts facts) : base(written) => Facts = facts;

    /// <summary>What the package's parts say of the whole document.</summary>
    public DocxFacts Facts { get; }

    protected override BlockNode Retyped(BlockNode shape) => new DocxDocument(shape, Facts);
}

/// <summary>
/// What a document's parts say of the whole of it, read once for the reading: which part is the document, its styles, its lists, its
/// theme, its settings, its font table, and the relationships of every part.
/// </summary>
internal sealed class DocxFacts
{
    private readonly Dictionary<string, DocxRelationships> _relationships;

    private DocxFacts(string main, Dictionary<string, DocxRelationships> relationships)
    {
        Main = main;
        _relationships = relationships;
    }

    /// <summary>The name of the document's main part.</summary>
    public string Main { get; }

    public DocxStyles Styles { get; private init; } = DocxStyles.None;

    public DocxNumbering Numbering { get; private init; } = DocxNumbering.None;

    public DocxTheme Theme { get; private init; } = DocxTheme.Office;

    public DocxSettings Settings { get; private init; } = DocxSettings.Usual;

    /// <summary>What the font table says of the faces the document names.</summary>
    public DocxFontTable Fonts { get; private init; } = DocxFontTable.None;

    /// <summary>The relationships of the part named <paramref name="part"/> — none where it has none.</summary>
    public DocxRelationships RelationshipsOf(string part) =>
        _relationships.TryGetValue(part, out var relationships) ? relationships : Empty;

    private static readonly DocxRelationships Empty = new();

    /// <summary>The part the main document's relationship of <paramref name="kind"/> leads to — its styles, its numbering — or null.</summary>
    public string? Related(string kind) =>
        RelationshipsOf(Main).All.FirstOrDefault(relationship => !relationship.External && relationship.Kind == kind)?.Target;

    /// <summary>What <paramref name="package"/>, its elements named (<see cref="DocxNaming"/>), says of the whole document.</summary>
    public static DocxFacts Of(ContentNode package)
    {
        var main = DocxParts.MainDocument(package);

        var relationships = new Dictionary<string, DocxRelationships>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in package.Children)
        {
            if (DocxParts.NameOf(part) is not { } name || !name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;

            var folder = name[..name.LastIndexOf("/_rels/", StringComparison.OrdinalIgnoreCase)];
            var source = folder + "/" + name[(name.LastIndexOf('/') + 1)..^".rels".Length];
            relationships[source] = DocxRelationships.Of(package, source);
        }

        var facts = new DocxFacts(main, relationships);
        var styles = DocxStyles.Of(DocxParts.Root(DocxParts.Find(package, facts.Related("styles"))));

        return new DocxFacts(main, relationships)
        {
            Styles = styles,
            Numbering = DocxNumbering.Of(DocxParts.Root(DocxParts.Find(package, facts.Related("numbering"))), styles),
            Theme = DocxTheme.Of(DocxParts.Root(DocxParts.Find(package, facts.Related("theme")))),
            Settings = DocxSettings.Of(DocxParts.Root(DocxParts.Find(package, facts.Related("settings")))),
            Fonts = DocxFontTable.Of(DocxParts.Root(DocxParts.Find(package, facts.Related("fontTable")))),
        };
    }
}

/// <summary>What a document's settings part (<c>w:settings</c>) says that changes how it is drawn.</summary>
internal sealed record DocxSettings
{
    public static DocxSettings Usual { get; } = new();

    /// <summary>How far apart the tab stops a paragraph does not set are, in points.</summary>
    public double DefaultTab { get; init; } = 36;

    /// <summary>Whether even pages have headers and footers of their own.</summary>
    public bool EvenAndOddHeaders { get; init; }

    /// <summary>Whether facing pages mirror their inside and outside margins.</summary>
    public bool MirrorMargins { get; init; }

    public bool GutterAtTop { get; init; }

    /// <summary>Whether the document's background is drawn — what Word draws only where its settings say so.</summary>
    public bool DisplayBackground { get; init; }

    /// <summary>How footnotes and endnotes are numbered: in what, from what, and where endnotes are placed.</summary>
    public string FootnoteFormat { get; init; } = "decimal";
    public int FootnoteStart { get; init; } = 1;
    public string FootnoteRestart { get; init; } = "continuous";
    public string EndnoteFormat { get; init; } = "lowerRoman";
    public int EndnoteStart { get; init; } = 1;
    public string EndnotePlace { get; init; } = "docEnd";

    /// <summary>Whether changes are being tracked — what an edit is written as, where they are.</summary>
    public bool TrackRevisions { get; init; }

    /// <summary>
    /// Which version of Word the document asks to be laid out as: 15 for Word 2013 and later, 14 for Word 2010. A document that does not say
    /// is laid out as Word 2007 lays it, 12.
    /// </summary>
    public int CompatibilityMode { get; init; } = 12;

    /// <summary>
    /// Whether the space after a paragraph and the space before the next both stand between them, rather than the larger of the two
    /// (<c>w:doNotUseHTMLParagraphAutoSpacing</c>).
    /// </summary>
    public bool AddsParagraphSpacing { get; init; }

    /// <summary>Whether Word hyphenates words where a line ends inside them (<c>w:autoHyphenation</c>).</summary>
    public bool AutoHyphenation { get; init; }

    /// <summary>How much room a line may leave empty at its end before the word after it is hyphenated, in points (<c>w:hyphenationZone</c>).</summary>
    public double HyphenationZone { get; init; } = 18;

    /// <summary>How many lines in a row may end in a hyphen — none fewer than any (<c>w:consecutiveHyphenLimit</c>).</summary>
    public int ConsecutiveHyphenLimit { get; init; }

    /// <summary>Whether a word written all in capitals is left whole (<c>w:doNotHyphenateCaps</c>).</summary>
    public bool DoNotHyphenateCaps { get; init; }

    /// <summary>The language the document is written in where a run names none (<c>w:themeFontLang</c>).</summary>
    public string? ThemeLanguage { get; init; }

    /// <summary>The scheme's colour each of WordprocessingML's names stands for, where the document maps them other than the usual way.</summary>
    public IReadOnlyDictionary<string, string> ColorMapping { get; init; } = new Dictionary<string, string>();

    public static DocxSettings Of(DocxElement? settings)
    {
        if (settings is null) return Usual;

        var read = Usual;
        foreach (var setting in settings.Elements())
        {
            if (setting.Space != DocxSpaces.W) continue;

            switch (setting.Local)
            {
                case "defaultTabStop": read = read with { DefaultTab = DocxValues.Twips(DocxValues.Val(setting)) is > 0 and var tab ? tab : 36 }; break;
                case "evenAndOddHeaders": read = read with { EvenAndOddHeaders = DocxValues.Switch(setting) == true }; break;
                case "mirrorMargins": read = read with { MirrorMargins = DocxValues.Switch(setting) == true }; break;
                case "gutterAtTop": read = read with { GutterAtTop = DocxValues.Switch(setting) == true }; break;
                case "displayBackgroundShape": read = read with { DisplayBackground = DocxValues.Switch(setting) == true }; break;
                case "trackRevisions": read = read with { TrackRevisions = DocxValues.Switch(setting) == true }; break;
                case "autoHyphenation": read = read with { AutoHyphenation = DocxValues.Switch(setting) == true }; break;
                case "hyphenationZone": read = read with { HyphenationZone = DocxValues.Twips(DocxValues.Val(setting)) is >= 0 and var zone ? zone : read.HyphenationZone }; break;
                case "consecutiveHyphenLimit": read = read with { ConsecutiveHyphenLimit = Math.Max(0, DocxValues.Integer(DocxValues.Val(setting)) ?? 0) }; break;
                case "doNotHyphenateCaps": read = read with { DoNotHyphenateCaps = DocxValues.Switch(setting) == true }; break;
                case "themeFontLang": read = read with { ThemeLanguage = DocxValues.Val(setting) }; break;

                case "footnotePr":
                    read = read with
                    {
                        FootnoteFormat = DocxValues.Val(setting.Child(DocxSpaces.W, "numFmt")) ?? read.FootnoteFormat,
                        FootnoteStart = DocxValues.Integer(DocxValues.Val(setting.Child(DocxSpaces.W, "numStart"))) ?? read.FootnoteStart,
                        FootnoteRestart = DocxValues.Val(setting.Child(DocxSpaces.W, "numRestart")) ?? read.FootnoteRestart,
                    };
                    break;

                case "endnotePr":
                    read = read with
                    {
                        EndnoteFormat = DocxValues.Val(setting.Child(DocxSpaces.W, "numFmt")) ?? read.EndnoteFormat,
                        EndnoteStart = DocxValues.Integer(DocxValues.Val(setting.Child(DocxSpaces.W, "numStart"))) ?? read.EndnoteStart,
                        EndnotePlace = DocxValues.Val(setting.Child(DocxSpaces.W, "pos")) ?? read.EndnotePlace,
                    };
                    break;

                case "compat":
                    read = read with { AddsParagraphSpacing = DocxValues.Switch(setting.Child(DocxSpaces.W, "doNotUseHTMLParagraphAutoSpacing")) == true };

                    foreach (var compat in setting.Elements(DocxSpaces.W, "compatSetting"))
                        if (compat.Attribute(DocxSpaces.W, "name") == "compatibilityMode" && DocxValues.Integer(compat.Attribute(DocxSpaces.W, "val")) is { } mode)
                            read = read with { CompatibilityMode = mode };
                    break;

                case "clrSchemeMapping":
                    read = read with
                    {
                        ColorMapping = setting.Attributes.Where(attribute => attribute.Space == DocxSpaces.W)
                                              .ToDictionary(attribute => attribute.Local, attribute => attribute.Value, StringComparer.Ordinal),
                    };
                    break;
            }
        }

        return read;
    }
}

/// <summary>
/// The second of a document's stages: what its parts say of the whole of it (<see cref="DocxFacts"/>) read once and held by the root, which
/// becomes the document's own (<see cref="DocxDocument"/>).
/// </summary>
internal sealed class DocxReadPackage(StageMemory? memory = null) : IAstStage
{
    public static DocxReadPackage Instance { get; } = new();

    public string Name => "docx:package";

    public ContentNode Run(ContentNode tree) => tree switch
    {
        DocxDocument => tree,
        BlockNode package => new DocxDocument(package, this.Facts(package)),
        _ => tree,
    };

    /// <summary>The package as a document, told what changed in it: the same parts where they stood, so the same change — while the facts its other parts say are the very facts they said.</summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change) => memory is null
        ? new StagedTree(this.Run(tree), null)
        : memory.Staged(typeof(DocxReadPackage), tree, change, this.Run, (_, made) =>
            this.Run(tree) is DocxDocument now && made is DocxDocument before && ReferenceEquals(now.Facts, before.Facts) ? new StagedTree(now, change!.From(made)) : null);

    /// <summary>
    /// What <paramref name="package"/>'s parts say of the whole of it — kept for the document, and found again while every part but the main
    /// document, which none of it is read from, is the part it was: a package of the main document alone says the same of it whatever it holds.
    /// </summary>
    private DocxFacts Facts(BlockNode package)
    {
        if (memory is null || package.Children.Count == 0) return DocxFacts.Of(package);

        var main = DocxParts.MainDocument(package);
        var others = package.Children.Where(part => !string.Equals(DocxParts.NameOf(part), main, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (memory.Recalled<FactsAs>(typeof(DocxReadPackage)) is { } kept && kept.Parts.SequenceEqual(others, ReferenceEqualityComparer.Instance))
            return kept.Facts;

        var facts = DocxFacts.Of(package);
        memory.Keep(typeof(DocxReadPackage), new FactsAs(others, facts));
        return facts;
    }

    /// <summary>What a package's parts said of the whole of it, and the parts it was read from.</summary>
    private sealed record FactsAs(ContentNode[] Parts, DocxFacts Facts);
}
