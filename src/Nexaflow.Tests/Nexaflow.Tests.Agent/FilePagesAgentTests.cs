using System.Text.Json.Nodes;

using Nexaflow.Features.Common;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A folder open in a tab gives the assistant each file in it, or under it, through the file's own page: the page a double-click
/// opens it in, made without a tab, with the tools a tab of it would give. Markdown notes are worked on in the Writing page, whose
/// own find-and-replace and save are what the model uses. Nothing above the folder is reached, and edits the run leaves unsaved
/// are told of once and then discarded.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-file-system-ai-act-file-pages")]
public class FilePagesAgentTests
{
    private sealed record Folder(string Path, string Notes, string Below, string Above);

    /// <summary>A folder holding a note and a note in a folder below it, with a note beside the folder, above what the tab shows;
    /// its page the one tab of a window.</summary>
    private static void OnFolder(Func<OpenedPage, FakeWindowHost, Folder, Task> body) => UiTurns.OnUi(async () =>
    {
        var parent = TestTemp.CreateSubdirectory("agent-file-pages-").FullName;
        var path   = Directory.CreateDirectory(Path.Combine(parent, "notes")).FullName;
        var folder = new Folder(path, Path.Combine(path, "a.md"), Path.Combine(path, "below", "b.md"), Path.Combine(parent, "above.md"));
        Directory.CreateDirectory(Path.GetDirectoryName(folder.Below)!);
        File.WriteAllText(folder.Notes, "The cat sat on the mat.\n");
        File.WriteAllText(folder.Below, "A cat ran by.\n");
        File.WriteAllText(folder.Above, "The cat stayed out.\n");

        var (runtime, window) = AgentTest.Windowed();
        using var page = await OpenedPage.OpenAsync(PageSamples.Folder(path), runtime);
        window.AddTab(page.Page);
        window.ActiveTab = page.Page;
        await body(page, window, folder);
    });

    private static JsonObject CatToDog(params string[] files) => new()
    {
        ["tool"]      = "replace_all",
        ["arguments"] = new JsonObject { ["find"] = "cat", ["replace"] = "dog" },
        ["files"]     = new JsonArray([.. files.Select(f => (JsonNode)f)]),
    };

    [TestMethod]
    [AgentCovers("tool:files/file_tools")]
    [AgentCovers("ai:win-file-system-ai-act-file-tools")]
    [AgentCovers("ai:win-file-system-ai-act-screen-tools")]
    [CoversNode("win-file-system-ai-act-file-tools")]
    [CoversNode("win-file-system-ai-act-screen-tools")]
    public void TheToolsOfAFilesOwnPage_AreListed_WithoutATabOpened() => OnFolder(async (page, window, _) =>
    {
        var answer = await page.AnsweredAsync("file_tools", new JsonObject { ["file"] = "a.md" });

        StringAssert.Contains(answer, "'a.md' opens in a Writing page");
        StringAssert.Contains(answer, "- replace_all (asks the user first)");
        StringAssert.Contains(answer, "- save_file");
        StringAssert.Contains(answer, "find (string, required)");
        Assert.IsFalse(answer.Contains("copy_visible_text"), "nothing draws the page, so there is nothing on screen to copy");
        Assert.AreEqual(1, window.Tabs.Count, "the file's page is made without a tab");
    });

