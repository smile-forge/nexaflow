using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem.Model;

/// <summary>
/// A file-system tab's model as a test opens it, with no view-model over it: on a shell that discovers no actions, a scratch
/// folder of its own, and the runtime's services one each.
/// </summary>
internal static class ModelHarness
{
    /// <summary>A shell that discovers nothing, so the model's actions are only those the feature builds in.</summary>
    public static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());
        return shell;
    }

    /// <summary>A shell that discovers the actions of the assemblies <paramref name="fromAssembliesOf"/> are in — the feature's own, and
    /// a viewer's — for a test of what a selection is offered.</summary>
    public static IShellServices ShellOffering(params Type[] fromAssembliesOf)
    {
        var shell = Shell();
        var types = fromAssembliesOf.Select(type => type.Assembly).Distinct().SelectMany(assembly => assembly.GetTypes())
                                    .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(ICacheable).IsAssignableFrom(type))
                                    .ToArray();
        shell.DiscoverImplementations<IFileAction>().Returns([.. types.Where(typeof(IFileAction).IsAssignableFrom)]);
        shell.DiscoverImplementations<IFolderAction>().Returns([.. types.Where(typeof(IFolderAction).IsAssignableFrom)]);
        return shell;
    }

    /// <summary>A model opened on <paramref name="folder"/>, once it has arrived there and read it — through <paramref name="vfs"/>, or
    /// the process's own file system.</summary>
    public static async Task<FileSystemModel> AtAsync(string folder, IShellServices? shell = null, IVirtualFileSystem? vfs = null)
    {
        var model = Runtime(shell, vfs).OpenModel();
        model.Navigation.StartAt(folder);
        await model.Navigation.Browsing;
        await model.Listing.EntriesLoaded;
        return model;
    }

    /// <summary>A model opened on This PC, once it has listed its places.</summary>
    public static async Task<FileSystemModel> ThisPcAsync(IShellServices? shell = null)
    {
        var model = Runtime(shell).OpenModel();
        await model.Navigation.StartAtHome();
        await model.Listing.EntriesLoaded;
        return model;
    }

    /// <summary>A fresh empty folder under the test temp root.</summary>
    public static string Scratch()
    {
        var dir = Path.Combine(TestTemp.Root, "nexafs_model_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static FileBrowserRuntime Runtime(IShellServices? shell, IVirtualFileSystem? vfs = null)
        => new(shell ?? Shell(), Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(), vfs ?? VirtualFileSystem.Instance);
}
