using System;
using System.IO;
using FlaUI.Core.Input;
using System.Linq;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Features.UI;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The one UI journey for the "ShowCodeAction" page — the integration test registered at the feature's UI node.
/// It opens a structured C# sample via the explicit <b>"ShowCodeAction"</b> ActionStrip button and drives every
/// interactive surface in a single pass: the editor toolbar (encoding / EOL selectors, line-number and whitespace
/// toggles, Save), the floating command panel and the menu its group drops, the status bar's line-operations menu
/// and zoom, and the code-map collapse / reopen pair; a "?" search from the AI bar finds a name and steps through it. A file changed on disk
/// while it is open is taken up, with the banner saying so. A file a little over five megabytes opens to be edited under the limit as it
/// comes, and read-only, saying why, once Options lowers the limit to five. Each check is soft, so one gap doesn't hide the rest.
///
/// Individual controls are asserted by view-model unit tests at their own leaf nodes; this proves the
/// wiring holds end-to-end. Nothing here mutates the sample: the toggles are view-only and Save is
/// presence-checked (a clean buffer leaves it disabled).
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("code")]
public class CodeJourneyTests : OptionsOverlayJourney
{
    /// <summary>One sample of each supported language: each opens as code with its structure panel (the code map's class view).</summary>
    private static readonly string[] Languages =
    [
        "hello.cs", "app.js", "types.ts", "main.py",
        "point.rs",       // Rust
        "widget.cpp",     // C++
        "Greeter.java",   // Java
        "index.php",      // PHP
        "Counter.razor",  // Razor (@code → component box)
    ];

    /// <summary>The page's controls, then every supported language opened by double-click, then the wheel over the diagram.</summary>
    [TestMethod]
    [CoversNode("code-ui")]
    [CoversNode("code-map-class-view")]
    [JourneyCovers("node:code-open-action")]
    [JourneyCovers("node:code-find")]
    [JourneyCovers("node:code-reload")]
    [JourneyCovers("node:code-config")]
    [JourneyCovers("config:CodeEditorConfig.MaxEditableFileSize")]
    public void Code_is_edited_searched_mapped_and_taken_up_when_changed_on_disk()
    {
        RunStep("the editor toolbar, status bar, command panel and code map", EditorControls);
        foreach (var file in Languages)
            RunStep($"{file} opens as code, with its structure panel", () => OpensAsCodeWithStructurePanel(file));
        RunStep("the wheel over the code map's diagram scrolls its panel", WheelOverDiagramScrollsThePanel);
        RunStep("a file changed on disk while open is taken up", ChangedOnDiskIsTakenUp);
        RunStep("the editable size set in Options decides what opens to be edited", TheEditableSizeSetInOptionsDecides);
        AssertJourney();
    }

