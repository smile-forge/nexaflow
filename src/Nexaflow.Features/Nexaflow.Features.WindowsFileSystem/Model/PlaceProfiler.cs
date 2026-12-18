using Nexaflow.FilePane;

namespace Nexaflow.Features.WindowsFileSystem.Model;

/// <summary>What kind of place a folder is, for Smart to arrange it the way that kind is browsed.</summary>
public enum PlaceProfile
{
    /// <summary>The reader's own files — their profile's folders, OneDrive, a data drive's folders: what changed lately leads.</summary>
    Personal,

    /// <summary>Somewhere code is built — a repository, a solution's folder: what changed this week leads, what builds made sinks.</summary>
    Project,

    /// <summary>Where Windows and programs keep theirs — Windows, Program Files, ProgramData, AppData, a drive's root, a distro's
    /// own folders: listed as Explorer lists them, today's changes on top, files nothing opens put away.</summary>
    System,
}

/// <summary>The folders that tell the kinds of place apart on this machine: where Windows and programs keep theirs, and the reader's own.</summary>
public sealed record PlaceRoots(IReadOnlyList<string> System, IReadOnlyList<string> Personal)
{
    /// <summary>This machine's: Windows, Program Files, ProgramData and AppData; the reader's profile, its known folders, and OneDrive.</summary>
    public static PlaceRoots OfThisMachine()
    {
        static string At(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        string[] system =
        [
            At(Environment.SpecialFolder.Windows), At(Environment.SpecialFolder.ProgramFiles), At(Environment.SpecialFolder.ProgramFilesX86),
            At(Environment.SpecialFolder.CommonApplicationData), At(Environment.SpecialFolder.ApplicationData),
            At(Environment.SpecialFolder.LocalApplicationData),
        ];
        string[] personal =
        [
            At(Environment.SpecialFolder.UserProfile), At(Environment.SpecialFolder.DesktopDirectory), At(Environment.SpecialFolder.MyDocuments),
            At(Environment.SpecialFolder.MyPictures), At(Environment.SpecialFolder.MyMusic), At(Environment.SpecialFolder.MyVideos),
            Environment.GetEnvironmentVariable("OneDrive") ?? string.Empty,
        ];
        return new([.. system.Where(path => path.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
                   [.. personal.Where(path => path.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }
}

/// <summary>
/// Tells what kind of place a folder is (<see cref="PlaceProfile"/>): by where it is first — under Windows, Program Files,
/// ProgramData or AppData, a drive's root, a distro's own folders, it is a system place wherever else it seems to be — then by
/// what it holds: a solution, a project's manifest, or a repository here or in a folder above it makes a project. Anything else
/// is the reader's own.
/// </summary>
public static class PlaceProfiler
{
    /// <summary>The farthest up a repository is looked for above a place.</summary>
    public const int FoldersAboveLookedAt = 8;

    private static readonly HashSet<string> ProjectFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "package.json", "Cargo.toml", "go.mod", "pyproject.toml", "setup.py", "CMakeLists.txt", "Makefile", "meson.build",
        "pom.xml", "build.gradle", "build.gradle.kts", "Directory.Build.props", "global.json", "composer.json", "Gemfile",
    };

    private static readonly HashSet<string> ProjectExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".sln", ".slnx", ".csproj", ".fsproj", ".vbproj", ".vcxproj",
    };

    /// <summary>A distro's folders that are its users' own rather than the system's.</summary>
    private static readonly HashSet<string> DistroOwnFolders = new(StringComparer.Ordinal) { "home", "root", "mnt", "srv" };

    /// <param name="isRepository">Whether a folder holds a repository (a .git) — asked of the place and the folders above it,
    /// since a .git is hidden and so not among a place's rows.</param>
    public static PlaceProfile Profile(string folder, IReadOnlyList<FilePaneItem> rows, PlaceRoots roots, Func<string, bool> isRepository)
    {
        if (IsRoot(folder) || IsDistroSystem(folder) || roots.System.Any(root => IsWithin(folder, root))) return PlaceProfile.System;

        if (rows.Any(row => !row.IsFolder && (ProjectFiles.Contains(row.Name) || ProjectExtensions.Contains(Path.GetExtension(row.Name)))))
            return PlaceProfile.Project;

        // A repository here or above — but never at or above one of the reader's own roots, so a profile kept as a repository
        // (its dotfiles) does not make every folder in it a project.
        var at = folder;
        for (var i = 0; i < FoldersAboveLookedAt && !string.IsNullOrEmpty(at); i++)
        {
            if (roots.Personal.Any(root => SamePath(at, root))) break;
            if (isRepository(at)) return PlaceProfile.Project;
            at = Path.GetDirectoryName(at);
        }
        return PlaceProfile.Personal;
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="root"/> or inside it.</summary>
    public static bool IsWithin(string path, string root)
    {
        var trimmed = root.TrimEnd('\\', '/');
        return path.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)
            && (path.Length == trimmed.Length || path[trimmed.Length] is '\\' or '/');
    }

    private static bool SamePath(string a, string b)
        => string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>A drive's or a share's root — C:\, \\server\share — which holds the system's folders beside the reader's.</summary>
    private static bool IsRoot(string folder)
        => Path.GetPathRoot(folder) is { Length: > 0 } root && SamePath(root, folder);

    /// <summary>Inside a WSL distro (\\wsl.localhost\Ubuntu\…), outside its users' own folders: /usr, /etc and the rest.</summary>
    private static bool IsDistroSystem(string folder)
    {
        var parts = folder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (!folder.StartsWith(@"\\", StringComparison.Ordinal) || parts.Length < 3) return false;
        if (!parts[0].Equals("wsl$", StringComparison.OrdinalIgnoreCase) && !parts[0].Equals("wsl.localhost", StringComparison.OrdinalIgnoreCase))
            return false;
        return !DistroOwnFolders.Contains(parts[2]);
    }
}
