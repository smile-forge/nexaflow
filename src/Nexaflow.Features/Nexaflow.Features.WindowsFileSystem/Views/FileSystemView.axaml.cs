using System.ComponentModel;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.WindowsFileSystem.Behaviors;
using Nexaflow.Features.WindowsFileSystem.Controls;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Layout;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using HeldKeys = Avalonia.Input.KeyModifiers;
using KeyModifiers = Nexaflow.Interaction.KeyModifiers;
using Nexaflow.Features.Common;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Features.WindowsFileSystem.Views;

/// <summary>
/// Draws a <see cref="FileSystemViewModel"/>: the file browser. What it holds itself is only what the bindings cannot —
/// which list a press, a drag or a right-click is on and what is under it, the drag carried out and the drop taken in,
/// the menus opened at the pointer, the focus, and keeping the folder a tab went to on screen.
/// </summary>
[ViewFor(typeof(FileSystemViewModel))]
public partial class FileSystemView : UserControl, IDropTarget, IKeyboardHandler
{
    private readonly FileSystemViewModel? _model;
    private readonly IKeyboardHandler? _actionKeys;   // shortcut keys → the strip's actions

    /// <summary>The file list's columns in the order the markup declares them, those a folder does not show included.</summary>
    private readonly IReadOnlyList<NexaGridColumn> _declaredColumns = [];

    // ── Gestures in flight ──
    // A press that may become a drag (DragArming, not a bare bool: arming that outlived its own gesture is what let a press
    // the list never saw released start a drag nobody asked for), one with the right button, and one on a strip tile.
    private readonly DragArming _listDrag = new(), _listRightDrag = new(), _tileDrag = new();
    private FileActionViewModel? _tileDragAction;

    // Clicking the one selected row deselects it — on release, so the press can still begin a drag.
    private NexaGrid? _deselectOnRelease;

    // A right-press opens its menu on release — opening it on the press would swallow the press a right-drag needs, and
    // release is where Explorer opens its own. The list it is about and the rows it is about.
    private NexaGrid? _menuOnRelease;
    private IReadOnlyList<FileSystemEntry> _menuTargets = [];

    // ── Drops ──
    private readonly DropTargetHighlight _dropHighlight = new();
    private DropPlan? _pendingChoice;     // a right-drop's question, not yet put
    private bool _localDragInFlight;      // our own drag is still on the stack
    private ContextMenu? _choiceMenu;     // the drop question while it is up

    // The press a drag begins from: the platform's drag is started from the press, not from the move that crossed the line.
    private PointerPressedEventArgs? _pressed;

    public FileSystemView() => InitializeComponent();

    public FileSystemView(FileSystemViewModel model) : this()
    {
        _model      = model;
        _actionKeys = new FileSystemKeyboardHandler(model);
        DataContext = model;

        _declaredColumns = [.. FileListView.Columns];
        ShowRows();
        ApplyRowFilter();
        PlaceStatusColumn();
        PlacePosixColumns();
        model.PropertyChanged += OnModelChanged;

        // Heard on the page, as it tunnels down, so the folder left behind refuses keys before a list acts on any.
        AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);

