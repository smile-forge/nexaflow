using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Ast;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Avalonia.Media.Imaging;

namespace Nexaflow.Features.Writing.Views;

/// <summary>
/// Draws a <see cref="WritingViewModel"/>: the Writing page. What it holds here is what only the surfaces can say or do — where the reader is
/// in the document, what a search found on the rendered page, a picture of a block, the copy and the paste a surface asks its page for — handed
/// to the view-model through its hooks, and the columns the two halves stand in, laid out for the view mode and held at one place in the split.
/// The view is kept for as long as its page is open, and lets go of the view-model when the page closes.
/// </summary>
[ViewFor(typeof(WritingViewModel))]
public partial class WritingView : UserControl, IDisposable
{
    private readonly WritingViewModel? _model;
    private readonly SplitColumns? _columns;
    private readonly SplitPairing? _pairing;

    /// <summary>How wide the outline panel was left, to be given back when it opens again.</summary>
    private double _outlineWidth = 260;

    /// <summary>Where to land in the document once it is laid out, asked for before the tab was shown.</summary>
    private Action? _landing;

    public WritingView() => InitializeComponent();

    public WritingView(WritingViewModel viewModel) : this()
    {
        _model = viewModel;
        DataContext = viewModel;
        _columns = new SplitColumns(Halves.ColumnDefinitions[0], Halves.ColumnDefinitions[1], Halves.ColumnDefinitions[2]);
        _pairing = new SplitPairing(SourceBox, Editor, this);

        // The file read again — changed on disk, or editing stopped with what was written let go of: the reader put back where they stood.
        viewModel.HoldPlace = () =>
        {
            var mode = viewModel.ViewMode;
            var at = _pairing.ReaderAt(mode);
            var fromSource = mode is WritingViewMode.Source || (mode is WritingViewMode.Split && _pairing.LedBySource);
            return () => NextLayout.Then(this, () => _pairing.ArriveAt(at, fromSource, mode));
        };

        // Copying and pasting in this page's text, as IO.Documents writes a copy and reads a paste.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        NexaTextSurface.AddPastingHandler(this, (_, e) => e.Pasted = ContentClipboard.ReadAsync(ClipboardRouter.ClipboardFor(this)));

        // A link out of the document is the shell's to route, the same as one pressed on a post-it or in a code comment. Unhandled leaves
        // it to open the way any other link does.
        Editor.LinkNavigate += (_, e) => e.Handled = viewModel.FollowLink(e.Url);

        // What a block's corner offers to save: its picture, as it is shown on the page, kept where the reader says.
        Editor.BlockSaving += OnBlockSaving;

        // Search: the rendered surface marks its own matches; the raw half washes the places the view-model hands it. The view-model decides
        // which is searched.
        viewModel.FindInRendered = (matcher, from) =>
        {
            Editor.Find(matcher.Occurrences, from);
            return RenderedMatch.All(Editor.Found.Count, Editor.Preview);
        };
        viewModel.RenderedFound         = () => (Editor.Found, Editor.At);
        viewModel.StepRendered          = Editor.Step;
        viewModel.ClearRendered         = Editor.Stop;
        viewModel.RenderedMarkPositions = Editor.SearchMarkPositions;
        viewModel.SourceMarkPositions   = SourceBox.SearchMarkPositions;
        viewModel.SourceSelectionRequested += SelectInSource;

        // What of the document is on screen, for the assistant: the stretch the surface being read shows.
        viewModel.ShownStretch = () => viewModel.ShowRendered ? (Editor.ShownFrom, Editor.ShownUntil) : (SourceBox.ShownFrom, SourceBox.ShownUntil);

        // What is printed is the document as the surface draws it, in the faces, pictures and data it is drawn with.
        viewModel.Printable = () => Editor.Printable(viewModel.FileName);

        // Laid out again — folded, opened, laid further, written in — so where the matches stand is read again.
        Editor.PreRender += (_, _) => viewModel.RenderedLaidOut();
        SourceBox.PreRender += (_, _) => viewModel.SourceLaidOut();

        // A heading came, went or now says something else: the outline lists the rendered document's headings again, while it shows.
        Editor.OutlineChanged += (_, _) => ListOutline();

        // In the split the halves are held at one place in the document; and the outline marks the section the rendered half is at.
        SourceBox.PlaceChanged += (_, _) => _pairing.Moved(fromSource: true, viewModel.IsSplit);
        Editor.PlaceChanged += (_, _) =>
        {
            _pairing.Moved(fromSource: false, viewModel.IsSplit);
            FollowReader();
        };

        // The view mode, the outline, the raw half's search: the surfaces follow what the page says.
        viewModel.PropertyChanged += OnViewModelChanged;

        // Ctrl+wheel zooms over either surface, ahead of the surface's own scrolling; a plain wheel still scrolls.
        AddHandler(PointerWheelChangedEvent, (_, e) => e.Handled = viewModel.Zoom.TryWheel(e), RoutingStrategies.Tunnel);

        // A press on a row of the outline, or Enter on the one the arrow keys picked, goes to its heading.
        OutlineList.Tapped += (_, e) =>
        {
            if (e.Source is StyledElement { DataContext: WritingOutlineItem item }) GoTo(item);
        };
        OutlineList.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || OutlineList.SelectedItem is not WritingOutlineItem item) return;
            GoTo(item);
            e.Handled = true;
        };

        // Asked for the language to translate into: the box takes the keyboard, so typing one works at once.
        TranslatePopup.Opened += (_, _) => NextLayout.Then(TranslateTo, () => TranslateTo.Focus());

        // Enter translates and Escape leaves it untranslated, wherever the keyboard is in the popup: answered before the language box,
        // which would keep both for itself — Enter only while its list is closed, when it is not picking from it.
        TranslatePanel.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) viewModel.CancelTranslateCommand.Execute(null);
            else if (e.Key == Key.Enter && !TranslateTo.IsDropDownOpen) viewModel.TranslateCommand.Execute(null);
            else return;

            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        // Asked to land somewhere in the document: opened at a saved reference — a summary's heading leading back here — or at a heading
        // named by its titles; and asked again while the tab shows it.
        viewModel.PlaceRequested += LandAtPlace;
        viewModel.HeadingRequested += LandAtHeading;
        if (viewModel.InitialPlace is { } place) LandAtPlace(place);
        else if (viewModel.InitialHeading is { Count: > 0 } heading) LandAtHeading(heading);
    }

    /// <summary>The page shown: the file watched again, and a landing asked for before it was made, once the document has been laid out.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _model?.OnScreen(true);

        if (_landing is not { } landing) return;
        _landing = null;
        NextLayout.Then(this, landing);
    }

    /// <summary>The page put away — another tab in front of it: a change on disk meanwhile is heard as one when it is back.</summary>
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _model?.OnScreen(false);
    }

    private void LandAtPlace(string place) => LandAt(() => Editor.GoTo(ContentPath.Read(place)));

    private void LandAtHeading(IReadOnlyList<string> heading) => LandAt(() => Editor.ScrollToHeading(heading));

    /// <summary>
    /// Lands somewhere in the document: at once where the tab is showing, and otherwise once it is shown and laid out — the last landing asked
    /// for is the one made.
    /// </summary>
    private void LandAt(Action land)
    {
        if (IsLoaded) NextLayout.Then(this, land);
        else _landing = land;
    }

    /// <summary>
    /// What a block's picture is drawn on: the page it is shown on, so it reads the same wherever it is pasted.
    /// </summary>
    private IBrush? Ground => this.TryFindResource("BgBrush", ActualThemeVariant, out var ground) ? ground as IBrush : null;

    /// <summary>
    /// A picture of one block, kept where the reader says. Asked for by the block's own corner, which the engine draws and offers wherever
    /// the language it is written in says a picture of it is worth keeping.
    /// </summary>
    private void OnBlockSaving(object? sender, ContentBlockSavingEventArgs e)
    {
        if (e.Handled || _model is null || Editor.CapturePicture(e.Block, Ground) is not { } picture) return;

        using var png = new MemoryStream();
        using (picture) picture.Save(png, PngBitmapEncoderOptions.Default);

        _ = _model.SavePictureAsync(png.ToArray(), ContentNested.Language(e.Block));
        e.Handled = true;
    }

    /// <summary>
    /// Follows the view-model. The view mode laid out — the columns given their widths, the caret put where the slider was going, the
    /// reader kept where they were and a live search carried on from the match they were on; the outline opened or closed; the raw half's
    /// search washed in it.
    /// </summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model is null) return;

        switch (e.PropertyName)
        {
            case nameof(WritingViewModel.ShowOutline):
                OutlineShown(_model.ShowOutline);
                break;

            case nameof(WritingViewModel.SourceSearch):
                SourceBox.ShowFound(_model.SourceSearch.Places, _model.SourceSearch.At);
                break;

            case nameof(WritingViewModel.ViewMode):
                ViewModeChanged(_model.ViewMode);
                break;
        }
    }

    /// <summary>
    /// Lays the halves out for <paramref name="mode"/>, then puts the caret where the slider was going. Sliding toward Source lands in the raw
    /// box and back toward Rendered in the rendered editor — which in the split is whichever half just appeared — so typing works the moment
    /// the pane arrives. The reader stays where they were in the document, and a live search goes on from the match they were on.
    /// </summary>
    private void ViewModeChanged(WritingViewMode mode)
    {
        if (_columns is null || _pairing is null || _model is null || mode == _columns.LaidOut) return;

        var was = _columns.LaidOut;
        var towardsSource = mode > was;

        // Read before the columns change: the half going away has no layout left to say it from afterwards.
        var at = _pairing.ReaderAt(was);
        var fromSource = was is WritingViewMode.Source || (was is WritingViewMode.Split && _pairing.LedBySource);

        _columns.LayOut(mode);

        // Neither half has a layout to be anywhere in until the new column widths have been through one, so the reader is put back after it.
        // A search carried across goes on after that, once the halves have let go of each other: bringing its match into view moves a half,
        // which the other then follows as it follows the reader.
        NextLayout.Then(this, () =>
        {
            if (towardsSource) SourceBox.Focus();
            else               Editor.Focus();

            _pairing.ArriveAt(at, fromSource, _model.ViewMode);
            NextLayout.Then(this, _model.CarrySearchToShownSurface);
        });
    }

    /// <summary>
    /// The outline opened or closed: its column and handle take their room, or give it back — the width it was left at kept for when it
    /// opens again — and, open, it lists what the document has now and marks where the reader is.
    /// </summary>
    private void OutlineShown(bool shown)
    {
        var outline = Body.ColumnDefinitions[0];
        var handle = Body.ColumnDefinitions[1];

        if (shown)
        {
            outline.MinWidth = 160;
            outline.Width = new GridLength(_outlineWidth);
            handle.Width = new GridLength(4);
            ListOutline();
            return;
        }

        if (outline.ActualWidth > 0) _outlineWidth = outline.ActualWidth;

        outline.MinWidth = 0;
        outline.Width = new GridLength(0);
        handle.Width = new GridLength(0);
    }

    /// <summary>The rendered document's headings listed as the outline, while it shows, the section being read marked.</summary>
    private void ListOutline()
    {
        if (_model is not { ShowOutline: true }) return;

        _model.TakeOutline(Editor.Headings);
        FollowReader();
    }

    /// <summary>Whether the rendered half is going to a heading the outline was pressed on, so the move it makes is not read as the reader's.</summary>
    private bool _goingTo;

    /// <summary>
    /// Goes to the heading of <paramref name="item"/>, and marks it: the heading is brought into view, often below a section that still stands
    /// at the top of the page, and the reader means the one they pressed. The outline follows the reader again from their next move.
    /// </summary>
    private void GoTo(WritingOutlineItem item)
    {
        if (_model is null) return;

        _goingTo = true;
        Editor.Show(item.Heading);
        _model.OutlineAt = item;
        NextLayout.Then(this, () => _goingTo = false);
    }

    /// <summary>The outline marks the section the rendered half now stands in, while it shows.</summary>
    private void FollowReader()
    {
        if (_goingTo || _model is not { ShowOutline: true }) return;

        _model.Reading(Editor.ShownFrom, Editor.StartOf);
        if (OutlineList.SelectedItem is { } marked) OutlineList.ScrollIntoView(marked);
    }

    /// <summary>
    /// Picks out a match in the raw half and brings it onto the page. The keyboard stays where the reader left it: the wash shows every match
    /// whether or not the half has it. Queued after layout, because a change of view lays the half out in the same beat, and it has no layout
    /// to bring anything onto until that lands.
    /// </summary>
    private void SelectInSource(int offset, int length) => NextLayout.Then(this, () => SourceBox.PickOut((offset, length)));

    /// <summary>The page closed: the view-model lets go of this view — its events, and the hooks it was handed into the surfaces.</summary>
    public void Dispose()
    {
        if (_model is not { } model) return;

        model.PropertyChanged -= OnViewModelChanged;
        model.SourceSelectionRequested -= SelectInSource;
        model.PlaceRequested -= LandAtPlace;
        model.HeadingRequested -= LandAtHeading;
        model.FindInRendered = null;
        model.RenderedFound = null;
        model.StepRendered = null;
        model.ClearRendered = null;
        model.RenderedMarkPositions = null;
        model.SourceMarkPositions = null;
        model.Printable = null;
        model.HoldPlace = null;
        model.ShownStretch = null;
        GC.SuppressFinalize(this);
    }
}
