namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// A name in an OpenDocument as its namespaces say it: the namespace and the local name, whatever prefix a writer bound to the namespace.
/// Printed with the prefix the specification uses for it.
/// </summary>
internal readonly record struct OdtName(string Space, string Local)
{
    public override string ToString() => OdtNames.Prefix(Space) is { } prefix ? $"{prefix}:{Local}" : $"{{{Space}}}{Local}";
}

/// <summary>The namespaces of OpenDocument, and the names in them the stages, the builder and the edits read.</summary>
internal static class OdtNames
{
    public const string OfficeSpace = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    public const string StyleSpace = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    public const string TextSpace = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    public const string TableSpace = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    public const string DrawSpace = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    public const string FoSpace = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    public const string SvgSpace = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    public const string XlinkSpace = "http://www.w3.org/1999/xlink";
    public const string DcSpace = "http://purl.org/dc/elements/1.1/";
    public const string MetaSpace = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    public const string NumberSpace = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    public const string LoextSpace = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    public const string FormSpace = "urn:oasis:names:tc:opendocument:xmlns:form:1.0";
    public const string ConfigSpace = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";
    public const string FieldSpace = "urn:openoffice:names:experimental:ooo-ms-interop:xmlns:field:1.0";
    public const string XmlSpace = "http://www.w3.org/XML/1998/namespace";
    public const string XmlnsSpace = "http://www.w3.org/2000/xmlns/";

    /// <summary>The prefix the specification writes <paramref name="space"/> with, or null for a namespace it does not name.</summary>
    public static string? Prefix(string space) => space switch
    {
        OfficeSpace => "office",
        StyleSpace => "style",
        TextSpace => "text",
        TableSpace => "table",
        DrawSpace => "draw",
        FoSpace => "fo",
        SvgSpace => "svg",
        XlinkSpace => "xlink",
        DcSpace => "dc",
        MetaSpace => "meta",
        NumberSpace => "number",
        LoextSpace => "loext",
        FormSpace => "form",
        ConfigSpace => "config",
        FieldSpace => "field",
        XmlSpace => "xml",
        "" => null,
        _ => null,
    };

    /// <summary>The namespace a prefix is bound to before any document binds it: <c>xml</c> and <c>xmlns</c>, as XML binds them.</summary>
    public static string? Bound(string prefix) => prefix switch
    {
        "xml" => XmlSpace,
        "xmlns" => XmlnsSpace,
        _ => null,
    };

    public static class Office
    {
        public static readonly OdtName Document = new(OfficeSpace, "document");
        public static readonly OdtName DocumentContent = new(OfficeSpace, "document-content");
        public static readonly OdtName DocumentStyles = new(OfficeSpace, "document-styles");
        public static readonly OdtName DocumentSettings = new(OfficeSpace, "document-settings");
        public static readonly OdtName Body = new(OfficeSpace, "body");
        public static readonly OdtName Text = new(OfficeSpace, "text");
        public static readonly OdtName Styles = new(OfficeSpace, "styles");
        public static readonly OdtName AutomaticStyles = new(OfficeSpace, "automatic-styles");
        public static readonly OdtName MasterStyles = new(OfficeSpace, "master-styles");
        public static readonly OdtName FontFaceDecls = new(OfficeSpace, "font-face-decls");
        public static readonly OdtName Annotation = new(OfficeSpace, "annotation");
        public static readonly OdtName AnnotationEnd = new(OfficeSpace, "annotation-end");
        public static readonly OdtName BinaryData = new(OfficeSpace, "binary-data");
        public static readonly OdtName Name = new(OfficeSpace, "name");
        public static readonly OdtName Meta = new(OfficeSpace, "meta");
        public static readonly OdtName Settings = new(OfficeSpace, "settings");
        public static readonly OdtName Scripts = new(OfficeSpace, "scripts");
        public static readonly OdtName Forms = new(OfficeSpace, "forms");

        public static readonly OdtName StringValue = new(OfficeSpace, "string-value");

        public static readonly OdtName ValueType = new(OfficeSpace, "value-type");
        public static readonly OdtName Value = new(OfficeSpace, "value");
        public static readonly OdtName DateValue = new(OfficeSpace, "date-value");
        public static readonly OdtName TimeValue = new(OfficeSpace, "time-value");
        public static readonly OdtName BooleanValue = new(OfficeSpace, "boolean-value");

        public static readonly OdtName Currency = new(OfficeSpace, "currency");
    }

    /// <summary>The settings a document keeps of how it is shown and edited, under <c>office:settings</c>.</summary>
    public static class Config
    {
        public static readonly OdtName ConfigItem = new(ConfigSpace, "config-item");
        public static readonly OdtName Name = new(ConfigSpace, "name");
    }

