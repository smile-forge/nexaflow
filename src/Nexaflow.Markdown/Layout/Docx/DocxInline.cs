using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>A tracked change a piece of a paragraph stands in: words put in, or taken out, by whom and when.</summary>
internal sealed record DocxTracked(bool Inserted, string? Author, string? Date);

/// <summary>
/// One thing a paragraph sets on its lines, in the order written: words, a tab, a break, a picture, a label, a mark — each with the part of
/// the document it was drawn from and the look it is set in.
/// </summary>
internal abstract record DocxInline(ContentPart? Part, DocxRunLook Look)
{
    /// <summary>Where it leads, for something inside a link — an address, or <c>#</c> and a bookmark's name.</summary>
    public string? Link { get; init; }

    /// <summary>The tracked change it stands in, or null.</summary>
    public DocxTracked? Tracked { get; init; }
}

/// <summary>
/// Words as drawn: <paramref name="Text"/>, each of its characters written from <paramref name="From"/> to <paramref name="To"/> in its
/// part — a reference to a character, or a character set by a code, standing for more than one.
/// </summary>
internal sealed record DocxWordsInline(ContentPart Part, DocxRunLook Look, string Text, int[] From, int[] To) : DocxInline(Part, Look);

/// <summary>A tab, reaching to the next stop.</summary>
internal sealed record DocxTabInline(ContentPart Part, DocxRunLook Look) : DocxInline(Part, Look);

/// <summary>
/// A tab to a place on the line whatever stops the paragraph has (<c>w:ptab</c>): <paramref name="Alignment"/> — <c>left</c>, <c>center</c> or
/// <c>right</c> — of the room between the margins, or between the paragraph's indents where it is <paramref name="WithinIndents"/>.
/// </summary>
internal sealed record DocxPositionTabInline(ContentPart Part, DocxRunLook Look, string Alignment, bool WithinIndents, string Leader) : DocxInline(Part, Look);

/// <summary>
/// Somewhere to stand where nothing is written yet: a run's text written empty — as Enter and Tab leave the caret in, set as the words before
/// it — <paramref name="At"/> characters into it, between its tags, so what is typed there is written in it.
/// </summary>
internal sealed record DocxStandInline(ContentPart Text, DocxRunLook Look, int At) : DocxInline(Text, Look);

/// <summary>A break: the line's (<c>textWrapping</c>), the page's or the column's.</summary>
internal sealed record DocxBreakInline(ContentPart Part, DocxRunLook Look, string Kind) : DocxInline(Part, Look);

/// <summary>A list item's label, and what stands between it and the item's words.</summary>
internal sealed record DocxLabelInline(DocxListLabel Label) : DocxInline(null, Label.Look);

/// <summary>Something set on a line that is no words: a picture, a shape, a chart — laid by whatever draws it, as big as it says it is.</summary>
internal sealed record DocxObjectInline(ContentPart Part, DocxRunLook Look, double Width, double Height, Func<LayoutBuilder, LayoutPoint, int> Lay)
    : DocxInline(Part, Look)
{
    /// <summary>How far it reaches below the baseline it stands on — nought for what stands wholly above it.</summary>
    public double Depth { get; init; }

    /// <summary>
    /// How a line holding it alone is set — <c>left</c>, <c>center</c> or <c>right</c> — over what the paragraph says, for something that
    /// stands on its line as it says itself, as a display formula does; null for as the paragraph says.
    /// </summary>
    public string? Justification { get; init; }
}

/// <summary>
/// Words with their reading written over them (<c>w:ruby</c>), as Japanese and Chinese write a reading: the base set on the line and the
/// reading above it, its baseline <paramref name="Raise"/> points over the base's, set across the base as <paramref name="Align"/> says. One
/// piece of a line, never broken.
/// </summary>
internal sealed record DocxRubyInline(ContentPart Part, DocxRunLook Look, IReadOnlyList<DocxWordsInline> Base, IReadOnlyList<DocxWordsInline> Over,
                                      double Raise, string Align) : DocxInline(Part, Look);

