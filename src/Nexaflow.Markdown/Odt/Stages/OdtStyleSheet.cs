using System.Collections.Concurrent;
using System.Collections.Immutable;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>Which part of a package an element was written in: its styles or its content — or a flat document's one part, which is both.</summary>
internal enum OdtPart
{
    Styles,
    Content,
}

/// <summary>
/// Every style an OpenDocument declares, by family and name — the common ones, each part's automatic ones, the default for each family, the
/// list styles and the outline, the page layouts and master pages, the fonts — and what each comes to, worked out down its parents once and
/// kept.
///
/// <para>
/// <strong>Automatic styles belong to their part.</strong> A name in the content part's automatic styles may be another style altogether in
/// the styles part's, so an element's style is looked for among its own part's automatic styles first, then among the common ones.
/// </para>
/// </summary>
internal sealed class OdtStyleSheet
{
    private readonly Dictionary<(string Family, string Name), OdtElementNode> _common = [];
    private readonly Dictionary<(string Family, string Name), OdtElementNode>[] _automatic = [[], []];
    private readonly Dictionary<string, OdtElementNode> _defaults = [];
    private readonly Dictionary<string, OdtElementNode> _commonLists = [];
    private readonly Dictionary<string, OdtElementNode>[] _automaticLists = [[], []];
    private readonly Dictionary<string, OdtElementNode> _pageLayouts = [];

    /// <summary>The gradients the document's styles fill shapes with, by name.</summary>
    private readonly Dictionary<string, OdtElementNode> _gradients = [];

    /// <summary>The data styles values are written by, the document's own by name, and each part's automatic ones.</summary>
    private readonly Dictionary<string, OdtElementNode> _commonData = [];
    private readonly Dictionary<string, OdtElementNode>[] _automaticData = [[], []];
    private readonly Dictionary<string, OdtMasterPage> _masters = [];
    private readonly Dictionary<string, string> _fonts = [];
    private readonly ConcurrentDictionary<(string Family, string? Name, OdtPart Part, OdtName Properties), OdtProperties> _resolved = new();

    private OdtStyleSheet() { }

    /// <summary>The outline's numbering, where the document has one.</summary>
    public OdtElementNode? Outline { get; private set; }

    /// <summary>How the document's footnotes and endnotes are numbered and set, where it says.</summary>
    public OdtElementNode? Footnotes { get; private set; }

    public OdtElementNode? Endnotes { get; private set; }

    /// <summary>The master page a document starts on where nothing names one: <c>Standard</c>, or the first declared.</summary>
    public OdtMasterPage? FirstMaster { get; private set; }

    /// <summary>The fonts the document declares, by the name its styles call each.</summary>
    public IReadOnlyDictionary<string, string> Fonts => _fonts;

    /// <summary>Every style the document declares, read from its tree.</summary>
    public static OdtStyleSheet Of(IEnumerable<OdtElementNode> documents)
    {
        var sheet = new OdtStyleSheet();

        foreach (var document in documents)
        {
            var part = document.Is(Office.DocumentStyles) ? OdtPart.Styles : document.Is(Office.DocumentContent) ? OdtPart.Content : (OdtPart?)null;

            foreach (var held in document.Elements)
            {
                if (held.Is(Office.FontFaceDecls)) sheet.Fonted(held);
                else if (held.Is(Office.Styles)) sheet.Common(held);
                else if (held.Is(Office.AutomaticStyles)) sheet.Automatic(held, part ?? OdtPart.Styles, alsoContent: part is null);
                else if (held.Is(Office.MasterStyles)) sheet.Mastered(held, part ?? OdtPart.Styles);
            }
        }

        sheet.FirstMaster = sheet._masters.GetValueOrDefault("Standard") ?? sheet._masters.Values.FirstOrDefault();
        return sheet;
    }

    // ── Gathering ───────────────────────────────────────────────────────────

    private void Fonted(OdtElementNode declarations)
    {
        foreach (var face in declarations.Elements)
            if (face.Is(Style.FontFace) && face[Style.Name] is { } name && OdtRunLook.Family(face[Svg.FontFamily]) is { } family)
                _fonts.TryAdd(name, family);
    }

