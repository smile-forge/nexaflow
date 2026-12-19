using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.Details;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Kept;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;
using Nexaflow.Features.Common.Conversion;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Markdown.Layout.Printing;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Features.Images.Editing.Screen;
using Nexaflow.Features.Images.Model;
using System.Text.Json.Nodes;

namespace Nexaflow.Features.Images.ViewModels;

public partial class ImageViewModel : ObservableObject, IPageViewModel, IContextPreview, IFeaturedPicture, IDisposable, IAsyncDisposable
{
    private const int ThumbSize = 200;

    /// <summary>The longest side the assistant is shown, in pixels.</summary>
    private const int CaptureEdge = 2048;



    // Auto-advance intervals per speed slider position (Slow / Medium / Fast).
    private static readonly TimeSpan[] _autoIntervals =
        [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(1)];

    // ── Image collection ──────────────────────────────────────────────────

    private readonly List<string> _paths;
    private readonly IShellServices _shell;
    private readonly IUiTimer _autoTimer;
    private readonly CancellationTokenSource _cts = new();

    // What the viewer has under way on its pictures' files off the UI thread: ratings read, bursts found, previews and thumbnails made.
    private readonly PictureFileWork _work = new();
    private bool _thumbsRequested;
    private bool _collageComputed;

    // The tab opened one picture and walks its folder from it; and, while the folder's pictures are being joined, the picture on
    // show is only pointed at again, not shown afresh.
    private bool _walksFolder;
    private bool _joiningFolder;

    // The way the reader last stepped: forward until they step back.
    private int _stepDirection = 1;

    /// <summary>The longest side of the quick look shown while a picture decodes: Windows keeps its thumbnails up to this size.</summary>
    private const int PreviewEdge = 512;

    /// <summary>The picture a quick look stands in for, until its first frame is drawn.</summary>
    private ImageEditSession? _previewFor;

    /// <summary>How long a rating waits for the reader to settle before it is written: 3 then 4 writes one rating.</summary>
    private static readonly TimeSpan RatingPause = TimeSpan.FromMilliseconds(350);

    /// <summary>Ratings on their way into the pictures' files.</summary>
    private readonly RatingWrites _ratingWrites;

    /// <summary>The pictures rated in this viewer, whose ratings a read of the files begun before is not to overwrite.</summary>
    private readonly HashSet<string> _ratedHere = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The read of the set's ratings under way, stopped when the set changes.</summary>
    private CancellationTokenSource? _ratingsRead;

    // The set's ratings being read, which a picture being deleted waits on to let go of its file.
    private Task _ratingsReading = Task.CompletedTask;

    /// <summary>Every picture of the set, rated or not; the cards shown are those the rating filter admits.</summary>
    private readonly List<ImageThumbItem> _all = [];

    /// <summary>When and where each picture was taken, read once and kept: what the timeline, the map and the bursts go by.</summary>
    private readonly ShotFactsCache _facts;

    /// <summary>The ways the set can be narrowed by rating, in the reader's language; the first shows all.</summary>
    public IReadOnlyList<RatingFilter> RatingFilters { get; } = RatingFilter.Choices();

    /// <summary>
    /// Which pictures of the set are shown, by how they are rated. A picture rated out of it while it shows stays until the filter
    /// changes, so nothing moves under the reader's hand.
    /// </summary>
    [ObservableProperty] private RatingFilter _ratingFilter = null!;

    /// <summary>The filter is offered while the set has more than one picture, however few it shows.</summary>
    public bool ShowsRatingFilter => _all.Count > 1;

    /// <summary>The set has pictures, but none rated the way the filter asks: a note says so.</summary>
    public bool IsFilteredOut => _all.Count > 0 && _paths.Count == 0;

    /// <summary>
    /// A quick look at the picture coming, while it has no pixels of its own yet — Windows' thumbnail of it, which it keeps for
    /// File Explorer, so a jump across the set or the first picture opened shows something at once; it gives way to the picture
    /// itself as soon as that is drawn. None while the picture is already decoded, which is the usual case one step at a time.
    /// </summary>
    [ObservableProperty] private Bitmap? _preview;

    // ── The picture on show ───────────────────────────────────────────────

    private readonly ImageEditingServices _editing;
    private readonly ImageSessionCache _sessions;
    private readonly IUiTimer _thumbRefresh;

    [ObservableProperty] private int _currentIndex;