        foreach (var list in (NexaGrid[])[FileListView, DriveListView])
        {
            list.AddHandler(PointerPressedEvent, OnListPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(PointerMovedEvent, OnListMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(PointerReleasedEvent, OnListReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.RowActivated      += OnListRowActivated;
            list.SelectionChanged  += OnListSelectionChanged;
            list.SortRequested     += OnListSortRequested;
            list.ContextRequested  += OnListContextRequested;
        }

        FileListView.CellEditStarting += OnRenameStarting;
        FileListView.CellEditStarted  += OnRenameStarted;
        FileListView.CellEditEnding   += OnRenameEnding;

        DirectoryTree.AddHandler(PointerPressedEvent, OnTreePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        DirectoryTree.ContextRequested += OnTreeContextRequested;

        ActionStrip.AddHandler(PointerPressedEvent, OnStripPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        ActionStrip.AddHandler(PointerMovedEvent, OnStripMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        ActionStrip.AddHandler(PointerReleasedEvent, OnStripReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        ActionStrip.ContextRequested += OnStripContextRequested;

        // Shift forces an action — Delete past the recycle bin — so the strip shows it, whatever has the focus.
        AddHandler(KeyDownEvent, OnShiftKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, OnShiftKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        LostFocus += OnFocusLeft;
        AddHandler(PointerPressedEvent, (_, e) => model.ShiftHeld = e.KeyModifiers.HasFlag(HeldKeys.Shift),
                   RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    // ── Shown, and put away ───────────────────────────────────────────────

    // The shell outlives the tab: the tab follows it only while shown, so a closed one is not kept alive by it.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _model?.AttachToShell();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _model?.DetachFromShell();
    }

    private void OnFocusLeft(object? sender, RoutedEventArgs e)
    {
        if (_model is not null && !IsKeyboardFocusWithin) _model.ShiftHeld = false;
    }

    private void OnShiftKey(object? sender, KeyEventArgs e)
    {
        if (_model is not null && e.Key is Key.LeftShift or Key.RightShift)
            _model.ShiftHeld = e.RoutedEvent == KeyDownEvent;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FileSystemViewModel.IsThisPcMode):      ShowRows();          break;
            case nameof(FileSystemViewModel.RowFilter):         ApplyRowFilter();    break;
            case nameof(FileSystemViewModel.ShowsCloudStatus):  PlaceStatusColumn(); break;
            case nameof(FileSystemViewModel.ShowsPosixColumns): PlacePosixColumns(); break;
            // The folder left behind stands until the new one's rows replace it: what was selected in it is not now, and a
            // name being typed over in it is let go.
            case nameof(FileSystemViewModel.HoldsPreviousFolder) when _model?.HoldsPreviousFolder == true:
                FileListView.CancelEdit();
                FileListView.SelectedItems.Clear();
                break;
            case nameof(FileSystemViewModel.CreateOverlayVisible) when _model?.CreateOverlayVisible == true:
                // Once the card is laid out: a box still hidden cannot take the focus.
                Deferred.AfterLayout(CreateFileNameBox, () =>
                {
                    CreateFileNameBox.Focus();
                    SelectBaseName(CreateFileNameBox);
                });
                break;
        }
    }

    // ── The two lists ─────────────────────────────────────────────────────

    /// <summary>
    /// Gives the entries to the list the tab shows — This PC's places, or the folder's rows — and takes them from the other,
    /// so a folder's rows are not taken up a second time by a list nobody can see, which would go on reporting selections
    /// as the collection is rebuilt.
    /// </summary>
    private void ShowRows()
    {
        if (_model is null) return;
        var (shown, hidden) = _model.IsThisPcMode ? (DriveListView, FileListView) : (FileListView, DriveListView);

        hidden.ItemsSource = null;
        if (!ReferenceEquals(shown.ItemsSource, _model.Entries)) shown.ItemsSource = _model.Entries;
    }

    /// <summary>The footer's counts filter the folder's rows: the list shows only those its filter lets through.</summary>
    private void ApplyRowFilter()
    {
        if (_model is null) return;
        var shows = _model.RowFilter;
        FileListView.RowFilter = shows is null ? null : row => row is FileSystemEntry entry && shows(entry);
    }

    /// <summary>The Status column leads the list in a folder a cloud sync provider keeps, and is not there anywhere else.</summary>
    private void PlaceStatusColumn() => ShowColumns("StatusColumn", _model?.ShowsCloudStatus == true);

    /// <summary>The permissions, owner and group columns, on a location that reports them only.</summary>
    private void PlacePosixColumns() => ShowColumns("PosixColumn", _model?.ShowsPosixColumns == true);

    /// <summary>
    /// Puts the columns tagged <paramref name="tag"/> in the file list, in their declared places, or takes them out. Out, not
    /// hidden: a grid makes a cell for every column it holds, shown or not, and the cells are most of what a row costs.
    /// </summary>
    private void ShowColumns(string tag, bool shown)
    {
        var columns = FileListView.Columns;
        for (var i = 0; i < _declaredColumns.Count; i++)
        {
            var column = _declaredColumns[i];
            if (!Equals(column.Tag, tag)) continue;

            var held = columns.Contains(column);
            if (shown && !held) columns.Insert(_declaredColumns.Take(i).Count(columns.Contains), column);
            else if (!shown && held) columns.Remove(column);
        }
    }

    /// <summary>Only the list on screen speaks for the page.</summary>
    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not NexaGrid { IsVisible: true } list || _model is null) return;
        _model.OnSelectionChanged([.. list.SelectedItems.OfType<FileSystemEntry>()]);
    }

    /// <summary>
    /// A header click sorts by the listing's own rules — folders first — so the grid is not left to sort what it shows. The
    /// rows are rebuilt by the sort, so the selection is carried across it.
    /// </summary>
    private void OnListSortRequested(object? sender, NexaGridSortEventArgs e)
    {
        e.Handled = true;
        if (sender is not NexaGrid list || _model is null || e.Column.SortKey is not { Length: > 0 } key) return;

        var selected = list.SelectedItems.OfType<FileSystemEntry>().ToList();
        _model.SortByCommand.Execute(key);
        if (selected.Count == 0) return;

        list.SelectedItems.Clear();
        foreach (var entry in selected) list.SelectedItems.Add(entry);
    }

    /// <summary>A row opened — a double-click, Enter, or UI Automation's Invoke — opens what it is.</summary>
    private void OnListRowActivated(object? sender, NexaGridRowEventArgs e)
    {
        if (e.Item is not FileSystemEntry entry || e.Modifiers != HeldKeys.None) return;
        _model?.OpenEntryCommand.Execute(entry);
        e.Handled = true;
    }

    /// <summary>The folder left behind is standing in until the new one's rows arrive: no key acts on either list.</summary>
    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model?.HoldsPreviousFolder == true && (Inside(e.Source, FileListView) || Inside(e.Source, DriveListView))) e.Handled = true;
    }

    // ── Renaming in place ─────────────────────────────────────────────────

    /// <summary>Only a file or folder of a folder opens for its name to be typed over — not a place, not an archive's entry.</summary>
    private void OnRenameStarting(object? sender, NexaGridEditStartingEventArgs e)
    {
        if (_model is null || e.Item is not FileSystemEntry entry || !_model.CanRenameInPlace(entry)) e.Cancel = true;
    }

    /// <summary>The name is selected without its extension, as Explorer's is, so typing replaces just the name.</summary>
    private void OnRenameStarted(object? sender, NexaGridEditStartedEventArgs e)
    {
        if (e.Editor is TextBox box && e.Item is FileSystemEntry { IsDirectory: false }) SelectBaseName(box);
    }

    /// <summary>
    /// A name typed over is given as the Rename action gives it. One the file system cannot take is said, and the name stays
    /// open to be put right; Escape lets it go.
    /// </summary>
    private void OnRenameEnding(object? sender, NexaGridEditEndingEventArgs e)
    {
        e.Handled = true;   // a name is the file system's to change, never the row's to write
        if (e.IsCancel || _model is null || e.Item is not FileSystemEntry entry || e.Text is not { } typed) return;

        if (!_model.RenameInPlace(entry, typed)) e.Cancel = true;
    }

    /// <summary>
    /// The nearest <typeparamref name="T"/> that is <paramref name="source"/> or holds it on screen, looking no further out
    /// than <paramref name="area"/> — the visual tree only, which ends; what holds an element logically can lead back round.
    /// </summary>
    private static T? Under<T>(object? source, Visual area) where T : Visual
    {
        for (var at = source as Visual; at is not null; at = at.GetVisualParent())
        {
            if (at is T found) return found;
            if (ReferenceEquals(at, area)) break;
        }
        return null;
    }

    /// <summary>Whether <paramref name="source"/> is <paramref name="area"/> or on screen inside it.</summary>
    private static bool Inside(object? source, Visual area)
        => source is Visual at && (ReferenceEquals(at, area) || area.IsVisualAncestorOf(at));

    // ── Pressing, dragging and right-clicking rows ───────────────────────

    private void OnListPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not NexaGrid list || _model is null) return;
        _pressed  = e;
        var point = e.GetCurrentPoint(this);
        var row   = list.RowUnder(e.Source);

        if (point.Properties.IsRightButtonPressed)
        {
            _menuOnRelease = null;
            _listRightDrag.Disarm();
            if (list.IsOnChrome(e.Source)) return;

            if (row is { DataContext: FileSystemEntry clicked })
            {
                // A row not already in the selection becomes the selection.
                if (!list.SelectedItems.Contains(clicked)) list.SelectedItem = clicked;
                // Only the folder's list can be dragged out of: a This PC row is a place, not a path.
                if (list == FileListView) _listRightDrag.Arm(point.Position);
            }

            _menuOnRelease = list;
            _menuTargets   = row is null ? [] : [.. list.SelectedItems.OfType<FileSystemEntry>()];
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed) return;
        _deselectOnRelease = null;

        if (row is not { DataContext: FileSystemEntry entry })
        {
            // The empty space below the rows clears the selection; a header or a scroll bar is left alone, so sorting keeps it.
            _listDrag.Disarm();
            if (!list.IsOnChrome(e.Source) && e.KeyModifiers == HeldKeys.None && list.SelectedItems.Count > 0) list.SelectedItems.Clear();
            return;
        }

        if (e.ClickCount > 1) { _listDrag.Disarm(); return; }   // a double-click is an open, never a drag
        if (list == FileListView) _listDrag.Arm(point.Position);

        // The one selected row clicked again is deselected — on release, so this press can still drag it. Its name clicked
        // again is the grid's: a slow second click there types over it, as Explorer's does.
        if (e.KeyModifiers == HeldKeys.None && list.SelectedItems.Count == 1 && ReferenceEquals(list.SelectedItem, entry)
            && list.CellUnder(e.Source)?.Column.IsEditable != true)
            _deselectOnRelease = list;
    }

