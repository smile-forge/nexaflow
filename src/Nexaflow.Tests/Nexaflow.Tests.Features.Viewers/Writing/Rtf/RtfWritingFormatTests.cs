using System.IO;
using System.Text;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Rtf;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Writing.Rtf;

/// <summary>
/// A rich-text document on a Writing page: drawn as the RTF it is, every byte the character of its number; one view and no outline; a
/// footer of the words and paragraphs it draws; a file that is not RTF refused rather than drawn; and what is saved exactly what it holds.
/// </summary>
[TestClass]
[CoversNode("writing-rtf")]
public class RtfWritingFormatTests
{
    private const string Letter = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}\pard Dear {\b Ada},\par The caf\'e9 opens at nine.\par}";

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = TestTemp.CreateSubdirectory("nexaflow-rtf-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private string Written(byte[] bytes, string name = "letter.rtf")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string Written(string rtf) => Written(Encoding.Latin1.GetBytes(rtf));

    private static IShellServices Shell(Action<Action>? settled = null)
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(true);
        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(Substitute.For<IFileWatch>());
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Do<Action>(elapsed => settled?.Invoke(elapsed)), Arg.Any<UiTimerPriority>())
             .Returns(Substitute.For<IUiTimer>());
        return shell;
    }

    [TestMethod]
    public void ADocument_IsHandedToTheSurfaceAsTheRtfItIs_OneView_NoOutline() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written(Letter), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            Assert.AreEqual(RtfParser.Language, vm.WrittenIn);
            Assert.AreEqual(Letter, vm.Document.ToString(), "the RTF itself, not anything made of it");
            Assert.IsFalse(vm.HasViewChoice, "one view: its control words are not worth writing by hand");
            Assert.IsFalse(vm.OffersOutline, "its headings are styles its reader does not name");
            Assert.IsTrue(vm.IsReadOnly, "read-only until editing starts");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void AByteLeftPastSevenBits_ReachesTheReaderAsTheByteItIs() => AsyncPump.Run(async () =>
    {
        var bytes = Encoding.ASCII.GetBytes(@"{\rtf1\ansi caf? \par}");
        bytes[Array.IndexOf(bytes, (byte)'?')] = 0xE9;

        var vm = new WritingViewModel(new RtfWritingFormat(), Written(bytes), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            StringAssert.Contains(vm.Document.ToString(), "caf\u00E9", "each byte the character of the same number, for the reader to read in the document's code page");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void TheFooter_CountsTheWordsAndParagraphsItDraws_AndTheFilesSize() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new RtfWritingFormat(), Written(Letter), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            PageEngines.Show(vm.Editor, vm.WrittenIn);

            Assert.AreEqual(3, vm.StatusItems.Count, "words, paragraphs and the file's size");
            StringAssert.Contains(vm.StatusItems[0].Text, "7", "Dear Ada, / The café opens at nine.");
            StringAssert.Contains(vm.StatusItems[1].Text, "2");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void TheFooter_IsCountedAgainOnceChangesSettle_NotAtEveryKey() => AsyncPump.Run(async () =>
    {
        Action? settle = null;
        var vm = new WritingViewModel(new RtfWritingFormat(), Written(Letter), Shell(settled: elapsed => settle = elapsed), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            PageEngines.Show(vm.Editor, vm.WrittenIn);
            await vm.ToggleEditingCommand.ExecuteAsync(null);

            var at = vm.Document.ToString().IndexOf("Dear", StringComparison.Ordinal);
            vm.Document.Write(ContentChange.Write(at, 0, "My "));
            StringAssert.Contains(vm.StatusItems[0].Text, "7", "a change says the counts are stale; they are not read again yet");

            Assert.IsNotNull(settle, "the page counts once changes settle");
            settle!();
            StringAssert.Contains(vm.StatusItems[0].Text, "8");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void AFileThatIsNotRtf_IsRefused_AndSaysWhy_RatherThanDrawnAsADocument() => AsyncPump.Run(async () =>
    {
        var shell = Shell();
        var vm = new WritingViewModel(new RtfWritingFormat(), Written("just words"), shell, VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            Assert.AreEqual(string.Empty, vm.Document.ToString(), "nothing of it is drawn");
            shell.Received().ShowError(Arg.Is<string>(said => said.Contains("rtf", StringComparison.OrdinalIgnoreCase)));
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void WhatIsSaved_IsWhatItHolds_ByteForByte_WithWhatWasWrittenIn() => AsyncPump.Run(async () =>
    {
        var bytes = Encoding.Latin1.GetBytes(Letter.Replace("Dear", "Se?or") + "\r\n");
        bytes[Array.IndexOf(bytes, (byte)'?')] = 0xF1; // a byte past seven bits, in what is not written over
        var path = Written(bytes);

        var vm = new WritingViewModel(new RtfWritingFormat(), path, Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            await vm.ToggleEditingCommand.ExecuteAsync(null);

            var at = vm.Document.ToString().IndexOf("nine", StringComparison.Ordinal) + "nine".Length;
            vm.Document.Write(ContentChange.Write(at, 0, " sharp"));
            await vm.SaveCommand.ExecuteAsync(null);

            var expected = Encoding.Latin1.GetString(bytes).Insert(Encoding.Latin1.GetString(bytes).IndexOf("nine", StringComparison.Ordinal) + 4, " sharp");
            CollectionAssert.AreEqual(Encoding.Latin1.GetBytes(expected), File.ReadAllBytes(path), "every byte not written over kept, its line ending too");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void TheFormat_IsRichText_ForRtfFiles_CountedInParagraphs()
    {
        var format = new RtfWritingFormat();

        CollectionAssert.AreEqual(new[] { ".rtf" }, format.Extensions.ToArray());
        Assert.AreEqual(WritingUnit.Paragraphs, format.Unit);
        Assert.AreEqual(WritingViews.Rendered, format.Views);
        Assert.IsFalse(format.WritesAsTyped, "what is typed is words among formatting, never the source as a whole");
        Assert.AreEqual(Encoding.Latin1, format.Encoding);
        Assert.AreEqual("Dear Ada,\nThe caf\u00E9 opens at nine.", format.UnitsOf(Letter).Text, "read a paragraph to a line, as drawn");
    }
}
