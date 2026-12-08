using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Localization;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// The photo on show fixed with one key, each fix one step of its edits — undone with Ctrl+Z, kept with its other edits, and open to
/// fine-tuning in Artist: its tone set from its own histogram, its horizon levelled, its background removed round its main subject,
/// and its size made larger by AI or smaller. A fix pressed again where it has a next step takes it — a second upscale makes it four
/// times as large — and otherwise takes itself back.
/// </summary>
public sealed partial class PictureFixes : ObservableObject
{
    /// <summary>The sizes Downscale steps through, as a percentage of the cropped picture, before coming back to its own.</summary>
    private static readonly double[] Smaller = [50, 25];

    private readonly PictureStage _stage;
    private readonly IShellServices? _shell;
    private readonly bool _canUpscale;
    private readonly bool _canFindSubject;

    /// <param name="pictures">The picture tools, which make a picture larger by AI, where the app has them.</param>
    /// <param name="selection">Picture selection, which cuts the main subject out, where the app has it.</param>
    /// <param name="sceneDepth">Scene depth, which finds what the main subject is, where the app has it.</param>
    public PictureFixes(PictureStage stage, IShellServices? shell, IPictureTools? pictures, IPictureSelection? selection, ISceneDepth? sceneDepth)
    {
        _stage = stage;
        _shell = shell;
        _canUpscale = pictures is not null;
        _canFindSubject = selection is not null && sceneDepth is not null;
        stage.SessionShown += Refresh;
        stage.Changed += Refresh;
    }

    /// <summary>The photo the fixes act on; a layered picture's layers are fixed in Artist.</summary>
    private ImageEditSession? Photo => _stage.IsLayered ? null : _stage.CurrentSession;

    public bool CanFix => Photo is not null;

    /// <summary>What Remove background does next, as its menu item says it: remove it, or put it back.</summary>
    public string BackgroundHeader => Str.Get(Photo?.Recipe.CutOut is { MainSubject: true } ? "Images.Fix.BackgroundBack" : "Images.Fix.Background");

    /// <summary>What AI upscale does next: twice as large, four times, or back to its own size.</summary>
    public string UpscaleHeader => Str.Get((Photo?.Recipe.Restore?.Scale ?? 1) switch
    {
        1 => "Images.Fix.Upscale2",
        2 => "Images.Fix.Upscale4",
        _ => "Images.Fix.OwnSize",
    });

    /// <summary>What Smaller does next: half its size, a quarter, or back to its own size.</summary>
    public string DownscaleHeader => Str.Get(NextSmaller(Photo?.Recipe) switch
    {
        50 => "Images.Fix.Half",
        25 => "Images.Fix.Quarter",
        _ => "Images.Fix.OwnSize",
    });

    /// <summary>Its tone and colour from its own histogram, replacing the adjustments it had: the key T.</summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private void AutoTone()
    {
        if (Photo is not { } photo || photo.OutputSize(photo.Recipe) is not { } output) return;
        double scale = Math.Min(1, 512.0 / Math.Max(output.Width, output.Height));
        using var picture = photo.Snapshot(photo.Recipe, new RenderRequest(RenderFrame.Output, scale, Adjustments: false, Markup: false));
        if (picture is null) return;
        var adjustments = AutoEnhance.Analyse(picture);
        _stage.Edit(r => r with { Adjustments = adjustments });
    }

    /// <summary>
    /// Its horizon and its verticals made level, read from the picture as turned and flipped but not yet straightened; a crop is kept
    /// inside the straightened frame. A picture with no lines to go by, or level already, is left as it is and the reader told: the key L.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private void Straighten()
    {
        if (Photo is not { } photo || photo.Proxy?.SourceSize is not { } source) return;
        var unstraightened = photo.Recipe with { Geometry = photo.Recipe.Geometry with { StraightenDegrees = 0, Crop = null }, Resize = null };
        if (photo.OutputSize(unstraightened) is not { } output) return;
        double scale = Math.Min(1, (double)LevelFinder.SampleEdge / Math.Max(output.Width, output.Height));
        double? degrees;
        using (var picture = photo.Snapshot(unstraightened, new RenderRequest(RenderFrame.Output, scale, Adjustments: false, Markup: false)))
            degrees = picture is null ? null : LevelFinder.Straightening(picture);

        if (degrees is not { } turn)
        {
            _shell?.ShowNotification(Str.Get("Images.Fix.NothingToLevel"));
            return;
        }
        turn = Math.Clamp(Math.Round(turn, 1), -RecipeGeometry.MaxStraightenDegrees, RecipeGeometry.MaxStraightenDegrees);
        _stage.Edit(r => r with
        {
            Geometry = r.Geometry with { StraightenDegrees = turn, Crop = r.Geometry.Crop is { } crop ? CropGeometry.FitInside(source, turn, crop) : null },
        });
    }

    /// <summary>
    /// Its background removed round its main subject — what stands nearest, around the middle of the frame — or, pressed again, put
    /// back: the key B. Its models are offered over the picture where they are not here yet.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemoveBackground))]
    private void RemoveBackground() =>
        _stage.Edit(r => r with { CutOut = r.CutOut is { MainSubject: true } ? null : new RecipeCutOut { MainSubject = true } });

    private bool CanRemoveBackground() => CanFix && _canFindSubject;

    /// <summary>Made twice as large by AI, then four times, then back to its own size: the key U.</summary>
    [RelayCommand(CanExecute = nameof(CanUpscale))]
    private void Upscale() => _stage.Edit(r => r with
    {
        Restore = (r.Restore?.Scale ?? 1) switch
        {
            1 => (r.Restore ?? new RecipeRestore()) with { Scale = 2 },
            2 => r.Restore! with { Scale = 4 },
            _ => r.Restore!.Strength < 1 || !r.Restore.Faces ? r.Restore with { Scale = 1 } : null,
        },
    });

    private bool CanUpscale() => CanFix && _canUpscale;

    /// <summary>Made half its size, then a quarter, then back to its own: the key D.</summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private void Downscale() => _stage.Edit(r =>
        r with { Resize = NextSmaller(r) is { } percent ? new RecipeResize { Mode = ResizeMode.Percent, Percent = percent } : null });

    /// <summary>The next size down from what <paramref name="recipe"/> asks, as a percentage; null where it is at the smallest and goes back to its own.</summary>
    private static double? NextSmaller(ImageRecipe? recipe)
    {
        double now = recipe?.Resize is { Mode: ResizeMode.Percent } resize ? resize.Percent : 100;
        return Smaller.Cast<double?>().FirstOrDefault(p => p < now);
    }

    private void Refresh()
    {
        AutoToneCommand.NotifyCanExecuteChanged();
        StraightenCommand.NotifyCanExecuteChanged();
        RemoveBackgroundCommand.NotifyCanExecuteChanged();
        UpscaleCommand.NotifyCanExecuteChanged();
        DownscaleCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanFix));
        OnPropertyChanged(nameof(BackgroundHeader));
        OnPropertyChanged(nameof(UpscaleHeader));
        OnPropertyChanged(nameof(DownscaleHeader));
    }
}
