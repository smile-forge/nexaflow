using Nexaflow.Assistant.FilePages;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// The pages a run works on files through. A file open in a tab is worked on in that tab's page, which the run never closes; a
/// page it made without a tab it closes when it ends, naming the files whose edits it leaves unsaved; one shown to the user is the
/// window's; and a file the folder does not give makes no page at all.
/// </summary>
[TestClass]
[CoversNode("win-file-system-ai-act-file-pages")]
public sealed class RunPagesTests
{
    private const string NotesA = @"C:\notes\a.md", NotesB = @"C:\notes\below\b.md";

    private sealed class Note : IPageViewModel, IEditedPage
    {
        public bool HoldsUnsavedEdits { get; set; }
        public string GetContext() => "a note";
        public IReadOnlyList<IClientTool> GetClientTools() =>
        [
            new DelegateClientTool("read_note", "Reads the note.", [], ToolSafety.SafeOperation, (_, _) => Task.FromResult(ToolResult.Ok("read"))),
            new DelegateClientTool("copy_shown", "Copies what is on screen.", [], ToolSafety.SafeOperation, (_, _) => Task.FromResult(ToolResult.Ok("copied")))
                { OnScreenOnly = true },
        ];
        public Task<bool> SaveEditsAsync(CancellationToken ct)
        {
            HoldsUnsavedEdits = false;
            return Task.FromResult(true);
        }
    }

    private sealed class Run
    {
        public readonly Dictionary<string, Page> Tabs = new(StringComparer.Ordinal);
        public readonly List<Page> Made = [], Shown = [], Closed = [];
        public readonly IFilePageSource Source = Substitute.For<IFilePageSource>();
        public readonly RunPages Pages;

        public Run()
        {
            Source.PageForFileAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<string>() switch
            {
                "a.md" or NotesA => FilePageAnswer.Found(NotesA, Opening(NotesA)),
                "below/b.md"     => FilePageAnswer.Found(NotesB, Opening(NotesB)),
                _                => FilePageAnswer.Refused("That path is outside this tab's folder."),
            });
            Pages = new RunPages(Source, opening => Tabs.GetValueOrDefault(opening.Parameters["path"]), _ => Page(Made), Shown.Add, model => model.GetClientTools(),
                                 _ => StringComparison.OrdinalIgnoreCase);
        }

        public Page Page(List<Page> into)
        {
            var page = new Page { ViewModelFactory = () => new Note() };
            page.Closed += (_, _) => Closed.Add(page);
            into.Add(page);
            return page;
        }
    }

    private static PageOpening Opening(string path) => new("Writing", new() { ["path"] = path });

    [TestMethod]
    public async Task AFileOpenInATab_IsWorkedOnInThatTabsPage_WhichTheRunNeverCloses()
    {
        var run = new Run();
        var tab = run.Page([]);
        run.Tabs[NotesA] = tab;

        var (page, _) = await run.Pages.PageOfAsync("a.md", CancellationToken.None);
        ((Note)page!.ViewModel).HoldsUnsavedEdits = true;

        Assert.AreSame(tab, page.Page);
        Assert.IsFalse(page.Made);
        Assert.AreEqual(0, run.Made.Count, "no second copy of the file is made");
        Assert.AreEqual(0, run.Pages.Unsaved.Count, "a tab's edits are the user's, never discarded with the run");
        Assert.AreEqual(1, run.Pages.Edited.Count, "but they can be saved");
        Assert.AreEqual(0, run.Pages.Close().Count);
        Assert.AreEqual(0, run.Closed.Count);
    }

    [TestMethod]
    [CoversNode("win-file-system-ai-act-unsaved-edits")]
    public async Task PagesMadeWithoutATab_AreClosedWhenTheRunEnds_NamingTheEditsDiscarded()
    {
        var run = new Run();
        var (a, _) = await run.Pages.PageOfAsync("a.md", CancellationToken.None);
        await run.Pages.PageOfAsync("below/b.md", CancellationToken.None);
        ((Note)a!.ViewModel).HoldsUnsavedEdits = true;

        CollectionAssert.AreEqual(new[] { "a.md" }, run.Pages.Close().ToList());
        CollectionAssert.AreEquivalent(run.Made, run.Closed, "every page the run made is closed");
        Assert.AreEqual(0, run.Pages.Close().Count, "closed once");
    }

    [TestMethod]
    [CoversNode("win-file-system-ai-act-save-edits")]
    public async Task SavedEdits_AreNotDiscarded()
    {
        var run = new Run();
        var (a, _) = await run.Pages.PageOfAsync("a.md", CancellationToken.None);
        ((Note)a!.ViewModel).HoldsUnsavedEdits = true;

        Assert.IsTrue(await run.Pages.SaveAsync(a, CancellationToken.None));
        Assert.AreEqual(0, run.Pages.Close().Count);
    }

    [TestMethod]
    [CoversNode("win-file-system-ai-act-show-edits")]
    public async Task APageShown_IsHandedToTheWindow_NotClosedNorDiscardedWithTheRun()
    {
        var run = new Run();
        var (a, _) = await run.Pages.PageOfAsync("a.md", CancellationToken.None);
        ((Note)a!.ViewModel).HoldsUnsavedEdits = true;

        run.Pages.Show(a);

        CollectionAssert.AreEqual(new[] { a.Page }, run.Shown);
        Assert.IsNull(run.Pages.Held("a.md"), "shown, it is the window's");
        Assert.AreEqual(0, run.Pages.Close().Count);
        Assert.AreEqual(0, run.Closed.Count);
    }

    [TestMethod]
    [CoversNode("win-file-system-ai-act-use-file-tool")]
    public async Task AFileTheFolderDoesNotGive_MakesNoPage()
    {
        var run = new Run();

        var (page, refusal) = await run.Pages.PageOfAsync(@"..\above.md", CancellationToken.None);

        Assert.IsNull(page);
        StringAssert.Contains(refusal, "outside this tab's folder");
        Assert.AreEqual(0, run.Made.Count);
    }

    [TestMethod]
    public async Task AFileAskedForAgain_ByItsNameOrItsPath_IsWorkedOnInTheSamePage()
    {
        var run = new Run();

        var (first, _)  = await run.Pages.PageOfAsync("a.md", CancellationToken.None);
        var (again, _)  = await run.Pages.PageOfAsync("a.md", CancellationToken.None);
        var (byPath, _) = await run.Pages.PageOfAsync(NotesA, CancellationToken.None);

        Assert.AreSame(first, again);
        Assert.AreSame(first, byPath);
        Assert.AreEqual(1, run.Made.Count);
    }

    [TestMethod]
    [CoversNode("win-file-system-ai-act-file-tools")]
    public async Task APageNothingDraws_OffersNoToolThatMeansTheScreen_ADrawnOneDoes()
    {
        var run = new Run();
        var (made, _) = await run.Pages.PageOfAsync("a.md", CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "read_note" }, run.Pages.ToolsOf(made!).Select(t => t.Name).ToList());
        Assert.IsNull(run.Pages.ToolOf(made!, "copy_shown"), "nor is it reached by its name");

        made!.Page.IsDrawn = true;
        CollectionAssert.AreEqual(new[] { "read_note", "copy_shown" }, run.Pages.ToolsOf(made).Select(t => t.Name).ToList());
    }
}
