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
using Nexaflow.FilePane;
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
/// The file view's view-model over one <see cref="FileSystemModel"/>: what the browser adds to the file pane it shows — the action
/// strip and its timing, the menus, what a drag carries out and what a drop asks, the folder's viewlets, the create picker and the
/// define-new wizard, the operations panel — while where the tab is, what it lists and what is selected are the pane's, and what
/// the assistant is given is the model's. It is the pane's <see cref="IFilePaneCommands"/>: what a right-click, a drag or a rename
/// in the pane means here.
/// </summary>
public partial class FileSystemViewModel : ObservableObject, IPageViewModel, ISearchable, IFilePageSource, IPasteTarget, ISelectionProvider, IFilePaneCommands
{
    /// <summary>The tab, named in no UI toolkit.</summary>
    public FileSystemModel Model { get; }

    private readonly IShellServices _shell;

    // ── Constructors ─────────────────────────────────────────────────────────

    /// <summary>The runtime's extensions: what the strip, the viewlets and This PC are built from, some arriving after the page.</summary>
    private readonly FileSystemFeatureRegistry _registry;

    /// <summary>Opens a specific directory as the starting point.</summary>
    public FileSystemViewModel(string targetDirectory, IShellServices shell, IAIService ai,
                               IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
                               FileSystemFeatureRegistry registry, FileOperationQueue operations, FileCompanions companions,
                               BrowsingHistory history)
        : this(shell, configs, vfs, registry, operations, companions, history)
        => _ = StartAtAsync(targetDirectory);

    /// <summary>Opens "This PC" showing all connected drives.</summary>
    public static FileSystemViewModel CreateThisPc(IShellServices shell, IAIService ai,
                                                   IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
                                                   FileSystemFeatureRegistry registry, FileOperationQueue operations,
                                                   FileCompanions companions, BrowsingHistory history)
    {
        using var _t = Timing.Measure("ThisPC.CreateThisPc (total, UI thread)");
        var vm = new FileSystemViewModel(shell, configs, vfs, registry, operations, companions, history);
        _ = vm.Model.Navigation.StartAtHome();
        return vm;
    }

