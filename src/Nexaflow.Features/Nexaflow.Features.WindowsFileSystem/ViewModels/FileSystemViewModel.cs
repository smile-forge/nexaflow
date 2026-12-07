using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.RibbonHandlers;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Icons;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Search;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// The file view's view-model over one <see cref="FileSystemModel"/>: what only the view needs — the footer's words, the
/// list's filter, the action strip and its timing, the menus, what a drag carries out and what a drop asks, the folder's
/// viewlets, the create picker and the define-new wizard, the operations panel — while where the tab is, what it lists
/// and what the assistant is given are the model's.
/// </summary>
public partial class FileSystemViewModel : ObservableObject, IPageViewModel, ISearchable, IPasteTarget, ISelectionProvider
{
    /// <summary>The tab, named in no UI toolkit.</summary>
    public FileSystemModel Model { get; }

    private readonly IShellServices _shell;

    // ── Constructors ─────────────────────────────────────────────────────────

    /// <summary>Opens a specific directory as the starting point.</summary>
    public FileSystemViewModel(string targetDirectory, IShellServices shell, IAIService ai,
                               IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
                               FileSystemFeatureRegistry registry, FileOperationQueue operations, FileCompanions companions)
        : this(shell, configs, vfs, registry, operations, companions)
        => Model.Navigation.StartAt(targetDirectory);

    /// <summary>Opens "This PC" showing all connected drives.</summary>
    public static FileSystemViewModel CreateThisPc(IShellServices shell, IAIService ai,
                                                   IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
                                                   FileSystemFeatureRegistry registry, FileOperationQueue operations,
                                                   FileCompanions companions)
    {
        using var _t = Timing.Measure("ThisPC.CreateThisPc (total, UI thread)");
        var vm = new FileSystemViewModel(shell, configs, vfs, registry, operations, companions);
        vm.Model.Navigation.StartAtThisPc();
        return vm;
    }

    private FileSystemViewModel(IShellServices shell, IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
                                FileSystemFeatureRegistry registry, FileOperationQueue operations, FileCompanions companions)
    {
        _shell = shell;
        Model  = new FileSystemModel(shell, configs, vfs, registry, operations, companions);
        // The action strip answers a selection at once, and a run of changes once it settles.
        _selectionSettle = shell.CreateUiDelay(TimeSpan.FromMilliseconds(150), OnSelectionSettled);
        FileOperations = new FileOperationsPanelViewModel(Operations, shell);
        DropTarget     = new FileSystemDropTarget(Model);
        Viewlets       = new FolderViewletsViewModel(registry, vfs, Model.Assistance.SetActiveViewletSurfaces, CancelEntryLoad);

        Model.Location.PropertyChanged += OnLocationChanged;
        Model.Listing.PropertyChanged  += OnListingChanged;
        Model.Creation.PropertyChanged += OnCreationChanged;
        Model.Listing.Counted          += () => UpdateEntryCountLabel(Model.Listing.FolderCount, Model.Listing.FileCount, 0);
        Model.Listing.FolderBusyCleared += OnFolderBusyCleared;
        Model.Navigation.Arrived       += () => OnSelectionChanged([]);

        // Subscribed before the constructor that opens the first folder runs, so the folder a tab opens at shows its
        // viewlets too — that first navigation is announced before any view exists.
        Model.Navigation.NavigationChanged += _ => Viewlets.ShowFor(CurrentPath, IsThisPcMode);
    }

