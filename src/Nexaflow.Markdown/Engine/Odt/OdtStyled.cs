using System.Globalization;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Export;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;
using Nexaflow.Markdown.Prose;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Engine.Odt;

/// <summary>A style an edit sets words in: the prefix the document writes its text namespace with, its name, and the write adding it where it was not there.</summary>
internal sealed record OdtStyledAs(string Prefix, string Name, ContentWrite? Added);

/// <summary>
/// The automatic styles of a document's content part, as an edit adds to them: one saying exactly what an edit sets is used where it is there,
/// and otherwise added — named so no other style is named the same, written with the prefixes the document binds — before the end of the
/// content part's automatic styles, which are made where it has none.
/// </summary>
internal sealed class OdtAutomatic
{
    private readonly ContentPart? _content;
    private readonly ContentPart? _styles;
    private readonly Dictionary<string, string> _prefixes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly List<(string Family, string Key, string Name)> _known = [];
    private readonly StringBuilder _added = new();

    public OdtAutomatic(ContentPart root)
    {
        foreach (var part in root.Children)
        {
            if (part.Node is not OdtElementNode element) continue;

            // Only where styles are declared: every name any style of the document goes by.
            foreach (var declared in part.Children)
                if (declared.Node is OdtElementNode holder && (holder.Is(Office.Styles) || holder.Is(Office.AutomaticStyles) || holder.Is(Office.MasterStyles)))
                    foreach (var style in declared.Children)
                        if (style.Node is OdtElementNode named && named[Style.Name] is { } name) _taken.Add(name);

            if (element.Is(Office.DocumentContent) || element.Is(Office.Document)) _content = part;
        }

        if (_content is null) return;

        // Which prefix the content part binds each namespace to, as its root tag writes it.
        if (OdtDrawn.Tags(_content).Open is { } open)
            foreach (var attribute in open.Children.Where(child => child.Kind == OdtKinds.Attribute))
                if (attribute.Children.FirstOrDefault(child => child.Kind == OdtKinds.Name)?.Text is { } said && said.StartsWith("xmlns:", StringComparison.Ordinal))
                    _prefixes.TryAdd(ResolveNames.Read(attribute.Node.Part(Roles.Body)), said[6..]);

        _styles = _content.Children.FirstOrDefault(child => child.Node is OdtElementNode element && element.Is(Office.AutomaticStyles));

        // What the automatic styles already say, so a style saying the same is used rather than another added.
        if (_styles is not null)
            foreach (var style in _styles.Children.Select(child => child.Node).OfType<OdtElementNode>())
                if (style.Is(Style.StyleElement) && style[Style.Name] is { } name && style[Style.Family] is { } family && style[Style.ParentStyleName] is null)
                    _known.Add((family, Key(style), name));
    }

    /// <summary>Whether there is a content part to add styles to.</summary>
    public bool Writable => _content is not null;

    /// <summary>The prefix the document binds <paramref name="space"/> to, or the one the specification writes.</summary>
    public string Prefix(string space) => _prefixes.TryGetValue(space, out var prefix) ? prefix : OdtNames.Prefix(space) ?? "text";

    /// <summary>
    /// The automatic style of <paramref name="family"/> saying exactly <paramref name="properties"/> — each <c>fo:font-weight</c>, written
    /// with the specification's prefix — in a <paramref name="propertiesElement"/>, over <paramref name="parent"/> where one is named: the one
    /// there, or one added.
    /// </summary>
    public string Ensure(string family, string propertiesElement, IReadOnlyList<(string Name, string Value)> properties, string called, string? parent = null,
                         string? more = null)
    {
        var key = string.Join('|', properties.OrderBy(pair => pair.Name, StringComparer.Ordinal).Select(pair => pair.Name + "=" + pair.Value))
                  + "|" + parent + "|" + more;

        foreach (var (knownFamily, knownKey, knownName) in _known)
            if (knownFamily == family && knownKey == key) return knownName;

        var name = Unused("Nf" + called);
        var style = Prefix(StyleSpace);

        _added.Append('<').Append(style).Append(":style ").Append(style).Append(":name=\"").Append(OdtSpelling.Attribute(name)).Append("\" ")
              .Append(style).Append(":family=\"").Append(family).Append('"');
        if (parent is not null) _added.Append(' ').Append(style).Append(":parent-style-name=\"").Append(OdtSpelling.Attribute(parent)).Append('"');
        _added.Append("><").Append(style).Append(':').Append(propertiesElement);

        foreach (var (qualified, value) in properties) _added.Append(' ').Append(Written(qualified)).Append("=\"").Append(OdtSpelling.Attribute(value)).Append('"');

        _added.Append("/>").Append(more).Append("</").Append(style).Append(":style>");

        _known.Add((family, key, name));
        return name;
    }