    /// <summary>The fields a Word document's form writes as marks in the text — a check box, a drop-down — as LibreOffice keeps them.</summary>
    public static class Field
    {
        public static readonly OdtName Fieldmark = new(FieldSpace, "fieldmark");
        public static readonly OdtName Param = new(FieldSpace, "param");
        public static readonly OdtName Type = new(FieldSpace, "type");
        public static readonly OdtName Name = new(FieldSpace, "name");
        public static readonly OdtName Value = new(FieldSpace, "value");
    }

    public static class Style
    {
        public static readonly OdtName StyleElement = new(StyleSpace, "style");
        public static readonly OdtName DefaultStyle = new(StyleSpace, "default-style");
        public static readonly OdtName TextProperties = new(StyleSpace, "text-properties");
        public static readonly OdtName ParagraphProperties = new(StyleSpace, "paragraph-properties");
        public static readonly OdtName TableProperties = new(StyleSpace, "table-properties");
        public static readonly OdtName TableColumnProperties = new(StyleSpace, "table-column-properties");
        public static readonly OdtName TableRowProperties = new(StyleSpace, "table-row-properties");
        public static readonly OdtName TableCellProperties = new(StyleSpace, "table-cell-properties");
        public static readonly OdtName GraphicProperties = new(StyleSpace, "graphic-properties");
        public static readonly OdtName SectionProperties = new(StyleSpace, "section-properties");
        public static readonly OdtName PageLayout = new(StyleSpace, "page-layout");
        public static readonly OdtName PageLayoutProperties = new(StyleSpace, "page-layout-properties");
        public static readonly OdtName HeaderStyle = new(StyleSpace, "header-style");
        public static readonly OdtName FooterStyle = new(StyleSpace, "footer-style");
        public static readonly OdtName HeaderFooterProperties = new(StyleSpace, "header-footer-properties");
        public static readonly OdtName MasterPage = new(StyleSpace, "master-page");
        public static readonly OdtName Header = new(StyleSpace, "header");
        public static readonly OdtName HeaderLeft = new(StyleSpace, "header-left");
        public static readonly OdtName HeaderFirst = new(StyleSpace, "header-first");
        public static readonly OdtName Footer = new(StyleSpace, "footer");
        public static readonly OdtName FooterLeft = new(StyleSpace, "footer-left");
        public static readonly OdtName FooterFirst = new(StyleSpace, "footer-first");
        public static readonly OdtName FontFace = new(StyleSpace, "font-face");
        public static readonly OdtName TabStops = new(StyleSpace, "tab-stops");
        public static readonly OdtName TabStop = new(StyleSpace, "tab-stop");
        public static readonly OdtName Columns = new(StyleSpace, "columns");
        public static readonly OdtName Column = new(StyleSpace, "column");
        public static readonly OdtName ColumnSep = new(StyleSpace, "column-sep");
        public static readonly OdtName ListLevelProperties = new(StyleSpace, "list-level-properties");
        public static readonly OdtName ListLevelLabelAlignment = new(StyleSpace, "list-level-label-alignment");
        public static readonly OdtName BackgroundImage = new(StyleSpace, "background-image");
        public static readonly OdtName DropCap = new(StyleSpace, "drop-cap");
        public static readonly OdtName FootnoteSep = new(StyleSpace, "footnote-sep");

