using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Session;

/// <summary>
/// Whether each workspace keeps a history of the pictures its models make, and how many it keeps. Global — one instance,
/// shared by every workspace — though each workspace's history is its own; surfaced as a section in Options.
/// </summary>
public sealed class GenerationHistoryConfig : IFeatureConfig
{
    /// <summary>The pictures a history keeps unless the person says otherwise.</summary>
    public const int DefaultPictures = 2000;

    public string ConfigName   => "generation-history";
    public string FriendlyName => Str.Get("Shell.Config.GenerationHistory");

    /// <summary>Each picture made is added to its workspace's history. Turned off, what is there stays.</summary>
    [ConfigDisplayName("Shell.Config.GenerationHistory.Keep")]
    public bool Keep { get; set; } = true;

    /// <summary>How many pictures a history keeps; past it the oldest that are not pinned go.</summary>
    [ConfigDisplayName("Shell.Config.GenerationHistory.Pictures")]
    public int Pictures { get; set; } = DefaultPictures;
}
