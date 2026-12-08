using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl;

/// <summary>
/// The WSL shell's settings, for this PC: when a command that finishes out of sight is worth telling the person about, and the folders kept
/// in sync with a distro. Global, as the distros and this PC's folders are the machine's, not a workspace's.
/// </summary>
public sealed class WslConfig : IFeatureConfig
{
    public string ConfigName   => "wsl";
    public string FriendlyName => Str.Get("Wsl.Config.Title");

    /// <summary>How long, in seconds, a command must have run before its end is told when its shell is out of sight.</summary>
    public int NotifyAfterSeconds { get; set; } = 10;

    /// <summary>Whether what could come next is suggested under the cursor as the person types at the prompt.</summary>
    public bool SuggestAsYouType { get; set; } = true;

    /// <summary>The folders kept in sync with a distro, each run while a shell of its distro is open.</summary>
    public List<Models.FolderSyncRule> SyncRules { get; set; } = [];
}
