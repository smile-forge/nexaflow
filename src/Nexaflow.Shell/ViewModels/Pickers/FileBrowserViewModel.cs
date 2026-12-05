using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Nexaflow.Features.Common.ThisPc;

namespace Nexaflow.Shell.Controls;

/// <summary>A folder or a file in the file picker's tree.</summary>
internal sealed partial class FileNodeViewModel : PickerNode<FileNodeViewModel>
{
    private static readonly FileNodeViewModel Placeholder = new("", "", isDirectory: true, null);

    /// <summary>The extensions offered; null or empty offers any file.</summary>
    private readonly IReadOnlyList<string>? _extensions;

    /// <summary>Told when a file's tick changes; null unless the picker is choosing several files.</summary>
    private readonly Action<FileNodeViewModel>? _ticked;

    private readonly string? _glyphOverride;

    [ObservableProperty] private bool _isTicked;

    public FileNodeViewModel(string fullPath, string displayName, bool isDirectory, IReadOnlyList<string>? extensions, string? glyph = null,
                             Action<FileNodeViewModel>? ticked = null)
        : base(fullPath, displayName, isDirectory && fullPath.Length > 0 ? Placeholder : null)
    {
        IsDirectory    = isDirectory;
        _extensions    = extensions;
        _glyphOverride = glyph;
        _ticked        = ticked;
    }

    public bool IsDirectory { get; }

    /// <summary>A file in a picker choosing several carries a tick.</summary>
    public bool CanTick => _ticked is not null && !IsDirectory;

    /// <summary>Leading glyph; a provided root supplies its own so a cloud location reads as one. Every other row shows it only until
    /// the shell's icon arrives.</summary>
    public string Glyph => _glyphOverride ?? (IsDirectory ? "📁 " : "📄 ");

    /// <summary>The path whose shell icon the row wears — none for a root, which keeps its place's glyph.</summary>
    public string IconPath => _glyphOverride is null ? FullPath : string.Empty;

    partial void OnIsTickedChanged(bool value) => _ticked?.Invoke(this);

    private bool Matches(string file) =>
        _extensions is null || _extensions.Count == 0 || _extensions.Any(ext => file.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    /// <summary>Folders first, then the files the picker offers.</summary>
    protected override IReadOnlyList<FileNodeViewModel> ReadChildren(string path) =>
    [
        .. Directory.EnumerateDirectories(path)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(dir => (Path: dir, Name: Path.GetFileName(dir)))
                    .Where(entry => !string.IsNullOrEmpty(entry.Name))
                    .Select(entry => new FileNodeViewModel(entry.Path, entry.Name, isDirectory: true, _extensions, ticked: _ticked)),
        .. Directory.EnumerateFiles(path)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(file => (Path: file, Name: Path.GetFileName(file)))
                    .Where(entry => !string.IsNullOrEmpty(entry.Name) && Matches(entry.Path))
                    .Select(entry => new FileNodeViewModel(entry.Path, entry.Name, isDirectory: false, _extensions, ticked: _ticked)),
    ];
}

/// <summary>The file picker's roots: This PC's places.</summary>
internal sealed class FileBrowserViewModel
{
    public FileBrowserViewModel(IReadOnlyList<string>? extensions, WorkspaceRuntime? workspace = null, IReadOnlyList<ThisPcRow>? rows = null,
                                Action<FileNodeViewModel>? ticked = null)
    {
        foreach (var row in rows ?? PickerRoots.For(workspace))
        {
            var root = new FileNodeViewModel(row.Item.TargetPath, row.Item.Label, isDirectory: true, extensions,
                                             PickerRoots.GlyphFor(row.Item.Icon), ticked);
            Roots.Add(root);
            _ = PickerRoots.SettleAsync(Roots, root, row);
        }
    }

    public ObservableCollection<FileNodeViewModel> Roots { get; } = [];
}
