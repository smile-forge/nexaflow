using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Features.Images.Editing.Screen;
using Nexaflow.Features.Images.Model;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// One cell in the album / explore / collage views. Starts with a null <see cref="Thumbnail"/> (the view
/// shows a placeholder) which the background populate loop replaces once the shell yields the image.
/// </summary>
public partial class ImageThumbItem : ObservableObject
{
    /// <summary>Position in the viewer's list. Re-numbered when an image is deleted, so it's observable.</summary>
    [ObservableProperty] private int _index;

    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;

    [ObservableProperty] private Bitmap? _thumbnail;

    /// <summary>True for the item matching the viewer's current index (highlighted in the Explore strip).</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>Picked, with Ctrl+click, to be compared with the others picked.</summary>
    [ObservableProperty] private bool _isPicked;

    /// <summary>How the reader has judged the picture, as its file keeps it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RatingMark), nameof(IsRejected), nameof(HasRating))]
    private PictureRating _rating;

    /// <summary>The rating as the card shows it: its stars, or ✕ for a picture rejected.</summary>
    public string RatingMark => Rating.IsRejected ? "✕" : new string('★', Math.Max(0, Rating.Stars));

    public bool IsRejected => Rating.IsRejected;

    public bool HasRating => Rating != PictureRating.None;

    /// <summary>Where the picture lies in a burst of near-identical shots, as its card shows it ("2 / 5"); null outside one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InBurst))]
    private string? _burstMark;

    public bool InBurst => BurstMark is not null;

    /// <summary>The sharpest shot of its burst: the one most likely kept.</summary>
    [ObservableProperty] private bool _isSharpest;

    // ── Collage layout (scattered canvas placement; set once by the view-model) ──
    [ObservableProperty] private double _collageX;
    [ObservableProperty] private double _collageY;
    [ObservableProperty] private double _collageRotation;
}
