using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.FilePane;
using Nexaflow.Interaction;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.FilePane.Controls;
using HeldKeys = Avalonia.Input.KeyModifiers;
using Avalonia.Automation;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.FilePane;

/// <summary>
/// Draws a <see cref="FilePaneModel"/>: a file pane. What it holds itself is only what the bindings cannot — which list a press,
/// a drag or a right-click is on and what is under it, the drag carried out, the menus opened at the pointer, the columns a place
/// shows, and keeping the folder the pane went to on screen. What the rows mean to its host — a menu, a drag, a rename, opening
/// one — is the host's (<see cref="FilePaneModel.Commands"/>); a host taking drops asks <see cref="DropSpotAt"/> where one lands.
/// </summary>
public partial class FilePaneView : UserControl
{
    /// <summary>What the host puts above the folder tree — a browser's operations in flight.</summary>
    public static readonly StyledProperty<object?> TreeHeaderProperty = AvaloniaProperty.Register<FilePaneView, object?>(nameof(TreeHeader));

    /// <summary>What the host puts above the list — a folder's viewlets.</summary>
    public static readonly StyledProperty<object?> ListHeaderProperty = AvaloniaProperty.Register<FilePaneView, object?>(nameof(ListHeader));

    /// <summary>What the host puts at the list's side — a browser's action strip.</summary>
    public static readonly StyledProperty<object?> ListSideProperty = AvaloniaProperty.Register<FilePaneView, object?>(nameof(ListSide));

    /// <summary>What the host shows in the list's place while it is set — a folder's full viewlet.</summary>
    public static readonly StyledProperty<object?> ListCoverProperty = AvaloniaProperty.Register<FilePaneView, object?>(nameof(ListCover));

    /// <summary>Whether the list and its footer are shown; a host showing something in their place hides them.</summary>
    public static readonly StyledProperty<bool> ShowsListProperty = AvaloniaProperty.Register<FilePaneView, bool>(nameof(ShowsList), true);

    /// <summary>Whether the folder tree is shown; a narrow pane — a terminal's files — shows the list alone.</summary>
    public static readonly StyledProperty<bool> ShowsTreeProperty = AvaloniaProperty.Register<FilePaneView, bool>(nameof(ShowsTree), true);

    /// <summary>The file list's columns in the order the markup declares them, those a place does not show included.</summary>
    private readonly IReadOnlyList<NexaGridColumn> _declaredColumns;

    /// <summary>The owner's columns the place open shows, made for it and led with.</summary>
    private readonly List<NexaGridColumn> _fieldColumns = [];

    /// <summary>How many of <see cref="_fieldColumns"/> lead, before the pane's own columns.</summary>
    private int _leadingFields;

    /// <summary>How many of <see cref="_fieldColumns"/> stand straight after the name.</summary>
    private int _afterNameFields;

    // ── Gestures in flight ──
    // A press that may become a drag (DragArming, not a bare bool: arming that outlived its own gesture is what let a press the
    // list never saw released start a drag nobody asked for), and one with the right button.
    private readonly DragArming _listDrag = new(), _listRightDrag = new();

    // Clicking the one selected row deselects it — on release, so the press can still begin a drag.
    private NexaGrid? _deselectOnRelease;

    // A right-press opens its menu on release — opening it on the press would swallow the press a right-drag needs, and release
    // is where Explorer opens its own. The list it is about and the rows it is about.
    private NexaGrid? _menuOnRelease;
    private IReadOnlyList<FilePaneItem> _menuTargets = [];

    // The press a drag begins from: the platform's drag is started from the press, not from the move that crossed the line.
    private PointerPressedEventArgs? _pressed;

    private readonly DropTargetHighlight _dropHighlight = new();
    private FilePaneModel? _model;

    public FilePaneView()
    {
        InitializeComponent();
        _declaredColumns = [.. FileListView.Columns];
        FileListView.PropertyChanged += (_, e) =>
        {
            if (e.Property == NexaGrid.HeaderBandHeightProperty && FileListView.HeaderBandHeight > 0) ListHeadersHeight = FileListView.HeaderBandHeight;
        };

        // Heard on the pane, as it tunnels down, so the place left behind refuses keys before a list acts on any.
        AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);

