namespace Nexaflow.Markdown.Docx;

/// <summary>One style of a document's styles part (<c>w:style</c>): what it is for, what it is built on, and each layer of formatting it writes.</summary>
internal sealed record DocxStyle(string Id, string Type, string? Name, string? BasedOn, string? Next, string? Link, bool IsDefault)
{
    public DocxParagraphLook? Paragraph { get; init; }
    public DocxRunLook? Run { get; init; }
    public DocxTableLook? Table { get; init; }
    public DocxRowLook? Row { get; init; }
    public DocxCellLook? Cell { get; init; }

    /// <summary>A table style's conditional formats, by the part of the table each is for: <c>firstRow</c>, <c>band1Horz</c>, <c>nwCell</c>…</summary>
    public IReadOnlyDictionary<string, DocxStyleCondition> Conditions { get; init; } = new Dictionary<string, DocxStyleCondition>();

    public static DocxStyle Of(DocxElement style)
    {
        var conditions = new Dictionary<string, DocxStyleCondition>(StringComparer.Ordinal);
        foreach (var condition in style.Elements(DocxSpaces.W, "tblStylePr"))
            if (condition.Attribute(DocxSpaces.W, "type") is { } type)
                conditions[type] = new DocxStyleCondition(
                    DocxParagraphLook.Of(condition.Child(DocxSpaces.W, "pPr")), DocxRunLook.Of(condition.Child(DocxSpaces.W, "rPr")),
                    DocxTableLook.Of(condition.Child(DocxSpaces.W, "tblPr")), DocxRowLook.Of(condition.Child(DocxSpaces.W, "trPr")),
                    DocxCellLook.Of(condition.Child(DocxSpaces.W, "tcPr")));

        return new DocxStyle(
            style.Attribute(DocxSpaces.W, "styleId") ?? string.Empty,
            style.Attribute(DocxSpaces.W, "type") ?? "paragraph",
            DocxValues.Val(style.Child(DocxSpaces.W, "name")),
            DocxValues.Val(style.Child(DocxSpaces.W, "basedOn")),
            DocxValues.Val(style.Child(DocxSpaces.W, "next")),
            DocxValues.Val(style.Child(DocxSpaces.W, "link")),
            style.Attribute(DocxSpaces.W, "default") is "1" or "true" or "on")
        {
            Paragraph = DocxParagraphLook.Of(style.Child(DocxSpaces.W, "pPr")),
            Run = DocxRunLook.Of(style.Child(DocxSpaces.W, "rPr")),
            Table = DocxTableLook.Of(style.Child(DocxSpaces.W, "tblPr")),
            Row = DocxRowLook.Of(style.Child(DocxSpaces.W, "trPr")),
            Cell = DocxCellLook.Of(style.Child(DocxSpaces.W, "tcPr")),
            Conditions = conditions,
        };
    }
}

/// <summary>What a table style writes for one part of a table.</summary>
internal sealed record DocxStyleCondition(DocxParagraphLook? Paragraph, DocxRunLook? Run, DocxTableLook? Table, DocxRowLook? Row, DocxCellLook? Cell);

