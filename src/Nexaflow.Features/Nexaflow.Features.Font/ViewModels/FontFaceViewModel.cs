using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Font.Models;

namespace Nexaflow.Features.Font.ViewModels;

/// <summary>
/// One face of a family as the details panel's chip strip shows it — its name, and whether it is the face the row is set in.
/// What the face is lives in its <see cref="Face"/>.
/// </summary>
public sealed partial class FontFaceViewModel(FontFace face) : ObservableObject
{
    public FontFace Face { get; } = face;

    /// <summary>True when this is the face its row is set in (the chip takes the accent).</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>The chip's caption.</summary>
    public string ChipLabel => Face.FaceName;
}
