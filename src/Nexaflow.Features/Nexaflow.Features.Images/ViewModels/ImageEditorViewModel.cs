using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Erasing;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Editing.Selection;
using Nexaflow.Features.Images.Services;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// Edit mode: the tool panels' state over the photo the viewer is showing. Every change is a new recipe committed to
/// that photo's history — a slider drag, a crop drag or a pen stroke as one step — so undo, redo, the sidecar and the
/// preview all follow from the history and nothing here keeps a copy of the edits.
/// </summary>
/// <remarks>
/// Pointer input arrives from the canvas already mapped: crop handles in the canvas's layout coordinates (where
/// the frame is drawn and its aspect read), markup in source pixels (where annotations live).
/// </remarks>
public partial class ImageEditorViewModel : ObservableObject
{
    /// <summary>Line weight and text size are given relative to the picture, so the same setting reads the same on any photo.</summary>
    private const double WeightUnit = 1.0 / 800, TextUnit = 1.0 / 100;

    /// <summary>A drawn arrow or box shorter than this, in source pixels, was a click and is dropped.</summary>
    private const double MinShape = 4;

    private readonly ArtistViewModel _viewer;
    private readonly IShellServices _shell;
    private readonly ImageEditingServices _services;

    private readonly PhotoRestorer _restorer;
    private readonly BackgroundRemover _remover;
    private readonly PhotoEraser _eraser;

    private CropRect? _straightenBase;
    private bool _straightenGesture;

    /// <summary>The geometry when the crop tool was opened — what Esc goes back to.</summary>
    private RecipeGeometry? _cropSessionStart;

    // An open crop drag.
    private CropHandle _cropHandle;
    private CropRect _cropStart;
    private SKRect _cropStartShown;
    private SKPoint _cropFrom;

    // The resize panel's way of giving a size, while the recipe has no resize to say.
    private bool _preferPixels;

    // An open markup gesture.
    private Guid? _drawing;
    private SKPoint _markupFrom;
    private bool _moving;

    /// <summary>The cut-out tool: a thing in the photo picked out and copied or saved cut out of its background.</summary>
    public PictureCutter Cutter { get; }

    /// <summary>The photo's background is removed: only what was selected is kept, the rest transparent.</summary>
    public bool RemovesBackground => Recipe.CutOut is not null;

    /// <summary>The selection drawn by hand — marquee, lasso and refinements — over what the cut-out tool picks: the one
    /// selection Cut out and Erase both take.</summary>
    public RegionMarking RegionMarks { get; }

    /// <summary>What is selected as a recipe's cut-out: what the cut-out tool picked and the region drawn over it; null where
    /// neither is.</summary>
    internal RecipeCutOut? MarkedCutOut => MarkedRegion is { } region ? (Cutter.PickedCutOut ?? new RecipeCutOut()) with { Region = region } : Cutter.PickedCutOut;

    /// <summary>
    /// The selection drawn by hand as the recipe of the picture the tools work on keeps it: the photo editor's region; in a
    /// layered picture, the canvas's selection carried onto the active picture layer's pixels as coverage — joining what is
    /// picked there, or alone.
    /// </summary>
    private RecipeRegion? MarkedRegion => _viewer.CurrentDocument is { } document ? CarriedRegion(document) : RegionMarks.Region;

    // The canvas's selection last carried onto a picture layer, kept while neither changes: carrying it is a full-size resample.
    private (TiledCoverage Selection, PictureLayer Layer, bool Picks, RecipeRegion? Region)? _carried;

    private RecipeRegion? CarriedRegion(LayeredSession document)
    {
        var picture = document.Picture;
        if (picture.Selection.IsEmpty || picture.Active is not PictureLayer layer || document.RenderingOf(layer.Id)?.Proxy is not { } proxy) return null;
        bool picks = Cutter.PickedCutOut is not null;
        if (_carried is { } carried && ReferenceEquals(carried.Selection, picture.Selection) && ReferenceEquals(carried.Layer, layer) && carried.Picks == picks)
            return carried.Region;
        var source = proxy.SourceSize;
        RecipeRegion? region = null;
        if (LayeredSession.SourceToCanvas(layer, source).TryInvert(out var toSource))
        {
            var coverage = CoverageMapping.Map(picture.Selection, toSource, (int)Math.Round(source.Width), (int)Math.Round(source.Height));
            region = new RecipeRegion { Steps = [new RegionCoverage { Coverage = coverage, Mode = picks ? RegionMode.Add : RegionMode.Replace }] };
        }
        _carried = (picture.Selection, layer, picks, region);
        return region;
    }

    /// <summary>The active layer of a layered picture, where it is a pixel layer the tools may edit; null otherwise.</summary>
    private PixelLayer? ActivePixels => _viewer.CurrentDocument?.Picture.Active as PixelLayer is { Locked: false } layer ? layer : null;

    /// <summary>How the Cut out tool marks what to keep; another way lets go of an outline half drawn.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DrawsMarquee), nameof(DrawsLasso), nameof(DrawsShapes), nameof(PicksByModel))]
    [NotifyPropertyChangedFor(nameof(SelectsByColour), nameof(SelectsByDistance), nameof(ShowsRegionMode))]
    private CutOutMarkWay _cutOutWay = CutOutMarkWay.Pick;

    partial void OnCutOutWayChanged(CutOutMarkWay value)
    {
        RegionMarks.CancelDraft();
        OnPropertyChanged(nameof(SelectBy));
        WantModels(_viewer.IsEditing);
    }

    /// <summary>How Select picks, as one of its buttons: by picture selection, a shape drawn by hand, or a colour clicked.</summary>
    public SelectionWay SelectBy
    {
        get => CutOutWay switch
        {
            CutOutMarkWay.Marquee => DrawnBy(marquee: true),
            CutOutMarkWay.Lasso   => DrawnBy(marquee: false),
            CutOutMarkWay.Colour   => SelectionWay.Colour,
            CutOutMarkWay.Distance => SelectionWay.Distance,
            _                      => SelectionWay.Pick,
        };
        set
        {
            if (value == SelectionWay.Brush) return;   // Select brushes nothing
            DrawWith(value);
            CutOutWay = value switch
            {
                SelectionWay.Rectangle or SelectionWay.Ellipse => CutOutMarkWay.Marquee,
                SelectionWay.Lasso or SelectionWay.Polygon     => CutOutMarkWay.Lasso,
                SelectionWay.Colour                            => CutOutMarkWay.Colour,
                SelectionWay.Distance                          => CutOutMarkWay.Distance,
                _                                              => CutOutMarkWay.Pick,
            };
        }
    }

    /// <summary>The shape the marquee or the lasso draws now, as the button that stands for it.</summary>
    private SelectionWay DrawnBy(bool marquee) => marquee
        ? RegionMarks.Marquee == MarqueeShape.Ellipse ? SelectionWay.Ellipse : SelectionWay.Rectangle
        : RegionMarks.Lasso == LassoShape.Polygon ? SelectionWay.Polygon : SelectionWay.Lasso;

    /// <summary>Has the marquee or the lasso draw the shape <paramref name="way"/> stands for; nothing for a way that draws none.</summary>
    private void DrawWith(SelectionWay way)
    {
        if (way is SelectionWay.Rectangle or SelectionWay.Ellipse) RegionMarks.Marquee = way == SelectionWay.Ellipse ? MarqueeShape.Ellipse : MarqueeShape.Rectangle;
        else if (way is SelectionWay.Lasso or SelectionWay.Polygon) RegionMarks.Lasso = way == SelectionWay.Polygon ? LassoShape.Polygon : LassoShape.Freehand;
    }

    /// <summary>The open tool draws on the photo with the marquee.</summary>
    public bool DrawsMarquee => IsSelectTool && CutOutWay == CutOutMarkWay.Marquee;

    /// <summary>The open tool draws on the photo with the lasso.</summary>
    public bool DrawsLasso => IsSelectTool && CutOutWay == CutOutMarkWay.Lasso;

    /// <summary>The open tool picks things out of the photo by picture selection.</summary>
    public bool PicksByModel => IsSelectTool && CutOutWay == CutOutMarkWay.Pick;

    /// <summary>The open tool draws on the photo with the marquee or the lasso.</summary>
    public bool DrawsShapes => DrawsMarquee || DrawsLasso;

    /// <summary>The open tool selects what is near the colour clicked.</summary>
    public bool SelectsByColour => IsSelectTool && CutOutWay == CutOutMarkWay.Colour;

    /// <summary>The open tool selects what lies within a span of distance, by the photo's scene depth.</summary>
    public bool SelectsByDistance => IsSelectTool && CutOutWay == CutOutMarkWay.Distance;

    /// <summary>The open tool's way of selecting meets what is selected as a mode says: a shape drawn, a colour clicked, or a span
    /// of distance chosen.</summary>
    public bool ShowsRegionMode => DrawsShapes || SelectsByColour || SelectsByDistance;

