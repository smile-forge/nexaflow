using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Session.FileSystems;
using NSubstitute;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// The file browser's services as one workspace runtime holds them — its companions, its operation queue, its feature registry
/// and the file-system providers the browser publishes (This PC, this computer's places), one each and handed to one another as
/// the feature DI hands them — and the browser tabs a test opens on that runtime, which all share them. The test's shell answers
/// <see cref="IShellServices.FileSystems"/> with the runtime's providers, routed as the session routes them.
/// </summary>
internal sealed class FileBrowserRuntime
{
    private readonly IShellServices _shell;
    private readonly IAIService _ai;
    private readonly IReadOnlyDictionary<Type, IFeatureConfig> _configs;
    private readonly IVirtualFileSystem _vfs;

    /// <param name="shell">A substitute shell: its file systems, and the work it runs on its thread, are answered here.</param>
    public FileBrowserRuntime(IShellServices shell, IAIService ai, IReadOnlyDictionary<Type, IFeatureConfig> configs,
                              IVirtualFileSystem vfs)
    {
        _shell     = shell;
        _ai        = ai;
        _configs   = configs;
        _vfs       = vfs;
        Companions = new FileCompanions(shell);
        Operations = new FileOperationQueue(shell, vfs, Companions);
        Registry   = new FileSystemFeatureRegistry(shell, ai, configs, vfs, Operations, Companions, new ShellDiscoveredTypes(shell));
        History    = new BrowsingHistory(shell, configs);
        ThisPc     = new ThisPcFileSystemProvider(shell, vfs, Registry);
        Disks      = new WindowsFileSystemProvider(shell, vfs, Registry, Companions);
        FileSystems = new RuntimeFileSystems(() => [ThisPc, Disks], new ShellFilePaneHost(shell), new VfsPlaces(vfs, shell));

        shell.FileSystems.Returns(FileSystems);
        // This PC lists its places on the shell's thread; a test has none of its own, so the work runs where it is asked.
        shell.RunOnUiAsync(Arg.Any<Func<Task<IReadOnlyList<FilePaneItem>>>>())
             .Returns(call => call.Arg<Func<Task<IReadOnlyList<FilePaneItem>>>>()());
    }

    public FileCompanions Companions { get; }

    public FileOperationQueue Operations { get; }

    public FileSystemFeatureRegistry Registry { get; }

    /// <summary>What the runtime's tabs remember of the reader's browsing.</summary>
    public BrowsingHistory History { get; }

    /// <summary>This PC, as the browser publishes it.</summary>
    public ThisPcFileSystemProvider ThisPc { get; }

    /// <summary>This computer's places, as the browser publishes them.</summary>
    public WindowsFileSystemProvider Disks { get; }

    /// <summary>The runtime's providers as one.</summary>
    public RuntimeFileSystems FileSystems { get; }

    /// <summary>A browser tab opened on <paramref name="folder"/>.</summary>
    public FileSystemViewModel Browse(string folder)
        => new(folder, _shell, _ai, _configs, _vfs, Registry, Operations, Companions, History);

    /// <summary>A browser tab opened on This PC.</summary>
    public FileSystemViewModel ThisPcTab()
        => FileSystemViewModel.CreateThisPc(_shell, _ai, _configs, _vfs, Registry, Operations, Companions, History);

    /// <summary>A tab's model on this runtime, with no view-model over it and nowhere opened yet.</summary>
    public FileSystemModel OpenModel() => new(_shell, _configs, _vfs, Registry, Operations, Companions, History);
}
