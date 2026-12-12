using System.Text.Json.Nodes;

using Nexaflow.Features.WindowsFileSystem.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the file pane, over a folder of the test's own — <c>notes.txt</c>, <c>readme.md</c>, and the folders <c>old</c> and <c>inbox</c> —
/// so that what the model changes is changed there and nowhere else: what the model is told of the folder, that each tool reads or changes
/// it as it says, and that a tool which changes it asks first, and does nothing when the user says no.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-file-system-ai-act")]
public class FileSystemAgentTests
{
    /// <summary>A folder of the test's own, with something in it to read and something to change.</summary>
    private static string Folder()
    {
        var folder = TestTemp.CreateSubdirectory("agent-files").FullName;
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "alpha\nbeta\ngamma\n");
        File.WriteAllText(Path.Combine(folder, "readme.md"), "# Readme\n");
        Directory.CreateDirectory(Path.Combine(folder, "old"));
        Directory.CreateDirectory(Path.Combine(folder, "inbox"));
        File.WriteAllText(Path.Combine(folder, "inbox", "todo.txt"), "one\n");
        return folder;
    }

    private static PageSample Over(string folder) =>
        new("FileSystem", new Dictionary<string, string> { ["mode"] = "path", ["path"] = folder });

    private static void OnUi(Func<OpenedPage, string, Task> body)
    {
        var folder = Folder();
        AgentTest.OnUi(Over(folder), page => body(page, folder));
    }

    private static FileSystemViewModel ModelOf(OpenedPage page) => (FileSystemViewModel)page.ViewModel;

    /// <summary>The page lists again what a tool changed: the folder is read once more, off the UI thread.</summary>
    private static Task Lists(OpenedPage page, string name) =>
        page.SettleUntilAsync(() => page.Context.Contains(name), $"the folder lists {name}");

    [TestMethod]
    [AgentCovers("context:FileSystem")]
    [CoversNode("win-file-system-ai-context")]
    public void TheModelIsToldWhichFolderIsOpen_WhatIsInIt_AndWhatTheUserHasSelected() => OnUi(async (page, folder) =>
    {
        var asked = await page.AskAsync("What is here?", ModelPlays.Answering("A folder."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, $"File browser at '{folder}'");
        StringAssert.Contains(told, "Folders (2): ", "the entries are named, not only counted");
        StringAssert.Contains(told, "old");
        StringAssert.Contains(told, "inbox");
        StringAssert.Contains(told, "Files (2): ");
        StringAssert.Contains(told, "notes.txt");
        StringAssert.Contains(told, "readme.md");
        Assert.IsFalse(told.Contains("Selected:"), "nothing is selected");
        Assert.IsFalse(told.Contains("(still listing)"), "the model is not asked about a folder not yet read");

        // What the user does to the page is what the model is told next: a file chosen in the pane.
        var notes = ModelOf(page).Model.Listing.Entries.First(entry => entry.Name == "notes.txt");
        ModelOf(page).Model.Pane.Selection = [notes];
        page.Settle();

        var afterwards = await page.AskAsync("And this?", ModelPlays.Answering("The notes."));

        StringAssert.Contains(afterwards.Instructions(), "Selected: notes.txt");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/get_file_list")]
    [CoversNode("win-file-system-ai-act-get-file-list")]
    public void GetFileList_ListsTheFolder_OrAFolderInIt() => OnUi(async (page, folder) =>
    {
        var here = await page.CalledAsync("get_file_list");
        here.AssertCalledOnce("get_file_list");
        StringAssert.Contains(here.AnswerToStep(0), "[file] notes.txt");
        StringAssert.Contains(here.AnswerToStep(0), "[dir]  old");

        var inbox = await page.CalledAsync("get_file_list", new JsonObject { ["path"] = "inbox" });
        StringAssert.Contains(inbox.AnswerToStep(0), "[file] todo.txt");
        Assert.AreEqual(folder, ModelOf(page).CurrentPath, "asking about a folder does not open it");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/find_files_by_name")]
    [CoversNode("win-file-system-ai-act-find-files-by-name")]
    public void FindFilesByName_FindsWhatMatches_AlsoInTheFoldersBelow() => OnUi(async (page, folder) =>
    {
        var run = await page.CalledAsync("find_files_by_name", new JsonObject { ["pattern"] = "*.txt", ["recursive"] = true });

        run.AssertCalledOnce("find_files_by_name");
        StringAssert.Contains(run.AnswerToStep(0), "notes.txt");
        StringAssert.Contains(run.AnswerToStep(0), Path.Combine("inbox", "todo.txt"));
        Assert.IsFalse(run.AnswerToStep(0).Contains("readme.md"), "only what matches");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/get_file_contents")]
    [CoversNode("win-file-system-ai-act-get-file-contents")]
    public void GetFileContents_GivesTheModelTheLinesAsked() => OnUi(async (page, folder) =>
    {
        var run = await page.CalledAsync("get_file_contents", new JsonObject { ["name"] = "notes.txt", ["start_line"] = 2, ["end_line"] = 3 });

        run.AssertCalledOnce("get_file_contents");
        StringAssert.Contains(run.AnswerToStep(0), "notes.txt lines 2-3:");
        StringAssert.Contains(run.AnswerToStep(0), "beta");
        StringAssert.Contains(run.AnswerToStep(0), "gamma");
        Assert.IsFalse(run.AnswerToStep(0).Contains("alpha"), "only the lines asked for");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/get_line_count")]
    [CoversNode("win-file-system-ai-act-get-line-count")]
    public void GetLineCount_TellsTheModelHowLongAFileIs() => OnUi(async (page, folder) =>
    {
        var run = await page.CalledAsync("get_line_count", new JsonObject { ["name"] = "notes.txt" });

        run.AssertCalledOnce("get_line_count");
        StringAssert.Contains(run.AnswerToStep(0), "notes.txt has 3 line(s).");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/get_file_stats")]
    [CoversNode("win-file-system-ai-act-get-file-stats")]
    public void GetFileStats_TellsTheModelWhatAFileOrFolderIs() => OnUi(async (page, folder) =>
    {
        var file = await page.CalledAsync("get_file_stats", new JsonObject { ["name"] = "notes.txt" });
        file.AssertCalledOnce("get_file_stats");
        StringAssert.Contains(file.AnswerToStep(0), "notes.txt — file (.txt)");
        StringAssert.Contains(file.AnswerToStep(0), "17 bytes");

        var dir = await page.CalledAsync("get_file_stats", new JsonObject { ["name"] = "inbox" });
        StringAssert.Contains(dir.AnswerToStep(0), "inbox — folder");
        StringAssert.Contains(dir.AnswerToStep(0), "Contains: 1 file(s), 0 subfolder(s)");
    });

    // ── Changing the folder: asked first, and nothing done when the answer is no ─────

    [TestMethod]
    [AgentCovers("tool:FileSystem/create_text_file")]
    [CoversNode("win-file-system-ai-act-create-text-file")]
    public void CreateTextFile_WritesTheFile_AfterTheUserSaysYes_AndNotWhenTheyDoNot() => OnUi(async (page, folder) =>
    {
        var declined = new RecordingApprover { BatchResult = false };
        var no = await page.CalledAsync("create_text_file", new JsonObject { ["name"] = "made.txt", ["content"] = "hello" }, approver: declined);
        Assert.AreEqual("create_text_file", declined.Batches.Single().Single().Tool, "the user was asked");
        Assert.IsFalse(File.Exists(Path.Combine(folder, "made.txt")), "and said no, so nothing was written");

        var approved = new RecordingApprover();
        var yes = await page.CalledAsync("create_text_file", new JsonObject { ["name"] = "made.txt", ["content"] = "hello" }, approver: approved);
        yes.AssertCalledOnce("create_text_file");
        Assert.AreEqual(1, approved.BatchRequests);
        Assert.AreEqual("hello", File.ReadAllText(Path.Combine(folder, "made.txt")));
        await Lists(page, "made.txt");

        var again = await page.CalledAsync("create_text_file", new JsonObject { ["name"] = "made.txt", ["content"] = "other" });
        StringAssert.Contains(again.AnswerToStep(0), "already exists");
        Assert.AreEqual("hello", File.ReadAllText(Path.Combine(folder, "made.txt")), "a file is not replaced unless the model says to");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/create_directory")]
    [CoversNode("win-file-system-ai-act-create-directory")]
    public void CreateDirectory_MakesTheFolder_AndTheListingFollows() => OnUi(async (page, folder) =>
    {
        var run = await page.CalledAsync("create_directory", new JsonObject { ["name"] = "fresh" });

        run.AssertCalledOnce("create_directory");
        Assert.IsTrue(Directory.Exists(Path.Combine(folder, "fresh")));
        await Lists(page, "fresh");

        var again = await page.CalledAsync("create_directory", new JsonObject { ["name"] = "fresh" });
        StringAssert.Contains(again.AnswerToStep(0), "already exists");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/copy_file")]
    [CoversNode("win-file-system-ai-act-copy-file")]
    public void CopyFile_PutsACopyInTheFolderAsked_AndLeavesTheOriginal() => OnUi(async (page, folder) =>
    {
        var run = await page.CalledAsync("copy_file", new JsonObject { ["source"] = "notes.txt", ["destination"] = "inbox" });

        run.AssertCalledOnce("copy_file");
        Assert.AreEqual("alpha\nbeta\ngamma\n", File.ReadAllText(Path.Combine(folder, "inbox", "notes.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(folder, "notes.txt")), "a copy leaves what it copies");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/move_file")]
    [CoversNode("win-file-system-ai-act-move-file")]
    public void MoveFile_TakesTheFileToTheFolderAsked_AndTheListingFollows() => OnUi(async (page, folder) =>
    {
        var run = await page.CalledAsync("move_file", new JsonObject { ["source"] = "readme.md", ["destination"] = "old" });

        run.AssertCalledOnce("move_file");
        Assert.IsTrue(File.Exists(Path.Combine(folder, "old", "readme.md")));
        Assert.IsFalse(File.Exists(Path.Combine(folder, "readme.md")), "moved, not copied");
        await page.SettleUntilAsync(() => !page.Context.Contains("readme.md"), "the folder no longer lists what was moved out of it");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/rename_file")]
    [CoversNode("win-file-system-ai-act-rename-file")]
    public void RenameFile_GivesTheFileItsNewName_AndRefusesOneTaken() => OnUi(async (page, folder) =>
    {
        var taken = await page.CalledAsync("rename_file", new JsonObject { ["name"] = "notes.txt", ["new_name"] = "readme.md" });
        StringAssert.Contains(taken.AnswerToStep(0), "already exists");
        Assert.IsTrue(File.Exists(Path.Combine(folder, "notes.txt")), "a name taken is refused, and nothing is lost");

        var run = await page.CalledAsync("rename_file", new JsonObject { ["name"] = "notes.txt", ["new_name"] = "journal.txt" });

        run.AssertCalledOnce("rename_file");
        Assert.IsTrue(File.Exists(Path.Combine(folder, "journal.txt")));
        Assert.IsFalse(File.Exists(Path.Combine(folder, "notes.txt")));
        await Lists(page, "journal.txt");
    });

    [TestMethod]
    [AgentCovers("tool:FileSystem/delete_file")]
    [CoversNode("win-file-system-ai-act-delete-file")]
    public void DeleteFile_AsksFirst_AndWhenTheUserSaysNoTheFileIsStillThere() => OnUi(async (page, folder) =>
    {
        var declined = new RecordingApprover { BatchResult = false };

        var run = await page.CalledAsync("delete_file", new JsonObject { ["name"] = "notes.txt" }, approver: declined);

        var asked = declined.Batches.Single().Single();
        Assert.AreEqual("delete_file", asked.Tool, "the user was asked");
        Assert.IsTrue(File.Exists(Path.Combine(folder, "notes.txt")), "and said no, so the file is where it was");
        Assert.AreEqual(1, declined.BatchRequests);
        StringAssert.Contains(page.Context, "notes.txt", "and so is what the model is told of the folder");
    });
}
