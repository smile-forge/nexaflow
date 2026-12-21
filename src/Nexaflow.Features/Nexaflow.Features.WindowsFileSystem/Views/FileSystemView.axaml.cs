using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.Interaction;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.FilePane;
using Nexaflow.Visuals.Avalonia.FilePane.Controls;
using HeldKeys = Avalonia.Input.KeyModifiers;
using KeyModifiers = Nexaflow.Interaction.KeyModifiers;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;


namespace Nexaflow.Features.WindowsFileSystem.Views;

/// <summary>
/// Draws a <see cref="FileSystemViewModel"/>: the file browser — the shared file pane (<see cref="FilePaneView"/>) with the
/// browser's own around it: the operations in flight over the tree, the folder's viewlets over the list, the action strip beside
/// it, the create picker and the Define-New wizard over the page. What it holds itself is only what the bindings cannot — a strip
/// tile's drag to the ribbon and its menus, the drop taken in, and the focus.
/// </summary>
[ViewFor(typeof(FileSystemViewModel))]
public partial class FileSystemView : UserControl, IDropTarget, IKeyboardHandler
{
    private readonly FileSystemViewModel? _model;
    private readonly IKeyboardHandler? _actionKeys;   // shortcut keys → the strip's actions

    // A press on a strip tile that may become a drag to the ribbon.
    private readonly DragArming _tileDrag = new();
    private FileActionViewModel? _tileDragAction;
    private PointerPressedEventArgs? _pressed;

    // ── Drops ──
    private DropPlan? _pendingChoice;     // a right-drop's question, not yet put
    private ContextMenu? _choiceMenu;     // the drop question while it is up

    public FileSystemView() => InitializeComponent();

    public FileSystemView(FileSystemViewModel model) : this()
    {
        _model      = model;
        _actionKeys = new FileSystemKeyboardHandler(model);
        // The pane's slots sit inside the pane, whose data is the pane: what the browser puts there speaks to the browser — given its
        // own before the page's is set, so it never takes the pane's for a moment, which its bindings were never written for.
        OperationsPanel.DataContext = model.FileOperations;
        OverTheList.DataContext     = model;   // the hint while places are to come, and the viewlets in a bar mode
        FullViewlet.DataContext     = model;
        ActionStrip.DataContext     = model;

        DataContext = model;

        model.PropertyChanged += OnModelChanged;
        Pane.DragOutEnded     += AskPendingChoice;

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
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _model?.AttachToShell();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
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
        if (e.PropertyName == nameof(FileSystemViewModel.CreateOverlayVisible) && _model?.CreateOverlayVisible == true)
        {
            // Once the card is laid out: a box still hidden cannot take the focus.
            Deferred.AfterLayout(CreateFileNameBox, () =>
            {
                CreateFileNameBox.Focus();
                FilePaneView.SelectBaseName(CreateFileNameBox);
            });
        }
    }

    /// <summary>The nearest <typeparamref name="T"/> that is <paramref name="source"/> or holds it on screen, no further out
    /// than <paramref name="area"/>.</summary>
    private static T? Under<T>(object? source, Avalonia.Visual area) where T : Avalonia.Visual
    {
        for (var at = source as Avalonia.Visual; at is not null; at = Avalonia.VisualTree.VisualExtensions.GetVisualParent(at))
        {
            if (at is T found) return found;
            if (ReferenceEquals(at, area)) break;
        }
        return null;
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
        _ = DragTileAsync(_model.PinPayloadFor(action));
    }

    private void OnStripReleased(object? sender, PointerReleasedEventArgs e)
    {
        _tileDrag.Disarm();
        _tileDragAction = null;
    }