    private void Common(OdtElementNode styles)
    {
        foreach (var style in styles.Elements)
        {
            if (style.Is(Style.StyleElement) && Keyed(style) is { } key) _common.TryAdd(key, style);
            else if (style.Is(Style.DefaultStyle) && style[Style.Family] is { } family) _defaults.TryAdd(family, style);
            else if (style.Is(Text.ListStyle) && style[Style.Name] is { } list) _commonLists.TryAdd(list, style);
            else if (style.Is(Text.OutlineStyle)) Outline ??= style;
            else if (style.Is(Text.NotesConfiguration)) Noted(style);
            else if (style.Is(Style.PageLayout) && style[Style.Name] is { } layout) _pageLayouts.TryAdd(layout, style);
            else if (style.Is(Draw.Gradient) && style[Draw.Name] is { } gradient) _gradients.TryAdd(gradient, style);
            else if (style.Name.Space == NumberSpace && style[Style.Name] is { } data) _commonData.TryAdd(data, style);
        }
    }

    private void Automatic(OdtElementNode styles, OdtPart part, bool alsoContent)
    {
        foreach (var style in styles.Elements)
        {
            if (style.Is(Style.StyleElement) && Keyed(style) is { } key)
            {
                _automatic[(int)part].TryAdd(key, style);
                if (alsoContent) _automatic[(int)OdtPart.Content].TryAdd(key, style);
            }
            else if (style.Is(Text.ListStyle) && style[Style.Name] is { } list)
            {
                _automaticLists[(int)part].TryAdd(list, style);
                if (alsoContent) _automaticLists[(int)OdtPart.Content].TryAdd(list, style);
            }
            else if (style.Is(Style.PageLayout) && style[Style.Name] is { } layout)
            {
                _pageLayouts.TryAdd(layout, style);
            }
            else if (style.Name.Space == NumberSpace && style[Style.Name] is { } data)
            {
                _automaticData[(int)part].TryAdd(data, style);
                if (alsoContent) _automaticData[(int)OdtPart.Content].TryAdd(data, style);
            }
        }
    }

    private void Mastered(OdtElementNode masters, OdtPart part)
    {
        foreach (var master in masters.Elements)
            if (master.Is(Style.MasterPage) && master[Style.Name] is { } name)
                _masters.TryAdd(name, new OdtMasterPage(name, master, part, this));
    }

    private void Noted(OdtElementNode configuration)
    {
        if (configuration[Text.NoteClass] == "endnote") Endnotes ??= configuration;
        else Footnotes ??= configuration;
    }

    private static (string, string)? Keyed(OdtElementNode style) =>
        style[Style.Family] is { } family && style[Style.Name] is { } name ? (family, name) : null;

    // ── Finding ─────────────────────────────────────────────────────────────

    /// <summary>The style of <paramref name="family"/> named <paramref name="name"/>, as an element in <paramref name="part"/> names it.</summary>
    public OdtElementNode? Named(string family, string? name, OdtPart part)
    {
        if (name is null) return null;

        return _automatic[(int)part].GetValueOrDefault((family, name)) ?? _common.GetValueOrDefault((family, name));
    }

    /// <summary>The list style named <paramref name="name"/>, as an element in <paramref name="part"/> names it.</summary>
    public OdtElementNode? ListStyleNamed(string? name, OdtPart part) =>
        name is null ? null : _automaticLists[(int)part].GetValueOrDefault(name) ?? _commonLists.GetValueOrDefault(name);

    /// <summary>The master page named <paramref name="name"/>.</summary>
    public OdtMasterPage? Master(string? name) => name is not null && _masters.TryGetValue(name, out var master) ? master : null;

    /// <summary>The page layout named <paramref name="name"/>.</summary>
    public OdtElementNode? PageLayout(string? name) => name is null ? null : _pageLayouts.GetValueOrDefault(name);

    /// <summary>The data style named <paramref name="name"/>, as an element in <paramref name="part"/> names it.</summary>
    public OdtElementNode? DataStyle(string? name, OdtPart part) =>
        name is null ? null : _automaticData[(int)part].GetValueOrDefault(name) ?? _commonData.GetValueOrDefault(name);

    /// <summary>
    /// What <paramref name="properties"/> of the style <paramref name="name"/> of <paramref name="family"/> come to, down its parents to its
    /// family's default — the default alone where it names no style.
    /// </summary>
    public OdtProperties Properties(string family, string? name, OdtPart part, OdtName properties) =>
        _resolved.GetOrAdd((family, name, part, properties), static (key, sheet) => sheet.Resolve(key.Family, key.Name, key.Part, key.Properties), this);