        public static readonly OdtName Name = new(StyleSpace, "name");
        public static readonly OdtName DisplayName = new(StyleSpace, "display-name");
        public static readonly OdtName Family = new(StyleSpace, "family");
        public static readonly OdtName ParentStyleName = new(StyleSpace, "parent-style-name");
        public static readonly OdtName NextStyleName = new(StyleSpace, "next-style-name");
        public static readonly OdtName ListStyleName = new(StyleSpace, "list-style-name");
        public static readonly OdtName MasterPageName = new(StyleSpace, "master-page-name");
        public static readonly OdtName PageLayoutName = new(StyleSpace, "page-layout-name");
        public static readonly OdtName NextStyle = new(StyleSpace, "next-style-name");
        public static readonly OdtName DefaultOutlineLevel = new(StyleSpace, "default-outline-level");
        public static readonly OdtName FontName = new(StyleSpace, "font-name");
        public static readonly OdtName FontFamilyGeneric = new(StyleSpace, "font-family-generic");
        public static readonly OdtName TextUnderlineStyle = new(StyleSpace, "text-underline-style");
        public static readonly OdtName TextUnderlineType = new(StyleSpace, "text-underline-type");
        public static readonly OdtName TextUnderlineColor = new(StyleSpace, "text-underline-color");
        public static readonly OdtName TextLineThroughStyle = new(StyleSpace, "text-line-through-style");
        public static readonly OdtName TextLineThroughType = new(StyleSpace, "text-line-through-type");
        public static readonly OdtName TextPosition = new(StyleSpace, "text-position");
        public static readonly OdtName TextOutline = new(StyleSpace, "text-outline");
        public static readonly OdtName TextShadow = new(StyleSpace, "text-shadow");
        public static readonly OdtName FontRelief = new(StyleSpace, "font-relief");
        public static readonly OdtName TextScale = new(StyleSpace, "text-scale");
        public static readonly OdtName LineHeightAtLeast = new(StyleSpace, "line-height-at-least");
        public static readonly OdtName LineSpacing = new(StyleSpace, "line-spacing");
        public static readonly OdtName WritingMode = new(StyleSpace, "writing-mode");
        public static readonly OdtName VerticalAlign = new(StyleSpace, "vertical-align");
        public static readonly OdtName Position = new(StyleSpace, "position");
        public static readonly OdtName Type = new(StyleSpace, "type");
        public static readonly OdtName Char = new(StyleSpace, "char");
        public static readonly OdtName LeaderText = new(StyleSpace, "leader-text");
        public static readonly OdtName LeaderStyle = new(StyleSpace, "leader-style");
        public static readonly OdtName TabStopDistance = new(StyleSpace, "tab-stop-distance");
        public static readonly OdtName ColumnWidth = new(StyleSpace, "column-width");
        public static readonly OdtName RelColumnWidth = new(StyleSpace, "rel-column-width");
        public static readonly OdtName RelWidth = new(StyleSpace, "rel-width");
        public static readonly OdtName RowHeight = new(StyleSpace, "row-height");
        public static readonly OdtName MinRowHeight = new(StyleSpace, "min-row-height");
        public static readonly OdtName Width = new(StyleSpace, "width");
        public static readonly OdtName Height = new(StyleSpace, "height");
        public static readonly OdtName Color = new(StyleSpace, "color");
        public static readonly OdtName Style_ = new(StyleSpace, "style");
        public static readonly OdtName RelWidthPercent = new(StyleSpace, "rel-width");
        public static readonly OdtName Wrap = new(StyleSpace, "wrap");
        public static readonly OdtName HorizontalPos = new(StyleSpace, "horizontal-pos");
        public static readonly OdtName HorizontalRel = new(StyleSpace, "horizontal-rel");
        public static readonly OdtName VerticalPos = new(StyleSpace, "vertical-pos");
        public static readonly OdtName VerticalRel = new(StyleSpace, "vertical-rel");
        public static readonly OdtName PrintOrientation = new(StyleSpace, "print-orientation");
        public static readonly OdtName FootnoteMaxHeight = new(StyleSpace, "footnote-max-height");
        public static readonly OdtName DistanceBeforeSep = new(StyleSpace, "distance-before-sep");
        public static readonly OdtName DistanceAfterSep = new(StyleSpace, "distance-after-sep");
        public static readonly OdtName Adjustment = new(StyleSpace, "adjustment");
        public static readonly OdtName Lines = new(StyleSpace, "lines");
        public static readonly OdtName Length = new(StyleSpace, "length");
        public static readonly OdtName Distance = new(StyleSpace, "distance");
        public static readonly OdtName NumFormat = new(StyleSpace, "num-format");
        public static readonly OdtName NumPrefix = new(StyleSpace, "num-prefix");
        public static readonly OdtName NumSuffix = new(StyleSpace, "num-suffix");
        public static readonly OdtName NumLetterSync = new(StyleSpace, "num-letter-sync");
        public static readonly OdtName PageUsage = new(StyleSpace, "page-usage");
        public static readonly OdtName Display = new(StyleSpace, "display");
        public static readonly OdtName ShadowNone = new(StyleSpace, "shadow");
        public static readonly OdtName UseWindowFontColor = new(StyleSpace, "use-window-font-color");
        public static readonly OdtName PageNumber = new(StyleSpace, "page-number");
        public static readonly OdtName Repeat = new(StyleSpace, "repeat");
        public static readonly OdtName FilterName = new(StyleSpace, "filter-name");
        public static readonly OdtName RunThrough = new(StyleSpace, "run-through");
        public static readonly OdtName ShrinkToFit = new(StyleSpace, "shrink-to-fit");
        public static readonly OdtName DynamicSpacing = new(StyleSpace, "dynamic-spacing");