    private FileSystemViewModel(IShellServices shell, IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
                                FileSystemFeatureRegistry registry, FileOperationQueue operations, FileCompanions companions,
                                BrowsingHistory history)
    {
        _shell    = shell;
        _registry = registry;
        Model  = new FileSystemModel(shell, configs, vfs, registry, operations, companions, history);
        Model.Pane.Commands = this;
        // The action strip answers a selection at once, and a run of changes once it settles.
        _selectionSettle = shell.CreateUiDelay(TimeSpan.FromMilliseconds(150), OnSelectionSettled);
        FileOperations = new FileOperationsPanelViewModel(Operations, shell);
        DropTarget     = new FileSystemDropTarget(Model);
        Viewlets       = new FolderViewletsViewModel(registry, vfs, Model.Assistance.SetActiveViewletSurfaces, CancelEntryLoad);

        Model.Location.PropertyChanged += OnLocationChanged;
        Model.Pane.PropertyChanged     += OnPaneChanged;
        Model.ShowingChanged           += () =>
        {
            OnPropertyChanged(nameof(IsSmart));
            OnPropertyChanged(nameof(ShowsHiddenFiles));
        };
        Model.Creation.PropertyChanged += OnCreationChanged;
        Model.Listing.FolderBusyCleared += OnFolderBusyCleared;
        // Arriving somewhere clears the pane's selection — which, already empty, says nothing — and what the place itself offers
        // ("New" among it) is owed at once either way.
        Model.Navigation.Arrived += () => OnSelectionChanged(Model.Pane.Selection);
        // Read again where it stands, the place keeps what was chosen — the list says if a chosen row has gone — but what it offers, Paste
        // among it, may have changed, so the strip is owed again.
        Model.Navigation.ReadInPlace += () => OnSelectionChanged(Model.Pane.Selection);
                Model.Navigation.Arrived += OnArrived;
                Model.Listing.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(FilePaneListing.IsLoadingEntries)) return;
                    OnPropertyChanged(nameof(IsContextReady));
                    // A read of the place done, what it holds may have changed where it stands — a folder made into a product — so the viewlets
                    // that match it are owed again; those that still match stay as they are.
                    if (!Model.Listing.IsLoadingEntries) Viewlets.MatchAgain(CurrentPath, IsThisPcMode);
                };

        // Subscribed before the constructor that opens the first folder runs, so the folder a tab opens at shows its viewlets
        // too — that first navigation is announced before any view exists.
        Model.Navigation.NavigationChanged += _ => Viewlets.ShowFor(CurrentPath, IsThisPcMode);
        Model.Navigation.Arrived += () => OnPropertyChanged(nameof(IsLookingForPlaces));
        _ = FollowArrivalAsync();
    }

    /// <summary>Opens the tab's first folder — once This PC's places have come, when it lies in one a feature still to come
    /// publishes (a restored tab inside a OneDrive or WSL mount).</summary>
    private async Task StartAtAsync(string target)
    {
        if (_registry.WaitsForPlaces(target)) await _registry.EnsureAllPlacesAsync();
        await Model.Navigation.StartAt(target);
    }

    /// <summary>What the features offer the browser that came after the page: the hint goes, and the viewlets and the strip look
    /// again.</summary>
    private async Task FollowArrivalAsync()
    {
        await _registry.Arrived;
        OnPropertyChanged(nameof(IsLookingForPlaces));
        Viewlets.ShowArrivedFor(CurrentPath, IsThisPcMode);
        OnSelectionChanged(Model.Pane.Selection);
    }

    /// <summary>Whether This PC is shown while places a feature offers are still to come — the thin line above the list.</summary>
    public bool IsLookingForPlaces => IsThisPcMode && _registry.IsLookingForPlaces;

    /// <summary>The model's changes, under the names this view binds.</summary>
    private void OnLocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Whether the tab shows This PC changes only together with the place it has open.
        if (e.PropertyName != nameof(FilePaneLocation.Folder)) return;
        OnPropertyChanged(nameof(CurrentPath));
        OnPropertyChanged(nameof(IsThisPcMode));
    }

    /// <summary>The pane's selection is the strip's: each change works the strip out again.</summary>
    private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FilePaneModel.Selection)) OnSelectionChanged(Model.Pane.Selection);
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
    public bool   IsThisPcMode => Model.Location.IsHome;
    public string RootPath     => Model.Location.RootPath;

    /// <summary>
    /// Raised whenever the place open changes, with the trail down to it — each crumb the path a breadcrumb click browses to.
    /// </summary>
    public event Action<IReadOnlyList<FilePaneCrumb>>? NavigationChanged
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

    /// <summary>Whether hidden and system files are listed, in the list and the tree — remembered for every browser tab. Left out,
    /// they are counted under the list.</summary>
    public bool ShowsHiddenFiles
    {
        get => Model.Pane.ShowsHidden;
        set => Model.UseHiddenFiles(value);
    }

    /// <summary>
    /// Whether the list is arranged by Smart — what the reader is likely to want first, under headings that suit the place, files
    /// named alike stacked — from the toggle above the actions; remembered for every tab.
    /// </summary>
    public bool IsSmart
    {
        get => Model.UsesSmart;
        set => Model.UseSmart(value);
    }

    /// <summary>An action that opens what it is given — a viewer, not a command every file has — counts as the reader opening it.</summary>
    private void OnActionPerformed(IFileAction action, IReadOnlyList<string> paths) => Model.NotePerformed(action, paths);

    /// <summary>Surfaces a file-operation error (e.g. a failed drag-drop move) as a toast.</summary>
    internal void ReportError(string message) => Model.ReportError(message);

    /// <summary>The newest browse, done once the place is open and its listing on the way.</summary>
    internal Task Browsing => Model.Navigation.Browsing;

    /// <summary>The newest read of the place open, done once its every row is listed.</summary>
    internal Task EntriesLoaded => Model.Listing.EntriesLoaded;

    public Task BrowseToAsync(string path) => Model.Navigation.BrowseToAsync(path);

    /// <summary>
    /// Shown again with a <c>path</c>: the place already open is read again, another is browsed to. Without one the tab goes to
    /// This PC.
    /// </summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue("path", out var path) && !string.IsNullOrEmpty(path))
        {
            if (string.Equals(path, CurrentPath, StringComparison.OrdinalIgnoreCase)) Refresh();
            else _ = BrowseToAsync(path);
        }
        else
        {
            _ = GoToThisPcAsync();
        }
    }

    public void NavigateUp() => Model.Navigation.NavigateUp();
    public Task GoToThisPcAsync() => Model.Navigation.GoHomeAsync();
    public void ResetRootToCurrentPath() => Model.Navigation.ResetRootToCurrentPath();
    public Task ExpandToPathAsync(string path) => Model.Navigation.ExpandToPathAsync(path);
    public Task<string?> NearestExistingAncestorAsync(string path) => Model.Navigation.NearestExistingAncestorAsync(path);

    /// <summary>Reads the place open and the tree again, keeping the tree's expanded state; the selection is cleared so the action
    /// strip is worked out again.</summary>
    public void Refresh() => Model.Navigation.Refresh();

    /// <summary>Cancels any listing in flight so no handle on the folder is held open — called before a viewlet changes or deletes
    /// the open folder (see the folder-quiesce fan-out).</summary>
    public void CancelEntryLoad() => Model.Listing.CancelRead();

    /// <summary>
    /// A change to the open folder finished. It is looked at again: gone, the tab moves to what is left of it; still there, it is
    /// read again and its viewlets rebuilt, since the change may have changed which apply. Handles an event nothing awaits, so it
    /// is <c>async void</c> and the navigation it awaits handles its own failures.
    /// </summary>
    private async void OnFolderBusyCleared()
    {
        if (await Model.Navigation.ReEvaluateAfterMutationAsync())
            Viewlets.ShowFor(CurrentPath, IsThisPcMode);
    }

    [RelayCommand]
    private Task OpenEntry(FilePaneItem entry) => Model.Navigation.OpenAsync(entry);

    /// <summary>Opens <paramref name="folderPath"/> as a new File Explorer tab in the window's right pane. Backs the tree's "Open in
    /// right pane" context-menu item.</summary>
    [RelayCommand]
    private void OpenInRightPane(string? folderPath)
    {
        if (string.IsNullOrEmpty(folderPath)) return;
        _shell.OpenTab(FileSystemPageRegistration.PageKind, new()
        {
            ["mode"]  = "path",
            ["path"]  = folderPath,
            ["label"] = Vfs.GetDisplayName(folderPath),
        }, inRightPane: true);
    }

    // ── Watching, while the view is shown ─────────────────────────────────────

    /// <summary>
    /// Starts following what the shell owns and outlives the tab — the operations queue and the clipboard — while the view is shown,
    /// so the strip's Paste keeps up with what is copied, here or anywhere else. The pane follows its own place and the busy signal
    /// while its view shows it.
    /// </summary>
    public void AttachToShell()
    {
        // The operations panel starts collapsed, so it cannot rely on its own showing to start watching the queue — a hidden
        // control that only wakes when it is shown can never become visible.
        FileOperations.Attach();

        _shell.Clipboard.KindsChanged -= OnClipboardChanged;
        _shell.Clipboard.KindsChanged += OnClipboardChanged;
    }

    /// <summary>Stops following the shell, so the long-lived shell does not keep this tab alive. Called by the view when it is
    /// put away.</summary>
    public void DetachFromShell()
    {
        FileOperations.Detach();
        _shell.Clipboard.KindsChanged -= OnClipboardChanged;
    }

    // ── Selection and the action strip ────────────────────────────────────────

    [ObservableProperty] private FilePaneItem? _selectedEntry;

    public ObservableCollection<FileActionViewModel> FileActions { get; } = [];

    /// <summary>What is selected in the list — the pane's selection.</summary>
    public IReadOnlyList<FilePaneItem> CurrentSelection => Model.Selection;

    /// <summary>The selected files' paths, which a ribbon action pinned from here is run on.</summary>
    IReadOnlyList<string> ISelectionProvider.SelectedFilePaths => [.. CurrentSelection.Select(e => e.Path)];

    /// <summary>
    /// The window a run of selection changes settles in. The strip answers a change at once and opens the window; a change inside
    /// it — a marquee drag, a held arrow key, the second click of a double-click — is owed an answer and pushes the window on, and
    /// the strip is worked out once more when it closes. Working the strip out costs well under a millisecond; what the window saves
    /// is making and drawing tiles many times a second.
    /// </summary>
    private readonly IUiTimer _selectionSettle;

    /// <summary>A change came inside the settle window, so the strip is worked out again when it closes.</summary>
    private bool _stripOwed;

    /// <summary>The "New" tile, made once, so the strip keeps it from one empty selection to the next.</summary>
    private IFileAction? _newTile;
    private IReadOnlyList<FilePaneItem> _pendingSelection = [];

    /// <summary>The selection the action strip shows the actions of; behind <see cref="CurrentSelection"/> while they are worked out.</summary>
    private IReadOnlyList<FilePaneItem>? _stripFor;

    // ── Shift state (forwarded from view key and pointer events) ──────────────
    [ObservableProperty] private bool _shiftHeld;

    partial void OnShiftHeldChanged(bool value)
    {
        foreach (var fa in FileActions)
            fa.ShiftHeld = value;
    }

    /// <summary>
    /// The pane's selection changed. The strip is told at once, unless the change is one of a run (see
    /// <see cref="_selectionSettle"/>), when it is worked out once the run settles.
    /// </summary>
    public void OnSelectionChanged(IReadOnlyList<FilePaneItem> selected)
    {
        _pendingSelection = selected;
        OpenDefineNewWizardCommand.NotifyCanExecuteChanged();
        SelectedEntry = selected.Count == 1 ? selected[0] : null;

        // On This PC, a selected place still gets folder actions. Only an empty selection there yields an empty strip — which is
        // correct.
        if (IsThisPcMode && !selected.Any(e => e.Place is not null))
        {
            _selectionSettle.Stop();
            _stripOwed = false;
            FileActions.Clear();
            _stripFor = selected;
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

    /// <summary>Works the strip out for the selection as it stands, off the UI thread, and shows it unless the selection moved on
    /// meanwhile.</summary>
    private async void ShowActionsForSelection()
    {
        var selected = _pendingSelection;
        var offered  = await Model.Actions.ForStripAsync(selected);

        // Check the selection hasn't changed while the actions were worked out.
        if (!ReferenceEquals(selected, _pendingSelection)) return;

        // "New" — the first tile when an empty folder area is in focus (no file selected). It is a folder action (operates on the
        // current folder) whose PerformAction opens the create overlay.
        IReadOnlyList<IFileAction> tiles = offered.OffersNew
            ? [_newTile ??= new FolderActionAdapter(new NewMenuAction(OpenCreateOverlay)), .. offered.Actions]
            : offered.Actions;
        ShowTiles(tiles, offered.Targets, offered.Default);
        _stripFor = selected;
    }

    /// <summary>
    /// Brings the strip to <paramref name="actions"/> in their order, <paramref name="doubleClick"/> — what a double-click does — marked
    /// as the default. A tile already showing the same action is kept, moved to its place and pointed at the new selection, so moving
    /// between files offered the same actions leaves the strip standing; a tile is made only for an action not shown before, and the
    /// strip never empties on the way.
    /// </summary>
    private void ShowTiles(IReadOnlyList<IFileAction> actions, IReadOnlyList<string> targets, IFileAction? doubleClick = null)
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

            FileActions[i].IsDefault = ReferenceEquals(actions[i], doubleClick);
        }

        while (FileActions.Count > actions.Count) FileActions.RemoveAt(FileActions.Count - 1);
    }

    private FileActionViewModel BuildActionVm(IFileAction action, IReadOnlyList<string> paths)
    {
        var vm = new FileActionViewModel(action);
        vm.Performed += OnActionPerformed;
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
    public IReadOnlyList<FileActionViewModel> BuildContextActions(IReadOnlyList<FilePaneItem> entries)
    {
        var paths  = Model.Actions.TargetsOf(entries);
        var result = new List<FileActionViewModel>();
        foreach (var action in Model.Actions.ForMenu(entries))
        {
            var vm = new FileActionViewModel(action);
            vm.Performed += OnActionPerformed;
            vm.ShiftHeld = ShiftHeld;
            vm.UpdatePaths(paths);
            vm.ActionExecuted += Refresh;
            vm.ActionFailed   += _shell.ShowError;
            result.Add(vm);
        }
        return result;
    }

    /// <summary>The menu line choosing <paramref name="action"/>, as the strip's button would.</summary>
    private static FilePaneMenuEntry MenuLineFor(FileActionViewModel action)
        => new(action.Icon, action.IconResource, action.DisplayName, action.ExecuteCommand, IsDestructive: action.IsDestructive);

    /// <summary>The list's right-click menu for <paramref name="entries"/> — the open folder's when none are given.</summary>
    public IReadOnlyList<FilePaneMenuEntry> BuildEntryMenu(IReadOnlyList<FilePaneItem> entries)
        => [.. BuildContextActions(entries).Select(MenuLineFor)];

    /// <summary>
    /// The tree's right-click menu for <paramref name="node"/>: the actions for it as a folder (a place's as a place), then, past a
    /// rule, opening it in the right pane — a shell action, not a file action. Empty for This PC, which is a place, not a folder.
    /// </summary>
    public IReadOnlyList<FilePaneMenuEntry> BuildFolderMenu(FilePaneTreeNode node)
    {
        if (node.Kind == FilePaneNodeKind.Home || string.IsNullOrEmpty(node.Path)) return [];

        var folder = node.Item ?? new FilePaneItem { Name = node.Name, Path = node.Path, IsFolder = true };

        var menu = new List<FilePaneMenuEntry>(BuildEntryMenu([folder]));
        if (menu.Count > 0) menu.Add(FilePaneMenuEntry.Separator);
        menu.Add(new FilePaneMenuEntry(IconRef.Emoji("◨"), null, Str.Get("WindowsFileSystem.Menu.OpenInRightPane"),
                                       OpenInRightPaneCommand, node.Path));
        return menu;
    }

    /// <summary>
    /// An action button's own right-click menu: Modify, for an action Options edits (an external app, a viewer), and Add to Ribbon.
    /// </summary>
    public IReadOnlyList<FilePaneMenuEntry> BuildActionMenu(FileActionViewModel action)
    {
        var menu = new List<FilePaneMenuEntry>();
        if (action.CanModify)
            menu.Add(new FilePaneMenuEntry(default, null, Str.Get("WindowsFileSystem.ActionStrip.Modify"), ModifyActionCommand, action));
        menu.Add(new FilePaneMenuEntry(default, null, Str.Get("WindowsFileSystem.ActionStrip.AddToRibbon"), PinFileActionToRibbonCommand, action));
        return menu;
    }

    /// <summary>The strip's own right-click menu, over its empty space: Define New, while one file is selected.</summary>
    public IReadOnlyList<FilePaneMenuEntry> BuildStripMenu()
        => OpenDefineNewWizardCommand.CanExecute(null)
            ? [new FilePaneMenuEntry(default, null, Str.Get("WindowsFileSystem.ActionStrip.DefineNew"), OpenDefineNewWizardCommand)]
            : [];

    /// <summary>
    /// Runs the action of type <typeparamref name="T"/> on the selection as it is now. Where the strip shows that selection, through its
    /// button, as a click on it would — the same paths, the flash. Where the strip is still being worked out for a selection just made, on
    /// that selection as its menu offers the action, so a key pressed straight after choosing a file acts on that file, not on the one the
    /// strip still shows, nor on nothing.
    /// </summary>
    public bool TryExecuteAction<T>() where T : class
    {
        var selection = CurrentSelection;
        if (_stripFor is { } shownFor && shownFor.SequenceEqual(selection))
        {
            if (ActionOf<T>() is not { } shown || !shown.ExecuteCommand.CanExecute(null)) return false;
            shown.ExecuteCommand.Execute(null);
            return true;
        }

        if (Model.Actions.ForMenu(selection).FirstOrDefault(a => a is T || (a is FolderActionAdapter adapter && adapter.Inner is T)) is not { } action)
            return false;

        var run = new FileActionViewModel(action) { ShiftHeld = ShiftHeld };
        run.UpdatePaths(Model.Actions.TargetsOf(selection));
        run.ActionExecuted += Refresh;
        run.ActionFailed   += _shell.ShowError;
        if (!run.ExecuteCommand.CanExecute(null)) return false;
        run.ExecuteCommand.Execute(null);
        return true;
    }

    /// <summary>The strip's action of type <typeparamref name="T"/>, where the strip offers one now.</summary>
    private FileActionViewModel? ActionOf<T>() where T : class
        => FileActions.FirstOrDefault(a => a.Action is T || (a.Action is FolderActionAdapter adapter && adapter.Inner is T));

    // ── Drag and drop ─────────────────────────────────────────────────────────

    /// <summary>Where a drop of files onto the browser goes, once the view has said which folder it is over.</summary>
    internal FileSystemDropTarget DropTarget { get; }

    /// <summary>
    /// The paths dragged out for <paramref name="entries"/>: what receives the drop understands only paths Windows opens, so each is
    /// handed over as its place hands it — a mount's or a location's Windows folder, an archive entry written out — and it knows
    /// nothing of companions, so they go with their files. This PC's rows are places, not paths, and are left out.
    /// </summary>
    public async ValueTask<IReadOnlyList<string>> PathsToDragAsync(IReadOnlyList<FilePaneItem> entries)
    {
        var handed = new List<string>();
        foreach (var entry in entries.Where(entry => entry.Place is null))
            if (await _shell.FileSystems.HandOverAsync(entry.Path) is { } path) handed.Add(path);
        return handed.Count == 0 ? [] : [.. Companions.WithCompanions(handed)];
    }

    /// <summary>
    /// Whether <paramref name="entry"/>'s name can be typed over where the list shows it: a file or folder of a folder — not one of
    /// This PC's places, nor an entry inside an archive — and not while the folder left behind stands in for the next.
    /// </summary>
    public bool CanRenameInPlace(FilePaneItem entry) => entry.Place is null && !entry.InContainer && !Model.Listing.HoldsPreviousFolder;

    /// <summary>
    /// Gives <paramref name="entry"/> the name typed over it in the list, as the Rename action would. False where its place cannot
    /// take that name — it is said why — so the name stays open to be put right.
    /// </summary>
    public bool RenameInPlace(FilePaneItem entry, string newName)
    {
        if (Renaming.Refusal(entry.Path, newName) is { } refused)
        {
            _shell.ShowError(refused);
            return false;
        }

        _ = Renaming.RenameAsync(entry.Path, newName);   // the rename says its own failure, and refreshes
        return true;
    }

    private EntryRenaming Renaming => field ??= new EntryRenaming(_shell, Vfs, Companions);

    /// <summary>The right-drag question about a drop captured as <paramref name="plan"/>.</summary>
    public DropChoiceViewModel AskAbout(DropPlan plan) => new(DropTarget, plan);

    // ── What the pane's rows mean here ────────────────────────────────────────

    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuFor(IReadOnlyList<FilePaneItem> items) => BuildEntryMenu(items);

    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuForFolder(FilePaneTreeNode node) => BuildFolderMenu(node);

    ValueTask<IReadOnlyList<string>> IFilePaneCommands.PathsToDragAsync(IReadOnlyList<FilePaneItem> items) => PathsToDragAsync(items);

    bool IFilePaneCommands.CanRename(FilePaneItem item) => CanRenameInPlace(item);

    bool IFilePaneCommands.Rename(FilePaneItem item, string name) => RenameInPlace(item, name);

    /// <summary>The pane opens the row itself; a file opened is remembered as opened, for Smart.</summary>
    bool IFilePaneCommands.Open(FilePaneItem item)
    {
        if (!item.IsFolder && item.Place is null) Model.History.Opened(item.Path);
        return false;
    }

    // ── Ribbon pinning ────────────────────────────────────────────────────────

    /// <summary>
    /// What pinning <paramref name="action"/> to the ribbon — by its menu or by dragging its button there — carries: a folder action
    /// runs on the folder it was pinned from, any other on the files selected now.
    /// </summary>
    internal FileActionPinPayload PinPayloadFor(FileActionViewModel action)
    {
        IReadOnlyList<string> paths = action.Action is FolderActionAdapter
            ? (string.IsNullOrEmpty(CurrentPath) ? [] : [CurrentPath])
            : [.. CurrentSelection.Select(e => e.Path)];
        return new FileActionPinPayload(action.Action, paths);
    }

    [RelayCommand(CanExecute = nameof(CanPinFileActionToRibbon))]
    private void PinFileActionToRibbon(FileActionViewModel vm)
        => _shell.PinToRibbon(FileSystemPageRegistration.FileActionKind, PinPayloadFor(vm));

    private bool CanPinFileActionToRibbon(FileActionViewModel? vm)
        => vm is not null && !vm.IsDestructive && vm.IsRibbonPinnable;

    // ── Create overlay (the "New" button) ──────────────────────────────────────
    // A single pane: pick a file type from the icon list, name it below. The name is prefilled per type, its extension follows the
    // selected type, and a live warning shows when the resolved name already exists in the current folder. A type that asks for
    // options first (IFileCreateWithOptions) shows them between the two while chosen.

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

    /// <summary>The options the chosen type asks for, opened on the current folder while it is chosen; null for a type a name is
    /// enough for.</summary>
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
    /// Opens the wizard that associates a file/extension/glob with an internal viewer or an external app. Only available for a
    /// single selected file — folders, places, "This PC" and empty selections have no viewer/association concept.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenDefineNewWizard))]
    private void OpenDefineNewWizard()
    {
        if (CurrentSelection is not [{ IsFolder: false, Place: null } file]) return;

        Wizard = new DefineNewWizardViewModel(
            _shell, Model.ExternalApps, Registry.FileActions,
            CurrentPath, file.Path,
            onClose: () =>
            {
                WizardOverlayVisible = false;
                Wizard = null;
                // Rebuild the action strip so the just-defined action is usable immediately, without re-enumerating the folder
                // (which would clear the list selection).
                OnSelectionChanged(CurrentSelection);
            });
        WizardOverlayVisible = true;
    }

    private bool CanOpenDefineNewWizard()
        => !IsThisPcMode && CurrentSelection is [{ IsFolder: false, Place: null }];

    /// <summary>
    /// Opens the relevant Options editor for an existing action so the user can tweak it: a user-defined external app jumps to
    /// "External Apps" with that app selected; an internal viewer jumps to "File Type Actions" with its experience selected.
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

    private bool _arrived;

    /// <summary>The tab has opened its place: from then on whether its rows are all listed is what says the context is whole.</summary>
    private void OnArrived()
    {
        _arrived = true;
        OnPropertyChanged(nameof(IsContextReady));
    }

    /// <summary>
    /// Whether the tab has listed what it tells the assistant of: it has opened a place and read it. Until then its context would say a
    /// folder holds nothing, and the assistant holds a request until this is true.
    /// </summary>
    public bool IsContextReady => _arrived && !Model.Listing.IsLoadingEntries;

    public string GetContext() => Model.Assistance.GetContext();
    public IReadOnlyList<IClientTool> GetClientTools() => Model.Assistance.GetClientTools();
    public string? GetSecurityContext() => Model.Assistance.GetSecurityContext();
    public ContextGrant GetContextGrant() => Model.Assistance.GetContextGrant();

    public Task<FilePageAnswer> PageForFileAsync(string file, CancellationToken ct) => Model.Assistance.PageForFileAsync(file, ct);

    public bool OffersFilePages => Model.Assistance.OffersFilePages;
    public ContextSecurityRisk GetContextSecurityRisk() => Model.Assistance.GetContextSecurityRisk();
    public IContext? GetContextObject() => Model.Assistance.GetContextObject();

    // ── ISearchable ───────────────────────────────────────────────────────────

    public IReadOnlyList<ISearchTermRecognizer> TermRecognizers => Model.Assistance.TermRecognizers;
    public string SearchTargetDescription => Model.Assistance.SearchTargetDescription;
    public float ScoreQuery(string input) => Model.Assistance.ScoreQuery(input);

    public Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
        => Model.Assistance.SearchAsync(request, display, ct);

    // ── IPasteTarget ──────────────────────────────────────────────────────────

    /// <summary>
    /// What a paste here takes — the files and file contents <see cref="PasteFiles"/> pastes — wherever the folder shown is one its menu
    /// offers Paste in. Worked out from the folder, as the menu works it out, not from the strip: the strip is still being worked out for a
    /// selection just made, and a paste pressed straight after Ctrl+C must not find the folder refusing it meanwhile.
    /// </summary>
    public IReadOnlyList<string> PasteKinds =>
        Model.Actions.ForMenu([]).Any(a => a is PasteFiles || (a is FolderActionAdapter adapter && adapter.Inner is PasteFiles))
            ? PasteFiles.PastedKinds
            : [];

    public Task PasteAsync(IDragPayload pasted)
    {
        PasteFiles.Paste(pasted, CurrentPath, Operations, _shell.Clipboard);
        return Task.CompletedTask;
    }

    /// <summary>What can be pasted changed, so the strip may offer Paste or no longer: it is worked out again as for a selection change.</summary>
    private void OnClipboardChanged(object? sender, EventArgs e) => WorkOutStrip();
}
