using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.ClientTools;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Painting;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Editing.SceneDepth;
using Nexaflow.Features.Images.Editing.Selection;
using Nexaflow.Features.Images.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.OpenRaster;
using Nexaflow.Localization;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Markdown.Layout.Printing;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Features.Images.Editing.Screen;
using Nexaflow.Features.Images.Editing.Made;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// Artist: one picture edited — a photo with its edits, or a layered picture — with the editor's tools beside it; or, holding
/// none, the start screen that makes one. Whatever the start screen opens, the tab edits from then on.
/// </summary>
public sealed partial class ArtistViewModel : ObservableObject, IPageViewModel, IDisposable, IEditedPage
{
    /// <summary>How long after the last change a layered picture is written, so a burst of edits is one write.</summary>
    private static readonly TimeSpan DocumentSaveDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>A layered picture this many pixels, layers counted, or more, saves among the workspace's jobs, with its progress.</summary>
    private const long LargeDocumentPixels = 64L * 1024 * 1024;

    private readonly IShellServices _shell;
    private readonly ImageEditingServices _editing;
    private readonly ImagesConfig _config;
    private readonly CancellationTokenSource _cts = new();
    private readonly IUiTimer _documentSave;

    /// <summary>What the assistant can do here.</summary>
    private readonly ArtistTools _tools;

    /// <summary>The assistant's tools for the picture's scene depth.</summary>
    private readonly SceneDepthClientTools _depthTools;

    private readonly ArtistColourTools _colourTools;
    private readonly ArtistSavingTools _savingTools;

    private readonly ArtistNoteTools _noteTools;

    private readonly ArtistCanvasTools _canvasTools;

    /// <summary>The photo edited — the merged image of a layered picture, which opens over it — and its history; null on the start screen.</summary>
    private ImageEditSession? _session;

