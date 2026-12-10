using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>
/// Options → Projects as its view-model holds it: a working copy the settings are written from only on Save, the backlog
/// statuses kept to their rules (one cancelled state, every label filled in and unrepeated), and the folder pickers.
/// </summary>
[TestClass]
[CoversNode("projects-config")]
public class ProjectsConfigEditorViewModelTests
{
    private static ProjectsConfig Config() => new()
    {
        EnableProjects   = false,
        ProjectDirectory = @"C:\work\projects",
        ShelfDirectory   = @"C:\work\shelf",
        ArchiveDirectory = @"C:\work\archive",
    };

    [TestMethod]
    public void Edits_AreAWorkingCopy_WrittenOnlyOnApply()
    {
        var config = Config();
        var editor = new ProjectsConfigEditorViewModel(config);
        Assert.IsFalse(editor.HasChanges, "opening the page changes nothing");

        editor.EnableProjects = true;
        editor.ProjectDirectory = @"D:\elsewhere";
        editor.Statuses[0].Label = "Queued";

        Assert.IsTrue(editor.HasChanges);
        Assert.IsFalse(config.EnableProjects, "leaving Options without saving discards the edits");
        Assert.AreEqual("Not Started", config.BacklogStatuses[0].Label);

        editor.Apply();

        Assert.IsFalse(editor.HasChanges);
        Assert.IsTrue(config.EnableProjects);
        Assert.AreEqual(@"D:\elsewhere", config.ProjectDirectory);
        Assert.AreEqual("Queued", config.BacklogStatuses[0].Label);
        Assert.AreEqual("NotStarted", config.BacklogStatuses[0].Key, "relabelling keeps the key items are stored by");
    }

    [TestMethod]
    public void AddedStatuses_GetKeysAndLabelsNoOtherStatusHas()
    {
        var editor = new ProjectsConfigEditorViewModel(Config());

        editor.AddStatusCommand.Execute(null);
        editor.AddStatusCommand.Execute(null);

        var added = editor.Statuses.TakeLast(2).ToList();
        Assert.AreEqual("status", added[0].Key);
        Assert.AreEqual("status-2", added[1].Key);
        Assert.AreNotEqual(added[0].Label, added[1].Label);
        Assert.IsTrue(editor.IsValid, "two added statuses are still a list that can be saved");
    }

    [TestMethod]
    public void MarkingAStatusCancelled_UnmarksTheOneThatWas()
    {
        var editor = new ProjectsConfigEditorViewModel(Config());
        var was = editor.Statuses.Single(s => s.IsTerminalCancelled);

        editor.Statuses[0].IsTerminalCancelled = true;

        Assert.IsFalse(was.IsTerminalCancelled);
        Assert.AreEqual(1, editor.Statuses.Count(s => s.IsTerminalCancelled));
        Assert.IsTrue(editor.IsValid);
    }

    [TestMethod]
    public void ABlankOrRepeatedLabel_IsMarked_AndTheListCannotBeSaved()
    {
        var editor = new ProjectsConfigEditorViewModel(Config());

        editor.Statuses[1].Label = editor.Statuses[0].Label.ToUpperInvariant();

        Assert.IsTrue(editor.Statuses[0].HasLabelError);
        Assert.IsTrue(editor.Statuses[1].HasLabelError);
        Assert.IsFalse(editor.IsValid);

        editor.Statuses[1].Label = "Something else";
        Assert.IsFalse(editor.Statuses[0].HasLabelError);
        Assert.IsTrue(editor.IsValid);

        editor.Statuses[2].Label = "  ";
        Assert.IsTrue(editor.Statuses[2].HasLabelError);
        Assert.IsFalse(editor.IsValid);
    }

    [TestMethod]
    public void MovingAndRemovingStatuses_ChangesTheProgressOrder()
    {
        var editor = new ProjectsConfigEditorViewModel(Config());
        var second = editor.Statuses[1];

        editor.MoveStatusUpCommand.Execute(second);
        Assert.AreSame(second, editor.Statuses[0]);

        editor.MoveStatusUpCommand.Execute(second);   // already first: stays
        Assert.AreSame(second, editor.Statuses[0]);

        editor.MoveStatusDownCommand.Execute(second);
        Assert.AreSame(second, editor.Statuses[1]);

        var count = editor.Statuses.Count;
        editor.RemoveStatusCommand.Execute(second);
        Assert.AreEqual(count - 1, editor.Statuses.Count);
        Assert.IsTrue(editor.HasChanges);
    }

    [TestMethod]
    public async Task Browse_PicksAFolderThroughTheShell_StartingFromTheOneSet()
    {
        var shell = Substitute.For<IShellServices>();
        // The projects folders are read and written with System.IO, so the picker is asked for a folder on this computer.
        shell.PickFolderAsync(@"C:\work\shelf", FileReach.ThisComputer).Returns(@"E:\shelved");
        var editor = new ProjectsConfigEditorViewModel(Config());
        editor.AttachShell(shell);

        await editor.BrowseShelfCommand.ExecuteAsync(null);

        Assert.AreEqual(@"E:\shelved", editor.ShelfDirectory);
    }
}
