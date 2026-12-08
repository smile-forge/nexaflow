using System.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Images.Model;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// What a picture featured on its own pan/zoom surface is drawn from: the viewer's picture on show, or one pane of a comparison.
/// Each brings the stage it is rendered on, whether it is fitted, its rating, and what stepping means for it.
/// </summary>
public interface IFeaturedPicture : INotifyPropertyChanged, INotifyPropertyChanging
{
    /// <summary>The picture with its edits, as the screen draws it.</summary>
    PictureStage Stage { get; }

    /// <summary>The frame presented.</summary>
    Bitmap? CurrentImage { get; }

    /// <summary>A quick look at the picture while it has no pixels of its own yet; none where there is none to give.</summary>
    Bitmap? Preview { get; }

    /// <summary>Fitted to its room, or at its own size.</summary>
    bool FitToWindow { get; set; }

    /// <summary>Which picture this is, so another taking its place is told from the same one drawn afresh.</summary>
    int CurrentIndex { get; }

    IRelayCommand ToggleFitCommand { get; }

    /// <summary>The picture can hold a rating, so its stars and Reject are offered over it.</summary>
    bool CanRateCurrent { get; }

    PictureRating CurrentRating { get; }

    IRelayCommand<int> ToggleStarsCommand { get; }

    IRelayCommand ToggleRejectCommand { get; }

    /// <summary>The room the picture is fitted into, in DIPs, and the screen's density.</summary>
    void SetViewport(double width, double height, double pixelsPerDip);

    /// <summary>The next picture, where stepping means anything here; a comparison's pane stays on its own.</summary>
    void StepNext();

    void StepPrevious();

    /// <summary>The picture fixed with one key — its tone, its level, its background, its size; none where it is only shown, as in a comparison.</summary>
    PictureFixes? Fixes { get; }

    /// <summary>The slow move the picture makes while a film plays; none otherwise, and never in a comparison.</summary>
    KenBurnsShot? Moving { get; }
}