    private void OnListMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(this);

        // A move that reports a button up says what its release would have said, had this list seen it — a menu holding
        // the pointer swallows press and release both, and arming left standing would start a drag nobody began.
        _listDrag.ObserveButton(point.Properties.IsLeftButtonPressed);
        _listRightDrag.ObserveButton(point.Properties.IsRightButtonPressed);

        // The right button first: the same drag, with a question waiting at the other end.
        if (_listRightDrag.ShouldStart(point.Position))
        {
            _menuOnRelease = null;   // this press became a drag, so no menu is owed on the way up
            _ = DragOutAsync(e);
            return;
        }

        if (!_listDrag.ShouldStart(point.Position)) return;
        _deselectOnRelease = null;   // a drag is not a click — the dragged row stays selected
        _ = DragOutAsync(e);
    }

    private void OnListReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            _listRightDrag.Disarm();
            if (_menuOnRelease is not { } menuList || _model is null) return;
            _menuOnRelease = null;

            ShowMenu(_model.BuildEntryMenu(_menuTargets), menuList);
            e.Handled = true;   // the menu is open: the platform's own context request has nothing left to do
            return;
        }

        _listDrag.Disarm();   // the press is over, whatever else it did or did not become
        if (_deselectOnRelease is not { } list) return;
        _deselectOnRelease = null;
        if (e.KeyModifiers == HeldKeys.None && list.SelectedItems.Count == 1) list.SelectedItem = null;
    }

    /// <summary>The menu key, or Shift+F10: the menu for the selection, or for the folder when nothing is selected.</summary>
    private void OnListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not NexaGrid list || _model is null) return;
        e.Handled = true;
        if (e.TryGetPosition(list, out _)) return;   // the pointer's: its menu opened on the release, which a right-drag may take
        ShowMenu(_model.BuildEntryMenu([.. list.SelectedItems.OfType<FileSystemEntry>()]), list);
    }

    /// <summary>
    /// Drags the selected rows out — to Explorer, to another tab, to a folder here. What receives them understands only
    /// real paths, so a mount or an archive entry is made real on the way; the drag starts once it is, if the button is
    /// still down.
    /// </summary>
    private async Task DragOutAsync(PointerEventArgs trigger)
    {
        if (_model is null || _pressed is not { } pressed || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;

        var paths = await _model.PathsToDragAsync([.. FileListView.SelectedItems.OfType<FileSystemEntry>()]);
        if (paths.Count == 0) return;

        var point = trigger.GetCurrentPoint(this).Properties;
        if (!point.IsLeftButtonPressed && !point.IsRightButtonPressed) return;

        using var data = await PayloadTransfer.FromAsync(ComposedPayload.OfFiles(paths, cut: false), storage);
        _localDragInFlight = true;
        try
        {
            await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally
        {
            _localDragInFlight = false;
        }

        // The drag has unwound, so a question its drop left behind can be put now.
        AskPendingChoice();
    }

    // ── The folder tree ───────────────────────────────────────────────────

    /// <summary>A folder selected in the tree is browsed to, and kept in view however deep it is.</summary>
    private void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_model is null || DirectoryTree.SelectedItem is not FileSystemTreeNode node) return;
        _model.OnTreeNodeSelected(node);
        Deferred.AfterLayout(DirectoryTree, () => VirtualTreeScroll.BringIntoView(DirectoryTree, _model.TrailTo(node)));
    }

    /// <summary>A right-press selects the folder under it, whose menu opens on release.</summary>
    private void OnTreePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        if (Under<TreeViewItem>(e.Source, DirectoryTree) is { DataContext: FileSystemTreeNode } item)
            item.IsSelected = true;
    }

    private void OnTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_model is null) return;
        var node = Under<TreeViewItem>(e.Source, DirectoryTree) is { DataContext: FileSystemTreeNode under }
            ? under
            : DirectoryTree.SelectedItem as FileSystemTreeNode;
        if (node is null) return;

        e.Handled = true;
        ShowMenu(_model.BuildFolderMenu(node), DirectoryTree);
    }

    // ── The action strip ──────────────────────────────────────────────────

    private FileActionViewModel? TileUnder(object? source) => Under<Button>(source, ActionStrip)?.DataContext as FileActionViewModel;

    /// <summary>A pinnable action's tile can be dragged to the ribbon.</summary>
    private void OnStripPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressed  = e;
        var point = e.GetCurrentPoint(this);
        _tileDragAction = point.Properties.IsLeftButtonPressed ? TileUnder(e.Source) : null;
        if (_tileDragAction is { IsDestructive: false, IsRibbonPinnable: true }) _tileDrag.Arm(point.Position);
        else _tileDrag.Disarm();
    }

    private void OnStripMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        _tileDrag.ObserveButton(point.Properties.IsLeftButtonPressed);
        if (_model is null || _tileDragAction is not { } action || !_tileDrag.ShouldStart(point.Position)) return;
        _ = DragTileAsync(e, _model.PinPayloadFor(action));
    }

    private void OnStripReleased(object? sender, PointerReleasedEventArgs e)
    {
        _tileDrag.Disarm();
        _tileDragAction = null;
    }

    private async Task DragTileAsync(PointerEventArgs trigger, RibbonHandlers.FileActionPinPayload payload)
    {
        if (_pressed is not { } pressed || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        using var data = await PayloadTransfer.FromAsync(ComposedPayload.Empty.With(FileSystemPageRegistration.FileActionKind, payload), storage);
        await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy);
    }

    /// <summary>A tile keeps its own menu (Modify, Add to Ribbon); the strip's empty space offers Define New.</summary>
    private void OnStripContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_model is null) return;
        e.Handled = true;
        var entries = TileUnder(e.Source) is { } tile ? _model.BuildActionMenu(tile) : _model.BuildStripMenu();
        ShowMenu(entries, ActionStrip);
    }

    // ── Menus ─────────────────────────────────────────────────────────────

    /// <summary>The menu this view opened last, while it is open — what a right-click, the menu key or a right-drop shows.</summary>
    internal ContextMenu? OpenMenu { get; private set; }

    private ContextMenu? ShowMenu(IReadOnlyList<MenuEntry> entries, Control target, Action? closed = null)
    {
        var menu = EntryMenus.Open(entries, target, () =>
        {
            OpenMenu = null;
            closed?.Invoke();
        });
        if (menu is not null) OpenMenu = menu;
        return menu;
    }

    // ── The footer's counts ───────────────────────────────────────────────

    private void OnFolderCountTapped(object? sender, TappedEventArgs e) => _model?.ToggleFolderFilterCommand.Execute(null);

    private void OnFileCountTapped(object? sender, TappedEventArgs e) => _model?.ToggleFileFilterCommand.Execute(null);

    // ── New, and Define New ───────────────────────────────────────────────

    private void OnCreateNameFocused(object? sender, FocusChangedEventArgs e)
    {
        if (sender is TextBox box) SelectBaseName(box);
    }

    /// <summary>Selects the name without its extension, as Explorer does, so typing replaces just the name.</summary>
    private static void SelectBaseName(TextBox box)
    {
        var text = box.Text ?? string.Empty;
        int dot  = text.LastIndexOf('.');
        box.SelectionStart = 0;
        box.SelectionEnd   = dot > 0 ? dot : text.Length;
    }

    /// <summary>The tokens an app's arguments and working folder can hold, offered on right-click and put in at the caret.</summary>
    private void OnTokenFieldContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not TextBox box) return;
        e.Handled = true;

        var tokens = new (string Key, string Token)[]
        {
            ("WindowsFileSystem.Wizard.Token.File",      "#file"),
            ("WindowsFileSystem.Wizard.Token.FileNoExt", "#filenoext"),
            ("WindowsFileSystem.Wizard.Token.FilePath",  "#filepath"),
            ("WindowsFileSystem.Wizard.Token.PathOnly",  "#pathonly"),
        };
        ShowMenu([.. tokens.Select(t => new MenuEntry(default, null, Nexaflow.Localization.Str.Get(t.Key),
                                                             new CommunityToolkit.Mvvm.Input.RelayCommand(() => InsertToken(box, t.Token))))], box);
    }

    private static void InsertToken(TextBox box, string token)
    {
        var text  = box.Text ?? string.Empty;
        int start = Math.Min(box.SelectionStart, box.SelectionEnd);
        int end   = Math.Max(box.SelectionStart, box.SelectionEnd);
        box.Text  = text.Remove(start, end - start).Insert(start, token);   // replaces any selection, else inserts at the caret
        box.CaretIndex = start + token.Length;
        box.Focus();
    }

    // ── IKeyboardHandler: dispatched by the shell for the active page ─────
    // Ctrl+A selects the rows; the rest go through the strip's actions, the same path as clicking them. The shell skips
    // this while a text box has the focus, so a field keeps its own editing keys.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers)
        => (key == ConsoleKey.A && modifiers == KeyModifiers.Control) || _actionKeys?.CanProcessKey(key, modifiers) == true;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (key == ConsoleKey.A && modifiers == KeyModifiers.Control)
        {
            (FileListView.IsVisible ? FileListView : DriveListView).SelectAll();
            return true;
        }
        return _actionKeys?.ProcessKey(key, modifiers) == true;
    }

    // ── IDropTarget: the whole page takes files ───────────────────────────

    private static readonly string[] DroppableKinds = [DragKinds.Files, DragKinds.FileContents];

    public IReadOnlyList<string> AcceptedKinds => DroppableKinds;

    /// <summary>Where in the browser a drop would land: the folder, the row washed to show it, and the tree's node.</summary>
    private readonly record struct DropPlace(string Destination, string? Name, Control? Row, TreeViewItem? Node);

    /// <summary>The folder under <paramref name="at"/> — a folder's row, a tree node, or the open folder over a list's
    /// background — or null where the point is on neither list nor tree.</summary>
    private DropPlace? DropPlaceAt(DropPoint at)
    {
        if (_model is null) return null;
        var hit = this.ElementUnder(at);

        if (Inside(hit, DirectoryTree))
        {
            var item = Under<TreeViewItem>(hit, DirectoryTree);
            var node = item?.DataContext as FileSystemTreeNode;
            return new DropPlace(node?.FullPath ?? _model.CurrentPath, node?.Name, item is null ? null : TreeIconInView.HeaderOf(item) ?? item, item);
        }

        if ((Inside(hit, FileListView) ? FileListView : Inside(hit, DriveListView) ? DriveListView : null) is { } list)
            return list.RowUnder(hit) is { DataContext: FileSystemEntry { IsDirectory: true } folder } row
                ? new DropPlace(folder.FullPath, folder.Name, row, null)
                : new DropPlace(_model.CurrentPath, null, null, null);

        return null;
    }

    public DropOffer? OfferDrop(DropRequest request)
    {
        if (_model is null || DropPlaceAt(request.At) is not { } place)
        {
            EndDropFeedback();
            return null;
        }

        // Refused during the hover, not complained about after: dropping something onto itself means nothing, and four
        // pixels of drift in an ordinary click are enough to make one.
        var target = _model.DropTarget;
        if (string.IsNullOrEmpty(place.Destination) || target.IsSelfDrop(request.Payload, place.Destination))
        {
            EndDropFeedback();
            return DropOffer.Refused;
        }

        _dropHighlight.Show(place.Row);
        ScheduleTreeReveal(place.Node);

        // A right-drag has decided nothing yet, so the hint cannot promise a direction — but the effect must be something,
        // or the drop is never delivered and there is nothing to ask about.
        if (request.AsksChoice) return new DropOffer(DropEffect.Copy, target.GetChoicePrompt(place.Name));

        bool move = IsMove(request);
        return new DropOffer(move ? DropEffect.Move : DropEffect.Copy, target.GetDropDescription(place.Name, move));
    }

    /// <summary>Shift moves — files that have a place to be moved from.</summary>
    private static bool IsMove(DropRequest request)
        => request.Modifiers.HasFlag(KeyModifiers.Shift) && request.Payload.Contains(DragKinds.Files);

    public Task AcceptDropAsync(DropRequest request)
    {
        if (_model is null || DropPlaceAt(request.At) is not { } place) return Task.CompletedTask;

        if (request.AsksChoice)
        {
            // Planned now, asked once the platform's drop has returned: a menu opened inside its callback would hold the drop
            // up. The destination's wash stays up — with the folder's name out of the menu's words it is what says where
            // "here" is — and comes down when the menu is answered.
            if (_model.DropTarget.Capture(request.Payload, place.Destination) is not { } plan) return Task.CompletedTask;
            _pendingChoice = plan;
            Deferred.Soon(AskPendingChoice);
            return Task.CompletedTask;
        }

        _model.DropTarget.Drop(request.Payload, place.Destination, IsMove(request));
        return Task.CompletedTask;
    }

    public void EndDropHover()
    {
        StopTreeReveal();
        if (_pendingChoice is null && _choiceMenu is null) _dropHighlight.Clear();   // else it is the question's to take down
    }

    private void EndDropFeedback()
    {
        _dropHighlight.Clear();
        StopTreeReveal();
    }

    /// <summary>
    /// Puts a right-drop's question — but never while our own drag is still on the stack: a menu opened inside that loop
    /// would take clicks that are still the drag's, and the next one would land as another drop wherever the pointer is.
    /// A drag from outside the app has no loop of ours, and is asked by the post that captured it.
    /// </summary>
    private void AskPendingChoice()
    {
        if (_localDragInFlight || _pendingChoice is not { } plan || _model is null) return;
        _pendingChoice = null;

        var question = _model.AskAbout(plan);
        question.Answered += () => _dropHighlight.Clear();
        _choiceMenu = ShowMenu(question.Entries, this, closed: () =>
        {
            _choiceMenu = null;
            // Dismissed without a choice is a cancel — put off, so a chosen item's own command runs first.
            Deferred.Soon(question.Dismiss);
        });
    }

    // ── The tree, under a drag: a node whose name is scrolled out of sight to the left ──

    private TreeViewItem? _revealCandidate;
    private DispatcherTimer? _revealTimer;
    private const double RevealMargin = 8;

    /// <summary>
    /// A folder deep in the tree can sit with its name scrolled off to the left, so the row a drag hovers says nothing about
    /// which folder it is. After a pause — long enough that crossing rows on the way elsewhere does not move the view —
    /// scroll it back into sight: horizontally only, and only when its left edge is off.
    /// </summary>
    private void ScheduleTreeReveal(TreeViewItem? node)
    {
        if (ReferenceEquals(node, _revealCandidate)) return;   // still the same row — let it run on

        _revealCandidate = node;
        _revealTimer?.Stop();
        if (node is null) return;

        _revealTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (_, _) => RevealCandidate());
        _revealTimer.Start();
    }

    private void RevealCandidate()
    {
        _revealTimer?.Stop();
        if (_revealCandidate is not { } node) return;

        var scroll = DirectoryTree.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is null || scroll.Offset.X <= 0 || TreeIconInView.HeaderOf(node) is not { Bounds.Height: > 0 } row) return;

        double left = row.TranslatePoint(default, scroll)?.X ?? 0;
        if (left >= 0) return;   // already readable
        scroll.Offset = new Vector(Math.Max(0, scroll.Offset.X + left - RevealMargin), scroll.Offset.Y);
    }

    private void StopTreeReveal()
    {
        _revealTimer?.Stop();
        _revealCandidate = null;
    }
}