    /// <summary>Selecting by distance was chosen: the strip shows the picture's depths, and with nothing selected yet the span is
    /// selected at once, so something happens without a further press.</summary>
    public async Task ShowDistancesAsync()
    {
        await RegionMarks.ShowDistancesAsync();
        if (SelectsByDistance && !RegionMarks.HasSelection) await RegionMarks.SelectDistanceAsync(RegionMarks.Mode);
    }

    /// <summary>The picture is a layered one: a colour clicked may be read from what shows or from the active layer alone.</summary>
    public bool EditsLayeredPicture => _viewer.IsLayered;

    /// <summary>The marquee (M): taken up — or, held already, turned from one shape to the other.</summary>
    public void ChooseMarquee()
    {
        if (DrawsMarquee) RegionMarks.Marquee = RegionMarks.Marquee == MarqueeShape.Rectangle ? MarqueeShape.Ellipse : MarqueeShape.Rectangle;
        else SelectWith(CutOutMarkWay.Marquee);
    }

    /// <summary>The lasso (L): taken up — or, held already, turned from freehand to polygon and back.</summary>
    public void ChooseLasso()
    {
        if (DrawsLasso) RegionMarks.Lasso = RegionMarks.Lasso == LassoShape.Freehand ? LassoShape.Polygon : LassoShape.Freehand;
        else SelectWith(CutOutMarkWay.Lasso);
    }

    /// <summary>Selecting by colour (W) taken up.</summary>
    public void ChooseColour() => SelectWith(CutOutMarkWay.Colour);

    // Only the Select tool makes a selection: a way of selecting taken up from any other tool opens it, on that way.
    private void SelectWith(CutOutMarkWay way)
    {
        Tool = EditTool.Select;
        CutOutWay = way;
    }

    /// <summary>Whether the open tool makes the selection: only Select does. Every other tool shows it and acts on it.</summary>
    public bool TakesSelection => IsSelectTool;

    /// <summary>Keeps only what is selected — what the cut-out tool has picked and the region drawn over it — in the photo or
    /// picture layer itself, an edit like any other, undone or put back by Keep background; the mask is made at full size in the
    /// background and kept. On a pixel layer, what lies outside the selection is deleted.</summary>
    [RelayCommand(CanExecute = nameof(CanRemoveBackground))]
    private void RemoveBackground()
    {
        if (_viewer.CurrentDocument is { } document && ActivePixels is { } pixels)
        {
            document.Commit(p => p.WithLayer(pixels.Id, l => ((PixelLayer)l) with { Pixels = ((PixelLayer)l).Pixels.KeptWhere(p.Selection) }));
            return;
        }
        if (MarkedCutOut is { } cutOut) Commit(r => r with { CutOut = cutOut });
    }

    private bool CanRemoveBackground() => ActivePixels is not null ? _viewer.CurrentDocument!.Picture.Selection.IsEmpty == false
                                          : !Cutter.IsWorking && MarkedCutOut is { } cutOut && cutOut != Recipe.CutOut;