/// <summary>
/// The things a paragraph sets on its lines, gathered from its runs and from whatever holds them — a link, a tracked change, a field's
/// result, a content control — in the order they are written.
/// </summary>
internal static class DocxInlines
{
    /// <summary>
    /// What <paramref name="paragraph"/> sets on its lines, its label first where it is an item of a list — each field that shows where it is
    /// laid showing what it comes to at <paramref name="place"/>, or what Word saved for it where that is not known.
    /// </summary>
    public static List<DocxInline> Of(ContentPart paragraph, DocxParagraph node, DocxFacts facts, string part, IDocxObjects objects, DocxPlace? place)
    {
        var items = new List<DocxInline>();
        if (node.Label is { } label) items.Add(new DocxLabelInline(label));

        Gather(paragraph, new Context(facts, part, null, null, objects, place), items);
        return items;
    }

    private sealed record Context(DocxFacts Facts, string Part, string? Link, DocxTracked? Tracked, IDocxObjects Objects, DocxPlace? Place);

    private static void Gather(ContentPart holder, Context context, List<DocxInline> items)
    {
        foreach (var child in holder.Children)
        {
            switch (child.Node)
            {
                case DocxRun run:
                    Run(child, run, context, items);
                    continue;

                case DocxElement { Ignored: true }:
                    continue;

                // A choice the markup offers: what the branch taken holds, as if written here.
                case DocxElement { Space: DocxSpaces.Mc }:
                    Gather(child, context, items);
                    continue;

                case DocxElement { Space: DocxSpaces.W } element:
                    switch (element.Local)
                    {
                        case "hyperlink":
                            Gather(child, context with { Link = Address(element, context) ?? context.Link }, items);
                            continue;

                        case "ins" or "moveTo":
                            Gather(child, context with { Tracked = Tracked(element, inserted: true) }, items);
                            continue;

                        case "del" or "moveFrom":
                            Gather(child, context with { Tracked = Tracked(element, inserted: false) }, items);
                            continue;

                        case "sdt":
                            if (child.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "sdtContent" }) is { } content) Gather(content, context, items);
                            continue;

                        case "fldSimple" or "smartTag" or "customXml" or "dir" or "bdo" or "sdtContent":
                            Gather(child, context, items);
                            continue;
                    }

                    continue;

                case DocxElement other when context.Objects.Inline(child, other, null, context.Part) is { } made:
                    items.Add(made with { Link = context.Link, Tracked = context.Tracked });
                    continue;
            }
        }
    }

    private static void Run(ContentPart run, DocxRun node, Context context, List<DocxInline> items)
    {
        var look = node.Look;
        if (look.Hidden == true) return;

        // What a field is told, and its marks, are no reader's; what it shows is — worked out here, where it is worked out where it is laid.
        if (node.Field is { } use)
        {
            if (use.Role != DocxFieldRole.Result) return;

            if (use.Field.Dynamic && context.Place is { } place)
            {
                if (use.First) items.Add(Whole(run, look, place.Says(use.Field)) with { Link = context.Link, Tracked = context.Tracked });
                return;
            }

            if (use.Field.Kind == "HYPERLINK" && use.Field.Argument is { } address)
                context = context with { Link = use.Field.Switch("\\l") is { Length: > 0 } anchor ? address + "#" + anchor : address };
            else if (use.Field.Kind == "HYPERLINK" && use.Field.Switch("\\l") is { Length: > 0 } bookmark)
                context = context with { Link = "#" + bookmark };
        }

        RunContent(run, look, context, items);
    }

    /// <summary>
    /// What <paramref name="holder"/> — a run, or a choice the markup offers in it — sets on a line, in the order written: of a choice
    /// (<c>mc:AlternateContent</c>), what the branch taken holds.
    /// </summary>
    private static void RunContent(ContentPart holder, DocxRunLook look, Context context, List<DocxInline> items)
    {
        foreach (var child in holder.Children)
        {
            if (child.Node is not DocxElement { Ignored: false } element) continue;

            if (element.Space == DocxSpaces.Mc)
            {
                RunContent(child, look, context, items);
                continue;
            }

            DocxInline? made = element.Space != DocxSpaces.W ? context.Objects.Inline(child, element, look, context.Part) : element.Local switch
            {
                "t" => (DocxInline?)Words(child, element, look) ?? Stand(child, look),
                "delText" => Words(child, element, look),
                "tab" => new DocxTabInline(child, look),
                "ptab" => new DocxPositionTabInline(child, look, element.Attribute(DocxSpaces.W, "alignment") ?? "left", element.Attribute(DocxSpaces.W, "relativeTo") == "indent",
                                                    element.Attribute(DocxSpaces.W, "leader") ?? "none"),
                "br" => new DocxBreakInline(child, look, element.Attribute(DocxSpaces.W, "type") ?? "textWrapping"),
                "cr" => new DocxBreakInline(child, look, "textWrapping"),
                "noBreakHyphen" => Whole(child, look, "\u2011"),
                "softHyphen" => Whole(child, look, "\u00AD"),
                "sym" => Symbol(child, element, look),
                "ruby" => Ruby(child, look, context),
                _ => context.Objects.Inline(child, element, look, context.Part),
            };

            if (made is not null) items.Add(made with { Link = context.Link, Tracked = context.Tracked });
        }
    }

    /// <summary>Where a <c>w:t</c> written empty — an opening tag and a closing one, nothing between — is stood in; null for any other.</summary>
    private static DocxStandInline? Stand(ContentPart text, DocxRunLook look) =>
        text.Children is [{ Kind: DocxKinds.Tag } opening, { Kind: DocxKinds.Tag }]
            ? new DocxStandInline(text, look, opening.Start - text.Start + opening.Length)
            : null;

    /// <summary>
    /// A ruby's base and its reading, each the words of the runs written in it, with how far the reading is raised and how it is set across the
    /// base (<c>w:rubyPr</c>); null where it holds no base to set.
    /// </summary>
    private static DocxRubyInline? Ruby(ContentPart ruby, DocxRunLook look, Context context)
    {
        List<DocxWordsInline> Written(string local)
        {
            var made = new List<DocxInline>();
            if (ruby.Children.FirstOrDefault(part => part.Node is DocxElement { Local: var name } && name == local) is { } holder)
                foreach (var child in holder.Children)
                    if (child.Node is DocxRun { Look.Hidden: not true } run)
                        RunContent(child, run.Look, context, made);

            return [.. made.OfType<DocxWordsInline>()];
        }

        var written = Written("rubyBase");
        if (written.Count == 0) return null;

        var properties = ruby.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "rubyPr" })?.Node as DocxElement;
        var raise = DocxValues.Integer(DocxValues.Val(properties?.Child(DocxSpaces.W, "hpsRaise"))) is { } halves
            ? halves / 2.0
            : look.Size ?? DocxTypesetting.UsualSize;
        return new DocxRubyInline(ruby, look, written, Written("rt"), raise, DocxValues.Val(properties?.Child(DocxSpaces.W, "rubyAlign")) ?? "center");
    }

    /// <summary>A <c>w:t</c>'s words as drawn, each character mapped to what it was written as.</summary>
    internal static DocxWordsInline? Words(ContentPart part, DocxElement element, DocxRunLook look)
    {
        var text = new StringBuilder();
        var from = new List<int>();
        var to = new List<int>();

        foreach (var piece in part.Children)
        {
            var at = piece.Start - part.Start;
            switch (piece.Kind)
            {
                case DocxKinds.Text:
                    var written = piece.Node.Text;
                    for (var index = 0; index < written.Length; index++)
                    {
                        var c = written[index];
                        text.Append(c is '\r' or '\n' ? ' ' : c);
                        from.Add(at + index);
                        to.Add(at + index + 1);
                    }

                    break;

                case DocxKinds.Reference when DocxMarkup.Decoded(piece.Node.Text) is { } decoded:
                    foreach (var c in decoded)
                    {
                        text.Append(c);
                        from.Add(at);
                        to.Add(at + piece.Length);
                    }

                    break;

                case DocxKinds.CData:
                    var data = piece.Node.Text;
                    for (var index = 9; index < data.Length - 3; index++)
                    {
                        text.Append(data[index]);
                        from.Add(at + index);
                        to.Add(at + index + 1);
                    }

                    break;
            }
        }

        // Markup that does not keep its spaces drops those at either end.
        if (element.Attribute(DocxSpaces.Xml, "space") != "preserve")
        {
            var start = 0;
            while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
            var end = text.Length;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;

            if (start > 0 || end < text.Length)
            {
                var kept = text.ToString(start, end - start);
                return kept.Length == 0 ? null : new DocxWordsInline(part, look, kept, [.. from.Skip(start).Take(end - start)], [.. to.Skip(start).Take(end - start)]);
            }
        }

        return text.Length == 0 ? null : new DocxWordsInline(part, look, text.ToString(), [.. from], [.. to]);
    }

    /// <summary>A character drawn for an element written as one: every letter of it standing for the whole element.</summary>
    private static DocxWordsInline Whole(ContentPart part, DocxRunLook look, string drawn) =>
        new(part, look, drawn, [.. Enumerable.Repeat(0, drawn.Length)], [.. Enumerable.Repeat(part.Length, drawn.Length)]);

    /// <summary>A symbol (<c>w:sym</c>): a character of a face of its own — a Wingdings tick — set as that face sets it.</summary>
    private static DocxWordsInline? Symbol(ContentPart part, DocxElement element, DocxRunLook look)
    {
        if (element.Attribute(DocxSpaces.W, "char") is not { } written
            || !int.TryParse(written, System.Globalization.NumberStyles.HexNumber, null, out var code)) return null;

        // A symbol face's characters are written in the private area from F000, where the face itself sets them.
        var face = element.Attribute(DocxSpaces.W, "font");
        var drawn = char.ConvertFromUtf32(code);
        var fonts = face is null ? look.Fonts : new DocxFonts(face, face, face, face, null, null, null, null, null);

        return Whole(part, look with { Fonts = fonts }, drawn);
    }

    /// <summary>Where a link leads: what its relationship names, or the bookmark it goes to.</summary>
    private static string? Address(DocxElement link, Context context)
    {
        if (link.Attribute(DocxSpaces.R, "id") is { } id && context.Facts.RelationshipsOf(context.Part)[id] is { } relationship)
            return relationship.Target + (link.Attribute(DocxSpaces.W, "anchor") is { } anchor ? "#" + anchor : string.Empty);

        return link.Attribute(DocxSpaces.W, "anchor") is { } bookmark ? "#" + bookmark : null;
    }

    private static DocxTracked Tracked(DocxElement change, bool inserted) =>
        new(inserted, change.Attribute(DocxSpaces.W, "author"), change.Attribute(DocxSpaces.W, "date"));
}

/// <summary>
/// What lays the things a paragraph sets on its lines that are no words — pictures, shapes, charts, diagrams, formulas, note marks, fields'
/// results — each as big as it says it is. The builder's, handed to whatever gathers a paragraph.
/// </summary>
internal interface IDocxObjects
{
    /// <summary>What <paramref name="element"/> sets on a line, set in <paramref name="look"/> where it stands in a run; null for nothing.</summary>
    DocxInline? Inline(ContentPart part, DocxElement element, DocxRunLook? look, string inPart);
}
