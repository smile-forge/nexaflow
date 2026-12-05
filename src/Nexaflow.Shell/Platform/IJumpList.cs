namespace Nexaflow.Shell.Platform;

/// <summary>The taskbar's list of the app's workspaces, each opening a window on it.</summary>
public interface IJumpList
{
    /// <summary>Replaces the list with one entry per workspace in <paramref name="workspaces"/>.</summary>
    void Publish(IReadOnlyList<Workspace> workspaces);
}
