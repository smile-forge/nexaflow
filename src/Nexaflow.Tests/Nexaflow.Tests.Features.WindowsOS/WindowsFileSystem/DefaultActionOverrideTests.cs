using System.IO;
using Nexaflow.Features.Text.FileActions;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Features.WindowsFileSystem.Model;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// What a double-click does once Options says how a type opens: the viewer the Default Actions editor offered, chosen over what the
/// file would open as on its own — text and bytes included, which the editor offers for every type, whatever claims it.
/// </summary>
[TestClass]
[DoNotParallelize]   // mutates the process-wide FileMapManager.Instance and DefaultActionRegistry.Instance
[CoversNode("winfs-open-entry")]
public class DefaultActionOverrideTests
{
    private string _scratch = string.Empty;

    [ClassInitialize]
    public static void SeedTheFileMap(TestContext _) =>
        FileMapManager.Instance.Initialize(baseDir: Path.Combine(TestTemp.Root, "nexa-override-filemap-" + Guid.NewGuid().ToString("N")));

    [TestInitialize]
    public void CreateScratch() => _scratch = ModelHarness.Scratch();

    [TestCleanup]
    public void Clean()
    {
        DefaultActionRegistry.Instance.Update(new DefaultActionsConfig());
        try { Directory.Delete(_scratch, recursive: true); } catch { }
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AType_NothingClaims_SetToOpenAsText_OpensAsText() => AsyncPump.Run(async () =>
    {
        var file = Path.Combine(_scratch, "notes.journeyx");
        File.WriteAllBytes(file, [0, 1, 2, 3, 0, 255, 0, 7]);
        DefaultActionRegistry.Instance.Update(new DefaultActionsConfig
        {
            Overrides = [new DefaultActionOverride { Extension = "journeyx", Kind = DefaultActionKind.InternalViewer, TargetId = "/text", Label = "Text" }],
        });
        var model = await ModelHarness.AtAsync(_scratch, ModelHarness.ShellOffering(typeof(ShowTextAction)));

        var chosen = await new DefaultFileOpener(model.Registry).ChooseAsync(file);

        Assert.IsInstanceOfType<DefaultOpening.ByAction>(chosen, "a type set to open as text opens in a viewer of the app's own");
        Assert.IsInstanceOfType<ShowTextAction>(((DefaultOpening.ByAction)chosen).Action, "the text viewer the editor offered, though the file holds bytes");
        Assert.IsTrue(chosen.IsOverride, "chosen because Options said so");
    });
}
