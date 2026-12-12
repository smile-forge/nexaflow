using System.Globalization;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine.Docx;

/// <summary>
/// What a Word document offers where it was asked — on a right-click, or at the caret for a page's toolbar: the run's face, size, weight,
/// slant, rules, script and colours, the paragraph's style, alignment, indent and spacing, and where the caret stands in a tracked change,
/// accepting or rejecting it. Every control says what the document says there now, read from what its stages worked out — the run's look and
/// the paragraph's — and is offered only where the reader may write.
/// </summary>
internal static class DocxRibbon
{
    /// <summary>The sizes a size is picked from, in points.</summary>
    private static readonly string[] Sizes = ["8", "9", "10", "10.5", "11", "12", "14", "16", "18", "20", "22", "24", "26", "28", "36", "48", "72"];

    /// <summary>The faces offered besides the theme's.</summary>
    private static readonly string[] Faces = ["Aptos", "Arial", "Calibri", "Cambria", "Candara", "Consolas", "Courier New", "Georgia", "Segoe UI", "Tahoma", "Times New Roman", "Verdana"];

    /// <summary>The line spacings offered, in lines.</summary>
    private static readonly string[] Spacings = ["1", "1.15", "1.5", "2", "2.5", "3"];

    /// <summary>A highlighter's colours, by the names Word gives them.</summary>
    private static readonly string[] Highlights = ["yellow", "green", "cyan", "magenta", "blue", "red", "darkBlue", "darkCyan", "darkGreen", "darkMagenta", "darkRed", "darkYellow", "darkGray", "lightGray", "black"];

