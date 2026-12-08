namespace Nexaflow.Features.Wsl.Models;

/// <summary>Which way a folder is kept in sync: one way, so nothing is ever lost to a conflict.</summary>
public enum SyncDirection
{
    /// <summary>This PC's folder is copied into the distro's.</summary>
    ToDistro,

    /// <summary>The distro's folder is copied into this PC's.</summary>
    ToWindows,
}

/// <summary>
/// A folder of this PC and a folder of a WSL distro kept the same, one way, while a shell of that distro is open: what is made or changed
/// on one side is copied to the other, filtered, and — when asked — what is deleted there is deleted here too. Kept in the WSL settings.
/// </summary>
public sealed class FolderSyncRule
{
    /// <summary>What names it while its folders are edited.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>The folder of this PC.</summary>
    public string WindowsFolder { get; set; } = string.Empty;

    /// <summary>The distro's folder, as the file system names it (<c>::wsl-ubuntu\home\adam\src</c>).</summary>
    public string DistroFolder { get; set; } = string.Empty;

    public SyncDirection Direction { get; set; } = SyncDirection.ToDistro;

    /// <summary>What is copied, as patterns separated by <c>;</c> — a name (<c>*.cs</c>) or a path (<c>src/**</c>); empty copies everything.</summary>
    public string Include { get; set; } = string.Empty;

    /// <summary>What is never copied, as patterns separated by <c>;</c>: a name excludes every file or folder of that name.</summary>
    public string Exclude { get; set; } = DefaultExclude;

    /// <summary>Whether what is deleted from the source is deleted from the destination too.</summary>
    public bool MirrorDeletes { get; set; }

    /// <summary>Whether it is held: kept, but not run.</summary>
    public bool Paused { get; set; }

    /// <summary>What a new rule leaves out: what a build or a tool makes again, and a repository's own store.</summary>
    public const string DefaultExclude = ".git;node_modules;bin;obj;.vs;__pycache__";

    /// <summary>The folder copied from.</summary>
    public string Source => Direction == SyncDirection.ToDistro ? WindowsFolder : DistroFolder;

    /// <summary>The folder copied into.</summary>
    public string Destination => Direction == SyncDirection.ToDistro ? DistroFolder : WindowsFolder;

    /// <summary>A copy to edit, so the kept rule changes only once the edit is saved.</summary>
    public FolderSyncRule Copy() => (FolderSyncRule)MemberwiseClone();
}