    private OdtProperties Resolve(string family, string? name, OdtPart part, OdtName properties)
    {
        var chain = new List<OdtElementNode>();
        var seen = new HashSet<OdtElementNode>();

        for (var style = Named(family, name, part); style is not null && seen.Add(style); style = Named(family, style[Style.ParentStyleName], part))
            chain.Add(style);

        var said = _defaults.TryGetValue(family, out var fallback) ? Own(fallback, properties) : OdtProperties.None;

        for (var at = chain.Count - 1; at >= 0; at--) said = Own(chain[at], properties).Over(said);

        return said;
    }

    /// <summary>What a style's own properties element of <paramref name="properties"/> says.</summary>
    public static OdtProperties Own(OdtElementNode style, OdtName properties) =>
        style.Element(properties) is { } element ? OdtProperties.Of(element.Attributes) : OdtProperties.None;

    /// <summary>What the style named says on itself, rather than in its properties — down its parents, the nearest first.</summary>
    public string? Said(string family, string? name, OdtPart part, OdtName attribute)
    {
        var seen = new HashSet<OdtElementNode>();

        for (var style = Named(family, name, part); style is not null && seen.Add(style); style = Named(family, style[Style.ParentStyleName], part))
            if (style[attribute] is { } said) return said;

        return null;
    }

    // ── Looks ───────────────────────────────────────────────────────────────

    /// <summary>How text set in the text properties <paramref name="said"/> looks.</summary>
    public OdtRunLook Run(OdtProperties said) => OdtRunLook.From(said, _fonts);

    /// <summary>The text properties a paragraph of <paramref name="style"/> sets its own text in.</summary>
    public OdtProperties ParagraphText(string? style, OdtPart part) => Properties("paragraph", style, part, Style.TextProperties);

    /// <summary>The text properties a span of <paramref name="style"/> sets what it holds in, over <paramref name="around"/>.</summary>
    public OdtProperties SpanText(string? style, OdtPart part, OdtProperties around) =>
        style is null ? around : Chain("text", style, part, Style.TextProperties).Over(around);

    /// <summary>
    /// The text properties a form's control sets its words in: what its text style says, over the small sans face an office suite sets a control
    /// in where it says nothing, over the document's default.
    /// </summary>
    public OdtProperties ControlText(string? style, OdtPart part) =>
        (style is null ? OdtProperties.None : Chain("paragraph", style, part, Style.TextProperties)).Over(ControlLook.Over(ParagraphText(null, part)));

    /// <summary>How an office suite sets a control's words where its document says nothing of them.</summary>
    private static readonly OdtProperties ControlLook = OdtProperties.Of(new Dictionary<OdtName, string>
    {
        [Fo.FontFamily] = "Liberation Sans",
        [Fo.FontSize] = "8pt",
    });

    /// <summary>
    /// The character style a link sets what it holds in: the one it names, else the document's Internet link style, else an office suite's own —
    /// navy, underlined.
    /// </summary>
    public OdtProperties LinkText(string? style, OdtPart part) =>
        style is not null && Named("text", style, part) is not null ? Chain("text", style, part, Style.TextProperties)
        : Named("text", InternetLink, part) is not null ? Chain("text", InternetLink, part, Style.TextProperties)
        : InternetLinkLook;

    /// <summary>
    /// The text properties a span of <paramref name="style"/> sets what it holds in inside a link set in <paramref name="link"/>, as a word
    /// processor ranks them: the span's own formatting over the link's style, and the link's style over the character style the span names.
    /// </summary>
    public OdtProperties SpanInLink(string? style, OdtPart part, OdtProperties around, OdtProperties link)
    {
        if (style is null) return around;

        var automatic = _automatic[(int)part].GetValueOrDefault(("text", style));
        var own = automatic is not null ? Own(automatic, Style.TextProperties) : OdtProperties.None;
        var named = automatic is null ? Chain("text", style, part, Style.TextProperties)
            : automatic[Style.ParentStyleName] is { } parent ? Chain("text", parent, part, Style.TextProperties)
            : OdtProperties.None;

        return own.Over(link.Over(named.Over(around)));
    }

    /// <summary>The name of the character style links are set in where they name none.</summary>
    private const string InternetLink = "Internet_20_link";

    /// <summary>How an office suite sets a link where the document has no Internet link style: navy, underlined.</summary>
    private static readonly OdtProperties InternetLinkLook = OdtProperties.Of(new Dictionary<OdtName, string>
    {
        [Fo.Color] = "#000080",
        [Style.TextUnderlineStyle] = "solid",

        [Style.TextUnderlineColor] = "font-color",
    });

