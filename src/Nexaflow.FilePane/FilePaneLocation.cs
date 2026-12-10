using CommunityToolkit.Mvvm.ComponentModel;

namespace Nexaflow.FilePane;

/// <summary>
/// Where a pane is: the place open in it and what its owner said of it, and the folder its tree is rooted at.
/// <see cref="FilePaneNavigation"/> moves it; the listing, the tree and the pane's host read it.
/// </summary>
public sealed partial class FilePaneLocation : ObservableObject
{
    /// <summary>The place open — home included; null before the pane has gone anywhere.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CurrentPath), nameof(IsHome), nameof(InContainer), nameof(CanCreateHere))]
    private FilePaneFolder? _folder;

    /// <summary>The path of the place open; empty before the pane has gone anywhere.</summary>
    public string CurrentPath => Folder?.Path ?? string.Empty;

    /// <summary>The folder the tree is rooted at; empty when the pane was reached from home, whose tree is home's.</summary>
    public string RootPath { get; internal set; } = string.Empty;

    /// <summary>The pane shows home — the places it can go — rather than a folder.</summary>
    public bool IsHome => Folder?.IsHome ?? false;

    /// <summary>The place open is an archive or inside one: virtual, so nothing is made in it and nothing watches it.</summary>
    public bool InContainer => Folder?.InContainer ?? false;

    /// <summary>Whether "New" is offered where the pane is.</summary>
    public bool CanCreateHere => Folder is { IsHome: false, CanCreate: true };
}
