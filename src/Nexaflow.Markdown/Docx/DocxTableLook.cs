namespace Nexaflow.Markdown.Docx;

/// <summary>The sides of a box something has a border, a margin or a width on — the start and end being left and right in a left-to-right document.</summary>
internal sealed record DocxSides<T>(T? Top, T? Start, T? Bottom, T? End) where T : class
{
    public static DocxSides<T> None { get; } = new(null, null, null, null);

    public DocxSides<T> Over(DocxSides<T>? under) => under is null ? this : new(Top ?? under.Top, Start ?? under.Start, Bottom ?? under.Bottom, End ?? under.End);

    /// <summary>The sides <paramref name="element"/> writes, each read by <paramref name="read"/>.</summary>
    public static DocxSides<T>? Of(DocxElement? element, Func<DocxElement?, T?> read) => element is null ? null : new(
        read(element.Child(DocxSpaces.W, "top")),
        read(element.Child(DocxSpaces.W, "start") ?? element.Child(DocxSpaces.W, "left")),
        read(element.Child(DocxSpaces.W, "bottom")),
        read(element.Child(DocxSpaces.W, "end") ?? element.Child(DocxSpaces.W, "right")));
}

/// <summary>How a table is set (<c>w:tblPr</c>), as a layer writes it or as its style and its own properties come to together.</summary>
internal sealed record DocxTableLook
{
    public string? Style { get; init; }
    public DocxWidth? Width { get; init; }

    /// <summary>Where the table stands across the room: <c>start</c>, <c>center</c>, <c>end</c>.</summary>
    public string? Justification { get; init; }
    public DocxWidth? Indent { get; init; }
    public DocxSides<DocxBorder>? Borders { get; init; }
    public DocxBorder? InsideHorizontal { get; init; }
    public DocxBorder? InsideVertical { get; init; }
    public DocxShade? Shade { get; init; }
    public DocxSides<DocxWidth>? CellMargins { get; init; }
    public DocxWidth? CellSpacing { get; init; }

    /// <summary><c>fixed</c> or <c>autofit</c>.</summary>
    public string? Layout { get; init; }
    public bool? RightToLeft { get; init; }

    /// <summary>Which of its style's conditional formats it takes: its first and last rows and columns, and banding.</summary>
    public DocxTableConditions? Conditions { get; init; }
    public int? RowBand { get; init; }
    public int? ColumnBand { get; init; }

    /// <summary>Where a table floating among the text round it stands.</summary>
    public DocxTablePlacing? Placing { get; init; }

    /// <summary>Whether, floating, it may stand over another table floating on its page (<c>w:tblOverlap</c>) — false where it is moved down past it.</summary>
    public bool? MayOverlap { get; init; }

    public DocxTableLook Over(DocxTableLook? under) => under is null ? this : new()
    {
        Style = Style ?? under.Style,
        Width = Width ?? under.Width,
        Justification = Justification ?? under.Justification,
        Indent = Indent ?? under.Indent,
        Borders = Borders?.Over(under.Borders) ?? under.Borders,
        InsideHorizontal = InsideHorizontal ?? under.InsideHorizontal,
        InsideVertical = InsideVertical ?? under.InsideVertical,
        Shade = Shade ?? under.Shade,
        CellMargins = CellMargins?.Over(under.CellMargins) ?? under.CellMargins,
        CellSpacing = CellSpacing ?? under.CellSpacing,
        Layout = Layout ?? under.Layout,
        RightToLeft = RightToLeft ?? under.RightToLeft,
        Conditions = Conditions ?? under.Conditions,
        RowBand = RowBand ?? under.RowBand,
        ColumnBand = ColumnBand ?? under.ColumnBand,
        Placing = Placing ?? under.Placing,
        MayOverlap = MayOverlap ?? under.MayOverlap,
    };

    public static DocxTableLook? Of(DocxElement? properties)
    {
        if (properties is null) return null;

        var look = new DocxTableLook();
        foreach (var property in properties.Elements())
        {
            if (property.Space != DocxSpaces.W) continue;

            look = property.Local switch
            {
                "tblStyle" => look with { Style = DocxValues.Val(property) },
                "tblW" => look with { Width = DocxWidth.Of(property) },
                "jc" => look with { Justification = DocxValues.Val(property) },
                "tblInd" => look with { Indent = DocxWidth.Of(property) },
                "tblBorders" => look with
                {
                    Borders = DocxSides<DocxBorder>.Of(property, DocxBorder.Of),
                    InsideHorizontal = DocxBorder.Of(property.Child(DocxSpaces.W, "insideH")),
                    InsideVertical = DocxBorder.Of(property.Child(DocxSpaces.W, "insideV")),
                },
                "shd" => look with { Shade = DocxShade.Of(property) },
                "tblCellMar" => look with { CellMargins = DocxSides<DocxWidth>.Of(property, DocxWidth.Of) },
                "tblCellSpacing" => look with { CellSpacing = DocxWidth.Of(property) },
                "tblLayout" => look with { Layout = property.Attribute(DocxSpaces.W, "type") },
                "bidiVisual" => look with { RightToLeft = DocxValues.Switch(property) },
                "tblLook" => look with { Conditions = DocxTableConditions.Of(property) },
                "tblStyleRowBandSize" => look with { RowBand = DocxValues.Integer(DocxValues.Val(property)) },
                "tblStyleColBandSize" => look with { ColumnBand = DocxValues.Integer(DocxValues.Val(property)) },
                "tblpPr" => look with { Placing = DocxTablePlacing.Of(property) },
                "tblOverlap" => look with { MayOverlap = DocxValues.Val(property) != "never" },
                _ => look,
            };
        }

        return look;
    }
}

