using System;
using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.WindowsAPI;
using FlaUI.Core.Tools;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace Nexaflow.Tests.Features.WindowsFileSystem.UI;

/// <summary>
/// The one UI journey for the file browser, in one launch of the app: the tab loads, the create overlay makes each kind
/// of thing it offers, renaming a file can be started and then cancelled without touching it, a band selects rows, a
/// template defined in Options turns up in that overlay and produces a file with the right content, the Define New wizard
/// walks its pages, the list reads as Explorer's does and keeps up with changes made outside the app, and the operations
/// panel shows a copy, a zip and an extraction (<c>FileSystemJourneyTests.Operations.cs</c>).
/// <para>
/// Launching the app is most of a journey's cost, so every pass runs against the one app, in an order where each uses
/// what the one before proved works — the templated create reuses the overlay the ordinary creates opened, and the
/// operations panel comes last because it opens a second file browser.
/// </para>
/// <para>
/// Checks are soft (<see cref="UiJourneyTestBase.Check"/> and friends) so one broken control still reports
/// the rest; the sequences that depend on a previous step opening something are guarded, so a failure early
/// skips what it invalidates instead of cascading into noise.
/// </para>
/// <para>
/// The timing harness next door stays separate: it is a measurement, categorised Interactive, not a journey.
/// </para>
/// Interactive desktop only — run with <c>--filter "TestCategory=UI"</c>.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("win-file-system")]
public partial class FileSystemJourneyTests : UiJourneyTestBase
{
    /// <summary>A file the folder holds with Windows' hidden flag, which the list leaves out until Hidden files shows it.</summary>
    private const string HiddenName = "kept-out.txt";

    private const string TemplateBody = "TEMPLATE-CONTENT-XYZ";

    /// <summary>The operations pass waits on real copies, zips and extractions of hundreds of megabytes.</summary>
    protected override TimeSpan JourneyBudget => TimeSpan.FromMinutes(6);

    private string _folder = null!;
    private string _sourceTemplate = null!;

    /// <summary>
    /// Smart starts off, so the passes before the listing's read the folder as Explorer lists it — the five bulk files one by
    /// one — and the listing pass turns it on to see them stacked.
    /// </summary>
    protected override void SeedConfig(string configDir)
    {
        base.SeedConfig(configDir);
        var version  = System.Diagnostics.FileVersionInfo.GetVersionInfo(BuiltOutput.App).FileVersion ?? "1.0.0.0";
        var browsing = Path.Combine(configDir, "filebrowsing");
        Directory.CreateDirectory(browsing);
        File.WriteAllText(Path.Combine(browsing, $"config_{version}.json"), """{ "ConfigName": "filebrowsing", "Smart": false }""");
    }