    private void EditorControls()
    {
        // hello.cs has real structure, so the code-map panel opens and its toggle is on-screen.
        var file = "hello.cs";
        Check("code sample exists", () => TestSampleData.Files("code").Any(p => Path.GetFileName(p) == file));

        var view = OpenFileVia(TestSampleData.Path("code"), file, "ShowCodeAction", "CodeView");
        Assert.IsNotNull(view, "CodeView did not open via the 'As Code' action.");

        // ── Editor toolbar ────────────────────────────────────────────────────
        CheckPresent("Encoding selector", "Editor_Encoding");
        CheckPresent("Line-ending selector", "Editor_Eol");
        CheckInvoke("Line-numbers toggle", "Editor_LineNumbers");   // view-only, safe to flip
        CheckInvoke("Line-numbers toggle (back)", "Editor_LineNumbers");
        CheckInvoke("Whitespace toggle", "Editor_Whitespace");             // view-only, safe to flip
        CheckInvoke("Whitespace toggle (back)", "Editor_Whitespace");

        // Save is disabled on a freshly-opened, unmodified buffer — assert that rather than clicking it,
        // so the journey never writes to the shared sample file.
        var save = CheckPresent("Save", "Editor_Save");
        Check("Save is disabled while the buffer is clean", () => save is not null && !save.IsEnabled);

        // ── Status bar ────────────────────────────────────────────────────────
        CheckPresent("File size", "Editor_FileSize");
        // The line counter drops the Lines commands: EOL conversion is offered for code, the line reordering is not.
        CheckInvoke("Line operations (drops the Lines menu)", "Editor_LineCommands");
        Check("Lines menu offers EOL conversion", () => MenuItemNamed("Convert to LF") is not null);
        Check("Lines menu hides line sorting for code", () => MenuItemNamed("Sort lines (A→Z)", seconds: 1) is null);
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Check("Lines menu closes on Esc", () => WaitForFs(() => MenuItemNamed("Convert to LF", seconds: 1) is null, 3));

        // Zoom: the label drops its presets. Pick one and require it to land, then put it back for what follows.
        CheckInvoke("Zoom label (opens the preset popup)", "Code_ZoomLabel");
        Check("Zoom popup opens", () => WaitForId("Code_Zoom100", 3) is not null);
        CheckPresent("Zoom 80%",  "Code_Zoom80");
        CheckPresent("Zoom 90%",  "Code_Zoom90");
        CheckPresent("Zoom 110%", "Code_Zoom110");
        CheckPresent("Zoom 130%", "Code_Zoom130");
        Check("Zoom starts at 100%", () => ZoomLabelReads("Code", "100%"));
        CheckDoes("Zoom 120% applies", "Code_Zoom120", () => ZoomLabelReads("Code", "120%"));
        CheckInvoke("Zoom label (reopen)", "Code_ZoomLabel");
        CheckDoes("Zoom 100% restores the default", "Code_Zoom100", () => ZoomLabelReads("Code", "100%"));

        // ── Floating command panel ────────────────────────────────────────────
        // Encode/Decode are selection-scoped and hidden without a selection; Checksum is always offered, and drops its commands.
        CheckInvoke("Checksum command group (drops its menu)", "Editor_Cmd_Checksum");
        Check("Checksum menu offers the document's MD5", () => MenuItemNamed("MD5 of document") is not null);
        Check("Checksum menu leaves out the selection's without one", () => MenuItemNamed("MD5 of selection", seconds: 1) is null);
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Check("Checksum menu closes on Esc", () => WaitForFs(() => MenuItemNamed("MD5 of document", seconds: 1) is null, 3));

        // ── "?" from the AI bar ───────────────────────────────────────────────
        Check("'?Greet' finds the name, with a match to step to", () => AskTheAiBar("?Greet") && WaitForId("Editor_SearchNext", 5) is not null);
        CheckInvoke("Next match", "Editor_SearchNext");
        CheckDoes("Clearing the search puts the chip away", "Editor_SearchClear", () => WaitForGone("Editor_SearchStatus"));

        // ── Code map ──────────────────────────────────────────────────────────
        CheckDoes("Code map: collapse", "Code_MapToggle", () => WaitForId("Code_MapReopen", 3) is not null);
        CheckDoes("Code map: reopen", "Code_MapReopen", () => WaitForId("Code_MapToggle", 3) is not null);
    }

    /// <summary>
    /// Per-language render check for the code map's class diagram: the file browser's default-open route opens a real sample and
    /// the composite view loads (editor + the rendered diagram) — catching runtime XAML / resource / wiring failures a build can't.
    /// </summary>
    private void OpensAsCodeWithStructurePanel(string fileName)
    {
        NavigateFileBrowserTo(TestSampleData.Path("code"));

        // The folder holds a sample of every extension the code page reads, more than one screen of rows, so the list is scrolled to it.
        var row = FindInFileList(fileName, 10);
        Assert.IsNotNull(row, $"File '{fileName}' not found in the file list.");
        row!.DoubleClick();
        Wait.UntilInputIsProcessed();

        Assert.IsNotNull(WaitForId("CodeView", 15), $"{fileName} did not open in CodeView.");
        Assert.IsNotNull(WaitForName("Code map", 8), $"The code-intelligence panel did not render for {fileName}.");
        Assert.IsFalse(App.HasExited, $"App crashed opening {fileName}.");
    }

    /// <summary>
    /// A copy of the sample, opened as code and then written by another program: the watcher takes the change up — the editor's own
    /// writes aside — and the banner says the file changed on disk.
    /// </summary>
    private void ChangedOnDiskIsTakenUp()
    {
        var folder = TestTemp.CreateSubdirectory("ux-code-").FullName;
        var path = Path.Combine(folder, "hello.cs");
        File.Copy(Path.Combine(TestSampleData.Path("code"), "hello.cs"), path);
        Assert.IsNotNull(OpenFileVia(folder, "hello.cs", "ShowCodeAction", "CodeView"), "The copy did not open as code.");

        File.AppendAllText(path, "\n// written by another program\n");
        Assert.IsNotNull(WaitForId("Editor_ChangeBanner", 10), "A change on disk raised no banner.");
    }

