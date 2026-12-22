using System.IO;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>How the person likes to work, kept for the workspace and followed in all its projects: notes like a project's own.</summary>
[FeatureService]
public sealed class ProjectPreferences(IWorkspaceLocalData local)
{
    /// <summary>The preferences' files. Worked out at each call, since a workspace renamed moves them.</summary>
    public NoteFiles Files => new(Path.Combine(local.FolderFor("Projects"), "preferences"));
}