    /// <summary>What is offered where <paramref name="ask"/> was asked — nothing where the reader may not write.</summary>
    public static IReadOnlyList<MiniRibbonControl> Of(ContentAsk ask)
    {
        if (ask.IsReadOnly || ask.Root is not { } root || root.Node is not DocxDocument document) return [];

        var at = ask.Caret ?? ask.Selection.FirstOrDefault().Start;
        if (DocxDrawn.Holding(root, at) is not { } paragraph || paragraph.Node is not DocxParagraph node) return [];

        var run = RunAt(paragraph, at);
        var look = (run?.Node as DocxRun)?.Look ?? node.Mark;
        var facts = document.Facts;
        var theme = facts.Theme;

        var controls = new List<MiniRibbonControl>
        {
            new MiniRibbonEntry("docx-font", "Font", [.. Themed(theme).Concat(Faces).Distinct()], Face(look, theme), (edit, face) =>
                Runs(edit, prefix => new Dictionary<string, string?>
                {
                    ["rFonts"] = DocxSpelling.Property(prefix, "rFonts", null, [("ascii", face), ("hAnsi", face), ("eastAsia", face), ("cs", face)]),
                })),

            new MiniRibbonEntry("docx-size", "Size", Sizes, ((look.Size ?? 10).ToString("0.#", CultureInfo.InvariantCulture)), (edit, size) =>
                double.TryParse(size, NumberStyles.Float, CultureInfo.InvariantCulture, out var points) && points is >= 1 and <= 1638
                    ? Runs(edit, prefix => new Dictionary<string, string?>
                    {
                        ["sz"] = DocxSpelling.Property(prefix, "sz", ((int)Math.Round(points * 2)).ToString(CultureInfo.InvariantCulture)),
                        ["szCs"] = DocxSpelling.Property(prefix, "szCs", ((int)Math.Round(points * 2)).ToString(CultureInfo.InvariantCulture)),
                    })
                    : null)
            {
                Accepts = size => double.TryParse(size, NumberStyles.Float, CultureInfo.InvariantCulture, out var points) && points is >= 1 and <= 1638,
            },

            Toggle("docx-bold", "Bold", "B", "b", look.Bold == true),
            Toggle("docx-italic", "Italic", "I", "i", look.Italic == true),
            Toggle("docx-strike", "Strikethrough", "S", "strike", look.Strike == true),

            new MiniRibbonChoice("docx-underline", "Underline",
                [new("single", "Underline") { Letters = "U" }, new("double", "Double underline") { Letters = "UU" }, new("dotted", "Dotted underline") { Letters = "U." }],
                (edit, option) => Runs(edit, prefix => new Dictionary<string, string?>
                {
                    ["u"] = look.Underline == option.Id ? DocxSpelling.Property(prefix, "u", "none") : DocxSpelling.Property(prefix, "u", option.Id),
                }))
            {
                Current = look.Underline is null or "none" ? null : look.Underline,
            },

            new MiniRibbonChoice("docx-script", "Raised or lowered",
                [new("superscript", "Superscript") { Letters = "x\u00B2" }, new("subscript", "Subscript") { Letters = "x\u2082" }],
                (edit, option) => Runs(edit, prefix => new Dictionary<string, string?>
                {
                    ["vertAlign"] = look.VerticalAlign == option.Id ? null : DocxSpelling.Property(prefix, "vertAlign", option.Id),
                }))
            {
                Current = look.VerticalAlign is "superscript" or "subscript" ? look.VerticalAlign : null,
            },

            new MiniRibbonChoice("docx-color", "Font colour", Colours(theme), (edit, option) =>
                Runs(edit, prefix => new Dictionary<string, string?>
                {
                    ["color"] = option.Id == "auto" ? DocxSpelling.Property(prefix, "color", "auto") : DocxSpelling.Property(prefix, "color", option.Id),
                }))
            {
                Current = theme.Resolved(look.Color) is { } rgb ? (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture) : "auto",
            },

            new MiniRibbonChoice("docx-highlight", "Highlight",
                [new("none", "No highlight") { Letters = "\u2205" }, .. Highlights.Select(name => new MiniRibbonOption(name, name) { Shade = Shade(DocxColours.Highlight(name)) })],
                (edit, option) => Runs(edit, prefix => new Dictionary<string, string?>
                {
                    ["highlight"] = option.Id == "none" ? null : DocxSpelling.Property(prefix, "highlight", option.Id),
                }))
            {
                Current = look.Highlight is null or "none" ? "none" : look.Highlight,
            },

            new MiniRibbonButton("docx-clear", "Clear formatting", edit =>
                Runs(edit, _ => RunOrderCleared()))
            {
                Disabled = run is null || run.Children.All(part => part.Node is not DocxElement { Local: "rPr" }),
            },

            new MiniRibbonEntry("docx-style", "Style", [.. facts.Styles.All.Where(style => style.Type == "paragraph").Select(style => style.Name ?? style.Id)],
                facts.Styles[node.Look.Style ?? facts.Styles.DefaultParagraphStyle]?.Name ?? node.Look.Style ?? string.Empty,
                (edit, name) => facts.Styles.All.FirstOrDefault(style => style.Type == "paragraph" && (style.Name == name || style.Id == name)) is { } chosen
                    ? Paragraphs(edit, prefix => new Dictionary<string, string?> { ["pStyle"] = DocxSpelling.Property(prefix, "pStyle", chosen.Id) })
                    : null)
            {
                Accepts = name => facts.Styles.All.Any(style => style.Type == "paragraph" && (style.Name == name || style.Id == name)),
            },

            new MiniRibbonChoice("docx-align", "Alignment",
                [new("left", "Align left") { Letters = "\u2261\u2190" }, new("center", "Centre") { Letters = "\u2261" }, new("right", "Align right") { Letters = "\u2192\u2261" }, new("both", "Justify") { Letters = "\u2263" }],
                (edit, option) => Paragraphs(edit, prefix => new Dictionary<string, string?> { ["jc"] = DocxSpelling.Property(prefix, "jc", option.Id) }))
            {
                Current = node.Look.Justification switch { "start" => "left", "end" => "right", { } written => written, null => "left" },
            },

            new MiniRibbonButton("docx-indent", "Increase indent", edit => Indented(edit, 36)),
            new MiniRibbonButton("docx-outdent", "Decrease indent", edit => Indented(edit, -36)) { Disabled = (node.Look.Start ?? 0) <= 0 },

            new MiniRibbonEntry("docx-spacing", "Line spacing", Spacings,
                node.Look.LineRule is null or "auto" ? (node.Look.Line ?? 1).ToString("0.##", CultureInfo.InvariantCulture) : string.Empty,
                (edit, said) => double.TryParse(said, NumberStyles.Float, CultureInfo.InvariantCulture, out var lines) && lines is > 0 and <= 10
                    ? Paragraphs(edit, prefix => new Dictionary<string, string?>
                    {
                        ["spacing"] = Spaced(edit, prefix, (int)Math.Round(lines * 240)),
                    })
                    : null)
            {
                Accepts = said => double.TryParse(said, NumberStyles.Float, CultureInfo.InvariantCulture, out var lines) && lines is > 0 and <= 10,
            },

            new MiniRibbonButton("docx-page-break", "Page break", PageBreak),
        };

        // Where the caret stands in a tracked change, the change is offered to be taken or turned down.
        if (Change(paragraph, at) is { } change)
        {
            controls.Add(new MiniRibbonButton("docx-accept", "Accept change", _ => Decided(change, accept: true)));
            controls.Add(new MiniRibbonButton("docx-reject", "Reject change", _ => Decided(change, accept: false)) { Warns = true });
        }

        return controls;
    }