    /// <summary>The model's changes, under the names this view binds.</summary>
    private void OnLocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Whether the tab shows This PC changes only together with the folder it has open.
        if (e.PropertyName != nameof(FolderLocation.CurrentPath)) return;
        OnPropertyChanged(nameof(CurrentPath));
        OnPropertyChanged(nameof(IsThisPcMode));
    }

    private void OnListingChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FolderListing.ListingFailure):
                OnPropertyChanged(nameof(ListingFailure));
                OnPropertyChanged(nameof(HasListingFailure));
                OnPropertyChanged(nameof(ListingFailureText));
                break;
            case nameof(FolderListing.ActiveFilter):
                OnPropertyChanged(nameof(ActiveFilter));
                OnPropertyChanged(nameof(RowFilter));
                OnPropertyChanged(nameof(ShowsFoldersOnly));
                OnPropertyChanged(nameof(ShowsFilesOnly));
                break;
            case nameof(FolderListing.IsLoadingEntries):
            case nameof(FolderListing.HoldsPreviousFolder):
            case nameof(FolderListing.ShowsCloudStatus):
            case nameof(FolderListing.ShowsPosixColumns):
            case nameof(FolderListing.IsFolderBusy):
            case nameof(FolderListing.FolderBusyMessage):
            case nameof(FolderListing.SortColumn):
            case nameof(FolderListing.SortAscending):
                OnPropertyChanged(e.PropertyName);
                break;
        }
    }

    private void OnCreationChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FileCreation.FileName):   OnPropertyChanged(nameof(CreateFileName));        break;
            case nameof(FileCreation.NameExists): OnPropertyChanged(nameof(CreateNameExists));      break;
            case nameof(FileCreation.Options):    OnPropertyChanged(nameof(SelectedCreateOptions)); break;
            case nameof(FileCreation.CanCreate):
                OnPropertyChanged(nameof(CanCreate));
                CreateCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    // ── Where the tab is ──────────────────────────────────────────────────────

    public string CurrentPath  => Model.Location.CurrentPath;
    public bool   IsThisPcMode => Model.Location.IsThisPc;
    public string RootPath     => Model.Location.RootPath;

    public ObservableCollection<FileSystemTreeNode>   TreeRoots => Model.Navigation.TreeRoots;
    public RangeObservableCollection<FileSystemEntry> Entries   => Model.Listing.Entries;

    /// <summary>
    /// Raised whenever the current directory changes, with the ordered trail from the root label — each segment the path
    /// a breadcrumb click browses to.
    /// </summary>
    public event Action<IReadOnlyList<(string Label, string Path)>>? NavigationChanged
    {
        add    => Model.Navigation.NavigationChanged += value;
        remove => Model.Navigation.NavigationChanged -= value;
    }

    /// <summary>The runtime's file system, which the browser reads through.</summary>
    internal IVirtualFileSystem Vfs => Model.Vfs;

    internal FileSystemFeatureRegistry Registry => Model.Registry;

    /// <summary>The companion files the features have declared — hidden in the list, carried by every operation.</summary>
    internal FileCompanions Companions => Model.Companions;

    /// <summary>Copy, move and delete work in flight, shared by every file-browser tab of the runtime.</summary>
    public FileOperationQueue Operations => Model.Operations;

    /// <summary>The panel above the tree that shows those operations while they run.</summary>
    public FileOperationsPanelViewModel FileOperations { get; }

    /// <summary>The folder's viewlets, above the list or in its place.</summary>
    public FolderViewletsViewModel Viewlets { get; }

    /// <summary>Surfaces a file-operation error (e.g. a failed drag-drop move) as a toast.</summary>
    internal void ReportError(string message) => Model.ReportError(message);

    /// <summary>The newest browse, done once the folder is open and its listing on the way.</summary>
    internal Task Browsing => Model.Navigation.Browsing;

    /// <summary>The newest read of the open folder, done once its every row is in <see cref="Entries"/>.</summary>
    internal Task EntriesLoaded => Model.Listing.EntriesLoaded;

    public Task BrowseToAsync(string path) => Model.Navigation.BrowseToAsync(path);
    public void Reinitialize(Dictionary<string, string> pageParams) => Model.Navigation.Reinitialize(pageParams);
    public void NavigateUp() => Model.Navigation.NavigateUp();
    public void GoToThisPc(bool rebuildTree = false) => Model.Navigation.GoToThisPc(rebuildTree);
    public void OnTreeNodeSelected(FileSystemTreeNode node) => Model.Navigation.OnTreeNodeSelected(node);
    public void ResetRootToCurrentPath() => Model.Navigation.ResetRootToCurrentPath();
    public Task ExpandToPathAsync(string path) => Model.Navigation.ExpandToPathAsync(path);
    public Task<string?> NearestExistingAncestorAsync(string path) => Model.Navigation.NearestExistingAncestorAsync(path);

    /// <summary>Reads the open folder and the tree again, keeping the tree's expanded state; the selection is cleared so the
    /// action strip is worked out again.</summary>
    public void Refresh() => Model.Navigation.Refresh();

    /// <summary>Cancels any in-flight directory enumeration so no folder handle is held open — called before a viewlet
    /// mutates or deletes the current folder (see the folder-quiesce fan-out).</summary>
    public void CancelEntryLoad() => Model.Listing.CancelRead();

    /// <summary>
    /// A change to the open folder finished. The folder is looked at again: gone, the tab moves to what is left of it;
    /// still there, it is read again and its viewlets rebuilt, since the change may have changed which apply. Handles an
    /// event nothing awaits, so it is <c>async void</c> and the navigation it awaits handles its own failures.
    /// </summary>
    private async void OnFolderBusyCleared()
    {
        if (await Model.Navigation.ReEvaluateAfterMutationAsync())
            Viewlets.ShowFor(CurrentPath, IsThisPcMode);
    }

    /// <summary>The trail of tree nodes from a root down to <paramref name="node"/> through expanded folders, for the
    /// view to bring a node it has not made a row for yet into view; empty when the node is not in the tree.</summary>
    public IReadOnlyList<object> TrailTo(FileSystemTreeNode node)
    {
        var trail = new List<object>();
        return Find(TreeRoots) ? trail : [];

        bool Find(IEnumerable<FileSystemTreeNode> level)
        {
            foreach (var candidate in level)
            {
                trail.Add(candidate);
                if (ReferenceEquals(candidate, node)) return true;
                if (candidate.IsExpanded && Find(candidate.Children)) return true;
                trail.RemoveAt(trail.Count - 1);
            }
            return false;
        }
    }

    [RelayCommand]
    private Task OpenEntry(FileSystemEntry entry) => Model.Navigation.OpenAsync(entry);

    /// <summary>Opens <paramref name="folderPath"/> as a new File Explorer tab in the window's right pane. Backs the tree's
    /// "Open in right pane" context-menu item.</summary>
    [RelayCommand]
    private void OpenInRightPane(string? folderPath) => Model.Navigation.OpenInRightPane(folderPath);

    // ── What the list shows ───────────────────────────────────────────────────

    public bool    IsLoadingEntries  => Model.Listing.IsLoadingEntries;
    /// <summary>The rows shown are the folder just left, standing until the new one's replace them; nothing is done to them.</summary>
    public bool    HoldsPreviousFolder => Model.Listing.HoldsPreviousFolder;
    public bool    ShowsCloudStatus  => Model.Listing.ShowsCloudStatus;
    public bool    ShowsPosixColumns => Model.Listing.ShowsPosixColumns;
    public string? ListingFailure    => Model.Listing.ListingFailure;

    public bool HasListingFailure => ListingFailure is not null;

    public string ListingFailureText => ListingFailure is null ? string.Empty : Str.Format("WindowsFileSystem.List.FailedFormat", ListingFailure);

    /// <summary>Reads the folder again after a listing failed.</summary>
    [RelayCommand]
    private void RetryListing() => Refresh();

    /// <summary>The column the rows are sorted by, so the headers draw the sort-direction glyph on it.</summary>
    public string SortColumn    => Model.Listing.SortColumn;
    public bool   SortAscending => Model.Listing.SortAscending;

    [RelayCommand]
    private void SortBy(string column) => Model.Listing.SortBy(column);

    /// <summary>Active footer filter; drives which entries the list view shows.</summary>
    public EntryFilter ActiveFilter
    {
        get => Model.Listing.ActiveFilter;
        set => Model.Listing.ActiveFilter = value;
    }

    /// <summary>Which rows the list shows under the active filter; null shows them all.</summary>
    public Predicate<FileSystemEntry>? RowFilter => FolderListing.FilterFor(ActiveFilter);

    /// <summary>True while the footer's folder count filters the list to folders, which it shows in the accent colour.</summary>
    public bool ShowsFoldersOnly => ActiveFilter == EntryFilter.FoldersOnly;

    /// <summary>True while the footer's file count filters the list to files.</summary>
    public bool ShowsFilesOnly => ActiveFilter == EntryFilter.FilesOnly;

    [RelayCommand]
    private void ToggleFolderFilter() => Model.Listing.ToggleFilter(EntryFilter.FoldersOnly);

    [RelayCommand]
    private void ToggleFileFilter() => Model.Listing.ToggleFilter(EntryFilter.FilesOnly);

    // ── Footer: clickable folder/file counts + quick-filter ────────────────────
    [ObservableProperty] private string _selectionSummary   = string.Empty; // "N selected · " or ""
    [ObservableProperty] private string _folderCountText    = string.Empty; // "38 folders"
    [ObservableProperty] private string _fileCountText      = string.Empty; // "2 files"
    [ObservableProperty] private bool   _hasFolders;
    [ObservableProperty] private bool   _hasFiles;
    [ObservableProperty] private bool   _showCountSeparator;
    [ObservableProperty] private bool   _isEmpty = true;

    /// <summary>Updates only the selection part of the footer, reusing the totals the listing last published — a selection
    /// change never alters them, and counting the live collection would race the streaming loader.</summary>
    private void UpdateSelectionCount(int selectedCount)
        => UpdateEntryCountLabel(Model.Listing.FolderCount, Model.Listing.FileCount, selectedCount);

    /// <summary>Sets the footer labels from already-known counts.</summary>
    private void UpdateEntryCountLabel(int folders, int files, int selectedCount)
    {
        HasFolders         = folders > 0;
        HasFiles           = files   > 0;
        ShowCountSeparator = folders > 0 && files > 0;
        IsEmpty            = folders == 0 && files == 0;

        FolderCountText  = folders == 1
            ? Str.Format("WindowsFileSystem.Footer.FolderCountOne", folders)
            : Str.Format("WindowsFileSystem.Footer.FolderCountMany", folders);
        FileCountText    = files == 1
            ? Str.Format("WindowsFileSystem.Footer.FileCountOne", files)
            : Str.Format("WindowsFileSystem.Footer.FileCountMany", files);
        SelectionSummary = selectedCount > 0 ? Str.Format("WindowsFileSystem.Footer.SelectedFormat", selectedCount) : string.Empty;
    }

    // ── Watching, while the view is shown ─────────────────────────────────────

    /// <summary>True while a long mutation is in flight on the current folder — the view shows a wait panel.</summary>
    public bool   IsFolderBusy      => Model.Listing.IsFolderBusy;
    public string FolderBusyMessage => Model.Listing.FolderBusyMessage;

    /// <summary>
    /// Starts following what the shell owns and outlives the tab — the folder-busy signal, the operations queue, the This
    /// PC contributors and the mount table, the open folder's watch and the clipboard — while the view is shown, so the
    /// list keeps up with the folder and the strip's Paste with what is copied, here or anywhere else. Called by the view
    /// when it is shown; changes made meanwhile are caught up on.
    /// </summary>
    public void AttachToShell()
    {
        Model.Listing.AttachBusyTracking();

        // The operations panel starts collapsed, so it cannot rely on its own showing to start watching the queue — a
        // hidden control that only wakes when it is shown can never become visible.
        FileOperations.Attach();

        Model.Navigation.AttachThisPcProviderTracking();

        _shell.Clipboard.KindsChanged -= OnClipboardChanged;
        _shell.Clipboard.KindsChanged += OnClipboardChanged;
        Model.Listing.AttachFolderWatching();
    }

    /// <summary>Stops following the shell, so the long-lived shell does not keep this tab alive. Called by the view when
    /// it is put away.</summary>
    public void DetachFromShell()
    {
        Model.Listing.DetachBusyTracking();
        FileOperations.Detach();
        Model.Navigation.DetachThisPcProviderTracking();
        _shell.Clipboard.KindsChanged -= OnClipboardChanged;
        Model.Listing.DetachFolderWatching();
    }

    // ── Selection and the action strip ────────────────────────────────────────

    [ObservableProperty] private FileSystemEntry? _selectedEntry;

    public ObservableCollection<FileActionViewModel> FileActions { get; } = [];

    /// <summary>What is selected in the list (forwarded from the view).</summary>
    public IReadOnlyList<FileSystemEntry> CurrentSelection
    {
        get => Model.Selection;
        private set => Model.Selection = value;
    }

    /// <summary>The selected files' paths, which a ribbon action pinned from here is run on.</summary>
    IReadOnlyList<string> ISelectionProvider.SelectedFilePaths => [.. CurrentSelection.Select(e => e.FullPath)];

    /// <summary>
    /// The window a run of selection changes settles in. The strip answers a change at once and opens the window; a change
    /// inside it — a marquee drag, a held arrow key, the second click of a double-click — is owed an answer and pushes the
    /// window on, and the strip is worked out once more when it closes. Working the strip out costs well under a millisecond;
    /// what the window saves is making and drawing tiles many times a second.
    /// </summary>
    private readonly IUiTimer _selectionSettle;

    /// <summary>A change came inside the settle window, so the strip is worked out again when it closes.</summary>
    private bool _stripOwed;

    /// <summary>The "New" tile, made once, so the strip keeps it from one empty selection to the next.</summary>
    private IFileAction? _newTile;
    private IReadOnlyList<FileSystemEntry> _pendingSelection = [];

    // ── Shift state (forwarded from view key and pointer events) ──────────────
    [ObservableProperty] private bool _shiftHeld;

    partial void OnShiftHeldChanged(bool value)
    {
        foreach (var fa in FileActions)
            fa.ShiftHeld = value;
    }

    /// <summary>
    /// Called from the view whenever the list selection changes. The footer is told at once; so is the strip, unless the change
    /// is one of a run (see <see cref="_selectionSettle"/>), when it is worked out once the run settles.
    /// </summary>
    public void OnSelectionChanged(IReadOnlyList<FileSystemEntry> selected)
    {
        CurrentSelection  = selected;
        _pendingSelection = selected;
        OpenDefineNewWizardCommand.NotifyCanExecuteChanged();

        // Update the visible count immediately — this is a cheap label update.
        SelectedEntry = selected.Count == 1 ? selected[0] : null;
        UpdateSelectionCount(selected.Count);

        // On This PC, a selected drive still gets folder actions. Only an empty selection there yields an empty strip —
        // which is correct.
        if (IsThisPcMode && !selected.Any(e => e.IsThisPcItem))
        {
            _selectionSettle.Stop();
            _stripOwed = false;
            FileActions.Clear();
            return;
        }

        WorkOutStrip();
    }

    /// <summary>Works the strip out at once, or — inside a run of changes — once the run settles.</summary>
    private void WorkOutStrip()
        {
            if (_selectionSettle.IsRunning)
            {
                _stripOwed = true;
                _selectionSettle.Restart();
                return;
            }

            _selectionSettle.Start();
            ShowActionsForSelection();
        }

    /// <summary>The run of selection changes settled: the strip is worked out for where it ended, if a change inside it is owed one.</summary>
    private void OnSelectionSettled()
    {
        if (!_stripOwed) return;
        _stripOwed = false;
        ShowActionsForSelection();
    }

    /// <summary>Works the strip out for the selection as it stands, off the UI thread, and shows it unless the selection moved
    /// on meanwhile.</summary>
    private async void ShowActionsForSelection()
    {
        var selected = _pendingSelection;
        var offered  = await Model.Actions.ForStripAsync(selected);

        // Check the selection hasn't changed while the actions were worked out.
        if (!ReferenceEquals(selected, _pendingSelection)) return;

        // "New" — the first tile when an empty folder area is in focus (no file selected). It is a folder action (operates on
        // the current folder) whose PerformAction opens the create overlay.
        IReadOnlyList<IFileAction> tiles = offered.OffersNew
            ? [_newTile ??= new FolderActionAdapter(new NewMenuAction(OpenCreateOverlay)), .. offered.Actions]
            : offered.Actions;
        ShowTiles(tiles, offered.Targets);
    }

    /// <summary>
    /// Brings the strip to <paramref name="actions"/> in their order. A tile already showing the same action is kept, moved to
    /// its place and pointed at the new selection, so moving between files offered the same actions leaves the strip standing;
    /// a tile is made only for an action not shown before, and the strip never empties on the way.
    /// </summary>
    private void ShowTiles(IReadOnlyList<IFileAction> actions, IReadOnlyList<string> targets)
    {
        for (var i = 0; i < actions.Count; i++)
        {
            var shown = -1;
            for (var j = i; j < FileActions.Count && shown < 0; j++)
                if (ReferenceEquals(FileActions[j].Action, actions[i])) shown = j;

            if (shown >= 0)
            {
                if (shown != i) FileActions.Move(shown, i);
                FileActions[i].UpdatePaths(targets);
            }
            else if (i < FileActions.Count) FileActions[i] = BuildActionVm(actions[i], targets);
            else FileActions.Add(BuildActionVm(actions[i], targets));
        }

        while (FileActions.Count > actions.Count) FileActions.RemoveAt(FileActions.Count - 1);
    }

    private FileActionViewModel BuildActionVm(IFileAction action, IReadOnlyList<string> paths)
    {
        var vm = new FileActionViewModel(action);
        vm.ShiftHeld = ShiftHeld;
        vm.UpdatePaths(paths);
        vm.ActionExecuted += Refresh;
        vm.ActionFailed   += _shell.ShowError;
        vm.FlashBegan += fa =>
        {
            foreach (var other in FileActions)
                if (other != fa) other.IsDimmed = true;
        };
        vm.FlashEnded += _ =>
        {
            foreach (var other in FileActions)
                other.IsDimmed = false;
        };
        return vm;
    }

    /// <summary>
    /// The actions a context menu offers for <paramref name="entries"/>. Does <em>not</em> update the action strip.
    /// </summary>
    public IReadOnlyList<FileActionViewModel> BuildContextActions(IReadOnlyList<FileSystemEntry> entries)
    {
        var paths  = Model.Actions.TargetsOf(entries);
        var result = new List<FileActionViewModel>();
        foreach (var action in Model.Actions.ForMenu(entries))
        {
            var vm = new FileActionViewModel(action);
            vm.ShiftHeld = ShiftHeld;
            vm.UpdatePaths(paths);
            vm.ActionExecuted += Refresh;
            vm.ActionFailed   += _shell.ShowError;
            result.Add(vm);
        }
        return result;
    }

    /// <summary>The list's right-click menu for <paramref name="entries"/> — the open folder's when none are given.</summary>
    public IReadOnlyList<MenuEntry> BuildEntryMenu(IReadOnlyList<FileSystemEntry> entries)
        => [.. BuildContextActions(entries).Select(MenuEntry.For)];

    /// <summary>
    /// The tree's right-click menu for <paramref name="node"/>: the actions for it as a folder (a drive's as a drive),
    /// then, past a rule, opening it in the right pane — a shell action, not a file action. Empty for This PC, which is a
    /// place, not a folder.
    /// </summary>
    public IReadOnlyList<MenuEntry> BuildFolderMenu(FileSystemTreeNode node)
    {
        if (string.IsNullOrEmpty(node.FullPath)) return [];

        var folder = new FileSystemEntry
        {
            Name         = node.Name,
            FullPath     = node.FullPath,
            IsDirectory  = true,
            IsThisPcItem = node.Kind == TreeNodeKind.Drive,
        };

        var menu = new List<MenuEntry>(BuildEntryMenu([folder]));
        if (menu.Count > 0) menu.Add(MenuEntry.Separator);
        menu.Add(new MenuEntry(IconRef.Emoji("◨"), null, Str.Get("WindowsFileSystem.Menu.OpenInRightPane"),
                               OpenInRightPaneCommand, node.FullPath));
        return menu;
    }

    /// <summary>
    /// An action button's own right-click menu: Modify, for an action Options edits (an external app, a viewer), and Add
    /// to Ribbon.
    /// </summary>
    public IReadOnlyList<MenuEntry> BuildActionMenu(FileActionViewModel action)
    {
        var menu = new List<MenuEntry>();
        if (action.CanModify)
            menu.Add(new MenuEntry(default, null, Str.Get("WindowsFileSystem.ActionStrip.Modify"), ModifyActionCommand, action));
        menu.Add(new MenuEntry(default, null, Str.Get("WindowsFileSystem.ActionStrip.AddToRibbon"), PinFileActionToRibbonCommand, action));
        return menu;
    }

    /// <summary>The strip's own right-click menu, over its empty space: Define New, while one file is selected.</summary>
    public IReadOnlyList<MenuEntry> BuildStripMenu()
        => OpenDefineNewWizardCommand.CanExecute(null)
            ? [new MenuEntry(default, null, Str.Get("WindowsFileSystem.ActionStrip.DefineNew"), OpenDefineNewWizardCommand)]
            : [];

    /// <summary>
    /// Finds the action of type <typeparamref name="T"/> in the current action strip and
    /// executes it exactly as if the user clicked the button, including flash animation and
    /// shift-force detection. Returns false when no such action is currently visible.
    /// </summary>
    public bool TryExecuteAction<T>() where T : class
    {
        if (ActionOf<T>() is not { } vm || !vm.ExecuteCommand.CanExecute(null)) return false;
        vm.ExecuteCommand.Execute(null);
        return true;
    }

    /// <summary>The strip's action of type <typeparamref name="T"/>, where the strip offers one now.</summary>
    private FileActionViewModel? ActionOf<T>() where T : class
        => FileActions.FirstOrDefault(a => a.Action is T || (a.Action is FolderActionAdapter adapter && adapter.Inner is T));

    // ── Drag and drop ─────────────────────────────────────────────────────────

    /// <summary>Where a drop of files onto the browser goes, once the view has said which folder it is over.</summary>
    internal FileSystemDropTarget DropTarget { get; }

    /// <summary>
    /// The paths dragged out for <paramref name="entries"/>: what receives the drop understands only real paths, so a
    /// mount or a location's Windows folder is resolved and an in-archive entry written out; and it knows nothing of
    /// companions, so they go with their files. This PC's rows are places, not paths, and are left out.
    /// </summary>
    public async ValueTask<IReadOnlyList<string>> PathsToDragAsync(IReadOnlyList<FileSystemEntry> entries)
    {
        var realized = await new ShellPath(Vfs).RealizeAsync(
            [.. entries.Where(entry => !entry.IsThisPcItem).Select(entry => entry.FullPath)]);
        return realized.Length == 0 ? [] : [.. Companions.WithCompanions(realized)];
    }

    /// <summary>
    /// Whether <paramref name="entry"/>'s name can be typed over where the list shows it: a file or folder of a folder — not one of
    /// This PC's places, nor an entry inside an archive — and not while the folder left behind stands in for the next.
    /// </summary>
    public bool CanRenameInPlace(FileSystemEntry entry) => !entry.IsThisPcItem && !entry.InContainer && !HoldsPreviousFolder;

    /// <summary>
    /// Gives <paramref name="entry"/> the name typed over it in the list, as the Rename action would. False where the file system
    /// cannot take that name — it is said why — so the name stays open to be put right.
    /// </summary>
    public bool RenameInPlace(FileSystemEntry entry, string newName)
    {
        if (Renaming.Refusal(entry.FullPath, newName) is { } refused)
        {
            _shell.ShowError(refused);
            return false;
        }

        _ = Renaming.RenameAsync(entry.FullPath, newName);   // the rename says its own failure, and refreshes
        return true;
    }

    private EntryRenaming Renaming => field ??= new EntryRenaming(_shell, Vfs, Companions);

    /// <summary>The right-drag question about a drop captured as <paramref name="plan"/>.</summary>
    public DropChoiceViewModel AskAbout(DropPlan plan) => new(DropTarget, plan);

    // ── Ribbon pinning ────────────────────────────────────────────────────────

    /// <summary>
    /// What pinning <paramref name="action"/> to the ribbon — by its menu or by dragging its button there — carries: a
    /// folder action runs on the folder it was pinned from, any other on the files selected now.
    /// </summary>
    internal FileActionPinPayload PinPayloadFor(FileActionViewModel action)
    {
        IReadOnlyList<string> paths = action.Action is FolderActionAdapter
            ? (string.IsNullOrEmpty(CurrentPath) ? [] : [CurrentPath])
            : [.. CurrentSelection.Select(e => e.FullPath)];
        return new FileActionPinPayload(action.Action, paths);
    }

    [RelayCommand(CanExecute = nameof(CanPinFileActionToRibbon))]
    private void PinFileActionToRibbon(FileActionViewModel vm)
        => _shell.PinToRibbon(FileSystemPageRegistration.FileActionKind, PinPayloadFor(vm));

    private bool CanPinFileActionToRibbon(FileActionViewModel? vm)
        => vm is not null && !vm.IsDestructive && vm.IsRibbonPinnable;

    // ── Create overlay (the "New" button) ──────────────────────────────────────
    // A single pane: pick a file type from the icon list, name it below. The name is
    // prefilled per type, its extension follows the selected type, and a live warning
    // shows when the resolved name already exists in the current folder. A type that asks
    // for options first (IFileCreateWithOptions) shows them between the two while chosen.

    [ObservableProperty] private bool _createOverlayVisible;
    [ObservableProperty] private CreateActionViewModel? _selectedCreateAction;

    public ObservableCollection<CreateActionViewModel> CreateActions { get; } = [];

    /// <summary>The name typed for the new item.</summary>
    public string CreateFileName
    {
        get => Model.Creation.FileName;
        set => Model.Creation.FileName = value;
    }

    public bool CreateNameExists => Model.Creation.NameExists;

    /// <summary>The options the chosen type asks for, opened on the current folder while it is chosen; null for a type a
    /// name is enough for.</summary>
    public IFileCreateOptions? SelectedCreateOptions => Model.Creation.Options;

    public bool CanCreate => Model.Creation.CanCreate;

    /// <summary>The newest name-taken question, answered once <see cref="CanCreate"/> says what it found.</summary>
    internal Task CreateNameChecked => Model.Creation.NameChecked;

    /// <summary>Opens the create overlay, populated live from every create-action source.</summary>
    public void OpenCreateOverlay()
    {
        if (!Model.Location.CanCreateHere) return;
        OpenCreateOverlayWith(Model.ActionManager.GetCreateActions());
    }

    /// <summary>Populates and shows the overlay for a given action set (also the unit-test seam).</summary>
    internal void OpenCreateOverlayWith(IReadOnlyList<IFileCreateEntry> actions)
    {
        CreateActions.Clear();
        foreach (var action in actions)
            CreateActions.Add(new CreateActionViewModel(action, SelectCreateAction));

        SelectedCreateAction = CreateActions.FirstOrDefault();
        Model.Creation.Recheck();          // also covers the empty-list case
        CreateOverlayVisible = true;
    }

    private void SelectCreateAction(CreateActionViewModel a) => SelectedCreateAction = a;

    partial void OnSelectedCreateActionChanged(CreateActionViewModel? value)
    {
        foreach (var a in CreateActions)
            a.IsSelected = ReferenceEquals(a, value);
        Model.Creation.Choose(value?.Action);
    }

    /// <summary>The picker closed: the options it showed are closed with it.</summary>
    partial void OnCreateOverlayVisibleChanged(bool value)
    {
        if (!value) Model.Creation.Close();
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task Create()
    {
        // Made before the picker closes: closing it closes the options the item is made through.
        if (!await Model.Creation.CreateAsync()) return;
        CreateOverlayVisible = false;
        Refresh();
    }

    [RelayCommand]
    private void CancelCreate() => CreateOverlayVisible = false;

    // ── "Define New" association wizard ─────────────────────────────────────────
    [ObservableProperty] private bool _wizardOverlayVisible;
    [ObservableProperty] private DefineNewWizardViewModel? _wizard;

    /// <summary>
    /// Opens the wizard that associates a file/extension/glob with an internal viewer or an
    /// external app. Only available for a single selected file — folders, drives, "This PC" and
    /// empty selections have no viewer/association concept.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenDefineNewWizard))]
    private void OpenDefineNewWizard()
    {
        if (CurrentSelection is not [{ IsDirectory: false, IsThisPcItem: false } file]) return;

        Wizard = new DefineNewWizardViewModel(
            _shell, Model.ExternalApps, Registry.FileActions,
            CurrentPath, file.FullPath,
            onClose: () =>
            {
                WizardOverlayVisible = false;
                Wizard = null;
                // Rebuild the action strip so the just-defined action is usable immediately,
                // without re-enumerating the folder (which would clear the list selection).
                OnSelectionChanged(CurrentSelection);
            });
        WizardOverlayVisible = true;
    }

    private bool CanOpenDefineNewWizard()
        => !IsThisPcMode && CurrentSelection is [{ IsDirectory: false, IsThisPcItem: false }];

    /// <summary>
    /// Opens the relevant Options editor for an existing action so the user can tweak it: a
    /// user-defined external app jumps to "External Apps" with that app selected; an internal
    /// viewer jumps to "File Type Actions" with its experience selected.
    /// </summary>
    [RelayCommand]
    private void ModifyAction(FileActionViewModel? vm)
    {
        switch (vm?.Action)
        {
            case CustomAction ca:
                ExternalAppsEditorViewModel.PendingSelect = ca.Definition;
                _shell.OpenOptions(Model.ExternalApps.ConfigName);   // "externalapps"
                break;
            case { OpensViewer: true } viewer:
                FileMapEditorViewModel.PendingExperienceId = viewer.ExperienceId;
                _shell.OpenOptions("filemap");                        // FileMapConfig.ConfigName
                break;
        }
    }

    // ── IPageViewModel ────────────────────────────────────────────────────────

    public string GetContext() => Model.Assistance.GetContext();
    public IReadOnlyList<IClientTool> GetClientTools() => Model.Assistance.GetClientTools();
    public string? GetSecurityContext() => Model.Assistance.GetSecurityContext();
    public ContextGrant GetContextGrant() => Model.Assistance.GetContextGrant();
    public ContextSecurityRisk GetContextSecurityRisk() => Model.Assistance.GetContextSecurityRisk();
    public IContext? GetContextObject() => Model.Assistance.GetContextObject();

    // ── ISearchable ───────────────────────────────────────────────────────────

    public IReadOnlyList<ISearchTermRecognizer> TermRecognizers => Model.Assistance.TermRecognizers;
    public string SearchTargetDescription => Model.Assistance.SearchTargetDescription;
    public float ScoreQuery(string input) => Model.Assistance.ScoreQuery(input);

    public Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
        => Model.Assistance.SearchAsync(request, display, ct);

    // ── IPasteTarget ──────────────────────────────────────────────────────────

    /// <summary>Files pasted here land in the open folder, as the strip's Paste puts them there — while the strip offers it.</summary>
    public IReadOnlyList<string> PasteKinds => ActionOf<PasteFiles>() is not null ? PasteFiles.PastedKinds : [];

    public Task PasteAsync(IDragPayload pasted)
    {
        PasteFiles.Paste(pasted, CurrentPath, Operations, _shell.Clipboard);
        return Task.CompletedTask;
    }

    /// <summary>What can be pasted changed, so the strip may offer Paste or no longer: it is worked out again as for a selection change.</summary>
    private void OnClipboardChanged(object? sender, EventArgs e) => WorkOutStrip();
}
