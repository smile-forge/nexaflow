namespace Nexaflow.Features.Common;

/// <summary>
/// What a workspace keeps on this machine alone — what is too large, or too much the person's own, to roam with its settings, such as
/// the pages its browser has been to. Each feature has a folder of its own, by name, in the workspace's local folder
/// (<c>%LOCALAPPDATA%\Smile\nexaflow\Contexts\&lt;name&gt;\</c>), which is renamed and deleted with the workspace. A feature's
/// constructor is given it by the feature injection, for the workspace of the runtime it is built for.
/// </summary>
public interface IWorkspaceLocalData
{
    /// <summary>
    /// The folder named <paramref name="name"/> in the workspace's local folder — a feature's own. Worked out at each call, since a
    /// workspace renamed moves it; not made until the feature writes there.
    /// </summary>
    string FolderFor(string name);
}
