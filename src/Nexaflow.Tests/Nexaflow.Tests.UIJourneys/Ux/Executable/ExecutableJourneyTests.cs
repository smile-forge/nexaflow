using System;
using System.IO;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.Definitions;
using System.Linq;
using FlaUI.Core.Input;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the PE inspector. Opens a real Windows binary through the "Inspect"
/// action, then walks every section and presses every control that is safe to press — the point
/// being that a section which throws on activation takes the whole tab down, and only a journey
/// catches that.
/// <para>
/// Each section is checked <em>after</em> it is selected, because the expensive work is deliberately
/// lazy: the dependency walk, the string sweep and the signature check only start when their tab is
/// first shown. Clicking through is therefore what actually exercises them.
/// </para>
/// <para>
/// "Extract all…" is pressed and its folder picker cancelled, so nothing is written. Locate is only
/// checked for, because it leaves this page for a file-system tab. The antivirus scan <em>is</em> pressed — it is background work with no modal
/// surface, and it is the one control that reaches into another subsystem, so it is worth proving
/// it cannot take the app down.
/// </para>
/// <para>Interactive desktop only — run with <c>--filter "TestCategory=UI"</c>.</para>
/// </summary>
[TestClass]
[CoversNode("executable-inspector")]
public class ExecutableJourneyTests : UiJourneyTestBase
{
    private const string SampleBinary = "Nexaflow.IO.Pe.dll";

    /// <summary>
    /// Stages a real PE, taken from the application under test, in a folder of its own.
    /// <para>
    /// Deliberately not a system binary: <c>notepad.exe</c> is a removable optional feature on
    /// Windows 11, so a machine can legitimately not have it, and a UI test that fails on a
    /// perfectly good build is worse than no test.
    /// </para>
    /// <para>
    /// Taken from beside <c>Nexaflow.exe</c> rather than beside this test. It used to be the latter — the
    /// suite referenced the assembly, so it landed in the test's own output — but a journey references
    /// nothing but the built app now, so nothing puts it there. The app's own folder is the right source
    /// anyway: it is the one thing this suite is entitled to know about, and the binary ships in it.
    /// </para>
    /// <para>
    /// Copied to its own folder rather than opened where it sits, because the file browser has to
    /// select the row: in a folder of several hundred build outputs the row is virtualised
    /// off-screen and would never be found.
    /// </para>
    /// </summary>
    private static string StageSampleBinary()
    {
        string folder = Path.Combine(TestTemp.Root, "nexaflow-pe-journey");
        Directory.CreateDirectory(folder);

        string source = Path.Combine(Path.GetDirectoryName(BuiltOutput.App)!, SampleBinary);
        Assert.IsTrue(File.Exists(source),
            $"'{SampleBinary}' should ship beside Nexaflow.exe; the journey needs a real PE to open.");

        string target = Path.Combine(folder, SampleBinary);
        File.Copy(source, target, overwrite: true);
        return folder;
    }