        foreach (var list in (NexaGrid[])[FileListView, DriveListView])
        {
            list.AddHandler(PointerPressedEvent, OnListPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(PointerMovedEvent, OnListMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(PointerReleasedEvent, OnListReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.RowActivated     += OnListRowActivated;
            list.SelectionChanged += OnListSelectionChanged;
            list.SortRequested    += OnListSortRequested;
            list.ContextRequested += OnListContextRequested;
        }

        FileListView.CellEditStarting += OnRenameStarting;
        FileListView.CellEditStarted  += OnRenameStarted;
        FileListView.CellEditEnding   += OnRenameEnding;

        DirectoryTree.AddHandler(PointerPressedEvent, OnTreePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        DirectoryTree.ContextRequested += OnTreeContextRequested;
    }

    public object? TreeHeader { get => GetValue(TreeHeaderProperty); set => SetValue(TreeHeaderProperty, value); }
    public object? ListHeader { get => GetValue(ListHeaderProperty); set => SetValue(ListHeaderProperty, value); }
    public object? ListSide { get => GetValue(ListSideProperty); set => SetValue(ListSideProperty, value); }

    /// <summary>
    /// How far below the top of the list's row its column headers end, the rule beneath them included — what a
    /// <see cref="ListSide"/> rules itself off level with. NaN until the list is first laid out; kept while it is hidden.
    /// </summary>
    public static readonly DirectProperty<FilePaneView, double> ListHeadersHeightProperty =
        AvaloniaProperty.RegisterDirect<FilePaneView, double>(nameof(ListHeadersHeight), view => view.ListHeadersHeight);

    private double _listHeadersHeight = double.NaN;

    /// <inheritdoc cref="ListHeadersHeightProperty"/>
    public double ListHeadersHeight
    {
        get => _listHeadersHeight;
        private set => SetAndRaise(ListHeadersHeightProperty, ref _listHeadersHeight, value);
    }
    public object? ListCover { get => GetValue(ListCoverProperty); set => SetValue(ListCoverProperty, value); }
    public bool ShowsList { get => GetValue(ShowsListProperty); set => SetValue(ShowsListProperty, value); }
    public bool ShowsTree { get => GetValue(ShowsTreeProperty); set => SetValue(ShowsTreeProperty, value); }

    /// <summary>The pane drawn.</summary>
    public FilePaneModel? Model => _model;

    /// <summary>The list on screen: home's places, or the place's rows.</summary>
    public NexaGrid ShownList => _model?.IsHome == true ? DriveListView : FileListView;

    /// <summary>Whether a drag out of this pane is still on the platform's stack — a question a drop left behind waits for it.</summary>
    public bool IsDraggingOut { get; private set; }

    /// <summary>Raised once a drag out of this pane has unwound, so a host can put what its drop left to ask.</summary>
    public event Action? DragOutEnded;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null) Unhook(_model);
        _model = DataContext as FilePaneModel;
        if (_model is not null) Hook(_model);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowsTreeProperty) LayOutTree();
        else if (change.Property == ShowsListProperty) ShowRows();
    }

    // ── Shown, and put away ───────────────────────────────────────────────

