using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Markdown;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using System.IO;
using System.Threading;

namespace Nexaflow.Tests.Features.Markdown;

/// <summary>Printing a document: what the view draws is handed to the platform's printer, and a printer that will not take it is said.</summary>
[TestClass]
[CoversNode("markdown-print")]
public class MarkdownPrintTests
{
    [TestMethod]
    public async Task PrintingHandsTheDocumentAsDrawnToThePrinter_AndAPrinterThatWillNotTakeItIsSaid()
    {
        var path = TestTemp.CreateFile(".md");
        File.WriteAllText(path, "# Notes\n\nA line.\n");
        var shell = Substitute.For<IShellServices>();
        var printing = Substitute.For<IPrinting>();
        printing.PrintAsync(Arg.Any<IPrintable>(), Arg.Any<CancellationToken>()).Returns(PrintOutcome.Failed("out of paper"));
        var printable = Substitute.For<IPrintable>();

        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance, printing: printing) { Printable = () => printable };
        await vm.Loaded;
        await vm.PrintCommand.ExecuteAsync(null);

        await printing.Received(1).PrintAsync(printable, Arg.Any<CancellationToken>());
        shell.Received(1).ShowError(Arg.Is<string>(said => said.Contains("out of paper")));
    }

    [TestMethod]
    public async Task WithNoPrinter_ThereIsNothingToPrintWith()
    {
        var path = TestTemp.CreateFile(".md");
        File.WriteAllText(path, "# Notes\n");

        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);
        await vm.Loaded;

        Assert.IsFalse(vm.PrintCommand.CanExecute(null));
    }
}