    /// <summary>What is selected copied cut out of the photo: transparent round it, as selected as each pixel is, cropped to it.</summary>
    [RelayCommand(CanExecute = nameof(CanKeepCutOut))]
    private async Task CopyCutOut()
    {
        try
        {
            if (await Cutter.CutOutAsync(MarkedRegion, CancellationToken.None) is { } png)
            {
                if (await _shell.Clipboard.WriteAsync(ComposedPayload.OfImage(png))) _shell.ShowNotification(Str.Get("Images.CutOut.Copied"));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or System.Runtime.InteropServices.ExternalException)
        {
            _shell?.ShowError(Str.Format("Images.CutOut.Failed", ex.Message));
        }
    }

    /// <summary>What is selected saved cut out of the photo, as a PNG where the reader chooses — beside the photo to start with.</summary>
    [RelayCommand(CanExecute = nameof(CanKeepCutOut))]
    private async Task SaveCutOut()
    {
        if (_shell is null || Session?.Path is not { } photo) return;
        var suggested = Path.GetFileNameWithoutExtension(photo) + Str.Get("Images.CutOut.FileSuffix") + ".png";
        var folder = ImageEditingServices.IsFileBacked(photo) ? Path.GetDirectoryName(photo) : null;
        var destination = await _shell.PickSaveFileAsync(suggested, [".png"], folder);
        if (destination is null) return;
        try
        {
            if (await Cutter.CutOutAsync(MarkedRegion, CancellationToken.None) is not { } png) return;
            await _services.FileSystem.WriteAllBytesAsync(Path.ChangeExtension(destination, ".png"), png);
            _shell.ShowNotification(Str.Format("Images.CutOut.SavedFormat", Path.GetFileName(destination)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _shell.ShowError(Str.Format("Images.CutOut.Failed", ex.Message));
        }
    }

    private bool CanKeepCutOut() => HoldsSelection;

    /// <summary>Whether something is selected, on a photo or a layered picture, and picked in full.</summary>
    internal bool HoldsSelection => !Cutter.IsWorking && RegionMarks.HasSelection;

    /// <summary>Puts the photo's background back.</summary>
    [RelayCommand(CanExecute = nameof(RemovesBackground))]
    private void KeepBackground() => Commit(r => r with { CutOut = null });

    // ── With what is selected: moved, made a layer, or erased ─────────────────

    /// <summary>Move it: what is selected lifted off its layer to float where Move drags it — a photo made a layered picture first,
    /// what was selected on it carried over — and Move taken up.</summary>
    [RelayCommand(CanExecute = nameof(CanKeepCutOut))]
    private Task MoveSelection() => LiftSelectionAsync(cut: true);

    /// <summary>New layer: what is selected copied into a layer of its own above its layer, which is left whole — a photo made a
    /// layered picture first, what was selected on it carried over.</summary>
    [RelayCommand(CanExecute = nameof(CanKeepCutOut))]
    private Task LayerFromSelection() => LiftSelectionAsync(cut: false);

    /// <summary>The picture as a layered one: open already, as it is; a photo, made one with what is picked and drawn on it selected on
    /// its canvas. Null where no photo is ready.</summary>
    internal Task<LayeredSession?> LayeredKeepingSelectionAsync()
        => _viewer.LayeredKeepingSelectionAsync(_viewer.CurrentDocument is null ? MarkedCutOut : null, CancellationToken.None);

    private async Task LiftSelectionAsync(bool cut)
    {
        try
        {
            if (await LayeredKeepingSelectionAsync() is null) return;
            if (!await _viewer.Arranging.LiftSelectionAsync(cut, floats: cut))
            {
                _shell?.ShowNotification(Str.Get("Images.Select.NothingToLift"));
                return;
            }
            if (cut) Tool = EditTool.Move;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException)
        {
            _shell?.ShowError(Str.Format("Images.Select.LiftFailedFormat", ex.Message));
        }
    }

    /// <summary>Erase it: Retouch, on what is selected — the fill to choose, then Erase.</summary>
    [RelayCommand(CanExecute = nameof(CanKeepCutOut))]
    private void EraseSelection() => Tool = EditTool.Retouch;

    /// <summary>The Erase tool's marks: brush strokes, the fill, where the healing brush copies from.</summary>
    public EraseMarking EraseMarks { get; }

    /// <summary>Erases what is marked — what the cut-out tool has picked, the region drawn over it, and the strokes — as one
    /// step of the recipe, undone like any other; on a pixel layer, the selection and the strokes filled straight into its pixels.
    /// The marks go once it is.</summary>
    [RelayCommand(CanExecute = nameof(CanErase))]
    private async Task Erase()
    {
        if (_viewer.CurrentDocument is { } document && ActivePixels is { } pixels)
        {
            await ErasePixelsAsync(document, pixels);
            return;
        }
        if (EraseMarks.Step(Cutter.PickedCutOut, MarkedRegion) is not { } step) return;
        Commit(r => r with { Erasures = r.Erasures.Add(step) });
        ClearMarks();
    }

    /// <summary>A pixel layer erased where the selection and the strokes mark it — off the UI thread — as one step of the picture.</summary>
    private async Task ErasePixelsAsync(LayeredSession document, PixelLayer layer)
    {
        var picture = document.Picture;
        if (PixelEraseMask(picture) is not { } mask) return;
        IsErasingPixels = true;
        try
        {
            var erased = await LayerErasing.EraseAsync(layer.Pixels, mask, picture.Width, picture.Height, EraseMarks.Fill, EraseMarks.HealOffset,
                                                       _eraser.Erasing, null, CancellationToken.None);
            if (!ReferenceEquals(document.Picture, picture)) return;   // edited meanwhile: the result is of a picture gone
            document.Commit(p => p.WithLayer(layer.Id, l => ((PixelLayer)l) with { Pixels = erased }));
            ClearMarks();
        }
        catch (InvalidOperationException ex)
        {
            _shell?.ShowError(Str.Format("Images.Erase.Failed", ex.Message));
        }
        finally
        {
            IsErasingPixels = false;
        }
    }

    /// <summary>What erasing a pixel layer erases: the selection, half selected or more, and the strokes over the canvas; null where
    /// nothing is marked.</summary>
    private byte[]? PixelEraseMask(LayeredPicture picture)
    {
        var mask = picture.Selection.IsEmpty ? new byte[picture.Width * picture.Height] : picture.Selection.ToBytes();
        for (int i = 0; i < mask.Length; i++) mask[i] = mask[i] >= 128 ? (byte)255 : (byte)0;
        if (EraseMarks.Strokes.Count > 0) EraseMasks.Paint(mask, picture.Width, picture.Height, EraseMarks.Strokes);
        return Array.IndexOf(mask, (byte)255) >= 0 ? mask : null;
    }

    /// <summary>A pixel layer is being erased.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EraseCommand))]
    private bool _isErasingPixels;

    private bool CanErase() => ActivePixels is not null
        ? !IsErasingPixels && (_viewer.CurrentDocument!.Picture.Selection.IsEmpty == false || EraseMarks.Strokes.Any(s => s.Marks && !s.Points.IsEmpty))
        : !Cutter.IsWorking && EraseMarks.Step(Cutter.PickedCutOut, MarkedRegion) is not null;

    /// <summary>Lets everything marked go: the strokes, where the healing brush copies from, what is picked and what is drawn.</summary>
    [RelayCommand]
    private void ClearMarks()
    {
        EraseMarks.Clear();
        RegionMarks.Clear();
        Cutter.ClearCommand.Execute(null);
    }

    // ── Models the tools wait for ─────────────────────────────────────────

    /// <summary>AI picture editing's models — every set below — as the banner offers them: one download, one size, one progress.</summary>
    public PictureModels Models { get; }

    /// <summary>The banner offers <see cref="Models"/>: an open panel waits on some of them, and nothing else on screen offers them.</summary>
    public bool ShowsModelsOffer => PickingModels.ShowsOffer || ErasingModels.ShowsOffer || RestoringModels.ShowsOffer || DepthModels.ShowsOffer;

    /// <summary>Picture selection: what Cut out, and picking what to retouch, need.</summary>
    public ModelsGate PickingModels { get; }

    /// <summary>Picture erasing: what AI fill needs.</summary>
    public ModelsGate ErasingModels { get; }

    /// <summary>The picture tools: what AI enhance and AI upscale need.</summary>
    public ModelsGate RestoringModels { get; }

    /// <summary>Scene depth: what lens blur, haze and selecting by distance need.</summary>
    public ModelsGate DepthModels { get; }

    /// <summary>The models the open panel needs are offered over the picture while they are not here.</summary>
    private void WantModels(bool editing)
    {
        PickingModels.IsWanted   = editing && Tool == EditTool.Select;
        ErasingModels.IsWanted   = editing && Tool == EditTool.Retouch;
        RestoringModels.IsWanted = editing && Tool is EditTool.Adjust or EditTool.Resize;
        DepthModels.IsWanted     = editing && (Tool == EditTool.Adjust || SelectsByDistance);
    }

    /// <summary>Select and Retouch work only with what is here: picking waits for picture selection, selecting by distance for
    /// scene depth, and AI fill for picture erasing, so each gives way — to the marquee and content-aware fill — until they are.</summary>
    private void SettleRetouchChoices()
    {
        if (CutOutWay == CutOutMarkWay.Pick && !PickingModels.IsReady) CutOutWay = CutOutMarkWay.Marquee;
        if (EraseMarks.Fill == EraseFill.Ai && !ErasingModels.IsReady) EraseMarks.Fill = EraseFill.ContentAware;
        if (CutOutWay == CutOutMarkWay.Distance && !DepthModels.IsReady) CutOutWay = CutOutMarkWay.Marquee;
    }

    internal ImageEditorViewModel(ArtistViewModel viewer, IShellServices shell, ImageEditingServices services, PhotoRestorer restorer, BackgroundRemover remover,
                                  PictureCutter cutter, PhotoEraser eraser, PictureModels models, ModelsGate picking, ModelsGate erasing, ModelsGate restoring,
                                  ModelsGate depth)
    {
        DepthModels     = depth;
        _viewer   = viewer;
        Models    = models;
        Cutter    = cutter;
        _shell    = shell;
        _services = services;
        _restorer = restorer;
        _remover  = remover;
        _eraser   = eraser;
        PickingModels   = picking;
        ErasingModels   = erasing;
        RestoringModels = restoring;
        EraseMarks = new EraseMarking(erasing.IsReady);
        RegionMarks = new RegionMarking(cutter, () => Source, services.ReadUprightAsync,
                                        services.SceneDepth is { } sceneDepth ? (photo, ct) => services.SceneDepths.PlaneAsync(services, photo, sceneDepth, ct) : null);
        // A restoration, a cut-out mask or an erased photo arriving lets the photo be saved.
        restorer.Made += ToolMade;
        remover.Made  += ToolMade;
        eraser.Made   += ToolMade;
        viewer.Stage.SceneDepth.Made += ToolMade;
        // What is picked and drawn is what Remove background keeps and what is copied, and part of what Erase erases.
        cutter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PictureCutter.Shown) or nameof(PictureCutter.IsWorking)) SelectionMoved();
        };
        RegionMarks.PropertyChanged += (_, e) =>
        {
            // A shape chosen by its key (M, L) is a way of selecting chosen: the buttons follow it.
            if (e.PropertyName is nameof(RegionMarking.Marquee) or nameof(RegionMarking.Lasso)) OnPropertyChanged(nameof(SelectBy));
            if (e.PropertyName is nameof(RegionMarking.Region) or nameof(RegionMarking.Shown)) SelectionMoved();
            // Selecting by distance, the span's first move selects it, as the mode says; later moves select it again.
            if (e.PropertyName is nameof(RegionMarking.DistanceNear) or nameof(RegionMarking.DistanceFar) or nameof(RegionMarking.DistanceSoftness)
                && SelectsByDistance && !RegionMarks.HoldsSpan)
                _ = RegionMarks.SelectDistanceAsync(RegionMarks.Mode);
        };
        EraseMarks.PropertyChanged += (_, _) => EraseCommand.NotifyCanExecuteChanged();
        // The banner offers the models while any open panel waits on some of them.
        depth.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModelsGate.IsReady)) SettleRetouchChoices(); };
        foreach (var gate in new[] { picking, erasing, restoring, depth })
            gate.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModelsGate.ShowsOffer)) OnPropertyChanged(nameof(ShowsModelsOffer)); };
        // Models arriving, or going, change what the controls that need them allow.
        picking.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ModelsGate.IsReady)) return;
            SettleRetouchChoices();
            RegionMarks.PickingChanged();
        };
        erasing.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModelsGate.IsReady)) SettleRetouchChoices(); };
        restoring.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ModelsGate.IsReady)) return;
            OnPropertyChanged(nameof(CanToggleAiEnhance));
            OnPropertyChanged(nameof(UpscaleTwiceOffered));
            OnPropertyChanged(nameof(UpscaleFourTimesOffered));
        };
        SettleRetouchChoices();
    }

    private void ToolMade()
    {
        SaveCommand.NotifyCanExecuteChanged();
        SaveCopyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>What is selected moved: what takes it may be offered or not.</summary>
    private void SelectionMoved()
    {
        RemoveBackgroundCommand.NotifyCanExecuteChanged();
        EraseCommand.NotifyCanExecuteChanged();
        CopyCutOutCommand.NotifyCanExecuteChanged();
        SaveCutOutCommand.NotifyCanExecuteChanged();
        MoveSelectionCommand.NotifyCanExecuteChanged();
        LayerFromSelectionCommand.NotifyCanExecuteChanged();
        EraseSelectionCommand.NotifyCanExecuteChanged();
        HeldSelectionChanged?.Invoke();
    }

    /// <summary>What is selected moved, so what else takes it — Generate fill — may be offered or not.</summary>
    internal event Action? HeldSelectionChanged;

    private ImageEditSession? Session => _viewer.CurrentSession;
    /// <summary>The picture the tools work on: the photo, or the active picture layer of a layered picture.</summary>
    private IRecipeEditing? Target => _viewer.EditTarget;

    /// <summary>The annotations the Markup tool works on: the photo's or a picture layer's, or a markup layer's own.</summary>
    private IMarkupEditing? Notes => _viewer.MarkupTarget;

    private ImmutableArray<MarkupElement> Markup => Notes?.Markup ?? [];
    private ImageRecipe Recipe => Target?.Recipe ?? ImageRecipe.Identity;
    private SKSize? Source => Target?.Rendering.Proxy?.SourceSize;

    // ── Panels ────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCropTool))]
    [NotifyPropertyChangedFor(nameof(IsAdjustTool))]
    [NotifyPropertyChangedFor(nameof(IsRetouchTool))]
    [NotifyPropertyChangedFor(nameof(IsSelectTool))]
    [NotifyPropertyChangedFor(nameof(IsMarkupTool))]
    [NotifyPropertyChangedFor(nameof(IsResizeTool))]
    [NotifyPropertyChangedFor(nameof(IsPaintTool), nameof(IsMoveTool))]
    [NotifyPropertyChangedFor(nameof(Frame))]
    [NotifyPropertyChangedFor(nameof(DrawsMarquee), nameof(DrawsLasso), nameof(DrawsShapes), nameof(PicksByModel), nameof(TakesSelection))]
    [NotifyPropertyChangedFor(nameof(SelectsByColour), nameof(SelectsByDistance), nameof(ShowsRegionMode))]
    private EditTool _tool = EditTool.Crop;

    public bool IsCropTool    => Tool == EditTool.Crop;
    public bool IsAdjustTool  => Tool == EditTool.Adjust;
    public bool IsRetouchTool => Tool == EditTool.Retouch;
    public bool IsSelectTool  => Tool == EditTool.Select;
    public bool IsMarkupTool  => Tool == EditTool.Markup;
    public bool IsResizeTool  => Tool == EditTool.Resize;
    public bool IsPaintTool   => Tool == EditTool.Paint;
    public bool IsMoveTool    => Tool == EditTool.Move;
    /// <summary>What the canvas shows: the uncropped picture while cropping, so the frame can be dragged over all of it — with
    /// room about it while the frame may reach past it.</summary>
    public RenderFrame Frame => !IsCropTool ? RenderFrame.Output : ReachesPastEdge ? RenderFrame.CropReaching : RenderFrame.CropEditing;

    partial void OnToolChanged(EditTool value)
    {
        CancelOpenGestures();
        RegionMarks.CancelDraft();
        IsLevelTool = false;
        if (value != EditTool.Markup) SelectedId = null;
        _cropSessionStart = value == EditTool.Crop ? Recipe.Geometry : null;
        WantModels(_viewer.IsEditing);
        _viewer.RequestRender();
    }

    /// <summary>Held to compare: the photo as it is on disk.</summary>
    [ObservableProperty] private bool _showOriginal;

    partial void OnShowOriginalChanged(bool value) => _viewer.RequestRender();

    /// <summary>Raised when a new text annotation wants its words typed — the view focuses the text box.</summary>
    public event Action? TextEditRequested;

    // ── Lifecycle, driven by the viewer ───────────────────────────────────

    internal void OnEditModeChanged(bool editing)
    {
    WantModels(editing);
        if (editing)
        {
            _cropSessionStart = IsCropTool ? Recipe.Geometry : null;
        Cutter.Follow(Target?.Rendering.Path);
        RegionMarks.Follow(Target?.Rendering.Path);
        return;
        }
        Cutter.Close();   // the photo read for picking is let go with the editor
        RegionMarks.Follow(null);
        EraseMarks.Clear();
        CancelOpenGestures();
        ShowOriginal = false;
        IsLevelTool  = false;
        SelectedId   = null;
        IsSaveOptionsOpen = false;
    }

    internal void OnSessionChanged()
    {
        CancelOpenGestures();
        SelectedId = null;
        EraseMarks.Clear();   // marks are of the photo they were made on
        CropReachesBeyond = false;   // so is a frame reaching past it
    _cropSessionStart = IsCropTool ? Recipe.Geometry : null;
        if (_viewer.IsEditing)
        {
            Cutter.Follow(Target?.Rendering.Path);
            RegionMarks.Follow(Target?.Rendering.Path);   // marks are of the photo they were made on
        }
        OnRecipeChanged();
    }

    /// <summary>The recipe moved — by an edit, undo, redo or another window: every panel re-reads it.</summary>
    internal void OnRecipeChanged()
    {
        if (SelectedId is { } id && !Markup.Any(e => e.Id == id)) SelectedId = null;
        OnPropertyChanged(string.Empty);
        SaveCommand.NotifyCanExecuteChanged();
        SaveCopyCommand.NotifyCanExecuteChanged();
        RemoveBackgroundCommand.NotifyCanExecuteChanged();
        KeepBackgroundCommand.NotifyCanExecuteChanged();
        EraseCommand.NotifyCanExecuteChanged();
    }

    private void CancelOpenGestures()
    {
        EndTextEdit();
        if (Target?.InGesture == true || Notes?.InGesture == true) _viewer.EndEditGesture();
        _cropHandle = CropHandle.None;
        _drawing = null;
        _moving = false;
        _straightenGesture = false;
        _straightenBase = null;
    }

    // ── Gestures ──────────────────────────────────────────────────────────

    /// <summary>A continuous change begins — a slider drag — and lasts as one undo step until <see cref="EndGesture"/>.</summary>
    public void BeginGesture()
    {
        _viewer.BeginEditGesture();
        _straightenGesture = true;
        _straightenBase = Recipe.Geometry.Crop;
    }

    public void EndGesture()
    {
        _straightenGesture = false;
        _straightenBase = null;
        _viewer.EndEditGesture();
    }

    private void Commit(Func<ImageRecipe, ImageRecipe> change) => _viewer.Edit(change);

    // ── Crop, rotate and straighten ───────────────────────────────────────


    public AspectPreset Aspect
    {
        get => Recipe.Geometry.Aspect;
        set => ShapeCrop(Recipe.Geometry with { Aspect = value });
    }

    /// <summary>A non-square preset held upright rather than across.</summary>
    public bool AspectPortrait
    {
        get => Recipe.Geometry.AspectPortrait;
        set => ShapeCrop(Recipe.Geometry with { AspectPortrait = value });
    }

    private void ShapeCrop(RecipeGeometry geometry)
    {
        if (Source is not { } source) return;
        var shaped = geometry.Aspect == AspectPreset.Free ? geometry : geometry with { Crop = CropGeometry.ApplyAspect(geometry, source) };
        Commit(r => r with { Geometry = shaped });
    }

    /// <summary>Fine rotation, −45…45°; the crop shrinks to stay on the picture, and grows back as the angle returns.</summary>
    public double Straighten
    {
        get => Recipe.Geometry.StraightenDegrees;
        set => SetStraighten(Math.Round(value, 1));
    }

    private void SetStraighten(double degrees)
    {
        if (Source is not { } source) return;
        degrees = Math.Clamp(degrees, -RecipeGeometry.MaxStraightenDegrees, RecipeGeometry.MaxStraightenDegrees);
        // Within a drag the crop is refitted from where it began, so passing through a steep angle and back does not
        // leave it shrunk.
        var basis = _straightenGesture ? _straightenBase : Recipe.Geometry.Crop;
        var crop = basis is { } c ? CropGeometry.FitInside(source, degrees, c) : (CropRect?)null;
        Commit(r => r with { Geometry = r.Geometry with { StraightenDegrees = degrees, Crop = crop } });
    }

    /// <summary>The level tool is armed: the next drag on the canvas is a line to straighten against.</summary>
    [ObservableProperty] private bool _isLevelTool;

    /// <summary>Straightens so the line <paramref name="from"/>→<paramref name="to"/>, drawn on the canvas, is level or plumb.</summary>
    public void Level(SKPoint from, SKPoint to)
    {
        if (SKPoint.Distance(from, to) < 4) return;
        _straightenGesture = false;
        SetStraighten(CropGeometry.LevelAngle(Recipe.Geometry, from, to));
        IsLevelTool = false;
    }

    /// <summary>Back to the whole, unstraightened picture; turns and flips stay.</summary>
    [RelayCommand]
    private void ResetCrop() => Commit(r => r with { Geometry = r.Geometry with { Crop = null, StraightenDegrees = 0 } });

    /// <summary>
    /// Generate the new area: the crop frame may be dragged past a photo's edges, onto room shown about it, and what it reaches
    /// beyond the picture is generated by the workspace's Image Editing model (<see cref="PictureEdits.GenerateExpansionCommand"/>).
    /// Off, the frame stops at the picture's edge. A layered picture's canvas grows with its Canvas size instead.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Frame), nameof(ShownCrop), nameof(NewArea))]
    private bool _cropReachesBeyond;

    partial void OnCropReachesBeyondChanged(bool value)
    {
        _reach = null;
        _viewer.RequestRender();
    }

    /// <summary>Whether the crop frame may be dragged past the picture now: switched on, on a photo.</summary>
    private bool ReachesPastEdge => CropReachesBeyond && !_viewer.IsLayered;

    /// <summary>The frame reaching past the picture, in the straightened frame, and the geometry it was dragged on — which it
    /// holds for only while that geometry is the recipe's, so a turn, a reset or an undo lets it go.</summary>
    private (RecipeGeometry Geometry, CropRect Frame)? _reach;

    /// <summary>The frame reaching past the picture while the recipe is as it was dragged on; null where the frame lies on the picture.</summary>
    private CropRect? Reached => _reach is { } reach && reach.Geometry == Recipe.Geometry ? reach.Frame : null;

    /// <summary>What the frame reaching past the picture adds on each side, in the finished picture's pixels; null where it adds nothing.</summary>
    public CropReach? NewArea => ReachesPastEdge && Reached is { } frame && Source is { } source
                                 && CropGeometry.Reach(Recipe, source, frame) is { IsEmpty: false } reach ? reach : null;

    /// <summary>The new area generated, or let go: the frame back on the picture.</summary>
    internal void ForgetNewArea()
    {
        _reach = null;
        OnPropertyChanged(nameof(ShownCrop));
        OnPropertyChanged(nameof(NewArea));
    }

    /// <summary>
    /// Esc while cropping: the geometry goes back to how it was when the crop tool was opened, as one undoable step.
    /// False when nothing had changed, so Esc can mean leaving instead.
    /// </summary>
    public bool CancelCrop()
    {
        if (_cropSessionStart is not { } start || start == Recipe.Geometry) return false;
        Commit(r => r with { Geometry = start });
        return true;
    }

    /// <summary>The crop frame on the canvas (layout coordinates) — reaching past the picture where it was dragged so — or null
    /// while there is no picture to crop.</summary>
    public SKRect? ShownCrop => _viewer.Canvas is { Frame: RenderFrame.CropEditing or RenderFrame.CropReaching } canvas && Source is { } source
        ? canvas.StraightenedToCanvas.MapRect(ToRect(Reached ?? CropGeometry.EffectiveCrop(Recipe.Geometry, source)))
        : null;

    /// <summary>The handle under a canvas point.</summary>
    public CropHandle CropHandleAt(SKPoint point, float grab) =>
        ShownCrop is { } shown ? CropDrag.HitTest(shown, point, grab) : CropHandle.None;

    public void BeginCropDrag(CropHandle handle, SKPoint point)
    {
        if (handle == CropHandle.None || ShownCrop is not { } shown || Source is not { } source) return;
        _viewer.BeginEditGesture();
        _cropHandle     = handle;
        _cropStart      = CropGeometry.EffectiveCrop(Recipe.Geometry, source);
        _cropStartShown = shown;
        _cropFrom       = point;
    }

    /// <summary>
    /// Follows the drag on the frame as displayed — where the aspect is read — then maps it back to the straightened
    /// frame and stops it at the picture's edge; reaching past the picture, it stops at the room's, the crop keeping what
    /// lies on the picture and the rest the new area.
    /// </summary>
    public void ContinueCropDrag(SKPoint point)
    {
        if (_cropHandle == CropHandle.None || _viewer.Canvas is not { } canvas || Source is not { } source) return;
        if (!canvas.StraightenedToCanvas.TryInvert(out var toStraightened)) return;

        var aspect = CropGeometry.DisplayAspect(Recipe.Geometry, source);
        var shown = CropDrag.Drag(_cropStartShown, _cropHandle, point - _cropFrom, aspect);
        var desired = FromRect(toStraightened.MapRect(shown));
        double degrees = Recipe.Geometry.StraightenDegrees;
        if (!ReachesPastEdge)
        {
            var crop = CropGeometry.ClampTowards(source, degrees, _cropStart, desired);
            Commit(r => r with { Geometry = r.Geometry with { Crop = crop } });
            return;
        }

        var frame = CropGeometry.ClampWithin(CropGeometry.ReachBounds(source, degrees), FromRect(toStraightened.MapRect(_cropStartShown)), desired);
        var kept = CropGeometry.ReachInside(source, degrees, _cropStart, frame);
        Commit(r => r with { Geometry = r.Geometry with { Crop = kept } });
        _reach = (Recipe.Geometry, frame);
        OnPropertyChanged(nameof(ShownCrop));
        OnPropertyChanged(nameof(NewArea));
    }

    public void EndCropDrag()
    {
        if (_cropHandle == CropHandle.None) return;
        _cropHandle = CropHandle.None;
        _viewer.EndEditGesture();
    }

    // ── Adjust ────────────────────────────────────────────────────────────

    public double Exposure    { get => Recipe.Adjustments.Exposure;    set => Adjust(a => a with { Exposure    = Math.Round(value, 2) }); }
    public double Contrast    { get => Recipe.Adjustments.Contrast;    set => Adjust(a => a with { Contrast    = Math.Round(value) }); }
    public double Highlights  { get => Recipe.Adjustments.Highlights;  set => Adjust(a => a with { Highlights  = Math.Round(value) }); }
    public double Shadows     { get => Recipe.Adjustments.Shadows;     set => Adjust(a => a with { Shadows     = Math.Round(value) }); }
    public double Saturation  { get => Recipe.Adjustments.Saturation;  set => Adjust(a => a with { Saturation  = Math.Round(value) }); }
    public double Temperature { get => Recipe.Adjustments.Temperature; set => Adjust(a => a with { Temperature = Math.Round(value) }); }
    public double Tint        { get => Recipe.Adjustments.Tint;        set => Adjust(a => a with { Tint        = Math.Round(value) }); }

    private void Adjust(Func<RecipeAdjustments, RecipeAdjustments> change) => Commit(r => r with { Adjustments = change(r.Adjustments) });

    // ── AI enhance and upscale ───────────────────────────────────────────

    /// <summary>This machine can restore pictures: the AI controls show only then.</summary>
    public bool CanRestore => _restorer.Available;

    /// <summary>The photo restored by the picture tools — cleaned of softness, noise and JPEG blocks — before every other edit.</summary>
    public bool AiEnhance
    {
        get => Recipe.Restore is not null;
        set => Commit(r => r with { Restore = value ? r.Restore ?? new RecipeRestore() : null });
    }

    /// <summary>AI enhance can be turned on — the picture tools are here — or off, which it always can be.</summary>
    public bool CanToggleAiEnhance => RestoringModels.IsReady || AiEnhance;

    /// <summary>How much of the restoration shows over the photo as it was, 0–100.</summary>
    public double EnhanceStrength
    {
        get => (Recipe.Restore?.Strength ?? 1) * 100;
        set => Restore(x => x with { Strength = Math.Clamp(Math.Round(value) / 100, 0, 1) });
    }

    /// <summary>The faces in the photo remade as it is restored.</summary>
    public bool RepairFaces
    {
        get => Recipe.Restore?.Faces ?? true;
        set => Restore(x => x with { Faces = value });
    }

    /// <summary>AI upscale off: the restoration, if any, keeps the photo's size.</summary>
    public bool UpscaleOff
    {
        get => (Recipe.Restore?.Scale ?? 1) == 1;
        set { if (value && Recipe.Restore is { Scale: > 1 }) Restore(x => x with { Scale = 1 }); }
    }

    /// <summary>AI upscale to twice the size — restoring the photo if it was not.</summary>
    public bool UpscaleTwice
    {
        get => Recipe.Restore?.Scale == 2;
        set { if (value) Restore(x => x with { Scale = 2 }); }
    }

    /// <summary>AI upscale to four times the size.</summary>
    public bool UpscaleFourTimes
    {
        get => Recipe.Restore?.Scale == 4;
        set { if (value) Restore(x => x with { Scale = 4 }); }
    }

    /// <summary>Twice the size is offered where the picture tools are here and the photo restores at it; a very large one does not.</summary>
    public bool UpscaleTwiceOffered => Offered(2);

    public bool UpscaleFourTimesOffered => Offered(4);

    private bool Offered(int scale) => RestoringModels.IsReady && Source is { } s && _restorer.Restores((int)Math.Round(s.Width), (int)Math.Round(s.Height), scale);

    private void Restore(Func<RecipeRestore, RecipeRestore> change) => Commit(r => r with { Restore = change(r.Restore ?? new RecipeRestore()) });

    /// <summary>Reads the picture as cropped — its tone and colour untouched — and sets the sliders from it.</summary>
    [RelayCommand]
    private void AutoEnhance()
    {
        if (Target?.Rendering is not { } session || session.OutputSize(Recipe) is not { } output) return;
        double scale = Math.Min(1, 512.0 / Math.Max(output.Width, output.Height));
        using var picture = session.Snapshot(Recipe, new RenderRequest(RenderFrame.Output, scale, Adjustments: false, Markup: false));
        if (picture is null) return;
        var adjustments = Editing.Rendering.AutoEnhance.Analyse(picture);
        Commit(r => r with { Adjustments = adjustments });
    }

    [RelayCommand]
    private void ResetAdjustments() => Commit(r => r with { Adjustments = RecipeAdjustments.Identity });

    // ── Markup ────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextStyle))]
    private MarkupTool _markupTool = MarkupTool.Select;

    /// <summary>The ink for new annotations, and the selected one's.</summary>
    [ObservableProperty] private ColorSpec _inkColour = ColorSpec.FromSwatch("Red");

    /// <summary>Line weight, relative to the picture (1–20).</summary>
    [ObservableProperty] private double _weight = 4;

    /// <summary>Text size, relative to the picture (1–20).</summary>
    [ObservableProperty] private double _textSize = 5;

    [ObservableProperty] private string _fontFamily = "Segoe UI";

    /// <summary>New boxes are filled with a wash of the ink.</summary>
    [ObservableProperty] private bool _fillBoxes;

    /// <summary>New text sits on a plate, for legibility over a busy picture.</summary>
    [ObservableProperty] private bool _textBacking;

    /// <summary>The selected annotation's id.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Selected))]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(IsTextSelected))]
    [NotifyPropertyChangedFor(nameof(SelectedText))]
    [NotifyPropertyChangedFor(nameof(IsTextStyle))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    private Guid? _selectedId;

    public MarkupElement? Selected => SelectedId is { } id ? Markup.FirstOrDefault(e => e.Id == id) : null;
    public bool HasSelection => Selected is not null;
    public bool IsTextSelected => Selected is MarkupText;

    /// <summary>The font controls apply: text is being placed, or is selected.</summary>
    public bool IsTextStyle => MarkupTool == MarkupTool.Text || IsTextSelected;

    /// <summary>The installed font families, by name, as the markup's renderer finds them.</summary>
    public IReadOnlyList<string> FontFamilies { get; } =
        [.. SKFontManager.Default.FontFamilies.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The selected text annotation's words; typing into it edits the annotation.</summary>
    public string SelectedText
    {
        get => (Selected as MarkupText)?.Text ?? string.Empty;
        set
        {
            if (Selected is not MarkupText text || text.Text == value) return;
            Replace(text with { Text = value });
        }
    }

    partial void OnInkColourChanged(ColorSpec value)
    {
        if (Selected is { } element)
        {
            uint ink = SpecColours.Argb(value);
            Replace(element switch
            {
                MarkupStroke { Style: StrokeStyle.Highlighter } s => s with { Color = HighlighterInk(ink) },
                MarkupBox { Fill: not 0 } b                       => b with { Color = ink, Fill = Wash(ink) },
                _                                                 => element with { Color = ink },
            });
        }
    }

    /// <summary>The colour chosen for markup, as a fill on a layer lays it down.</summary>
    internal SKColor InkSkColour => new(SpecColours.Argb(InkColour));

    partial void OnWeightChanged(double value)
    {
        if (Selected is { } element && element is not MarkupText)
            Replace(element with { StrokeWidth = StrokeFor(element is MarkupStroke { Style: StrokeStyle.Highlighter }) });
    }

    partial void OnTextSizeChanged(double value)
    {
        if (Selected is MarkupText text && LongEdge is { } edge) Replace(text with { FontSize = Math.Max(4, value * TextUnit * edge) });
    }

    partial void OnFontFamilyChanged(string value)
    {
        if (Selected is MarkupText text) Replace(text with { FontFamily = value });
    }

    partial void OnFillBoxesChanged(bool value)
    {
        if (Selected is MarkupBox box) Replace(box with { Fill = value ? Wash(box.Color) : 0 });
    }

    partial void OnTextBackingChanged(bool value)
    {
        if (Selected is MarkupText text) Replace(text with { Backing = value ? BackingFor(text.Color) : 0 });
    }

    /// <summary>
    /// A press on the canvas at <paramref name="at"/> (source pixels): selects, or starts drawing with the current
    /// tool. <paramref name="tolerance"/> is how near a click must be to hit a line, in source pixels.
    /// </summary>
    public void MarkupPress(SKPoint at, float tolerance)
    {
        // Every annotation lives in a markup layer: drawing where none is active makes one, and so does choosing what a photo's
        // recipe annotated, which moves into it. Made as the step what is drawn joins opens, so both come and go together.
        var session = Notes;
        if (session is null && (MarkupTool != MarkupTool.Select || _viewer.HoldsMarkupToLift)) session = _viewer.NotesToMark(openStep: true);
        if (session is null) return;
        EndTextEdit();   // a press elsewhere finishes the text being typed
        _markupFrom = at;

        if (MarkupTool == MarkupTool.Select)
        {
            var hit = Markup.Reverse().FirstOrDefault(e => _services.Markup.HitTest(e, at, tolerance));
            SelectedId = hit?.Id;
            if (hit is null)
            {
                if (session.InGesture) session.EndGesture();
                return;
            }
            PullStyleFrom(hit);
            if (!session.InGesture) session.BeginGesture();
            _moving = true;
            return;
        }

        var point = new MarkupPoint(at.X, at.Y);
        uint ink = SpecColours.Argb(InkColour);
        var created = MarkupAsDrawn(MarkupTool, point, point, ink);

        if (!session.InGesture) session.BeginGesture();
        session.CommitMarkup(m => m.Add(created));
        _drawing = created.Id;
        SelectedId = created.Id;
        if (created is MarkupText) TextEditRequested?.Invoke();   // its gesture ends when the typing does
    }

    /// <summary>
    /// An annotation as the markup tool <paramref name="tool"/> draws one now, from <paramref name="from"/> to <paramref name="to"/> in
    /// <paramref name="ink"/>: the weight, fill, type, size and backing chosen — or, where <paramref name="look"/> says otherwise, its —
    /// in proportion to the notes being marked. What a press with the tool begins, and what the assistant's annotations are made as,
    /// so the two look alike.
    /// </summary>
    internal MarkupElement MarkupAsDrawn(MarkupTool tool, MarkupPoint from, MarkupPoint to, uint ink, string text = "", MarkupLook? look = null)
    {
        double weight = look?.Weight ?? Weight, size = look?.TextSize ?? TextSize;
        string font = look?.FontFamily ?? FontFamily;
        bool fill = look?.FillBoxes ?? FillBoxes, backing = look?.TextBacking ?? TextBacking;
        return tool switch
        {
            MarkupTool.Arrow => new MarkupArrow { From = from, To = to, Color = ink, StrokeWidth = StrokeFor(false, weight) },
            MarkupTool.Box   => new MarkupBox { Corner = from, OppositeCorner = to, Color = ink, StrokeWidth = StrokeFor(false, weight), Fill = fill ? Wash(ink) : 0 },
            MarkupTool.Pen   => new MarkupStroke { Points = [from], Color = ink, StrokeWidth = StrokeFor(false, weight) },
            MarkupTool.Highlighter => new MarkupStroke { Points = [from], Style = StrokeStyle.Highlighter, Color = HighlighterInk(ink), StrokeWidth = StrokeFor(true, weight) },
            _ => new MarkupText
            {
                Anchor = from, Text = text, Color = ink, FontFamily = font, FontSize = Math.Max(4, size * TextUnit * (LongEdge ?? 1000)),
                RotationDegrees = UprightTextRotation(), Backing = backing ? BackingFor(ink) : 0,
            },
        };
    }

    /// <summary>The annotations of the notes the markup tools mark, oldest first.</summary>
    internal IReadOnlyList<MarkupElement> Annotations => Markup;

    /// <summary>Selects the annotation <paramref name="id"/>, as a click on it with Select does — its style read into the panel's
    /// controls, so setting one restyles it; false where there is none.</summary>
    internal bool SelectAnnotation(Guid id)
    {
        if (Markup.FirstOrDefault(e => e.Id == id) is not { } element) return false;
        SelectedId = id;
        PullStyleFrom(element);
        return true;
    }

    /// <summary>The pointer moved with the button down: the new shape grows, the stroke extends, the selection moves.</summary>
    public void MarkupDrag(SKPoint at, float minStep)
    {
        if (_moving && Selected is { } selected)
        {
            var moved = selected.Offset(at.X - _markupFrom.X, at.Y - _markupFrom.Y);
            _markupFrom = at;
            Replace(moved);
            return;
        }
        if (_drawing is not { } id || Markup.FirstOrDefault(e => e.Id == id) is not { } drawing) return;

        var point = new MarkupPoint(at.X, at.Y);
        switch (drawing)
        {
            case MarkupArrow arrow: Replace(arrow with { To = point }); break;
            case MarkupBox box:     Replace(box with { OppositeCorner = point }); break;
            case MarkupStroke stroke:
                var last = stroke.Points[^1];
                if (Math.Abs(last.X - point.X) + Math.Abs(last.Y - point.Y) >= minStep)
                    Replace(stroke with { Points = stroke.Points.Add(point) });
                break;
        }
    }

    /// <summary>The button came up: the gesture is one step — or none, for a shape too small to have been meant.</summary>
    public void MarkupRelease()
    {
        if (Notes is not { } session) return;
        if (_moving)
        {
            _moving = false;
            session.EndGesture();
            return;
        }
        if (_drawing is not { } id) return;
        var drawn = Markup.FirstOrDefault(e => e.Id == id);
        if (drawn is MarkupText) return;   // still being typed
        _drawing = null;

        bool tooSmall = drawn switch
        {
            MarkupArrow a => Distance(a.From, a.To) < MinShape,
            MarkupBox b   => Math.Abs(b.OppositeCorner.X - b.Corner.X) < MinShape || Math.Abs(b.OppositeCorner.Y - b.Corner.Y) < MinShape,
            _             => false,
        };
        if (tooSmall)
        {
            session.CancelGesture();
            SelectedId = null;
        }
        else session.EndGesture();
    }

    /// <summary>Typing into a new text annotation finished: kept as one step, or dropped if nothing was typed.</summary>
    public void EndTextEdit()
    {
        if (Notes is not { } session || _drawing is not { } id) return;
        _drawing = null;
        if (Markup.FirstOrDefault(e => e.Id == id) is MarkupText { Text.Length: 0 })
        {
            session.CancelGesture();
            SelectedId = null;
        }
        else session.EndGesture();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteSelected()
    {
        if (SelectedId is not { } id) return;
        Notes?.CommitMarkup(m => m.RemoveAll(e => e.Id == id));
        SelectedId = null;
    }

    [RelayCommand]
    private void ClearMarkup()
    {
        SelectedId = null;
        Notes?.CommitMarkup(_ => []);
    }

    /// <summary>The selected annotation's outline on the canvas (layout coordinates), for the selection to be drawn around.</summary>
    public SKPoint[]? SelectedOutline => Selected is { } element && _viewer.Canvas is { } canvas
        ? canvas.SourceToCanvas.MapPoints(_services.Markup.Outline(element))
        : null;

    private void Replace(MarkupElement element) =>
        Notes?.CommitMarkup(m => [.. m.Select(e => e.Id == element.Id ? element : e)]);

    /// <summary>Selecting an annotation shows its style, so the next change starts from what it has.</summary>
    private void PullStyleFrom(MarkupElement element)
    {
        var held = SelectedId;
        SelectedId = null;   // read the style without writing it back to the element
        if (LongEdge is { } edge)
        {
            if (element is MarkupText text)
            {
                FontFamily  = text.FontFamily;
                TextSize    = Math.Round(text.FontSize / (TextUnit * edge), 1);
                TextBacking = text.Backing != 0;
            }
            else
            {
                double unit = WeightUnit * edge * (element is MarkupStroke { Style: StrokeStyle.Highlighter } ? 4 : 1);
                Weight = Math.Round(element.StrokeWidth / unit, 1);
            }
        }
        if (element is MarkupBox box) FillBoxes = box.Fill != 0;
        SelectedId = held;
    }

    private double? LongEdge => Notes?.Extent is { } s ? Math.Max(s.Width, s.Height) : null;

    private double StrokeFor(bool highlighter) => StrokeFor(highlighter, Weight);

    private double StrokeFor(bool highlighter, double weight) => Math.Max(1, weight * WeightUnit * (LongEdge ?? 1000) * (highlighter ? 4 : 1));

    // Text reads upright on screen however the markup layer it is written on is turned.
    private double UprightTextRotation() => _viewer.CurrentDocument?.Picture.Active is MarkupLayer notes ? -notes.Placement.RotationDegrees : 0;

    private static uint HighlighterInk(uint ink) => 0x66000000u | (ink & 0x00FFFFFF);
    private static uint Wash(uint ink) => 0x40000000u | (ink & 0x00FFFFFF);

    /// <summary>A plate that the ink reads against: dark under light ink, light under dark.</summary>
    private static uint BackingFor(uint ink)
    {
        double luma = (0.2126 * ((ink >> 16) & 0xFF) + 0.7152 * ((ink >> 8) & 0xFF) + 0.0722 * (ink & 0xFF)) / 255;
        return luma > 0.5 ? 0xB0000000u : 0xD0FFFFFFu;
    }

    private static double Distance(MarkupPoint a, MarkupPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // ── Resize ────────────────────────────────────────────────────────────

    public bool IsResized => Recipe.Resize is not null;

    /// <summary>
    /// Sizes are given as a percentage rather than in pixels. A resize in the recipe says which; until there is one,
    /// it is the panel's own choice, since choosing pixels without changing the size is no edit.
    /// </summary>
    public bool ResizeByPercent
    {
        get => Recipe.Resize?.Mode switch
        {
            ResizeMode.Percent => true,
            ResizeMode.Pixels  => false,
            _                  => !_preferPixels,
        };
        set
        {
            if (value == ResizeByPercent) return;
            _preferPixels = !value;
            // A resize already made is carried over to the other way of giving it, at the same output size.
            if (Recipe.Resize is not null && OutputSize is { } output && CroppedSize is { } cropped)
                SetResize(value
                    ? new RecipeResize { Mode = ResizeMode.Percent, Percent = Math.Round(100.0 * output.Width / cropped.Width) }
                    : new RecipeResize { Mode = ResizeMode.Pixels, Width = output.Width, Height = output.Height, LockAspect = true });
            OnPropertyChanged(nameof(ResizeByPercent));
            OnPropertyChanged(nameof(ResizeByPixels));
        }
    }

    /// <summary>The other side of <see cref="ResizeByPercent"/>, for the pair of choices that select between them.</summary>
    public bool ResizeByPixels
    {
        get => !ResizeByPercent;
        set => ResizeByPercent = !value;
    }

    public double ResizePercent
    {
        get => Recipe.Resize is { Mode: ResizeMode.Percent } r ? r.Percent : 100;
        set => SetResize(new RecipeResize { Mode = ResizeMode.Percent, Percent = Math.Clamp(Math.Round(value), 1, 400) });
    }

    public int ResizeWidth
    {
        get => Recipe.Resize is { Mode: ResizeMode.Pixels } r ? r.Width : OutputSize?.Width ?? 0;
        set => SetPixels(Math.Max(1, value), null);
    }

    public int ResizeHeight
    {
        get => OutputSize?.Height ?? 0;
        set => SetPixels(null, Math.Max(1, value));
    }

    public bool LockAspect
    {
        get => Recipe.Resize?.LockAspect ?? true;
        set => SetResize((Recipe.Resize ?? PixelsAsCropped()) with { LockAspect = value });
    }

    /// <summary>The finished size, as it will be saved.</summary>
    public string OutputSizeText => OutputSize is { } s ? Str.Format("Images.Edit.Resize.OutputFormat", s.Width, s.Height) : string.Empty;

    private SKSizeI? OutputSize => Session?.OutputSize(Recipe);

    /// <summary>The cropped and turned size, before any resize.</summary>
    private SKSizeI? CroppedSize => Session?.OutputSize(Recipe with { Resize = null });

    private RecipeResize PixelsAsCropped() =>
        new() { Mode = ResizeMode.Pixels, Width = CroppedSize?.Width ?? 1, Height = CroppedSize?.Height ?? 1, LockAspect = true };

    private void SetPixels(int? width, int? height)
    {
        if (CroppedSize is not { } cropped) return;
        var current = Recipe.Resize is { Mode: ResizeMode.Pixels } r ? r : PixelsAsCropped();
        double ratio = (double)cropped.Width / cropped.Height;
        var next = current.LockAspect
            ? current with { Width = width ?? (int)Math.Round(height!.Value * ratio) }
            : current with { Width = width ?? current.Width, Height = height ?? current.Height };
        SetResize(next with { Height = next.LockAspect ? (int)Math.Round(next.Width / ratio) : next.Height });
    }

    /// <summary>A resize that changes nothing is no resize.</summary>
    private void SetResize(RecipeResize resize)
    {
        bool unchanged = resize.Mode == ResizeMode.Percent && resize.Percent == 100
                      || resize.Mode == ResizeMode.Pixels && CroppedSize is { } c && resize.Width == c.Width && resize.Height == c.Height && resize.LockAspect;
        Commit(r => r with { Resize = unchanged ? null : resize });
    }

    [RelayCommand]
    private void ResetResize() => Commit(r => r with { Resize = null });

    // ── Export ────────────────────────────────────────────────────────────

    /// <summary>The save options — what a save keeps of the picture's metadata, and the quality it is written at — are showing beside Save.</summary>
    [ObservableProperty] private bool _isSaveOptionsOpen;

    [RelayCommand]
    private void OpenSaveOptions() => IsSaveOptionsOpen = true;

    public bool StripMetadata
    {
        get => Recipe.Export.StripMetadata;
        set => Commit(r => r with { Export = r.Export with { StripMetadata = value } });
    }

    /// <summary>JPEG and WebP quality, 50–100.</summary>
    public int Quality
    {
        get => Recipe.Export.JpegQuality;
        set => Commit(r => r with { Export = r.Export with { JpegQuality = Math.Clamp(value, 50, 100) } });
    }

    private ImageContainer SourceContainer =>
        Session?.Proxy?.Container ?? (Session is { } s ? ImageContainers.FromExtension(s.Path) : ImageContainer.Unknown);

    private SaveCapability Capability =>
        _services.Exporter.Capability(SourceContainer, Session?.Proxy?.IsAnimated == true, SourceContainer);

    /// <summary>The picture can be saved in place (Save), not only copied: a layered picture always — where it is kept — and a
    /// photo whose format can be written and holds the transparency a removed background leaves.</summary>
    public bool CanSaveInPlace => _viewer.IsLayered
                                  || Session is { CanReplace: true, Proxy: not null } && Capability is { CanSaveInPlace: true } capability
                                     && (Recipe.CutOut is null || capability.KeepsTransparency);

    /// <summary>Why Save is unavailable, or what it will not keep; null when there is nothing to say.</summary>
    public string? SaveNote => _viewer.IsLayered ? null : Session switch
    {
        null or { Proxy: null }             => null,
        { IsSourceGone: true }              => Str.Get("Images.Edit.Save.NoteSourceGone"),
        { CanReplace: false }               => Str.Get("Images.Edit.Save.NoteArchive"),
        { Proxy.IsAnimated: true }          => Str.Get("Images.Edit.Save.NoteAnimated"),
        _ when !Capability.CanSaveInPlace   => Str.Format("Images.Edit.Save.NoteFormatFormat", SourceContainer.ToString().ToUpperInvariant()),
        _ when Recipe.CutOut is not null && !Capability.KeepsTransparency
                                            => Str.Format("Images.Edit.Save.NoteNoTransparencyFormat", SourceContainer.ToString().ToUpperInvariant()),
        _ when !Capability.KeepsMetadata && !StripMetadata => Str.Format("Images.Edit.Save.NoteNoMetadataFormat", SourceContainer.ToString().ToUpperInvariant()),
        _                                   => null,
    };

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveCopyCommand))]
    private bool _isSaving;

    /// <summary>The picture can be written: not saving already, and what its recipe asks of the picture tools made — a layered
    /// picture where it is kept, or somewhere asked for.</summary>
    private bool CanSave() => !IsSaving && (_viewer.CurrentDocument is { } document ? document.IsComplete
                                             : CanSaveInPlace && !Recipe.IsIdentity && !_restorer.IsPending && !_remover.IsPending && !_eraser.IsPending
                                               && !_viewer.Stage.SceneDepth.IsPending);
    private bool CanSaveCopy() => !IsSaving && (_viewer.CurrentDocument is { } document ? document.IsComplete
                                                : Session?.Proxy is not null && !_restorer.IsPending && !_remover.IsPending && !_eraser.IsPending
                                                  && !_viewer.Stage.SceneDepth.IsPending);

    /// <summary>Bakes the edits into the original after a confirmation; the recipe is then spent.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        if (_viewer.IsLayered)
        {
            // A layered picture is written where it is kept — a draft asks where first — never over the photo it was made from.
            IsSaving = true;
            try { await _viewer.SaveDocumentAsAsync(askWhere: false); }
            finally { IsSaving = false; }
            return;
        }
        if (_shell is null || Session is not { } session) return;
        var name = Path.GetFileName(session.Path);
        // A save that replaces the file for good is confirmed; one that is an edit where the picture is kept, undone there, is not.
        if (!session.SaveIsUndoable
            && !await _shell.ConfirmAsync(Str.Get("Images.Edit.Save.ConfirmTitle"), Str.Format("Images.Edit.Save.ConfirmMessageFormat", name)))
            return;
        await SaveInPlaceAsync();
    }

    /// <summary>
    /// The edits written where the picture is kept, as Save writes them, without asking — whoever calls has asked: a photo's baked
    /// into the original, the recipe then spent; a layered picture written where it is kept, never over the photo it was made from.
    /// Answers why it could not be, the person told too; null once it is written.
    /// </summary>
    internal async Task<string?> SaveInPlaceAsync()
    {
        if (_viewer.IsLayered)
        {
            IsSaving = true;
            try { return await _viewer.SaveDocumentAsAsync(askWhere: false) ? null : Str.Get("Images.Edits.NotReady"); }
            finally { IsSaving = false; }
        }
        if (_shell is null || Session is not { } session) return Str.Get("Images.Edits.NotReady");
        var name = Path.GetFileName(session.Path);
        var task = new ImageSaveTask(_services, session.Path, session.Recipe, SourceContainer, session.Path, session.Made);
        var written = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue(task, success =>
        {
            if (!success)
            {
                written.TrySetResult(Str.Format("Images.Edit.Save.FailedFormat", name, task.Failure?.Message ?? string.Empty));
                return;
            }
            session.Baked();
            _viewer.ReloadCurrent();
            _shell.ShowNotification(Str.Format("Images.Edit.Save.DoneFormat", name));
            written.TrySetResult(null);
        });
        return await written.Task;
    }

    /// <summary>Writes the edited photo to a new file, in the format its name asks for; the original stays as it is.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveCopy))]
    private async Task SaveCopy()
    {
        if (_viewer.IsLayered)
        {
            // Export: the layered picture flattened into a file of a common format.
            await _viewer.ExportDocumentAsync();
            return;
        }
        if (_shell is null || Session is not { } session) return;
        var defaultTarget = CopyFormatOf(session);
        var suggested = Path.GetFileNameWithoutExtension(session.Path) + Str.Get("Images.Edit.Save.CopySuffix") + defaultTarget.Extension();
        var extensions = ImageExporter.CopyFormats.Select(c => c.Extension()).Prepend(defaultTarget.Extension()).Distinct().ToList();
        var folder = session.IsFileBacked ? Path.GetDirectoryName(session.Path) : null;

        var destination = await _shell.PickSaveFileAsync(suggested, extensions, folder);
        if (destination is null) return;
        await SaveCopyToAsync(destination);
    }

    /// <summary>
    /// The picture as edited written to <paramref name="destination"/>, in the format its extension names — the one Save a copy offers
    /// first where no encoder writes that — the original left as it is; a layered picture flattened. Answers why it could not be, the
    /// person told too; null once it is written.
    /// </summary>
    internal async Task<string?> SaveCopyToAsync(string destination)
    {
        if (_viewer.IsLayered) return await _viewer.ExportDocumentToAsync(destination);
        if (_shell is null || Session is not { } session) return Str.Get("Images.Edits.NotReady");
        var target = ImageContainers.FromExtension(destination);
        if (!_services.Encoders.CanEncode(target))
        {
            target = CopyFormatOf(session);
            destination = Path.ChangeExtension(destination, target.Extension());
        }

        var task = new ImageSaveTask(_services, session.Path, session.Recipe, target, destination, session.Made);
        var written = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue(task, success =>
        {
            if (!success)
            {
                written.TrySetResult(Str.Format("Images.Edit.Save.FailedFormat", Path.GetFileName(destination), task.Failure?.Message ?? string.Empty));
                return;
            }
            _shell.ShowNotification(Str.Format("Images.Edit.Save.CopyDoneFormat", Path.GetFileName(destination)));
            written.TrySetResult(null);
        });
        return await written.Task;
    }

    /// <summary>The format a copy of the photo is offered in first: its own where it can be written and holds what the edits made — a
    /// PNG where its background is removed and its own format holds no transparency — or else a JPEG.</summary>
    private ImageContainer CopyFormatOf(ImageEditSession session)
    {
        var source = SourceContainer;
        return session.Recipe.CutOut is not null && !_services.Encoders.CarriesTransparency(source) ? ImageContainer.Png
             : _services.Encoders.CanEncode(source) ? source : ImageContainer.Jpeg;
    }

    private void Queue(ImageSaveTask task, Action<bool> finished)
    {
        if (_shell is null) return;
        IsSaving = true;
        _shell.QueueBackgroundTask(task, onComplete: success => _ = _shell.RunOnUiAsync(() =>
        {
            IsSaving = false;
            if (!success || task.Failure is not null)
            {
                _shell.ShowError(Str.Format("Images.Edit.Save.FailedFormat", Path.GetFileName(task.Destination), task.Failure?.Message ?? string.Empty));
                finished(false);
                return;
            }
            finished(true);
        }));
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static SKRect ToRect(CropRect r) => SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
    private static CropRect FromRect(SKRect r) => CropRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
}
