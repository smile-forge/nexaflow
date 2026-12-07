using CommunityToolkit.Mvvm.ComponentModel;

namespace Nexaflow.Features.Video.ViewModels;

/// <summary>
/// One thumbnail in the scene strip: the still, the time it was taken at, and whether the playhead is in its scene now. Clicking
/// it seeks the player to <see cref="Position"/>.
/// </summary>
public sealed partial class KeyframeViewModel : ObservableObject
{
    public required TimeSpan Position { get; init; }

    /// <summary>The still, as the PNG libVLC encoded it; the strip decodes it at the size it shows it.</summary>
    public byte[]? Thumbnail { get; init; }

    /// <summary>"01:23" / "1:02:03" label shown under the thumbnail.</summary>
    public string TimeLabel => Position.TotalHours >= 1
        ? Position.ToString(@"h\:mm\:ss")
        : Position.ToString(@"m\:ss");

    /// <summary>Whether the playhead is in this scene: past this still and not yet at the next.</summary>
    [ObservableProperty] private bool _isCurrent;
}