    /// <param name="path">The picture to edit; none, the start screen.</param>
    /// <param name="ai">The workspace's AI, which draws a picture into a canvas where it has a model for it.</param>
    /// <param name="pictures">The picture tools, where the app has them: AI enhance and upscale.</param>
    /// <param name="selection">Picture selection, where the app has it: what Cut out and Erase pick things out with.</param>
    /// <param name="erasing">Picture erasing, where the app has it: Erase's AI fill.</param>
    /// <param name="editing">The editing engine the registration shares across its tabs; the page does not own it.</param>
    public ArtistViewModel(string? path, IShellServices shell, ImageEditingServices editing, IAIService? ai = null,
                           IPictureTools? pictures = null, IPictureSelection? selection = null, IPictureErasing? erasing = null,
                           ImagesConfig? config = null, IPrinting? printing = null)
    {
        _shell   = shell;
        _editing = editing;
        _config  = config ?? new ImagesConfig();
        Folds    = new PanelFolds(_config, shell);
        Tones    = new PictureTones(() => { if (IsEditing) RequestRender(); });

        Stage = new PictureStage(editing, shell, DisplayMode, _cts.Token, pictures, selection, erasing) { IsEditor = true };
        Stage.TonesRead       += Tones.Take;
        Stage.PropertyChanged += OnStagePropertyChanged;
        Stage.SessionShown    += OnSessionShown;
        Stage.Changed         += OnStageChanged;
        Stage.Decoded         += OnDecoded;
        Stage.LayerToolMade   += ScheduleDocumentSave;

        _documentSave = shell.CreateUiDelay(DocumentSaveDelay, () => _ = SaveDocumentAsync());

        var runOnUi = Stage.RunOnUi;
        Cutter = new PictureCutter(editing, selection, shell, runOnUi, Stage.Models);

        // What each model-backed control waits for; while a panel that needs any is open, the banner offers AI picture editing's
        // models as one — unless a picture tool's banner, for an edit the recipe asks for, is offering them already (the stage
        // tells its models which banners those are).
        var picking = new ModelsGate(selection, Stage.Models, runOnUi);
        var erasingModels = new ModelsGate(erasing, Stage.Models, runOnUi);
        var restoring = new ModelsGate(pictures, Stage.Models, runOnUi);
        var depthModels = new ModelsGate(editing.SceneDepth, Stage.Models, runOnUi);

        Editor = new ImageEditorViewModel(this, shell, editing, Stage.Restorer, Stage.Remover, Cutter, Stage.Eraser, Stage.Models, picking, erasingModels, restoring,
                                          depthModels);
        Depth = new SceneDepthTools(this, editing, depthModels, Cutter, shell);
        Layers = new LayersViewModel(shell, runOnUi, picture => Painting.InkIn(picture));
        Layers.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(LayersViewModel.MaskAlone) or nameof(LayersViewModel.ViewExposure)) RequestRender(); };
        Start = new ImageStartViewModel(this, shell, ai, editing, _config);
        Pictures = new CanvasPictures(this, shell, ai, editing, _config);
        Edits    = new PictureEdits(this, shell, ai);
        Made     = new PictureMadeWith(shell, Recall);
        Layers.RecordAsked += OnLayerRecordAsked;
        Editor.HeldSelectionChanged += Edits.Refresh;
        Layers.ResizeCanvasCommand.CanExecuteChanged += (_, _) => Edits.GenerateCanvasCommand.NotifyCanExecuteChanged();
        Painting = new LayerPainting(this, Editor, _config);
        Colours = new PictureColours(Editor, Depth, _config, shell);
        Arranging = new LayerArranging(this, editing);
        Printing = new PicturePrinting(Stage, editing, shell, printing);
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImageEditorViewModel.Tool))
            {
                Depth.OnRecipeChanged();
                _ = Depth.FollowSelectionAsync();
            }
            if (e.PropertyName == nameof(ImageEditorViewModel.SelectsByDistance) && Editor.SelectsByDistance) _ = Editor.ShowDistancesAsync();
            if (e.PropertyName == nameof(ImageEditorViewModel.NewArea)) Edits.Refresh();
            if (e.PropertyName != nameof(ImageEditorViewModel.Tool) || Editor.IsMoveTool) return;
            // Leaving Move: an open transform is applied, and what floats is dropped back into its layer.
            if (Arranging.IsTransforming) Arranging.Apply();
            else if (Arranging.HasFloating) Arranging.Drop();
        };

        _tools = new ArtistTools(this, shell, editing);
        _depthTools = new SceneDepthClientTools(this, shell, editing);
        _colourTools = new ArtistColourTools(this, shell);
        _savingTools = new ArtistSavingTools(this, shell, editing);
        _noteTools = new ArtistNoteTools(this, shell);
        _canvasTools = new ArtistCanvasTools(this, shell);

        if (path is { Length: > 0 }) ShowPath(path);
        else _ = Start.RefreshAsync();
    }

    /// <summary>The picture on show, as the screen draws it.</summary>
    public PictureStage Stage { get; }

    /// <summary>Which of the edit panels' groups are open, as the person left them.</summary>
    public PanelFolds Folds { get; }

    /// <summary>The histogram at the head of Adjust, and the clipping it tints on the picture.</summary>
    public PictureTones Tones { get; }

    /// <summary>The picture edited; null on the start screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStarting), nameof(IsEditing), nameof(CurrentFileName), nameof(IsContextReady))]
    private string? _currentPath;

    /// <summary>The path whose kind — a photo, or a layered picture — has been worked out.</summary>
    private string? _kindReadOf;

    /// <summary>The start screen; or a picture whose kind is known and whose pixels are decoded, or cannot be.</summary>
    public bool IsContextReady => CurrentPath is null
        || (_kindReadOf == CurrentPath && (CurrentDocument is not null || CurrentSession?.Proxy is not null || Stage.LoadFailed));

    /// <summary>The picture's file name; empty on the start screen.</summary>
    public string CurrentFileName => CurrentPath is { } path ? _editing.FileSystem.GetDisplayName(path) : string.Empty;

    /// <summary>The tab holds no picture: the start screen shows.</summary>
    public bool IsStarting => CurrentPath is null;

    /// <summary>A picture is open in the editor.</summary>
    public bool IsEditing => CurrentPath is not null;

    /// <summary>The editor's tools, over the picture.</summary>
    public ImageEditorViewModel Editor { get; }

    /// <summary>What the Adjust panel draws from the picture's scene depth: lens blur, haze, the depth as a layer or a mask.</summary>
    public SceneDepthTools Depth { get; }

    /// <summary>What picks things out of the picture for Cut out and Erase.</summary>
    public PictureCutter Cutter { get; }

    /// <summary>The layers panel.</summary>
    public LayersViewModel Layers { get; }

    /// <summary>The start screen, shown while the tab holds no picture.</summary>
    public ImageStartViewModel Start { get; }

    /// <summary>Pictures brought into a layered picture as layers: dropped on the canvas, or drawn by the image model.</summary>
    public CanvasPictures Pictures { get; }

    /// <summary>The AI edits of a layered picture: fill the selection, expand the canvas, change a layer or the picture.</summary>
    public PictureEdits Edits { get; }

    /// <summary>The Paint tool: brush, eraser, eyedropper and fill on the active pixel layer or its mask.</summary>
    public LayerPainting Painting { get; }

    /// <summary>The Move tool: layers and what is selected moved, and transformed.</summary>
    public LayerArranging Arranging { get; }

    /// <summary>Print: the picture, or the canvas, laid on paper.</summary>
    public PicturePrinting Printing { get; }

    /// <summary>What gives the picture the restoration its recipe asks for.</summary>
    public PhotoRestorer Restorer => Stage.Restorer;

    /// <summary>What gives the picture the removed background its recipe asks for.</summary>
    public BackgroundRemover Remover => Stage.Remover;

    /// <summary>The erasing the picture's recipe asks for.</summary>
    public PhotoEraser Eraser => Stage.Eraser;

    // What the stage shows, under the names the editor and its views read; the stage's changes are raised here as they come.

    public ImageEditSession? CurrentSession => Stage.CurrentSession;

    public LayeredSession? CurrentDocument => Stage.CurrentDocument;

    public Bitmap? CurrentImage => Stage.CurrentImage;

    public EditCanvas? Canvas => Stage.Canvas;

    public bool IsLayered => Stage.IsLayered;

    /// <summary>Whether a layered picture's Layers panel shows beside the tools: kept in the Images settings, so every tab opens
    /// it as it was left.</summary>
    public bool ShowsLayersPanel
    {
        get => _config.ShowsLayersPanel;
        set
        {
            if (value == _config.ShowsLayersPanel) return;
            _config.ShowsLayersPanel = value;
            _shell?.SaveFeatureConfig(_config);
            OnPropertyChanged();
            OnPropertyChanged(nameof(LayersPanelShown));
        }
    }

    /// <summary>The Layers panel is on screen: the picture is layered, and the panel is shown.</summary>
    public bool LayersPanelShown => IsLayered && ShowsLayersPanel;

    /// <summary>The colour Markup, Paint and Haze share, and its palette, down the canvas's left edge.</summary>
    public PictureColours Colours { get; }

    public ImageRecipe CurrentRecipe => Stage.CurrentRecipe;

    public bool IsEdited => Stage.IsEdited;

    internal IRecipeEditing? EditTarget => Stage.EditTarget;

    internal IMarkupEditing? MarkupTarget => Stage.MarkupTarget;

    /// <summary>
    /// The markup layer the Markup tool marks: the active one, or one made above the active layer — the photo made a layered
    /// picture first where it is not one — so every annotation lives in a markup layer. <paramref name="openStep"/> opens the step
    /// what is drawn joins before anything is made, so a layer made comes and goes with it. Null where there is no picture, or the
    /// active markup layer is locked.
    /// </summary>
    internal IMarkupEditing? NotesToMark(bool openStep)
    {
        // A photo about to become a layered picture: its size is known here, before its layer's rendering has read it.
        SKSize? photo = CurrentDocument is null ? CurrentSession?.Proxy?.SourceSize : null;
        if (MakeLayered() is not { } document || document.Picture.Active is MarkupLayer { Locked: true }) return null;
        if (openStep) document.History.BeginGesture();
        return document.ActiveNotes ?? document.MakeNotes(Layers.NextName("Images.Layers.MarkupName"), photo);
    }

    /// <summary>What the Markup tool would take over into a layer of its own: the annotations the photo's recipe, or the active
    /// picture layer's, holds.</summary>
    internal bool HoldsMarkupToLift => CurrentDocument is { } document
        ? document.Picture.Active is PictureLayer layer && !layer.Recipe.Markup.IsDefaultOrEmpty
        : CurrentSession?.Recipe.Markup.IsDefaultOrEmpty == false;

    /// <summary>The picture opened on the look the application that wrote it saved: a way on is offered.</summary>
    public bool ShowsSavedLookBar => CurrentDocument?.SavedLook is not null;

    /// <summary>Which layers of the open picture no reader can draw, by name, for the saved look's bar.</summary>
    public string SavedLookNotice => CurrentDocument is { } document
        ? Str.Format("Images.Layers.SavedLookFormat", string.Join(", ", document.Picture.All
            .Where(l => l is UndrawableLayer || l.Kept.Undrawn.Any())
            .Select(l => l is UndrawableLayer || !l.Kept.Undrawn.Any() ? l.Name : $"{l.Name} ({string.Join(", ", l.Kept.Undrawn)})")))
        : "";

    private static readonly HashSet<string> RaisedStageProperties =
    [
        nameof(PictureStage.CurrentSession), nameof(PictureStage.CurrentDocument), nameof(PictureStage.CurrentImage),
        nameof(PictureStage.Canvas), nameof(PictureStage.IsLayered), nameof(PictureStage.CurrentRecipe), nameof(PictureStage.IsEdited),
    ];

    private void OnStagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PictureStage.LoadFailed)) OnPropertyChanged(nameof(IsContextReady));
        if (e.PropertyName is not { } name || !RaisedStageProperties.Contains(name)) return;
        OnPropertyChanged(name);
        if (name == nameof(PictureStage.IsLayered)) OnPropertyChanged(nameof(LayersPanelShown));
        if (name != nameof(PictureStage.CurrentDocument)) return;
        OnPropertyChanged(nameof(ShowsSavedLookBar));
        OnPropertyChanged(nameof(SavedLookNotice));
    }

    // ── What is edited ────────────────────────────────────────────────────

    /// <summary>How the picture is shown: on the edit canvas, before or after, cropping or not, a layer's mask alone, and whether a
    /// slider or drag is moving.</summary>
    private ImageDisplayMode DisplayMode() =>
        new(IsEditing, IsEditing && Editor.ShowOriginal, Editor.Frame, FitToWindow: true, Layers.MaskAlone, IsEditing ? Tones.Ask : default,
            Previewing: IsEditing && Stage.Previewing);

    /// <summary>Renders the picture for the way it is shown now.</summary>
    internal void RequestRender() => Stage.Render();

    /// <summary>The canvas's room for the picture changed size (device-independent pixels) or density.</summary>
    public void SetViewport(double width, double height, double pixelsPerDip)
    {
        if (Stage.SetViewport(width, height, pixelsPerDip)) RequestRender();
    }

    /// <summary>The edit canvas was zoomed: render more (or fewer) pixels for the same layout.</summary>
    public void SetEditZoom(double zoom)
    {
        if (Stage.SetEditZoom(zoom) && IsEditing) RequestRender();
    }

    /// <summary>
    /// Edits <paramref name="path"/> in place of what the tab held: its photo shown, and — a layered picture — the layers opened
    /// over it. The photo before is let go, written first where it changed.
    /// </summary>
    private void ShowPath(string path)
    {
        bool starting = IsStarting;
        CloseDocument();
        var previous = _session;
        _session = new ImageEditSession(path, _editing);
        _kindReadOf = null;
        CurrentPath = path;
        _pictureRecord = null;
        FollowRecord();
        _ = ReadRecordAsync(path);
        Stage.Show(_session);
        previous?.Dispose();
        if (starting) Editor.OnEditModeChanged(true);
        _ = OpenLayeredAsync(path);
    }

    private void OnSessionShown()
    {
        Editor.OnSessionChanged();
        Depth.OnRecipeChanged();
        AddLayerCommand.NotifyCanExecuteChanged();
        PasteAsLayerCommand.NotifyCanExecuteChanged();
        NotifyHistory();
    }

    private void OnStageChanged()
    {
        NotifyHistory();
        if (CurrentDocument is { } document)
        {
            Layers.Follow(document);
            Editor.RegionMarks.DocumentChanged();
            Painting.Refresh();
            Arranging.Refresh();
            OnPropertyChanged(nameof(ShowsSavedLookBar));
            OnPropertyChanged(nameof(SavedLookNotice));
            if (document.History.CanUndo) ScheduleDocumentSave();
        }
        Edits.Refresh();
        Editor.OnRecipeChanged();
        Depth.OnRecipeChanged();
        FollowRecord();
    }

    /// <summary>A picture shown has pixels — its first decode, a sharper one, or what a tool made: the editor catches up.</summary>
    private void OnDecoded(PictureRendering rendering)
    {
        if (CurrentDocument is null || ReferenceEquals(rendering, EditTarget?.Rendering)) Editor.OnSessionChanged();
        if (CurrentDocument is not null) Layers.RedrawThumbnails();
        Depth.OnRecipeChanged();   // the depth may be what was decoded: the strip and the focus wait for it
        OnPropertyChanged(nameof(IsContextReady));
    }

    private void NotifyHistory()
    {
        UndoEditCommand.NotifyCanExecuteChanged();
        RedoEditCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Closes and reopens the picture — after a save has replaced the file under it.</summary>
    internal void ReloadCurrent()
    {
        if (CurrentPath is { } path) ShowPath(path);
    }

    // ── History ───────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanUndoEdit))]
    private void UndoEdit()
    {
        if (Arranging.IsTransforming)
        {
            Arranging.Cancel();   // an open transform is what undo takes back first
            return;
        }
        Stage.Undo();
    }

    private bool CanUndoEdit() => Arranging.IsTransforming || Stage.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedoEdit))]
    private void RedoEdit() => Stage.Redo();

    private bool CanRedoEdit() => !Arranging.IsTransforming && Stage.CanRedo;

    /// <summary>Applies <paramref name="change"/> to the recipe of the picture the tools work on, as one undoable step.</summary>
    internal void Edit(Func<ImageRecipe, ImageRecipe> change) => Stage.Edit(change);

    internal void BeginEditGesture() => Stage.BeginEditGesture();

    internal void EndEditGesture() => Stage.EndEditGesture();

    // ── Layered pictures ──────────────────────────────────────────────────

    private bool HasSession() => CurrentSession is not null;

    /// <summary>
    /// The photo made the first layer of a layered picture its size — a picture layer holding it and its recipe — kept in a draft
    /// until the first Save asks where; the photo itself is never written over. Gives the picture; null where no photo is ready.
    /// </summary>
    internal LayeredSession? MakeLayered()
    {
        if (CurrentDocument is { } open) return open;
        if (CurrentSession is not { Proxy: { } proxy } session) return null;
        var size = CropGeometry.OutputSize(session.Recipe, proxy.SourceSize);
        var name = Path.GetFileNameWithoutExtension(session.Path);
        var picture = LayeredPicture.OfPhoto(new PictureSource(session.Path, session.Recipe.Source), session.Recipe, size.Width, size.Height, name);
        // A picture an image model made becomes a layer that still says how it was made.
        if (_pictureRecord is { } made && !picture.Layers.IsEmpty) picture = picture with { Layers = picture.Layers.SetItem(0, picture.Layers[0] with { Made = made }) };
        var document = new LayeredSession(DraftLocation.NewFile(name + OpenRasterPackage.Extension), picture, _editing, _config.HistoryBudget);
        document.KeptAsDraft(session.IsFileBacked ? Path.GetDirectoryName(session.Path) : null);
        ShowDocument(document);
        ScheduleDocumentSave();
        return document;
    }

    /// <summary>
    /// The picture as a layered one, what is selected on it carried over: open already, as it is; a photo, made the first layer of
    /// one — what <paramref name="selected"/> picks and draws on it selected on the canvas, where it now stands. Null where no
    /// photo is ready.
    /// </summary>
    internal async Task<LayeredSession?> LayeredKeepingSelectionAsync(RecipeCutOut? selected, CancellationToken ct)
    {
        if (CurrentDocument is { } open) return open;
        if (CurrentSession is not { Proxy: { } proxy }) return null;
        var source = proxy.SourceSize;
        var mask = selected is null ? null : await Cutter.MaskAsync(selected, ct);
        if (MakeLayered() is not { } document) return null;
        if (mask is not null && document.Picture.Active is PictureLayer photo)
            document.Commit(p => p with { Selection = DocumentSelection.OnCanvas(mask, photo, source, p) });
        return document;
    }

    /// <summary>A new pixel layer above the active one — the photo made a layered picture first, where it is not one yet.</summary>
    [RelayCommand(CanExecute = nameof(HasSession))]
    private void AddLayer()
    {
        if (MakeLayered() is null) return;
        Layers.AddPixelLayerCommand.Execute(null);
    }

    /// <summary>The picture on the clipboard as a new layer — the photo made a layered picture first, where it is not one yet.</summary>
    [RelayCommand(CanExecute = nameof(HasSession))]
    private async Task PasteAsLayer() => await PasteAsync(await _shell.Clipboard.ReadAsync(PastedKinds));

    /// <summary>A layered picture's layers read and shown over the photo, and the picture's kind then known either way.</summary>
    private async Task OpenLayeredAsync(string path)
    {
        try { await ShowLayersAsync(path); }
        finally
        {
            if (CurrentPath == path)
            {
                _kindReadOf = path;
                OnPropertyChanged(nameof(IsContextReady));
            }
        }
    }

    /// <summary>
    /// The layered picture at <paramref name="path"/> opened for editing over its merged image — on its saved look where it holds a
    /// layer no reader can draw. Nothing where it is not one, or where the tab moved on while it was read.
    /// </summary>
    private async Task ShowLayersAsync(string path)
    {
        if (CurrentDocument is { } open && string.Equals(open.Path, path, StringComparison.OrdinalIgnoreCase)) return;
        if (await _editing.LayeredFormatOfAsync(path) is not { } format) return;
        LayeredPictureRead read;
        try
        {
            read = await format.ReadAsync(path);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            _shell?.ShowError(Str.Format("Images.Layers.OpenFailedFormat", Path.GetFileName(path), ex.Message));
            return;
        }
        if (!string.Equals(CurrentPath, path, StringComparison.OrdinalIgnoreCase)) return;
        var document = new LayeredSession(path, read.Picture, _editing, _config.HistoryBudget);
        if (read.HoldsUndrawable) document.ShowSavedLook(format.SavedLookOf(path));
        ShowDocument(document);
        Start.Remember(path);
    }

    private void ShowDocument(LayeredSession document)
    {
        CloseDocument();
        Stage.ShowDocument(document);
        Layers.Follow(document);
        Editor.RegionMarks.Attach(new DocumentSelection(document, Depth.DepthOfTargetAsync));
        Editor.OnSessionChanged();
        OnStageChanged();
        Pictures.DocumentShown();
    }

    /// <summary>The layered picture let go — written first where it changed — and the photo shown again.</summary>
    private void CloseDocument()
    {
        if (CurrentDocument is not { } document) return;
        if (_documentSave.IsRunning)
        {
            _documentSave.Stop();
            _ = SaveDocumentAsync();
        }
        Layers.Follow(null);
        Editor.RegionMarks.Attach(null);
        Stage.ShowDocument(null);
        document.Dispose();
        Editor.OnSessionChanged();
    }

    /// <summary>The layered picture is written once its edits pause.</summary>
    private void ScheduleDocumentSave()
    {
        if (CurrentDocument is null) return;
        _documentSave.Restart();
    }

    /// <summary>Writes the open document to its file: true once it is written, or when there was nothing to write.</summary>
    /// <remarks>The write runs on no token of the page's: closing the page saves its last edits and then cancels the page's
    /// work, and a save already started must still land rather than be abandoned half-written.</remarks>
    private Task<bool> SaveDocumentAsync()
    {
        if (CurrentDocument is { } held && _editing.LayeredFormatFor(held.Path) is { } format && !format.HoldsColour(held.Picture.Colour))
        {
            // Converted to a colour its own file cannot hold: kept as a draft in a format that does, until it is saved as one.
            var name = Path.GetFileName(held.Path);
            var extension = _editing.LayeredExtensionFor(held.Picture.Colour);
            held.MovedToDraft(DraftLocation.NewFile(Path.GetFileNameWithoutExtension(held.Path) + extension));
            _shell?.ShowNotification(Str.Format("Images.Layers.RedraftedFormat", name, extension));
        }
        if (CurrentDocument is not { } document || document.Writing(document.Path) is not { } write) return Task.FromResult(true);
        var picture = document.Picture;
        var task = new ImageSaveTask(document.Path, write);
        var written = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(bool ran)
        {
            if (task.Failure is { } failure)
                _shell?.ShowError(Str.Format("Images.Edit.Save.FailedFormat", Path.GetFileName(task.Destination), failure.Message));
            written.TrySetResult(ran && task.Failure is null);
        }
        if (_shell is not null && (long)picture.Width * picture.Height * Math.Max(1, picture.All.Count()) >= LargeDocumentPixels)
        {
            _shell.QueueBackgroundTask(task, onComplete: finished => _ = _shell.RunOnUiAsync(() => Done(finished)));
            return written.Task;
        }
        _ = Task.Run(() => task.RunAsync(CancellationToken.None))
                .ContinueWith(run => Stage.RunOnUi(() => Done(run.IsCompletedSuccessfully)), TaskScheduler.Default);
        return written.Task;
    }

    /// <summary>Save, for a layered picture: written now where it is kept — or, a draft, saved somewhere first, as a package
    /// beside the photo it was made from to start with. Gives whether it was written.</summary>
    internal async Task<bool> SaveDocumentAsAsync(bool askWhere)
    {
        if (_shell is null || CurrentDocument is not { } document) return false;
        if (Draft is { } draft && string.Equals(draft.Path, document.Path, StringComparison.OrdinalIgnoreCase))
        {
            // The tab's own draft — a canvas made on its start screen — is kept by its Save as, and the tab becomes the file kept.
            bool kept = false;
            void OnKept(string _) => kept = true;
            draft.Kept += OnKept;
            try { await draft.SaveAsCommand.ExecuteAsync(null); }
            finally { draft.Kept -= OnKept; }
            return kept;
        }
        var destination = document.Path;
        if (askWhere || document.IsDraft)
        {
            // The layered formats that hold the picture's colour, the one it is kept in first where it holds it.
            var offered = _editing.LayeredFormatsHolding(document.Picture.Colour).Select(f => f.Extension).ToArray();
            var current = Path.GetExtension(document.Path);
            var extension = offered.FirstOrDefault(e => string.Equals(e, current, StringComparison.OrdinalIgnoreCase)) ?? offered[0];
            var name = Path.GetFileNameWithoutExtension(document.Path) + extension;
            destination = await _shell.PickSaveFileAsync(name, [extension, .. offered.Where(e => e != extension)], document.DraftFolder ?? Path.GetDirectoryName(document.Path));
            if (destination is null) return false;
            if (!offered.Contains(Path.GetExtension(destination), StringComparer.OrdinalIgnoreCase)) destination = Path.ChangeExtension(destination, extension);
        }
        if (document.Writing(destination) is not { } write)
        {
            _shell.ShowNotification(Str.Get("Images.Layers.WaitForTools"));
            return false;
        }
        _documentSave.Stop();
        var task = new ImageSaveTask(destination, write);
        await task.RunAsync(_cts.Token);
        if (task.Failure is { } failure)
        {
            _shell.ShowError(Str.Format("Images.Edit.Save.FailedFormat", Path.GetFileName(destination), failure.Message));
            return false;
        }
        document.MovedTo(destination);
        _shell.ShowNotification(Str.Format("Images.Edit.Save.CopyDoneFormat", Path.GetFileName(destination)));
        return true;
    }

    /// <summary>Export: the layered picture flattened into a file of a common format — the bottom picture layer's photo's
    /// metadata carried — the package left as it is.</summary>
    internal async Task ExportDocumentAsync()
    {
        if (_shell is null || CurrentDocument is not { } document) return;
        var suggested = Path.GetFileNameWithoutExtension(document.Path) + ImageContainer.Png.Extension();
        var extensions = ImageExporter.CopyFormats.Select(c => c.Extension()).Prepend(ImageContainer.Png.Extension()).Distinct().ToList();
        var destination = await _shell.PickSaveFileAsync(suggested, extensions, document.DraftFolder ?? Path.GetDirectoryName(document.Path));
        if (destination is null) return;
        await ExportDocumentToAsync(destination);
    }

    /// <summary>
    /// The layered picture flattened into <paramref name="destination"/>, in the format its extension names — a PNG where no encoder
    /// writes that one — among the shell's background tasks. Answers why it could not be written, the person told too; null once it is.
    /// </summary>
    internal async Task<string?> ExportDocumentToAsync(string destination)
    {
        if (_shell is null || CurrentDocument is not { } document) return Str.Get("Images.Edits.NotReady");
        var target = ImageContainers.FromExtension(destination);
        if (!_editing.Encoders.CanEncode(target)) destination = Path.ChangeExtension(destination, (target = ImageContainer.Png).Extension());
        var export = (document.Picture.All.OfType<PictureLayer>().FirstOrDefault()?.Recipe.Export) ?? RecipeExport.Default;
        if (document.Exporting(destination, target, export) is not { } write)
        {
            var waits = Str.Get("Images.Layers.WaitForTools");
            _shell.ShowNotification(waits);
            return waits;
        }
        var task = new ImageSaveTask(destination, write);
        var written = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _shell.QueueBackgroundTask(task, onComplete: finished => _ = _shell.RunOnUiAsync(() =>
        {
            if (task.Failure is { } failure)
            {
                var why = Str.Format("Images.Edit.Save.FailedFormat", Path.GetFileName(destination), failure.Message);
                _shell.ShowError(why);
                written.TrySetResult(why);
                return;
            }
            _shell.ShowNotification(Str.Format("Images.Edit.Save.CopyDoneFormat", Path.GetFileName(destination)));
            written.TrySetResult(null);
        }));
        return await written.Task;
    }

    /// <summary>Use the saved look: the picture's layers replaced by one picture layer showing its merged image, kept as a file of its own.</summary>
    [RelayCommand]
    private async Task UseSavedLook()
    {
        if (CurrentDocument is not { SavedLook: { } look } document) return;
        // The file the saved look is decoded from, copied as it is: a merged PNG, or the file that holds its own composite.
        var copy = DraftLocation.NewFile(Path.GetFileNameWithoutExtension(document.Path) + " " + Str.Get("Images.Layers.SavedLookFileName") + Path.GetExtension(look.Path));
        await _editing.FileSystem.WriteAllBytesAsync(copy, await _editing.FileSystem.ReadAllBytesAsync(look.Path));
        document.UseSavedLook(copy, Str.Get("Images.Layers.SavedLookName"));
    }

    /// <summary>Edit the layers: what Nexaflow draws shown from now on, the layers it cannot draw left out and kept.</summary>
    [RelayCommand]
    private void EditTheLayers() => CurrentDocument?.EditTheLayers();

    /// <summary>A layered picture's selection, as the editor's hand-drawn selection works on it: each change a step of its history.</summary>
    private sealed class DocumentSelection(LayeredSession document, Func<Task<(SceneDepthPlane Plane, SKSizeI Photo)?>> depth) : IDocumentSelection
    {
        public async Task<TiledCoverage?> ReachOfDistanceAsync(double near, double far, double softness)
        {
            if (document.Picture.Active is not PictureLayer layer || await depth() is not var (plane, photo)) return null;
            var picture = document.Picture;
            var toCanvas = LayeredSession.SourceToCanvas(layer, new SKSize(photo.Width, photo.Height));
            return await Task.Run(() => TiledCoverage.FromBytes(
                RegionSceneDepths.SpanOnCanvas(plane, toCanvas, photo, new SKSizeI(picture.Width, picture.Height), near, far, softness), picture.Width, picture.Height));
        }

        public async Task<SceneDepthPlane?> SceneDepthAsync()
            => document.Picture.Active is PictureLayer && await depth() is var (plane, _) ? plane : null;
        public SKSizeI Size => new(document.Picture.Width, document.Picture.Height);

        public TiledCoverage Selection => document.Picture.Selection;

        public void Select(TiledCoverage selection) => document.Commit(p => p with { Selection = selection });

        public TiledCoverage? FromPicture(PictureMask picked)
        {
            var picture = document.Picture;
            if (picture.Active is not PictureLayer layer || document.RenderingOf(layer.Id)?.Proxy is not { } proxy) return null;
            return OnCanvas(picked, layer, proxy.SourceSize, picture);
        }

        public async Task<TiledCoverage?> ReachOfColourAsync(SKPointI at, int tolerance, bool joined, bool everyLayer)
        {
            var picture = document.Picture;
            var active = picture.Active;
            if (!everyLayer && active is not null)
            {
                // The mask being painted, in its greys; a pixel layer, its own pixels read tile by tile as the reach comes to them.
                if (picture.EditsMask && active.Mask is { } mask) return await Task.Run(() => FloodFill.Reach(mask.Coverage, at.X, at.Y, tolerance, joined));
                if (active is PixelLayer own) return await Task.Run(() => FloodFill.Reach(own.Pixels, picture.Width, picture.Height, at.X, at.Y, tolerance, joined));
            }
            // What shows, or a picture or markup layer drawn alone, flattened at full size.
            var read = everyLayer || active is null ? picture : picture with
            {
                Layers = [active with { Visible = true, Opacity = 1, Blend = LayerBlend.Normal, ClipsToBelow = false, Mask = null }],
                Background = LayerBackground.Transparent,
            };
            using var renderer = await document.RendererForAsync(read);
            if (renderer is null) return null;   // a picture layer still waiting for what the picture tools make for it
            return await Task.Run(() => FloodFill.Reach(renderer.Flattened(), picture.Width, picture.Height, at.X, at.Y, tolerance, joined));
        }

        /// <summary><paramref name="picked"/> — a mask over a picture layer's photo, at any size — where it lies on the canvas.</summary>
        internal static TiledCoverage OnCanvas(PictureMask picked, PictureLayer layer, SKSize source, LayeredPicture picture)
        {
            var shownToSource = SKMatrix.CreateScale((float)(source.Width / picked.Width), (float)(source.Height / picked.Height));
            var shown = TiledCoverage.FromBytes(picked.Pixels, picked.Width, picked.Height);
            return CoverageMapping.Map(shown, shownToSource.PostConcat(LayeredSession.SourceToCanvas(layer, source)), picture.Width, picture.Height);
        }
    }

    // ── Drafts, and what the start screen opens ───────────────────────────

    /// <summary>The Save as of a picture made for the user and not saved yet — the tab's draft — or null for a picture opened where it lives.</summary>
    [ObservableProperty] private DraftSaving? _draft;

    /// <summary>Makes the Save as of a draft the tab comes to edit — its path, and the folder Save as starts in — set by the page,
    /// which becomes the file the draft is kept as.</summary>
    public Func<string, string?, DraftSaving>? MakeDraft { get; init; }

    /// <summary>Raised once the tab edits another picture than it opened on — from its start screen — for its page to follow.</summary>
    public event Action<ArtistPicture>? PictureReplaced;

    /// <summary>
    /// The tab edits <paramref name="path"/> in place of what it held — from its start screen: a canvas made there, one opened
    /// again, a picture opened — <paramref name="draft"/>, as a draft whose Save as starts in the user's Pictures.
    /// </summary>
    internal void Open(string path, bool draft = false)
    {
        var folder = draft ? ImageStartViewModel.DraftFolder : null;
        Draft = draft ? MakeDraft?.Invoke(path, folder) : null;
        ShowPath(path);
        PictureReplaced?.Invoke(new ArtistPicture(path, Draft is not null, folder));
    }

    // ── A batch Gen Image drew for a folder ─────────────────────────────

    /// <summary>The pictures Gen Image drew for a folder, to choose from — the one selected shown, Keep saving it there; null for a
    /// tab opened on one picture.</summary>
    [ObservableProperty] private VariationStrip? _batch;

    private BatchForFolder? _batchHome;

    /// <summary>Closes the tab: what discarding the batch it was opened for does. Set by the page.</summary>
    public Action? CloseTab { get; init; }

    /// <summary>Follows <paramref name="batch"/>: each picture shown in the strip as it lands, the first shown on the page.</summary>
    internal void FollowBatch(PictureBatch batch)
    {
        _batchHome = new BatchForFolder(this, batch);
        Batch = new VariationStrip(_batchHome, Path.GetFileNameWithoutExtension(batch.FileName));
        Batch.Follow(batch.Job);
    }

    /// <summary>The draft at <paramref name="draft"/> saved in <paramref name="folder"/> as <paramref name="fileName"/> — numbered where
    /// that is taken; null where it could not be, the user told why.</summary>
    [LocalDiskOnly("a batch's pictures are drawn as drafts into the app's draft folder on this disk")]
    private async Task<string?> KeepInFolderAsync(string draft, string folder, string fileName)
    {
        try
        {
            var target = Path.Combine(folder, fileName);
            var (stem, extension) = (Path.GetFileNameWithoutExtension(fileName), Path.GetExtension(fileName));
            for (int n = 2; await _editing.FileSystem.ExistsAsync(target); n++) target = Path.Combine(folder, $"{stem} ({n}){extension}");
            await _editing.FileSystem.WriteAllBytesAsync(target, await File.ReadAllBytesAsync(draft));
            Pictures.MarkKept(draft, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.ShowError(Str.Format("Images.Variations.KeepFailedFormat", fileName, ex.Message));
            return null;
        }
    }

    /// <summary>
    /// A batch's pictures, drawn as drafts for a folder: the one selected shown on the page; Keep saves it in the folder under the
    /// name given, Keep all saves each numbered; the drafts go once kept, or with the page — how each was made stays in the history.
    /// </summary>
    private sealed class BatchForFolder(ArtistViewModel owner, PictureBatch batch) : IVariationsHome
    {
        public void Preview(VariationStrip strip, Variation? variation)
        {
            if (variation?.Path is { } path && !string.Equals(owner.CurrentPath, path, StringComparison.OrdinalIgnoreCase)) owner.ShowPath(path);
        }

        public async Task KeepAsync(VariationStrip strip, Variation chosen)
        {
            if (chosen.Path is not { } draft) return;
            var kept = await owner.KeepInFolderAsync(draft, batch.Folder, batch.FileName);
            Settled(strip, kept, allKept: kept is not null);
        }

        public async Task KeepAllAsync(VariationStrip strip, IReadOnlyList<Variation> arrived, Variation chosen)
        {
            var (stem, extension) = (Path.GetFileNameWithoutExtension(batch.FileName), Path.GetExtension(batch.FileName));
            string? shown = null;
            bool allKept = true;
            for (int index = 0; index < arrived.Count; index++)
            {
                if (arrived[index].Path is not { } draft) continue;
                var kept = await owner.KeepInFolderAsync(draft, batch.Folder, $"{stem} {index + 1}{extension}");
                allKept &= kept is not null;
                if (ReferenceEquals(arrived[index], chosen)) shown = kept;
            }
            Settled(strip, shown, allKept);
        }

        /// <summary>The batch is done with: the page shows what was kept, and the drafts go once every picture kept is saved.</summary>
        private void Settled(VariationStrip strip, string? shown, bool allKept)
        {
            if (allKept) LetGoDrafts(strip);
            if (owner._disposed) return;
            owner.Batch = null;
            if (shown is not null) owner.Open(shown);
        }

        public void Discard(VariationStrip strip)
        {
            LetGoDrafts(strip);
            if (owner._disposed) return;
            owner.Batch = null;
            owner.CloseTab?.Invoke();
        }

        public PictureJob? DrawAgain(VariationStrip strip) => owner.Pictures.Ask(batch.Asked with { Seed = null });

        public Task<Avalonia.Media.Imaging.Bitmap?> ThumbnailOfAsync(string path) => owner.Pictures.ThumbnailOfAsync(path);

        /// <summary>The drafts the batch drew, deleted.</summary>
        [LocalDiskOnly("a batch's pictures are drawn as drafts into the app's draft folder on this disk")]
        internal static void LetGoDrafts(VariationStrip strip)
        {
            foreach (var variation in strip.Variations)
            {
                if (variation.Path is not { } draft || !DraftLocation.Holds(draft)) continue;
                try { File.Delete(draft); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the draft sweep lets it go in time */ }
            }
        }

        public void OpenHistory() => owner.Pictures.OpenHistory();
    }

    /// <summary>
    /// Keeps the tab's draft at <paramref name="to"/>: a layered picture written there as it now stands, a picture copied with its
    /// edits. What the draft's Save as does.
    /// </summary>
    /// <exception cref="IOException">A picture layer waits for the picture tools, or the file could not be written.</exception>
    internal async Task KeepDraftAsync(string from, string to)
    {
        if (CurrentDocument is { } document && string.Equals(document.Path, from, StringComparison.OrdinalIgnoreCase))
        {
            if (document.Writing(to) is not { } write) throw new IOException(Str.Get("Images.Layers.WaitForTools"));
            _documentSave.Stop();
            await write(_cts.Token);
            return;
        }
        await ImageDraftHandler.KeepAsync(_editing, from, to);
    }

    // ── Activation (driven by the view's Loaded/Unloaded) ─────────────────

    public void OnActivated()
    {
        if (IsStarting) _ = Start.RefreshAsync();   // the clipboard, the canvases still there, the models: changed while away
    }

    public void OnDeactivated() => _editing.Recipes.Flush();

    // ── IPageViewModel ────────────────────────────────────────────────────

    public string GetContext()
    {
        if (IsStarting) return "Artist: no picture open yet — the start screen, where a blank canvas is set up, a picture drawn into one, or a picture opened.";
        if (CurrentDocument is null && CurrentSession?.Proxy is null && Stage.LoadFailed)
            return $"Artist: '{CurrentFileName}' could not be read as a picture, so there is nothing to edit.";
        var kind = CurrentDocument is { } document ? $"a layered picture of {document.Picture.All.Count()} layer(s)" : "a photo";
        var made = Made.Record is { } record ? $" It was {PictureMadeWith.BriefOf(record)}; picture_history with its path gives the whole record." : string.Empty;
        return $"Artist, editing '{CurrentFileName}' — {kind}{(IsEdited ? ", with edits" : "")}, the {ArtistTools.ToolName(Editor.Tool)} tool out. "
             + "Call describe_picture for its whole state, and capture_image to see it." + made;
    }

    public string? GetSecurityContext() => CurrentPath;

    /// <summary>The picture open, and the folder it belongs to — the place its breadcrumb shows the person, where a copy of it is saved.</summary>
    public ContextGrant GetContextGrant() => CurrentPath is { } path ? ContextGrant.OfFile(path).With(ContextGrant.OfFolder(PictureFolder)) : ContextGrant.None;

    /// <summary>The folder the picture belongs to, as its breadcrumb shows the person: the one it is in — or, for a draft made from a
    /// photo, the photo's.</summary>
    internal string? PictureFolder => CurrentDocument is { DraftFolder: { } folder } ? folder : CurrentPath is { } path ? Path.GetDirectoryName(path) : null;

    public string? GetAiSystemPromptGuidance() =>
        "A picture is open in Artist, the image editor. describe_picture gives its whole state — edits, layers with their ids, the selection, "
      + "the history — and capture_image shows it. edit_picture changes its edits, select_in_picture sets the selection, edit_layers takes a "
      + "list of layer operations; each is one step the user can undo, and answers with the state it left. Saving is the user's.";

    /// <summary>What the assistant can do here: <see cref="ArtistTools"/>.</summary>
    public IReadOnlyList<IClientTool> GetClientTools() =>
        [.. _canvasTools.All(), .. _tools.All(), .. _noteTools.All(), .. _colourTools.All(), .. _depthTools.All(), .. _savingTools.All()];

    /// <summary>A re-open that names a tool opens the editor on it, while a picture is being edited.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (ArtistTabRegistration.ParseTool(pageParams.GetValueOrDefault("tool")) is { } tool && IsEditing)
            Editor.Tool = tool;
    }

    private bool _disposed;

    public void Dispose()
    {
        _disposed = true;
        // A batch whose choice waits keeps the one chosen, as saving does: the canvas's preview is laid now, a folder's picture written
        // as it can be; a batch with nothing to choose yet goes, its drafts with it.
        Pictures.KeepPreviewed();
        if (Batch is { } batch)
        {
            if (batch.AwaitsChoice) _ = batch.KeepChosenAsync();
            else batch.DiscardCommand.Execute(null);
        }
        Cutter.Close();
        Edits.Dispose();
        CloseDocument();
        _documentSave.Dispose();
        _cts.Cancel();
        Stage.Show(null);
        _session?.Dispose();
        _session = null;
        Stage.Dispose();
        Start.Dispose();
        Pictures.Dispose();
        _cts.Dispose();
    }

    // ── How it was made ──────────────────────────────────────────────────────

    /// <summary>How the picture shown was made, as its file says; null where it says nothing, or while it is read.</summary>
    private MadeWith? _pictureRecord;

    /// <summary>Made with: how the picture shown — a canvas's active layer — was made.</summary>
    public PictureMadeWith Made { get; }

    /// <summary>Reads how the picture at <paramref name="path"/> was made, for Made with and the layer it becomes.</summary>
    private async Task ReadRecordAsync(string path)
    {
        var made = await PictureMadeRecord.ReadAsync(_editing.FileSystem, path);
        if (!string.Equals(CurrentPath, path, StringComparison.OrdinalIgnoreCase)) return;
        _pictureRecord = made;
        FollowRecord();
    }

    /// <summary>Made with follows a canvas's active layer, or the picture shown.</summary>
    private void FollowRecord() => Made.Record = CurrentDocument is { } document ? document.Picture.Active?.Made : _pictureRecord;

    /// <summary>
    /// The form that makes a picture of <paramref name="made"/>'s kind, set up as it says: Gen Image for a drawn picture — here on
    /// the start screen, else in a new tab's — Generate layer for a canvas's layer, the AI edit it was for an edit. With
    /// <paramref name="batch"/> — More like this — set up for as many variations as the model draws at once, from new seeds, and a
    /// canvas's layers drawn at once.
    /// </summary>
    internal void Recall(MadeWith made, bool batch = false)
    {
        if (batch) made = made with { Seed = null };
        switch (made.Kind)
        {
            case MakingKind.Layer when CurrentDocument is not null:
                Pictures.Recall(made, batch);
                break;
            case MakingKind.Drawn or MakingKind.Layer when IsStarting:
                Start.Recall(made, batch);
                break;
            case MakingKind.Drawn or MakingKind.Layer:
                var asked = new Dictionary<string, string> { ["recall"] = PictureMadeRecord.Encode(made) };
                if (batch) asked[ArtistTabRegistration.MoreParameter] = "1";
                _shell?.OpenTab(ArtistTabRegistration.StaticPageKind, asked);
                break;
            default:
                Edits.Recall(made, batch);
                break;
        }
    }

    /// <summary>Made with, Recall or More like this, asked from the layers' menu for the active layer.</summary>
    private void OnLayerRecordAsked(MadeWithAsk ask)
    {
        if (CurrentDocument?.Picture.Active?.Made is not { } made) return;
        if (ask == MadeWithAsk.Show) Made.IsOpen = true;
        else Recall(made, batch: ask == MadeWithAsk.MoreLikeThis);
    }

    /// <summary>
    /// A layered picture's change not yet written — it is written a moment after the last — a batch of variations whose choice is not
    /// made yet, or a photo's edits that last only as long as the page (<see cref="PictureStage.SessionOnlyNotice"/>): a photo's other
    /// edits are kept beside it as they are made.
    /// </summary>
    public bool HoldsUnsavedEdits => _documentSave.IsRunning || Pictures.AwaitsChoice || Batch?.AwaitsChoice == true
                                     || (CurrentDocument is null && Stage.IsEdited && Stage.HasSessionOnlyNotice);

    /// <summary>
    /// Keeps the variation chosen in each batch that waits, and writes a layered picture's waiting change now. A photo's edits that last
    /// only as long as the page are not saved here: where they cannot be kept beside it the photo is not this page's to replace, so
    /// they stay unsaved — the user saves a copy from the page.
    /// </summary>
    public async Task<bool> SaveEditsAsync(CancellationToken ct)
    {
        if (Batch is { AwaitsChoice: true } batch) await batch.KeepChosenAsync();
        await Pictures.KeepChosenAsync();
        // A change made while the file is written — an edit, a layer tool finishing — waits for the next save: written too.
        var saved = true;
        while (saved && _documentSave.IsRunning)
        {
            _documentSave.Stop();
            saved = await SaveDocumentAsync();
        }
        return saved && !HoldsUnsavedEdits;
    }
}