    // The shell outlives the pane: the pane follows it only while shown, so a closed one is not kept alive by it.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _model?.Attach();
        RowDensity.Changed += OnRowDensityChanged;
        ApplyRowDensity();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _model?.Detach();
        RowDensity.Changed -= OnRowDensityChanged;
    }

    /// <summary>How tall a row of the lists is in compact view.</summary>
    private const double CompactRowHeight = 23;

    private void OnRowDensityChanged(object? sender, EventArgs e) => ApplyRowDensity();

    /// <summary>The lists' rows and the tree's as close together as the shell's Compact view says.</summary>
    private void ApplyRowDensity()
    {
        FileListView.RowHeight  = RowDensity.RowHeight(CompactRowHeight);
        DriveListView.RowHeight = RowDensity.RowHeight(CompactRowHeight);
        DirectoryTree.Classes.Set("spacious", !RowDensity.IsCompact);
    }

    private void Hook(FilePaneModel model)
    {
        model.PropertyChanged          += OnModelChanged;
        model.Location.PropertyChanged += OnLocationChanged;
        model.Listing.PropertyChanged  += OnListingChanged;
        model.Listing.Shutting         += OnOutlineShutting;
        ShowRows();
        ApplyRowFilter();
        PlaceColumns();
        if (this.IsAttachedToVisualTree()) model.Attach();
    }

    private void Unhook(FilePaneModel model)
    {
        model.PropertyChanged          -= OnModelChanged;
        model.Location.PropertyChanged -= OnLocationChanged;
        model.Listing.PropertyChanged  -= OnListingChanged;
        model.Listing.Shutting         -= OnOutlineShutting;
        if (this.IsAttachedToVisualTree()) model.Detach();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FilePaneModel.IsHome):    ShowRows();       break;
            case nameof(FilePaneModel.RowFilter): ApplyRowFilter(); break;
            case nameof(FilePaneModel.Layout):    PlaceColumns();   break;
        }
    }

    private void OnLocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FilePaneLocation.Folder)) PlaceColumns();
    }

    private void OnListingChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The place left behind stands until the new one's rows replace it: what was selected in it is not now, and a name being
        // typed over in it is let go.
        if (e.PropertyName == nameof(FilePaneListing.Rows))
        {
            ShowRows();
            return;
        }
        if (e.PropertyName == nameof(FilePaneListing.HoldsPreviousFolder) && _model?.Listing.HoldsPreviousFolder == true)
        {
            FileListView.CancelEdit();
            FileListView.SelectedItems.Clear();
        }
    }

    // ── The two lists ─────────────────────────────────────────────────────

    /// <summary>
    /// Gives the rows to the list the pane shows — home's places, or the place's rows — and takes them from the other, so a place's
    /// rows are not taken up a second time by a list nobody can see, which would go on reporting selections as the collection is
    /// rebuilt.
    /// </summary>
    private void ShowRows()
    {
        if (_model is null) return;
        var (shown, hidden) = _model.IsHome ? (DriveListView, FileListView) : (FileListView, DriveListView);

        hidden.ItemsSource = null;
        hidden.IsVisible   = false;
        shown.IsVisible    = ShowsList;
        Footer.IsVisible   = ShowsList;
        // The place's rows as sorted, or as the page arranges them under headings — whichever the listing shows now.
        if (!ReferenceEquals(shown.ItemsSource, _model.Listing.Rows)) shown.ItemsSource = _model.Listing.Rows;
    }

    private void LayOutTree()
    {
        TreeSide.IsVisible     = ShowsTree;
        TreeSplitter.IsVisible = ShowsTree;
        Layout.ColumnDefinitions[0].MinWidth = ShowsTree ? 140 : 0;
        Layout.ColumnDefinitions[0].Width    = ShowsTree ? new GridLength(240) : new GridLength(0);
        Layout.ColumnDefinitions[1].Width    = ShowsTree ? new GridLength(5) : new GridLength(0);
    }

    /// <summary>The footer's counts filter the place's rows: the list shows only those its filter lets through.</summary>
    private void ApplyRowFilter()
    {
        var shows = _model?.RowFilter;
        // A heading stays while any row beneath it is let through, and a stack while any of its files is.
        FileListView.RowFilter = shows is null ? null : row => row switch
        {
            FilePaneSection section => section.Rows.Any(held => held is FilePaneStack stack ? stack.Members.Any(m => shows(m)) : shows(held)),
            FilePaneStack stack     => stack.Members.Any(member => shows(member)),
            FilePaneItem item       => shows(item),
            _                       => false,
        };
    }

    /// <summary>
    /// The columns the place open shows, in their places: its owner's leading columns — where a file stands with its cloud provider —
    /// then the name and, laid out in Details or as an outline, its type, size and time, the POSIX permissions, owner and group where
    /// the place reports them, and its owner's trailing columns — an archive entry's packed size. A column not shown is out of the
    /// list, not hidden: a grid makes a cell for every column it holds, shown or not, and the cells are most of what a row costs.
    /// </summary>
    private void PlaceColumns()
    {
        var folder  = _model?.Location.Folder;
        var details = _model?.Layout != FilePaneLayout.List;
        ShowColumns("DetailColumn", details);
        ShowColumns("PosixColumn", details && folder?.ShowsPosix == true);
        PlaceFieldColumns(details ? folder?.Fields ?? [] : []);
    }

    private void ShowColumns(string tag, bool shown)
    {
        var columns = FileListView.Columns;
        for (var i = 0; i < _declaredColumns.Count; i++)
        {
            var column = _declaredColumns[i];
            if (!Equals(column.Tag, tag)) continue;

            var held = columns.Contains(column);
            // The name is the first declared column; owner's columns that follow it come before every other.
            if (shown && !held) columns.Insert(_leadingFields + _declaredColumns.Take(i).Count(columns.Contains) + (i > 0 ? _afterNameFields : 0), column);
            else if (!shown && held) columns.Remove(column);
        }
    }

    /// <summary>
    /// The owner's columns the place open shows, made for it: a leading one before the pane's own, a trailing one after them. A cell
    /// is drawn by the template its owner registered as a resource keyed <c>FilePane.Field.{key}</c>; one with none shows the row's
    /// facet as text.
    /// </summary>
    private void PlaceFieldColumns(IReadOnlyList<FilePaneField> fields)
    {
        var columns = FileListView.Columns;
        if (fields.Count == _fieldColumns.Count && fields.Select(f => f.Key).SequenceEqual(_fieldColumns.Select(c => (string)c.Tag!))) return;

        foreach (var column in _fieldColumns) columns.Remove(column);
        _fieldColumns.Clear();
        _leadingFields  = 0;
        _afterNameFields = 0;

        foreach (var field in fields)
        {
            var column = new NexaGridTemplateColumn
            {
                Header       = field.Header,
                Width        = new GridLength(field.Width),
                CanSort      = field.Sortable,
                SortKey      = field.Sortable ? field.Key : null,
                CellTemplate = CellTemplateFor(field),
                Tag          = field.Key,
            };
        // Named as the pane's own columns are, so a journey can sort by it.
            AutomationProperties.SetAutomationId(column, $"FileList_Column_{field.Key}");
            _fieldColumns.Add(column);
            switch (field.Place)
            {
                case FilePaneFieldPlace.Leading:   columns.Insert(_leadingFields++, column); break;
                case FilePaneFieldPlace.AfterName: columns.Insert(_leadingFields + 1 + _afterNameFields++, column); break;
                default:                           columns.Add(column); break;
            }
        }
    }

    private IDataTemplate CellTemplateFor(FilePaneField field)
        => this.TryFindResource($"FilePane.Field.{field.Key}", out var found) && found is IDataTemplate registered
            ? registered
            : new FuncDataTemplate<FilePaneItem>((item, _) =>
            {
                var cell = new TextBlock { Text = item?.Facets.TryGetValue(field.Key, out var value) == true ? value?.ToString() : null };
                cell.Classes.Add("cell");
                return cell;
            });

    /// <summary>Only the list on screen speaks for the pane.</summary>
    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not NexaGrid { IsVisible: true } list || _model is null) return;
        _model.Selection = FilePaneListing.EntriesOf(list.SelectedItems);   // a stack chosen is its files
    }

    /// <summary>
    /// A header click sorts by the listing's own rules — folders first — so the grid is not left to sort what it shows. The rows
    /// are rebuilt by the sort, so the selection is carried across it.
    /// </summary>
    private void OnListSortRequested(object? sender, NexaGridSortEventArgs e)
    {
        e.Handled = true;
        if (sender is not NexaGrid list || _model is null || e.Column.SortKey is not { Length: > 0 } key) return;

        var selected = list.SelectedItems.OfType<FilePaneItem>().ToList();
        _model.SortByCommand.Execute(key);
        if (selected.Count == 0) return;

        list.SelectedItems.Clear();
        foreach (var item in selected) list.SelectedItems.Add(item);
    }

    /// <summary>A row opened — a double-click, Enter, or UI Automation's Invoke — opens what it is: the host's way where it has
    /// one, else as its place opens such things.</summary>
    private void OnListRowActivated(object? sender, NexaGridRowEventArgs e)
    {
        if (_model is null) return;
        // A heading shuts its rows away or opens them; a stack opens its files beneath it, or shuts them.
        if (e.Item is FilePaneSection section)
        {
            e.Handled = true;
            _model.Listing.ToggleSection(section);
            return;
        }
        if (e.Modifiers != HeldKeys.None) return;
        if (e.Item is FilePaneStack stack)
        {
            e.Handled = true;
            _model.Listing.ToggleStack(stack);
            return;
        }
        if (e.Item is not FilePaneItem item) return;
        e.Handled = true;
        if (_model.Commands?.Open(item) != true) _ = _model.Navigation.OpenAsync(item);
    }

    /// <summary>The place left behind is standing in until the new one's rows arrive: no key acts on either list.</summary>
    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model?.Listing.HoldsPreviousFolder == true && (Inside(e.Source, FileListView) || Inside(e.Source, DriveListView)))
        {
            e.Handled = true;
            return;
        }

        // An arranged list's Right opens the stack selected, and Left shuts it.
        if (_model is { Listing.IsArranged: true } arranged && e.Key is Key.Right or Key.Left && e.KeyModifiers == HeldKeys.None
            && Inside(e.Source, FileListView) && FileListView.SelectedItems.Count == 1 && FileListView.SelectedItem is FilePaneStack stack
            && stack.IsExpanded != (e.Key == Key.Right))
        {
            e.Handled = true;
            arranged.Listing.ToggleStack(stack);
            return;
        }

        // An outline's Right opens the folder selected, or goes into it; Left shuts it, or goes out to the folder holding the row.
        if (_model is { Layout: FilePaneLayout.Outline } model && e.Key is Key.Right or Key.Left && e.KeyModifiers == HeldKeys.None
            && Inside(e.Source, FileListView) && FileListView.SelectedItems.Count == 1 && FileListView.SelectedItem is FilePaneItem row)
        {
            e.Handled = true;
            _ = StepOutlineAsync(model, row, inward: e.Key == Key.Right);
        }
    }

    private async Task StepOutlineAsync(FilePaneModel model, FilePaneItem row, bool inward)
    {
        var next = inward ? await model.Listing.StepInAsync(row) : model.Listing.StepOut(row);
        if (next is null) return;
        FileListView.SelectedItem = next;
        FileListView.ScrollIntoView(next);
    }

    /// <summary>A folder of the outline shutting round the selection hands it to the folder, as the keyboard was on its way out of it.</summary>
    private void OnOutlineShutting(FilePaneItem folder, IReadOnlyList<FilePaneItem> gone)
    {
        if (!FileListView.SelectedItems.OfType<FilePaneItem>().Any(gone.Contains)) return;
        Dispatcher.UIThread.Post(() => FileListView.SelectedItem = folder);
    }

    /// <summary>Selects every row of the list on screen — Ctrl+A, wherever the host hears it.</summary>
    public void SelectAll() => ShownList.SelectAll();

    // ── Renaming in place ─────────────────────────────────────────────────

    /// <summary>Only what the host says can be renamed opens for its name to be typed over.</summary>
    private void OnRenameStarting(object? sender, NexaGridEditStartingEventArgs e)
    {
        // A stack stands for many files, and has no one name to type over.
        if (_model is null || e.Item is not FilePaneItem item || item.IsStack || _model.Listing.HoldsPreviousFolder
            || _model.Commands?.CanRename(item) != true)
            e.Cancel = true;
    }

    /// <summary>The name is selected without its extension, as Explorer's is, so typing replaces just the name.</summary>
    private void OnRenameStarted(object? sender, NexaGridEditStartedEventArgs e)
    {
        if (e.Editor is TextBox box && e.Item is FilePaneItem { IsFolder: false }) SelectBaseName(box);
    }

    /// <summary>A name typed over is given as the host gives it. One the place cannot take is said, and the name stays open to be
    /// put right; Escape lets it go.</summary>
    private void OnRenameEnding(object? sender, NexaGridEditEndingEventArgs e)
    {
        e.Handled = true;   // a name is the place's to change, never the row's to write
        if (e.IsCancel || _model?.Commands is not { } commands || e.Item is not FilePaneItem item || e.Text is not { } typed) return;

        if (!commands.Rename(item, typed)) e.Cancel = true;
    }

    /// <summary>Selects the name without its extension, as Explorer does, so typing replaces just the name.</summary>
    public static void SelectBaseName(TextBox box)
    {
        var text = box.Text ?? string.Empty;
        int dot  = text.LastIndexOf('.');
        box.SelectionStart = 0;
        box.SelectionEnd   = dot > 0 ? dot : text.Length;
    }

    /// <summary>
    /// The nearest <typeparamref name="T"/> that is <paramref name="source"/> or holds it on screen, looking no further out than
    /// <paramref name="area"/> — the visual tree only, which ends; what holds an element logically can lead back round.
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

            if (row is { DataContext: FilePaneItem clicked })
            {
                // A row not already in the selection becomes the selection.
                if (!list.SelectedItems.Contains(clicked)) list.SelectedItem = clicked;
                // Only the place's list can be dragged out of: a place home lists is somewhere to go, not a path.
                if (list == FileListView) _listRightDrag.Arm(point.Position);
            }

            _menuOnRelease = list;
            _menuTargets   = row is not { DataContext: FilePaneItem } ? [] : FilePaneListing.EntriesOf(list.SelectedItems);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed) return;
        _deselectOnRelease = null;

        // A heading is the grid's to fold: it neither clears the selection nor starts a drag.
        if (row?.DataContext is FilePaneSection)
        {
            _listDrag.Disarm();
            return;
        }

        if (row is not { DataContext: FilePaneItem item })
        {
            // The empty space below the rows clears the selection; a header or a scroll bar is left alone, so sorting keeps it.
            _listDrag.Disarm();
            if (!list.IsOnChrome(e.Source) && e.KeyModifiers == HeldKeys.None && list.SelectedItems.Count > 0) list.SelectedItems.Clear();
            return;
        }

        if (e.ClickCount > 1) { _listDrag.Disarm(); return; }   // a double-click is an open, never a drag
        if (list == FileListView) _listDrag.Arm(point.Position);

        // The one selected row clicked again is deselected — on release, so this press can still drag it. Its name clicked again
        // is the grid's: a slow second click there types over it, as Explorer's does.
        if (e.KeyModifiers == HeldKeys.None && list.SelectedItems.Count == 1 && ReferenceEquals(list.SelectedItem, item)
            && list.CellUnder(e.Source)?.Column.IsEditable != true)
            _deselectOnRelease = list;
    }

    private void OnListMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(this);

        // A move that reports a button up says what its release would have said, had this list seen it — a menu holding the
        // pointer swallows press and release both, and arming left standing would start a drag nobody began.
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

            ShowMenu(_model.Commands?.MenuFor(_menuTargets) ?? [], menuList);
            e.Handled = true;   // the menu is open: the platform's own context request has nothing left to do
            return;
        }

        _listDrag.Disarm();   // the press is over, whatever else it did or did not become
        if (_deselectOnRelease is not { } list) return;
        _deselectOnRelease = null;
        if (e.KeyModifiers == HeldKeys.None && list.SelectedItems.Count == 1) list.SelectedItem = null;
    }

    /// <summary>The menu key, or Shift+F10: the menu for the selection, or for the place when nothing is selected.</summary>
    private void OnListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not NexaGrid list || _model is null) return;
        e.Handled = true;
        if (e.TryGetPosition(list, out _)) return;   // the pointer's: its menu opened on the release, which a right-drag may take
        ShowMenu(_model.Commands?.MenuFor([.. list.SelectedItems.OfType<FilePaneItem>()]) ?? [], list);
    }

    /// <summary>
    /// Drags the selected rows out — to Explorer, to another tab, to a folder here. What receives them understands only paths it
    /// can open, which the host says; the drag starts once it has, if the button is still down.
    /// </summary>
    private async Task DragOutAsync(PointerEventArgs trigger)
    {
        if (_model?.Commands is not { } commands || _pressed is not { } pressed || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;

        var paths = await commands.PathsToDragAsync(FilePaneListing.EntriesOf(FileListView.SelectedItems));
        if (paths.Count == 0) return;

        var point = trigger.GetCurrentPoint(this).Properties;
        if (!point.IsLeftButtonPressed && !point.IsRightButtonPressed) return;

        using var data = await PayloadTransfer.FromAsync(ComposedPayload.OfFiles(paths, cut: false), storage);
        IsDraggingOut = true;
        try
        {
            await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally
        {
            IsDraggingOut = false;
        }

        // The drag has unwound, so a question its drop left behind can be put now.
        DragOutEnded?.Invoke();
    }

    // ── The folder tree ───────────────────────────────────────────────────

    /// <summary>A folder the person picked in the tree is where the pane goes.</summary>
    private void OnTreeNodeChosen(object? sender, NodeChosenEventArgs e)
    {
        if (_model is not null && e.Node is FilePaneTreeNode node) _model.Navigation.OnTreeNodeSelected(node);
    }

    /// <summary>A right-press picks the folder under it, whose menu opens on release.</summary>
    private void OnTreePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        if (Under<NexaTreeItem>(e.Source, DirectoryTree) is { Row: { } row }) DirectoryTree.SelectedItem = row;
    }

    private void OnTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_model?.Commands is not { } commands) return;
        var node = Under<NexaTreeItem>(e.Source, DirectoryTree) is { Node: FilePaneTreeNode under }
            ? under
            : DirectoryTree.SelectedNode as FilePaneTreeNode;
        if (node is null) return;

        e.Handled = true;
        ShowMenu(commands.MenuForFolder(node), DirectoryTree);
    }

    // ── Menus ─────────────────────────────────────────────────────────────

    /// <summary>The menu this pane opened last, while it is open — what a right-click, the menu key or a host's question shows.</summary>
    public ContextMenu? OpenMenu { get; private set; }

    /// <summary>Opens <paramref name="entries"/> at the pointer over <paramref name="target"/>, as this pane's menu.</summary>
    public ContextMenu? ShowMenu(IReadOnlyList<FilePaneMenuEntry> entries, Control target, Action? closed = null)
    {
        var menu = PaneMenus.Open(entries, target, () =>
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

    // ── Where a drop lands, for a host that takes drops ───────────────────

    /// <summary>Where in the pane a drop at a point lands: the folder, the row washed to show it, and the tree's node.</summary>
    public readonly record struct DropSpot(string Destination, string? Name, Control? Row, NexaTreeItem? Node);

    /// <summary>The folder under <paramref name="at"/> — a folder's row, a tree node, or the place open over a list's background —
    /// or null where the point is on neither list nor tree.</summary>
    public DropSpot? DropSpotAt(DropPoint at)
    {
        if (_model is null) return null;
        var hit = this.ElementUnder(at);

        if (Inside(hit, DirectoryTree))
        {
            var item = Under<NexaTreeItem>(hit, DirectoryTree);
            var node = item?.Node as FilePaneTreeNode;
            return new DropSpot(node?.Path ?? _model.CurrentPath, node?.Name, item is null ? null : item.Header ?? item, item);
        }

        if ((Inside(hit, FileListView) ? FileListView : Inside(hit, DriveListView) ? DriveListView : null) is { } list)
            return list.RowUnder(hit) is { DataContext: FilePaneItem { IsFolder: true } folder } row
                ? new DropSpot(folder.Path, folder.ShownName, row, null)
                : new DropSpot(_model.CurrentPath, null, null, null);

        return null;
    }

    /// <summary>Washes where a drop would land, and brings a tree node whose name is scrolled out of sight back after a pause.</summary>
    public void ShowDropSpot(DropSpot spot)
    {
        _dropHighlight.Show(spot.Row);
        ScheduleTreeReveal(spot.Node);
    }

    /// <summary>Takes the drag's feedback down: the wash, and any tree reveal still waiting.</summary>
    public void ClearDropSpot()
    {
        _dropHighlight.Clear();
        StopTreeReveal();
    }

    /// <summary>Stops a tree reveal still waiting, leaving the wash — a question about the drop keeps it up until answered.</summary>
    public void StopTreeReveal()
    {
        _revealTimer?.Stop();
        _revealCandidate = null;
    }

    // ── The tree, under a drag: a node whose name is scrolled out of sight to the left ──

    private NexaTreeItem? _revealCandidate;
    private DispatcherTimer? _revealTimer;
    private const double RevealMargin = 8;

    /// <summary>
    /// A folder deep in the tree can sit with its name scrolled off to the left, so the row a drag hovers says nothing about which
    /// folder it is. After a pause — long enough that crossing rows on the way elsewhere does not move the view — it is scrolled
    /// back into sight: horizontally only, and only when its left edge is off.
    /// </summary>
    private void ScheduleTreeReveal(NexaTreeItem? node)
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
        if (scroll is null || scroll.Offset.X <= 0 || node.Header is not { Bounds.Height: > 0 } row) return;

        double left = row.TranslatePoint(default, scroll)?.X ?? 0;
        if (left >= 0) return;   // already readable
        scroll.Offset = new Vector(Math.Max(0, scroll.Offset.X + left - RevealMargin), scroll.Offset.Y);
    }
}
