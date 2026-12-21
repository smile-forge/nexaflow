using Avalonia.Threading;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Session.FileSystems;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The file systems one runtime publishes — This PC and the computer's disks — routed as the session routes them, for a view that
/// draws a file pane: This PC's places collected on the UI thread and the pane's delays on the UI dispatcher, as the shell has them.
/// </summary>
internal static class TestFileSystems
{
    /// <summary>Gives <paramref name="shell"/> the runtime's file systems, reading through <paramref name="vfs"/> — the app's own when
    /// none is given — and returns them.</summary>
    public static IFileSystems Wire(IShellServices shell, IVirtualFileSystem? vfs = null)
    {
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>())
             .Returns(c => new DispatcherDelay(c.ArgAt<TimeSpan>(0), c.ArgAt<Action>(1)));
        shell.RunOnUiAsync(Arg.Any<Func<Task<IReadOnlyList<FilePaneItem>>>>())
             .Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Func<Task<IReadOnlyList<FilePaneItem>>>>()));

        var ai         = Substitute.For<IAIService>();
        var configs    = new Dictionary<Type, IFeatureConfig>();
        vfs          ??= VirtualFileSystem.Instance;
        var companions = new FileCompanions(shell);
        var operations = new FileOperationQueue(shell, vfs, companions);
        var registry   = new FileSystemFeatureRegistry(shell, ai, configs, vfs, operations, companions, new ShellDiscoveredTypes(shell));
        var thisPc     = new ThisPcFileSystemProvider(shell, vfs, registry);
        var disks      = new WindowsFileSystemProvider(shell, vfs, registry, companions);
        var routed     = new RuntimeFileSystems(() => [thisPc, disks], new ShellFilePaneHost(shell), new VfsPlaces(vfs, shell));
        shell.FileSystems.Returns(routed);
        return routed;
    }
}