/// <summary>Which conditional formats of its style a table takes (<c>w:tblLook</c>).</summary>
internal sealed record DocxTableConditions(bool FirstRow, bool LastRow, bool FirstColumn, bool LastColumn, bool RowBands, bool ColumnBands)
{
    public static DocxTableConditions Usual { get; } = new(true, false, true, false, true, false);

    public static DocxTableConditions Of(DocxElement look)
    {
        // Written as one hex mask in older documents, as switches of their own in newer.
        if (look.Attribute(DocxSpaces.W, "val") is { } mask && int.TryParse(mask, System.Globalization.NumberStyles.HexNumber, null, out var bits)
            && look.Attribute(DocxSpaces.W, "firstRow") is null)
            return new((bits & 0x20) != 0, (bits & 0x40) != 0, (bits & 0x80) != 0, (bits & 0x100) != 0, (bits & 0x200) == 0, (bits & 0x400) == 0);

        bool On(string name, bool usual) => look.Attribute(DocxSpaces.W, name) is { } written ? written is "1" or "true" or "on" : usual;

        return new(On("firstRow", true), On("lastRow", false), On("firstColumn", true), On("lastColumn", false), !On("noHBand", false), !On("noVBand", true));
    }
}

/// <summary>Where a floating table stands (<c>w:tblpPr</c>), and how far the text round it keeps from it.</summary>
internal sealed record DocxTablePlacing(string HorizontalAnchor, string VerticalAnchor, double? X, string? XAlign, double? Y, string? YAlign,
                                        double Left, double Right, double Top, double Bottom)
{
    public static DocxTablePlacing Of(DocxElement placing) => new(
        placing.Attribute(DocxSpaces.W, "horzAnchor") ?? "text", placing.Attribute(DocxSpaces.W, "vertAnchor") ?? "margin",
        DocxValues.Twips(placing.Attribute(DocxSpaces.W, "tblpX")), placing.Attribute(DocxSpaces.W, "tblpXSpec"),
        DocxValues.Twips(placing.Attribute(DocxSpaces.W, "tblpY")), placing.Attribute(DocxSpaces.W, "tblpYSpec"),
        DocxValues.Twips(placing.Attribute(DocxSpaces.W, "leftFromText")) ?? 0, DocxValues.Twips(placing.Attribute(DocxSpaces.W, "rightFromText")) ?? 0,
        DocxValues.Twips(placing.Attribute(DocxSpaces.W, "topFromText")) ?? 0, DocxValues.Twips(placing.Attribute(DocxSpaces.W, "bottomFromText")) ?? 0);
}

/// <summary>How a table's row is set (<c>w:trPr</c>).</summary>
internal sealed record DocxRowLook
{
    public double? Height { get; init; }

    /// <summary><c>atLeast</c>, <c>exact</c> or <c>auto</c>.</summary>
    public string? HeightRule { get; init; }

    /// <summary>Whether it is a heading row, set again at the top of every page the table runs onto.</summary>
    public bool? Header { get; init; }
    public bool? CantSplit { get; init; }
    public bool? Hidden { get; init; }
    public string? Justification { get; init; }
    public DocxWidth? CellSpacing { get; init; }
    public int? GridBefore { get; init; }
    public int? GridAfter { get; init; }
    public DocxWidth? WidthBefore { get; init; }
    public DocxWidth? WidthAfter { get; init; }

    public DocxRowLook Over(DocxRowLook? under) => under is null ? this : new()
    {
        Height = Height ?? under.Height,
        HeightRule = Height is not null ? HeightRule ?? "atLeast" : HeightRule ?? under.HeightRule,
        Header = Header ?? under.Header,
        CantSplit = CantSplit ?? under.CantSplit,
        Hidden = Hidden ?? under.Hidden,
        Justification = Justification ?? under.Justification,
        CellSpacing = CellSpacing ?? under.CellSpacing,
        GridBefore = GridBefore ?? under.GridBefore,
        GridAfter = GridAfter ?? under.GridAfter,
        WidthBefore = WidthBefore ?? under.WidthBefore,
        WidthAfter = WidthAfter ?? under.WidthAfter,
    };

