using System.IO;
using System;
using System.Windows;

using Nexaflow.Localization;

namespace Nexaflow.Session.Services;

/// <summary>
/// What one launch of Nexaflow.exe asks of the app: a window in a named workspace (<c>--context "Name"</c>, from the
/// taskbar JumpList), an item to open (<c>--open "path"</c>, from Explorer's "Open in Nexaflow"; or a web link or page Windows
/// hands Nexaflow as a browser), both, or neither. The first launch acts on it itself; a later one hands it to the running
/// instance (<see cref="SingleInstanceService.ForwardLaunch"/>), so a path is made absolute here, against the launching
/// process's own working directory, and a web address kept as it is.
/// </summary>
public sealed record LaunchRequest(string? WorkspaceName, string? OpenPath)
{
    /// <summary>The switch naming the file or folder a launch opens. The installer's Explorer verbs pass it.</summary>
    public const string OpenSwitch = "--open";

    public static LaunchRequest Parse(IReadOnlyList<string> args)
        => new(ValueAfter(args, ContextSwitch), OpenTarget(ValueAfter(args, OpenSwitch)));

    private static string? ValueAfter(IReadOnlyList<string> args, string name)
    {
        for (var i = 0; i + 1 < args.Count; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }

    /// <summary>
    /// What a launch is to open: a web address as it is — a link Windows hands Nexaflow as a browser — or a file or folder made absolute
    /// (<see cref="AbsolutePath"/>).
    /// </summary>
    internal static string? OpenTarget(string? given)
    {
        var text = given?.Trim().Trim('"');
        if (!string.IsNullOrEmpty(text) && Uri.TryCreate(text, UriKind.Absolute, out var address)
            && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps))
            return address.AbsoluteUri;
        return AbsolutePath(given);
    }

    /// <summary>
    /// <paramref name="given"/> as a full path, or null when it is none. Explorer quotes the item it hands a verb, and
    /// a drive root ends in a backslash, so <c>"C:\"</c> arrives as <c>C:"</c> — the backslash escaped the closing
    /// quote. The stray quote is dropped and the bare drive given back its root, rather than read as the current
    /// directory on that drive.
    /// </summary>
    internal static string? AbsolutePath(string? given)
    {
        var path = given?.Trim().TrimEnd('"');
        if (string.IsNullOrEmpty(path)) return null;
        if (path is [_, ':']) path += Path.DirectorySeparatorChar;

        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>Command-line switch a JumpTask passes to request a specific Workspace
    /// (the "--context" literal is a frozen CLI/IPC compat string).</summary>
    public const string ContextSwitch = "--context";
}
