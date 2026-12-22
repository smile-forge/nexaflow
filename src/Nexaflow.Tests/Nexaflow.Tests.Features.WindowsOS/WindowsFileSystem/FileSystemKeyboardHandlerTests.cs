using Nexaflow.IO.Common;
using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Interaction;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// Shift+Enter opens the selected entry — the keyboard equivalent of double-clicking its row. Plain Enter
/// deliberately does nothing here: the AI input normally holds focus and owns that key, so the binding is
/// Shift-modified. Open acts on exactly one entry, mirroring a double-click.
/// </summary>
[TestClass]
[CoversNode("winfs-keyboard-open")]
public class FileSystemKeyboardHandlerTests
{
    private string _scratch = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = Path.Combine(TestTemp.Root, $"fskeys_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_scratch);
    }

    [TestCleanup]
    public async Task RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    private async Task<FileSystemViewModel> AtScratchAsync()
    {
        var shell = Substitute.For<IShellServices>();
        var ai    = Substitute.For<IAIService>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());

        var vm = new FileBrowserRuntime(shell, ai, new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance).Browse(_scratch);
        await vm.Browsing;
        return vm;
    }

    /// <summary>A directory entry is the deterministic case: OpenEntry navigates rather than dispatching to
    /// the default-open resolver, so the effect is observable without the shell actually launching a viewer.</summary>
    private FilePaneItem Subfolder(string name)
    {
        var path = Path.Combine(_scratch, name);
        Directory.CreateDirectory(path);
        return new FilePaneItem { Name = name, Path = path, IsFolder = true };
    }

    [TestMethod]
    public void ShiftEnter_isOffered_forASingleSelection() => AsyncPump.Run(async () =>
    {
        var vm = await AtScratchAsync();
        vm.Model.Pane.Selection = [Subfolder("one")];

        Assert.IsTrue(new FileSystemKeyboardHandler(vm).CanProcessKey(ConsoleKey.Enter, KeyModifiers.Shift));
    });

    [TestMethod]
    public void ShiftEnter_isNotOffered_withNoSelection() => AsyncPump.Run(async () =>
    {
        var vm = await AtScratchAsync();
        vm.Model.Pane.Selection = [];

        Assert.IsFalse(new FileSystemKeyboardHandler(vm).CanProcessKey(ConsoleKey.Enter, KeyModifiers.Shift));
    });

    [TestMethod]
    public void ShiftEnter_isNotOffered_forAMultiSelection() => AsyncPump.Run(async () =>
    {
        var vm = await AtScratchAsync();
        vm.Model.Pane.Selection = [Subfolder("one"), Subfolder("two")];

        Assert.IsFalse(new FileSystemKeyboardHandler(vm).CanProcessKey(ConsoleKey.Enter, KeyModifiers.Shift),
            "Open mirrors a double-click, which acts on exactly one row.");
    });

    [TestMethod]
    public void PlainEnter_isNeverClaimed_soTheAiInputKeepsIt() => AsyncPump.Run(async () =>
    {
        var vm = await AtScratchAsync();
        vm.Model.Pane.Selection = [Subfolder("one")];

        Assert.IsFalse(new FileSystemKeyboardHandler(vm).CanProcessKey(ConsoleKey.Enter, KeyModifiers.None));
    });

    [TestMethod]
    public void ShiftEnter_opensTheSelectedFolder_byNavigatingToIt() => AsyncPump.Run(async () =>
    {
        var vm = await AtScratchAsync();
        var target = Subfolder("target");
        vm.Model.Pane.Selection = [target];

        Assert.IsTrue(new FileSystemKeyboardHandler(vm).ProcessKey(ConsoleKey.Enter, KeyModifiers.Shift));
        await vm.Browsing;
        Assert.AreEqual(target.Path, vm.CurrentPath,
            "Shift+Enter must route through OpenEntryCommand, which navigates into a selected folder.");
    });
}
