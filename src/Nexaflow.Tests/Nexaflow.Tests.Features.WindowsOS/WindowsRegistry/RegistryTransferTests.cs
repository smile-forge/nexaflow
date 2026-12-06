using System.IO;
using Microsoft.Win32;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsRegistry.Model;
using Nexaflow.Features.WindowsRegistry.Services;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.WindowsRegistry;

/// <summary>
/// A key through a <c>.reg</c> file and back, by Windows' own reg.exe: exported, deleted, imported, and there again with
/// its values — in this process, never asking for elevation, since HKCU is the user's. Runs under a private, per-test
/// <c>HKCU\Software\Nexaflow.Tests\{guid}</c>, deleted in cleanup with the file.
/// </summary>
[TestClass]
[CoversNode("registry-export")]
public class RegistryTransferTests
{
    private string _sub = "";
    private string _file = "";

    [TestInitialize]
    public void Setup()
    {
        _sub  = $@"Software\Nexaflow.Tests\{Guid.NewGuid():N}";
        _file = TestTemp.CreateFile(".reg");
        using var key = Registry.CurrentUser.CreateSubKey(_sub);
        key.SetValue("Keep", "kept");
        key.SetValue("Lines", new[] { "a", "b" }, RegistryValueKind.MultiString);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(_sub, throwOnMissingSubKey: false); } catch { }
        try { File.Delete(_file); } catch { }
    }

    [TestMethod]
    [CoversNode("registry-import")]
    public async Task AnExportedKey_ImportsBack_AfterItIsDeleted()
    {
        var shell    = Substitute.For<IShellServices>();
        var transfer = new RegistryTransfer(shell);
        var key      = new RegistryKeyPath(RegistryRoot.CurrentUser, _sub);

        Assert.AreEqual(0, await transfer.ExportAsync(key, _file, CancellationToken.None), "reg.exe export succeeded");
        Assert.IsTrue(new FileInfo(_file).Length > 0, "the key was written to the file");

        Registry.CurrentUser.DeleteSubKeyTree(_sub);
        Assert.IsTrue((await transfer.ImportAsync(_file, CancellationToken.None)).Succeeded);

        using var back = Registry.CurrentUser.OpenSubKey(_sub);
        Assert.IsNotNull(back, "the key is back");
        Assert.AreEqual("kept", back.GetValue("Keep"));
        CollectionAssert.AreEqual(new[] { "a", "b" }, (string[])back.GetValue("Lines")!);
        await shell.DidNotReceive().RunElevatedAsync(Arg.Any<ElevatedRequest>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task ExportingAKeyThatIsNotThere_SaysSo()
    {
        var transfer = new RegistryTransfer(Substitute.For<IShellServices>());
        var missing  = new RegistryKeyPath(RegistryRoot.CurrentUser, _sub + @"\NoSuchKey");

        Assert.AreNotEqual(0, await transfer.ExportAsync(missing, _file, CancellationToken.None));
    }
}
