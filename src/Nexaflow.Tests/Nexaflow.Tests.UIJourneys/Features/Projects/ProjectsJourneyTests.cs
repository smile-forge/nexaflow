using Nexaflow.Tests.UIJourneys.Infrastructure;

using Nexaflow.Tests.Fixtures;
using System.IO;
using System;
using System.Linq;

namespace Nexaflow.Tests.Features.Projects.UI;

/// <summary>
/// The Projects UI journey — one launch covering both surfaces the feature presents: the AI Summary and
/// backlog-status folder viewlets in the file explorer, and the Projects tab's list / bucket / detail flow.
/// <para>
/// It runs against a seeded workspace (Projects enabled, a real project directory) and starts on the
/// default file-browser tab, so the viewlet is reachable before anything navigates away; the Projects tab
/// is then opened from the ribbon. The order matters — <c>NavigateFileBrowserTo</c> needs the file browser
/// on screen, and once the Projects tab is active it is not.
/// </para>
/// <para>
/// The <b>disabled</b> state is deliberately not a journey. Projects is off in a fresh config, so a
/// journey for it spent a full app launch to assert one placeholder and then waited out a timeout per
/// enabled-only control proving absences the view had collapsed out of the tree by construction. What it
/// actually verified — that a disabled feature lists nothing — is a view-model question, and
/// <c>ProjectsViewModelTests.Disabled_ShowsNoProjects</c> already answers it in milliseconds.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("projects")]
public class ProjectsJourneyTests : UiJourneyTestBase
{
    // No LaunchTabKind: the default file-browser tab is where the viewlet half of the journey starts.
    /// <summary>Stages the prebuilt Projects fixture into this test's isolated config dir, so the feature
    /// launches enabled with real projects to show. Copying, not writing: the config's shape belongs to the
    /// feature, and a journey that knew it would be asserting against something it had authored.</summary>
    /// <summary>Stages the prebuilt workspace config into this test's throwaway config dir, so the feature
    /// launches enabled. Only the config is copied — it points at the corpus's project folders, which stay
    /// where they were built.</summary>
    protected override void SeedConfig(string configDir) =>
        RequiredFixture.CopyInto(Path.Combine("projects", "Contexts"), Path.Combine(configDir, "Contexts"),
                                 "ProjectsUiFixtureTests in Nexaflow.Tests.Features");

