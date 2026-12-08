using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Services;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;
using Avalonia.Threading;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The image viewer: one picture large in the carousel, a grid of them in the album, a strip and one large in explore, or a scattered
/// collage on a board to pan and zoom. A picture's menu — on a card, or on the picture shown — copies or deletes it. Made once for its
/// page and kept until the page closes, when it lets go of the view-model.
/// </summary>
[ViewFor(typeof(ImageViewModel))]
public partial class ImageView : UserControl, IKeyboardHandler, IDisposable
{
    private FullScreenImageWindow? _fullScreen;
    private CollageOverview? _overview;
    private bool _collageCentred;

    private LinkedSurfaces? _linked;

    public ImageView() => InitializeComponent();

    public ImageView(ImageViewModel viewModel) : this()
    {
        ViewModel   = viewModel;
        DataContext = viewModel;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        foreach (var list in new[] { Album, ExploreStrip, CollageItems, TimelineDays, MapChosen })
        {
            list.Tapped += (_, e) =>
            {
                if (ThumbAt(e.Source) is not { } item) return;
                // Ctrl+click picks a card to compare, and leaves which one is on show alone.
                if ((e.KeyModifiers & Avalonia.Input.KeyModifiers.Control) != 0) ViewModel.TogglePickCommand.Execute(item.Index);
                else ViewModel.Select(item.Index);
            };
            list.DoubleTapped += (_, e) =>
            {
                if (ReferenceEquals(list, ExploreStrip) || ThumbAt(e.Source) is not { } item) return;
                ViewModel.OpenInCarousel(item.Index);
                e.Handled = true;
            };
            list.ContextRequested += (_, e) => { if (ThumbAt(e.Source) is { } item) ShowPictureMenu(list, item.Index, e); };
        }
        foreach (var picture in new Control[] { CarouselImageHost, ExplorePicture })
            picture.ContextRequested += (_, e) => ShowPictureMenu(picture, ViewModel.CurrentIndex, e);

        ViewModel.ComparePanes.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(LinkComparison, DispatcherPriority.Loaded);
        if (ViewModel.IsCompare) Dispatcher.UIThread.Post(LinkComparison, DispatcherPriority.Loaded);

        _overview = new CollageOverview(CollageSurface, ViewModel.Thumbnails);
        CollageSurface.Overview = _overview;
        CollageSurface.SizeChanged += (_, _) => CentreCollage();

        // The map: the world as the surface's content, its lines and pins drawn against the zoom as shown; a pin pressed lists its pictures.
        MapSurface.Extent = new CanvasBounds(0, 0, WorldMap.WorldSize, WorldMap.WorldSize);
        MapSurface.PropertyChanged += (_, e) =>
        {
            if (e.Property == PanZoomSurface.ShownViewProperty) WorldMapView.Scale = MapSurface.ShownView.Scale;
        };
        WorldMapView.PinPressed += (_, places) => ViewModel.Map.Choose(places.Select(p => p.Item));
    }

