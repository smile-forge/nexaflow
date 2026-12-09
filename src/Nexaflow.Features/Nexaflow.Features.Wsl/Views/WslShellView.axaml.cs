using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Wsl.Views;

/// <summary>
/// Draws a <see cref="WslShellViewModel"/>: the WSL shell page. Everything is bound; what is here is what only the controls can say — the
/// terminal taking the keyboard when the page opens and whenever the variable editor closes, the value box taking it when the editor
/// opens, Ctrl+wheel zooming wherever the pointer is over the page, a file of the Files panel dragged out as itself, and files dropped on
/// the terminal typed in as their Linux paths, or on the Files panel copied into the shell's folder.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes; the view-model, and the shell with it, is let
/// go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(WslShellViewModel))]
public partial class WslShellView : UserControl, IDropTarget, IDisposable
{
    private static readonly string[] DroppedKinds = [DragKinds.Files, DragKinds.FileContents];

    private WslShellViewModel? _model;

    // A press on the Files panel that may become a drag out of it.
    private readonly DragArming _fileDrag = new();
    private PointerPressedEventArgs? _filePressed;

    public WslShellView() => InitializeComponent();

    internal WslShellView(WslShellViewModel model) : this()
    {
        _model      = model;
        DataContext = model;
        model.PropertyChanged += OnModelPropertyChanged;

        // Ctrl+wheel zooms wherever it is over the page; a plain wheel goes on to what is under it.
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);

        FilesList.AddHandler(PointerPressedEvent, OnFilePressed, RoutingStrategies.Tunnel);
        FilesList.AddHandler(PointerMovedEvent, OnFileMoved, RoutingStrategies.Tunnel);
        FilesList.AddHandler(PointerReleasedEvent, (_, _) => _fileDrag.Disarm(), RoutingStrategies.Tunnel);

        FilesList.ContextRequested   += (_, e) => OpenRowMenu<TerminalFsEntry>(e, FilesList, "FileMenu");
        EnvList.ContextRequested     += (_, e) => OpenRowMenu<EnvVar>(e, EnvList, "EnvVarMenu");
        HistoryList.ContextRequested += (_, e) => OpenRowMenu<string>(e, HistoryList, "HistoryMenu");

        // A suggestion clicked is taken, and the terminal keeps the keyboard.
        CompletionList.AddHandler(PointerReleasedEvent, OnCompletionClicked, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Opens <paramref name="list"/>'s row menu, the resource <paramref name="menuKey"/>, on the <typeparamref name="TRow"/> under
    /// the pointer — or under the keyboard's focus, for the menu key — so the menu's items act on that row. Not on the list's blank space.</summary>
    private void OpenRowMenu<TRow>(ContextRequestedEventArgs e, Control list, string menuKey) where TRow : class
    {
        if (e.Source is not StyledElement hit || Resources[menuKey] is not ContextMenu menu) return;
        if (RowUnder<TRow>(hit, list) is not { } row) return;
        e.Handled = true;
        PointerMenus.OpenAt(menu, list, row);
    }

    /// <summary>The <typeparamref name="TRow"/> a row of <paramref name="list"/> shows, found from <paramref name="hit"/> up to the list.</summary>
    private static TRow? RowUnder<TRow>(StyledElement hit, StyledElement list) where TRow : class
    {
        for (StyledElement? at = hit; at is not null && !ReferenceEquals(at, list); at = at.Parent)
            if (at.DataContext is TRow row && !ReferenceEquals(at.DataContext, list.DataContext)) return row;
        return null;
    }

    /// <summary>The page closed: the page lets go of the distro's shell.</summary>
    public void Dispose()
    {
        if (_model is null) return;
        RemoveHandler(PointerWheelChangedEvent, OnWheel);
        _model.PropertyChanged -= OnModelPropertyChanged;
        _model.Dispose();
        _model = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>The page is on screen: the terminal takes the keyboard, so what is typed goes to the shell.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Terminal.Focus();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_model is { } model && model.Zoom.TryWheel(e)) e.Handled = true;
    }