    /// <summary>A list style of the document's own, bulleted or numbered, its levels each further in — the one there, or one added.</summary>
    public string List(bool numbered)
    {
        var key = numbered ? "list:numbered" : "list:bulleted";
        foreach (var (family, knownKey, knownName) in _known)
            if (family == "list" && knownKey == key) return knownName;

        var name = Unused(numbered ? "NfNumbered" : "NfBulleted");
        var (text, style, fo) = (Prefix(TextSpace), Prefix(StyleSpace), Prefix(FoSpace));

        _added.Append('<').Append(text).Append(":list-style ").Append(style).Append(":name=\"").Append(name).Append("\">");

        for (var level = 1; level <= 10; level++)
        {
            var indent = (0.635 * level).ToString("0.###", CultureInfo.InvariantCulture);
            var kind = numbered ? "list-level-style-number" : "list-level-style-bullet";

            _added.Append('<').Append(text).Append(':').Append(kind).Append(' ').Append(text).Append(":level=\"").Append(level).Append('"');
            if (numbered) _added.Append(' ').Append(style).Append(":num-suffix=\".\" ").Append(style).Append(":num-format=\"").Append(level % 3 == 2 ? "a" : level % 3 == 0 ? "i" : "1").Append('"');
            else _added.Append(' ').Append(text).Append(":bullet-char=\"").Append(level % 2 == 1 ? "•" : "◦").Append('"');

            _added.Append("><").Append(style).Append(":list-level-properties ").Append(text).Append(":list-level-position-and-space-mode=\"label-alignment\"><")
                  .Append(style).Append(":list-level-label-alignment ").Append(text).Append(":label-followed-by=\"listtab\" ")
                  .Append(text).Append(":list-tab-stop-position=\"").Append(indent).Append("cm\" ")
                  .Append(fo).Append(":text-indent=\"-0.635cm\" ").Append(fo).Append(":margin-left=\"").Append(indent).Append("cm\"/></")
                  .Append(style).Append(":list-level-properties></").Append(text).Append(':').Append(kind).Append('>');
        }

        _added.Append("</").Append(text).Append(":list-style>");

        _known.Add(("list", key, name));
        return name;
    }

    /// <summary>The write adding every style added, or null where none was.</summary>
    public ContentWrite? Write()
    {
        if (_added.Length == 0 || _content is null) return null;

        var office = Prefix(OfficeSpace);

        if (_styles is { } styles)
        {
            var (open, close) = OdtDrawn.Tags(styles);

            if (close is not null) return new ContentWrite(close.Start, 0, _added.ToString());

            // Written as one tag closing itself: made into a pair holding what was added.
            return new ContentWrite(styles.Start, styles.Length, $"<{office}:automatic-styles>{_added}</{office}:automatic-styles>");
        }

        // None at all: made, after the fonts the part declares, or else first in it.
        var fonts = _content.Children.FirstOrDefault(child => child.Node is OdtElementNode element && element.Is(Office.FontFaceDecls));
        var at = fonts?.End ?? OdtDrawn.Tags(_content).Open?.End ?? _content.Start;

        return new ContentWrite(at, 0, $"<{office}:automatic-styles>{_added}</{office}:automatic-styles>");
    }

    /// <summary>A name no style of the document has, from <paramref name="wanted"/>.</summary>
    private string Unused(string wanted)
    {
        var name = wanted;
        for (var n = 1; !_taken.Add(name); n++) name = wanted + n.ToString(CultureInfo.InvariantCulture);

        return name;
    }

    /// <summary>A name written with the specification's prefix, written with the document's.</summary>
    private string Written(string qualified)
    {
        var colon = qualified.IndexOf(':');
        var space = qualified[..colon] switch
        {
            "fo" => FoSpace,
            "style" => StyleSpace,
            "text" => TextSpace,
            "svg" => SvgSpace,
            _ => null,
        };

        return space is null ? qualified : Prefix(space) + qualified[colon..];
    }