    /// <summary>A month on the timeline's rail pressed: the timeline scrolled so its first day heads the view.</summary>
    private void OnTimelineMonth(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not TimelineMonth month || TimelineDays.ContainerFromItem(month.First) is not { } day) return;
        if (day.TranslatePoint(default, TimelineDays) is { } at) TimelineScroller.Offset = TimelineScroller.Offset.WithY(at.Y);
    }

    public ImageViewModel ViewModel { get; } = null!;

    // The page is on screen while its view is in the window: the shell hosts only the shown pages.
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ViewModel.OnActivated();
        Focus();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        ViewModel.OnDeactivated();
        CloseFullScreen();
        base.OnUnloaded(e);
    }

    // ── IKeyboardHandler: carousel navigation, the turns' history, Edit and Print; Esc exits full-screen ──
    // The shell hands the active page its keys from the window, and skips it while a text box has the keyboard.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers) => ActionFor(key, modifiers) is not null;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (ActionFor(key, modifiers) is not { } action) return false;
        action();
        return true;
    }

    private Action? ActionFor(ConsoleKey key, KeyModifiers modifiers)
    {
        bool ctrl = modifiers.HasFlag(KeyModifiers.Control), shift = modifiers.HasFlag(KeyModifiers.Shift), bare = modifiers == KeyModifiers.None;
        bool featured = ViewModel.IsCarousel || ViewModel.IsExplore;
        return key switch
        {
            ConsoleKey.Z when ctrl && shift && featured => () => ViewModel.RedoEditCommand.Execute(null),
            ConsoleKey.Y when ctrl && featured => () => ViewModel.RedoEditCommand.Execute(null),
            ConsoleKey.Z when ctrl && featured => () => ViewModel.UndoEditCommand.Execute(null),
            ConsoleKey.P when ctrl && !shift && ViewModel.Printing.CanPrint => () => ViewModel.Printing.IsOpen = true,
            ConsoleKey.E when bare && featured => () => ViewModel.OpenInArtistCommand.Execute(null),
            ConsoleKey.I when bare => () => ViewModel.Details.IsOpen = !ViewModel.Details.IsOpen,
            ConsoleKey.T when bare && featured && ViewModel.Fixes.CanFix => () => ViewModel.Fixes.AutoToneCommand.Execute(null),
            ConsoleKey.L when bare && featured && ViewModel.Fixes.CanFix => () => ViewModel.Fixes.StraightenCommand.Execute(null),
            ConsoleKey.B when bare && featured && ViewModel.Fixes.RemoveBackgroundCommand.CanExecute(null) => () => ViewModel.Fixes.RemoveBackgroundCommand.Execute(null),
            ConsoleKey.U when bare && featured && ViewModel.Fixes.UpscaleCommand.CanExecute(null) => () => ViewModel.Fixes.UpscaleCommand.Execute(null),
            ConsoleKey.D when bare && featured && ViewModel.Fixes.CanFix => () => ViewModel.Fixes.DownscaleCommand.Execute(null),
            >= ConsoleKey.D0 and <= ConsoleKey.D5 when bare => () => ViewModel.RateCommand.Execute(key - ConsoleKey.D0),
            >= ConsoleKey.NumPad0 and <= ConsoleKey.NumPad5 when bare => () => ViewModel.RateCommand.Execute(key - ConsoleKey.NumPad0),
            ConsoleKey.X when bare => () => ViewModel.ToggleRejectCommand.Execute(null),
            ConsoleKey.Escape when ViewModel.Slideshow.IsPlaying => () => ViewModel.Slideshow.IsPlaying = false,
            ConsoleKey.Escape when ViewModel.IsFullScreen => ViewModel.ExitFullScreen,
            ConsoleKey.Escape when ViewModel.IsCompare => () => ViewModel.CloseCompareCommand.Execute(null),
            ConsoleKey.Spacebar or ConsoleKey.RightArrow when bare && ViewModel.IsCarousel => ViewModel.StepNext,
            ConsoleKey.LeftArrow when bare && ViewModel.IsCarousel => ViewModel.StepPrevious,
            _ => null,
        };
    }

    // ── A picture's menu ──────────────────────────────────────────────────

    /// <summary>Copy and Delete for the picture at <paramref name="index"/>, opened where it was asked for.</summary>
    private void ShowPictureMenu(Control on, int index, ContextRequestedEventArgs e)
    {
        if (index < 0 || ViewModel.IsEmpty) return;
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                new MenuItem { Header = Str.Get("Images.Menu.Copy"), Command = ViewModel.CopyPictureCommand, CommandParameter = index },
                new Separator(),
                new MenuItem { Header = Str.Get("Images.Menu.Delete"), Command = ViewModel.DeleteCommand, CommandParameter = index },
            },
        };
        menu.Open(on);
        e.Handled = true;
    }

    private static ImageThumbItem? ThumbAt(object? source) =>
        (source as StyledElement)?.DataContext as ImageThumbItem
        ?? (source as Visual)?.GetVisualAncestors().OfType<StyledElement>().Select(a => a.DataContext).OfType<ImageThumbItem>().FirstOrDefault();

    // ── Collage ───────────────────────────────────────────────────────────
    //
    // The gesture, the transform and the overview are the shared pan/zoom surface's. What is the collage's own is what it is a window
    // onto: cards of a fixed footprint scattered across an unbounded canvas, whose extent is wherever the layout happened to put them.

    /// <summary>
    /// The collage opens centred at natural size rather than fitted: these are photographs, and a big pile of them scaled down to fit
    /// is a pile of thumbnails of thumbnails.
    /// </summary>
    private void CentreCollage()
    {
        if (_collageCentred || CollageSurface.Bounds.Width <= 0) return;
        if (CollageGeometry.ContentBounds(ViewModel.Thumbnails.Select(t => (t.CollageX, t.CollageY))) is not { } bounds) return;
        CollageSurface.RestoreView(CollageGeometry.CentreOn(bounds, CollageSurface.Bounds.Width, CollageSurface.Bounds.Height));
        _collageCentred = true;
    }

    // ── Compare ───────────────────────────────────────────────────────────

    /// <summary>
    /// The comparison's pictures zoomed and panned as one, once their panes are laid out: whichever the reader moves, the others
    /// follow. Let go of as the comparison changes or closes.
    /// </summary>
    private void LinkComparison()
    {
        _linked?.Dispose();
        _linked = null;
        var surfaces = CompareGrid.GetVisualDescendants().OfType<FeaturedPicture>().Select(p => p.PictureSurface).ToList();
        if (surfaces.Count > 1) _linked = new LinkedSurfaces(surfaces);
    }

    // ── Full-screen window lifecycle (a view concern, driven by the view-model's flag) ──

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ImageViewModel.IsFullScreen):
                if (ViewModel.IsFullScreen) OpenFullScreen();
                else CloseFullScreen();
                break;
            case nameof(ImageViewModel.IsCompare):
                Dispatcher.UIThread.Post(LinkComparison, DispatcherPriority.Loaded);
                break;
            case nameof(ImageViewModel.IsCollage) when ViewModel.IsCollage:
                CentreCollage();
                break;
                case nameof(ImageViewModel.IsMap) when ViewModel.IsMap:
                // The whole world in the room, once the room is laid out.
                Dispatcher.UIThread.Post(() => MapSurface.FitToContent(glide: false), DispatcherPriority.Loaded);
                break;
        }
    }

    private void OpenFullScreen()
    {
        if (_fullScreen is not null || TopLevel.GetTopLevel(this) is not Window owner) return;

        _fullScreen = new FullScreenImageWindow(ViewModel);
        _fullScreen.Closed += (_, _) =>
        {
            _fullScreen = null;
            if (ViewModel.IsFullScreen) ViewModel.ExitFullScreen();   // closed via Alt+F4 etc.
        };
        _fullScreen.Show(owner);
    }

    private void CloseFullScreen()
    {
        if (_fullScreen is null) return;
        var window = _fullScreen;
        _fullScreen = null;
        window.Close();
    }

    public void Dispose()
    {
        CloseFullScreen();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _overview?.Dispose();
        _linked?.Dispose();
        _overview = null;
        ViewModel.Dispose();
    }
}