        /// <summary>The character a strike-through is written with, over every letter, instead of a line.</summary>
        public static readonly OdtName TextLineThroughText = new(StyleSpace, "text-line-through-text");

        /// <summary>How far words are turned in their line, counter-clockwise, in degrees.</summary>
        public static readonly OdtName TextRotationAngle = new(StyleSpace, "text-rotation-angle");

        public static readonly OdtName TextOverlineStyle = new(StyleSpace, "text-overline-style");
        public static readonly OdtName TextOverlineType = new(StyleSpace, "text-overline-type");
        public static readonly OdtName TextOverlineColor = new(StyleSpace, "text-overline-color");

        /// <summary>The data style a cell's or a control's value is written by.</summary>
        public static readonly OdtName DataStyleName = new(StyleSpace, "data-style-name");
    }

    public static class Fo
    {
        public static readonly OdtName FontSize = new(FoSpace, "font-size");
        public static readonly OdtName FontFamily = new(FoSpace, "font-family");
        public static readonly OdtName FontWeight = new(FoSpace, "font-weight");
        public static readonly OdtName FontStyle = new(FoSpace, "font-style");
        public static readonly OdtName FontVariant = new(FoSpace, "font-variant");
        public static readonly OdtName TextTransform = new(FoSpace, "text-transform");
        public static readonly OdtName Color = new(FoSpace, "color");
        public static readonly OdtName BackgroundColor = new(FoSpace, "background-color");
        public static readonly OdtName LetterSpacing = new(FoSpace, "letter-spacing");
        public static readonly OdtName TextShadow = new(FoSpace, "text-shadow");
        public static readonly OdtName TextAlign = new(FoSpace, "text-align");
        public static readonly OdtName TextAlignLast = new(FoSpace, "text-align-last");
        public static readonly OdtName TextIndent = new(FoSpace, "text-indent");
        public static readonly OdtName MarginLeft = new(FoSpace, "margin-left");
        public static readonly OdtName MarginRight = new(FoSpace, "margin-right");
        public static readonly OdtName MarginTop = new(FoSpace, "margin-top");
        public static readonly OdtName MarginBottom = new(FoSpace, "margin-bottom");
        public static readonly OdtName Margin = new(FoSpace, "margin");
        public static readonly OdtName LineHeight = new(FoSpace, "line-height");
        public static readonly OdtName Padding = new(FoSpace, "padding");
        public static readonly OdtName PaddingLeft = new(FoSpace, "padding-left");
        public static readonly OdtName PaddingRight = new(FoSpace, "padding-right");
        public static readonly OdtName PaddingTop = new(FoSpace, "padding-top");
        public static readonly OdtName PaddingBottom = new(FoSpace, "padding-bottom");
        public static readonly OdtName Border = new(FoSpace, "border");
        public static readonly OdtName BorderLeft = new(FoSpace, "border-left");
        public static readonly OdtName BorderRight = new(FoSpace, "border-right");
        public static readonly OdtName BorderTop = new(FoSpace, "border-top");
        public static readonly OdtName BorderBottom = new(FoSpace, "border-bottom");
        public static readonly OdtName BreakBefore = new(FoSpace, "break-before");
        public static readonly OdtName BreakAfter = new(FoSpace, "break-after");
        public static readonly OdtName KeepWithNext = new(FoSpace, "keep-with-next");
        public static readonly OdtName KeepTogether = new(FoSpace, "keep-together");
        public static readonly OdtName Widows = new(FoSpace, "widows");
        public static readonly OdtName Orphans = new(FoSpace, "orphans");
        public static readonly OdtName PageWidth = new(FoSpace, "page-width");
        public static readonly OdtName PageHeight = new(FoSpace, "page-height");
        public static readonly OdtName MinHeight = new(FoSpace, "min-height");
        public static readonly OdtName ColumnCount = new(FoSpace, "column-count");
        public static readonly OdtName ColumnGap = new(FoSpace, "column-gap");
        public static readonly OdtName StartIndent = new(FoSpace, "start-indent");
        public static readonly OdtName EndIndent = new(FoSpace, "end-indent");
        public static readonly OdtName Hyphenate = new(FoSpace, "hyphenate");
        public static readonly OdtName Clip = new(FoSpace, "clip");
        public static readonly OdtName MinWidth = new(FoSpace, "min-width");
        public static readonly OdtName Width = new(FoSpace, "width");
        public static readonly OdtName Height = new(FoSpace, "height");
        public static readonly OdtName WrapOption = new(FoSpace, "wrap-option");