    // ── Reading where the caret is ──────────────────────────────────────────

    /// <summary>The run whose drawn content holds <paramref name="at"/> — or the one ending just before it.</summary>
    private static ContentPart? RunAt(ContentPart paragraph, int at)
    {
        ContentPart? before = null;
        foreach (var piece in DocxDrawn.Pieces(paragraph))
        {
            if (piece.Run is null) continue;
            if (piece.Start <= at && at <= piece.End && piece.Start < at) return piece.Run;
            if (piece.End <= at) before = piece.Run;
            else if (before is null && piece.Start >= at) return piece.Run;
        }

        return before;
    }

    /// <summary>The tracked change (<c>w:ins</c>, <c>w:del</c>) holding <paramref name="at"/>, or null.</summary>
    private static ContentPart? Change(ContentPart paragraph, int at)
    {
        foreach (var part in paragraph.SelfAndDescendants())
            if (part.Node is DocxElement { Space: DocxSpaces.W, Local: "ins" or "del" or "moveTo" or "moveFrom" } && part.Start <= at && at <= part.End)
                return part;

        return null;
    }

    private static string Face(DocxRunLook look, DocxTheme theme)
    {
        var fonts = look.Fonts;
        if (fonts?.AsciiTheme is { } themed && theme.Face(themed) is { } face) return face;
        return fonts?.Ascii ?? fonts?.HighAnsi ?? theme.Face("minorHAnsi") ?? "Calibri";
    }

    private static IEnumerable<string> Themed(DocxTheme theme) => new[] { theme.Face("majorHAnsi"), theme.Face("minorHAnsi") }.OfType<string>();

    // ── Controls ────────────────────────────────────────────────────────────

    /// <summary>A switch of a run property, drawn as one option picked out while it is on.</summary>
    private static MiniRibbonChoice Toggle(string id, string name, string letters, string local, bool on) =>
        new(id, name, [new MiniRibbonOption("on", name) { Letters = letters }], (edit, _) =>
            Runs(edit, prefix => new Dictionary<string, string?> { [local] = DocxSpelling.Property(prefix, local, on ? "0" : null) }))
        {
            Current = on ? "on" : null,
        };

    /// <summary>The theme's colours and the standard ones, as swatches, and the reader's own.</summary>
    private static IReadOnlyList<MiniRibbonOption> Colours(DocxTheme theme)
    {
        var options = new List<MiniRibbonOption> { new("auto", "Automatic") { Letters = "A" } };
        foreach (var name in new[] { "dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6" })
            if (theme.Color(name) is { } rgb) options.Add(new MiniRibbonOption((rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture), name) { Shade = Shade(rgb) });

        foreach (var rgb in new uint[] { 0xFFC00000, 0xFFFF0000, 0xFFFFC000, 0xFFFFFF00, 0xFF92D050, 0xFF00B050, 0xFF00B0F0, 0xFF0070C0, 0xFF002060, 0xFF7030A0 })
            options.Add(new MiniRibbonOption((rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture), (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture)) { Shade = Shade(rgb) });

        return [.. options.DistinctBy(option => option.Id)];
    }