    /// <summary>
    /// A file a little over five megabytes: under the limit as it comes (fifty) it opens to be edited; with Options lowering the limit to
    /// five, it opens read-only, the banner saying it is too large to edit here.
    /// </summary>
    private void TheEditableSizeSetInOptionsDecides()
    {
        var folder = TestTemp.CreateSubdirectory("ux-code-size-").FullName;
        var lines = new System.Text.StringBuilder();
        for (var line = 0; lines.Length < 5_400_000; line++) lines.Append("// line ").Append(line).AppendLine(" of a file too long for the smallest limit");
        File.WriteAllText(Path.Combine(folder, "big.cs"), lines.ToString());

        Check("Under the limit as it comes, the file opens to be edited", () =>
        {
            var opened = OpenFileVia(folder, "big.cs", "ShowCodeAction", "CodeView") is not null;
            return opened && WaitForId("Editor_ReadOnlyIndicator", 2) is null;
        });
        Check("and its tab closes", () =>
        {
            PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
            return WaitForFs(() => !Tabs().Any(tab => tab.Name.Contains("big.cs")), 5);
        });

        var list = OpenOptions();
        SelectSection(list, "Code Editor", "cfg_MaxEditableFileSize");
        Check("Max editable file size: 5 MB", () => ChooseSetting("cfg_MaxEditableFileSize", "5 MB"));
        Check("Save keeps it and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();

        Check("Over the limit now, the same file opens read-only", () =>
            OpenFileVia(folder, "big.cs", "ShowCodeAction", "CodeView") is not null && WaitForId("Editor_ReadOnlyIndicator", 5) is not null);
        Check("the banner saying it is too large to edit here", () =>
            WaitForId("Editor_ReadOnlyBanner", 3)?.Name.Contains("too large to edit") == true);
    }

    private void WheelOverDiagramScrollsThePanel()
    {
        // A single tall class box makes the panel taller than its viewport AND fills it with the diagram, so
        // the cursor sits over the diagram. Before the fix the diagram's ScrollViewer swallowed the wheel.
        var dir = Path.Combine(TestTemp.Root, "codeintel-wheel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("using System.Aaa;").AppendLine("using System.Bbb;").AppendLine("namespace W;").AppendLine("public class Big").AppendLine("{");
        for (int m = 0; m < 60; m++) sb.AppendLine($"    public void Method{m}() {{ }}");
        sb.AppendLine("}");
        File.WriteAllText(Path.Combine(dir, "Big.cs"), sb.ToString());

        try
        {
            NavigateFileBrowserTo(dir);
            var row = WaitForName("Big.cs", 8);
            Assert.IsNotNull(row);
            row!.DoubleClick();
            Wait.UntilInputIsProcessed();

            Assert.IsNotNull(WaitForId("CodeView", 15), "Big.cs did not open in CodeView.");
            var map = WaitForId("Code_Map", 8);
            Assert.IsNotNull(map, "The code map panel did not open.");

            // The diagram is drawn rather than built from controls, so its rows are not elements to find. What the wheel is
            // to move is the panel — the map is the pane it scrolls — and it is scrollable only once the diagram has been laid
            // out taller than it.
            var scroller = WaitFor(() => new[] { map! }.Concat(map!.FindAllDescendants()).FirstOrDefault(e =>
                e.Patterns.Scroll.PatternOrDefault is { VerticallyScrollable.Value: true }), 10);
            Assert.IsNotNull(scroller, "The code map never grew taller than its panel, so the diagram did not render.");
            var scroll = scroller!.Patterns.Scroll.Pattern;
            double before = scroll.VerticalScrollPercent.Value;

            // Hover over the diagram (the panel's middle, below the short Dependencies list) and spin the wheel down.
            var r = map!.BoundingRectangle;
            Mouse.Position = new System.Drawing.Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height * 0.55));
            System.Threading.Thread.Sleep(200);
            Mouse.Scroll(-6);
            System.Threading.Thread.Sleep(400);

            Assert.IsTrue(scroll.VerticalScrollPercent.Value > before, "Wheel over the diagram did not scroll the Code map panel.");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

