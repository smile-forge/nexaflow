using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// Projects as the workspace's settings set it up, from a fresh workspace in one launch: off as it comes, the page says so; the
/// workspace's settings turn it on, point its three folders at folders of this journey's own and add a backlog status; the page then
/// lists the projects folder,
/// Archive and Shelf move a project into their folders on disk and Reactivate brings it back, a backlog item can be set to the
/// status Options added, the item changed on disk by somebody else shows as they left it, and the overview says what was done.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("projects")]
public class ProjectsSettingsJourneyTests : OptionsOverlayJourney
{
    /// <summary>The backlog status this journey adds in Options and then sets an item to.</summary>
    private const string Review = "Journey review";

    /// <summary>The backlog item the journey writes, in a project of its own folder.</summary>
    private const string Item = "Journey item";

    private string _projects = string.Empty, _shelf = string.Empty, _archive = string.Empty;

    [TestMethod]
    [JourneyCovers("node:projects-config")]
    [JourneyCovers("node:projects-buckets")]
    [JourneyCovers("node:projects-follow-files")]
    [JourneyCovers("node:projects-history")]
    [JourneyCovers("config:ProjectsConfig.EnableProjects")]
    [JourneyCovers("config:ProjectsConfig.ProjectDirectory")]
    [JourneyCovers("config:ProjectsConfig.ShelfDirectory")]
    [JourneyCovers("config:ProjectsConfig.ArchiveDirectory")]
    [JourneyCovers("config:ProjectsConfig.BacklogStatuses")]
    public void Projects_are_turned_on_placed_and_moved_where_the_workspace_says()
    {
        var root = TestTemp.CreateSubdirectory("ux-projects-").FullName;
        (_projects, _shelf, _archive) = (Path.Combine(root, "projects"), Path.Combine(root, "shelf"), Path.Combine(root, "archive"));
        foreach (var folder in new[] { Path.Combine(_projects, "Alpha"), Path.Combine(_projects, "Beta"), _shelf, _archive })
            Directory.CreateDirectory(folder);

        RunStep("off as it comes, the Projects page says so", OffAsItComes);
        RunStep("the workspace's settings turn Projects on, place its folders and add a status", SetUpInTheWorkspace);
        RunStep("the page lists the projects folder", ListsTheProjectsFolder);
        RunStep("Archive and Shelf move a project into their folders, and Reactivate brings it back", MovesBetweenTheFolders);
        RunStep("on a project's page, an item takes the added status, shows what is changed elsewhere, and its history says so", () =>
        {
            TheAddedStatusIsOffered();
            AChangeMadeElsewhereShows();
            TheOverviewSaysWhatWasDone();
        });

        AssertJourney();
    }

    private void OffAsItComes()
    {
        Check("the Projects page opens", () => OpenPageViaSlash("projects", "ProjectsView") is not null);
        Check("and says Projects is disabled", () => WaitForName("Projects is disabled", 5) is not null);
    }

    /// <summary>
    /// Projects' settings are the workspace's, so they are set where the workspace's are: Configure workspace… on the selector's menu,
    /// then Apply — and closing the panel restarts the workspace with them, in a window that replaces the one the journey holds.
    /// </summary>
    private void SetUpInTheWorkspace()
    {
        Check("Configure workspace… opens the workspace's settings", () =>
            FromSelectorMenu("Configure workspace") && WaitForId("WorkspacePanel_SectionList", 10) is not null);
        if (WaitForId("WorkspacePanel_SectionList", 1) is not { } sections) return;
        SelectSection(sections, "Projects", "ProjectsConfig_Enable");

        Check("Enable projects ticks", () => SetToggle("ProjectsConfig_Enable", true));
        Check("the projects folder is set", () => Typed("ProjectDirectoryBox", _projects));
        Check("the shelf folder is set", () => Typed("ProjectsConfig_ShelfDirectory", _shelf));
        Check("the archive folder is set", () => Typed("ProjectsConfig_ArchiveDirectory", _archive));
        Check("Add status adds a row, named here", () =>
            PressNth("ProjectsConfig_AddStatus", 0) && WaitForFs(() => LastTyped("ProjectsConfig_StatusLabel", Review), 3));

        CheckInvoke("Apply keeps it", "WorkspacePanel_Apply");
        Check("Close restarts the workspace with it, in a window of its own", () =>
        {
            if (!PressNth("WorkspacePanel_Close", 0)) return false;
            FollowReplacedShellWindow();
            return WaitForId("DirectoryTree", 15) is not null;
        });
    }