    private async Task DragTileAsync(RibbonHandlers.FileActionPinPayload payload)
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
        Pane.ShowMenu(entries, ActionStrip);
    }

    /// <summary>The menu this view opened last, while it is open — what a right-click, the menu key or a right-drop shows.</summary>
    internal ContextMenu? OpenMenu => Pane.OpenMenu;

    // ── New, and Define New ───────────────────────────────────────────────

    private void OnCreateNameFocused(object? sender, FocusChangedEventArgs e)
    {
        if (sender is TextBox box) FilePaneView.SelectBaseName(box);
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
        Pane.ShowMenu([.. tokens.Select(t => new FilePaneMenuEntry(default, null, Nexaflow.Localization.Str.Get(t.Key),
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
    // Ctrl+A selects the rows; the rest go through the strip's actions, the same path as clicking them. The shell skips this while a
    // text box has the focus, so a field keeps its own editing keys.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers)
        => (key == ConsoleKey.A && modifiers == KeyModifiers.Control) || _actionKeys?.CanProcessKey(key, modifiers) == true;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (key == ConsoleKey.A && modifiers == KeyModifiers.Control)
        {
            Pane.SelectAll();
            return true;
        }
        return _actionKeys?.ProcessKey(key, modifiers) == true;
    }

    // ── IDropTarget: the whole page takes files ───────────────────────────

    private static readonly string[] DroppableKinds = [DragKinds.Files, DragKinds.FileContents];

    public IReadOnlyList<string> AcceptedKinds => DroppableKinds;

    public DropOffer? OfferDrop(DropRequest request)
    {
        if (_model is null || Pane.DropSpotAt(request.At) is not { } spot)
        {
            Pane.ClearDropSpot();
            return null;
        }

        // Refused during the hover, not complained about after: dropping something onto itself means nothing, and four pixels of
        // drift in an ordinary click are enough to make one.
        var target = _model.DropTarget;
        if (string.IsNullOrEmpty(spot.Destination) || target.IsSelfDrop(request.Payload, spot.Destination))
        {
            Pane.ClearDropSpot();
            return DropOffer.Refused;
        }

        Pane.ShowDropSpot(spot);

        // A right-drag has decided nothing yet, so the hint cannot promise a direction — but the effect must be something, or the
        // drop is never delivered and there is nothing to ask about.
        if (request.AsksChoice) return new DropOffer(DropEffect.Copy, target.GetChoicePrompt(spot.Name));

        bool move = IsMove(request);
        return new DropOffer(move ? DropEffect.Move : DropEffect.Copy, target.GetDropDescription(spot.Name, move));
    }

    /// <summary>Shift moves — files that have a place to be moved from.</summary>
    private static bool IsMove(DropRequest request)
        => request.Modifiers.HasFlag(KeyModifiers.Shift) && request.Payload.Contains(DragKinds.Files);

    public Task AcceptDropAsync(DropRequest request)
    {
        if (_model is null || Pane.DropSpotAt(request.At) is not { } spot) return Task.CompletedTask;

        if (request.AsksChoice)
        {
            // Planned now, asked once the platform's drop has returned: a menu opened inside its callback would hold the drop up.
            // The destination's wash stays up — with the folder's name out of the menu's words it is what says where "here" is —
            // and comes down when the menu is answered.
            if (_model.DropTarget.Capture(request.Payload, spot.Destination) is not { } plan) return Task.CompletedTask;
            _pendingChoice = plan;
            Deferred.Soon(AskPendingChoice);
            return Task.CompletedTask;
        }

        _model.DropTarget.Drop(request.Payload, spot.Destination, IsMove(request));
        return Task.CompletedTask;
    }

    public void EndDropHover()
    {
        Pane.StopTreeReveal();
        if (_pendingChoice is null && _choiceMenu is null) Pane.ClearDropSpot();   // else it is the question's to take down
    }

    /// <summary>
    /// Puts a right-drop's question — but never while the pane's own drag is still on the stack: a menu opened inside that loop
    /// would take clicks that are still the drag's, and the next one would land as another drop wherever the pointer is. A drag
    /// from outside the app has no loop of ours, and is asked by the post that captured it.
    /// </summary>
    private void AskPendingChoice()
    {
        if (Pane.IsDraggingOut || _pendingChoice is not { } plan || _model is null) return;
        _pendingChoice = null;

        var question = _model.AskAbout(plan);
        question.Answered += () => Pane.ClearDropSpot();
        _choiceMenu = Pane.ShowMenu(question.Entries, this, closed: () =>
        {
            _choiceMenu = null;
            // Dismissed without a choice is a cancel — put off, so a chosen item's own command runs first.
            Deferred.Soon(question.Dismiss);
        });
    }
}