    /// <summary>A card over the terminal takes the keyboard into its first box as it opens — the variable's value, the sync's folder — and
    /// the terminal takes it back once no card is up. Suggestions open under the cursor, and the one chosen is kept in view.</summary>
    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model is not { } model) return;
        switch (e.PropertyName)
        {
            case nameof(WslShellViewModel.CompletionVisible) when model.CompletionVisible:
                if (Terminal.CursorBounds is { } cursor) CompletionPopup.PlacementRect = cursor;
                return;
            case nameof(WslShellViewModel.SelectedCompletion) when model.SelectedCompletion is { } chosen:
                CompletionList.ScrollIntoView(chosen);
                return;
            case nameof(WslShellViewModel.EnvEditVisible) or nameof(WslShellViewModel.SyncEditVisible) or nameof(WslShellViewModel.RunOutputVisible):
                Dispatcher.UIThread.Post(() =>
                {
                    if (model.EnvEditVisible) EnvEditValueBox.Focus();
                    else if (model.SyncEditVisible) SyncWindowsFolderBox.Focus();
                    else if (!model.RunOutputVisible) Terminal.Focus();
                }, DispatcherPriority.Input);
                return;
        }
    }

    private void OnCompletionClicked(object? sender, PointerReleasedEventArgs e)
    {
        if (_model is not { } model || (e.Source as Control)?.DataContext is not Nexaflow.Features.Wsl.Models.ShellCompletion chosen) return;
        model.AcceptCompletionCommand.Execute(chosen);
        Terminal.Focus();
    }

    // ── A file dragged out of the Files panel ─────────────────────────────

    private void OnFilePressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(FilesList);
        if (!point.Properties.IsLeftButtonPressed || e.ClickCount > 1)
        {
            _fileDrag.Disarm();
            return;
        }
        _filePressed = e;
        _fileDrag.Arm(point.Position);
    }

    private void OnFileMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(FilesList);
        _fileDrag.ObserveButton(point.Properties.IsLeftButtonPressed);
        if (!_fileDrag.ShouldStart(point.Position)) return;
        _fileDrag.Disarm();
        _ = DragFileOutAsync();
    }

    /// <summary>The selected entry dragged out as itself — its <c>\\wsl.localhost</c> path — so it drops on another program, or on the bar.</summary>
    private async Task DragFileOutAsync()
    {
        if (_model is not { } model || _filePressed is not { } pressed || FilesList.SelectedItem is not TerminalFsEntry entry
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;

        using var data = await PayloadTransfer.FromAsync(ComposedPayload.OfFiles([model.WindowsPathOf(entry)], cut: false), storage);
        await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy);
    }

    // ── Files dropped on the terminal ─────────────────────────────────────

    public IReadOnlyList<string> AcceptedKinds => DroppedKinds;

    /// <summary>The terminal takes files as their Linux paths, typed; the Files panel takes them as files, copied into the shell's folder —
    /// and says so while they are over it.</summary>
    public DropOffer? OfferDrop(DropRequest request)
    {
        var under = this.ElementUnder(request.At);
        if (DropHitTesting.IsInside(under, Terminal))
        {
            ShowFilesDropHint(false);
            return new DropOffer(DropEffect.Copy);
        }
        var copies = _model is { } model && DropHitTesting.IsInside(under, FilesPanel) && model.CanCopyIn(request.Payload);
        ShowFilesDropHint(copies);
        return copies ? new DropOffer(DropEffect.Copy) : null;
    }

    public void EndDropHover() => ShowFilesDropHint(false);

    private void ShowFilesDropHint(bool shown)
    {
        if (shown && _model is { } model) FilesDropHintText.Text = Str.Format("Wsl.Files.DropHereFormat", model.ShownPath);
        FilesDropHint.IsVisible = shown;
    }

    public Task AcceptDropAsync(DropRequest request)
    {
        ShowFilesDropHint(false);
        if (_model is not { } model) return Task.CompletedTask;

        if (DropHitTesting.IsInside(this.ElementUnder(request.At), Terminal))
        {
            if (model.FormatDroppedPaths(request.Payload) is { } text)
            {
                model.Type(text);
                Terminal.Focus();
            }
        }
        else model.CopyIn(request.Payload);
        return Task.CompletedTask;
    }
}