    private void ListsTheProjectsFolder()
    {
        Check("the Projects page opens on the projects folder", () =>
            OpenPageViaSlash("projects", "ProjectsView") is not null && WaitForId("Projects_List", 5) is not null);
        Check("listing both of its projects", () => WaitForName("Alpha", 5) is not null && WaitForName("Beta", 3) is not null);
    }

    private void MovesBetweenTheFolders()
    {
        Check("the Projects page opens", () => OpenPageViaSlash("projects", "ProjectsView") is not null);

        Check("Archive moves Alpha into the archive folder", () =>
            Picked("Alpha") && PressNth("Projects_Archive", 0) && WaitForFs(() => MovedTo(_archive, "Alpha", from: _projects), 15));
        CheckDoes("and the Archives bucket lists it", "Projects_BucketArchive", () => WaitForName("Alpha", 5) is not null);

        CheckDoes("the Projects bucket lists Beta", "Projects_BucketProjects", () => WaitForName("Beta", 5) is not null);
        Check("Shelf moves Beta into the shelf folder", () =>
            Picked("Beta") && PressNth("Projects_Shelf", 0) && WaitForFs(() => MovedTo(_shelf, "Beta", from: _projects), 15));

        CheckDoes("the Shelf bucket lists it, to be reactivated", "Projects_BucketShelf", () =>
            WaitForName("Beta", 5) is not null && WaitForId("Projects_Reactivate", 3) is not null);
        Check("Reactivate moves Beta back into the projects folder", () =>
            Picked("Beta") && PressNth("Projects_Reactivate", 0) && WaitForFs(() => MovedTo(_projects, "Beta", from: _shelf), 15));
    }

    private void TheAddedStatusIsOffered()
    {
        Check("Beta opens from the Projects page", () =>
            OpenPageViaSlash("projects", "ProjectsView") is not null && Picked("Beta")
            && PressNth("Projects_OpenProject", 0) && WaitForId("ProjectDetailView", 10) is not null);
        CheckDoes("its Backlog tab", "Projects_Tab_Backlog", () => WaitForId("Projects_Detail_NewTodoTitle", 5) is not null);

        SetText("Projects_Detail_NewTodoTitle", Item);
        CheckDoes("Add puts the item in the backlog", "Projects_Detail_AddTodo", () => WaitForName(Item, 5) is not null);
        Check("and it is picked to be edited", () => Picked(Item) && WaitForId("Projects_Detail_StatusCombo", 5) is not null);
        Check($"its status can be set to {Review}, the one the workspace's settings added", () => ChooseSetting("Projects_Detail_StatusCombo", Review));
    }

    /// <summary>The item's file rewritten under the open page, as an assistant working in the folder would.</summary>
    private void AChangeMadeElsewhereShows()
    {
        const string renamed = "Renamed elsewhere";
        var items = Path.Combine(_projects, "Beta", ".nf", "items");
        Check("the item is a file of its own", () => WaitForFs(() => Directory.Exists(items) && Directory.GetFiles(items, "*.md").Length == 1, 5));
        Check("and its new title shows without asking", () =>
        {
            var file = Directory.GetFiles(items, "*.md").Single();
            File.WriteAllText(file, File.ReadAllText(file).Replace($"title: {Item}", $"title: {renamed}"));
            return WaitForName(renamed, 10) is not null;
        });
    }

    private void TheOverviewSaysWhatWasDone()
    {
        CheckDoes("the overview lists the item added", "Projects_Tab_Overview", () => WaitForName($"“{Item}” added", 5) is not null);
        Check("and the status it was set to", () => WaitForName($"“{Item}” set to {Review}", 3) is not null);
    }

    /// <summary><paramref name="value"/> typed into the last of the boxes <paramref name="automationId"/> names — the row just added.</summary>
    private bool LastTyped(string automationId, string value)
    {
        var boxes = MainWindow.FindAllDescendants(cf => cf.ByAutomationId(automationId));
        if (boxes.Length == 0) return false;

        var last = boxes[^1].AsTextBox();
        last.Text = value;
        return last.Text == value;
    }

    /// <summary>The row named <paramref name="name"/> pressed, to pick it out.</summary>
    private bool Picked(string name)
    {
        if (WaitForName(name, 5) is not { } row) return false;
        row.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>Whether project <paramref name="name"/> now stands in <paramref name="to"/> and no longer in <paramref name="from"/>.</summary>
    private static bool MovedTo(string to, string name, string from) =>
        Directory.Exists(Path.Combine(to, name)) && !Directory.Exists(Path.Combine(from, name));
}
