namespace Nexaflow.Features.OneDrive.Models;

/// <summary>
/// One place this feature can put under This PC, as the user's settings have it: an account found on this machine or a folder
/// the user added, with the name the user gave it and whether it is shown.
/// </summary>
/// <param name="Id">Stable identity: a detected account's (<see cref="SyncAccount.Id"/>) or an added folder's own. It becomes
/// the virtual root a saved tab points at, so a rename never changes it.</param>
/// <param name="FolderPath">The local folder it opens.</param>
/// <param name="DefaultLabel">Its name while the user has given none: the detected account's, or an added folder's own name.</param>
/// <param name="IsDetected">Found on this PC: its folder is OneDrive's to choose, so it can be renamed or hidden but never
/// removed.</param>
/// <param name="Label">The name the user gave it; blank keeps <paramref name="DefaultLabel"/>.</param>
/// <param name="Shown">Whether it appears under This PC.</param>
public sealed record SyncLocation(string Id, string FolderPath, string DefaultLabel, bool IsDetected, string Label, bool Shown)
{
    /// <summary>What This PC calls it.</summary>
    public string ShownLabel => string.IsNullOrWhiteSpace(Label) ? DefaultLabel : Label.Trim();
}