    [ObservableProperty] private string _currentFileName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImageCountText), nameof(IsEmpty))]
    private int _totalImages;


    // ── View mode ─────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCarousel))]
    [NotifyPropertyChangedFor(nameof(IsAlbum))]
    [NotifyPropertyChangedFor(nameof(IsExplore))]
    [NotifyPropertyChangedFor(nameof(IsCollage))]
    [NotifyPropertyChangedFor(nameof(IsCompare))]
    [NotifyPropertyChangedFor(nameof(IsTimeline))]
    [NotifyPropertyChangedFor(nameof(IsMap))]
    [NotifyPropertyChangedFor(nameof(ShowsCompare))]
    [NotifyPropertyChangedFor(nameof(ShowsEditedMark))]
    private ImageViewMode _viewMode = ImageViewMode.Carousel;

    public bool IsCarousel => ViewMode == ImageViewMode.Carousel;
    public bool IsAlbum    => ViewMode == ImageViewMode.Album;
    public bool IsExplore  => ViewMode == ImageViewMode.Explore;
    public bool IsCollage  => ViewMode == ImageViewMode.Collage;

    public bool IsTimeline => ViewMode == ImageViewMode.Timeline;

    public bool IsMap      => ViewMode == ImageViewMode.Map;

    public bool IsCompare  => ViewMode == ImageViewMode.Compare;

    /// <summary>"1 image" / "N images": the context preview's caption.</summary>
    public string ImageCountText => TotalImages == 1
        ? Str.Get("Images.Header.ImageCountOne")
        : Str.Format("Images.Header.ImageCountManyFormat", TotalImages);

    /// <summary>The picture on show, with its edits, as the screen draws it.</summary>
    public PictureStage Stage { get; }

    /// <summary>Making a video from the picture on screen, where the workspace can.</summary>
    public MakeVideoViewModel MakeVideo { get; }

    /// <summary>The picture on screen read as a page of writing, its text beside it.</summary>
    public ReadPageViewModel ReadPage { get; }

    /// <summary>What the picture's file says about it — camera, exposure, date, place — in the panel on the left.</summary>
    public ImageDetailsViewModel Details { get; }

    // ── View state ────────────────────────────────────────────────────────

    /// <summary>When true the image is scaled to fit the viewer; when false it is shown at 100%.</summary>
    [ObservableProperty] private bool _fitToWindow = true;

    /// <summary>When true the current image is presented full-screen in a borderless window.</summary>
    [ObservableProperty] private bool _isFullScreen;

    // ── What the toolbar shows ────────────────────────────────────────────

    /// <summary>
    /// Ready once the picture on show is decoded — or failed to be — so what the assistant is told of it, and what it captures, is the
    /// picture rather than a gap: a page made without a view decodes as soon as it shows a picture, as one in a tab does.
    /// </summary>
    public bool IsContextReady => CurrentSession is not { Proxy: null } || Stage.LoadFailed;

    /// <summary>The photo on show; null while nothing is.</summary>
    public ImageEditSession? CurrentSession => Stage.CurrentSession;

    /// <summary>The frame presented, as the screen shows it.</summary>
    public Bitmap? CurrentImage => Stage.CurrentImage;

    /// <summary>The current photo carries edits — what the "edited" badge says.</summary>
    public bool IsEdited => Stage.IsEdited;

    /// <summary>The sub-view selector: several images.</summary>
    public bool ShowsSubViewSelector => HasMultiple;

    /// <summary>The "edited" mark beside the heading, where one photo is featured.</summary>
    public bool ShowsEditedMark => IsEdited && (IsCarousel || IsExplore);

    /// <summary>The tab holds no picture any more — the last deleted: a note says so.</summary>
    public bool IsEmpty => _all.Count == 0;

    /// <summary>The History page's filters and the entry shown's actions, where the page is over the workspace's generation history.</summary>
    public GenerationHistoryBrowser? Generations { get; internal set; }

    /// <summary>The workspace has a generation history to open, and this page is not already it.</summary>
    public bool OffersHistory { get; init; }

    /// <summary>What the page says when it shows nothing.</summary>
    public string EmptyNote => Str.Get(Generations is null ? "Images.Empty" : "Images.History.Empty");

    /// <summary>
    /// Shows <paramref name="pictures"/>, in their order and under their names, in place of the set shown — the picture shown kept
    /// where it is still among them: a page over a set that changes while it is open, such as the generation history.
    /// </summary>
    internal void ShowSet(IReadOnlyList<(string Path, string Name)> pictures)
    {
        var known = new Dictionary<string, ImageThumbItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _all) known.TryAdd(item.FilePath, item);
        _all.Clear();
        foreach (var (path, name) in pictures)
            _all.Add(known.Remove(path, out var item) ? item : new ImageThumbItem { FilePath = path, FileName = name });
        ShowFiltered();
    }

    /// <summary>Opens the workspace's generation history, as an Images page of its own.</summary>
    [RelayCommand]
    private void OpenHistory() => GenerationHistoryBrowser.OpenPage(_shell);

    // ── Auto-advance ──────────────────────────────────────────────────────

    /// <summary>When true the slideshow advances on a timer.</summary>
    [ObservableProperty] private bool _isAuto;

    /// <summary>Speed slider position: 0 = Slow (10s), 1 = Medium (4s), 2 = Fast (1s).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoSpeedLabel))]
    private int _autoSpeed = 1;

    public string AutoSpeedLabel => AutoSpeed switch
    {
        0 => Str.Get("Images.Speed.Slow"),
        2 => Str.Get("Images.Speed.Fast"),
        _ => Str.Get("Images.Speed.Medium"),
    };

    // ── Dot indicator + thumbnails ────────────────────────────────────────

    public ObservableCollection<ImageDotItem>   Dots       { get; } = [];
    public ObservableCollection<ImageThumbItem> Thumbnails { get; } = [];

    /// <summary>The slice of <see cref="Dots"/> currently shown — capped at <see cref="DotWindow"/>.</summary>
    public ObservableCollection<ImageDotItem> VisibleDots { get; } = [];

    private const int DotWindow = 20;
    private int _dotBlock = -1;

    [ObservableProperty] private bool _canPageDotsLeft;
    [ObservableProperty] private bool _canPageDotsRight;

    public bool HasMultiple => _paths.Count > 1;

    partial void OnCurrentIndexChanging(int oldValue, int newValue) =>
        // The way the reader is stepping, which the pictures decoded ahead lie in: a slideshow looping back to the first still goes on.
        _stepDirection = newValue >= oldValue || (oldValue == _paths.Count - 1 && newValue == 0) ? 1 : -1;

    partial void OnCurrentIndexChanged(int value)
    {
        if (_joiningFolder) PointAt(value);
        else LoadImage(value);
    }

    partial void OnViewModeChanged(ImageViewMode value)
    {
        if (value is ImageViewMode.Album or ImageViewMode.Explore or ImageViewMode.Collage or ImageViewMode.Timeline or ImageViewMode.Map)
            EnsureThumbnailsRequested();
            if (value == ImageViewMode.Timeline)
            Timeline.Show(Thumbnails);
            if (value == ImageViewMode.Map)
            Map.Show(Thumbnails);
        if (value == ImageViewMode.Collage)
            EnsureCollageLayout();
        if (value != ImageViewMode.Compare) ClosePanes();
        RequestRender();
        WarmNeighbours(CurrentIndex);
    }

    partial void OnIsFullScreenChanged(bool value) => WarmNeighbours(CurrentIndex);

    partial void OnFitToWindowChanged(bool value) => RequestRender();

    partial void OnIsAutoChanged(bool value)
    {
        if (value)
        {
            _autoTimer.Interval = _autoIntervals[Math.Clamp(AutoSpeed, 0, 2)];
            _autoTimer.Start();
        }
        else
        {
            _autoTimer.Stop();
        }
    }

    partial void OnAutoSpeedChanged(int value)
    {
        if (IsAuto)
        {
            _autoTimer.Stop();
            _autoTimer.Interval = _autoIntervals[Math.Clamp(value, 0, 2)];
            _autoTimer.Start();
        }
    }

    // ── Navigation ────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void Previous() => StepPrevious();
    private bool CanGoPrevious() => CurrentIndex > 0;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next() => StepNext();
    private bool CanGoNext() => CurrentIndex < _paths.Count - 1;

    /// <summary>Next image, clamped at the last — manual navigation (wheel, arrows, keys) does not wrap.</summary>
    public void StepNext()     { if (CurrentIndex < _paths.Count - 1) CurrentIndex++; }

    /// <summary>Previous image, clamped at the first.</summary>
    public void StepPrevious() { if (CurrentIndex > 0) CurrentIndex--; }

    /// <summary>Next image, wrapping to the first — used only by auto-advance (the slideshow loops).</summary>
    public void Advance()
    {
        if (_paths.Count == 0) return;
        CurrentIndex = (CurrentIndex + 1) % _paths.Count;
    }

    [RelayCommand]
    private void ToggleFit() => FitToWindow = !FitToWindow;

    [RelayCommand]
    private void EnterFullScreen() => IsFullScreen = true;

    /// <summary>Esc handler: leaves full-screen and stops auto-advance, keeping the current image.</summary>
    public void ExitFullScreen()
    {
        IsAuto       = false;
        IsFullScreen = false;
    }

    [RelayCommand]
    private void GoToIndex(int index)
    {
        if (index >= 0 && index < _paths.Count)
            CurrentIndex = index;
    }

    // ── Turns and flips (on the stage, each remembered in the photo's recipe), their history, and Edit ──

    [RelayCommand(CanExecute = nameof(CanUndoEdit))]
    private void UndoEdit() => Stage.Undo();
    private bool CanUndoEdit() => Stage.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedoEdit))]
    private void RedoEdit() => Stage.Redo();
    private bool CanRedoEdit() => Stage.CanRedo;

    /// <summary>Edit: the picture on show opened in an Artist tab of its own, the viewer's set left where it was.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenInArtist))]
    private void OpenInArtist()
    {
        if (_shell is null || CurrentPath is not { } path) return;
        _editing.Recipes.Flush();   // a turn just made lands before the editor reads the recipe
        _shell.OpenTab(ArtistTabRegistration.StaticPageKind, new Dictionary<string, string> { ["path"] = path });
    }
    private bool CanOpenInArtist() => CurrentSession is not null;

    // ── Position-indicator paging (20 dots per block) ─────────────────────

    [RelayCommand]
    private void PageDotsLeft()
    {
        if (_dotBlock > 0) CurrentIndex = (_dotBlock - 1) * DotWindow;
    }

    [RelayCommand]
    private void PageDotsRight()
    {
        CurrentIndex = Math.Min(_paths.Count - 1, (_dotBlock + 1) * DotWindow);
    }

    /// <summary>Keeps <see cref="VisibleDots"/> showing the (≤20-dot) block containing the current image.</summary>
    private void UpdateDotWindow()
    {
        int count = Dots.Count;
        if (count <= DotWindow)
        {
            if (VisibleDots.Count != count)
            {
                VisibleDots.Clear();
                foreach (var d in Dots) VisibleDots.Add(d);
            }
            _dotBlock = 0;
            CanPageDotsLeft = CanPageDotsRight = false;
            return;
        }

        int block = CurrentIndex / DotWindow;
        if (block != _dotBlock)
        {
            _dotBlock = block;
            VisibleDots.Clear();
            for (int i = block * DotWindow; i < Math.Min((block + 1) * DotWindow, count); i++)
                VisibleDots.Add(Dots[i]);
        }
        CanPageDotsLeft  = block > 0;
        CanPageDotsRight = (block + 1) * DotWindow < count;
    }

    /// <summary>Selects an image without leaving the current view (Explore strip click).</summary>
    public void Select(int index)
    {
        if (index >= 0 && index < _paths.Count)
            CurrentIndex = index;
    }

    /// <summary>Album/collage double-click: jump to <paramref name="index"/> and switch to the carousel.</summary>
    public void OpenInCarousel(int index)
    {
        if (index < 0 || index >= _paths.Count) return;
        CurrentIndex = index;
        ViewMode     = ImageViewMode.Carousel;
    }

    /// <summary>Deletes a picture, its edits with it, once asked. On this disk it goes to the Recycle Bin; on a location — a WSL
    /// distro, though Windows shows it as a folder — there is none, so the question says it is for good and the file system
    /// deletes it there.</summary>
    [RelayCommand]
    private async Task Delete(int index)
    {
        if (_shell is null || index < 0 || index >= _paths.Count) return;

        var path     = _paths[index];
        var files    = _editing.FileSystem;
        bool forGood = PictureRemoval.IsForGood(files, path);
        var name     = forGood ? files.GetDisplayName(path) : Path.GetFileName(path);
        var asked    = forGood ? "Images.Delete.ConfirmForGoodFormat" : "Images.Delete.ConfirmMessageFormat";
        if (!await _shell.ConfirmAsync(Str.Get("Images.Delete.ConfirmTitle"), Str.Format(asked, name)))
            return;

        // Closed first: closing writes any pending edit, which must land before the sidecar goes with the photo. And what is reading the
        // file lets go of it first — the picture's decodes, and the set's ratings and bursts, called off and read again after — or it
        // cannot be moved.
        var closed      = CloseSession(path);
        var ratingsCut  = !_ratingsReading.IsCompleted;
        var burstsCut   = !_burstsFinding.IsCompleted;
        _ratingsRead?.Cancel();
        _burstsFound?.Cancel();
        await Task.WhenAll(closed, _ratingsReading, _burstsFinding).ContinueWith(static _ => { }, TaskScheduler.Default);

        var removed = await PictureRemoval.RemoveAsync(files, path);
        if (removed) RemoveAt(index);   // which looks for bursts again
        if (ratingsCut) ReadRatings();
        if (!removed)
        {
            if (burstsCut && ShowsBursts) FindBursts();
            _shell.ShowError(Str.Format("Images.Delete.FailedFormat", name));
            if (index == CurrentIndex) LoadImage(index);
        }
    }

    /// <summary>
    /// Puts the picture at <paramref name="index"/> on the clipboard as it is shown — its edits drawn in, at full
    /// resolution. An open photo is copied with its session's edits, any other with the edits its sidecar keeps.
    /// </summary>
    [RelayCommand]
    private async Task CopyPicture(int index)
    {
        if (index < 0 || index >= _paths.Count) return;

        var path = _paths[index];
        var (recipe, made) = _sessions.Peek(path) is { } session
            ? (session.Recipe, session.Made)
            : _editing.Recipes.Load(path) is { Status: RecipeLoadStatus.Loaded, Recipe: { } kept }
                ? (kept, Stage.KeptByTools(path, kept))
                : (ImageRecipe.Identity, MadeByTools.None);
        try
        {
            var png = await Task.Run(() => _editing.Exporter.ExportAsync(path, recipe, ImageContainer.Png, _cts.Token, made), _cts.Token);
            if (await _shell.Clipboard.WriteAsync(ComposedPayload.OfImage(png))) _shell.ShowNotification(Str.Get("Images.Copy.Done"));
        }
        catch (OperationCanceledException)
        {
            // The viewer closed while the picture was rendering.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageDecodeException
                                       or NotSupportedException or InvalidOperationException or ExternalException)
        {
            _shell?.ShowError(Str.Format("Images.Copy.FailedFormat", Path.GetFileName(path)));
        }
    }

    /// <summary>Drops the image at <paramref name="index"/> from every collection and re-points the view.</summary>
    private void RemoveAt(int index)
    {
        _picked.Remove(Thumbnails[index]);
        _all.Remove(Thumbnails[index]);
        _paths.RemoveAt(index);
        Dots.RemoveAt(index);
        Thumbnails.RemoveAt(index);
        for (int i = index; i < _paths.Count; i++)
        {
            Dots[i].Index       = i;
            Thumbnails[i].Index = i;
        }

        TotalImages = _paths.Count;
        OnPropertyChanged(nameof(HasMultiple));
        OnPropertyChanged(nameof(ShowsSubViewSelector));
        OnPropertyChanged(nameof(ShowsRatingFilter));
        OnPropertyChanged(nameof(IsEmpty));
        _collageComputed = false;   // re-scatter the smaller set when the collage is next shown
        _dotBlock        = -1;      // force the dot window to rebuild
        if (ShowsBursts) FindBursts();   // a burst may have lost a shot, or its sharpest
        if (IsTimeline) Timeline.Show(Thumbnails);
        if (IsMap) Map.Show(Thumbnails);

        if (_paths.Count == 0)
        {
            // The last picture gone, the tab says so.
            ShowNothing();
            CurrentFileName = string.Empty;
            VisibleDots.Clear();
            ViewMode = ImageViewMode.Carousel;
            return;
        }

        int newIndex = index < CurrentIndex ? CurrentIndex - 1 : Math.Min(CurrentIndex, _paths.Count - 1);
        if (newIndex == CurrentIndex) LoadImage(newIndex);   // same slot now shows a different image
        else CurrentIndex = newIndex;                         // change triggers LoadImage
    }

    // ── Activation (driven by the view's Loaded/Unloaded) ─────────────────

    public void OnActivated()
    {
        if (IsAuto) { _autoTimer.Interval = _autoIntervals[Math.Clamp(AutoSpeed, 0, 2)]; _autoTimer.Start(); }
    }

    public void OnDeactivated()
    {
        _autoTimer.Stop();
        _editing.Recipes.Flush();
    }

    // ── Construction ──────────────────────────────────────────────────────


    /// <param name="ai">The workspace's AI, through which the user makes a video from the picture on screen; none, none made.</param>
    /// <param name="pictures">The picture tools, where the app has them: what restores a photo whose recipe asks for it.</param>
    /// <param name="selection">Picture selection, where the app has it: what removes the background a photo's recipe asks to.</param>
    /// <param name="erasing">Picture erasing, where the app has it: what fills what a photo's recipe erases.</param>
    /// <param name="editing">The editing engine the registration shares across its tabs; the viewer does not own it.</param>
    public ImageViewModel(IReadOnlyList<string> paths, IShellServices shell, ImageViewMode initialMode, ImageEditingServices editing,
    IAIService? ai = null, IPictureTools? pictures = null, IPictureSelection? selection = null,
    IPageReading? reading = null, IPictureErasing? erasing = null, IPrinting? printing = null,
    IContentConversions? conversions = null, IPageTexts? texts = null, SlideshowMedia? slideshowMedia = null)
    {
        _paths      = [.. paths];   // mutable copy — images can be deleted from the viewer
        _shell      = shell;
        _editing    = editing;
        TotalImages = _paths.Count;

        // The picture on show and the three decoded ahead of it, or the four of a comparison beside it, with room to spare.
        _sessions = new ImageSessionCache(_editing, capacity: 8);
        Stage = new PictureStage(_editing, shell, () => new ImageDisplayMode(false, false, RenderFrame.Output, FitToWindow), _cts.Token,
                                 pictures, selection, erasing);
        Stage.PropertyChanged += OnStagePropertyChanged;
        Fixes = new PictureFixes(Stage, shell, pictures, selection, _editing.SceneDepth);
        _facts = new ShotFactsCache(_editing.FileSystem);
        Timeline = new PictureTimeline(_facts, shell, _cts.Token);
        Map = new PictureMap(_facts, shell, _cts.Token);
        Slideshow = new PictureSlideshow(() => Thumbnails, index => CurrentIndex = index, _facts, () => _shotLooks ??= new ShotLooks(_editing, _facts),
                                         _editing, Stage.KeptByTools, slideshowMedia, shell, _cts.Token);
        Slideshow.PropertyChanged += OnSlideshowChanged;
        Stage.SessionShown    += OnSessionShown;
        Stage.FrameShown      += OnFrameShownForPreview;
        Stage.Changed         += OnRecipeChanged;
        Stage.Decoded         += OnDecoded;
        var runOnUi = Stage.RunOnUi;
        MakeVideo = new MakeVideoViewModel(ai,
            () => CurrentSession is { } session && session.OutputSize(session.Recipe) is { } size && size.Height > size.Width,
            EncodeCurrentPng);
        ReadPage = new ReadPageViewModel(reading, conversions, texts, shell, _editing, runOnUi, Stage.KeptByTools, () => Host);
        Details = new ImageDetailsViewModel(new PhotoDetailsReader(_editing.Metadata, _editing.FileSystem), runOnUi);
        Printing = new PicturePrinting(Stage, _editing, shell, printing);

        _ratingFilter = RatingFilters[0];
        _ratingWrites = new RatingWrites(_editing.Ratings, RatingPause);
        _ratingWrites.Failed += OnRatingNotWritten;

        AddPictureItems();
        ReadRatings();

        _autoTimer = shell.CreateUiTimer(_autoIntervals[Math.Clamp(AutoSpeed, 0, 2)], Advance);

        // A thumbnail follows the edits once they pause, rather than at every slider tick.
        _thumbRefresh = shell.CreateUiDelay(TimeSpan.FromMilliseconds(600), RefreshCurrentThumbnail);

        LoadImage(0);

        // A single image has nothing to grid/scatter — the other modes only make sense with several.
        if (paths.Count > 1) ViewMode = initialMode;   // setter requests thumbnails / layout as needed
    }

    /// <summary>A card for each picture of the set — <see cref="_paths"/> as it is now — shown through the rating filter.</summary>
    private void AddPictureItems()
    {
        _all.Clear();
        foreach (var path in _paths)
            _all.Add(new ImageThumbItem { FilePath = path, FileName = _editing.FileSystem.GetDisplayName(path) });
        Fill();
    }

    /// <summary>
    /// The cards, the dots and the paths stepped through: the pictures of the set the rating filter admits, in the set's order,
    /// numbered afresh.
    /// </summary>
    private void Fill()
    {
        var shown = _all.Where(t => RatingFilter.Admits(t.Rating)).ToList();
        _paths.Clear();
        _paths.AddRange(shown.Select(t => t.FilePath));
        Dots.Clear();
        Thumbnails.Clear();
        for (int i = 0; i < shown.Count; i++)
        {
            shown[i].Index = i;
            shown[i].IsSelected = false;
            Thumbnails.Add(shown[i]);
            Dots.Add(new ImageDotItem { Index = i });
        }
        _dotBlock        = -1;      // the dot window is rebuilt
        _collageComputed = false;   // the collage scattered afresh
        _thumbsRequested = false;   // and any card still without a thumbnail given one, once a grid shows it
        TotalImages = _paths.Count;
        OnPropertyChanged(nameof(HasMultiple));
        OnPropertyChanged(nameof(ShowsSubViewSelector));
        OnPropertyChanged(nameof(ShowsRatingFilter));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFilteredOut));
        if (IsTimeline) Timeline.Show(Thumbnails);   // the timeline and the map follow the set as it is narrowed or grows
        if (IsMap) Map.Show(Thumbnails);
        Slideshow.IsPlaying = false;   // the film is of the set it started with: narrowed or grown, it stops
    }

    /// <summary>
    /// The one picture opened becomes a step in its folder: the folder's pictures are read off the UI thread, in the order File
    /// Explorer lists them, and the viewer joins them, still on the picture it opened — so the arrows, the wheel and the dots walk
    /// the folder, as in any viewer. Until they are read, the picture is shown on its own, so opening it waits on nothing.
    /// </summary>
    public void WalkFolderAround()
    {
        if (_paths.Count != 1 || _shell is not { } shell || Path.GetDirectoryName(_paths[0]) is not { Length: > 0 } folder) return;

        var opened = _paths[0];
        var token  = _cts.Token;
        _walksFolder = true;
        _work.Start(async () =>
        {
            var pictures = await ImageFileTypes.EnumerateImagesAsync(_editing.FileSystem, folder, token);
            if (pictures.Count > 1 && !token.IsCancellationRequested) await shell.RunOnUiAsync(() => JoinFolder(opened, pictures));
        }, token);
    }

    /// <summary>The folder's <paramref name="pictures"/> become the set, the picture <paramref name="opened"/> still the one on show —
    /// unless it was deleted while they were read.</summary>
    private void JoinFolder(string opened, IReadOnlyList<string> pictures)
    {
        if (_cts.IsCancellationRequested || _paths.Count != 1 || !string.Equals(_paths[0], opened, StringComparison.OrdinalIgnoreCase)) return;
        int at = -1;
        for (int i = 0; i < pictures.Count && at < 0; i++)
            if (string.Equals(pictures[i], opened, StringComparison.OrdinalIgnoreCase)) at = i;
        if (at < 0) return;

        _paths.Clear();
        _paths.AddRange(pictures);
        Dots.Clear();
        Thumbnails.Clear();
        AddPictureItems();
        ReadRatings();
        if (ShowsBursts) FindBursts();
        _dotBlock        = -1;      // the dot window is rebuilt for the larger set
        _collageComputed = false;   // and the collage scattered afresh
        _thumbsRequested = false;   // with thumbnails for every picture, once a grid shows them
        TotalImages = _paths.Count;
        OnPropertyChanged(nameof(HasMultiple));
        OnPropertyChanged(nameof(ShowsSubViewSelector));

        if (CurrentIndex == at) PointAt(at);
        else
        {
            _joiningFolder = true;
            try { CurrentIndex = at; }
            finally { _joiningFolder = false; }
        }
        WarmNeighbours(at);
    }

    // ── Ratings: stars and Reject, kept in each picture's own file ───────────

    /// <summary>How the reader has judged the picture on show.</summary>
    public PictureRating CurrentRating => CurrentThumb?.Rating ?? PictureRating.None;

    /// <summary>The picture on show's rating as shown beside it: its stars, ✕ rejected, nothing unrated.</summary>
    public string CurrentRatingMark => CurrentThumb?.RatingMark ?? string.Empty;

    /// <summary>The picture on show can hold a rating, so its stars and Reject are offered over it.</summary>
    public bool CanRateCurrent => CurrentPath is { } path && _editing.Ratings.WhyNotRateable(path) == RatingRefusal.None;

    private ImageThumbItem? CurrentThumb => CurrentIndex >= 0 && CurrentIndex < Thumbnails.Count ? Thumbnails[CurrentIndex] : null;

    /// <summary>The picture on show given <paramref name="stars"/> — 1 to 5, or 0 to take its rating away: the keys 0 to 5.</summary>
    [RelayCommand]
    private void Rate(int stars) => Judge(PictureRating.FromStars(stars));

    /// <summary>A star over the picture: its rating, or — pressed again — none.</summary>
    [RelayCommand]
    private void ToggleStars(int stars) => Judge(CurrentRating.Stars == stars ? PictureRating.None : PictureRating.FromStars(stars));

    /// <summary>Reject, or take a rejection back: the key X, and the ✕ over the picture.</summary>
    [RelayCommand]
    private void ToggleReject() => Judge(CurrentRating.IsRejected ? PictureRating.None : PictureRating.Rejected);

    /// <summary>The picture on show judged — see <see cref="Judge(ImageThumbItem, PictureRating)"/>.</summary>
    private string? Judge(PictureRating rating) => CurrentThumb is { } item ? Judge(item, rating) : null;

    /// <summary>
    /// A picture judged: shown so at once, on its card and wherever it is shown, and written into its file once the reader settles on
    /// it. A picture that cannot hold a rating says why instead.
    /// </summary>
    private string? Judge(ImageThumbItem item, PictureRating rating)
    {
        if (_shell is not { } shell) return null;
        var refusal = _editing.Ratings.WhyNotRateable(item.FilePath);
        if (refusal != RatingRefusal.None)
        {
            var why = WhyNotRateable(refusal, item.FilePath);
            shell.ShowNotification(why);
            return why;
        }
        if (item.Rating == rating) return null;

        item.Rating = rating;
        _ratedHere.Add(item.FilePath);
        _ratingWrites.Ask(item.FilePath, rating);
        ShowCurrentRating();
        return null;
    }

    private static string WhyNotRateable(RatingRefusal refusal, string path) => refusal switch
    {
        RatingRefusal.Format        => Str.Format("Images.Rating.CannotFormatFormat", Path.GetExtension(path).TrimStart('.').ToUpperInvariant()),
        RatingRefusal.NotOnThisDisk => Str.Get("Images.Rating.CannotHere"),
        _                           => Str.Get("Images.Rating.CannotReadOnly"),
    };

    /// <summary>A rating could not be written: the picture shows what its file still says, and the reader is told.</summary>
    private void OnRatingNotWritten(string path, PictureRating held) => _ = _shell?.RunOnUiAsync(() =>
    {
        if (Thumbnails.FirstOrDefault(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase)) is { } item) item.Rating = held;
        ShowCurrentRating();
        _shell.ShowError(Str.Format("Images.Rating.WriteFailedFormat", Path.GetFileName(path)));
    });

    private void ShowCurrentRating()
    {
        OnPropertyChanged(nameof(CurrentRating));
        OnPropertyChanged(nameof(CurrentRatingMark));
        OnPropertyChanged(nameof(CanRateCurrent));
    }

    /// <summary>
    /// The ratings the set's files hold, read off the UI thread by seeking to each file's metadata, and shown as they come. A
    /// picture rated here meanwhile keeps the rating given it.
    /// </summary>
    private void ReadRatings()
    {
        _ratingsRead?.Cancel();
        if (_shell is not { } shell) return;
        var read = _ratingsRead = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var token = read.Token;
        var items = _all.ToList();
        var ratings = _editing.Ratings;

        _ratingsReading = _work.Start(async () =>
        {
            var found = new List<(ImageThumbItem Item, PictureRating Rating)>();
            foreach (var item in items)
            {
                if (token.IsCancellationRequested) return;
                var rating = ratings.Read(item.FilePath);
                if (rating != PictureRating.None) found.Add((item, rating));
                if (found.Count < 64) continue;
                await Shown(found);
                found = [];
            }
            if (found.Count > 0) await Shown(found);
        }, token);

        Task Shown(List<(ImageThumbItem Item, PictureRating Rating)> batch) => shell.RunOnUiAsync(() =>
        {
            if (token.IsCancellationRequested) return;
            foreach (var (item, rating) in batch)
                if (!_ratedHere.Contains(item.FilePath)) item.Rating = rating;
            ShowCurrentRating();
        });
    }

    partial void OnRatingFilterChanged(RatingFilter value)
    {
        if (_all.Count > 0) ShowFiltered();
    }

    /// <summary>
    /// The set narrowed afresh by the filter: the picture on show stays where it passes, else the next of the set that does, else
    /// the last; with none passing, a note says so.
    /// </summary>
    private void ShowFiltered()
    {
        var was = CurrentThumb;
        int wasAt = was is null ? -1 : _all.IndexOf(was);
        Fill();
        if (_paths.Count == 0)
        {
            ShowNothing();
            CurrentFileName = string.Empty;
            VisibleDots.Clear();
            ShowCurrentRating();
            return;
        }

        int at = was is null ? -1 : Thumbnails.IndexOf(was);
        if (at < 0)
        {
            at = Thumbnails.Count - 1;
            for (int i = 0; i < Thumbnails.Count; i++)
                if (_all.IndexOf(Thumbnails[i]) > wasAt) { at = i; break; }
        }
        if (CurrentIndex == at) LoadImage(at);
        else CurrentIndex = at;

        if (IsAlbum || IsExplore || IsCollage) EnsureThumbnailsRequested();
        if (IsCollage) EnsureCollageLayout();
    }

    // ── Bursts: runs of near-identical shots, and the sharpest of each ───────

    /// <summary>What the set's shots were read to look like, kept while the viewer is open.</summary>
    private ShotLooks? _shotLooks;

    private CancellationTokenSource? _burstsFound;

    // The set's shots being read for bursts, which a picture being deleted waits on to let go of its file.
    private Task _burstsFinding = Task.CompletedTask;

    /// <summary>The bursts marked on the cards: each one's shots in the set's order, and its sharpest.</summary>
    private IReadOnlyList<(ImageThumbItem[] Shots, ImageThumbItem Sharpest)> _bursts = [];

    /// <summary>Bursts found and marked on the cards: the toggle at the top.</summary>
    [ObservableProperty] private bool _showsBursts;

    /// <summary>The set's shots still being read for bursts — until what was found is marked on their cards.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepSharpestCommand))]
    private bool _isFindingBursts;

    /// <summary>What was found, beside the toggle: still looking, how many bursts, or none.</summary>
    [ObservableProperty] private string _burstsNote = string.Empty;

    partial void OnShowsBurstsChanged(bool value)
    {
        if (value)
        {
            FindBursts();
            return;
        }
        _burstsFound?.Cancel();
        IsFindingBursts = false;
        MarkBursts([]);
    }

    /// <summary>
    /// The set's bursts found off the UI thread — see <see cref="ShotLooks"/> — and marked on its cards once every shot is read.
    /// Found afresh whenever the set changes; what was read before is not read again.
    /// </summary>
    private void FindBursts()
    {
        _burstsFound?.Cancel();
        if (_shell is not { } shell) return;
        var found = _burstsFound = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var token = found.Token;
        var items = _all.ToList();
        var looks = _shotLooks ??= new ShotLooks(_editing, _facts);
        IsFindingBursts = true;
        BurstsNote = Str.Get("Images.Bursts.Finding");

        _burstsFinding = _work.Start(async () =>
        {
            IReadOnlyList<Burst> bursts;
            try { bursts = await looks.FindBurstsAsync([.. items.Select(i => i.FilePath)], token); }
            catch (OperationCanceledException) { return; }
            await shell.RunOnUiAsync(() =>
            {
                if (token.IsCancellationRequested) return;
                MarkBursts([.. bursts.Select(b => (b.Shots.Select(i => items[i]).ToArray(), items[b.Sharpest]))]);
                IsFindingBursts = false;   // last: done finding means the cards are marked
            });
        }, token);
    }

    /// <summary>The cards of <paramref name="bursts"/> marked with where each lies in its burst, and the sharpest of each; the marks before taken off.</summary>
    private void MarkBursts(IReadOnlyList<(ImageThumbItem[] Shots, ImageThumbItem Sharpest)> bursts)
    {
        foreach (var (shots, _) in _bursts)
            foreach (var shot in shots)
            {
                shot.BurstMark = null;
                shot.IsSharpest = false;
            }
        _bursts = bursts;
        foreach (var (shots, sharpest) in bursts)
        {
            for (int i = 0; i < shots.Length; i++) shots[i].BurstMark = Str.Format("Images.Bursts.MarkFormat", i + 1, shots.Length);
            sharpest.IsSharpest = true;
        }
        BurstsNote = !ShowsBursts ? string.Empty
                   : bursts.Count == 0 ? Str.Get("Images.Bursts.None")
                   : bursts.Count == 1 ? Str.Get("Images.Bursts.FoundOne")
                   : Str.Format("Images.Bursts.FoundFormat", bursts.Count);
        KeepSharpestCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// In every burst, all but the sharpest shot rejected once the reader agrees; a shot already rated, or one whose file cannot hold a
    /// rating, is left as it is.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanKeepSharpest))]
    private async Task KeepSharpestAsync()
    {
        if (_shell is not { } shell) return;
        var rejected = AllButTheSharpest();
        if (rejected.Count == 0)
        {
            shell.ShowNotification(Str.Get("Images.Bursts.NothingToReject"));
            return;
        }
        if (!await shell.ConfirmAsync(Str.Get("Images.Bursts.KeepSharpestTitle"), Str.Format("Images.Bursts.KeepSharpestMessageFormat", rejected.Count)))
            return;
        RejectAll(rejected);
    }

    /// <summary>Every shot of every burst but its sharpest that Keep sharpest rejects: unrated, its file able to hold a rating.</summary>
    private List<ImageThumbItem> AllButTheSharpest() =>
        [.. _bursts.SelectMany(b => b.Shots.Where(shot => shot != b.Sharpest && shot.Rating == PictureRating.None
                                                          && _editing.Ratings.WhyNotRateable(shot.FilePath) == RatingRefusal.None))];

    private void RejectAll(IEnumerable<ImageThumbItem> shots)
    {
        foreach (var shot in shots.Where(_all.Contains))   // a picture deleted while the reader was asked is left out
            Judge(shot, PictureRating.Rejected);
    }

    private bool CanKeepSharpest() => !IsFindingBursts && _bursts.Count > 0;

    // ── Compare: the pictures picked, side by side, zoomed together ──────────

    /// <summary>The most pictures compared at once: past four, each is too small to judge.</summary>
    private const int MaxCompared = 4;

    /// <summary>The cards picked for a comparison, in the order they were picked.</summary>
    private readonly List<ImageThumbItem> _picked = [];

    /// <summary>The view to go back to once the comparison is done.</summary>
    private ImageViewMode _beforeCompare = ImageViewMode.Album;

    /// <summary>The pictures compared, each on a stage of its own.</summary>
    public ObservableCollection<ComparePane> ComparePanes { get; } = [];

    /// <summary>Compare is offered once two pictures are picked.</summary>
    public bool ShowsCompare => _picked.Count >= 2 && !IsCompare;

    /// <summary>What the Compare button says: how many pictures it compares.</summary>
    public string CompareText => Str.Format("Images.Compare.ButtonFormat", _picked.Count);

    /// <summary>Two side by side, or four two by two.</summary>
    public int CompareColumns => ComparePanes.Count <= 2 ? Math.Max(1, ComparePanes.Count) : 2;

    /// <summary>The card at <paramref name="index"/> picked for a comparison, or let go; past four, the first picked is let go.</summary>
    [RelayCommand]
    private void TogglePick(int index)
    {
        if (index < 0 || index >= Thumbnails.Count) return;
        var item = Thumbnails[index];
        if (item.IsPicked)
        {
            item.IsPicked = false;
            _picked.Remove(item);
        }
        else
        {
            if (_picked.Count == MaxCompared)
            {
                _picked[0].IsPicked = false;
                _picked.RemoveAt(0);
            }
            item.IsPicked = true;
            _picked.Add(item);
        }
        OnPropertyChanged(nameof(ShowsCompare));
        OnPropertyChanged(nameof(CompareText));
        CompareCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The pictures picked, side by side in the set's order, each on a stage of its own.</summary>
    [RelayCommand(CanExecute = nameof(CanCompare))]
    private void Compare()
    {
        if (_shell is not { } shell) return;
        ClosePanes();
        foreach (var item in _all.Where(_picked.Contains))
            ComparePanes.Add(new ComparePane(item, _sessions.Open(item.FilePath), _editing, shell, _cts.Token, (shot, rating) => Judge(shot, rating), _editing.Ratings.WhyNotRateable));
        OnPropertyChanged(nameof(CompareColumns));
        if (!IsCompare) _beforeCompare = ViewMode;
        ViewMode = ImageViewMode.Compare;
    }

    private bool CanCompare() => _picked.Count >= 2;

    /// <summary>Back to the view the comparison was opened from; the pictures stay picked, to compare again.</summary>
    [RelayCommand]
    private void CloseCompare()
    {
        if (IsCompare) ViewMode = _beforeCompare;
    }

    private void ClosePanes()
    {
        foreach (var pane in ComparePanes)
        {
            pane.Dispose();
            _work.Follow(pane.Stage.SettledAsync());
        }
        ComparePanes.Clear();
    }

    /// <summary>Print: the picture on show, as edited, laid on paper.</summary>
    public PicturePrinting Printing { get; }

    /// <summary>The photo on show fixed with one key: its tone, its level, its background and its size.</summary>
    public PictureFixes Fixes { get; }

    /// <summary>The set by the day each picture was taken, with its months to jump by.</summary>
    public PictureTimeline Timeline { get; }

    /// <summary>Where the set's pictures were taken, on an offline map of the world.</summary>
    public PictureMap Map { get; }

    /// <summary>The set as a film: played here, each picture moving slowly, to a song — or saved as an MP4.</summary>
    public PictureSlideshow Slideshow { get; }

    /// <summary>The slow move the picture on show makes while the film plays.</summary>
    public KenBurnsShot? Moving => Slideshow.Moving;

    /// <summary>Whether the picture was fitted before the film took it to its own size.</summary>
    private bool _fitBeforeFilm = true;

    /// <summary>
    /// The film playing takes the carousel, the picture at its own size, so a slow zoom magnifies the picture's own pixels; stopped, the
    /// picture is fitted as it was.
    /// </summary>
    private void OnSlideshowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PictureSlideshow.Moving):
                OnPropertyChanged(nameof(Moving));
                break;
            case nameof(PictureSlideshow.IsPlaying) when Slideshow.IsPlaying:
                _fitBeforeFilm = FitToWindow;
                IsAuto = false;
                ViewMode = ImageViewMode.Carousel;
                FitToWindow = false;
                break;
            case nameof(PictureSlideshow.IsPlaying):
                FitToWindow = _fitBeforeFilm;
                break;
        }
    }

    private static readonly HashSet<string> RaisedStageProperties =
    [
        nameof(PictureStage.CurrentImage), nameof(PictureStage.IsEdited),
    ];

    private void OnStagePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PictureStage.LoadFailed) or nameof(PictureStage.CurrentSession)) OnPropertyChanged(nameof(IsContextReady));
        if (e.PropertyName is not { } name || !RaisedStageProperties.Contains(name)) return;
        OnPropertyChanged(name);
        if (name == nameof(PictureStage.IsEdited)) OnPropertyChanged(nameof(ShowsEditedMark));
    }

    private static Task RunHere(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    // ── Thumbnails ────────────────────────────────────────────────────────

    private void EnsureThumbnailsRequested()
    {
        if (_thumbsRequested || _shell is null) return;
        var wanted = Thumbnails.Where(t => t.Thumbnail is null).ToList();   // a card shown before keeps the thumbnail it was given
        _thumbsRequested = true;
        if (wanted.Count == 0) return;
        _shell.QueueBackgroundTask(new ThumbnailLoadTask(wanted, ThumbSize, _shell, _editing, Stage.KeptByTools), ct: _cts.Token);
    }


    /// <summary>The current photo's thumbnail, redrawn with its edits — once the grids have thumbnails to show.</summary>
    private void RefreshCurrentThumbnail()
    {
        if (!_thumbsRequested || CurrentSession is not { } session) return;
        var item = Thumbnails.FirstOrDefault(t => string.Equals(t.FilePath, session.Path, StringComparison.OrdinalIgnoreCase));
        if (item is null || session.Proxy is not { } proxy) return;

        var recipe = session.Recipe;
        var output = CropGeometry.OutputSize(recipe, proxy.SourceSize);
        double scale = Math.Min(1, (double)ThumbSize / Math.Max(output.Width, output.Height));
        _work.Start(() =>
        {
            using var picture = session.Snapshot(recipe, new RenderRequest(RenderFrame.Output, scale));
            if (picture is null) return;
            var bitmap = SkiaBitmaps.ToBitmap(picture);
            _ = (_shell?.RunOnUiAsync(() => item.Thumbnail = bitmap) ?? RunHere(() => item.Thumbnail = bitmap));
        });
    }

    // ── Collage scatter (deterministic so it doesn't reshuffle on re-entry) ──

    private void EnsureCollageLayout()
    {
        if (_collageComputed || Thumbnails.Count == 0) return;
        _collageComputed = true;

        var cards = CollageGeometry.Scatter(Thumbnails.Count);
        for (int i = 0; i < Thumbnails.Count; i++)
        {
            var (thumb, card) = (Thumbnails[i], cards[i]);
            thumb.CollageX        = card.X;
            thumb.CollageY        = card.Y;
            thumb.CollageRotation = card.Tilt;
        }
    }

    // ── Image loading ─────────────────────────────────────────────────────

    /// <summary>
    /// Shows the photo at <paramref name="index"/>: re-points the strips at once, opens (or reuses) its edit session —
    /// recipe and history — and decodes it off the UI thread at the size the screen needs, rendering as soon as
    /// there are pixels.
    /// </summary>
    private void LoadImage(int index)
    {
        if (index < 0 || index >= _paths.Count) return;

        PointAt(index);
        var session = _sessions.Open(_paths[index]);
        ShowSession(session);
        ShowPreviewUntilDrawn(session);
        WarmNeighbours(index);
    }

    /// <summary>
    /// While <paramref name="session"/> has no pixels yet and a picture is featured, Windows' thumbnail of it is fetched off the UI
    /// thread and shown as <see cref="Preview"/> until its first frame is drawn. Only a file on this disk has one.
    /// </summary>
    private void ShowPreviewUntilDrawn(ImageEditSession session)
    {
        _previewFor = null;
        Preview = null;
        if (session.Proxy is not null || !(IsCarousel || IsExplore || IsFullScreen) || _shell is not { } shell) return;
        if (_editing.FileSystem.IsOnLocation(session.Path)) return;

        _previewFor = session;
        var path  = session.Path;
        var token = _cts.Token;
        _work.Start(() =>
        {
            if (ShellThumbnail.TryGet(path, PreviewEdge) is not { } look || token.IsCancellationRequested) return;
            _ = shell.RunOnUiAsync(() =>
            {
                if (ReferenceEquals(_previewFor, session) && session.Proxy is null) Preview = look;
            });
        }, token);
    }

    /// <summary>A frame was drawn: once the picture on show has pixels of its own, its quick look has done its work.</summary>
    private void OnFrameShownForPreview()
    {
        if (_previewFor is not { Proxy: not null }) return;
        _previewFor = null;
        Preview = null;
    }

    /// <summary>
    /// While a picture is featured, the pictures a step from it are decoded ahead — two the way the reader is stepping, one back —
    /// so the next step, by key, wheel, arrow or slideshow, shows its picture at once rather than waiting on a decode. A grid or the
    /// collage features none, and decodes none ahead.
    /// </summary>
    private void WarmNeighbours(int index)
    {
        var ahead = new List<ImageEditSession>(3);
        if ((IsCarousel || IsExplore || IsFullScreen) && index >= 0 && index < _paths.Count)
        {
            foreach (var step in new[] { _stepDirection, 2 * _stepDirection, -_stepDirection })
            {
                int at = index + step;
                if (at >= 0 && at < _paths.Count) ahead.Add(_sessions.Open(_paths[at]));
            }
        }
        Stage.Warm(ahead);
    }

    /// <summary>The session open for <paramref name="path"/>, if the viewer holds one — shown, kept, or decoded ahead.</summary>
    internal ImageEditSession? SessionOpenFor(string path) => _sessions.Peek(path);

    /// <summary>Points the name, the dots, the strips and the arrows at the picture at <paramref name="index"/> — and, walking a
    /// folder, the tab's title and its path too, which follow the picture on show.</summary>
    private void PointAt(int index)
    {
        var path = _paths[index];
        CurrentFileName = _editing.FileSystem.GetDisplayName(path);

        foreach (var dot in Dots)
            dot.IsCurrent = dot.Index == index;
        foreach (var thumb in Thumbnails)
            thumb.IsSelected = thumb.Index == index;

        UpdateDotWindow();

        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        ShowCurrentRating();

        if (_walksFolder && Host is { } page)
        {
            page.Title = CurrentFileName;
            page.SetFileBreadcrumbs(path, CurrentFileName);
        }
    }

    private void ShowSession(ImageEditSession session) => Stage.Show(session);

    private void OnSessionShown()
    {
        ReadPage.Follow(CurrentSession);
        FollowDetails();
        RotateNotify();
        OpenInArtistCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CurrentSession));
    }

    /// <returns>Done once the picture's decodes have let its files go.</returns>
    private Task CloseSession(string path)
    {
        if (_sessions.Remove(path) is not { } session) return Task.CompletedTask;
        if (ReferenceEquals(CurrentSession, session)) Stage.Show(null);
        session.Dispose();
        return session.FileReads.SettledAsync();
    }

    private void ShowNothing()
    {
        if (CurrentSession is { } session) CloseSession(session.Path);
        Stage.Show(null);
    }

    private void RotateNotify()
    {
        UndoEditCommand.NotifyCanExecuteChanged();
        RedoEditCommand.NotifyCanExecuteChanged();
    }

    private void OnRecipeChanged()
    {
        RotateNotify();
        FollowDetails();

        _thumbRefresh.Restart();
    }

    // ── Rendering ─────────────────────────────────────────────────────────

    /// <summary>The surface the current image is shown on changed size (device-independent pixels) or density.</summary>
    public void SetViewport(double width, double height, double pixelsPerDip)
    {
        if (Stage.SetViewport(width, height, pixelsPerDip)) RequestRender();
    }

    /// <summary>Renders what is shown, fitted or at 100%.</summary>
    internal void RequestRender() => Stage.Render();

    /// <summary>A picture shown has pixels    /// <summary>A picture shown has pixels — its first decode, a sharper one, or what a tool made: the editor and the frame catch up.</summary>
    private void OnDecoded(PictureRendering rendering)
    {
        if (rendering is not ImageEditSession session || !ReferenceEquals(CurrentSession, session)) return;
        ReadPage.PictureDecoded(session);
        FollowDetails();
        OpenInArtistCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsContextReady));
    }

    /// <summary>The Details panel follows the picture on screen: its file, its size upright once decoded, and the size its edits save it at.</summary>
    private void FollowDetails()
    {
        var source = CurrentSession?.Proxy?.SourceSize;
        Details.Follow(CurrentSession?.Path,
                       source is { } size ? new SKSizeI((int)Math.Round(size.Width), (int)Math.Round(size.Height)) : null,
                       CurrentPixelSize());
    }

    // ── IContextPreview ───────────────────────────────────────────────────

    /// <summary>
    /// A one-column, read-only strip of every image in the tab for the conversation context panel, with the
    /// current one (the image <c>capture_image</c> hands the AI) highlighted. A single image is a strip of one.
    /// </summary>
    /// <remarks>
    /// A fresh control each time the chip is selected, per the contract: it binds to the page's
    /// <see cref="Thumbnails"/> but owns none of them. It asks for them to be loaded because nothing else may
    /// have: only the grid views request thumbnails, and a single image never leaves the carousel. The request
    /// is the page's own (made once, shared with the album, cancelled with the page), not the preview's.
    /// </remarks>
    public object CreateContextPreview()
    {
        EnsureThumbnailsRequested();
        return new PagePreview<ImageViewModel>(this);
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    public string GetContext()
    {
        if (Generations is { } history) return history.HistoryContext(TotalImages, CurrentIndex);
        if (TotalImages == 0) return "Image viewer: no images loaded.";
        var mode = ViewMode switch
        {
            ImageViewMode.Album   => "album grid",
            ImageViewMode.Explore => "explore",
            ImageViewMode.Collage => "collage",
            ImageViewMode.Compare => "comparing pictures side by side",
            _                     => "carousel",
        };
        var position = TotalImages == 1 ? string.Empty : $" ({CurrentIndex + 1} of {TotalImages})";
        var edited = IsEdited ? " It has edits, shown as they would be saved." : string.Empty;
        return $"Image viewer ({mode}): '{CurrentFileName}'{position} — {DescribeCurrentImage()}.{edited} "
             + "Call capture_image to see the picture itself, or get_image_info for its metadata.";
    }

    public string? GetSecurityContext() => CurrentPath;

    /// <summary>The pictures this tab holds, and the folders they are in — the place its breadcrumb shows the person.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFiles(_paths).With(ContextGrant.OfFolders(_paths.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)));

    public string? GetAiSystemPromptGuidance() =>
        "One or more images are open in the viewer. To see the picture the user is looking at, call capture_image — it "
      + "returns the current image to you as a vision attachment, with any edits applied. Use next_image / "
      + "previous_image to move through a multi-image set, and get_image_info for dimensions, format and size. "
      + "Editing a picture happens in Artist, which the user opens with Edit.";

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Vision: hand the current image to the model so it can actually see the pixels ──
        new DelegateClientTool(
            "capture_image",
            "Return the image the user is currently viewing so you can see it — the way to answer any "
          + "question about what the picture shows.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                var png = EncodeCurrentPng();
                if (png is not { Length: > 0 })
                    return Task.FromResult(ToolResult.Error(
                        "Couldn't capture the image.", "No image is loaded, or it failed to decode."));
                return Task.FromResult(ToolResult.Ok(
                        $"Captured '{CurrentFileName}'.",
                        $"The image \"{CurrentFileName}\" is attached for you to look at.")
                with { Images = [new ContextImage(png, "image/png", CurrentFileName)] });
            },
            exemptFromRepeatGuard: true) { Needs = [AiAbility.ImageRecognition] },

        // ── Metadata (text only) ──
        new DelegateClientTool(
            "get_image_info",
            "Get the current image's filename, format, pixel dimensions, file size and position in the set.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(
                TotalImages == 0
                    ? ToolResult.Error("No images are loaded.")
                    : ToolResult.Ok($"{CurrentFileName}: {DescribeCurrentImage()}.", DescribeImageInfo())),
            parallelizable: true),

        // ── Navigation (moves the viewer; clamps at the ends, never wraps) ──
        new DelegateClientTool(
            "next_image",
            "Move to the next image in the set (stops at the last one).",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await StepAsync(forward: true)),

        new DelegateClientTool(
            "previous_image",
            "Move to the previous image in the set (stops at the first one).",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await StepAsync(forward: false)),

        // ── Page reading: the picture on screen read as a page of writing ──
        new DelegateClientTool(
            "read_page",
            "Read the picture on screen as a page of writing — a scan, a photographed page, a form, a receipt — with page "
          + "reading on this machine, and return its text as Markdown: columns as one text, formulas as LaTeX, tables. A few "
          + "seconds; the picture's own text, never a description of it.",
            [],
            ToolSafety.SafeOperation,
                async (_, ct) => await ReadPageToolAsync(ct)),

            // ── Judging: as the stars and the reject button do, written into the file as Windows reads it ──
            new DelegateClientTool(
                "rate_picture",
                "Rate the picture on screen as its stars do — 1 to 5 stars, 0 to clear its rating — or reject it, written into the file "
              + "as Windows reads it. Answers with its rating now.",
                [
                    new ClientToolParameter("stars", "1 to 5, or 0 to clear its rating.", Required: false, Type: "integer"),
                    new ClientToolParameter("reject", "true to reject it; false to take a rejection back.", Required: false, Type: "boolean"),
                ],
                ToolSafety.SafeOperation,
                async (args, _) => await RateFromToolAsync(ToolArgs.IntOrNull(args, "stars"), args["reject"] is JsonValue r && r.TryGetValue<bool>(out var reject) ? reject : null)),

            new DelegateClientTool(
                "keep_sharpest",
                "In every burst in the set — one moment taken several times — reject all but the sharpest shot, as Keep sharpest does; a shot "
              + "already rated is left as it is. Finds and shows the bursts first where they are not shown. Asks the user first. Answers how "
              + "many it rejected.",
                [],
                ToolSafety.RequiresApproval,
                    async (_, _) => await KeepSharpestFromToolAsync()),

                // ── Making: a document from the page on screen, a film of the set ──
                new DelegateClientTool(
                    "convert_page",
                    "Turn the picture on screen, read as a page of writing, into a document, as Convert does — a background job; the document "
                  + "opens as a draft once it is made. 'to' is one of what Convert offers: " + string.Join(", ", ReadPage.Conversions.Select(c => c.Title)) + ".",
                    [new ClientToolParameter("to", "What to make of it, as Convert names it.")],
                    ToolSafety.SafeOperation,
                    async (args, _) => await ConvertFromToolAsync(ToolArgs.Str(args, "to"))),

                new DelegateClientTool(
                    "make_slideshow",
                    "Make a film of the set as its slideshow shows it — each picture in turn with the slideshow's pans, and its music where "
                  + "chosen — saved as an MP4 beside the pictures, as the slideshow's Export does. 'name' is the file's name; the slideshow's own "
                  + "when not given. Asks the user first; a background job, which you hear the end of.",
                    [new ClientToolParameter("name", "The film's file name, ending .mp4.", Required: false)],
                    ToolSafety.RequiresApproval,
                    async (args, _) => await SlideshowFromToolAsync(ToolArgs.Str(args, "name"))),
            ];

        private async Task<ToolResult> ConvertFromToolAsync(string? to)
        {
            if (string.IsNullOrWhiteSpace(to)) return ToolResult.Error("nothing to make", "Say what to make of the page as 'to'.");
            ToolResult? result = null;
            await OnUiAsync(() =>
            {
                var reading = ReadPage;
                if (!reading.CanRead) { result = ToolResult.Error("nothing to convert", "The picture on screen cannot be converted: it is not a page this machine can read."); return; }
                if (reading.Conversions.FirstOrDefault(c => string.Equals(c.Title, to.Trim(), StringComparison.OrdinalIgnoreCase)
                                                            || string.Equals(c.To, to.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } conversion)
                {
                    result = ToolResult.Error("no such conversion", "Convert offers " + string.Join(", ", reading.Conversions.Select(c => c.Title)) + ".");
                    return;
                }
                reading.ConvertCommand.Execute(conversion);
                result = reading.ConversionOffer is not null
                    ? ToolResult.Ok("waiting on page reading", $"Making {conversion.Title} needs page reading, which is not on this machine yet: the user is offered its download beside the picture, and it is made once that is done.")
                    : ToolResult.Ok($"making {conversion.Title}", $"Making {conversion.Title} of '{CurrentFileName}' among the workspace's jobs; it opens as a draft once it is made.");
            });
            return result!;
        }

        private async Task<ToolResult> SlideshowFromToolAsync(string? name)
        {
            string? target = null, why = null;
            await OnUiAsync(() =>
            {
                if (!Slideshow.ExportCommand.CanExecute(null) || _all.Count == 0) { why = "No film can be made of this set now: it may be making one already."; return; }
                var folder = Path.GetDirectoryName(_all[0].FilePath)!;
                var file = string.IsNullOrWhiteSpace(name) ? Slideshow.SuggestedName() : name.Trim();
                if (!file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) file += ".mp4";
                if (file.IndexOfAny(['/', '\\', ':']) >= 0 || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { why = "Give 'name' as a file name alone."; return; }
                target = Path.Combine(folder, file);
            });
            if (why is not null) return ToolResult.Error("no film", why);
            if (Exists(target!)) return ToolResult.Error("already there", $"'{Path.GetFileName(target)}' is already beside the pictures: give another name.");
            return ToolResult.HandOff($"Making the film '{Path.GetFileName(target)}' of the set.", "Making a slideshow film", async ct =>
            {
                Task<string?> making = Task.FromResult<string?>(null);
                await OnUiAsync(() => making = Slideshow.ExportToAsync(target!, ct));
                return await making is { } failed
                    ? ToolResult.Error("no film", failed)
                    : ToolResult.Ok($"made {Path.GetFileName(target)}", $"Made the film '{Path.GetFileName(target)}' of the set, beside the pictures.") with { Attachments = [target!] };
            });
        }

        [LocalDiskOnly("whether a film to be made is already beside the pictures on this disk, which making it would write over")]
        private static bool Exists(string path) => File.Exists(path);

    private static string RatingSaid(PictureRating rating) => rating.IsRejected ? "rejected" : rating.IsRated ? $"{rating.Stars} of 5 stars" : "unrated";

    private Task OnUiAsync(Action action)
    {
        if (_shell is { } shell) return shell.RunOnUiAsync(action);
        action();
        return Task.CompletedTask;
    }

    private async Task<ToolResult> RateFromToolAsync(int? stars, bool? reject)
    {
        if (stars is null && reject is null) return ToolResult.Error("nothing to rate", "Give 'stars' (0 to 5) or 'reject'.");
        if (stars is < 0 or > 5) return ToolResult.Error("no such rating", "'stars' is 0 to 5.");
        string? why = null, name = null;
        PictureRating now = default;
        await OnUiAsync(() =>
        {
            if (CurrentThumb is null) return;
            var rating = reject == true ? PictureRating.Rejected
                       : stars is { } given ? PictureRating.FromStars(given)
                       : CurrentRating.IsRejected ? PictureRating.None : CurrentRating;
            why = Judge(rating);
            (name, now) = (CurrentFileName, CurrentRating);
        });
        if (name is null) return ToolResult.Error("no picture", "No picture is shown.");
        if (why is not null) return ToolResult.Error("not rated", why);
        return ToolResult.Ok($"rated {name}", $"'{name}' is now {RatingSaid(now)}.");
    }

    private async Task<ToolResult> KeepSharpestFromToolAsync()
    {
        Task finding = Task.CompletedTask;
        await OnUiAsync(() =>
        {
            if (!ShowsBursts) ShowsBursts = true;
            finding = _burstsFinding;
        });
        await finding;
        int rejected = -1, bursts = 0;
        await OnUiAsync(() =>
        {
            if (IsFindingBursts) return;
            bursts = _bursts.Count;
            var shots = AllButTheSharpest();
            RejectAll(shots);
            rejected = shots.Count;
        });
        if (rejected < 0) return ToolResult.Error("still finding", "The bursts are still being found: try again in a moment.");
        if (bursts == 0) return ToolResult.Ok("no bursts", "The set has no bursts — no moment taken several times — so nothing was rejected.");
        return ToolResult.Ok($"rejected {rejected}", $"Found {bursts} burst(s) and rejected {rejected} shot(s), every one but the sharpest of each that was unrated.");
    }

    /// <summary>The tab showing the pictures, set by its registration: what opens beside it opens in its window.</summary>
    public Nexaflow.Features.Common.Page? Host { get; set; }

    /// <summary>A re-open that names a sub-view shows the pictures that way.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue("view", out var view))
            ViewMode = ImageTabRegistration.ParseView(view);
    }

    /// <summary>The picture on screen read as a page — or found read before — for the assistant.</summary>
    private async Task<ToolResult> ReadPageToolAsync(CancellationToken ct)
    {
        if (!ReadPage.CanReadText) return ToolResult.Error("Page reading cannot run on this machine.");
        if (CurrentSession is null) return ToolResult.Error("No image is loaded.");
        try
        {
            var read = _shell is null ? await ReadPage.ReadAsync(ct) : await _shell.RunOnUiAsync(() => ReadPage.ReadAsync(ct));
            return ToolResult.Ok($"Read '{CurrentFileName}' as a page.", read.Markdown.Trim().Length > 0 ? read.Markdown : "(no text was read from it)");
        }
        catch (InvalidOperationException ex)
        {
            return ToolResult.Error(ex.Message);
        }
    }

    /// <summary>Shared body for next_image / previous_image: steps the viewer and reports the new position.
    /// Stepping mutates UI-bound state (the session, the dot/thumbnail strips, command CanExecute) via
    /// LoadImage, so the change is marshalled to the UI thread — client tools run off it.</summary>
    private async Task<ToolResult> StepAsync(bool forward)
    {
        if (!HasMultiple) return ToolResult.Ok("only one image", "There is only one image in this view.");
        var before = CurrentIndex;
        if (_shell is not null)
            await _shell.RunOnUiAsync(() => { if (forward) StepNext(); else StepPrevious(); });
        else if (forward) StepNext(); else StepPrevious();
        if (before == CurrentIndex)
            return ToolResult.Ok(
                forward ? "already at the last image" : "already at the first image",
                $"Already at the {(forward ? "last" : "first")} image ({CurrentIndex + 1} of {TotalImages}).");
        return ToolResult.Ok(
            $"showing {CurrentIndex + 1} of {TotalImages}",
            $"Now showing '{CurrentFileName}' ({CurrentIndex + 1} of {TotalImages}).");
    }

    /// <summary>Format + pixel size + byte size of the current image, best-effort (any part may be unknown).</summary>
    private string DescribeCurrentImage()
    {
        var parts = new List<string> { CurrentFormat() };
        if (CurrentPixelSize() is { } px) parts.Add($"{px.Width}×{px.Height}px");
        var size = CurrentFileSize();
        if (size >= 0) parts.Add(SizeFormatter.FormatBytes(size));
        return string.Join(", ", parts);
    }

    /// <summary>Multi-line metadata block returned by get_image_info.</summary>
    private string DescribeImageInfo()
    {
        var lines = new List<string>
        {
            $"File: {CurrentFileName}",
            $"Format: {CurrentFormat()}",
        };
        if (CurrentPixelSize() is { } px) lines.Add($"Dimensions: {px.Width}×{px.Height} px{(IsEdited ? " (as edited)" : string.Empty)}");
        var size = CurrentFileSize();
        if (size >= 0) lines.Add($"Size: {SizeFormatter.FormatBytes(size)}");
    lines.Add(TotalImages == 1 ? "Position: single image" : $"Position: {CurrentIndex + 1} of {TotalImages}");
        lines.Add($"Rating: {RatingSaid(CurrentRating)}");
        return string.Join("\n", lines);
    }

    /// <summary>The picture's size as shown — edits applied — once it is decoded.</summary>
    private SKSizeI? CurrentPixelSize() => CurrentSession?.OutputSize(Stage.CurrentRecipe);

    /// <summary>Upper-case format name from the current file's extension (e.g. PNG, JPEG); "image" if none.</summary>
    private string CurrentFormat()
    {
        var ext = Path.GetExtension(CurrentFileName);
        return string.IsNullOrEmpty(ext) ? "image" : ext.TrimStart('.').ToUpperInvariant();
    }

    /// <summary>Absolute path of the current image, or null when nothing is loaded.</summary>
    internal string? CurrentPath
        => CurrentIndex >= 0 && CurrentIndex < _paths.Count ? _paths[CurrentIndex] : null;

    /// <summary>On-disk size of the current image in bytes, or -1 when it can't be determined (e.g. in-archive).</summary>
    [LocalDiskOnly("the size of a picture on this disk, for the assistant; none for one anywhere else")]
    private long CurrentFileSize()
    {
        var path = CurrentPath;
        if (path is null) return -1;
        try { return File.Exists(path) ? new FileInfo(path).Length : -1; }
        catch { return -1; }
    }

    /// <summary>
    /// The current picture, edits applied, as PNG bytes for the model to view — rendered by the same pipeline as the
    /// screen, at most <see cref="CaptureEdge"/> on its longer side; null when nothing is decoded. Safe off the UI thread.
    /// </summary>
    private byte[]? EncodeCurrentPng()
    {
        if (CurrentSession is not { } session || session.OutputSize(session.Recipe) is not { } output) return null;
        double scale = Math.Min(1, (double)CaptureEdge / Math.Max(output.Width, output.Height));
        using var picture = session.Snapshot(session.Recipe, new RenderRequest(RenderFrame.Output, scale));
        using var data = picture?.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    public void Dispose()
    {
        Generations?.Dispose();
        _autoTimer.Dispose();
        _thumbRefresh.Dispose();
        _ratingWrites.Dispose();   // what is waiting is written now, not dropped
        ClosePanes();
        Slideshow.Dispose();
        _cts.Cancel();
        Stage.Show(null);
        _sessions.Dispose();
        Stage.Dispose();
        MakeVideo.Dispose();
        ReadPage.Dispose();
        _cts.Dispose();
    }

    /// <summary>
    /// Closes the viewer as <see cref="Dispose"/> does, and is done once the work it had under way on its pictures' files has let them
    /// go — the ratings waiting written, the decodes and reads called off — so they can be moved or deleted at once.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        await Task.WhenAll(_work.SettledAsync(), Stage.SettledAsync(), _ratingWrites.WrittenAsync()).ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
