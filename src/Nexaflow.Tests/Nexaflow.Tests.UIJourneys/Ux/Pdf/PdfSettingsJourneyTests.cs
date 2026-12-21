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
    [JourneyCovers("node:pdf-extract-images")]
    [JourneyCovers("node:win-cux-folder-picker")]
    public void The_largest_PDF_the_reader_analyses_is_what_Options_says()
    {
        _folder = TestTemp.CreateSubdirectory("ux-pdf-limit-").FullName;
        Padded(TestSampleData.Path("pdf", "text.pdf"), Path.Combine(_folder, "big.pdf"));

        RunStep("under the limit as it comes, the document's contents are read", UnderTheLimit);
        RunStep("Options lowers the limit to one megabyte", LowerTheLimit);
        RunStep("over it, the pages are shown and the panel says why the rest is not read", OverTheLimit);
        RunStep("Extract images writes each distinct picture into the folder picked", ImagesExtractedWherePicked);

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

    /// <summary>
    /// Two documents picked out and their images extracted: the picker opens on their folder, and the folder chosen in it is where the
    /// images go — the JPEG as it was, and a picture the other document draws twice written once.
    /// </summary>
    private void ImagesExtractedWherePicked()
    {
        var folder = TestTemp.CreateSubdirectory("ux-pdf-images-").FullName;
        foreach (var name in new[] { "jpeg-image.pdf", "repeated-image.pdf" })
            File.Copy(TestSampleData.Path("pdf", name), Path.Combine(folder, name));
        var into = Directory.CreateDirectory(Path.Combine(folder, "images")).FullName;

        NavigateFileBrowserTo(folder);
        Check("both documents are picked out", () => SelectInFileList("jpeg-image.pdf", 8) && AlsoPicked("repeated-image.pdf"));
        CheckInvoke("Extract images", "ExtractImagesAction");
        Check("a folder picker asks where, opening on the documents' own folder", () =>
            WaitFor(() => FindInAppWindows("FolderBrowser_Ok"), 10) is not null && WaitFor(() => PickerRow("images"), 5) is not null);
        Check("the folder chosen in it is where the images go", () =>
            PickerRow("images") is { } row && Clicked(row) && PressInDialog("FolderBrowser_Ok"));
        Check("each distinct picture is written once: the JPEG as it was, the repeated picture once", () => WaitForFs(() =>
            Directory.EnumerateFiles(into, "*", SearchOption.AllDirectories).ToList() is { Count: 2 } written
            && written.Any(file => file.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)), 20));
    }

    /// <summary>The row named <paramref name="name"/> Ctrl+clicked, so it joins what is picked out.</summary>
    private bool AlsoPicked(string name)
    {
        if (FindInFileList(name, 5) is not { } row) return false;
        Keyboard.Press(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL);
        try { row.Click(); }
        finally { Keyboard.Release(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL); }
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// A row of the picker's list named <paramref name="name"/>: the picker is a window over this one, searched from itself, so the file
    /// list behind it — which can list a row of that name too — is not.
    /// </summary>
    private AutomationElement? PickerRow(string name) =>
        MainWindow.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Window))
                  .Concat(Automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(App.ProcessId).And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.Window))))
                  .Where(window => window.FindFirstDescendant(cf => cf.ByAutomationId("FolderBrowser_Ok")) is not null)
                  .Select(window => window.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem).And(cf.ByName(name))))
                  .FirstOrDefault(row => row is not null);

    private static bool Clicked(AutomationElement element)
    {
        element.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