    /// <summary>What a style says in its properties, keyed as <see cref="Ensure"/> keys what it is asked for.</summary>
    private static string Key(OdtElementNode style)
    {
        var said = new List<string>();
        string? more = null;

        foreach (var properties in style.Elements)
        {
            if (properties.Name.Local.EndsWith("-properties", StringComparison.Ordinal))
            {
                foreach (var (name, value) in properties.Attributes) said.Add(name + "=" + value);
                if (properties.Elements.Any()) more = "nested";
            }
        }

        return string.Join('|', said.OrderBy(pair => pair, StringComparer.Ordinal)) + "|" + style[Style.ParentStyleName] + "|" + more;
    }
}

/// <summary>Where an edit's setting of Ctrl+B or Ctrl+I is found or made among a document's automatic styles.</summary>
internal static class OdtStyled
{
    /// <summary>The automatic text style saying <paramref name="setting"/> — or, <paramref name="unset"/>, saying it is not — found or added.</summary>
    public static OdtStyledAs? Ensure(ContentPart root, OdtSetting setting, bool unset)
    {
        var styles = new OdtAutomatic(root);
        if (!styles.Writable) return null;

        var name = styles.Ensure("text", "text-properties", unset ? setting.Unset : setting.Set, unset ? "Not" + setting.Called : setting.Called);
        return new OdtStyledAs(styles.Prefix(TextSpace), name, styles.Write());
    }
}

/// <summary>
/// What was pasted with its look, written as an OpenDocument writes it where it lands: its first paragraph's words in the paragraph the caret
/// is in, every block after it a paragraph, heading, list or table of the document's own between the two halves of that paragraph, and the
/// last paragraph's words carrying on into its second half — each look an automatic style, added once.
/// </summary>
internal sealed class OdtFragment
{
    private readonly OdtAutomatic _styles;
    private readonly string _text;
    private readonly string _table;
    private readonly string _xlink;
    private readonly string? _paragraphStyle;
    private readonly bool _tablesHere;

    private OdtFragment(OdtAutomatic styles, string? paragraphStyle, bool tablesHere)
    {
        _styles = styles;
        _text = styles.Prefix(TextSpace);
        _table = styles.Prefix(TableSpace);
        _xlink = styles.Prefix(XlinkSpace);
        _paragraphStyle = paragraphStyle;
        _tablesHere = tablesHere;
    }

    /// <summary>What it is written as: the words at the caret, and the write adding the styles it uses.</summary>
    public sealed record Written(string Words, IReadOnlyList<ContentWrite> Styles);

    /// <summary><paramref name="shown"/> written at <paramref name="at"/>, or null where the caret stands in no paragraph.</summary>
    public static Written? Of(ContentPart root, int at, ExportDocument shown)
    {
        var path = OdtDrawn.Path(root, at);
        var index = path.FindLastIndex(OdtDrawn.IsParagraph);
        if (index < 0) return null;

        var styles = new OdtAutomatic(root);
        if (!styles.Writable) return null;

        var paragraph = (OdtElementNode)path[index].Node;
        var holder = index > 0 ? path[index - 1].Node as OdtElementNode : null;
        var tablesHere = holder is null || !(holder.Is(Text.ListItem) || holder.Is(Text.ListHeader));

        var fragment = new OdtFragment(styles, paragraph[Text.StyleName], tablesHere);
        var words = fragment.Blocks(shown.Blocks, path, index);
        var added = styles.Write();

        return new Written(words, added is { } write ? [write] : []);
    }

    private string Blocks(IReadOnlyList<ExportBlock> blocks, List<ContentPart> path, int index)
    {
        var written = new StringBuilder();
        var inline = blocks.Select(Inline).ToList();

        if (blocks.Count == 1 && inline[0] is { } only) return Words(only, afterSpace: false);

        var first = 0;
        if (inline[0] is { } lead)
        {
            written.Append(Words(lead, afterSpace: false));
            first = 1;
        }

        var last = blocks.Count - 1;
        var trailing = last >= first && inline[last] is not null ? last : -1;

        // The paragraph at the caret closed after the first block's words, and opened again before the last's.
        for (var at = path.Count - 1; at >= index; at--) written.Append(OdtDrawn.Tags(path[at]).Close?.Print());

        for (var at = first; at < blocks.Count; at++)
            if (at != trailing) Block(blocks[at], written, depth: 1);

        for (var at = index; at < path.Count; at++) written.Append(OdtDrawn.Tags(path[at]).Open?.Print());

        if (trailing >= 0) written.Append(Words(inline[trailing]!, afterSpace: false));

        return written.ToString();
    }

