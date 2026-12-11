using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// Words and formatting as a reader means them, spelled as WordprocessingML writes them — what is typed into a document, pasted into it or
/// set on it. The parser's write half: nothing else composes the document's markup.
///
/// <para>
/// <strong>Words go in a <c>w:t</c></strong>, the three characters markup gives a meaning written as references to them; a tab is a
/// <c>w:tab</c> and a line broken inside a paragraph a <c>w:br</c>, each between two <c>w:t</c>s of the run, the second keeping its spaces
/// (<c>xml:space="preserve"</c>). A run of words is <c>w:r</c> round them, set as the properties written into it.
/// </para>
/// <para>
/// <strong>Properties are written in the order the schema gives them</strong> (ISO/IEC 29500-1 17.3.2.28 and 17.3.1.26): a property
/// changed takes the place of the one written, one added goes where the order puts it, and every property written that is not changed stays
/// exactly as it was written.
/// </para>
/// </summary>
public sealed class DocxSpelling : ITranspile
{
    private DocxSpelling()
    {
    }

    /// <summary>What words carry for a line broken inside a paragraph (U+2028, the line separator), where a line feed ends the paragraph.</summary>
    public const char LineBreak = '\u2028';

    /// <summary>The order a run's properties (<c>w:rPr</c>) are written in.</summary>
    internal static readonly string[] RunOrder =
    [
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint", "noProof",
        "snapToGrid", "vanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect", "bdr", "shd",
        "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath",
    ];

    /// <summary>The order a paragraph's properties (<c>w:pPr</c>) are written in.</summary>
    internal static readonly string[] ParagraphOrder =
    [
        "pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr", "widowControl", "numPr", "suppressLineNumbers", "pBdr", "shd", "tabs",
        "suppressAutoHyphens", "kinsoku", "wordWrap", "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN", "bidi", "adjustRightInd",
        "snapToGrid", "spacing", "ind", "contextualSpacing", "mirrorIndents", "suppressOverlap", "jc", "textDirection", "textAlignment",
        "textboxTightWrap", "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange",
    ];

    /// <summary>Words as the reader means them, written where a change puts them — inside the words of a run, the only place words are written.</summary>
    public static ContentChange? Rewrite(ContentChange change) =>
        Transpiles.Spelling(change, static (part, words) => part.Kind is DocxKinds.Text ? Words(words, "w") : null);

    /// <summary>
    /// <paramref name="words"/> as they are written inside a run's <c>w:t</c>: escaped; a tab and a line break each closing the <c>w:t</c>,
    /// written as its element, and opening another that keeps its spaces. Characters markup cannot hold at all are left out.
    /// </summary>
    public static string Words(string words, string prefix)
    {
        var spelled = new StringBuilder(words.Length + 16);
        var at = 0;
        for (var index = 0; index < words.Length; index++)
        {
            var element = words[index] switch
            {
                '\t' => "tab",
                LineBreak or '\v' => "br",
                _ => null,
            };

            if (element is null) continue;

            spelled.Append(DocxMarkup.Escaped(words[at..index]));
            spelled.Append($"</{prefix}:t><{prefix}:{element}/><{prefix}:t xml:space=\"preserve\">");
            at = index + 1;
        }

        spelled.Append(DocxMarkup.Escaped(words[at..]));
        return spelled.ToString();
    }

    /// <summary>A run (<c>w:r</c>) of <paramref name="words"/>, set as <paramref name="properties"/> — a <c>w:rPr</c>'s markup, or none.</summary>
    public static string Run(string words, string? properties, string prefix) =>
        $"<{prefix}:r>{properties}<{prefix}:t xml:space=\"preserve\">{Words(words, prefix)}</{prefix}:t></{prefix}:r>";

    /// <summary>
    /// The markup a <c>w:rPr</c> or <c>w:pPr</c> comes to with <paramref name="changes"/> made to it — each property by its name, to the
    /// markup written for it, or to nothing to take it out — its other properties as written, and in <paramref name="order"/>. Null where it
    /// comes to no properties at all.
    /// </summary>
    internal static string? Properties(ContentPart? written, string container, string prefix, IReadOnlyList<string> order,
                                       IReadOnlyDictionary<string, string?> changes)
    {
        var kept = new List<(string Local, string Markup)>();
        string open = $"<{prefix}:{container}>";

        if (written is not null)
        {
            foreach (var child in written.Children)
            {
                if (child.Role == Roles.Open && child.Kind == DocxKinds.Tag) { open = child.Node.Text.EndsWith("/>", StringComparison.Ordinal) ? $"<{prefix}:{container}>" : child.Node.Text; continue; }
                if (child.Role == Roles.Close || child.Derived) continue;
                if (child.Node is not DocxElement { Space: DocxSpaces.W } property) continue;
                if (changes.ContainsKey(property.Local)) continue;

                kept.Add((property.Local, child.Print()));
            }
        }

        foreach (var (local, markup) in changes)
            if (markup is not null) kept.Add((local, markup));

        if (kept.Count == 0) return null;

        int Rank(string local)
        {
            var rank = Array.IndexOf(order is string[] array ? array : [.. order], local);
            return rank < 0 ? order.Count : rank;
        }

        var spelled = new StringBuilder(open);
        foreach (var (_, markup) in kept.Select((property, index) => (property, index)).OrderBy(pair => Rank(pair.property.Local)).ThenBy(pair => pair.index).Select(pair => pair.property))
            spelled.Append(markup);

        return spelled.Append($"</{prefix}:{container}>").ToString();
    }

    /// <summary>A property written as one element with its value — <c>&lt;w:jc w:val="center"/&gt;</c> — or as a switch, with none.</summary>
    public static string Property(string prefix, string local, string? value = null, IReadOnlyList<(string Name, string Value)>? attributes = null)
    {
        var spelled = new StringBuilder($"<{prefix}:{local}");
        if (value is not null) spelled.Append($" {prefix}:val=\"{DocxMarkup.Escaped(value, inValue: true)}\"");
        foreach (var (name, said) in attributes ?? []) spelled.Append($" {prefix}:{name}=\"{DocxMarkup.Escaped(said, inValue: true)}\"");

        return spelled.Append("/>").ToString();
    }

    /// <summary>The prefix the tag of <paramref name="element"/> writes its name with — <c>w</c> in <c>&lt;w:p&gt;</c> — or <c>w</c> where it writes none.</summary>
    public static string Prefix(ContentPart element)
    {
        var tag = element.Children.FirstOrDefault(child => child.Kind == DocxKinds.Tag)?.Node.Text ?? "<w:";
        var name = DocxMarkup.NameOf(tag);
        var colon = name.IndexOf(':');
        return colon > 0 ? name[..colon] : "w";
    }
}