    [TestMethod]
    [CoversNode("projects-ui")]
    [CoversNode("projects-viewlets")]
    [CoversNode("projects-backlog-viewlet")]
    public void Projects_ViewletListBucketsAndDetail_RespondInOnePass()
    {
        // The decisions this journey answers are suggested again each time it runs.
        var answered = Path.Combine(RequiredFixture.Folder(Path.Combine("projects", "_projects", "Alpha"), "ProjectsUiFixtureTests in Nexaflow.Tests.Features"), ".nf", "answered.json");
        File.Delete(answered);

        // ── Explorer surface: a folder holding a .aisummary grows the AI Summary viewlet ──
        // A temp folder of its own, so saving the summary never writes into the shared corpus. The seeded text is
        // taller than the viewlet's two-bar height, which is what offers the ··· expander.
        var summaryFolder = Directory.CreateDirectory(
            Path.Combine(TestTemp.Root, "nexaflow-aisummary-" + Guid.NewGuid().ToString("N"))).FullName;
        var summaryFile = Path.Combine(summaryFolder, ".aisummary");
        File.WriteAllText(summaryFile, string.Join("\n", Enumerable.Range(1, 30).Select(i => $"Summary line {i}.")));
        NavigateFileBrowserTo(summaryFolder);

        CheckPresent("AI Summary viewlet", "Projects_AiSummaryViewlet", 10);
        // ··· asks the host for the Large mode, where the whole text fits and the expander has nothing left to do.
        CheckDoes("··· expands the clipped summary", "Projects_AiSummaryOverflow",
                  () => WaitForGone("Projects_AiSummaryOverflow"));
        Check("Edit swaps the summary for a text box", () =>
            PressNth("Projects_AiSummaryEdit", 0) && WaitForFs(() => Exists("Projects_AiSummarySave"), 3));
        const string summary = "Edited by the Projects journey.";
        SetText("Projects_AiSummaryText", summary);
        CheckDoes("Save writes the summary into the folder", "Projects_AiSummarySave",
                  () => WaitForFs(() => ReadOrEmpty(summaryFile) == summary, 3));
        Check("Saving returns to Edit", () => WaitForFs(() => Exists("Projects_AiSummaryEdit"), 3));

        // ── Explorer surface: a folder holding a project's .nf folder grows the backlog-status viewlet ──
        NavigateFileBrowserTo(RequiredFixture.Folder(Path.Combine("projects", "_projects", "Alpha"), "ProjectsUiFixtureTests in Nexaflow.Tests.Features"));

        Assert.IsNotNull(WaitForId("Projects_BacklogViewlet", 10),
            "The backlog-status viewlet did not appear for a folder containing a project's .nf folder.");
        CheckPresent("Backlog viewlet", "Projects_BacklogViewlet");

        // The viewlet's own route into the project: it opens a ProjectDetail tab and does nothing else — no
        // write, no config change. Pressed here rather than later because it needs the file browser on
        // screen, and opening the ribbon's Projects tab below takes that away.
        CheckDoes("Open project from the viewlet", "Projects_BacklogViewlet_OpenProject",
                  () => WaitForId("ProjectDetailView", 10) is not null);

        // ── Tab surface: open Projects from the ribbon ──
        // Its own ribbon button, pressed by id: the page is known, so no sweep of the ribbon (TryOpenTabWithElement) is needed.
        Assert.IsTrue(PressNth("Ribbon_Projects", 0) && WaitForId("ProjectsView", 10) is not null,
            "ProjectsView did not open from the ribbon's Projects button.");

        // Enabled → the list + bucket tabs render (not the disabled placeholder).
        CheckPresent("Project list", "Projects_List");
        CheckPresent("Projects bucket", "Projects_BucketProjects");
        CheckPresent("Shelf bucket", "Projects_BucketShelf");
        CheckPresent("Archives bucket", "Projects_BucketArchive");

        // Projects bucket, Alpha auto-selected.
        CheckPresent("Open Project", "Projects_OpenProject");
        // Open Files and Archive/Shelf are presence-only on purpose: the first navigates away mid-journey,
        // and the other two move Alpha out of the bucket every later step depends on. Their behaviour is
        // covered headlessly by ProjectOperationsTests.
        CheckPresent("Open Files", "Projects_OpenFiles");
        CheckPresent("Archive action", "Projects_Archive");
        CheckPresent("Shelf action", "Projects_Shelf");

        // Each bucket switch has to actually re-bind the list, so assert the action only that bucket
        // offers: shelf → Reactivate, projects → Archive. A bucket button that changed nothing would
        // satisfy a bare invoke.
        CheckDoes("Switch to Shelf", "Projects_BucketShelf",
                  () => WaitForId("Projects_Reactivate", 5) is not null);
        CheckDoes("Switch to Projects", "Projects_BucketProjects",
                  () => WaitForId("Projects_Archive", 5) is not null);

        // Open Alpha into the tabbed detail view — the effect IS the detail view.
        CheckDoes("Open Project", "Projects_OpenProject",
                  () => WaitForId("ProjectDetailView", 10) is not null);
        CheckPresent("Project Details tab", "Projects_Tab_Details");

        // It opens on what has been happening: the seeded item under way, and the conversation started from the project.
        CheckPresent("Overview tab", "Projects_Tab_Overview");
        CheckPresent("The project's conversation", "Projects_Overview_OpenConversation", 10);
        CheckDoes("Keep takes the first decision suggested off the list", "Projects_Overview_KeepSuggestion",
                  () => WaitForFs(() => MainWindow.FindAllDescendants(cf => cf.ByAutomationId("Projects_Overview_KeepSuggestion")).Length == 1, 5));
        CheckDoes("Dismiss takes the other, and none is left", "Projects_Overview_DismissSuggestion",
                  () => WaitForGone("Projects_Overview_DismissSuggestion"));
        CheckDoes("An item under way opens in the backlog", "Projects_Overview_OpenItem",
                  () => WaitForId("Projects_Detail_SaveItem", 5) is not null);
        CheckDoes("Back to the overview", "Projects_Tab_Overview", () => WaitForId("Projects_Overview_OpenItem", 5) is not null);

        // The acceptance-criteria controls are not checked here: that row is stamped per criterion and the
        // seeded project has none, nor is the add button present on this tab for it, so the section wants
        // project state the fixture does not carry. They stay in the ratchet — and deliberately unnamed
        // here, because its coverage check is a plain text scan of this suite, so writing an id in a comment
        // explaining why it is NOT covered is enough to make the guard believe it is.

        CheckDoes("Open Backlog tab", "Projects_Tab_Backlog",
                  () => WaitForId("Projects_Detail_NewTodoTitle", 5) is not null);

        // Actually add a backlog item rather than noting the button exists: type a title, press Add, and
        // require the row to show up. This is the one write path the journey can exercise without
        // disturbing the seeded state the checks above depend on.
        const string added = "Journey task";
        SetText("Projects_Detail_NewTodoTitle", added);
        CheckDoes("Add todo", "Projects_Detail_AddTodo", () => WaitForName(added, 5) is not null);

        // Selecting a row reveals the per-item controls.
        var item = WaitForName("First task", 5);
        if (item is not null)
        {
            item.Click();
            System.Threading.Thread.Sleep(250);
            CheckPresent("Status dropdown", "Projects_Detail_StatusCombo");
            CheckPresent("Who it is for", "Projects_Detail_Assignee");
            CheckPresent("What it waits on", "Projects_Detail_WaitingOn");
            CheckPresent("Task to AI", "Projects_Detail_TaskToAi");
            CheckPresent("Plan with AI", "Projects_Detail_PlanWithAi");

            // Both progress buttons write the project file, advancing the seeded "First task" off
            // NotStarted — and every check above depends on that seeded state, in a corpus the whole suite
            // shares. Present-checked here; their behaviour is covered headlessly by ProjectOperationsTests.
            CheckPresent("Row progress",  "Projects_Detail_RowProgress");
            CheckPresent("Item progress", "Projects_Detail_Progress");
        }

        // ── The delete prompt, on the row this journey added ──
        // Delete is the one destructive path that can be driven end to end without touching seeded state,
        // because the row being removed is the one added above — so confirming it puts the corpus back
        // exactly as it was found. Cancel first, on the same row, to prove the prompt can be backed out of.
        var mine = WaitForName(added, 5);
        if (mine is not null)
        {
            mine.Click();
            System.Threading.Thread.Sleep(250);

            // The question is the shell's window-modal confirmation, so its buttons carry the chrome's ids.
            CheckDoes("Delete raises the confirmation", "Projects_Detail_DeleteTodo",
                      () => WaitForId("Chrome_ConfirmCancel", 5) is not null);
            CheckPresent("Confirm delete", "Chrome_ConfirmOk");
            CheckDoes("Cancel backs out of the prompt", "Chrome_ConfirmCancel",
                      () => WaitForId("Chrome_ConfirmOk", 3) is null);
            Check("the row survived the cancel", () => WaitForName(added, 3) is not null);

            // And again, this time through — leaving the fixture as it was found.
            CheckDoes("Delete raises it again", "Projects_Detail_DeleteTodo",
                      () => WaitForId("Chrome_ConfirmOk", 5) is not null);
            CheckDoes("Confirm removes the added row", "Chrome_ConfirmOk",
                      () => WaitForName(added, 3) is null);
        }

        AssertJourney();
    }

    /// <summary>The file's text, or empty while it is missing or mid-write — the caller polls.</summary>
    private static string ReadOrEmpty(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : string.Empty; }
        catch (IOException) { return string.Empty; }
    }
}
