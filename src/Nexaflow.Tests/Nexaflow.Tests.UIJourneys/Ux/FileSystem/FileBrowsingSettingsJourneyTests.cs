using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// What Options says about browsing files, set once and seen where it governs, in one launch: a folder as it comes lists Smart's stack
/// of files named alike and leaves its hidden file out; Options then shows hidden files, turns Smart off, opens a type of the journey's
/// own as its bytes and adds a template — after which a file browser opened afresh lists the hidden file and the files one by one, the
/// type double-clicked opens in the bytes viewer, and New makes a file from the template. Options also adds an app of the journey's own
/// for another type and stops offering Windows' handlers: a script is then offered none of the verbs Windows registers for it, and a file of that type is
/// offered the app, which runs in the file's folder. From the JSON viewer's own button, a rule added to the ones that say which files it opens
/// has it offered for another type, and opening it.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("windows-file-system")]
public class FileBrowsingSettingsJourneyTests : OptionsOverlayJourney
{
    /// <summary>Smart's row for the five files named alike, as it names the stack.</summary>
    private const string Stack = "bulk-1.txt \u2013 bulk-5.txt";

    /// <summary>The template's own words, which a file made from it holds.</summary>
    private const string TemplateBody = "# A note the journey's template made\n";

    private string _folder = string.Empty, _template = string.Empty, _launcher = string.Empty;

    /// <summary>The app Options adds for the journey's <c>.jlaunch</c> files, as its strip button names it.</summary>
    private const string Launcher = "Journey launcher";

    [TestMethod]
    [JourneyCovers("config:FileBrowsingConfig.ShowHiddenFiles")]
    [JourneyCovers("config:FileBrowsingConfig.Smart")]
    [JourneyCovers("config:DefaultActionsConfig.Overrides")]
    [JourneyCovers("config:TemplatedCreateConfig.Templates")]
    [JourneyCovers("config:ExternalAppsConfig.Apps")]
    [JourneyCovers("config:ExternalAppsConfig.UseRegistryMapping")]
    [JourneyCovers("node:opt-section-filetype-actions")]
    public void What_Options_says_about_browsing_is_what_the_file_browser_does()
    {
        _folder = TestTemp.CreateSubdirectory("ux-browsing-").FullName;
        File.WriteAllText(Path.Combine(_folder, "visible.txt"), "seen");
        var hidden = Path.Combine(_folder, "secret.txt");
        File.WriteAllText(hidden, "hidden");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        for (var n = 1; n <= 5; n++) File.WriteAllText(Path.Combine(_folder, $"bulk-{n}.txt"), $"bulk {n}");
        File.WriteAllText(Path.Combine(_folder, "notes.journeyx"), "words a type of the journey's own holds");
        File.WriteAllText(Path.Combine(_folder, "settings.json"), "{ \"kept\": true }");
        File.WriteAllText(Path.Combine(_folder, "readings.jdata"), "{ \"readings\": [1, 2, 3] }");

        _template = Path.Combine(TestTemp.CreateSubdirectory("ux-browsing-template-").FullName, "note.jnote");
        File.WriteAllText(_template, TemplateBody);

        // The app: a script that, run, leaves a mark in the folder it was run in — the file's own, unless told otherwise.
        File.WriteAllText(Path.Combine(_folder, "go.jlaunch"), "a file of the type the journey's app opens");
        File.WriteAllText(Path.Combine(_folder, "tool.cmd"), "@rem a script Windows registers verbs for; only ever picked out, never run\r\n");
        _launcher = Path.Combine(TestTemp.CreateSubdirectory("ux-browsing-launcher-").FullName, "launch.cmd");
        File.WriteAllText(_launcher, "@echo %CD%>launched.txt\r\n");

        RunStep("a folder as it comes: Smart stacks, the hidden file is left out", AsItComes);
        RunStep("Options shows hidden files, turns Smart off, opens the journey's type as bytes and adds a template", SetInOptions);
        RunStep("a file browser opened afresh lists the hidden file, and the files one by one", OpenedAfresh);
        RunStep("the journey's type opens as its bytes", TheTypeOpensAsBytes);
        RunStep("New makes a file from the template", NewMakesFromTheTemplate);
        RunStep("the app added for a type is offered for it and runs it, and Windows' handlers are offered no more", TheAddedAppIsOffered);
        RunStep("a rule added to a viewer's, from its own button, has it offered for another type", ARuleAddedOffersTheViewer);

        AssertJourney();
    }

