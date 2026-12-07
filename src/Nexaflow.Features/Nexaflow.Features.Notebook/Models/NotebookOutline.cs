using System.Collections.Generic;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Syntax;

namespace Nexaflow.Features.Notebook.Models;

/// <summary>How deep an outline line stands: the cell that declares, what it declares, or a member of a type it declares.</summary>
public enum NotebookOutlineLevel { Cell, Declaration, Member }

/// <summary>
/// One line of a notebook's outline, and the cell it goes to: a code cell that declares something, a type or top-level function it declares,
/// or a member of that type.
/// </summary>
/// <param name="CellIndex">The 0-based position of the cell in the notebook.</param>
public sealed record NotebookOutlineEntry(int CellIndex, string Text, NotebookOutlineLevel Level) : IClipboardText
{
    /// <summary>A line copied out of the outline is its text — a signature, ready for the reader's own code.</summary>
    public string ClipboardText => Text;
    public bool IsCell => Level == NotebookOutlineLevel.Cell;

    public bool IsMember => Level == NotebookOutlineLevel.Member;
}

/// <summary>
/// A notebook's code structure: each code cell that declares something, then the types it declares with their members, then its top-level
/// functions — read from the decoded cell source by the shared tree-sitter structure extractor.
/// </summary>
public static class NotebookOutline
{
    /// <summary>The outline of <paramref name="notebook"/>, empty where none of its cells declares anything.</summary>
    public static IReadOnlyList<NotebookOutlineEntry> Of(NotebookDocument notebook)
    {
        var extractor = new CodeStructureExtractor();
        var entries = new List<NotebookOutlineEntry>();
        for (var index = 0; index < notebook.Cells.Count; index++)
        {
            var cell = notebook.Cells[index];
            if (cell.Kind != NotebookCellKind.Code) continue;

            var outline = extractor.Extract(notebook.GrammarId, cell.Source);
            if (!outline.HasContent) continue;

            entries.Add(new(index, Str.Format("Notebook.Outline.CellFormat", index + 1), NotebookOutlineLevel.Cell));
            foreach (var type in outline.Types)
            {
                entries.Add(new(index, type.Name, NotebookOutlineLevel.Declaration));
                foreach (var member in type.Members) entries.Add(new(index, member.Signature, NotebookOutlineLevel.Member));
            }
            foreach (var function in outline.TopLevel) entries.Add(new(index, function.Signature, NotebookOutlineLevel.Declaration));
        }
        return entries;
    }
}
