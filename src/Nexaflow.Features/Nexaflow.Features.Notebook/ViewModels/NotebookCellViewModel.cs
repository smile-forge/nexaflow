using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Notebook.Models;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Features.Notebook.ViewModels;

/// <summary>
/// One cell as the page shows it. What every cell has is here — its kind, its source, and what a "?" search marked in it; what each kind
/// shows besides is its own type's, which is what picks the template that draws it (<see cref="MarkdownCellViewModel"/>,
/// <see cref="SourceCellViewModel"/>).
/// </summary>
public abstract partial class NotebookCellViewModel : ObservableObject
{
    protected NotebookCellViewModel(NotebookCell cell)
    {
        Kind   = cell.Kind;
        Source = cell.Source.TrimEnd('\n');
    }

    /// <summary>The view-model of <paramref name="cell"/>: markdown rendered, code and raw cells shown as written.</summary>
    /// <param name="grammarId">The kernel's grammar, which a code cell is coloured by.</param>
    /// <param name="besideNotebook">The pictures beside the notebook, which a markdown cell's names are read against.</param>
    public static NotebookCellViewModel For(NotebookCell cell, string grammarId, IContentPictures besideNotebook) =>
        cell.Kind == NotebookCellKind.Markdown
            ? new MarkdownCellViewModel(cell, besideNotebook)
            : new SourceCellViewModel(cell, grammarId);

    public NotebookCellKind Kind { get; }

    /// <summary>What the cell says, as the page shows it — and as a search's offsets count.</summary>
    public string Source { get; }

    public bool IsCode     => Kind == NotebookCellKind.Code;
    public bool IsMarkdown => Kind == NotebookCellKind.Markdown;

    // ── "?" page search ───────────────────────────────────────────────────────

    /// <summary>True when a page search matched somewhere in this cell — the cell is the unit the page steps through, so it is what gets
    /// marked.</summary>
    [ObservableProperty] private bool _isSearchHit;

    /// <summary>True for the hit cell the search stands on: its first match is the one picked out.</summary>
    [ObservableProperty] private bool _isCurrentHit;

    /// <summary>Matched spans within <see cref="Source"/>, marked where they are drawn — in a code cell's text and in a markdown cell's
    /// rendered prose alike, since the page draws both from the source.</summary>
    [ObservableProperty] private IReadOnlyList<(int Offset, int Length)> _searchSpans = [];
}

/// <summary>A markdown cell: its markdown rendered, with the pictures it names.</summary>
public sealed class MarkdownCellViewModel : NotebookCellViewModel
{
    internal MarkdownCellViewModel(NotebookCell cell, IContentPictures besideNotebook) : base(cell) =>
        Pictures = cell.Attachments.Count == 0 ? besideNotebook : new NotebookPictures(cell.Attachments, besideNotebook);

    /// <summary>Where the pictures the cell names come from: those it carries, then those beside the notebook.</summary>
    public IContentPictures Pictures { get; }
}

/// <summary>
/// A cell shown as written: a code cell coloured by the kernel's grammar, with its execution label (<c>In [3]</c> / <c>In [ ]</c>) and the
/// outputs stored with it; a raw cell as plain text.
/// </summary>
public sealed class SourceCellViewModel : NotebookCellViewModel
{
    internal SourceCellViewModel(NotebookCell cell, string grammarId) : base(cell)
    {
        GrammarId = cell.Kind == NotebookCellKind.Code ? grammarId : null;
        Label     = cell.Kind == NotebookCellKind.Code ? Str.Format("Notebook.Cell.InputLabelFormat", cell.ExecutionCount?.ToString() ?? " ") : "";
        Outputs   = [.. cell.Outputs.Where(output => !output.StandsInForPicture)];
    }

    /// <summary>The grammar the source is coloured by; null for a raw cell, which is not code.</summary>
    public string? GrammarId { get; }

    /// <summary>What the text surface lays the source out as: the kernel's language, or plain text for a raw cell.</summary>
    public string WrittenIn => GrammarId ?? ContentLanguages.AsTyped;

    /// <summary>The execution label, or empty for a raw cell.</summary>
    public string Label { get; }

    /// <summary>The outputs stored with the cell, as the page draws them — a picture's text stand-in left to readers of text.</summary>
    public IReadOnlyList<NotebookOutput> Outputs { get; }

    public bool HasOutputs => Outputs.Count > 0;
}
