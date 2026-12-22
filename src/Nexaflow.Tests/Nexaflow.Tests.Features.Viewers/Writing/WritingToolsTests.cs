using System.IO;
using System.Text;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Writing.Markdown;
using Nexaflow.Features.Writing.Rtf;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Engine.Rtf;
using Nexaflow.Search;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using Nexaflow.Features.Common.Search;

namespace Nexaflow.Tests.Features.Writing;

/// <summary>
/// The assistant's tools on a Writing page, counted in the format's units: lines of a Markdown document's source, paragraphs of an RTF
/// document's words. What they read is the document as it now is; what they write starts editing first, is written in the one document the
/// reader edits — so it can be taken back — and is refused, saying so, while another program writes the file.
/// </summary>
[TestClass]
[CoversNode("writing-ai-act")]
public class WritingToolsTests
{
    private const string Letter = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}\pard Dear {\b Ada},\par The caf\'e9 opens at nine.\par}";

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = TestTemp.CreateSubdirectory("nexaflow-writing-tools-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private string Written(string name, string text, Encoding? encoding = null)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    /// <summary>A shell whose UI thread is the test's, and whose clipboard takes what it is given.</summary>
    private static IShellServices Shell(IShellClipboard? clipboard = null)
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(true);
        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(Substitute.For<IFileWatch>());
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => call.Arg<Func<Task<bool>>>()());
        shell.RunOnUiAsync(Arg.Any<Func<Task<string>>>()).Returns(call => call.Arg<Func<Task<string>>>()());
        shell.RunOnUiAsync(Arg.Any<Func<Task<ToolWriting>>>()).Returns(call => call.Arg<Func<Task<ToolWriting>>>()());
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        shell.Clipboard.Returns(clipboard ?? Substitute.For<IShellClipboard>());
        return shell;
    }

    private static async Task<ToolResult> Run(WritingViewModel vm, string tool, JsonObject? args = null) =>
        await vm.GetClientTools().Single(each => each.Name == tool).InvokeAsync(args ?? [], CancellationToken.None);

    [TestMethod]
    public void AMarkdownDocument_IsCountedInLines_AndOffersItsViewsAndWritingItWhole() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new MarkdownWritingFormat(), Written("notes.md", "# Notes\n"), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            CollectionAssert.AreEquivalent(
                new[] { "read_document", "read_lines", "find_text", "copy_visible_text", "edit_lines", "replace_in_range", "replace_all", "save_file", "set_document", "set_view_mode", "reload_from_disk", "save_as", "show_outline" },
                vm.GetClientTools().Select(tool => tool.Name).ToArray(),
                "the tools changed — update the tree's writing-ai-act leaves to match");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void AnRtfDocument_IsCountedInParagraphs_WithNoViewToSwitch_NorSourceToWriteWhole() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written("letter.rtf", Letter, Encoding.Latin1), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            CollectionAssert.AreEquivalent(
                new[] { "read_document", "read_paragraphs", "find_text", "copy_visible_text", "edit_paragraphs", "replace_in_range", "replace_all", "save_file", "reload_from_disk", "save_as", "list_formatting", "apply_formatting", "select_text" },
                vm.GetClientTools().Select(tool => tool.Name).ToArray());
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void AnRtfDocumentBeingEdited_OffersTheClipboardWhereTheCaretStands() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written("letter.rtf", Letter, Encoding.Latin1), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            var engine = PageEngines.Show(vm.Editor, vm.WrittenIn);
            await vm.ToggleEditingCommand.ExecuteAsync(null);

            CollectionAssert.Contains(engine.RibbonAtCaret()?.Controls.Select(control => control.Id).ToArray(), "paste", "so the page's formatting bar shows");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-read-units")]
    public void AnRtfDocument_IsReadAsTheWordsItDraws_AParagraphAtATime() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written("letter.rtf", Letter, Encoding.Latin1), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            var whole = await Run(vm, "read_document");
            Assert.AreEqual("Dear Ada,\nThe caf\u00E9 opens at nine.", whole.ModelText, "never its control words");

            var read = await Run(vm, "read_paragraphs", new JsonObject { ["start_paragraph"] = 2, ["count"] = 5 });
            StringAssert.StartsWith(read.ModelText, "2: The caf\u00E9 opens at nine.\n");
            StringAssert.Contains(read.ModelText, "End of the document; 2 paragraphs");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-find-text")]
    public void FindText_NamesTheParagraphsItFoundIn_AndShowsTheMatchesOnThePage() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written("letter.rtf", Letter, Encoding.Latin1), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            var found = await Run(vm, "find_text", new JsonObject { ["query"] = "caf\u00E9" });
            StringAssert.Contains(found.ModelText, "paragraph 2: The caf\u00E9 opens at nine.");
            Assert.IsTrue(vm.IsSearchActive, "the search is shown on the page");

            var none = await Run(vm, "find_text", new JsonObject { ["query"] = "ansi" });
            Assert.AreEqual("Nothing matched.", none.ModelText, "a control word is never found");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-edit-units")]
    public void EditParagraphs_StartsEditing_WritesThroughTheDocument_AndCanBeTakenBack() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written("letter.rtf", Letter, Encoding.Latin1), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            Assert.IsTrue(vm.IsReadOnly);

            var edited = await Run(vm, "edit_paragraphs", new JsonObject { ["start_paragraph"] = 2, ["end_paragraph"] = 2, ["new_text"] = "We open at ten." });

            Assert.IsFalse(edited.IsError, edited.ModelText);
            Assert.IsTrue(vm.IsEditing, "an edit starts editing, as the reader's would");
            Assert.AreEqual("Dear Ada,\nWe open at ten.", vm.Units.Text);
            StringAssert.Contains(vm.Source, @"{\fonttbl{\f0 Arial;}}", "nothing this reader does not draw changes");
            Assert.IsTrue(vm.IsDirty);
            Assert.IsTrue(vm.Document.CanUndo, "the reader can take it back");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-edit-units")]
    public void EditLines_InAMarkdownDocument_WritesItsSourceLines() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new MarkdownWritingFormat(), Written("notes.md", "# Notes\n\nfirst\nsecond\n"), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            await Run(vm, "edit_lines", new JsonObject { ["start_line"] = 3, ["end_line"] = 3, ["new_text"] = "one\ntwo" });
            Assert.AreEqual("# Notes\n\none\ntwo\nsecond\n", vm.Source);

            await Run(vm, "edit_lines", new JsonObject { ["start_line"] = 2, ["end_line"] = 1, ["new_text"] = "Intro." });
            Assert.AreEqual("# Notes\nIntro.\n\none\ntwo\nsecond\n", vm.Source);

            var refused = await Run(vm, "edit_lines", new JsonObject { ["start_line"] = 40, ["end_line"] = 41, ["new_text"] = "x" });
            Assert.IsTrue(refused.IsError, "lines that are not there are not written");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-replace-in-range")]
    public void Replacing_FindsTheWordsAsRead_InTheRangeAsked() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new MarkdownWritingFormat(), Written("notes.md", "alpha\nalpha alpha\nalpha\n"), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            var ranged = await Run(vm, "replace_in_range", new JsonObject { ["start_line"] = 2, ["end_line"] = 2, ["find"] = "alpha", ["replace"] = "$1" });
            StringAssert.Contains(ranged.Summary, "2");
            Assert.AreEqual("alpha\n$1 $1\nalpha\n", vm.Source, "without regex, what is written is the words given — a $ is a $");

            var all = await Run(vm, "replace_all", new JsonObject { ["find"] = "AL(PHA)", ["replace"] = "<$1>", ["regex"] = true });
            StringAssert.Contains(all.Summary, "2");
            Assert.AreEqual("<pha>\n$1 $1\n<pha>\n", vm.Source, "case is ignored unless asked for, and a group is written where it is named");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-edit-units")]
    public void AnEdit_IsWritten_WhileAnotherProgramWritesTheFile_AndItsSave_IsRefusedSayingWhy() => AsyncPump.Run(async () =>
    {
        var path = Written("busy.md", "# Busy\n");
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            ToolResult edited, saved;
            using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                edited = await Run(vm, "replace_all", new JsonObject { ["find"] = "Busy", ["replace"] = "Free" });
                saved = await Run(vm, "save_file", new JsonObject());
            }

            Assert.IsFalse(edited.IsError, "editing holds nothing, so another program writing the file stops no edit");
            Assert.AreEqual("# Free\n", vm.Source);
            Assert.IsTrue(saved.IsError);
            StringAssert.Contains(saved.ModelText, "in use by another program");
            Assert.AreEqual("# Busy\n", File.ReadAllText(path), "nothing is written over another program's writing");
            Assert.IsTrue(vm.IsDirty, "and the edit is kept, unsaved");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-copy-visible-text")]
    public void WhatIsOnScreen_IsToldInTheContext_AndCopied() => AsyncPump.Run(async () =>
    {
        var clipboard = Substitute.For<IShellClipboard>();
        clipboard.WriteAsync(default(IDragPayload)!, default).ReturnsForAnyArgs(true);

        var vm = new WritingViewModel(new RtfWritingFormat(), Written("letter.rtf", Letter, Encoding.Latin1), Shell(clipboard), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            var second = Letter.IndexOf("The caf", StringComparison.Ordinal);
            vm.ShownStretch = () => (second, Letter.Length);

            var context = vm.GetContext();
            StringAssert.Contains(context, "On screen, paragraphs 2–2:");
            StringAssert.Contains(context, "2: The caf\u00E9 opens at nine.");
            Assert.IsFalse(context.Contains("view", StringComparison.Ordinal), "one view: there is none to name");

            var copied = await Run(vm, "copy_visible_text");
            Assert.IsFalse(copied.IsError);
            await clipboard.Received(1).WriteAsync(Arg.Is<IDragPayload>(payload => (string?)((ComposedPayload)payload).Read(DragKinds.Text) == "The caf\u00E9 opens at nine."), Arg.Any<CancellationToken>());
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    [CoversNode("writing-ai-preview")]
    public void ThePreview_IsTheDocumentInTheLanguageItIsWrittenIn() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written("letter.rtf", Letter, Encoding.Latin1), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            var preview = (WritingContextPreview)vm.CreateContextPreview();
            Assert.AreEqual(Letter, preview.Source);
            Assert.AreEqual(vm.WrittenIn, preview.WrittenIn, "drawn as RTF, not shown as Markdown");
        }
        finally { vm.Release(); }
    });
}