        public static readonly OdtName Language = new(FoSpace, "language");
        public static readonly OdtName Country = new(FoSpace, "country");
        public static readonly OdtName HyphenationRemainCharCount = new(FoSpace, "hyphenation-remain-char-count");
        public static readonly OdtName HyphenationPushCharCount = new(FoSpace, "hyphenation-push-char-count");
        public static readonly OdtName HyphenationLadderCount = new(FoSpace, "hyphenation-ladder-count");
    }

    public static class Text
    {
        public static readonly OdtName P = new(TextSpace, "p");
        public static readonly OdtName H = new(TextSpace, "h");
        public static readonly OdtName Span = new(TextSpace, "span");

        public static readonly OdtName Meta = new(TextSpace, "meta");
        public static readonly OdtName A = new(TextSpace, "a");
        public static readonly OdtName S = new(TextSpace, "s");
        public static readonly OdtName Tab = new(TextSpace, "tab");
        public static readonly OdtName LineBreak = new(TextSpace, "line-break");
        public static readonly OdtName SoftPageBreak = new(TextSpace, "soft-page-break");
        public static readonly OdtName List = new(TextSpace, "list");
        public static readonly OdtName ListItem = new(TextSpace, "list-item");
        public static readonly OdtName ListHeader = new(TextSpace, "list-header");
        public static readonly OdtName NumberedParagraph = new(TextSpace, "numbered-paragraph");
        public static readonly OdtName Number = new(TextSpace, "number");
        public static readonly OdtName ListStyle = new(TextSpace, "list-style");
        public static readonly OdtName ListLevelStyleNumber = new(TextSpace, "list-level-style-number");
        public static readonly OdtName ListLevelStyleBullet = new(TextSpace, "list-level-style-bullet");
        public static readonly OdtName ListLevelStyleImage = new(TextSpace, "list-level-style-image");
        public static readonly OdtName OutlineStyle = new(TextSpace, "outline-style");
        public static readonly OdtName OutlineLevelStyle = new(TextSpace, "outline-level-style");
        public static readonly OdtName Section = new(TextSpace, "section");
        public static readonly OdtName Note = new(TextSpace, "note");
        public static readonly OdtName NoteCitation = new(TextSpace, "note-citation");
        public static readonly OdtName NoteBody = new(TextSpace, "note-body");
        public static readonly OdtName NotesConfiguration = new(TextSpace, "notes-configuration");
        public static readonly OdtName TrackedChanges = new(TextSpace, "tracked-changes");
        public static readonly OdtName ChangedRegion = new(TextSpace, "changed-region");
        public static readonly OdtName Insertion = new(TextSpace, "insertion");
        public static readonly OdtName Deletion = new(TextSpace, "deletion");
        public static readonly OdtName FormatChange = new(TextSpace, "format-change");
        public static readonly OdtName ChangeStart = new(TextSpace, "change-start");
        public static readonly OdtName ChangeEnd = new(TextSpace, "change-end");
        public static readonly OdtName Change = new(TextSpace, "change");
        public static readonly OdtName PageNumber = new(TextSpace, "page-number");
        public static readonly OdtName PageCount = new(TextSpace, "page-count");
        public static readonly OdtName TableOfContent = new(TextSpace, "table-of-content");
        public static readonly OdtName IndexBody = new(TextSpace, "index-body");
        public static readonly OdtName IndexTitle = new(TextSpace, "index-title");
        public static readonly OdtName SequenceDecls = new(TextSpace, "sequence-decls");
        public static readonly OdtName VariableDecls = new(TextSpace, "variable-decls");
        public static readonly OdtName UserFieldDecls = new(TextSpace, "user-field-decls");
        public static readonly OdtName Ruby = new(TextSpace, "ruby");
        public static readonly OdtName RubyBase = new(TextSpace, "ruby-base");
        public static readonly OdtName RubyText = new(TextSpace, "ruby-text");
        public static readonly OdtName Bookmark = new(TextSpace, "bookmark");
        public static readonly OdtName BookmarkStart = new(TextSpace, "bookmark-start");
        public static readonly OdtName BookmarkEnd = new(TextSpace, "bookmark-end");
        public static readonly OdtName Hidden = new(TextSpace, "hidden-text");
        public static readonly OdtName HiddenParagraph = new(TextSpace, "hidden-paragraph");
        public static readonly OdtName ConditionalText = new(TextSpace, "conditional-text");

