namespace Nexaflow.IO.Common.Shell;

/// <summary>A folder every user has, which the OS keeps and may move — Documents, Pictures — named apart from where it is.</summary>
public enum KnownFolderKind
{
    Desktop,
    Documents,
    Downloads,
    Music,
    Pictures,
    Videos,
}

/// <summary>Where the user's known folders are, as the OS resolves them — moved or redirected where the user moved them.</summary>
public interface IKnownFolders
{
    /// <summary>The full path of <paramref name="kind"/> for the signed-in user.</summary>
    string PathOf(KnownFolderKind kind);
}
