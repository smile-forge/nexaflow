using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using System;
using System.Collections.Generic;

namespace Nexaflow.Features.WindowsFileSystem.Model;

/// <summary>
/// One file-system tab, named in no UI toolkit: the file pane it shows — where it is, what it lists, moving about, what is
/// selected — and what the browser adds to it: making items, the actions a selection offers and what the assistant is given. A
/// view-model of any toolkit shows one of these; the client tools and the drop target act on it.
/// </summary>
public sealed class FileSystemModel
{
    /// <summary>How the browser lists a folder, remembered for every browser tab.</summary>
    public FileBrowsingConfig Browsing { get; }

    /// <summary>What the reader opens and goes into, which Smart reads; the one every tab of the runtime shares.</summary>
    public BrowsingHistory History { get; }

    /// <summary>The Smart view of a place, the list's arrangement while <see cref="FileBrowsingConfig.Smart"/> is on.</summary>
    public SmartArrangement Smart { get; }

    /// <summary>Whether this tab's list is arranged by Smart.</summary>
    public bool UsesSmart => Pane.Listing.Arrangement is not null;

    /// <summary>
    /// Raised when Smart or Hidden files is switched here — by its toggle or by the assistant — so the toggles show what is so.
    /// </summary>
    public event Action? ShowingChanged;

    /// <summary>Arranges this tab's list by Smart, or lists it plainly; remembered for every tab.</summary>
    public void UseSmart(bool on)
    {
        if (UsesSmart == on) return;
        Browsing.Smart           = on;
        Pane.Listing.Arrangement = on ? Smart : null;
        Shell.SaveFeatureConfig(Browsing);
        ShowingChanged?.Invoke();
    }

    /// <summary>Lists hidden and system files in this tab's list and tree, or leaves them out; remembered for every tab.</summary>
    public void UseHiddenFiles(bool on)
    {
        if (Pane.ShowsHidden == on) return;
        Pane.ShowsHidden         = on;
        Browsing.ShowHiddenFiles = on;
        Shell.SaveFeatureConfig(Browsing);
        ShowingChanged?.Invoke();
    }

    /// <summary>Going into a folder touches it, for Smart to show it among what the reader had lately in the place above.</summary>
    private void OnLocationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FilePaneLocation.CurrentPath) && Location.Folder is { IsHome: false } folder) History.Entered(folder.Path);
    }

    /// <summary>Whether a file of <paramref name="extension"/> opens in something of Nexaflow's own, the file map says — a command every file has is not one.</summary>
    private static bool HasViewer(string extension)
        => FileMapManager.Instance.GetExperiencesForFile(FileSubject.ByName("file" + extension), includeOptional: false)
                                  .Any(id => id != FileMapManager.EveryFileExperience);

    /// <summary>Whether a folder holds a repository: a .git folder, or the .git file a worktree has.</summary>
    private async ValueTask<bool> HoldsRepositoryAsync(string folder, CancellationToken ct)
        => Path.IsPathFullyQualified(folder) && await Vfs.ExistsAsync(Path.Combine(folder, ".git"), ct);

    public FileSystemModel(IShellServices shell, IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
                           FileSystemFeatureRegistry registry, FileOperationQueue operations, FileCompanions companions,
                           BrowsingHistory history)
    {
        Shell         = shell;
        Vfs           = vfs;
        Registry      = registry;
        Operations    = operations;
        Companions    = companions;
        ActionManager = new FileActionManager(registry);
        ExternalApps  = configs.TryGetValue(typeof(ExternalAppsConfig), out var config) && config is ExternalAppsConfig apps
                            ? apps : new ExternalAppsConfig();

        Pane       = shell.FileSystems.CreatePane();
        History    = history;
        Browsing   = history.Config;
        Smart      = new SmartArrangement(history, PlaceRoots.OfThisMachine(), HasViewer, HoldsRepositoryAsync, shell.RunOnUiAsync,
                                          TimeProvider.System);
        Pane.ShowsHidden          = Browsing.ShowHiddenFiles;
        Pane.Listing.Arrangement  = Browsing.Smart ? Smart : null;
        Location.PropertyChanged += OnLocationChanged;
        Creation   = new FileCreation(Location, vfs, shell);
        Actions    = new SelectionActions(Location, ActionManager, vfs, new DefaultFileOpener(registry));
        Assistance = new FolderAssistance(this);

        FileMapManager.Instance.RegisterKnownExperiences(ActionManager.AllExperiences);
    }

    public IShellServices Shell { get; }

    /// <summary>The runtime's file system, which the browser's actions and tools reach files through: archive files browse like
    /// folders, and a connected location like any other.</summary>
    public IVirtualFileSystem Vfs { get; }

    public FileSystemFeatureRegistry Registry { get; }

    /// <summary>Copy, move and delete work in flight. One queue per workspace runtime, so an operation started in this tab is
    /// visible from every other file-browser tab and outlives this one.</summary>
    public FileOperationQueue Operations { get; }

    /// <summary>The companion files the features have declared — hidden in the list, carried by every operation.</summary>
    public FileCompanions Companions { get; }

    /// <summary>Every action, create kind and viewer experience the features declare.</summary>
    public FileActionManager ActionManager { get; }

    /// <summary>The user's external apps, as Options edits them.</summary>
    public ExternalAppsConfig ExternalApps { get; }

    /// <summary>The file pane the tab shows, reading through the runtime's file-system providers.</summary>
    public FilePaneModel Pane { get; }

    public FilePaneLocation Location => Pane.Location;
    public FilePaneListing Listing => Pane.Listing;
    public FilePaneNavigation Navigation => Pane.Navigation;
    public FileCreation Creation { get; }
    public SelectionActions Actions { get; }
    public FolderAssistance Assistance { get; }

    /// <summary>What is selected in the list — the rows the pane's view last said were.</summary>
    public IReadOnlyList<FilePaneItem> Selection
    {
        get => Pane.Selection;
        set => Pane.Selection = value;
    }

    /// <summary>An action run on <paramref name="paths"/>, from a tile or by the assistant: each counts as opened, so Smart puts it with
    /// what the user touched lately — unless the action is one every file is offered, which says nothing of what the user wants.</summary>
    public void NotePerformed(IFileAction action, IReadOnlyList<string> paths)
    {
        if (action.ExperienceId == FileMapManager.EveryFileExperience) return;
        foreach (var path in paths) History.Opened(path);
    }

    /// <summary>Surfaces a file-operation error (a failed drag-drop move, say) as a toast.</summary>
    public void ReportError(string message) => Shell.ShowError(message);
}