        public static readonly OdtName StyleName = new(TextSpace, "style-name");
        public static readonly OdtName CondStyleName = new(TextSpace, "cond-style-name");
        public static readonly OdtName ClassNames = new(TextSpace, "class-names");
        public static readonly OdtName OutlineLevel = new(TextSpace, "outline-level");
        public static readonly OdtName IsListHeader = new(TextSpace, "is-list-header");
        public static readonly OdtName RestartNumbering = new(TextSpace, "restart-numbering");
        public static readonly OdtName StartValue = new(TextSpace, "start-value");
        public static readonly OdtName Placeholder = new(TextSpace, "placeholder");
        public static readonly OdtName C = new(TextSpace, "c");
        public static readonly OdtName ContinueNumbering = new(TextSpace, "continue-numbering");
        public static readonly OdtName ContinueList = new(TextSpace, "continue-list");
        public static readonly OdtName Level = new(TextSpace, "level");
        public static readonly OdtName BulletChar = new(TextSpace, "bullet-char");
        public static readonly OdtName BulletRelativeSize = new(TextSpace, "bullet-relative-size");
        public static readonly OdtName DisplayLevels = new(TextSpace, "display-levels");
        public static readonly OdtName ListLevelPositionAndSpaceMode = new(TextSpace, "list-level-position-and-space-mode");
        public static readonly OdtName SpaceBefore = new(TextSpace, "space-before");
        public static readonly OdtName MinLabelWidth = new(TextSpace, "min-label-width");
        public static readonly OdtName MinLabelDistance = new(TextSpace, "min-label-distance");
        public static readonly OdtName LabelFollowedBy = new(TextSpace, "label-followed-by");
        public static readonly OdtName ListTabStopPosition = new(TextSpace, "list-tab-stop-position");
        public static readonly OdtName NoteClass = new(TextSpace, "note-class");
        public static readonly OdtName Id = new(TextSpace, "id");
        public static readonly OdtName ChangeId = new(TextSpace, "change-id");
        public static readonly OdtName Display = new(TextSpace, "display");
        public static readonly OdtName IsHidden = new(TextSpace, "is-hidden");
        public static readonly OdtName SelectPage = new(TextSpace, "select-page");
        public static readonly OdtName PageAdjust = new(TextSpace, "page-adjust");
        public static readonly OdtName StartNumberingAt = new(TextSpace, "start-numbering-at");
        public static readonly OdtName FootnotesPosition = new(TextSpace, "footnotes-position");
        public static readonly OdtName DontBalanceTextColumns = new(TextSpace, "dont-balance-text-columns");
        public static readonly OdtName AnchorType = new(TextSpace, "anchor-type");
        public static readonly OdtName AnchorPageNumber = new(TextSpace, "anchor-page-number");
        public static readonly OdtName CitationStyleName = new(TextSpace, "citation-style-name");
        public static readonly OdtName CitationBodyStyleName = new(TextSpace, "citation-body-style-name");
        public static readonly OdtName DefaultStyleName = new(TextSpace, "default-style-name");
        public static readonly OdtName Name = new(TextSpace, "name");
        public static readonly OdtName ProtectionKey = new(TextSpace, "protection-key");
    }

    public static class Table
    {
        public static readonly OdtName TableElement = new(TableSpace, "table");
        public static readonly OdtName TableColumn = new(TableSpace, "table-column");
        public static readonly OdtName TableColumns = new(TableSpace, "table-columns");
        public static readonly OdtName TableColumnGroup = new(TableSpace, "table-column-group");
        public static readonly OdtName TableHeaderColumns = new(TableSpace, "table-header-columns");
        public static readonly OdtName TableRow = new(TableSpace, "table-row");
        public static readonly OdtName TableRows = new(TableSpace, "table-rows");
        public static readonly OdtName TableRowGroup = new(TableSpace, "table-row-group");
        public static readonly OdtName TableHeaderRows = new(TableSpace, "table-header-rows");
        public static readonly OdtName TableCell = new(TableSpace, "table-cell");
        public static readonly OdtName CoveredTableCell = new(TableSpace, "covered-table-cell");

        public static readonly OdtName StyleName = new(TableSpace, "style-name");
        public static readonly OdtName DefaultCellStyleName = new(TableSpace, "default-cell-style-name");
        public static readonly OdtName NumberColumnsRepeated = new(TableSpace, "number-columns-repeated");
        public static readonly OdtName NumberRowsRepeated = new(TableSpace, "number-rows-repeated");
        public static readonly OdtName NumberColumnsSpanned = new(TableSpace, "number-columns-spanned");
        public static readonly OdtName NumberRowsSpanned = new(TableSpace, "number-rows-spanned");
        public static readonly OdtName Align = new(TableSpace, "align");
        public static readonly OdtName BorderModel = new(TableSpace, "border-model");
        public static readonly OdtName Visibility = new(TableSpace, "visibility");
        public static readonly OdtName Name = new(TableSpace, "name");
    }