    [TestMethod]
    [AgentCovers("tool:files/use_file_tool")]
    [AgentCovers("tool:files/save_edits")]
    [AgentCovers("ai:win-file-system-ai-act-use-file-tool")]
    [AgentCovers("ai:win-file-system-ai-act-save-edits")]
    [CoversNode("win-file-system-ai-act-use-file-tool")]
    [CoversNode("win-file-system-ai-act-save-edits")]
    public void APagesToolIsUsedOnEachFile_InTheFolderAndBelow_ApprovedOnce_ThenSaved() => OnFolder(async (page, window, folder) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("use_file_tool", CatToDog("a.md", Path.Combine("below", "b.md")).ToJsonString()),
            1 => ScriptedLlmProvider.ToolBlock("save_edits", "{}"),
            _ => "Done.",
        }, "use_file_tool", "save_edits");

        var run = await page.AskAsync("Make every cat a dog in these notes.", model);

        StringAssert.Contains(run.AnswerToStep(0), "replace_all on 2 files, 2 done");
        Assert.AreEqual("The dog sat on the mat.\n", File.ReadAllText(folder.Notes));
        Assert.AreEqual("A dog ran by.\n", File.ReadAllText(folder.Below));
        Assert.AreEqual(2, run.Approver.BatchRequests, "the files are changed on one approval, and saved on one");
        Assert.AreEqual("Done.", run.Response?.Text, "saved, nothing is left to tell of");
        Assert.AreEqual(1, window.Tabs.Count);
    });

    [TestMethod]
    [CoversNode("win-file-system-ai-act-use-file-tool")]
    public void AFileAboveTheFolder_IsRefused_AndLeftAsItWas() => OnFolder(async (page, window, folder) =>
    {
        var listed = await page.AnsweredAsync("file_tools", new JsonObject { ["file"] = Path.Combine("..", "above.md") });
        var run    = await page.CalledAsync("use_file_tool", CatToDog(folder.Above));

        StringAssert.Contains(listed, "outside this tab's folder");
        StringAssert.Contains(run.AnswerToStep(0), "outside this tab's folder");
        Assert.AreEqual("The cat stayed out.\n", File.ReadAllText(folder.Above));
        Assert.AreEqual(1, window.Tabs.Count);
    });

    [TestMethod]
    [CoversNode("win-file-system-ai-act-use-file-tool")]
    public void AFileOpenInATab_IsWorkedOnInThatTab_AndItsEditsStayThere() => OnFolder(async (page, window, folder) =>
    {
        var answer = await ((IFilePageSource)page.ViewModel).PageForFileAsync("a.md", CancellationToken.None);
        page.Runtime.ShellServices.OpenTab(answer.Page!.PageKind, answer.Page.Parameters);
        await page.SettleUntilAsync(() => window.Tabs.Count == 2, "the note is opened in a tab");
        var tab = window.Tabs.Single(t => t != page.Page);

        var run = await page.CalledAsync("use_file_tool", CatToDog("a.md"));

        run.AssertCalledOnce("use_file_tool");
        Assert.IsTrue(tab.ViewModel is IEditedPage { HoldsUnsavedEdits: true }, "the tab's own page was changed");
        Assert.AreEqual(2, window.Tabs.Count, "no second copy of the note is made");
        Assert.AreEqual("The cat sat on the mat.\n", File.ReadAllText(folder.Notes), "the tab's edits are the user's to save");
    });

    [TestMethod]
    [AgentCovers("ai:win-file-system-ai-act-unsaved-edits")]
    [CoversNode("win-file-system-ai-act-unsaved-edits")]
    public void EditsLeftUnsaved_AreToldOfOnce_ThenDiscarded_AndTheAnswerNamesThem() => OnFolder(async (page, window, folder) =>
    {
        var told  = string.Empty;
        var model = ModelPlays.Deciding((step, said) =>
        {
            if (step == 2) told = said;
            return step == 0 ? ScriptedLlmProvider.ToolBlock("use_file_tool", CatToDog("a.md").ToJsonString()) : "Done.";
        }, "use_file_tool");

        var run = await page.AskAsync("Make the cat a dog.", model);

        StringAssert.Contains(told, "UNSAVED EDITS");
        StringAssert.Contains(told, "'a.md'");
        Assert.AreEqual(3, run.Steps, "told once, the model finishes again, and is not told twice");
        StringAssert.Contains(run.Response?.Text, "a.md");
        StringAssert.Contains(run.Response?.Text, "discarded");
        Assert.AreEqual("The cat sat on the mat.\n", File.ReadAllText(folder.Notes));
        Assert.AreEqual(1, window.Tabs.Count);
    });

    [TestMethod]
    [AgentCovers("tool:files/show_edits")]
    [AgentCovers("ai:win-file-system-ai-act-show-edits")]
    [CoversNode("win-file-system-ai-act-show-edits")]
    public void EditsShown_OpenInATabOfTheirOwn_StillUnsaved_AndAreNotDiscarded() => OnFolder(async (page, window, folder) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("use_file_tool", CatToDog("a.md").ToJsonString()),
            1 => ScriptedLlmProvider.ToolBlock("show_edits", "{}"),
            _ => "Done.",
        }, "use_file_tool", "show_edits");

        var run = await page.AskAsync("Change the cat to a dog, and let me look before it is saved.", model);
        await page.SettleUntilAsync(() => window.Tabs.Count == 2, "the edited note is shown in a tab");

        Assert.AreEqual("Done.", run.Response?.Text, "nothing shown is discarded");
        Assert.IsTrue(window.Tabs.Single(t => t != page.Page).ViewModel is IEditedPage { HoldsUnsavedEdits: true });
        Assert.AreEqual("The cat sat on the mat.\n", File.ReadAllText(folder.Notes));
    });
}