    public static DocxRowLook? Of(DocxElement? properties)
    {
        if (properties is null) return null;

        var look = new DocxRowLook();
        foreach (var property in properties.Elements())
        {
            if (property.Space != DocxSpaces.W) continue;

            look = property.Local switch
            {
                "trHeight" => look with { Height = DocxValues.Twips(DocxValues.Val(property)), HeightRule = property.Attribute(DocxSpaces.W, "hRule") ?? "atLeast" },
                "tblHeader" => look with { Header = DocxValues.Switch(property) },
                "cantSplit" => look with { CantSplit = DocxValues.Switch(property) },
                "hidden" => look with { Hidden = DocxValues.Switch(property) },
                "jc" => look with { Justification = DocxValues.Val(property) },
                "tblCellSpacing" => look with { CellSpacing = DocxWidth.Of(property) },
                "gridBefore" => look with { GridBefore = DocxValues.Integer(DocxValues.Val(property)) },
                "gridAfter" => look with { GridAfter = DocxValues.Integer(DocxValues.Val(property)) },
                "wBefore" => look with { WidthBefore = DocxWidth.Of(property) },
                "wAfter" => look with { WidthAfter = DocxWidth.Of(property) },
                _ => look,
            };
        }

        return look;
    }
}

/// <summary>How a table's cell is set (<c>w:tcPr</c>).</summary>
internal sealed record DocxCellLook
{
    public DocxWidth? Width { get; init; }

    /// <summary>How many of the table's grid columns it spans.</summary>
    public int? Span { get; init; }

    /// <summary><c>restart</c> where a cell merged down starts, <c>continue</c> in a cell the one above is merged over.</summary>
    public string? VerticalMerge { get; init; }
    public string? HorizontalMerge { get; init; }
    public DocxSides<DocxBorder>? Borders { get; init; }
    public DocxBorder? InsideHorizontal { get; init; }
    public DocxBorder? InsideVertical { get; init; }
    public DocxBorder? DiagonalDown { get; init; }
    public DocxBorder? DiagonalUp { get; init; }
    public DocxShade? Shade { get; init; }
    public bool? NoWrap { get; init; }
    public DocxSides<DocxWidth>? Margins { get; init; }

    /// <summary>Which way its lines run: <c>lrTb</c>, <c>tbRl</c>, <c>btLr</c> and the rest.</summary>
    public string? TextDirection { get; init; }
    public bool? FitText { get; init; }

    /// <summary><c>top</c>, <c>center</c> or <c>bottom</c>.</summary>
    public string? VerticalAlign { get; init; }
    public bool? HideMark { get; init; }

    public DocxCellLook Over(DocxCellLook? under) => under is null ? this : new()
    {
        Width = Width ?? under.Width,
        Span = Span ?? under.Span,
        VerticalMerge = VerticalMerge ?? under.VerticalMerge,
        HorizontalMerge = HorizontalMerge ?? under.HorizontalMerge,
        Borders = Borders?.Over(under.Borders) ?? under.Borders,
        InsideHorizontal = InsideHorizontal ?? under.InsideHorizontal,
        InsideVertical = InsideVertical ?? under.InsideVertical,
        DiagonalDown = DiagonalDown ?? under.DiagonalDown,
        DiagonalUp = DiagonalUp ?? under.DiagonalUp,
        Shade = Shade ?? under.Shade,
        NoWrap = NoWrap ?? under.NoWrap,
        Margins = Margins?.Over(under.Margins) ?? under.Margins,
        TextDirection = TextDirection ?? under.TextDirection,
        FitText = FitText ?? under.FitText,
        VerticalAlign = VerticalAlign ?? under.VerticalAlign,
        HideMark = HideMark ?? under.HideMark,
    };

    public static DocxCellLook? Of(DocxElement? properties)
    {
        if (properties is null) return null;

        var look = new DocxCellLook();
        foreach (var property in properties.Elements())
        {
            if (property.Space != DocxSpaces.W) continue;

            look = property.Local switch
            {
                "tcW" => look with { Width = DocxWidth.Of(property) },
                "gridSpan" => look with { Span = DocxValues.Integer(DocxValues.Val(property)) },
                "vMerge" => look with { VerticalMerge = DocxValues.Val(property) ?? "continue" },
                "hMerge" => look with { HorizontalMerge = DocxValues.Val(property) ?? "continue" },
                "tcBorders" => look with
                {
                    Borders = DocxSides<DocxBorder>.Of(property, DocxBorder.Of),
                    InsideHorizontal = DocxBorder.Of(property.Child(DocxSpaces.W, "insideH")),
                    InsideVertical = DocxBorder.Of(property.Child(DocxSpaces.W, "insideV")),
                    DiagonalDown = DocxBorder.Of(property.Child(DocxSpaces.W, "tl2br")),
                    DiagonalUp = DocxBorder.Of(property.Child(DocxSpaces.W, "tr2bl")),
                },
                "shd" => look with { Shade = DocxShade.Of(property) },
                "noWrap" => look with { NoWrap = DocxValues.Switch(property) },
                "tcMar" => look with { Margins = DocxSides<DocxWidth>.Of(property, DocxWidth.Of) },
                "textDirection" => look with { TextDirection = DocxValues.Val(property) },
                "tcFitText" => look with { FitText = DocxValues.Switch(property) },
                "vAlign" => look with { VerticalAlign = DocxValues.Val(property) },
                "hideMark" => look with { HideMark = DocxValues.Switch(property) },
                _ => look,
            };
        }

        return look;
    }
}
