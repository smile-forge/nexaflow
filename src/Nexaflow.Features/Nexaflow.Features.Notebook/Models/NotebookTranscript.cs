using System.Text;

namespace Nexaflow.Features.Notebook.Models;

/// <summary>
/// A notebook written out as text for a reader that has no page to look at — the assistant: a short account of it to keep in mind, every
/// cell in full with its stored outputs, or one cell. Pictures are named by their type, which is all text can say of them.
/// </summary>
public static class NotebookTranscript
{
    /// <summary>How many cells the account names a line of before it only counts the rest.</summary>
    private const int Previewed = 15;

    /// <summary>
    /// What the notebook is, in a few lines: its name, its kernel, how many cells of each kind, and the first line of each of the first
    /// cells — and where to read the rest.
    /// </summary>
    public static string Account(string fileName, NotebookDocument notebook)
    {
        var sb = new StringBuilder();
        sb.Append($"Jupyter notebook \"{fileName}\" ({notebook.GrammarId} kernel): "
                + $"{notebook.CodeCellCount} code cell(s), {notebook.MarkdownCellCount} markdown cell(s).");

        var cells = notebook.Cells;
        if (cells.Count > 0)
        {
            sb.Append("\nCells:");
            for (int i = 0; i < cells.Count && i < Previewed; i++)
                sb.Append($"\n  [{i + 1}] {KindName(cells[i].Kind)}: {FirstLine(cells[i].Source)}");
            if (cells.Count > Previewed)
                sb.Append($"\n  … (+{cells.Count - Previewed} more cell(s))");
        }

        sb.Append("\nUse read_notebook to read every cell's full source + outputs, or read_cell for one cell.");
        return sb.ToString();
    }

    /// <summary>Every cell, in order, as <see cref="Cell"/> writes one.</summary>
    public static string Whole(NotebookDocument notebook)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < notebook.Cells.Count; i++) Append(sb, i + 1, notebook.Cells[i]);
        return sb.ToString().TrimEnd();
    }

    /// <summary>One cell — a header with its 1-based number and kind, its source, then each stored output.</summary>
    public static string Cell(int number, NotebookCell cell)
    {
        var sb = new StringBuilder();
        Append(sb, number, cell);
        return sb.ToString().TrimEnd();
    }

    /// <summary>The line of <paramref name="source"/> that <paramref name="offset"/> stands on, trimmed — what makes a search hit judgeable
    /// without opening it.</summary>
    public static string LineAround(string source, int offset)
    {
        var start = source.LastIndexOf('\n', System.Math.Min(offset, source.Length - 1)) + 1;
        var end   = source.IndexOf('\n', start);
        var line  = (end < 0 ? source[start..] : source[start..end]).Trim();
        return line.Length <= 160 ? line : line[..160] + "…";
    }

    private static void Append(StringBuilder sb, int number, NotebookCell cell)
    {
        sb.Append("── Cell ").Append(number).Append(" (").Append(KindName(cell.Kind)).Append(") ──\n");
        sb.Append(cell.Source.TrimEnd('\n')).Append('\n');
        if (cell.Outputs.Count > 0)
        {
            sb.Append("Outputs:\n");
            foreach (var o in cell.Outputs)
            {
                sb.Append("  [").Append(OutputLabel(o.Kind)).Append("] ");
                if (o.Stream is { } stream) sb.Append('[').Append(stream).Append("] ");
                sb.Append(o.Text.Trim()).Append('\n');
            }
        }
        sb.Append('\n');
    }

    private static string KindName(NotebookCellKind kind) => kind switch
    {
        NotebookCellKind.Code     => "code",
        NotebookCellKind.Markdown => "markdown",
        _                         => "raw",
    };

    private static string OutputLabel(NotebookOutputKind kind) => kind switch
    {
        NotebookOutputKind.Stream => "stream",
        NotebookOutputKind.Text   => "result",
        NotebookOutputKind.Image  => "image",
        NotebookOutputKind.Error  => "error",
        _                         => "output",
    };

    /// <summary>First non-empty line of a cell's source, trimmed to one short line for the account.</summary>
    private static string FirstLine(string source, int max = 80)
    {
        foreach (var raw in source.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            return line.Length > max ? line[..max] + "…" : line;
        }
        return "(empty)";
    }
}
