using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>How many pictures one ask draws, as variations to choose from: 1 up to what the model draws at once, offered only
/// where that is more than one.</summary>
public sealed partial class PictureCount : ObservableObject
{
    /// <summary>The counts to choose from, 1 first; empty where the model draws one at a time.</summary>
    public ObservableCollection<int> Choices { get; } = [];

    /// <summary>The count chosen.</summary>
    [ObservableProperty]
    private int _chosen = 1;

    /// <summary>The model draws more than one at once, so there is a count to choose.</summary>
    public bool Offered => Choices.Count > 1;

    /// <summary>Offers 1 to <paramref name="max"/>, keeping the count chosen where it is still offered.</summary>
    internal void Offer(int max)
    {
        int kept = Chosen;
        Choices.Clear();
        if (max > 1) for (int count = 1; count <= max; count++) Choices.Add(count);
        Chosen = Math.Clamp(kept, 1, Math.Max(1, max));
        OnPropertyChanged(nameof(Offered));
    }

    /// <summary>The most the model draws at once: what More like this asks for.</summary>
    internal void ChooseMost() => Chosen = Choices.Count > 0 ? Choices[^1] : 1;
}