    /// <summary>The words of a block that is a paragraph's words, or null for one that is more.</summary>
    private static IReadOnlyList<ExportInline>? Inline(ExportBlock block) => block switch
    {
        ExportParagraph paragraph => paragraph.Words,
        ExportWords words => words.Words,
        ExportTerm term => term.Words,
        ExportCaption caption => caption.Words,
        _ => null,
    };

    private void Block(ExportBlock block, StringBuilder written, int depth)
    {
        switch (block)
        {
            case ExportHeading heading:
                var rank = Math.Clamp(heading.Rank, 1, 10);
                written.Append('<').Append(_text).Append(":h ").Append(_text).Append(":outline-level=\"").Append(rank).Append('"');
                Styled(written);
                written.Append('>').Append(Words(heading.Words, false)).Append("</").Append(_text).Append(":h>");
                return;

            case ExportList list:
                var numbered = list.Counting is not null;
                written.Append('<').Append(_text).Append(":list ").Append(_text).Append(":style-name=\"").Append(_styles.List(numbered)).Append("\">");
                foreach (var item in list.Items)
                {
                    written.Append('<').Append(_text).Append(":list-item>");
                    if (item.Blocks.Count == 0) Paragraph(written, []);
                    foreach (var held in item.Blocks)
                        if (held is ExportTable && depth > 0) Flattened(held, written);
                        else Block(held, written, depth + 1);
                    written.Append("</").Append(_text).Append(":list-item>");
                }

                written.Append("</").Append(_text).Append(":list>");
                return;

            case ExportTable table when _tablesHere && depth == 1:
                Tabled(table, written);
                return;

            case ExportTable:
                Flattened(block, written);
                return;

            case ExportCode code:
                var mono = _styles.Ensure("text", "text-properties", [("style:font-name", "Liberation Mono"), ("fo:font-family", "'Liberation Mono', monospace")], "Code");
                foreach (var line in code.Text.Replace("\r", string.Empty, StringComparison.Ordinal).TrimEnd('\n').Split('\n'))
                {
                    written.Append('<').Append(_text).Append(":p");
                    Styled(written);
                    written.Append("><").Append(_text).Append(":span ").Append(_text).Append(":style-name=\"").Append(mono).Append("\">")
                           .Append(Words([new ExportText(line)], false)).Append("</").Append(_text).Append(":span></").Append(_text).Append(":p>");
                }

                return;

            case ExportPageBreak:
                var broken = _styles.Ensure("paragraph", "paragraph-properties", [("fo:break-before", "page")], "PageBreak", _paragraphStyle);
                written.Append('<').Append(_text).Append(":p ").Append(_text).Append(":style-name=\"").Append(OdtSpelling.Attribute(broken)).Append("\"/>");
                return;

            case ExportQuote quote: foreach (var held in quote.Blocks) Block(held, written, depth); return;
            case ExportFigure figure: foreach (var held in figure.Blocks) Block(held, written, depth); return;
            case ExportFooter footer: foreach (var held in footer.Blocks) Block(held, written, depth); return;
            case ExportDefinitions definitions: foreach (var held in definitions.Entries) Block(held, written, depth); return;
            case ExportDescription description: foreach (var held in description.Blocks) Block(held, written, depth); return;
            case ExportRule: Paragraph(written, []); return;
            case ExportMarkup markup: Paragraph(written, [new ExportText(markup.Text)]); return;
            case ExportDrawn drawn: Paragraph(written, [new ExportText(drawn.Drawing.Source)]); return;
        }

        if (Inline(block) is { } words) Paragraph(written, words);
    }

    private void Paragraph(StringBuilder written, IReadOnlyList<ExportInline> words)
    {
        written.Append('<').Append(_text).Append(":p");
        Styled(written);
        written.Append('>').Append(Words(words, false)).Append("</").Append(_text).Append(":p>");
    }