    [TestMethod]
    [CoversNode("ui-2")]
    [JourneyCovers("node:open-actions-4")]
    public void Executable_Sections_RespondInOnePass()
    {
        string folder = StageSampleBinary();

        var view = OpenFileVia(folder, SampleBinary, "InspectPeAction", "ExecutableView", seconds: 25);
        Assert.IsNotNull(view, "ExecutableView did not open via the Inspect action.");

        // ── Overview: the parse has to land before anything else is meaningful ──
        Check("Header shows the file name", () => WaitForName(SampleBinary, 10) is not null);
        CheckPresent("Sections tree", "Executable_SectionTree", 20);

        // ── Imports / exports ───────────────────────────────────────────────────
        CheckInvoke("Imports / Exports tab", "Executable_Tab_ImportsExports");
        CheckPresent("Import tree", "Executable_ImportTree");
        CheckPresent("Export list", "Executable_ExportList");

        // ── Dependencies: the walk starts on first activation ───────────────────
        CheckInvoke("Dependencies tab", "Executable_Tab_Dependencies");
        // The diagram is what the tab opens on, and it is shown on a pan/zoom viewport rather than in the panel: an
        // import tree is laid out as the graph it is and no panel is that size.
        CheckExists("Dependency viewport", "Executable_DependencyViewport");
        CheckDoes("Tree/diagram toggle", "Executable_DependencyTreeToggle",
                  () => WaitForId("Executable_DependencyTree", 10) is not null);
        CheckInvoke("Collapse all", "Executable_CollapseDependencies");
        // Selecting the root opens its detail: its name, the functions it is used for, and Locate — Inspect is hidden for the
        // file already open. Locate is only checked for: it opens a file-system tab, which would take the journey off this page.
        Check("Selecting the root dependency opens its detail", () =>
            SelectTreeRow("Executable_DependencyTree", 0) && WaitForFs(() => Exists("Executable_LocateDependency"), 5));
        CheckPresent("Detail pane", "Executable_DependencyDetail");
        CheckPresent("Detail pane names the module", "Executable_DependencyDetailName");
        CheckExists("The functions it is used for", "Executable_DependencyDetailFunctions");
        CheckExists("Detail pane splitter", "Executable_DependencyDetailSplitter");
        CheckExists("Locate", "Executable_LocateDependency");
        // The sample is a managed assembly with no native imports, so the root is the only module: what the pane offers a module
        // below it (Inspect) is asserted headlessly, in ExecutableViewTests.
        Check("The file already open is not offered for inspecting again", () => !Exists("Executable_DependencyDetailInspect"));
        CheckExists("The root's link to its own imports", "Executable_DependencyDetailImportsLink");
        CheckDoes("The root's link goes to its own imports", "Executable_DependencyDetailImportsLink",
                  () => WaitForId("Executable_ImportTree", 8) is not null);

        // ── Resources. Extract all opens the app's folder picker, which is cancelled. ──
        CheckInvoke("Resources tab", "Executable_Tab_Resources");
        CheckPresent("Resource tree", "Executable_ResourceTree");
        Check("Extract all… opens the folder picker", () =>
            PressNth("Executable_ExtractAllResources", 0)
            && WaitFor(() => FindInAppWindows("FolderBrowser_Cancel"), 10) is not null);
        Check("Cancel closes it without extracting", () => PressInDialog("FolderBrowser_Cancel"));

        // ── Manifest, decoded and raw ───────────────────────────────────────────
        CheckInvoke("Manifest tab", "Executable_Tab_Manifest");
        CheckDoes("Raw XML toggle", "Executable_RawManifest",
                  () => WaitForId("Executable_ManifestXml", 8) is not null);

        // ── .NET: the sample is a managed assembly, so this section must be offered ──
        // Checked by automation id, not by name: a card's values are selectable text, which a name lookup does not read.
        CheckInvoke(".NET tab", "Executable_Tab_Dotnet");
        CheckPresent("CLR / assembly cards", "Executable_DotnetCards");

        // ── Strings: the sweep starts on first activation ───────────────────────
        CheckInvoke("Strings tab", "Executable_Tab_Strings");
        CheckPresent("String list", "Executable_StringList", 30);
        CheckPresent("Minimum length box", "Executable_StringLength");
        CheckInvoke("Rescan strings", "Executable_RescanStrings");
        Check("String list survives a rescan", () => WaitForId("Executable_StringList", 30) is not null);

        // ── Analysis: signature verification starts on first activation ─────────
        CheckInvoke("Analysis tab", "Executable_Tab_Analysis");
        CheckPresent("Entropy heatmap", "Executable_EntropyHeatmap", 20);
        CheckPresent("Signature, hardening and debug cards", "Executable_AnalysisCards");
        CheckDoes("Antivirus scan says what it found", "Executable_ScanButton",
                  () => WaitForFs(() => WaitForId("Executable_ScanResult", 1)?.Name is { Length: > 0 }, 30));

        // Back to where we started: selection round-trips without losing the page.
        CheckInvoke("Overview tab", "Executable_Tab_Overview");
        CheckPresent("Sections tree still present", "Executable_SectionTree");

        AssertJourney();
    }

    /// <summary>Picks the <paramref name="index"/>th row of a tree, as selecting it does, rather than clicking the middle of a row
    /// whose open children lie under it.</summary>
    private bool SelectTreeRow(string treeId, int index)
    {
        var row = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(treeId))
                            ?.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))
                            .ElementAtOrDefault(index);
        if (row?.Patterns.SelectionItem.PatternOrDefault is not { } selection) return false;

        selection.Select();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