    public static class Draw
    {
        public static readonly OdtName Frame = new(DrawSpace, "frame");
        public static readonly OdtName Image = new(DrawSpace, "image");
        public static readonly OdtName TextBox = new(DrawSpace, "text-box");
        public static readonly OdtName Object = new(DrawSpace, "object");
        public static readonly OdtName ObjectOle = new(DrawSpace, "object-ole");
        public static readonly OdtName Rect = new(DrawSpace, "rect");
        public static readonly OdtName Ellipse = new(DrawSpace, "ellipse");
        public static readonly OdtName Circle = new(DrawSpace, "circle");
        public static readonly OdtName Line = new(DrawSpace, "line");
        public static readonly OdtName Polyline = new(DrawSpace, "polyline");
        public static readonly OdtName Polygon = new(DrawSpace, "polygon");
        public static readonly OdtName Path = new(DrawSpace, "path");
        public static readonly OdtName CustomShape = new(DrawSpace, "custom-shape");
        public static readonly OdtName EnhancedGeometry = new(DrawSpace, "enhanced-geometry");
        public static readonly OdtName Equation = new(DrawSpace, "equation");
        public static readonly OdtName G = new(DrawSpace, "g");
        public static readonly OdtName Connector = new(DrawSpace, "connector");
        public static readonly OdtName A = new(DrawSpace, "a");

        public static readonly OdtName StyleName = new(DrawSpace, "style-name");
        public static readonly OdtName TextStyleName = new(DrawSpace, "text-style-name");
        public static readonly OdtName Name = new(DrawSpace, "name");
        public static readonly OdtName ZIndex = new(DrawSpace, "z-index");
        public static readonly OdtName Transform = new(DrawSpace, "transform");
        public static readonly OdtName Points = new(DrawSpace, "points");
        public static readonly OdtName EnhancedPath = new(DrawSpace, "enhanced-path");
        public static readonly OdtName Modifiers = new(DrawSpace, "modifiers");
        public static readonly OdtName Formula = new(DrawSpace, "formula");
        public static readonly OdtName Type = new(DrawSpace, "type");
        public static readonly OdtName Fill = new(DrawSpace, "fill");
        public static readonly OdtName FillColor = new(DrawSpace, "fill-color");
        public static readonly OdtName Stroke = new(DrawSpace, "stroke");
        public static readonly OdtName Opacity = new(DrawSpace, "opacity");
        public static readonly OdtName MirrorHorizontal = new(DrawSpace, "mirror-horizontal");
        public static readonly OdtName MirrorVertical = new(DrawSpace, "mirror-vertical");
        public static readonly OdtName TextAreas = new(DrawSpace, "text-areas");

        public static readonly OdtName BackgroundSize = new(DrawSpace, "background-size");

        /// <summary>A form's control shown on the page — the element, and the attribute on it naming the control.</summary>
        public static readonly OdtName Control = new(DrawSpace, "control");

        public static readonly OdtName Gradient = new(DrawSpace, "gradient");
        public static readonly OdtName FillGradientName = new(DrawSpace, "fill-gradient-name");

        /// <summary>A gradient's shape — linear, axial, radial, ellipsoid, square, rectangular.</summary>
        public static readonly OdtName GradientStyle = new(DrawSpace, "style");
        public static readonly OdtName StartColor = new(DrawSpace, "start-color");
        public static readonly OdtName EndColor = new(DrawSpace, "end-color");
        public static readonly OdtName StartIntensity = new(DrawSpace, "start-intensity");
        public static readonly OdtName EndIntensity = new(DrawSpace, "end-intensity");
        public static readonly OdtName Angle = new(DrawSpace, "angle");
        public static readonly OdtName Border = new(DrawSpace, "border");
        public static readonly OdtName Cx = new(DrawSpace, "cx");
        public static readonly OdtName Cy = new(DrawSpace, "cy");
        public static readonly OdtName Shadow = new(DrawSpace, "shadow");
        public static readonly OdtName ShadowOffsetX = new(DrawSpace, "shadow-offset-x");
        public static readonly OdtName ShadowOffsetY = new(DrawSpace, "shadow-offset-y");
        public static readonly OdtName ShadowColor = new(DrawSpace, "shadow-color");
        public static readonly OdtName ShadowOpacity = new(DrawSpace, "shadow-opacity");
    }