    private void Styled(StringBuilder written)
    {
        if (_paragraphStyle is not null) written.Append(' ').Append(_text).Append(":style-name=\"").Append(OdtSpelling.Attribute(_paragraphStyle)).Append('"');
    }

    /// <summary>A table where tables may stand: its columns, its heading rows repeated, every cell's blocks, a cell spanning others and those it covers.</summary>
    private void Tabled(ExportTable table, StringBuilder written)
    {
        written.Append('<').Append(_table).Append(":table><").Append(_table).Append(":table-column ").Append(_table)
               .Append(":number-columns-repeated=\"").Append(Math.Max(table.Columns, 1)).Append("\"/>");

        var heading = table.Rows.TakeWhile(row => row.Head).ToList();
        if (heading.Count > 0)
        {
            written.Append('<').Append(_table).Append(":table-header-rows>");
            foreach (var row in heading) Row(row, written);
            written.Append("</").Append(_table).Append(":table-header-rows>");
        }

        foreach (var row in table.Rows.Skip(heading.Count)) Row(row, written);

        written.Append("</").Append(_table).Append(":table>");
    }

    private void Row(ExportRow row, StringBuilder written)
    {
        written.Append('<').Append(_table).Append(":table-row>");

        foreach (var cell in row.Cells)
        {
            written.Append('<').Append(_table).Append(":table-cell");
            if (cell.Across > 1) written.Append(' ').Append(_table).Append(":number-columns-spanned=\"").Append(cell.Across).Append('"');
            if (cell.Down > 1) written.Append(' ').Append(_table).Append(":number-rows-spanned=\"").Append(cell.Down).Append('"');
            written.Append('>');

            if (cell.Blocks.Count == 0) Paragraph(written, []);
            foreach (var held in cell.Blocks) Block(held, written, depth: 2);

            written.Append("</").Append(_table).Append(":table-cell>");
            for (var covered = 1; covered < cell.Across; covered++) written.Append('<').Append(_table).Append(":covered-table-cell/>");
        }

        for (var covered = 0; covered < row.Covered; covered++) written.Append('<').Append(_table).Append(":covered-table-cell/>");

        written.Append("</").Append(_table).Append(":table-row>");
    }

    /// <summary>A table where none may stand — in a list's item — as a paragraph a row, its cells a tab apart.</summary>
    private void Flattened(ExportBlock block, StringBuilder written)
    {
        if (block is not ExportTable table) return;

        foreach (var row in table.Rows)
        {
            var words = new List<ExportInline>();
            foreach (var cell in row.Cells)
            {
                if (words.Count > 0) words.Add(new ExportTab());
                foreach (var held in cell.Blocks)
                    if (Inline(held) is { } inline) words.AddRange(inline);
            }

            Paragraph(written, words);
        }
    }

    // ── Words ───────────────────────────────────────────────────────────────

    /// <summary>Words, each look in a span of the automatic style saying it, each link a link, spelled as a paragraph spells them.</summary>
    private string Words(IReadOnlyList<ExportInline> words, bool afterSpace)
    {
        var written = new StringBuilder();
        var state = afterSpace;
        Inlines(words, [], written, ref state);

        return written.ToString();
    }

    private void Inlines(IReadOnlyList<ExportInline> words, List<(string Name, string Value)> look, StringBuilder written, ref bool afterSpace)
    {
        foreach (var word in words)
        {
            switch (word)
            {
                case ExportText text: Run(text.Text, look, written, ref afterSpace); break;
                case ExportCodeSpan code: Run(code.Text, [.. look, ("style:font-name", "Liberation Mono"), ("fo:font-family", "'Liberation Mono', monospace")], written, ref afterSpace); break;
                case ExportAbbreviation abbreviation: Run(abbreviation.Text, look, written, ref afterSpace); break;
                case ExportMarkupSpan markup: Run(markup.Text, look, written, ref afterSpace); break;
                case ExportDrawnSpan drawn: Run(drawn.Drawing.Source, look, written, ref afterSpace); break;
                case ExportImage image: Inlines(image.Words, look, written, ref afterSpace); break;
                case ExportStyled styled: Inlines(styled.Words, [.. look, .. Said(styled.Style)], written, ref afterSpace); break;
                case ExportLooked looked: Inlines(looked.Words, [.. look, .. Said(looked.Look)], written, ref afterSpace); break;

                case ExportBreak { Hard: true }:
                    written.Append('<').Append(_text).Append(":line-break/>");
                    afterSpace = true;
                    break;

                case ExportBreak:
                    Run(" ", look, written, ref afterSpace);
                    break;

                case ExportTab:
                    written.Append('<').Append(_text).Append(":tab/>");
                    afterSpace = true;
                    break;

                case ExportLink link:
                    written.Append('<').Append(_text).Append(":a ").Append(_xlink).Append(":type=\"simple\" ").Append(_xlink).Append(":href=\"")
                           .Append(OdtSpelling.Attribute(link.Destination)).Append("\">");
                    Inlines(link.Words, look, written, ref afterSpace);
                    written.Append("</").Append(_text).Append(":a>");
                    break;
            }
        }
    }

