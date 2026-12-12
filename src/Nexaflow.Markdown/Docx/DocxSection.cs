namespace Nexaflow.Markdown.Docx;

/// <summary>
/// How a section of a document is set on its pages (<c>w:sectPr</c>): the paper, the margins, the columns, the headers and footers it
/// names, where it starts, how its pages are numbered. Measures are in points.
/// </summary>
internal sealed record DocxSection
{
    /// <summary>Letter, in points — what a section says nothing of its paper is set on.</summary>
    public static DocxSection Usual { get; } = new();

    public double Width { get; init; } = 612;
    public double Height { get; init; } = 792;
    public bool Landscape { get; init; }

    public double Top { get; init; } = 72;
    public double Bottom { get; init; } = 72;
    public double Start { get; init; } = 72;
    public double End { get; init; } = 72;
    public double Header { get; init; } = 36;
    public double Footer { get; init; } = 36;
    public double Gutter { get; init; }

    /// <summary>Whether a top or bottom margin written negative is kept even where the header or footer reaches past it.</summary>
    public bool TopExact { get; init; }
    public bool BottomExact { get; init; }

    /// <summary>Its columns: their widths and the room after each, or one column the width of the text.</summary>
    public IReadOnlyList<(double Width, double Space)> Columns { get; init; } = [];
    public int ColumnCount { get; init; } = 1;
    public double ColumnSpace { get; init; } = 36;
    public bool ColumnsEqual { get; init; } = true;
    public bool ColumnSeparator { get; init; }

    /// <summary>Where it starts: <c>nextPage</c>, <c>continuous</c>, <c>evenPage</c>, <c>oddPage</c>, <c>nextColumn</c>.</summary>
    public string Begins { get; init; } = "nextPage";

    /// <summary>The headers and footers it names, by which pages each is for — <c>default</c>, <c>first</c>, <c>even</c> — and the relationship naming its part.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> Footers { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether its first page has a header and footer of its own.</summary>
    public bool TitlePage { get; init; }

    /// <summary>How its pages are numbered: in what (<c>decimal</c>, <c>lowerRoman</c>…), and from what, where it starts again.</summary>
    public string PageNumberFormat { get; init; } = "decimal";
    public int? PageNumberStart { get; init; }

    /// <summary>Where on its pages its text stands up and down: <c>top</c>, <c>center</c>, <c>both</c>, <c>bottom</c>.</summary>
    public string VerticalAlign { get; init; } = "top";

    public DocxPageBorders? Borders { get; init; }

    /// <summary>Lines numbered beside the text: every how many, from what, how far from it, and whether again on each page or section.</summary>
    public DocxLineNumbers? LineNumbers { get; init; }

    public bool RightToLeft { get; init; }

    /// <summary>The grid East Asian text is set on: its kind, and how far apart its lines stand.</summary>
    public string? GridKind { get; init; }
    public double? GridPitch { get; init; }

    /// <summary>The width text is set in: the paper less its margins and gutter.</summary>
    public double TextWidth => Math.Max(Width - Start - End - Gutter, 36);

    public static DocxSection Of(DocxElement? section)
    {
        if (section is null) return Usual;

        var read = Usual;
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        var footers = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var property in section.Elements())
        {
            if (property.Space != DocxSpaces.W) continue;

            switch (property.Local)
            {
                case "pgSz":
                    read = read with
                    {
                        Width = DocxValues.Twips(property.Attribute(DocxSpaces.W, "w")) ?? read.Width,
                        Height = DocxValues.Twips(property.Attribute(DocxSpaces.W, "h")) ?? read.Height,
                        Landscape = property.Attribute(DocxSpaces.W, "orient") == "landscape",
                    };
                    break;

                case "pgMar":
                    var top = DocxValues.Twips(property.Attribute(DocxSpaces.W, "top")) ?? read.Top;
                    var bottom = DocxValues.Twips(property.Attribute(DocxSpaces.W, "bottom")) ?? read.Bottom;
                    read = read with
                    {
                        Top = Math.Abs(top),
                        TopExact = top < 0,
                        Bottom = Math.Abs(bottom),
                        BottomExact = bottom < 0,
                        Start = DocxValues.Twips(property.Attribute(DocxSpaces.W, "left") ?? property.Attribute(DocxSpaces.W, "start")) ?? read.Start,
                        End = DocxValues.Twips(property.Attribute(DocxSpaces.W, "right") ?? property.Attribute(DocxSpaces.W, "end")) ?? read.End,
                        Header = DocxValues.Twips(property.Attribute(DocxSpaces.W, "header")) ?? read.Header,
                        Footer = DocxValues.Twips(property.Attribute(DocxSpaces.W, "footer")) ?? read.Footer,
                        Gutter = DocxValues.Twips(property.Attribute(DocxSpaces.W, "gutter")) ?? 0,
                    };
                    break;

                case "cols":
                    read = read with
                    {
                        ColumnCount = Math.Max(1, DocxValues.Integer(property.Attribute(DocxSpaces.W, "num")) ?? 1),
                        ColumnSpace = DocxValues.Twips(property.Attribute(DocxSpaces.W, "space")) ?? 36,
                        ColumnsEqual = property.Attribute(DocxSpaces.W, "equalWidth") is not ("0" or "false" or "off"),
                        ColumnSeparator = property.Attribute(DocxSpaces.W, "sep") is "1" or "true" or "on",
                        Columns = [.. property.Elements(DocxSpaces.W, "col").Select(column => (
                            DocxValues.Twips(column.Attribute(DocxSpaces.W, "w")) ?? 0,
                            DocxValues.Twips(column.Attribute(DocxSpaces.W, "space")) ?? 0))],
                    };
                    break;

                case "type":
                    read = read with { Begins = DocxValues.Val(property) ?? "nextPage" };
                    break;

                case "headerReference" when property.Attribute(DocxSpaces.R, "id") is { } id:
                    headers[property.Attribute(DocxSpaces.W, "type") ?? "default"] = id;
                    break;

                case "footerReference" when property.Attribute(DocxSpaces.R, "id") is { } id:
                    footers[property.Attribute(DocxSpaces.W, "type") ?? "default"] = id;
                    break;

                case "titlePg":
                    read = read with { TitlePage = DocxValues.Switch(property) == true };
                    break;

                case "pgNumType":
                    read = read with
                    {
                        PageNumberFormat = property.Attribute(DocxSpaces.W, "fmt") ?? "decimal",
                        PageNumberStart = DocxValues.Integer(property.Attribute(DocxSpaces.W, "start")),
                    };
                    break;

                case "vAlign":
                    read = read with { VerticalAlign = DocxValues.Val(property) ?? "top" };
                    break;

                case "pgBorders":
                    read = read with { Borders = DocxPageBorders.Of(property) };
                    break;

                case "lnNumType":
                    read = read with { LineNumbers = DocxLineNumbers.Of(property) };
                    break;

                case "bidi":
                    read = read with { RightToLeft = DocxValues.Switch(property) == true };
                    break;

                case "docGrid":
                    read = read with
                    {
                        GridKind = property.Attribute(DocxSpaces.W, "type"),
                        GridPitch = DocxValues.Twips(property.Attribute(DocxSpaces.W, "linePitch")),
                    };
                    break;
            }
        }

