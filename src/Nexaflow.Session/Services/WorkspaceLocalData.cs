using Nexaflow.Features.Common;
using Nexaflow.Session.Models;

namespace Nexaflow.Session.Services;

/// <summary>
/// A workspace's local folder as a feature is given it (<see cref="IWorkspaceLocalData"/>): <see cref="Workspace.LocalDir"/>, read at
/// each call so a rename is followed.
/// </summary>
internal sealed class WorkspaceLocalData(Workspace workspace) : IWorkspaceLocalData
{
    public string FolderFor(string name) => Path.Combine(workspace.LocalDir, name);
}
