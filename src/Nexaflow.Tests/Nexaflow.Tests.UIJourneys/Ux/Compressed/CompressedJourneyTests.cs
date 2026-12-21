using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The archive inspector and the archive actions do what they are for, end to end, on a copy of the sample zip in a folder of the
/// journey's own, so what they write is the journey's. <b>As Archive</b> opens it on its entries, its folders open since it is small; a folder row's chevron closes and opens it; a
/// "?" search from the AI bar narrows the tree to the hits and the folders above them, and clearing it lets every entry back; the
/// integrity test runs; each overlay opens and closes without committing anything. Then the file pane walks into the zip like a folder,
/// <b>Unzip here</b> extracts it beside itself, and <b>Zip It</b> packs that folder again — as a zip, and as a tar.gz once Options says
/// that is what Zip It makes.
/// <para>
/// The overlays are input-blocking scrims, so each is opened and closed as a pair; their option buttons and OK perform a repackage or
/// commit a password, so they are present-checked and never pressed.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("compressed-actionbar")]
public class CompressedJourneyTests : OptionsOverlayJourney
{
    [TestMethod]
    [CoversNode("compressed-overlays")]
    [JourneyCovers("node:compressed-fileactions")]
    [JourneyCovers("node:compressed-search")]
    [JourneyCovers("node:compressed-vfs")]
    [JourneyCovers("config:CompressedConfig.DefaultFormat")]
    public void An_archive_is_inspected_searched_walked_into_extracted_and_packed_again()
    {
        var folder = TestTemp.CreateSubdirectory("ux-archive-").FullName;
        File.Copy(Path.Combine(TestSampleData.Path("archive"), "sample.zip"), Path.Combine(folder, "sample.zip"));

        var view = OpenFileVia(folder, "sample.zip", "OpenAsArchiveAction", "CompressedView");
        Assert.IsNotNull(view, "CompressedView did not open via the 'As Archive' action.");

        // ── The facts and the tree ────────────────────────────────────────────
        CheckPresent("Entry count", "Compressed_EntryCount");
        CheckPresent("Signature status", "Compressed_SignatureText");
        CheckPresent("Status line", "Compressed_Status");
        CheckPresent("Entry list", "Compressed_EntryList");
        Check("Its entries are listed: readme.txt and the docs folder", () =>
            WaitForName("readme.txt", 5) is not null && WaitForName("docs", 5) is not null);
        // A small archive opens with its first level open, so what docs holds is shown from the start.
        Check("A small archive opens with its folders open: docs shows data.json", () => WaitForFs(() => InEntryList("data.json"), 5));
        CheckDoes("The docs folder's chevron closes it", "FileList_OutlineToggle", () => WaitForFs(() => !InEntryList("data.json"), 5));
        CheckDoes("and opens it again", "FileList_OutlineToggle", () => WaitForFs(() => InEntryList("data.json"), 5));

        // ── "?" from the AI bar ───────────────────────────────────────────────
        Check("'?data' narrows the tree to data.json and the folder above it", () =>
            AskTheAiBar("?data") && WaitForId("Compressed_SearchStatus", 5) is not null
            && WaitForFs(() => InEntryList("data.json") && !InEntryList("readme.txt"), 5));
        CheckDoes("Clearing the search lets every entry back", "Compressed_SearchClear",
                  () => WaitForFs(() => InEntryList("readme.txt"), 5));

        // ── The action bar: what writes is present, never pressed ─────────────
        CheckPresent("Extract",  "Compressed_Extract");
        CheckPresent("Add file", "Compressed_AddFile");
        CheckPresent("Sign",     "Compressed_Sign");
        CheckPresent("Sig Check", "Compressed_Verify");
        CheckInvoke("Test (integrity check)", "Compressed_Test");

        RoundTripOverlay("Encrypt",    "Compressed_Encrypt",    "Compressed_PasswordCancel");
        RoundTripOverlay("Decrypt",    "Compressed_Decrypt",    "Compressed_PasswordCancel");
        RoundTripOverlay("Recompress", "Compressed_Recompress", "Compressed_ChoiceCancel", "Compressed_RecompressOption");
        RoundTripOverlay("Convert",    "Compressed_Convert",    "Compressed_ChoiceCancel", "Compressed_ConvertOption");
        CheckDoes("The password overlay reopens for its OK", "Compressed_Encrypt", () => WaitForId("Compressed_PasswordOk", 4) is not null);
        CheckPresent("Password box", "Compressed_PasswordEntry");
        CheckPresent("Password OK", "Compressed_PasswordOk");
        CheckDoes("and closes again", "Compressed_PasswordCancel", () => WaitForId("Compressed_PasswordCancel", 3) is null);

        // ── The zip as a folder ───────────────────────────────────────────────
        Check("'>' and a folder inside the zip, typed in the AI bar, take the file pane into it", () =>
        ToTheFilePane() && AskTheAiBar(">" + Path.Combine(folder, "sample.zip", "docs"))
        && WaitFor(() => WaitForId("Chrome_BreadcrumbBar", 1)?.FindFirstDescendant(cf => cf.ByName("docs")), 10) is not null
        && FindInFileList("data.json", 10) is not null);

        // ── Unzip here, and Zip It ────────────────────────────────────────────
        Check("Unzip here extracts the zip into a folder beside it", () =>
            RunFileAction(folder, "sample.zip", "UnzipHereAction")
            && WaitForFs(() => File.Exists(Path.Combine(folder, "sample", "readme.txt"))
                               && File.Exists(Path.Combine(folder, "sample", "docs", "data.json")), 15));
        Check("Zip It packs that folder into an archive of its own", () =>
            RunFileAction(folder, "sample", "ZipItAction")
            && WaitForFs(() => Directory.GetFiles(folder, "*.zip").Length == 2, 15));

        // ── What Zip It makes is Options' to say ──────────────────────────────
        var list = OpenOptions();
        SelectSection(list, "Compressed", "cfg_DefaultFormat");
        Check("Default Zip It format: tar.gz", () => ChooseSetting("cfg_DefaultFormat", "tar.gz"));
        Check("Save keeps it and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();
        Check("Zip It then packs the folder as a tar.gz", () =>
            RunFileAction(folder, "sample", "ZipItAction")
            && WaitForFs(() => Directory.GetFiles(folder, "*.tar.gz").Length == 1, 15));

        AssertJourney();
    }

    /// <summary>Whether the archive's entry list shows a row named <paramref name="name"/>.</summary>
    private bool InEntryList(string name) =>
        WaitForId("Compressed_EntryList", 1)?.FindFirstDescendant(cf => cf.ByName(name)) is not null;

    /// <summary>Selects <paramref name="name"/> in <paramref name="folder"/> and presses the action-strip button it offers.</summary>
    private bool RunFileAction(string folder, string name, string actionId)
    {
        NavigateFileBrowserTo(folder);
        if (!SelectInFileList(name, 10)) return false;
        if (WaitForId(actionId, 6) is not { } action) return false;
        action.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// Opens and dismisses one overlay, asserting both halves. When <paramref name="optionId"/> is given, the option inside is asserted
    /// present while the overlay is up; never pressed, since picking one performs the repackage.
    /// </summary>
    private void RoundTripOverlay(string label, string openId, string cancelId, string? optionId = null)
    {
        var opener = WaitForId(openId, 5);
        if (opener is null) { CheckPresent(label, openId); return; }
        // Encrypt/Decrypt need an IArchiveEncryptor in the feature catalog; without that codec assembly both stay disabled.
        if (!opener.IsEnabled) { CheckPresent($"{label} (disabled on this run)", openId); return; }

        CheckDoes($"{label} opens its overlay", openId, () => WaitForId(cancelId, 4) is not null);
        if (optionId is not null) CheckPresent($"{label} option button", optionId);
        CheckDoes($"{label} overlay closes", cancelId, () => WaitForId(cancelId, 3) is null);
    }

    /// <summary>Brings the file pane's tab to the front.</summary>
    private bool ToTheFilePane()
    {
        if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_FileSystem")) is not { } tab) return false;
        tab.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