        return read with { Headers = headers, Footers = footers };
    }

    /// <summary>
    /// The columns its text is set in, each by where it starts from the text's start and how wide it is: equal ones sharing the width, else
    /// each as written.
    /// </summary>
    public IReadOnlyList<(double Start, double Width)> ColumnPlaces()
    {
        var width = TextWidth;
        if (!ColumnsEqual && Columns.Count > 0)
        {
            var places = new List<(double, double)>(Columns.Count);
            var at = 0.0;
            foreach (var (columnWidth, space) in Columns)
            {
                places.Add((at, columnWidth));
                at += columnWidth + space;
            }

            return places;
        }

        if (ColumnCount <= 1) return [(0, width)];

        var each = (width - (ColumnSpace * (ColumnCount - 1))) / ColumnCount;
        return [.. Enumerable.Range(0, ColumnCount).Select(column => (column * (each + ColumnSpace), Math.Max(each, 18)))];
    }

    /// <summary>The same section: the same paper, margins and columns, naming the same headers and footers, compared by what they are.</summary>
    public bool Equals(DocxSection? other) =>
        other is not null
        && Width == other.Width && Height == other.Height && Landscape == other.Landscape
        && Top == other.Top && Bottom == other.Bottom && Start == other.Start && End == other.End && Header == other.Header && Footer == other.Footer
        && Gutter == other.Gutter && TopExact == other.TopExact && BottomExact == other.BottomExact
        && Columns.SequenceEqual(other.Columns) && ColumnCount == other.ColumnCount && ColumnSpace == other.ColumnSpace
        && ColumnsEqual == other.ColumnsEqual && ColumnSeparator == other.ColumnSeparator && Begins == other.Begins
        && Same(Headers, other.Headers) && Same(Footers, other.Footers) && TitlePage == other.TitlePage
        && PageNumberFormat == other.PageNumberFormat && PageNumberStart == other.PageNumberStart && VerticalAlign == other.VerticalAlign
        && Equals(Borders, other.Borders) && Equals(LineNumbers, other.LineNumbers) && RightToLeft == other.RightToLeft
        && GridKind == other.GridKind && GridPitch == other.GridPitch;

    private static bool Same(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other) =>
        one.Count == other.Count && one.All(pair => other.TryGetValue(pair.Key, out var value) && value == pair.Value);

    public override int GetHashCode() => HashCode.Combine(Width, Height, Top, Start, ColumnCount, Begins);
}

/// <summary>Borders round a section's pages: each side, measured from the text or the page's edge, on which pages, and in front of or behind what.</summary>
internal sealed record DocxPageBorders(DocxSides<DocxBorder> Sides, string OffsetFrom, string Display, string ZOrder)
{
    public static DocxPageBorders Of(DocxElement borders) => new(
        DocxSides<DocxBorder>.Of(borders, DocxBorder.Of) ?? DocxSides<DocxBorder>.None,
        borders.Attribute(DocxSpaces.W, "offsetFrom") ?? "text",
        borders.Attribute(DocxSpaces.W, "display") ?? "allPages",
        borders.Attribute(DocxSpaces.W, "zOrder") ?? "front");
}

/// <summary>How a section's lines are numbered beside them.</summary>
internal sealed record DocxLineNumbers(int Every, int Start, double Distance, string Restart)
{
    public static DocxLineNumbers Of(DocxElement numbering) => new(
        Math.Max(1, DocxValues.Integer(numbering.Attribute(DocxSpaces.W, "countBy")) ?? 1),
        DocxValues.Integer(numbering.Attribute(DocxSpaces.W, "start")) ?? 0,
        DocxValues.Twips(numbering.Attribute(DocxSpaces.W, "distance")) ?? 18,
        numbering.Attribute(DocxSpaces.W, "restart") ?? "newPage");
}
