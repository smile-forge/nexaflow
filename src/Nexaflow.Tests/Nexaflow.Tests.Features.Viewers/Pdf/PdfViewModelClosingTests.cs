using Nexaflow.Features.Common;
using Nexaflow.Features.Pdf;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>A reader closed while it is still opening its document lets the opening go, rather than reading on into what it let go of.</summary>
[TestClass]
public class PdfViewModelClosingTests
{
    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-panel")]
    public async Task AReaderClosedWhileItsPagesAreShown_StopsOpening_WithoutAFault()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        var vm = new PdfViewModel(TestSampleData.Path("pdf", "outline.pdf"), shell, VirtualFileSystem.Instance, new PdfConfig());

        // The page count is told before the pages are read, so the tab closes there: in the middle of opening.
        vm.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(PdfViewModel.PageCount)) vm.Dispose();
        };

        await vm.LoadAsync();

        Assert.AreEqual(0, vm.Properties.Count, "a reader closed before its panel was read reads nothing into it");
    }
}
