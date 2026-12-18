using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Notebook.Models;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Notebook.ViewModels;

/// <summary>
/// The Notebook page's view-model: the notebook read (<see cref="NotebookDocument"/>) shown as its cells in order, the outline of what its
/// code declares beside them, the zoom its text is drawn at, and the assistant's reads of it. A notebook is a structured cell document, not a
/// flat source file — it gets its own feature rather than riding the code editor.
/// </summary>
public sealed partial class NotebookViewModel : ObservableObject, IPageViewModel, ILoadsWhenUsed
{
    private readonly IShellServices _shell;

    /// <summary>The runtime's file system the notebook is read through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>The notebook as read, which the assistant's reads answer from; empty until it has been.</summary>
    private NotebookDocument _notebook = NotebookDocument.Empty;

    /// <summary>The one read of the file, however many times the page asks for it.</summary>
    private Task? _loading;

    public NotebookViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs)
    {
        FilePath = filePath;
        _shell   = shell;
        _vfs     = vfs;
    }

    public string FilePath { get; }
    public string FileName => _vfs.GetDisplayName(FilePath);

    /// <summary>The cells in notebook order, made once the file is read.</summary>
    [ObservableProperty] private IReadOnlyList<NotebookCellViewModel> _cells = [];

    /// <summary>What the code cells declare, each line going to its cell (<see cref="NotebookOutline"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutline))]
    private IReadOnlyList<NotebookOutlineEntry> _outline = [];

    /// <summary>Whether there is an outline to show — a notebook that declares nothing gets no empty column.</summary>
    public bool HasOutline => Outline.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))] private bool _isLoaded;

    /// <summary>This tab's zoom over the shell's text size, which every cell is drawn at.</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>A cell is to be brought to the top of the page — one the outline went to. The 0-based index of the cell.</summary>
    public event Action<int>? CellShowRequested;

    /// <summary>
    /// Reads and parses the notebook away from the page's thread, then shows its cells and outline. Asked as often as the page likes — the
    /// file is read once.
    /// </summary>
    public Task EnsureLoadedAsync() => _loading ??= ReadAsync();

    private async Task ReadAsync()
    {
        // Read through the runtime's file system, so an .ipynb inside a disk image, an archive or on a location resolves.
        var notebook = await NotebookDocument.ReadAsync(_vfs, FilePath).ConfigureAwait(true);
        if (notebook is null)
        {
            IsLoaded = true;
            return;
        }

        var outline = await Task.Run(() => NotebookOutline.Of(notebook)).ConfigureAwait(true);

        // Hits are cell positions, so new cells invalidate every one of them.
        ClearSearch();

        var beside = new DocumentPictures(_vfs, Path.GetDirectoryName(FilePath));
        _notebook = notebook;
        Cells     = [.. notebook.Cells.Select(cell => NotebookCellViewModel.For(cell, notebook.GrammarId, beside))];
        Outline   = outline;
        IsLoaded  = true;
    }

    /// <summary>Goes to the cell an outline line names: the cell brought to the top of the page.</summary>
    [RelayCommand]
    private void ShowOutlineEntry(NotebookOutlineEntry? entry)
    {
        if (entry is null || entry.CellIndex < 0 || entry.CellIndex >= Cells.Count) return;
        CellShowRequested?.Invoke(entry.CellIndex);
    }

    // ── IPageViewModel: AI surface ────────────────────────────────────────

    /// <summary>
    /// Parsing happens after the tab paints, so a notebook pinned as context the instant it opens would
    /// otherwise report the empty stub — "python kernel, 0 code cells, 0 markdown cells" — as if that were
    /// the file. Gating on the load holds the send until there is something true to say.
    /// </summary>
    public bool IsContextReady => IsLoaded;

    public string GetContext() => NotebookTranscript.Account(FileName, _notebook);

    /// <summary>The notebook file is this page's scope boundary — required now the page exposes tools.</summary>
    public string? GetSecurityContext() => FilePath;

    /// <summary>The notebook this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public string? GetAiSystemPromptGuidance() =>
        "This is a read-only Jupyter notebook viewer: you can read cell source and any stored outputs, "
      + "but cells cannot be executed or edited here.";

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // Pure reads over the notebook as read — an immutable record, so no dispatcher marshaling.
        new DelegateClientTool(
            "read_notebook",
            "Read the entire notebook as text: every cell in order with its 1-based index, kind "
          + "(code/markdown/raw), full source, and any stored outputs (stream/result/error text; image "
          + "outputs are noted by MIME type only).",
            [],
            ToolSafety.SafeOperation,
            (arguments, ct) =>
            {
                var notebook = _notebook;
                if (notebook.Cells.Count == 0)
                    return Task.FromResult(ToolResult.Error("The notebook is empty or not loaded."));
                return Task.FromResult(ToolResult.Ok($"read {notebook.Cells.Count} cell(s)", NotebookTranscript.Whole(notebook)));
            }),
        new DelegateClientTool(
            "read_cell",
            "Read a single cell by its 1-based index: its kind, full source, and any stored outputs.",
            [new ClientToolParameter("index", "1-based cell index.", Required: true, Type: "number")],
            ToolSafety.SafeOperation,
            (arguments, ct) =>
            {
                var cells = _notebook.Cells;
                int index = ToolArgs.Int(arguments, "index", 0);
                if (index < 1 || index > cells.Count)
                    return Task.FromResult(ToolResult.Error(
                        $"Cell {index} is out of range — the notebook has {cells.Count} cell(s)."));
                return Task.FromResult(ToolResult.Ok($"read cell {index}", NotebookTranscript.Cell(index, cells[index - 1])));
            }),
    ];
}
