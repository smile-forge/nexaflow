using System.IO;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing;
using Nexaflow.Features.Writing.Markdown;
using Nexaflow.Features.Writing.Model;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.Writing;

/// <summary>
/// The Writing page's file, whatever the format: read-only until the reader starts editing, held against other writers while they do,
/// watched while they don't, the banner saying a change made on disk — and which format a file is opened as.
/// </summary>
[TestClass]
[CoversNode("writing-editing")]
public class WritingEditingTests
{
    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-writing-" + Guid.NewGuid().ToString("N"))).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private string Written(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static IShellServices Shell(Action<Action>? watched = null, bool confirms = true)
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(confirms);
        shell.WatchFile(Arg.Any<string>(), Arg.Do<Action>(changed => watched?.Invoke(changed))).Returns(Substitute.For<IFileWatch>());
        return shell;
    }

    [TestMethod]
    [CoversNode("writing-edit-toggle")]
    public void AFile_OpensReadOnly_AndEditingIt_HoldsItAgainstNoOtherProgram() => AsyncPump.Run(async () =>
    {
        var path = Written("edited.md", "# Edited\n");
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            Assert.IsTrue(vm.IsReadOnly, "a file opens read-only");

            await vm.ToggleEditingCommand.ExecuteAsync(null);
            Assert.IsTrue(vm.IsEditing);
            Assert.IsFalse(vm.IsReadOnly);
            File.WriteAllText(path, "another program"); // read whole, the document needs nothing of the file while it is edited

            await vm.ToggleEditingCommand.ExecuteAsync(null);
            Assert.IsFalse(vm.IsEditing);
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-editing")]
    public void Editing_Starts_WhileAnotherProgramWritesTheFile_AndASave_IsRefusedUntilItStops() => AsyncPump.Run(async () =>
    {
        var path = Written("busy.md", "# Busy\n");
        var shell = Shell();
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                await vm.ToggleEditingCommand.ExecuteAsync(null);
                Assert.IsTrue(vm.IsEditing, "editing writes nothing, so another program writing the file stops none");

                vm.Document.Write(ContentChange.Write(vm.Document.Current.Length, 0, "Kept.\n"));
                await vm.SaveCommand.ExecuteAsync(null);
            }

            shell.Received(1).ShowError(Arg.Any<string>());
            Assert.AreEqual("# Busy\n", File.ReadAllText(path), "nothing is written over another program's writing");
            Assert.IsTrue(vm.IsDirty, "the edit is kept, unsaved");

            await vm.SaveCommand.ExecuteAsync(null);
            Assert.AreEqual("# Busy\nKept.\n", File.ReadAllText(path), "once it stops, the save goes in");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-edit-toggle")]
    public void StoppingEditing_WithChangesNotSaved_AsksFirst_AndReadsTheFileAgain() => AsyncPump.Run(async () =>
    {
        var path = Written("notes.md", "# Notes\n");
        var shell = Shell(confirms: false);
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            await vm.ToggleEditingCommand.ExecuteAsync(null);
            vm.Document.Write(ContentChange.Write(vm.Document.Current.Length, 0, "More.\n"));

            await vm.ToggleEditingCommand.ExecuteAsync(null);
            Assert.IsTrue(vm.IsEditing, "the reader said no: editing goes on, and what they wrote stays");
            Assert.IsTrue(vm.IsDirty);

            shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(true);
            await vm.ToggleEditingCommand.ExecuteAsync(null);
            Assert.IsFalse(vm.IsEditing);
            Assert.IsFalse(vm.IsDirty);
            Assert.AreEqual("# Notes\n", vm.Document.ToString(), "what was written and not saved went");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-file-watch")]
    public void ASave_IsPutInPlace_HoldsNothingAfter_AndIsNoChangeToHearOf() => AsyncPump.Run(async () =>
    {
        var path = Written("saved.md", "# Saved\n");
        Action? changed = null;
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, Shell(watched: action => changed = action), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            await vm.ToggleEditingCommand.ExecuteAsync(null);
            vm.Document.Write(ContentChange.Write(vm.Document.Current.Length, 0, "Kept.\n"));

            await vm.SaveCommand.ExecuteAsync(null);
            Assert.AreEqual("# Saved\nKept.\n", File.ReadAllText(path));

            changed!(); // the watcher heard the page's own save
            Assert.IsFalse(vm.IsChangedOnDisk, "the page's own save is no change made elsewhere");

            File.WriteAllText(path, "another program"); // and the save let go of it
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-changed-banner")]
    public void AChangeOnDisk_WhileWritten_IsSaid_AndASaveOverIt_AsksFirst() => AsyncPump.Run(async () =>
    {
        var path = Written("both.md", "# Both\n");
        Action? changed = null;
        var shell = Shell(watched: action => changed = action);
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            await vm.ToggleEditingCommand.ExecuteAsync(null);
            vm.Document.Write(ContentChange.Write(vm.Document.Current.Length, 0, "Mine.\n"));

            File.WriteAllText(path, "# Theirs\n");
            changed!();
            Assert.IsTrue(vm.IsChangedOnDisk, "another program's change is said while the reader writes");
            Assert.IsTrue(vm.CanReloadFromDisk, "with Reload offered");
            Assert.AreEqual("# Both\nMine.\n", vm.Document.ToString(), "and what the reader wrote stays");

            shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(false);
            await vm.SaveCommand.ExecuteAsync(null);
            Assert.AreEqual("# Theirs\n", File.ReadAllText(path), "declined, the other program's change is not written over");
            Assert.IsTrue(vm.IsDirty);

            shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(true);
            await vm.SaveCommand.ExecuteAsync(null);
            Assert.AreEqual("# Both\nMine.\n", File.ReadAllText(path), "agreed, the reader's version is saved");
            Assert.IsFalse(vm.IsDirty);
            Assert.IsFalse(vm.IsChangedOnDisk);
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-changed-banner")]
    public void AChangeOnDisk_IsReadAgain_AndTheBannerSaysSoForAMoment() => AsyncPump.Run(async () =>
    {
        var path = Written("watched.md", "# First\n");
        Action? changed = null;
        var clock = new SteppedClock();
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, Shell(watched: action => changed = action), VirtualFileSystem.Instance, time: clock);
        try
        {
            await vm.Loaded;
            Assert.IsNotNull(changed, "the file is watched once it is read");

            File.WriteAllText(path, "# Changed elsewhere\n");
            changed!();
            Assert.IsTrue(vm.IsChangedOnDisk, "a change on disk raises the banner");
            Assert.IsFalse(vm.CanReloadFromDisk, "nothing written here stands in its way, so there is nothing to choose");

            clock.Advance(TimeSpan.FromSeconds(3));
            await vm.Settled;
            Assert.IsFalse(vm.IsChangedOnDisk, "the banner goes once its time is up and the file is read");
            Assert.AreEqual("# Changed elsewhere\n", vm.Document.ToString());
            Assert.IsFalse(vm.IsDirty);
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-editing")]
    public void ANewDocument_OpensBeingEdited() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new MarkdownWritingFormat(), Path.Combine(_folder, "new.md"), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            Assert.IsTrue(vm.IsEditing, "there is nothing on disk to keep safe from a stray keystroke");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-as-writing")]
    public void AFileOpenedAsWriting_IsPlainText_OneView_NoOutline() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(PlainWritingFormat.Instance, Written("log.txt", "one\r\ntwo\r\n"), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            Assert.AreEqual(TextParser.Language, vm.WrittenIn);
            Assert.IsFalse(vm.HasViewChoice, "one view, so no view switch");
            Assert.IsFalse(vm.OffersOutline, "no headings to list");
            Assert.AreEqual("one\r\ntwo\r\n", vm.Document.ToString(), "a text file's lines end as it ends them");
            PageEngines.Show(vm.Editor, vm.WrittenIn);
            Assert.AreEqual(3, vm.StatusItems.Count, "words, lines and the file's size");
            StringAssert.Contains(vm.StatusItems[0].Text, "2", "one, two");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-format-choice")]
    public void AFormatNamed_IsTheOneOpened_ElseTheOneItsExtensionSays_ElsePlainText()
    {
        var registration = new WritingTabRegistration(Substitute.For<IShellServices>(), Substitute.For<IAIService>(), VirtualFileSystem.Instance,
                                                      Substitute.For<Nexaflow.Markdown.Layout.Printing.IPrinting>(), WritingFormatHandles.Markdown);

        Assert.AreEqual("markdown", registration.FormatFor(@"C:\notes\readme.md", null).Id);
        Assert.AreEqual("markdown", registration.FormatFor(@"C:\tunes\reel.abc", null).Id, "a tune is Markdown's to draw");
        Assert.AreEqual(PlainWritingFormat.FormatId, registration.FormatFor(@"C:\notes\todo.txt", null).Id, "what no format takes is plain text");
        Assert.AreEqual(PlainWritingFormat.FormatId, registration.FormatFor(@"C:\notes\readme.md", "text").Id, "named, it is what it is named");
        Assert.AreEqual("markdown", registration.FormatFor(@"C:\notes\readme.txt", "markdown").Id);
    }
}