    /// <summary>A style's own chain of properties, not reaching its family's default — what a span lays over the text round it.</summary>
    private OdtProperties Chain(string family, string name, OdtPart part, OdtName properties)
    {
        var chain = new List<OdtElementNode>();
        var seen = new HashSet<OdtElementNode>();

        for (var style = Named(family, name, part); style is not null && seen.Add(style); style = Named(family, style[Style.ParentStyleName], part))
            chain.Add(style);

        var said = OdtProperties.None;
        for (var at = chain.Count - 1; at >= 0; at--) said = Own(chain[at], properties).Over(said);

        return said;
    }

    /// <summary>How a paragraph of <paramref name="style"/> is set, its own text in <paramref name="text"/>.</summary>
    public OdtParagraphLook Paragraph(string? style, OdtPart part, OdtProperties text)
    {
        var said = Properties("paragraph", style, part, Style.ParagraphProperties);
        var run = Run(text);

        var outline = Said("paragraph", style, part, Style.DefaultOutlineLevel) is { } level && int.TryParse(level, out var rank) ? rank : (int?)null;

        return new OdtParagraphLook
        {
            Align = Aligned(said[Fo.TextAlign]),
            LastAlign = Aligned(said[Fo.TextAlignLast]),
            FirstLine = said.Points(Fo.TextIndent) ?? 0,
            AutoFirstLine = said.True(new OdtName(StyleSpace, "auto-text-indent")),
            HyphenLadder = said.Number(Fo.HyphenationLadderCount) is > 0 and var ladder ? ladder : null,
            LineHeight = LineHeight(said),
            Box = OdtBoxLook.From(said, BackgroundPicture("paragraph", style, part)),
            Stops = Stops("paragraph", style, part),
            EveryStop = said.Points(Style.TabStopDistance) is > 0 and var every ? every : 36,
            BreakBefore = Broken(said[Fo.BreakBefore]),
            BreakAfter = Broken(said[Fo.BreakAfter]),
            KeepWithNext = said[Fo.KeepWithNext] == "always",
            KeepTogether = said[Fo.KeepTogether] == "always",
            Widows = said.Number(Fo.Widows) ?? 2,
            Orphans = said.Number(Fo.Orphans) ?? 2,
            MasterPage = Said("paragraph", style, part, Style.MasterPageName) is { Length: > 0 } master ? master : null,
            PageNumber = said[Style.PageNumber] is { } number && int.TryParse(number, out var n) ? n : null,
            DropCap = DropCap("paragraph", style, part),
            Run = run,
            ListStyle = Said("paragraph", style, part, Style.ListStyleName) is { Length: > 0 } list ? list : null,
            OwnIndent = style is not null && _automatic[(int)part].GetValueOrDefault(("paragraph", style)) is { } own && Indented(Own(own, Style.ParagraphProperties)),
            OutlineLevel = outline,
        };
    }

    /// <summary>Whether <paramref name="said"/> sets a paragraph's indents: its left or right margin, or its first line.</summary>
    private static bool Indented(OdtProperties said) =>
        said[Fo.MarginLeft] is not null || said[Fo.MarginRight] is not null || said[Fo.TextIndent] is not null || said[new OdtName(FoSpace, "margin")] is not null;

    private static OdtAlign Aligned(string? written) => written switch
    {
        "center" => OdtAlign.Centre,
        "end" or "right" => OdtAlign.End,
        "justify" => OdtAlign.Justified,
        _ => OdtAlign.Start,
    };

    private static OdtBreak Broken(string? written) => written switch
    {
        "page" or "even-page" or "odd-page" => OdtBreak.Page,
        "column" => OdtBreak.Column,
        _ => OdtBreak.None,
    };

    private static OdtLineHeight LineHeight(OdtProperties said)
    {
        if (said[Fo.LineHeight] is { } height && height != "normal")
        {
            if (OdtMeasure.Percent(height) is { } percent) return new OdtLineHeight(OdtLineHeightKind.Proportional, percent);
            if (OdtMeasure.Points(height) is { } points) return new OdtLineHeight(OdtLineHeightKind.Exact, points);
        }

        if (said.Points(Style.LineHeightAtLeast) is { } least) return new OdtLineHeight(OdtLineHeightKind.AtLeast, least);
        if (said.Points(Style.LineSpacing) is { } leading) return new OdtLineHeight(OdtLineHeightKind.Leading, leading);

        return OdtLineHeight.Single;
    }

