using System.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Model;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// One picture of a comparison: shown on a stage of its own beside the others, fitted or zoomed as the reader zooms any of them,
/// and rated where it stands. It stays on its picture — there is no stepping in a comparison — and its rating is the viewer's to
/// give, so the card and the file agree.
/// </summary>
public sealed partial class ComparePane : ObservableObject, IFeaturedPicture, IDisposable
{
    private readonly Action<ImageThumbItem, PictureRating> _judge;
    private readonly Func<string, RatingRefusal> _whyNot;

    public ComparePane(ImageThumbItem item, ImageEditSession session, ImageEditingServices editing, IShellServices shell,
                       CancellationToken lifetime, Action<ImageThumbItem, PictureRating> judge, Func<string, RatingRefusal> whyNot)
    {
        Item    = item;
        _judge  = judge;
        _whyNot = whyNot;
        Stage   = new PictureStage(editing, shell, () => new ImageDisplayMode(false, false, RenderFrame.Output, FitToWindow), lifetime);
        Stage.PropertyChanged += OnStageChanged;
        Item.PropertyChanged  += OnItemChanged;
        Stage.Show(session);
    }

    /// <summary>The picture's card: its name, and the rating it is judged by.</summary>
    public ImageThumbItem Item { get; }

    public PictureStage Stage { get; }

    /// <summary>A comparison only shows its pictures: they are fixed where each is viewed on its own.</summary>
    public PictureFixes? Fixes => null;

    /// <summary>A comparison's pictures hold still.</summary>
    public KenBurnsShot? Moving => null;

    public Bitmap? CurrentImage => Stage.CurrentImage;

    public Bitmap? Preview => null;

    [ObservableProperty] private bool _fitToWindow = true;

    public int CurrentIndex => 0;

    public bool CanRateCurrent => _whyNot(Item.FilePath) == RatingRefusal.None;

    public PictureRating CurrentRating => Item.Rating;

    partial void OnFitToWindowChanged(bool value) => Stage.Render();

    [RelayCommand]
    private void ToggleFit() => FitToWindow = !FitToWindow;

    [RelayCommand]
    private void ToggleStars(int stars) =>
        _judge(Item, CurrentRating.Stars == stars ? PictureRating.None : PictureRating.FromStars(stars));

    [RelayCommand]
    private void ToggleReject() => _judge(Item, CurrentRating.IsRejected ? PictureRating.None : PictureRating.Rejected);

    public void SetViewport(double width, double height, double pixelsPerDip)
    {
        if (Stage.SetViewport(width, height, pixelsPerDip)) Stage.Render();
    }

    public void StepNext() { }

    public void StepPrevious() { }

    private void OnStageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PictureStage.CurrentImage)) OnPropertyChanged(nameof(CurrentImage));
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageThumbItem.Rating)) OnPropertyChanged(nameof(CurrentRating));
    }

    /// <summary>The pane lets go of its stage; the picture's session stays the viewer's.</summary>
    public void Dispose()
    {
        Item.PropertyChanged  -= OnItemChanged;
        Stage.PropertyChanged -= OnStageChanged;
        Stage.Show(null);
        Stage.Dispose();
    }
}
