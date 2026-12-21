using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The largest PDF the reader analyses is Options' to say: a document a little over a megabyte has its properties and contents read
/// under the limit as it comes, and, once Options lowers it to one megabyte, opens with its pages shown and the panel saying why the
/// rest is not read.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("pdf")]
public class PdfSettingsJourneyTests : OptionsOverlayJourney
{
    private string _folder = string.Empty;

    [TestMethod]
    [JourneyCovers("config:PdfConfig.ViewerMaxFileSizeMb")]
    public void The_largest_PDF_the_reader_analyses_is_what_Options_says()
    {
        _folder = TestTemp.CreateSubdirectory("ux-pdf-limit-").FullName;
        Padded(TestSampleData.Path("pdf", "text.pdf"), Path.Combine(_folder, "big.pdf"));

        RunStep("under the limit as it comes, the document's contents are read", UnderTheLimit);
        RunStep("Options lowers the limit to one megabyte", LowerTheLimit);
        RunStep("over it, the pages are shown and the panel says why the rest is not read", OverTheLimit);

        AssertJourney();
    }

    private void UnderTheLimit()
    {
        Check("big.pdf opens in the reader", () => Opened("big.pdf"));
        Check("and its panel reads it, saying nothing of a limit", () =>
            WaitForFs(() => WaitForId("Pdf_PanelStatus", 1) is null, 15));
    }

    private void LowerTheLimit()
    {
        var list = OpenOptions();
        SelectSection(list, "PDF", "cfg_ViewerMaxFileSizeMb");
        Check("Largest file the reader analyses: 1 MB", () => EnterSetting("cfg_ViewerMaxFileSizeMb", "1"));
        Check("Save keeps it and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();
    }

    private void OverTheLimit()
    {
        Check("big.pdf opens in the reader again", () => Opened("big.pdf"));
        Check("its pages shown", () => WaitForId("Pdf_Pages", 10) is not null);
        Check("and its panel saying it is past the 1 MB limit", () =>
            WaitForFs(() => WaitForId("Pdf_PanelStatus", 1)?.AsTextBox().Text.Contains("past the 1 MB limit") == true, 10));
    }

    /// <summary>
    /// <paramref name="source"/> written to <paramref name="target"/> a little over a megabyte long, and as readable: a comment that long is
    /// added after its end, then where its cross-reference stands said again, as an update appended to a PDF says it — so a reader looking
    /// at the file's end still finds it.
    /// </summary>
    private static void Padded(string source, string target)
    {
        var bytes = File.ReadAllBytes(source);
        var tail  = System.Text.Encoding.ASCII.GetString(bytes, Math.Max(0, bytes.Length - 1024), Math.Min(1024, bytes.Length));
        var xref  = System.Text.RegularExpressions.Regex.Matches(tail, @"startxref\s+(\d+)").Last().Groups[1].Value;

        using var file = File.Create(target);
        file.Write(bytes);
        file.Write(System.Text.Encoding.ASCII.GetBytes("\n%" + new string(' ', 1_200_000) + "\nstartxref\n" + xref + "\n%%EOF\n"));
    }

    /// <summary>Whether <paramref name="fileName"/>, double-clicked in the journey's folder, opened in the reader.</summary>
    private bool Opened(string fileName)
    {
        NavigateFileBrowserTo(_folder);
        if (FindInFileList(fileName, 8) is not { } row) return false;
        row.DoubleClick();
        Wait.UntilInputIsProcessed();
        return WaitForId("PdfView", 20) is not null;
    }
}