    /// <summary>The tab stops the nearest style in the chain that says any says: a style's stops replace its parent's whole.</summary>
    private ImmutableArray<OdtTabStop> Stops(string family, string? name, OdtPart part)
    {
        var seen = new HashSet<OdtElementNode>();

        for (var style = Named(family, name, part); style is not null && seen.Add(style); style = Named(family, style[Style.ParentStyleName], part))
            if (style.Element(Style.ParagraphProperties)?.Element(Style.TabStops) is { } stops) return Read(stops);

        return _defaults.TryGetValue(family, out var fallback) && fallback.Element(Style.ParagraphProperties)?.Element(Style.TabStops) is { } own
            ? Read(own)
            : [];

        static ImmutableArray<OdtTabStop> Read(OdtElementNode stops) =>
        [
            .. stops.Elements
                .Where(stop => stop.Is(Style.TabStop))
                .Select(stop => new OdtTabStop(
                    stop[Style.Position] is { } at ? OdtMeasure.Points(at) ?? 0 : 0,
                    stop[Style.Type] switch { "center" => OdtTabKind.Centre, "right" => OdtTabKind.Right, "char" => OdtTabKind.Decimal, _ => OdtTabKind.Left },
                    stop[Style.Char] is { Length: > 0 } c ? c[0] : '.',
                    stop[Style.LeaderText] is { Length: > 0 } text && text != " " ? text
                        : stop[Style.LeaderStyle] switch { "dotted" => ".", "dash" or "long-dash" => "-", "solid" => "_", _ => null }))
                .OrderBy(stop => stop.Position),
        ];
    }

    private OdtDropCap? DropCap(string family, string? name, OdtPart part)
    {
        var seen = new HashSet<OdtElementNode>();

        for (var style = Named(family, name, part); style is not null && seen.Add(style); style = Named(family, style[Style.ParentStyleName], part))
        {
            if (style.Element(Style.ParagraphProperties)?.Element(Style.DropCap) is not { } drop) continue;

            var lines = int.TryParse(drop[Style.Lines], out var l) ? l : 1;
            if (lines < 2) return null;

            var word = drop[Style.Length] == "word";
            var length = word ? 0 : int.TryParse(drop[Style.Length], out var n) ? n : 1;

            return new OdtDropCap(lines, length, drop[Style.Distance] is { } d ? OdtMeasure.Points(d) ?? 0 : 0, word);
        }

        return null;
    }

    private OdtBackdrop? BackgroundPicture(string family, string? name, OdtPart part)
    {
        var seen = new HashSet<OdtElementNode>();

        for (var style = Named(family, name, part); style is not null && seen.Add(style); style = Named(family, style[Style.ParentStyleName], part))
            foreach (var properties in style.Elements)
                if (OdtBackdrop.Of(properties.Element(Style.BackgroundImage)) is { } backdrop) return backdrop;

        return null;
    }

    /// <summary>How a table of <paramref name="style"/> is set.</summary>
    public OdtTableLook Table(string? style, OdtPart part)
    {
        var said = Properties("table", style, part, Style.TableProperties);

        return new OdtTableLook
        {
            Width = said.Points(Style.Width),
            RelativeWidth = said.Percent(Style.RelWidth),
            Align = said[OdtNames.Table.Align] ?? "margins",
            Box = OdtBoxLook.From(said),
            BreakBefore = Broken(said[Fo.BreakBefore]),
            BreakAfter = Broken(said[Fo.BreakAfter]),
            KeepWithNext = said[Fo.KeepWithNext] == "always",
            Collapsing = said[OdtNames.Table.BorderModel] != "separating",
            MasterPage = Said("table", style, part, Style.MasterPageName) is { Length: > 0 } master ? master : null,
            Hidden = said[new OdtName(TableSpace, "display")] == "false",
        };
    }