    private static LayoutColor? Shade(uint? argb) => argb is { } rgb ? new LayoutColor(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;

    /// <summary>Every run property cleared: what Clear formatting writes.</summary>
    private static IReadOnlyDictionary<string, string?> RunOrderCleared() => DocxSpelling.RunOrder.ToDictionary(local => local, _ => (string?)null);

    // ── Changes ─────────────────────────────────────────────────────────────

    private static ContentChange? Runs(ContentEdit edit, Func<string, IReadOnlyDictionary<string, string?>> changes)
    {
        var ranges = DocxEdits.Ranges(edit.State, edit.Root);
        return ranges.Count == 0 ? null : DocxEdits.RunsSet(edit.State, edit.Root, ranges, run => changes(DocxSpelling.Prefix(run)));
    }

    private static ContentChange? Paragraphs(ContentEdit edit, Func<string, IReadOnlyDictionary<string, string?>> changes) =>
        DocxEdits.ParagraphsSet(edit.State, edit.Root, paragraph => changes(DocxSpelling.Prefix(paragraph)));

    /// <summary>The paragraphs moved in or out by <paramref name="points"/>, no further out than the margin.</summary>
    private static ContentChange? Indented(ContentEdit edit, double points) =>
        DocxEdits.ParagraphsSet(edit.State, edit.Root, paragraph =>
        {
            var look = (paragraph.Node as DocxParagraph)?.Look;
            var start = Math.Max(0, (look?.Start ?? 0) + points);
            var prefix = DocxSpelling.Prefix(paragraph);
            var attributes = new List<(string, string)> { ("left", ((int)Math.Round(start * 20)).ToString(CultureInfo.InvariantCulture)) };
            if (look?.Hanging is { } hanging) attributes.Add(("hanging", ((int)Math.Round(hanging * 20)).ToString(CultureInfo.InvariantCulture)));
            else if (look?.FirstLine is { } first) attributes.Add(("firstLine", ((int)Math.Round(first * 20)).ToString(CultureInfo.InvariantCulture)));

            return new Dictionary<string, string?> { ["ind"] = DocxSpelling.Property(prefix, "ind", null, attributes) };
        });

    /// <summary>A paragraph's spacing with its line spacing set to <paramref name="line"/> 240ths of a line, its space before and after kept.</summary>
    private static string Spaced(ContentEdit edit, string prefix, int line)
    {
        var paragraph = DocxDrawn.Holding(edit.Root, edit.State.Caret)?.Node as DocxParagraph;
        var attributes = new List<(string, string)>();
        if (paragraph?.Look.Before is { } before) attributes.Add(("before", ((int)Math.Round(before * 20)).ToString(CultureInfo.InvariantCulture)));
        if (paragraph?.Look.After is { } after) attributes.Add(("after", ((int)Math.Round(after * 20)).ToString(CultureInfo.InvariantCulture)));
        attributes.Add(("line", line.ToString(CultureInfo.InvariantCulture)));
        attributes.Add(("lineRule", "auto"));

        return DocxSpelling.Property(prefix, "spacing", null, attributes);
    }

    /// <summary>A page break written at the caret, in a run of its own.</summary>
    private static ContentChange? PageBreak(ContentEdit edit)
    {
        var state = edit.State;
        var at = Math.Clamp(state.Caret, 0, state.Document.Length);
        if (DocxDrawn.Holding(edit.Root, at) is not { } paragraph) return null;

        var prefix = DocxSpelling.Prefix(paragraph);
        var close = DocxDrawn.Closing(paragraph);
        var put = at >= DocxDrawn.ContentStart(paragraph) && at <= close ? Between(paragraph, at) : close;

        var change = new ContentChange([new ContentWrite(put, 0, $"<{prefix}:r><{prefix}:br {prefix}:type=\"page\"/></{prefix}:r>")], 0);
        return change with { Caret = change.Carried(at, leansAfter: true) };
    }

    /// <summary>Where between the paragraph's runs <paramref name="at"/> is, at the edge of the run it stands in.</summary>
    private static int Between(ContentPart paragraph, int at)
    {
        foreach (var child in paragraph.Children)
            if (child.Node is DocxRun && child.Start < at && at < child.End) return child.End;

        return at;
    }

    /// <summary>
    /// A tracked change accepted or rejected, as Word does: an insertion accepted keeps its words and loses its mark, rejected loses both; a
    /// deletion the other way round — its words written back as words where it is rejected.
    /// </summary>
    private static ContentChange? Decided(ContentPart change, bool accept)
    {
        var inserted = change.Node is DocxElement { Local: "ins" or "moveTo" };
        var keeps = inserted == accept;

        if (!keeps) return new ContentChange([new ContentWrite(change.Start, change.Length, string.Empty)], change.Start);

        // Kept: its tags taken off, and a deletion's deleted text written back as text.
        var inside = change.Children.Where(part => !part.Derived && part.Kind != DocxKinds.Tag).Select(part => part.Print());
        var kept = string.Concat(inside);
        var prefix = DocxSpelling.Prefix(change);
        if (!inserted) kept = kept.Replace($"<{prefix}:delText", $"<{prefix}:t", StringComparison.Ordinal).Replace($"</{prefix}:delText>", $"</{prefix}:t>", StringComparison.Ordinal);

        return new ContentChange([new ContentWrite(change.Start, change.Length, kept)], change.Start + kept.Length);
    }
}
