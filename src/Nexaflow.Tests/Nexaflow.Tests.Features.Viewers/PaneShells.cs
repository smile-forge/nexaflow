using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Session.FileSystems;

using NSubstitute;

namespace Nexaflow.Tests.Features;

/// <summary>
/// A shell for a page that lists on the shared file pane — the archive and the disk-image pages: its file systems are This PC and the
/// computer's disks over the test's own file system, routed as the session routes them, so the page's pane reads what the test made.
/// </summary>
internal static class PaneShells
{
    /// <summary>A shell whose file systems read through <paramref name="vfs"/>; <paramref name="shell"/>, when given, is the one
    /// wired.</summary>
    public static IShellServices Over(IVirtualFileSystem vfs, IShellServices? shell = null)
    {
        shell ??= Substitute.For<IShellServices>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());

        var ai         = Substitute.For<IAIService>();
        var configs    = new Dictionary<Type, IFeatureConfig>();
        var companions = new FileCompanions(shell);
        var operations = new FileOperationQueue(shell, vfs, companions);
        var registry   = new FileSystemFeatureRegistry(shell, ai, configs, vfs, operations, companions, new ShellDiscoveredTypes(shell));
        var thisPc     = new ThisPcFileSystemProvider(shell, vfs, registry);
        var disks      = new WindowsFileSystemProvider(shell, vfs, registry, companions);
        var routed     = new RuntimeFileSystems(() => [thisPc, disks], new ShellFilePaneHost(shell), new VfsPlaces(vfs, shell));
        shell.FileSystems.Returns(routed);
        return shell;
    }

    /// <summary>The rows <paramref name="pane"/> shows: what it lists, as far as its filters let through.</summary>
    public static IReadOnlyList<FilePaneItem> Shown(FilePaneModel pane) =>
        pane.RowFilter is { } shows ? [.. pane.Listing.Entries.Where(row => shows(row))] : [.. pane.Listing.Entries];

    /// <summary>Each row <paramref name="pane"/> shows, named as the archive or image at <paramref name="root"/> names it:
    /// <c>docs/guide.md</c>.</summary>
    public static string[] InnerPaths(FilePaneModel pane, string root) =>
        [.. Shown(pane).Select(row => Path.GetRelativePath(root, row.Path).Replace(Path.DirectorySeparatorChar, '/'))];

    /// <summary>The row <paramref name="pane"/> lists under <paramref name="root"/> as <paramref name="innerPath"/>.</summary>
    public static FilePaneItem Row(FilePaneModel pane, string root, string innerPath) =>
        pane.Listing.Entries.Single(row => string.Equals(Path.GetRelativePath(root, row.Path).Replace(Path.DirectorySeparatorChar, '/'),
                                                         innerPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Makes a stubbed <paramref name="vfs"/> answer as a file system does about <paramref name="folders"/> — each a folder a pane can
    /// open — and about any path: its parent is the folder holding it, and names compare as Windows compares them.
    /// </summary>
    public static void AnswersAsFolders(IVirtualFileSystem vfs, IEnumerable<string> folders)
    {
        vfs.GetNameComparison(Arg.Any<string>()).Returns(StringComparison.OrdinalIgnoreCase);
        vfs.GetParentPath(Arg.Any<string>()).Returns(call => Path.GetDirectoryName(call.Arg<string>()));
        foreach (var folder in folders)
            vfs.IsDirectoryAsync(folder, Arg.Any<System.Threading.CancellationToken>()).Returns(new System.Threading.Tasks.ValueTask<bool>(true));
    }
}