    private void AsItComes()
    {
        NavigateFileBrowserTo(_folder);
        Check("Smart stacks the five files named alike", () => FindInFileList(Stack, 8) is not null);
        Check("and the hidden file is not listed", () => FindInFileList("visible.txt", 3) is not null && !Listed("secret.txt"));
        Check("a script picked out is offered the verbs Windows registers for it", () => Picked("tool.cmd") && WaitForFs(OffersWindowsHandlers, 5));
    }

    private void SetInOptions()
    {
        var list = OpenOptions();

        SelectSection(list, "File Browsing", "Options_Toggle");
        Check("Show hidden and system files switches on", () => SwitchBeside("Show hidden and system files", true));
        Check("Arrange folders smartly switches off", () => SwitchBeside("Arrange folders smartly", false));

        SelectSection(list, "Default Actions", "DefaultActions_Add");
        Check("+ Add default opens the editor", () =>
            PressNth("DefaultActions_Add", 0) && WaitForFs(() => Exists("DefaultActions_Confirm"), 3));
        Check("the journey's extension lists what can open it", () =>
            TypeInto("DefaultActions_Extension", ".journeyx") && WaitForFs(() => ListCount("DefaultActions_Candidates") > 1, 5));
        Check("Binary is picked", () => PickCandidate("Binary"));
        Check("Confirm adds the override", () =>
            PressNth("DefaultActions_Confirm", 0) && WaitForFs(() => Exists("DefaultActions_Edit"), 3));

        SelectSection(list, "Templated Create", "TemplatedCreate_Add");
        Check("Add makes a template, named and typed here", () =>
        {
            if (!PressNth("TemplatedCreate_Add", 0) || WaitForId("TemplateNameBox", 3) is null) return false;
            SetText("TemplateNameBox", "Journey note");
            SetText("TemplateExtBox", ".jnote");
            SetText("TemplateSourceBox", _template);
            return true;
        });

        SelectSection(list, "External Apps", "ExternalApps_Add");
        Check("Windows' own handlers are no longer offered", () => SetToggle("ExternalApps_UseRegistry", false));
        // Either answer turns them off; the question is only whether today's are kept as apps to edit.
        CheckDoes("Their apps are not imported", "Chrome_ConfirmCancel", () => WaitForGone("Chrome_ConfirmCancel"));
        Check("Add makes an app, named, pointed at its program, for the journey's type", () =>
            PressNth("ExternalApps_Add", 0) && WaitForId("ExternalApps_DisplayName", 3) is not null
            && Typed("ExternalApps_DisplayName", Launcher) && Typed("ExternalApps_AppPath", _launcher) && Typed("ExternalApps_RuleValue", ".jlaunch"));

        Check("Save keeps it all and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();
    }

    /// <summary>A file browser reads what Options says as it opens, so it is a new one that shows the change.</summary>
    private void OpenedAfresh()
    {
        var browsers = CountOf("CloseTab_FileSystem");
        CheckDoes("This PC on the ribbon opens a new file browser", "Ribbon_This PC",
                  () => WaitForFs(() => CountOf("CloseTab_FileSystem") == browsers + 1, 10), 10);

        NavigateFileBrowserTo(_folder);
        Check("it lists the hidden file", () => FindInFileList("secret.txt", 8) is not null);
        Check("and the five files named alike one by one, with no stack", () =>
            FindInFileList("bulk-3.txt", 3) is not null && !Listed(Stack));
    }

    private void TheTypeOpensAsBytes()
    {
        NavigateFileBrowserTo(_folder);
        Check("notes.journeyx, double-clicked, opens in the bytes viewer", () =>
        {
            if (FindInFileList("notes.journeyx", 8) is not { } row) return false;
            row.DoubleClick();
            Wait.UntilInputIsProcessed();
            return WaitForId("HexView", 10) is not null;
        });
    }

    private void NewMakesFromTheTemplate()
    {
        NavigateFileBrowserTo(_folder);
        CheckDoes("New opens the picker", "NewMenuAction", () => WaitForId("CreateFileNameBox", 6) is not null, 10);
        CheckDoes("which offers the template", "Template_Journey note", () => WaitForId("FileSystem_CreateConfirm", 3) is not null);

        var made = Path.Combine(_folder, "from-journey.jnote");
        SetText("CreateFileNameBox", "from-journey.jnote");
        CheckDoes("Create makes the file, holding the template's words", "FileSystem_CreateConfirm", () =>
            WaitForFs(() => File.Exists(made) && File.ReadAllText(made) == TemplateBody, 8));
    }

    private void TheAddedAppIsOffered()
    {
        NavigateFileBrowserTo(_folder);
        Check("a script picked out is offered none of Windows' verbs", () => Picked("tool.cmd") && !WaitForFs(OffersWindowsHandlers, 3));
        Check("a file of the journey's type is offered the app added for it", () => Picked("go.jlaunch") && WaitFor(LauncherButton, 5) is not null);
        Check("which runs it, in the file's folder", () =>
        {
            if (LauncherButton() is not { } launch) return false;
            launch.AsButton().Invoke();
            return WaitForFs(() => File.Exists(Path.Combine(_folder, "launched.txt")), 10);
        });
    }

    /// <summary>
    /// The rules that say which files a viewer opens, reached from the viewer's own button: Modify opens Options on them, with the viewer's row
    /// chosen in the tree of what files can be opened as. A rule added there has the viewer offered for files it was not.
    /// </summary>
    private void ARuleAddedOffersTheViewer()
    {
        NavigateFileBrowserTo(_folder);
        Check("a file of a type nothing names is not offered the JSON viewer", () => Picked("readings.jdata") && !WaitForFs(() => Exists("ShowJsonAction"), 3));
        Check("Modify on the JSON viewer's button opens its rules in Options", () =>
        {
            if (!Picked("settings.json") || WaitForId("ShowJsonAction", 5) is not { } viewer) return false;
            RightClickAt(CentreOf(viewer));
            Wait.UntilInputIsProcessed();
            return PickMenuItem("Modify") && WaitForId("FileMap_Tree", 10) is not null && WaitForName("/text/json", 5) is not null;
        });
        Check("with its row chosen in the tree", () => WaitForFs(() => Row("json")?.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true, 5));

        Check("another row picked shows that one's rules instead", () => PickRow("text") && WaitForName("/text", 3) is not null);
        Check("and the first picked again, its own", () => PickRow("json") && WaitForName("/text/json", 3) is not null);

        Check("+ Add Criterion adds a rule, of a kind and a value", () =>
        {
            var rules = CountOf("FileMap_RuleValue");
            return PressNth("FileMap_AddCriterion", 0)
                && WaitForFs(() => CountOf("FileMap_RuleValue") == rules + 1 && CountOf("FileMap_RuleType") == rules + 1, 3)
                && MainWindow.FindAllDescendants(cf => cf.ByAutomationId("FileMap_RuleValue")).LastOrDefault()?.AsTextBox() is { } value
                && (value.Text = ".jdata") == value.Text;
        });
        Check("Save keeps it and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();

        NavigateFileBrowserTo(_folder);
        Check("the file is offered the JSON viewer now", () => Picked("readings.jdata") && WaitForId("ShowJsonAction", 5) is not null);
        CheckDoes("which opens it", "ShowJsonAction", () => WaitForFs(() => FrontTabId() == "TabItem_Json", 10));
    }

    /// <summary>The row of the tree of experiences reading <paramref name="name"/>, looked for from the window.</summary>
    private AutomationElement? Row(string name) =>
        MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName(name)));