    public static class Svg
    {
        public static readonly OdtName X = new(SvgSpace, "x");
        public static readonly OdtName Y = new(SvgSpace, "y");
        public static readonly OdtName Width = new(SvgSpace, "width");
        public static readonly OdtName Height = new(SvgSpace, "height");
        public static readonly OdtName X1 = new(SvgSpace, "x1");
        public static readonly OdtName Y1 = new(SvgSpace, "y1");
        public static readonly OdtName X2 = new(SvgSpace, "x2");
        public static readonly OdtName Y2 = new(SvgSpace, "y2");
        public static readonly OdtName Cx = new(SvgSpace, "cx");
        public static readonly OdtName Cy = new(SvgSpace, "cy");
        public static readonly OdtName R = new(SvgSpace, "r");
        public static readonly OdtName Rx = new(SvgSpace, "rx");
        public static readonly OdtName Ry = new(SvgSpace, "ry");
        public static readonly OdtName ViewBox = new(SvgSpace, "viewBox");
        public static readonly OdtName D = new(SvgSpace, "d");
        public static readonly OdtName FontFamily = new(SvgSpace, "font-family");
        public static readonly OdtName StrokeColor = new(SvgSpace, "stroke-color");
        public static readonly OdtName StrokeWidth = new(SvgSpace, "stroke-width");
        public static readonly OdtName StrokeOpacity = new(SvgSpace, "stroke-opacity");
        public static readonly OdtName Title = new(SvgSpace, "title");
        public static readonly OdtName Desc = new(SvgSpace, "desc");
    }

    public static class Xlink
    {
        public static readonly OdtName Href = new(XlinkSpace, "href");
    }

    public static class Dc
    {
        public static readonly OdtName Creator = new(DcSpace, "creator");
        public static readonly OdtName Date = new(DcSpace, "date");
        public static readonly OdtName Title = new(DcSpace, "title");
    }

    /// <summary>The names of the data styles a value is written by.</summary>
    public static class Number
    {
        public static readonly OdtName Style = new(NumberSpace, "style");
        public static readonly OdtName Textual = new(NumberSpace, "textual");
        public static readonly OdtName DecimalPlaces = new(NumberSpace, "decimal-places");
        public static readonly OdtName MinIntegerDigits = new(NumberSpace, "min-integer-digits");
        public static readonly OdtName Grouping = new(NumberSpace, "grouping");
    }

    public static class Form
    {
        public static readonly OdtName Id = new(FormSpace, "id");
        public static readonly OdtName Label = new(FormSpace, "label");
        public static readonly OdtName Value = new(FormSpace, "value");
        public static readonly OdtName CurrentValue = new(FormSpace, "current-value");
        public static readonly OdtName State = new(FormSpace, "state");
        public static readonly OdtName CurrentState = new(FormSpace, "current-state");
        public static readonly OdtName Selected = new(FormSpace, "selected");
        public static readonly OdtName CurrentSelected = new(FormSpace, "current-selected");
        public static readonly OdtName Dropdown = new(FormSpace, "dropdown");
        public static readonly OdtName Option = new(FormSpace, "option");
        public static readonly OdtName Properties = new(FormSpace, "properties");
        public static readonly OdtName Property = new(FormSpace, "property");
        public static readonly OdtName PropertyName = new(FormSpace, "property-name");
    }

    public static class Xml
    {
        public static readonly OdtName Id = new(XmlSpace, "id");
    }

    public static class Loext
    {
        public static readonly OdtName ContourColor = new(LoextSpace, "contour-color");

        public static readonly OdtName HyphenationNoCaps = new(LoextSpace, "hyphenation-no-caps");
        public static readonly OdtName HyphenationWordCharCount = new(LoextSpace, "hyphenation-word-char-count");
    }

    /// <summary>
    /// Whether a child of <c>office:body</c> named <paramref name="name"/> holds another kind of document's content — a spreadsheet's, a
    /// drawing's — rather than a text's. A text's is <c>office:text</c>; one a writer misnamed is read as a text's all the same, as an office suite reads it.
    /// </summary>
    public static bool OtherDocument(OdtName name) =>
        name.Space == OfficeSpace && name.Local is "spreadsheet" or "presentation" or "drawing" or "chart" or "image" or "database" or "formula";

    /// <summary>Whether <paramref name="name"/> is a frame or a shape — what stands in a line or on a page holding a flow of its own.</summary>
    public static bool Shaped(OdtName name) =>
        name == Draw.Frame || name == Draw.Rect || name == Draw.Ellipse || name == Draw.Circle || name == Draw.Line
        || name == Draw.Polyline || name == Draw.Polygon || name == Draw.Path || name == Draw.CustomShape || name == Draw.G
        || name == Draw.Connector || name == Draw.Control;
}