/// <summary>
/// A document's styles (<c>w:styles</c>): its defaults, and every style by its id — and how they come together on a paragraph, a run, a
/// table and a cell, in the order ISO/IEC 29500-1 17.7.2 lays them: the defaults, the table's style, the paragraph's style, the list's
/// level, the run's style, and what is written on the thing itself.
/// </summary>
internal sealed class DocxStyles
{
    private readonly Dictionary<string, DocxStyle> _styles = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DocxParagraphLook? Paragraph, DocxRunLook? Run)> _chains = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DocxRunLook?> _characterChains = new(StringComparer.Ordinal);

    public static DocxStyles None { get; } = Of(null);

    /// <summary>What every paragraph and every run is set in before any style says otherwise.</summary>
    public DocxParagraphLook ParagraphDefaults { get; private init; } = new();

    public DocxRunLook RunDefaults { get; private init; } = new();

    public string? DefaultParagraphStyle { get; private set; }

    public string? DefaultCharacterStyle { get; private set; }

    public string? DefaultTableStyle { get; private set; }

    /// <summary>Every style, in the order the part writes them.</summary>
    public IReadOnlyList<DocxStyle> All { get; private init; } = [];

    public static DocxStyles Of(DocxElement? styles)
    {
        var defaults = styles?.Child(DocxSpaces.W, "docDefaults");
        var read = new DocxStyles
        {
            ParagraphDefaults = DocxParagraphLook.Of(defaults?.Child(DocxSpaces.W, "pPrDefault")?.Child(DocxSpaces.W, "pPr")) ?? new(),
            RunDefaults = DocxRunLook.Of(defaults?.Child(DocxSpaces.W, "rPrDefault")?.Child(DocxSpaces.W, "rPr")) ?? new(),
            All = [.. styles?.Elements(DocxSpaces.W, "style").Select(DocxStyle.Of) ?? []],
        };

        foreach (var style in read.All)
        {
            read._styles.TryAdd(style.Id, style);
            if (!style.IsDefault) continue;

            switch (style.Type)
            {
                case "paragraph": read.DefaultParagraphStyle ??= style.Id; break;
                case "character": read.DefaultCharacterStyle ??= style.Id; break;
                case "table": read.DefaultTableStyle ??= style.Id; break;
            }
        }

        return read;
    }

    /// <summary>The style <paramref name="id"/>, or null.</summary>
    public DocxStyle? this[string? id] => id is not null && _styles.TryGetValue(id, out var style) ? style : null;

    /// <summary>
    /// The styles <paramref name="id"/> is built on, the one built on nothing first and <paramref name="id"/> last — stopping where one is
    /// built on itself or on one already passed, which a document can write.
    /// </summary>
    public IReadOnlyList<DocxStyle> Chain(string? id)
    {
        var chain = new List<DocxStyle>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var style = this[id]; style is not null && seen.Add(style.Id); style = this[style.BasedOn]) chain.Add(style);

        chain.Reverse();
        return chain;
    }

    /// <summary>What a paragraph style comes to, built on everything it is built on: its paragraph layer and its run layer.</summary>
    public (DocxParagraphLook? Paragraph, DocxRunLook? Run) ParagraphStyle(string? id)
    {
        id ??= DefaultParagraphStyle;
        if (id is null) return (null, null);
        if (_chains.TryGetValue(id, out var known)) return known;

        DocxParagraphLook? paragraph = null;
        DocxRunLook? run = null;
        foreach (var style in Chain(id))
        {
            paragraph = style.Paragraph?.Over(paragraph) ?? paragraph;
            run = style.Run?.Over(run) ?? run;
        }

        return _chains[id] = (paragraph, run);
    }

    /// <summary>What a character style comes to, built on everything it is built on.</summary>
    public DocxRunLook? CharacterStyle(string? id)
    {
        id ??= DefaultCharacterStyle;
        if (id is null) return null;
        if (_characterChains.TryGetValue(id, out var known)) return known;

        DocxRunLook? run = null;
        foreach (var style in Chain(id)) run = style.Run?.Over(run) ?? run;

        return _characterChains[id] = run;
    }

    /// <summary>
    /// What a paragraph is set in: the defaults, under what its table's style gives the part of the table it is in, under its own style,
    /// under its list's level, under what is written on it.
    /// </summary>
    public DocxParagraphLook Paragraph(DocxParagraphLook? direct, DocxParagraphLook? table, DocxParagraphLook? level)
    {
        var styled = ParagraphStyle(direct?.Style).Paragraph;
        var look = ParagraphDefaults;
        if (table is not null) look = table.Over(look);
        if (styled is not null) look = styled.Over(look);
        if (level is not null) look = level.Over(look);
        if (direct is not null) look = direct.Over(look);

        return look;
    }

    /// <summary>
    /// What a run is set in: the defaults, under its table's style, its paragraph's style and its own style — the properties those turn
    /// over turned by each (<see cref="DocxRunLook.Toggled"/>) — under what is written on it.
    /// </summary>
    public DocxRunLook Run(DocxRunLook? direct, string? paragraphStyle, DocxRunLook? table)
    {
        var paragraph = ParagraphStyle(paragraphStyle).Run;
        var character = CharacterStyle(direct?.Style);

        var look = RunDefaults;
        foreach (var layer in (ReadOnlySpan<DocxRunLook?>)[table, paragraph, character])
            if (layer is not null) look = layer.Untoggled().Over(look).Toggled(layer);

        return direct?.Over(look) ?? look;
    }

    /// <summary>
    /// What a table's style gives a cell standing at <paramref name="row"/>, <paramref name="column"/> of a table
    /// <paramref name="rows"/> by <paramref name="columns"/>: its whole-table layer, then each condition it is in, in the order Word lays them.
    /// </summary>
    public DocxStyleCondition TableCell(string? id, DocxTableConditions taken, int row, int column, int rows, int columns, int rowBand, int columnBand,
                                        int headerRows)
    {
        id ??= DefaultTableStyle;
        DocxParagraphLook? paragraph = null;
        DocxRunLook? run = null;
        DocxTableLook? table = null;
        DocxRowLook? rowLook = null;
        DocxCellLook? cell = null;

        var chain = Chain(id);
        foreach (var style in chain)
        {
            paragraph = style.Paragraph?.Over(paragraph) ?? paragraph;
            run = style.Run?.Over(run) ?? run;
            table = style.Table?.Over(table) ?? table;
            rowLook = style.Row?.Over(rowLook) ?? rowLook;
            cell = style.Cell?.Over(cell) ?? cell;
        }

        foreach (var condition in Conditions(taken, row, column, rows, columns, Math.Max(1, rowBand), Math.Max(1, columnBand), headerRows))
            foreach (var style in chain)
                if (style.Conditions.TryGetValue(condition, out var layer))
                {
                    paragraph = layer.Paragraph?.Over(paragraph) ?? paragraph;
                    run = layer.Run?.Over(run) ?? run;
                    table = layer.Table?.Over(table) ?? table;
                    rowLook = layer.Row?.Over(rowLook) ?? rowLook;
                    cell = layer.Cell?.Over(cell) ?? cell;
                }

        return new DocxStyleCondition(paragraph, run, table, rowLook, cell);
    }

    /// <summary>The conditions a cell is in, the weakest first: bands, then columns, then rows, then corners.</summary>
    private static IEnumerable<string> Conditions(DocxTableConditions taken, int row, int column, int rows, int columns, int rowBand, int columnBand, int headerRows)
    {
        var first = taken.FirstRow && row < Math.Max(1, headerRows);
        var last = taken.LastRow && row == rows - 1;
        var firstColumn = taken.FirstColumn && column == 0;
        var lastColumn = taken.LastColumn && column == columns - 1;

        if (taken.ColumnBands && !firstColumn && !lastColumn)
        {
            var at = column - (taken.FirstColumn ? 1 : 0);
            yield return (at / columnBand) % 2 == 0 ? "band1Vert" : "band2Vert";
        }

        if (taken.RowBands && !first && !last)
        {
            var at = row - (taken.FirstRow ? Math.Max(1, headerRows) : 0);
            yield return (at / rowBand) % 2 == 0 ? "band1Horz" : "band2Horz";
        }

        if (firstColumn) yield return "firstCol";
        if (lastColumn) yield return "lastCol";
        if (first) yield return "firstRow";
        if (last) yield return "lastRow";

        if (first && firstColumn) yield return "nwCell";
        if (first && lastColumn) yield return "neCell";
        if (last && firstColumn) yield return "swCell";
        if (last && lastColumn) yield return "seCell";
    }
}