    /// <summary>Characters in a look: in a span of its style where it says anything, spelled as a paragraph spells them.</summary>
    private void Run(string text, List<(string Name, string Value)> look, StringBuilder written, ref bool afterSpace)
    {
        if (text.Length == 0) return;

        var distinct = look.GroupBy(pair => pair.Name).Select(group => group.Last()).ToList();
        string? style = distinct.Count > 0 ? _styles.Ensure("text", "text-properties", distinct, "Pasted") : null;

        if (style is not null) written.Append('<').Append(_text).Append(":span ").Append(_text).Append(":style-name=\"").Append(style).Append("\">");

        for (var at = 0; at < text.Length;)
        {
            var c = text[at];

            if (c is ' ' or '\n' or '\r')
            {
                var end = at;
                while (end < text.Length && text[end] is ' ' or '\n' or '\r') end++;

                var count = end - at;
                if (!afterSpace) { written.Append(' '); count--; }
                if (count > 0) written.Append('<').Append(_text).Append(":s").Append(count > 1 ? $" {_text}:c=\"{count}\"" : string.Empty).Append("/>");

                afterSpace = true;
                at = end;
                continue;
            }

            if (c == '\t') written.Append('<').Append(_text).Append(":tab/>");
            else if (!char.IsControl(c)) written.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", _ => c.ToString() });

            afterSpace = c == '\t';
            at++;
        }

        if (style is not null) written.Append("</").Append(_text).Append(":span>");
    }

    private static (string, string)[] Said(ExportStyle style) => style switch
    {
        ExportStyle.Emphasis or ExportStyle.Citation => [("fo:font-style", "italic")],
        ExportStyle.Strong => [("fo:font-weight", "bold")],
        ExportStyle.Strike => [("style:text-line-through-style", "solid")],
        ExportStyle.Mark => [("fo:background-color", "#ffff00")],
        ExportStyle.Insert => [("style:text-underline-style", "solid"), ("style:text-underline-width", "auto"), ("style:text-underline-color", "font-color")],
        ExportStyle.Sub => [("style:text-position", "sub 58%")],
        ExportStyle.Sup => [("style:text-position", "super 58%")],
        _ => [],
    };

    private static List<(string, string)> Said(TextLook look)
    {
        var said = new List<(string, string)>();

        if (look.Font is { } font) said.Add(("fo:font-family", $"'{font}'"));
        if (look.Scale != 1) said.Add(("fo:font-size", (look.Scale * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%"));
        if (look.Bold) said.Add(("fo:font-weight", "bold"));
        if (look.Italic) said.Add(("fo:font-style", "italic"));
        if (look.Underline) said.Add(("style:text-underline-style", "solid"));
        if (look.Strike) said.Add(("style:text-line-through-style", "solid"));
        if (look.Capitals) said.Add(("fo:text-transform", "uppercase"));
        if (look.Script == TextScript.Super) said.Add(("style:text-position", "super 58%"));
        if (look.Script == TextScript.Sub) said.Add(("style:text-position", "sub 58%"));
        if (look.Ink is { } ink) said.Add(("fo:color", Colour(ink)));
        if (look.Wash is { } wash) said.Add(("fo:background-color", Colour(wash)));

        return said;
    }

    private static string Colour(uint argb) => "#" + (argb & 0xFFFFFF).ToString("x6", CultureInfo.InvariantCulture);
}