    protected override void OnUISetup()
    {
        _folder = Path.Combine(TestTemp.Root, "nexaflow-fs-journey-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "existing.txt"), "x");   // for the existence warning

        // Enough rows that a band can cross several and still leave empty space to start the drag in.
        for (int i = 1; i <= 5; i++) File.WriteAllText(Path.Combine(_folder, $"bulk-{i}.txt"), "x");

        var hidden = Path.Combine(_folder, HiddenName);
        File.WriteAllText(hidden, "x");
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);

        _sourceTemplate = Path.Combine(TestTemp.Root,
            "nexaflow-tplsrc-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(_sourceTemplate, TemplateBody);
    }

    [TestCleanup]
    public void CleanupFolder()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); } catch { }
        try { if (File.Exists(_sourceTemplate)) File.Delete(_sourceTemplate); } catch { }
        TryDelete(_operationsRoot);
    }

    /// <summary>
    /// Opens the create overlay and picks a type. False when either step doesn't happen, so the caller can
    /// skip the rest of that flow rather than assert against an overlay that never opened.
    /// <para>
    /// Gated on the filename box rather than the overlay: <c>CreateOverlay</c> is a Border, and WPF gives a
    /// Border no automation peer — waiting for it would succeed by finding nothing.
    /// </para>
    /// </summary>
    private bool OpenCreateOverlay(string typeName)
    {
        var newBtn = WaitForId("NewMenuAction", 8);
        if (newBtn is null) return false;
        newBtn.AsButton().Invoke();

        if (WaitForId("CreateFileNameBox", 6) is null) return false;

        var typeBtn = WaitForId(typeName, 6);
        if (typeBtn is null)
        {
            // A kind the app under test does not offer: the overlay is put away, so the flows after this one are not
            // run behind it.
            WaitForId("FileSystem_CreateCancel", 2)?.AsButton().Invoke();
            WaitForGone("CreateFileNameBox", 4);
            return false;
        }
        typeBtn.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// Closes the create overlay with its own Cancel button — the way out when a flow leaves it open.
    /// <para>
    /// It used to press Escape in the filename box, which works and proves nothing about the button
    /// beside it. Cancel is bound to <c>CancelCreateCommand</c> and is the control a user actually
    /// reaches for, so the flow that has to dismiss the overlay anyway is the one that should press it.
    /// </para>
    /// </summary>
    private void DismissCreateOverlay()
    {
        if (WaitForId("CreateFileNameBox", 4) is null) return;

        CheckDoes("Cancel closes the create overlay", "FileSystem_CreateCancel",
                  () => WaitForGone("CreateFileNameBox", 4));
    }

    private void Confirm()
    {
        WaitForId("FileSystem_CreateConfirm")?.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
    }

    /// <summary>Clicks the list's top row, so the selection is that one row.</summary>
    private bool SelectTopRow()
    {
        var top = WaitForId("FileListView", 6)?
            .FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
            .OrderBy(row => row.BoundingRectangle.Top)
            .FirstOrDefault();
        if (top is null) return false;

        top.Click();
        Wait.UntilInputIsProcessed();
        System.Threading.Thread.Sleep(150);
        return true;
    }

    /// <summary>
    /// Band-selects rows by dragging from the empty space below them, and reports how many ended up
    /// selected — <c>-1</c> when the gesture could not be posed at all (no list, no rows, or the rows
    /// fill the list so there is no empty space to start in), which is a skip rather than a failure.
    /// </summary>
    private int BandSelectUpwards(int rowsToCover, bool holdCtrl = false)
    {
        var list = WaitForId("FileListView", 6);
        if (list is null) return -1;

        var rows = list.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
                       .OrderBy(r => r.BoundingRectangle.Top)
                       .ToArray();
        if (rows.Length <= rowsToCover) return -1;

        var listRect = list.BoundingRectangle;
        var last     = rows[^1].BoundingRectangle;
        var target   = rows[^rowsToCover].BoundingRectangle;

        int startY = last.Bottom + 10;
        if (startY >= listRect.Bottom - 4) return -1;   // the rows reach the bottom: nowhere to press

        int x      = target.Left + target.Width / 2;
        var start  = new System.Drawing.Point(x, startY);
        int endY   = target.Top + target.Height / 2;

        FlaUI.Core.Input.Mouse.Position = start;
        if (holdCtrl) Keyboard.Press(VirtualKeyShort.CONTROL);
        FlaUI.Core.Input.Mouse.Down(FlaUI.Core.Input.MouseButton.Left);
        try
        {
            // Several steps rather than one jump: the band has to arm on a move that clears the drag
            // threshold and then track, which is two separate things happening to the same gesture.
            for (int step = 1; step <= 6; step++)
            {
                FlaUI.Core.Input.Mouse.Position =
                    new System.Drawing.Point(x, startY + (endY - startY) * step / 6);
                Wait.UntilInputIsProcessed();
                System.Threading.Thread.Sleep(30);
            }
        }
        finally
        {
            FlaUI.Core.Input.Mouse.Up(FlaUI.Core.Input.MouseButton.Left);
            if (holdCtrl) Keyboard.Release(VirtualKeyShort.CONTROL);
        }

        Wait.UntilInputIsProcessed();
        System.Threading.Thread.Sleep(250);

        return SelectedRows(list);
    }

    /// <summary>
    /// How many of the list's rows are selected: the list's own Selection pattern where it has one, else each row's
    /// SelectionItem — a grid answers for its rows one by one.
    /// </summary>
    private int SelectedRows(AutomationElement list)
    {
        if (list.Patterns.Selection.PatternOrDefault is { } selection) return selection.Selection.Value.Length;

        var rows = list.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem));
        if (rows.Any(row => row.Patterns.SelectionItem.IsSupported))
            return rows.Count(row => row.Patterns.SelectionItem.PatternOrDefault?.IsSelected.Value == true);

        // A grid whose rows say nothing of selection: the footer's "N selected", which is what the reader is told.
        var summary = WaitForId("FileSystem_SelectionSummary", 2)?.Name ?? string.Empty;
        var digits = new string(summary.TakeWhile(char.IsDigit).ToArray());
        return digits.Length > 0 ? int.Parse(digits) : 0;
    }

    [TestMethod]
    [CoversNode("win-file-system-ui")]
    [CoversNode("winfs-create")]
    [CoversNode("winfs-create-template")]
    [CoversNode("winfs-act-rename")]
    [CoversNode("winfs-marquee-select")]
    [CoversNode("winfs-file-icons")]
    [CoversNode("winfs-folder-watch")]
    [CoversNode("file-operations-panel")]
    [CoversNode("winfs-action-strip")]
    public void FileSystem_Controls_RespondInOnePass()
    {
        // ── The tab loads with its primary elements ──────────────────────────────────────
        var tree = TryOpenTabWithElement("DirectoryTree");
        if (tree is null)
            Assert.Inconclusive("Could not open a FileSystem tab via any ribbon button.");

        Check("Directory tree is on screen", () => !tree!.IsOffscreen);
        Check("A file list or a drive list is present", () =>
            MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("FileListView")) is not null ||
            MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("DriveListView")) is not null);
        Check("The app survives loading a file browser tab", () => !App.HasExited);

        // This PC's places sort by their headers too — when the tab opened on This PC, as a fresh one does.
        if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("DriveListView")) is { IsOffscreen: false })
        {
            CheckSortsBy("This PC sorts by name", "DriveListView", "DriveList_Column_Name", reorders: true);
            CheckSortsBy("This PC sorts by type", "DriveListView", "DriveList_Column_Type");
            CheckSortsBy("This PC sorts by size", "DriveListView", "DriveList_Column_Size");

            // Each volume says what file system it has and how full it is, as Explorer's This PC does.
            Check("This PC says a volume's file system and how full it is", () => WaitForFs(() =>
                WaitForId("DriveListView", 1) is { } drives
                && drives.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
                         .Select(TextsOf)
                         .Any(texts => texts.Contains("NTFS") && texts.Any(UsedShare.IsMatch)), Affordable(10)));
        }

        // ── Creating a folder ────────────────────────────────────────────────────────────
        NavigateFileBrowserTo(_folder);

        var opened = OpenCreateOverlay("NewFolderCreateAction");
        Check("Create overlay opens for a folder", () => opened);
        if (opened)
        {
            var box = CheckPresent("Filename box", "CreateFileNameBox");
            if (box is not null)
            {
                box.AsTextBox().Text = "MadeByTest";
                Confirm();
                Check("A new folder is created",
                      () => WaitForFs(() => Directory.Exists(Path.Combine(_folder, "MadeByTest"))));
            }
        }

        // ── Creating a text file, with the name prefilled ────────────────────────────────
        opened = OpenCreateOverlay("BlankTextCreateAction");
        Check("Create overlay opens for a text file", () => opened);
        if (opened)
        {
            var box = CheckPresent("Filename box (text file)", "CreateFileNameBox");
            Check("The text-file name is prefilled", () => box?.AsTextBox().Text == "New File.txt");

            if (box is not null)
            {
                box.AsTextBox().Text = "hello.txt";
                Confirm();
                Check("A new text file is created",
                      () => WaitForFs(() => File.Exists(Path.Combine(_folder, "hello.txt"))));
            }
        }

        // ── A name that already exists is refused, visibly ───────────────────────────────
        opened = OpenCreateOverlay("BlankTextCreateAction");
        Check("Create overlay opens for the existing-name case", () => opened);
        if (opened)
        {
            var box = CheckPresent("Filename box (existing name)", "CreateFileNameBox");
            if (box is not null)
            {
                box.AsTextBox().Text = "existing";        // resolves to the seeded existing.txt
                CheckPresent("Name-clash warning", "CreateNameWarning", 4);
                Check("Create is disabled for a name that already exists", () =>
                    MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("FileSystem_CreateConfirm"))
                        is { } create && !create.Properties.IsEnabled.ValueOrDefault);
            }

            DismissCreateOverlay();   // nothing was created, and the next flow needs the overlay closed
        }

        // ── Rename: cancelling the prompt leaves the file alone and the page usable ──────
        // The reported bug: starting a rename and changing your mind. Cancel has to close the
        // prompt, leave the name on disk untouched, and leave a second rename possible.
        var row = WaitForName("existing.txt", 8);
        Check("The seeded file is listed", () => row is not null);
        if (row is not null)
        {
            row.Click();                    // select → the strip lists this file's actions
            Wait.UntilInputIsProcessed();
            System.Threading.Thread.Sleep(200);

            CheckInvoke("Rename action", "RenameFile", 6);

            var box = CheckPresent("Rename prompt", "ShellPromptBox", 5);
            Check("The rename prompt is seeded with the current name",
                  () => box?.AsTextBox().Text == "existing.txt");

            if (box is not null)
            {
                box.AsTextBox().Text = "changed-my-mind.txt";   // typed, then thought better of it
                Wait.UntilInputIsProcessed();
            }

            CheckInvoke("Rename prompt Cancel", "ShellPromptCancel", 5);

            Check("Cancel closes the rename prompt",
                  () => WaitForGone("ShellPromptBox", 4));
            Check("Cancel renames nothing", () =>
                File.Exists(Path.Combine(_folder, "existing.txt")) &&
                !File.Exists(Path.Combine(_folder, "changed-my-mind.txt")));

            // …and the page is still live: the same rename runs again, this time to completion.
            CheckInvoke("Rename action after a cancel", "RenameFile", 6);
            var box2 = CheckPresent("Rename prompt reopens after a cancel", "ShellPromptBox", 5);
            if (box2 is not null)
            {
                box2.AsTextBox().Text = "renamed.txt";
                Wait.UntilInputIsProcessed();
                CheckInvoke("Rename prompt OK", "ShellPromptOk", 5);
                Check("Confirming the prompt renames the file",
                      () => WaitForFs(() => File.Exists(Path.Combine(_folder, "renamed.txt"))));
            }
        }

        // ── Band-select: press below the rows and drag up across them ────────────────────
        // The gesture the list had no answer for: click, Ctrl-click and Shift-click all worked, but a
        // drag starting in the empty space did nothing at all.
        int banded = BandSelectUpwards(rowsToCover: 3);
        if (banded < 0)
        {
            Check("Band-select could not be posed (no empty space below the rows)", () => true);
        }
        else
        {
            Check("Dragging a band up over three rows selects exactly those three", () => banded == 3);

            // One row picked at the top, then a Ctrl+band over the bottom two: three if the band added to the
            // selection, two if it replaced it. A second band over rows the first already held could not tell.
            int withCtrl = SelectTopRow() ? BandSelectUpwards(rowsToCover: 2, holdCtrl: true) : -1;
            Check("Ctrl+band adds to the selection instead of replacing it",
                  () => withCtrl < 0 || withCtrl == 3);
        }

        // ── A template defined in Options reaches the create overlay ─────────────────────
        var optionsBtn = WaitForName("Options", 6);
        if (optionsBtn is null)
        {
            AssertJourney();
            Assert.Inconclusive("Could not find the Options button; the templated-create half was not run.");
        }

        optionsBtn!.AsButton().Invoke();

        // The section list virtualises and a feature's sections follow Core's, so the row is scrolled into view, not
        // looked for among the rows on screen.
        var sections = WaitForId("Options_SectionList", 6);
        Check("Options lists its sections", () => sections is not null);
        if (sections is not null) SelectSection(sections, "Templated Create", "TemplatedCreate_Add");

        var add = CheckPresent("Add-template button", "TemplatedCreate_Add", 5);
        if (add is not null)
        {
            add.AsButton().Invoke();
            Wait.UntilInputIsProcessed();

            SetText("TemplateNameBox", "My Note");
            SetText("TemplateExtBox", ".md");
            SetText("TemplateIconBox", "📝");
            SetText("TemplateSourceBox", _sourceTemplate);

            var save = WaitForName("Save", 5);
            Check("Options offers a Save", () => save is not null);
            save?.AsButton().Invoke();
            Wait.UntilInputIsProcessed();

            // The template file is copied into the isolated config dir, content intact.
            var tplDir = Path.Combine(ConfigDir, "templatedcreate", "templates");
            var copied = WaitForFs(() => Directory.Exists(tplDir) && Directory.GetFiles(tplDir).Length > 0, 8);
            Check("The template file is copied into appdata", () => copied);
            Check("The copied template keeps its content", () =>
                copied && File.ReadAllText(Directory.GetFiles(tplDir).First()) == TemplateBody);
        }

        // The tab is still on _folder, so the overlay should now offer the new type.
        opened = OpenCreateOverlay("Template_My Note");
        Check("The new template is offered in the create overlay", () => opened);
        if (opened)
        {
            SetText("CreateFileNameBox", "from-template.md");
            Confirm();

            var outFile = Path.Combine(_folder, "from-template.md");
            var made = WaitForFs(() => File.Exists(outFile), 8);
            Check("A file is created from the template", () => made);
            Check("The created file has the template's content",
                  () => made && File.ReadAllText(outFile) == TemplateBody);
        }

        RunDefineNewWizardPass();
        RunListingPass();
        RunActionStripPass();
        RunOperationsPanelPass();
        RunTabsPass();

        AssertJourney();
    }

    /// <summary>
    /// The list as it reads: a file's Type is the shell's name for its kind, there is no Status column outside a folder a
    /// sync provider keeps, every row wears its shell icon (a picture of the list is kept to look at — an icon is drawn, not
    /// a control the automation tree can read), and a file made or deleted by something other than the app appears and
    /// goes without a refresh.
    /// </summary>
    private void RunListingPass()
    {
        NavigateFileBrowserTo(_folder);
        var list = WaitForId("FileListView", 8);
        if (list is null)
        {
            Check("the file list is on screen for the listing pass", () => false);
            return;
        }

        // What a kind of file is called depends on what is installed — the sandbox has nothing for .txt, so the shell
        // calls it "TXT File" — but a folder is always the shell's "File folder", and a file is never its bare extension.
        Check("Type is the shell's name for each kind: a folder is a 'File folder', a file not its bare extension", () =>
        {
            FindInFileList("MadeByTest", Affordable(8));
            return TypeShownFor(list, "MadeByTest") == "File folder"
                && TypeShownFor(list, "hello.txt") is { Length: > 0 } text && text != "TXT";
        });

        // A hidden file is left out of the list until Hidden files, above the actions, shows it; switched off again, it goes.
        Check("a hidden file is left out of the list", () =>
            FindInFileList("bulk-1.txt", Affordable(8)) is not null && list.FindFirstChild(cf => cf.ByName(HiddenName)) is null);
        Check("Hidden files lists it", () =>
            SetToggle("FileSystem_HiddenFilesToggle", true) && FindInFileList(HiddenName, Affordable(8)) is not null);
        Check("Hidden files off leaves it out again", () =>
            SetToggle("FileSystem_HiddenFilesToggle", false)
            && WaitForFs(() => list.FindFirstChild(cf => cf.ByName(HiddenName)) is null, Affordable(8)));

        Check("no Status column outside a synced folder", () =>
            list.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.HeaderItem).And(cf.ByName("Status"))) is null);

        // A name typed over in place — F2 on the selected row, as in Explorer — renames the file and keeps its extension.
        Check("F2 types over the selected file's name, and Enter renames it", () =>
        {
            if (!SelectInFileList("hello.txt", Affordable(8))) return false;
            Keyboard.Type(VirtualKeyShort.F2);
            Wait.UntilInputIsProcessed();
            Keyboard.Type("hello-renamed");
            Keyboard.Type(VirtualKeyShort.RETURN);
            var renamed = Path.Combine(_folder, "hello-renamed.txt");
            if (!WaitForFs(() => File.Exists(renamed), Affordable(8))) return false;
            File.Move(renamed, Path.Combine(_folder, "hello.txt"));   // back, for the passes after this one
            return FindInFileList("hello.txt", Affordable(8)) is not null;
        });

        // Each header sorts the list, invoked as a screen reader invokes it; names tell the rows apart, so Name reorders them.
        CheckSortsBy("Name sorts the list both ways", "FileListView", "FileList_Column_Name", reorders: true);
        CheckSortsBy("Type sorts the list", "FileListView", "FileList_Column_Type");
        CheckSortsBy("Size sorts the list", "FileListView", "FileList_Column_Size");
        CheckSortsBy("Modified sorts the list", "FileListView", "FileList_Column_Modified");
        CheckInvoke("Name sorts the list again, A to Z", "FileList_Column_Name");

        // Letters typed into the list go to the row they name, as Explorer's do.
        Check("Typing a name goes to its row", () =>
        {
            if (!SelectInFileList("bulk-1.txt", Affordable(8))) return false;
            Keyboard.Type("bulk-3");
            Wait.UntilInputIsProcessed();
            Thread.Sleep(300);
            return list.FindFirstChild(cf => cf.ByName("bulk-3.txt")) is { } row && row.Patterns.SelectionItem.Pattern.IsSelected.Value;
        });

        // Each toggle above the actions says what it does when hovered.
        Check("Smart's hover says 'Smart view', and Hidden files' says what it shows", () =>
            WaitForId("FileSystem_SmartToggle", 4)?.HelpText == "Smart view"
            && WaitForId("FileSystem_HiddenFilesToggle", 4)?.HelpText == "Show hidden files and folders");

        // Smart heads the folder by when its rows were touched, and folds the litter every folder collects under Other files; a
        // heading pressed opens what it folds.
        var litter = Path.Combine(_folder, "Thumbs.db");
        File.WriteAllText(litter, "x");
        FindInFileList("Thumbs.db", Affordable(8));
        Check("Smart arranges the folder under headings, the litter folded away under Other files", () =>
            SetToggle("FileSystem_SmartToggle", true)
            && WaitForFs(() => list.FindFirstChild(cf => cf.ByName("Today").Or(cf.ByName("Changed today"))) is not null
                               && list.FindFirstChild(cf => cf.ByName("Other files")) is not null
                               && list.FindFirstChild(cf => cf.ByName("Thumbs.db")) is null, Affordable(8)));
        Check("a heading pressed opens what it folds", () =>
        {
            if (list.FindFirstChild(cf => cf.ByName("Other files")) is not { } heading) return false;
            heading.Click();
            Wait.UntilInputIsProcessed();
            return WaitForFs(() => list.FindFirstChild(cf => cf.ByName("Thumbs.db")) is not null, Affordable(4));
        });

        // Smart stacks the five files named alike into one row; its chevron opens them beneath it, and Smart off lists them one by
        // one again.
        const string bulkStack = "bulk-1.txt \u2013 bulk-5.txt";
        Check("Smart stacks the files named alike into one row", () =>
            SetToggle("FileSystem_SmartToggle", true) && FindInFileList(bulkStack, Affordable(8)) is not null
            && WaitForFs(() => list.FindFirstChild(cf => cf.ByName("bulk-3.txt")) is null, Affordable(4)));
        Check("the stack's chevron opens its files beneath it", () =>
        {
            if (list.FindFirstDescendant(cf => cf.ByAutomationId("FileList_StackToggle")) is not { } chevron) return false;
            chevron.AsButton().Invoke();
            Wait.UntilInputIsProcessed();
            return WaitForFs(() => list.FindFirstChild(cf => cf.ByName("bulk-3.txt")) is not null, Affordable(4));
        });
        Check("Smart off lists the folder one by one again", () =>
            SetToggle("FileSystem_SmartToggle", false)
            && WaitForFs(() => list.FindFirstChild(cf => cf.ByName(bulkStack)) is null, Affordable(8)));
            File.Delete(litter);

        // A header dragged past its neighbour moves its column there; dragged back, the list is as it was.
        Check("Dragging the Type header before Name moves the column", () =>
        {
            bool Before(string first, string second) =>
                list.FindFirstDescendant(cf => cf.ByAutomationId(first)) is { } a && list.FindFirstDescendant(cf => cf.ByAutomationId(second)) is { } b
                && a.BoundingRectangle.Left < b.BoundingRectangle.Left;

            if (!DragHeader(list, "FileList_Column_Type", "FileList_Column_Name") || !Before("FileList_Column_Type", "FileList_Column_Name")) return false;
            return DragHeader(list, "FileList_Column_Type", "FileList_Column_Name") && Before("FileList_Column_Name", "FileList_Column_Type")
                && Before("FileList_Column_Type", "FileList_Column_Size");
        });

        ShootWindowArea("fs-journey", "file-list");

        // The folder has been open since the create pass, so the shell is long since listening to it.
        var outside = Path.Combine(_folder, "made-elsewhere.txt");
        File.WriteAllText(outside, "x");
        Check("a file made outside the app is listed without a refresh",
              () => FindInFileList("made-elsewhere.txt", Affordable(10)) is not null);

        File.Delete(outside);
        Check("and is gone from the list once deleted",
              () => WaitForFs(() => list.FindFirstDescendant(cf => cf.ByName("made-elsewhere.txt")) is null, Affordable(10)));

        // A folder taken away while it is open cannot be read again: the list says why, and Try again reads it once it is back.
        var vanishing = Path.Combine(_folder, "vanishing");
        Directory.CreateDirectory(vanishing);
        NavigateFileBrowserTo(vanishing);
        // The shell starts listening to a folder a moment after it opens, and what changes there before then goes unheard, as it
        // would in Explorer. A file made there and seen to go again says it is listening, before the folder itself is taken away.
        var marker = Path.Combine(vanishing, "listening.txt");
        Check("a folder just opened is listened to", () => WaitForFs(() =>
        {
            File.WriteAllText(marker, "x");
            if (FindInFileList("listening.txt", 2) is null) return false;
            File.Delete(marker);
            return WaitForFs(() => list.FindFirstDescendant(cf => cf.ByName("listening.txt")) is null, 2);
        }, Affordable(20)));
        Directory.Delete(vanishing);
        var retry = WaitForId("FileListRetryButton", Affordable(10));
        Check("a folder that cannot be read says why, with Try again", () => retry is not null);
        if (retry is not null)
        {
            Directory.CreateDirectory(vanishing);
            File.WriteAllText(Path.Combine(vanishing, "back.txt"), "x");
            retry.AsButton().Invoke();
            Check("Try again reads the folder once it is back",
                  () => FindInFileList("back.txt", Affordable(10)) is not null);
        }
    }

    /// <summary>
    /// Drags the header <paramref name="moving"/> by the mouse onto the near side of the header <paramref name="onto"/> — its left
    /// edge going left, its right edge going right — which is where a column lands before or after the one it is dropped on.
    /// </summary>
    private static bool DragHeader(AutomationElement list, string moving, string onto)
    {
        if (list.FindFirstDescendant(cf => cf.ByAutomationId(moving)) is not { } from
            || list.FindFirstDescendant(cf => cf.ByAutomationId(onto)) is not { } to) return false;

        var start = from.BoundingRectangle.Center();
        var target = to.BoundingRectangle;
        var left = target.Left < from.BoundingRectangle.Left;
        var end = new System.Drawing.Point(left ? target.Left + 10 : target.Right - 10, start.Y);
        Mouse.MoveTo(start);
        Mouse.Down(FlaUI.Core.Input.MouseButton.Left);
        Mouse.MoveTo(new System.Drawing.Point(start.X + (left ? -12 : 12), start.Y));
        Mouse.MoveTo(end);
        Wait.UntilInputIsProcessed();
        Mouse.Up(FlaUI.Core.Input.MouseButton.Left);
        Wait.UntilInputIsProcessed();
        Thread.Sleep(300);
        return true;
    }

    /// <summary>The Type cell of <paramref name="name"/>'s row: each row's cells read Name, Type, Size, Modified.</summary>
    private static string? TypeShownFor(AutomationElement list, string name)
    {
        var row = list.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
                      .FirstOrDefault(item => item.FindFirstDescendant(cf => cf.ByName(name)) is not null);
        var texts = row?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text))
                        .Select(text => text.Name ?? string.Empty)
                        .ToArray();
        return texts is { Length: > 1 } ? texts[1] : null;
    }

    /// <summary>A volume's share of its room taken, as This PC's Size column ends it — "(42%)".</summary>
    private static readonly Regex UsedShare = new(@"\(\d+%\)");

    /// <summary>Every text a row's cells show, in column order.</summary>
    private static string[] TextsOf(AutomationElement row)
        => [.. row.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text)).Select(text => text.Name ?? string.Empty)];

    /// <summary>
    /// The action strip: a file chosen is offered the app's own actions by name, Open with after them, with the one a double-click on
    /// the file runs marked as the default; and with nothing chosen, Copy path copies the open folder's own path.
    /// </summary>
    private void RunActionStripPass()
    {
        NavigateFileBrowserTo(_folder);
        var list = WaitForId("FileListView", 8);
        if (list is null || !SelectInFileList("bulk-2.txt", Affordable(8)))
        {
            Check("a file is chosen for the action strip pass", () => false);
            return;
        }

        var tiles = TilesOnceOffered(offered => offered.Count(IsDefaultTile) == 1);
        Check("the tile a double-click runs is marked as the default, and no other", () => tiles.Count(IsDefaultTile) == 1);
        Check("the app's own actions are offered by name, Open with after them", () =>
        {
            var own   = tiles.Where(tile => !tile.AutomationId.StartsWith("ShellVerb_", StringComparison.Ordinal)).ToList();
            var named = own.Where(tile => tile.AutomationId != "OpenWithAction").Select(tile => tile.Name).ToList();
            var openWith = own.FindIndex(tile => tile.AutomationId == "OpenWithAction");
            return named.Count > 1 && named.SequenceEqual(named.Order(StringComparer.CurrentCultureIgnoreCase))
                && (openWith < 0 || openWith == own.Count - 1);
        });

        // With nothing chosen the strip offers what can be done to the open folder itself — New among it — and Copy path copies its path.
        Check("with nothing chosen, Copy path copies the open folder's own path", () =>
        {
            if (!ChooseNothing(list) || TilesOnceOffered(offered => offered.Any(tile => tile.AutomationId == "NewMenuAction")) is not { } offered
                || offered.FirstOrDefault(tile => tile.AutomationId == "CopyPaths") is not { } copy)
                return false;
            copy.AsButton().Invoke();
            return WaitForFs(() => string.Equals(ClipboardText()?.Trim().Trim('"'), _folder, StringComparison.OrdinalIgnoreCase), Affordable(4));
        });
    }

    /// <summary>The action strip's tiles in the order it offers them, once <paramref name="ready"/> holds of them — or as they stand
    /// when it never does.</summary>
    private IReadOnlyList<AutomationElement> TilesOnceOffered(Func<IReadOnlyList<AutomationElement>, bool> ready)
    {
        IReadOnlyList<AutomationElement> tiles = [];
        WaitForFs(() => ready(tiles = WaitForId("FileSystem_ActionTiles", 1)?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button)) ?? []),
                  Affordable(8));
        return tiles;
    }

    /// <summary>Whether a tile reads out as what a double-click on the chosen file does.</summary>
    private static bool IsDefaultTile(AutomationElement tile)
        => tile.Properties.ItemStatus.ValueOrDefault is { Length: > 0 } status && status.StartsWith("Default", StringComparison.Ordinal);

    /// <summary>Clicks the list's empty space below its rows, which chooses nothing. False when the rows leave no room to click.</summary>
    private static bool ChooseNothing(AutomationElement list)
    {
        var area   = list.BoundingRectangle;
        var rows   = list.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem));
        var bottom = rows.Length == 0 ? area.Top : rows.Max(row => row.BoundingRectangle.Bottom);
        if (area.Bottom - bottom < 24) return false;
        Mouse.Click(new System.Drawing.Point(area.Left + 40, (bottom + area.Bottom) / 2));
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>Closing one of two file browsers closes that one alone: the other stays, still showing its place.</summary>
    private void RunTabsPass()
    {
        const string close = "CloseTab_FileSystem";
        if (CountOf(close) < 2) CheckInvoke("a second file browser from the ribbon", "Ribbon_This PC", 10);
        int before = CountOf(close);
        if (before < 2)
        {
            Check("two file browsers are open, to close one", () => false);
            return;
        }

        MainWindow.FindAllDescendants(cf => cf.ByAutomationId(close)).Last().Click();
        Check("closing one file browser leaves the other open", () => WaitForFs(() => CountOf(close) == before - 1, Affordable(5)));
        Check("and the one left still shows its place", () => WaitForFs(() =>
            MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("FileListView").Or(cf.ByAutomationId("DriveListView"))) is { IsOffscreen: false },
            Affordable(5)));
        Check("the app survives closing a file browser", () => !App.HasExited);
    }

    /// <summary>
    /// The "Define New…" wizard: the surface that associates a file, an extension or a glob with an
    /// internal viewer or an external app. Run as its own pass at the end of the journey because it is
    /// the one part with no launcher button — see <see cref="OpenDefineNewWizard"/>.
    /// <para>
    /// It is three pages for every target (pick what → pick/define it → pick the scope), and only the
    /// third one commits: <c>Advance</c> calls <c>Commit()</c> when <c>IsLastPage</c>. So the pass walks
    /// both branches that have controls of their own, stops <i>on</i> the scope page, and leaves by
    /// Cancel — the wizard's writes land in the throwaway config dir either way, but a Finish would end
    /// the wizard and there would be nothing left to check.
    /// </para>
    /// </summary>
    private void RunDefineNewWizardPass()
    {
        if (!OpenDefineNewWizard("hello.txt"))
        {
            Check("the Define New wizard opens from the action strip", () => false);
            return;
        }

        // ── Page 1 of 3: what to associate the file with ──
        CheckPresent("Wizard: an internal viewer", "DefineNew_TargetInternal");
        // Present-checked, never chosen: it is IsEnabled-bound to HasExistingApps, and a journey's
        // config dir has no external apps in it — and CheckInvoke counts a disabled control as a failure.
        CheckPresent("Wizard: an existing external app", "DefineNew_TargetExistingApp");
        CheckPresent("Wizard: a new external app", "DefineNew_TargetNewApp");

        // ── The new-external-app branch, which is where the Browse buttons live ──
        Choose("A new external app", "DefineNew_TargetNewApp");
        CheckDoes("Next reaches the app-details page", "DefineNew_Advance",
                  () => WaitForId("DefineNew_BrowseAppPath", 6) is not null);

        // Both Browse buttons open a modal shell picker that is a window of its own, so FlaUI cannot
        // see or dismiss it from MainWindow — pressing either would hang the rest of the pass with a
        // dialog nothing in the test can close. Present-checked on purpose.
        CheckPresent("Browse for the app (a modal picker, so not pressed)", "DefineNew_BrowseAppPath");
        CheckInvoke("Expand the advanced fields", "DefineNew_ToggleAdvanced");
        CheckPresent("Browse for an icon (the same modal picker)", "DefineNew_BrowseIconPath");

        CheckDoes("Back returns to the first page", "DefineNew_Back",
                  () => WaitForId("DefineNew_TargetInternal", 6) is not null);

        // ── The internal-viewer branch, through to the scope page ──
        Choose("An internal viewer", "DefineNew_TargetInternal");
        CheckDoes("Next reaches the viewer picker", "DefineNew_Advance",
                  () => WaitForId("DefineNew_InternalPicker", 6) is not null);

        // Page 2 will not advance until an experience is selected (CanAdvance → SelectedExperience is
        // not null), so the pass picks the first one rather than assuming one is preselected.
        Check("the picker offers a viewer to choose", ChooseFirstInternalViewer);

        CheckDoes("Next reaches the scope page", "DefineNew_Advance",
                  () => WaitForId("DefineNew_ScopeThisFile", 6) is not null);

        // Each scope is a plain view-model flip that only BuildCriteria() reads, and BuildCriteria is
        // only called by Commit — so all four can be moved through freely.
        Choose("Scope: this file only",        "DefineNew_ScopeThisFile");
        Choose("Scope: the extension here",    "DefineNew_ScopeExtInFolder");
        Choose("Scope: the extension anywhere","DefineNew_ScopeExtAnywhere");
        Choose("Scope: custom globs",          "DefineNew_ScopeCustomGlobs");

        CheckDoes("Cancel closes the wizard", "DefineNew_Cancel",
                  () => WaitForGone("DefineNew_ScopeCustomGlobs", 5));
    }

    /// <summary>
    /// Opens the wizard the only way the app offers: a right-click on EMPTY action-strip space, which
    /// raises a runtime ContextMenu holding a single "Define New…" item. False when any step does not
    /// happen, so the caller can report one failure rather than a cascade of missing wizard controls.
    /// <para>
    /// It selects a file first, and that is not incidental: <c>CanOpenDefineNewWizard</c> requires exactly
    /// one selected non-directory item, so with nothing selected the command cannot execute and the handler
    /// raises no menu at all — and the strip has no action buttons to measure from either.
    /// </para>
    /// <para>
    /// The strip is a <c>Border</c>, and WPF gives a Border no automation peer, so its position is read
    /// from a button inside it instead. "Empty" is the space <i>below</i> the buttons: the strip is a
    /// fixed 120px column whose actions fill a two-column grid from the top, and the handler walks up
    /// from whatever was hit and bails if it finds a Button, so a click on one raises nothing.
    /// </para>
    /// </summary>
    private bool OpenDefineNewWizard(string fileName)
    {
        var list = WaitForId("FileListView", 8);
        if (list is null) return false;

        var row = WaitFor(() => list.FindFirstDescendant(cf => cf.ByName(fileName)), 8);
        if (row is null) return false;

        row.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        row.Click();
        Wait.UntilInputIsProcessed();
        System.Threading.Thread.Sleep(250);

        var anchor = WaitForId("CopyFiles", 8) ?? WaitForId("RenameFile", 8) ?? WaitForId("NewMenuAction", 8);
        if (anchor is null) return false;

        var x = anchor.BoundingRectangle.Left + (anchor.BoundingRectangle.Width / 2);
        var y = list.BoundingRectangle.Bottom - 24;
        if (y <= anchor.BoundingRectangle.Bottom + 8) return false;   // no empty strip to right-click

        Mouse.RightClick(new System.Drawing.Point(x, y));
        Wait.UntilInputIsProcessed();
        System.Threading.Thread.Sleep(300);

        var item = FindDefineNewItem();
        if (item is null) return false;

        item.Click();
        Wait.UntilInputIsProcessed();
        return WaitForId("DefineNew_TargetInternal", 8) is not null;
    }

    /// <summary>
    /// Selects one of the wizard's radio options and records whether the selection took. Radios answer
    /// the SelectionItem pattern rather than Invoke, so this asks directly instead of going through
    /// <see cref="UiJourneyTestBase.CheckInvoke"/>, which would fall back to a coordinate click.
    /// </summary>
    private void Choose(string label, string automationId)
    {
        Check($"{label} can be chosen", () =>
        {
            var option = WaitForId(automationId, 5);
            var pattern = option?.Patterns.SelectionItem.PatternOrDefault;
            if (pattern is null) return false;

            pattern.Select();
            Wait.UntilInputIsProcessed();
            System.Threading.Thread.Sleep(120);
            return pattern.IsSelected.ValueOrDefault;
        });
    }

    /// <summary>Selects the first viewer in the wizard's internal-viewer list, so Next becomes available.</summary>
    private bool ChooseFirstInternalViewer()
    {
        var picker = WaitForId("DefineNew_InternalPicker", 5);
        var first = picker?.FindAllChildren().FirstOrDefault();
        if (first is null) return false;

        first.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        first.Patterns.SelectionItem.PatternOrDefault?.Select();
        Wait.UntilInputIsProcessed();
        System.Threading.Thread.Sleep(150);
        return true;
    }

    /// <summary>
    /// Finds the "Define New…" menu item. A WPF ContextMenu is hosted in a Popup with its own HWND, and
    /// whether that shows up under the shell window or as a top-level window of the process depends on
    /// how it was raised — this one is built in code-behind rather than declared in XAML — so both are
    /// searched rather than assuming the one the other journeys happen to hit.
    /// </summary>
    private AutomationElement? FindDefineNewItem()
    {
        const string Header = "Define New…";

        var inWindow = WaitForName(Header, 3);
        if (inWindow is not null) return inWindow;

        return WaitFor(() =>
        {
            foreach (var w in App.GetAllTopLevelWindows(Automation))
            {
                if (w.FindFirstDescendant(cf => cf.ByName(Header)) is { } hit) return hit;
            }
            return null;
        }, 3);
    }
}
