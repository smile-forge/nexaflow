using Nexaflow.IO.Common;
using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

[TestClass]
[CoversNode("winfs-path-query")]
public class FileSystemQueryHandlerTests
{
    private static (IShellServices Shell, IAIService Ai, IReadOnlyDictionary<Type, IFeatureConfig> Configs) Deps()
    {
        var shell = Substitute.For<IShellServices>();
        var ai    = Substitute.For<IAIService>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());
        return (shell, ai, new Dictionary<Type, IFeatureConfig>());
    }

    private static async Task<FileSystemViewModel> AtPathAsync(string path)
    {
        var (shell, ai, configs) = Deps();
        var vm = new FileBrowserRuntime(shell, ai, configs, VirtualFileSystem.Instance).Browse(path);
        await vm.Browsing;
        await vm.EntriesLoaded;   // the handler reads the listing, which arrives after the browse
        return vm;
    }

    private static string TempDir()
    {
        var dir = Path.Combine(TestTemp.Root, "nexafsq_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ── CanProcess ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void CanProcess_RelativePathWithSpaces_ThatExists_IsAccepted() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "My Stuff"));
            var vm = await AtPathAsync(dir);

            var score = new FileSystemQueryHandler().CanProcess("My Stuff", false, vm);

            Assert.IsTrue(score > 0f, "an existing relative folder with a space should be handled");
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_RelativePathNoSpaces_ThatExists_IsAccepted() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "src"));
            var vm = await AtPathAsync(dir);

            Assert.IsTrue(new FileSystemQueryHandler().CanProcess("src", false, vm) > 0f);
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_RelativePath_ThatDoesNotExist_IsRejected() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            var vm = await AtPathAsync(dir);

            // Real folder name shape, but nothing on disk — must not be claimed.
            Assert.AreEqual(0f, new FileSystemQueryHandler().CanProcess("no such folder", false, vm));
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_Wildcard_IsRejected() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "logs"));
            var vm = await AtPathAsync(dir);

            Assert.AreEqual(0f, new FileSystemQueryHandler().CanProcess("logs\\*.txt", false, vm));
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_AWholePath_IsAccepted_WhateverDriveTheTabIsRootedOn() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            var vm = await AtPathAsync(dir);
            var other = char.ToUpperInvariant(dir[0]) == 'Q' ? 'R' : 'Q';

            Assert.IsTrue(new FileSystemQueryHandler().CanProcess($@"{other}:\Music\Old", false, vm) >= 0.9f, "another drive");
            Assert.IsTrue(new FileSystemQueryHandler().CanProcess(@"\\nas\share\Music", false, vm) >= 0.9f, "a share");
            Assert.AreEqual(0f, new FileSystemQueryHandler().CanProcess("/Music", false, vm), "a page's name is not a path");
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_ThisPcMode_RelativePath_IsRejected()
    {
        var (shell, ai, configs) = Deps();
        var vm = new FileBrowserRuntime(shell, ai, configs, VirtualFileSystem.Instance).ThisPcTab();

        // No folder root to resolve against.
        Assert.AreEqual(0f, new FileSystemQueryHandler().CanProcess("anything", false, vm));
    }

    // ── CanProcess: the ">" prefix forces navigation ───────────────────────────

    [TestMethod]
    public void CanProcess_Prefixed_NonExistentRelativePath_IsClaimed() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            var vm = await AtPathAsync(dir);

            // Un-prefixed this scores 0 (see above); typed as ">no such folder" the user forced navigation,
            // so the handler must take it and let ProcessAsync report the bad path.
            Assert.IsTrue(new FileSystemQueryHandler().CanProcess("no such folder", true, vm) > 0f);
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_Prefixed_Wildcard_IsClaimed() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "logs"));
            var vm = await AtPathAsync(dir);

            // The wildcard rule yields to the search handlers on bare input only — ">" overrides it.
            Assert.IsTrue(new FileSystemQueryHandler().CanProcess("logs\\*.txt", true, vm) > 0f);
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_Prefixed_EmptyInput_IsRejected() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            Assert.AreEqual(0f, new FileSystemQueryHandler().CanProcess("   ", true, await AtPathAsync(dir)));
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void CanProcess_Prefixed_WrongPage_IsStillRejected()
        => Assert.AreEqual(0f, new FileSystemQueryHandler().CanProcess("C:\\", true, null));

    // ── ProcessAsync ───────────────────────────────────────────────────────────

    [TestMethod]
    public void ProcessAsync_RelativePathWithSpaces_NavigatesIntoIt() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            var target = Path.Combine(dir, "My Stuff");
            Directory.CreateDirectory(target);
            var vm = await AtPathAsync(dir);

            var error = await new FileSystemQueryHandler().ProcessAsync("My Stuff", false, vm);

            Assert.IsNull(error, "navigation should succeed without an error message");
            Assert.AreEqual(Path.GetFullPath(target), Path.GetFullPath(vm.CurrentPath));
        }
        finally { Directory.Delete(dir, recursive: true); }
    });

    [TestMethod]
    public void ProcessAsync_RelativePath_ThatDoesNotExist_ReturnsNotFound() => AsyncPump.Run(async () =>
    {
        var dir = TempDir();
        try
        {
            var vm = await AtPathAsync(dir);

            var error = await new FileSystemQueryHandler().ProcessAsync("no such folder", false, vm);

            Assert.IsNotNull(error);
            StringAssert.Contains(error, "not found");
        }
        finally { Directory.Delete(dir, recursive: true); }
    });
}