    private bool PickRow(string name)
    {
        if (Row(name)?.Patterns.SelectionItem.PatternOrDefault is not { } row) return false;
        row.Select();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>The row named <paramref name="name"/> clicked, so the strip offers what it can do.</summary>
    private bool Picked(string name)
    {
        if (FindInFileList(name, 8) is not { } row) return false;
        row.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// Whether the strip offers verbs Windows registers for what is picked out — a script's Edit and Print, say. Open With, Windows' chooser
    /// of apps, is the strip's own and offered either way.
    /// </summary>
    private bool OffersWindowsHandlers() =>
        MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                  .Any(button => button.Properties.AutomationId.ValueOrDefault?.StartsWith("ShellVerb_", StringComparison.Ordinal) == true);

    /// <summary>The strip's button for the app Options added.</summary>
    private AutomationElement? LauncherButton() =>
        MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(Launcher)));

    /// <summary>Whether the file list shows a row named <paramref name="name"/> now — no waiting, for what should not be there.</summary>
    private bool Listed(string name) =>
        WaitForId("FileListView", 1)?.FindFirstDescendant(cf => cf.ByName(name)) is not null;

    /// <summary>The candidate whose label reads <paramref name="label"/> picked in the default-action editor.</summary>
    private bool PickCandidate(string label)
    {
        var candidates = WaitForId("DefaultActions_Candidates", 3)?.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)) ?? [];
        if (candidates.FirstOrDefault(c => c.FindFirstDescendant(cf => cf.ByName(label)) is not null) is not { } candidate) return false;

        candidate.Patterns.SelectionItem.PatternOrDefault?.Select();
        return true;
    }
}
