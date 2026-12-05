using System.Collections.ObjectModel;

using Nexaflow.Features.Common.ThisPc;

namespace Nexaflow.Shell.Controls;

/// <summary>A folder in the folder picker's tree.</summary>
internal sealed class FolderNodeViewModel : PickerNode<FolderNodeViewModel>
{
    private static readonly FolderNodeViewModel Placeholder = new("", "");

    private readonly string? _placeGlyph;

    public FolderNodeViewModel(string fullPath, string displayName, string? placeGlyph = null)
        : base(fullPath, displayName, fullPath.Length > 0 ? Placeholder : null)
    {
        _placeGlyph = placeGlyph;
    }

    /// <summary>Leading glyph; a root supplies its place's. Every other folder shows it only until the shell's icon arrives.</summary>
    public string Glyph => _placeGlyph ?? "📁 ";

    /// <summary>The path whose shell icon the row wears — none for a root, which keeps its place's glyph.</summary>
    public string IconPath => _placeGlyph is null ? FullPath : string.Empty;

    protected override IReadOnlyList<FolderNodeViewModel> ReadChildren(string path) =>
    [
        .. Directory.EnumerateDirectories(path)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(dir => (Dir: dir, Name: Path.GetFileName(dir)))
                    .Where(entry => !string.IsNullOrEmpty(entry.Name))
                    .Select(entry => new FolderNodeViewModel(entry.Dir, entry.Name)),
    ];
}

/// <summary>The folder picker's roots: This PC's places.</summary>
internal sealed class FolderBrowserViewModel
{
    public FolderBrowserViewModel(WorkspaceRuntime? workspace = null, IReadOnlyList<ThisPcRow>? rows = null)
    {
        foreach (var row in rows ?? PickerRoots.For(workspace))
        {
            var root = new FolderNodeViewModel(row.Item.TargetPath, row.Item.Label, PickerRoots.GlyphFor(row.Item.Icon));
            Roots.Add(root);
            _ = PickerRoots.SettleAsync(Roots, root, row);
        }
    }

    public ObservableCollection<FolderNodeViewModel> Roots { get; } = [];
}