    /// <summary>How wide a column of <paramref name="style"/> is.</summary>
    public OdtColumnLook Column(string? style, OdtPart part)
    {
        if (style is null) return OdtColumnLook.Unsaid;

        var said = Properties("table-column", style, part, Style.TableColumnProperties);
        var share = said[Style.RelColumnWidth] is { } rel && double.TryParse(rel.TrimEnd('*'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var weight) ? weight : (double?)null;

        return new OdtColumnLook(said.Points(Style.ColumnWidth), share);
    }

    /// <summary>How tall a row of <paramref name="style"/> is.</summary>
    public OdtRowLook Row(string? style, OdtPart part)
    {
        if (style is null) return OdtRowLook.Unsaid;

        var said = Properties("table-row", style, part, Style.TableRowProperties);
        return new OdtRowLook(said.Points(Style.RowHeight), said.Points(Style.MinRowHeight), said.Colour(Fo.BackgroundColor), said[Fo.KeepTogether] == "always");
    }

    /// <summary>How a cell of <paramref name="style"/> is drawn.</summary>
    public OdtCellLook Cell(string? style, OdtPart part)
    {
        if (style is null) return OdtCellLook.Unsaid;

        var said = Properties("table-cell", style, part, Style.TableCellProperties);
        return new OdtCellLook(OdtBoxLook.From(said, BackgroundPicture("table-cell", style, part)), said[Style.VerticalAlign] ?? "top");
    }

    /// <summary>How a section of <paramref name="style"/> is set.</summary>
    public OdtSectionLook Section(string? style, OdtPart part)
    {
        if (style is null) return OdtSectionLook.Unsaid;

        var said = Properties("section", style, part, Style.SectionProperties);
        var columns = Named("section", style, part)?.Element(Style.SectionProperties)?.Element(Style.Columns);

        return new OdtSectionLook(Columned(columns), OdtBoxLook.From(said), Hidden: false, Balanced: !said.True(Text.DontBalanceTextColumns));
    }

    /// <summary>The columns a <c>style:columns</c> element sets.</summary>
    public static OdtColumns Columned(OdtElementNode? columns)
    {
        if (columns is null || !int.TryParse(columns[Fo.ColumnCount], out var count) || count < 2) return OdtColumns.One;

        var gap = columns[Fo.ColumnGap] is { } g ? OdtMeasure.Points(g) ?? 0 : 0;
        var each = columns.Elements.Where(column => column.Is(Style.Column)).ToList();

        ImmutableArray<(double, double, double)> shares = each.Count == count
            ?
            [
                .. each.Select(column => (
                    double.TryParse(column[Style.RelWidth]?.TrimEnd('*'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : 1,
                    column[Fo.StartIndent] is { } s ? OdtMeasure.Points(s) ?? 0 : 0,
                    column[Fo.EndIndent] is { } e ? OdtMeasure.Points(e) ?? 0 : 0)),
            ]
            : [.. Enumerable.Repeat((1.0, gap / 2, gap / 2), count)];

        var separator = columns.Element(Style.ColumnSep) is { } sep && sep[Style.Style_] != "none"
            ? new OdtBorder(sep[Style.Width] is { } w2 ? OdtMeasure.Points(w2) ?? 0.5 : 0.5, OdtLine.Solid, sep[Style.Color] is { } c ? OdtMeasure.Colour(c) ?? 0xFF000000 : 0xFF000000)
            : (OdtBorder?)null;

        return new OdtColumns(shares, gap, separator);
    }

    /// <summary>How a frame or a shape of graphic style <paramref name="style"/> is set, as its own attributes place it.</summary>
    public OdtFrameLook Frame(OdtElementNode frame, OdtPart part)
    {
        var style = frame[Draw.StyleName];
        var said = Properties("graphic", style, part, Style.GraphicProperties);

        var anchor = frame[Text.AnchorType] switch
        {
            "as-char" => OdtAnchor.AsCharacter,
            "char" => OdtAnchor.Character,
            "page" => OdtAnchor.Page,
            "frame" => OdtAnchor.Frame,
            _ => OdtAnchor.Paragraph,
        };

        var fill = said[Draw.Fill] switch
        {
            "none" => null,
            "solid" => said.Colour(Draw.FillColor),
            _ => said.Colour(Fo.BackgroundColor) ?? said.Colour(Draw.FillColor),
        };

        var stroke = said[Draw.Stroke] == "none" ? (OdtBorder?)null
            : said[Draw.Stroke] is null && said[Svg.StrokeColor] is null ? null
            : new OdtBorder(said.Points(Svg.StrokeWidth) is > 0 and var width ? width : 0.5,
                            said[Draw.Stroke] == "dash" ? OdtLine.Dashed : OdtLine.Solid, said.Colour(Svg.StrokeColor) ?? 0xFF000000);

        return new OdtFrameLook
        {
            Anchor = anchor,
            AnchorPage = int.TryParse(frame[Text.AnchorPageNumber], out var page) ? page : null,
            X = frame[Svg.X] is { } x ? OdtMeasure.Points(x) ?? 0 : 0,
            Y = frame[Svg.Y] is { } y ? OdtMeasure.Points(y) ?? 0 : 0,
            Width = frame[Svg.Width] is { } w ? OdtMeasure.Points(w) : null,
            Height = frame[Svg.Height] is { } h ? OdtMeasure.Points(h) : null,
            RelativeWidth = frame[Style.RelWidth] is { } rw ? OdtMeasure.Percent(rw) : null,
            RelativeHeight = frame[new OdtName(StyleSpace, "rel-height")] is { } rh ? OdtMeasure.Percent(rh) : null,
            MinHeight = frame[Fo.MinHeight] is { } mh ? OdtMeasure.Points(mh) ?? 0 : 0,
            Wrap = said[Style.Wrap] ?? "none",
            HorizontalPosition = said[Style.HorizontalPos] ?? "from-left",
            HorizontalRelation = said[Style.HorizontalRel] ?? "paragraph",
            // Said nothing of, a frame in the line stands on its baseline, and any other at the offset it is given.
            VerticalPosition = said[Style.VerticalPos] ?? (anchor == OdtAnchor.AsCharacter ? "top" : "from-top"),
            VerticalRelation = said[Style.VerticalRel] ?? (anchor == OdtAnchor.AsCharacter ? "baseline" : "paragraph"),
            Box = OdtBoxLook.From(said, BackgroundPicture("graphic", style, part)),
            Fill = fill,
            Gradient = said[Draw.Fill] == "gradient" && said[Draw.FillGradientName] is { } gradient && _gradients.TryGetValue(gradient, out var graded)
                ? OdtGradient.Of(graded)
                : null,
            Shadow = said[Draw.Shadow] == "visible"
                ? new OdtShadow(said.Points(Draw.ShadowOffsetX) ?? 0, said.Points(Draw.ShadowOffsetY) ?? 0, said.Colour(Draw.ShadowColor) ?? 0xFF808080,
                                said.Percent(Draw.ShadowOpacity) ?? 1)
                : null,
            Stroke = stroke,
            Opacity = said.Percent(Draw.Opacity) ?? 1,
            ZIndex = int.TryParse(frame[Draw.ZIndex], out var z) ? z : 0,
            Behind = said[Style.RunThrough] == "background",
            VerticalAlign = said[new OdtName(DrawSpace, "textarea-vertical-align")] ?? "top",
        };
    }
}

/// <summary>
/// A master page: the page layout it sets pages in, what heads and foots them — the same on every page, or on left pages, or on the first
/// one — and the master page the page after one of it is set on.
/// </summary>
internal sealed class OdtMasterPage
{
    public OdtMasterPage(string name, OdtElementNode element, OdtPart part, OdtStyleSheet sheet)
    {
        Name = name;
        Element = element;
        Part = part;
        Page = OdtPageLook.Of(sheet.PageLayout(element[Style.PageLayoutName]));
    }

    public string Name { get; }

    public OdtElementNode Element { get; }

    /// <summary>The part it was written in, which its header's and footer's styles are looked for in.</summary>
    public OdtPart Part { get; }

    public OdtPageLook Page { get; }

    /// <summary>The master page the page after one of this is set on — itself, where it names none.</summary>
    public string Next => Element[Style.NextStyleName] is { Length: > 0 } next ? next : Name;

    /// <summary>
    /// Which element heads a page of it: the first page's own where it has one, a left page's, else its every page's — null where it shows
    /// none. Named rather than handed over, since what a stage after the style sheet makes of it is another node of the same name.
    /// </summary>
    public OdtName? Header(bool first, bool left) => Region(first, left, Style.Header, Style.HeaderLeft, Style.HeaderFirst);

    /// <summary>Which element foots a page of it, as <see cref="Header"/> says which heads it.</summary>
    public OdtName? Footer(bool first, bool left) => Region(first, left, Style.Footer, Style.FooterLeft, Style.FooterFirst);

    private OdtName? Region(bool first, bool left, OdtName every, OdtName leftName, OdtName firstName)
    {
        var name = first && Element.Element(firstName) is not null ? firstName : left && Element.Element(leftName) is not null ? leftName : every;
        var region = Element.Element(name);

        return region is null || region[Style.Display] == "false" ? null : name;
    }
}

/// <summary>A page as its layout sets it, in points: its paper, its margins, its columns, and the room its header, footer and footnotes take.</summary>
internal sealed record OdtPageLook
{
    /// <summary>A sheet of A4 with two centimetres all round, what a page is where the document says nothing.</summary>
    public static OdtPageLook Usual { get; } = new();

    public double Width { get; init; } = 595.3;

    public double Height { get; init; } = 841.9;

    public OdtBoxLook Box { get; init; } = new OdtBoxLook { MarginLeft = 56.7, MarginRight = 56.7, MarginTop = 56.7, MarginBottom = 56.7 };

    public OdtColumns Columns { get; init; } = OdtColumns.One;

    public OdtRegionLook? Header { get; init; }

    public OdtRegionLook? Footer { get; init; }

    /// <summary>The most of a page footnotes take, or null for as much as they need.</summary>
    public double? FootnotesAtMost { get; init; }

    /// <summary>Whether its background covers the whole sheet, margins and all, rather than what stands inside its margins.</summary>
    public bool BackgroundFull { get; init; }

    /// <summary>Whether a left-hand page has its margins the other way round — a layout for pages bound as a book, mirrored.</summary>
    public bool Mirrored { get; init; }

    /// <summary>The layout as a page of it on the <paramref name="left"/> hand stands: its margins swapped, where the layout mirrors them.</summary>
    public OdtPageLook Facing(bool left) =>
        Mirrored && left ? this with { Box = Box with { MarginLeft = Box.MarginRight, MarginRight = Box.MarginLeft } } : this;

    /// <summary>The line drawn over a page's footnotes, and the room either side of it.</summary>
    public OdtFootnoteRule Rule { get; init; } = new(0.5, 0xFF000000, 0.25, "left", 2, 2);

    public static OdtPageLook Of(OdtElementNode? layout)
    {
        if (layout is null) return Usual;

        var said = OdtStyleSheet.Own(layout, Style.PageLayoutProperties);
        var properties = layout.Element(Style.PageLayoutProperties);

        var rule = properties?.Element(Style.FootnoteSep) is { } sep
            ? new OdtFootnoteRule(
                sep[Style.Width] is { } w ? OdtMeasure.Points(w) ?? 0.5 : 0.5,
                sep[Style.Color] is { } c ? OdtMeasure.Colour(c) ?? 0xFF000000 : 0xFF000000,
                sep[Style.RelWidth] is { } rw ? OdtMeasure.Percent(rw) ?? 0.25 : 0.25,
                sep[Style.Adjustment] ?? "left",
                sep[Style.DistanceBeforeSep] is { } b ? OdtMeasure.Points(b) ?? 2 : 2,
                sep[Style.DistanceAfterSep] is { } a ? OdtMeasure.Points(a) ?? 2 : 2)
            : new OdtFootnoteRule(0.5, 0xFF000000, 0.25, "left", 2, 2);

        return new OdtPageLook
        {
            Width = said.Points(Fo.PageWidth) is > 0 and var width ? width : Usual.Width,
            Height = said.Points(Fo.PageHeight) is > 0 and var height ? height : Usual.Height,
            Box = OdtBoxLook.From(said, OdtBackdrop.Of(properties?.Element(Style.BackgroundImage))),
            BackgroundFull = said[Draw.BackgroundSize] == "full",
            Columns = OdtStyleSheet.Columned(properties?.Element(Style.Columns)),
            Header = Region(layout.Element(Style.HeaderStyle), header: true),
            Footer = Region(layout.Element(Style.FooterStyle), header: false),
            FootnotesAtMost = said.Points(Style.FootnoteMaxHeight) is > 0 and var most ? most : null,
            Mirrored = layout[Style.PageUsage] == "mirrored",
            Rule = rule,
        };
    }

    private static OdtRegionLook? Region(OdtElementNode? style, bool header)
    {
        if (style?.Element(Style.HeaderFooterProperties) is not { } properties) return null;

        var said = OdtProperties.Of(properties.Attributes);
        var box = OdtBoxLook.From(said);

        return new OdtRegionLook(
            said.Points(Svg.Height),
            said.Points(Fo.MinHeight) ?? 0,
            header ? box.MarginBottom : box.MarginTop,
            box with { MarginTop = 0, MarginBottom = 0 });
    }
}

/// <summary>
/// How a header or a footer is set: exactly how tall, or at least how tall, with the room between it and the page's body, and its own box.
/// </summary>
internal sealed record OdtRegionLook(double? Height, double MinHeight, double Spacing, OdtBoxLook Box)
{
    /// <summary>A header or footer its page's layout says nothing of: as tall as it is written, against the body, with no box.</summary>
    public static OdtRegionLook Bare { get; } = new(null, 0, 0, OdtBoxLook.None);
}

/// <summary>The line over a page's footnotes: how thick, its colour, how much of the page's width, where along, and the room above and below.</summary>
internal sealed record OdtFootnoteRule(double Width, uint Colour, double Share, string Adjustment, double Before, double After);
