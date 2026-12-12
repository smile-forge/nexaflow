using Nexaflow.Features.Dotnet.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the file pane over a .NET project, with the tools the dotnet viewlet adds, and the viewlet's buttons beside them.
/// The project is the test's own (<see cref="DotnetFixture"/>), built by this machine's SDK with nothing fetched.
/// </summary>
[TestClass]
[DoNotParallelize]
public class DotnetAgentTests
{
    private const string Viewlet = "tool:viewlet:DotnetViewletViewModel/";

    /// <summary>A command of the SDK's can take this many turns of 25 ms: a first build on a cold machine.</summary>
    private const int SdkTurns = 4800;

    private static void On(Func<OpenedPage, DotnetFixture, Task> body, bool withAPackage = false)
    {
        using var project = new DotnetFixture(withAPackage);
        AgentTest.OnUi(PageSamples.DotnetProject(project.Folder), async page =>
        {
            try { await body(page, project); }
            finally { Dotnet(page).CancelPending(); }
        });
    }

    private static DotnetViewletViewModel Dotnet(OpenedPage page) => page.Viewlet<DotnetViewletViewModel>();

    private static Task SettledAsync(OpenedPage page) =>
        page.SettleUntilAsync(() => Dotnet(page) is { IsBusy: false, Outcome: not VerbOutcome.None }, "the command ends", SdkTurns);

    /// <summary>What a button of the viewlet leaves and what the tool of the same verb leaves, each over a project of its own.</summary>
    private static void Parity(string button, string tool, Func<DotnetFixture, bool> done, string? first = null)
    {
        On(async (page, project) =>
        {
            if (first is not null) await Dotnet(page).RunVerbAsync(first);
            page.Press(button);
            await SettledAsync(page);
            Assert.AreEqual(VerbOutcome.Succeeded, Dotnet(page).Outcome, button);
            Assert.IsTrue(done(project), $"after {button}");
        });
        On(async (page, project) =>
        {
            if (first is not null) await Dotnet(page).RunVerbAsync(first);
            var run = await page.CalledAsync(tool);
            run.AssertCalledOnce(tool);
            Assert.AreEqual(VerbOutcome.Succeeded, Dotnet(page).Outcome, tool);
            Assert.IsTrue(done(project), $"after {tool}");
        });
    }

    [TestMethod]
    [AgentCovers("open:viewlet:DotnetViewletViewModel")]
    [CoversNode("dotnet-ai-context")]
    public void TheModelIsToldWhatWouldBeBuilt() => On(async (page, _) =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A project."));

        var told = Dotnet(page).GetContext();
        StringAssert.Contains(asked.Instructions(), told.Trim(), "what the viewlet says of the folder, whole");
        StringAssert.Contains(told, ".NET: target 'Widgets");
    });

    [TestMethod]
    [AgentCovers(Viewlet + "dotnet_restore")]
    [AgentCovers(Viewlet + "dotnet_check_outdated_packages")]
    [CoversNode("dotnet-ai-act-dotnet-restore")]
    [CoversNode("dotnet-ai-act-dotnet-check-outdated-packages")]
    public void Restoring_ThenChecking_NamesThePackageThatHasANewerVersion() => On(async (page, project) =>
    {
        await page.AskedFirstAsync("dotnet_restore", null, () => !File.Exists(project.Assets));
        Assert.IsTrue(File.Exists(project.Assets));

        var outdated = await page.AnsweredAsync("dotnet_check_outdated_packages");

        StringAssert.Contains(outdated, $"{DotnetFixture.Package}: 1.0.0 → 2.0.0");
        await page.SettleUntilAsync(() => Dotnet(page).HasUpdates, "the viewlet checks what it has restored", SdkTurns);
        StringAssert.Contains(Dotnet(page).GetContext(), "1 package update(s) available.");
    }, withAPackage: true);

    [TestMethod]
    [AgentCovers(Viewlet + "dotnet_build")]
    [CoversNode("dotnet-ai-act-dotnet-build")]
    public void Build_AsksFirst_ThenBuildsTheProject() => On(async (page, project) =>
    {
        var answer = await page.AskedFirstAsync("dotnet_build", null, () => !File.Exists(project.Assembly));

        StringAssert.Contains(answer, "Build succeeded");
        Assert.IsTrue(File.Exists(project.Assembly));
    });

    [TestMethod]
    [AgentCovers(Viewlet + "dotnet_build")]
    [CoversNode("dotnet-ai-act-dotnet-build")]
    public void Build_ThatFails_TellsTheModelWhy() => On(async (page, project) =>
    {
        project.Write("Broken.cs", "namespace Contoso;\n\npublic class Broken {\n");

        var run = await page.CalledAsync("dotnet_build");

        run.AssertCalledOnce("dotnet_build");
        StringAssert.Contains(run.AnswerToStep(0), "error CS1513");
        Assert.AreEqual(VerbOutcome.Failed, Dotnet(page).Outcome);
    });

    [TestMethod]
    [AgentCovers(Viewlet + "dotnet_test")]
    [CoversNode("dotnet-ai-act-dotnet-test")]
    public void Test_AsksFirst_ThenRunsTheProjectsTests() => On(async (page, project) =>
    {
        await page.AskedFirstAsync("dotnet_test", null, () => !File.Exists(project.Tested));

        Assert.IsTrue(File.Exists(project.Tested));
        Assert.AreEqual(VerbOutcome.Succeeded, Dotnet(page).Outcome);
    });

    [TestMethod]
    [AgentCovers(Viewlet + "dotnet_clean")]
    [CoversNode("dotnet-ai-act-dotnet-clean")]
    public void Clean_AsksFirst_ThenRemovesWhatWasBuilt() => On(async (page, project) =>
    {
        await Dotnet(page).RunVerbAsync("build");

        await page.AskedFirstAsync("dotnet_clean", null, () => File.Exists(project.Assembly));

        Assert.IsFalse(File.Exists(project.Assembly));
    });

    [TestMethod]
    [AgentCovers("action:Dotnet/Dotnet_RestoreButton")]
    [CoversNode("dotnet-ai-act-dotnet-restore")]
    public void TheRestoreButton_DoesWhatTheRestoreToolDoes() => Parity("Dotnet_RestoreButton", "dotnet_restore", project => File.Exists(project.Assets));

    [TestMethod]
    [AgentCovers("action:Dotnet/Dotnet_BuildButton")]
    [CoversNode("dotnet-ai-act-dotnet-build")]
    public void TheBuildButton_DoesWhatTheBuildToolDoes() => Parity("Dotnet_BuildButton", "dotnet_build", project => File.Exists(project.Assembly));

    [TestMethod]
    [AgentCovers("action:Dotnet/Dotnet_TestButton")]
    [CoversNode("dotnet-ai-act-dotnet-test")]
    public void TheTestButton_DoesWhatTheTestToolDoes() => Parity("Dotnet_TestButton", "dotnet_test", project => File.Exists(project.Tested));

    [TestMethod]
    [AgentCovers("action:Dotnet/Dotnet_CleanButton")]
    [CoversNode("dotnet-ai-act-dotnet-clean")]
    public void TheCleanButton_DoesWhatTheCleanToolDoes() =>
        Parity("Dotnet_CleanButton", "dotnet_clean", project => !File.Exists(project.Assembly), first: "build");
}
