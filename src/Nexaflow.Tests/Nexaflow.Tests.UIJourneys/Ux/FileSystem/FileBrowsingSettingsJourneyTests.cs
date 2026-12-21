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
/// type double-clicked opens in the bytes viewer, and New makes a file from the template.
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

    private string _folder = string.Empty, _template = string.Empty;

    [TestMethod]
    [JourneyCovers("config:FileBrowsingConfig.ShowHiddenFiles")]
    [JourneyCovers("config:FileBrowsingConfig.Smart")]
    [JourneyCovers("config:DefaultActionsConfig.Overrides")]
    [JourneyCovers("config:TemplatedCreateConfig.Templates")]
    public void What_Options_says_about_browsing_is_what_the_file_browser_does()
    {
        _folder = TestTemp.CreateSubdirectory("ux-browsing-").FullName;
        File.WriteAllText(Path.Combine(_folder, "visible.txt"), "seen");
        var hidden = Path.Combine(_folder, "secret.txt");
        File.WriteAllText(hidden, "hidden");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        for (var n = 1; n <= 5; n++) File.WriteAllText(Path.Combine(_folder, $"bulk-{n}.txt"), $"bulk {n}");
        File.WriteAllText(Path.Combine(_folder, "notes.journeyx"), "words a type of the journey's own holds");

        _template = Path.Combine(TestTemp.CreateSubdirectory("ux-browsing-template-").FullName, "note.jnote");
        File.WriteAllText(_template, TemplateBody);

        RunStep("a folder as it comes: Smart stacks, the hidden file is left out", AsItComes);
        RunStep("Options shows hidden files, turns Smart off, opens the journey's type as bytes and adds a template", SetInOptions);
        RunStep("a file browser opened afresh lists the hidden file, and the files one by one", OpenedAfresh);
        RunStep("the journey's type opens as its bytes", TheTypeOpensAsBytes);
        RunStep("New makes a file from the template", NewMakesFromTheTemplate);

        AssertJourney();
    }

    private void AsItComes()
    {
        NavigateFileBrowserTo(_folder);
        Check("Smart stacks the five files named alike", () => FindInFileList(Stack, 8) is not null);
        Check("and the hidden file is not listed", () => FindInFileList("visible.txt", 3) is not null && !Listed("secret.txt"));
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

    /// <summary>Whether the file list shows a row named <paramref name="name"/> now — no waiting, for what should not be there.</summary>
    private bool Listed(string name) =>
        WaitForId("FileListView", 1)?.FindFirstDescendant(cf => cf.ByName(name)) is not null;

    /// <summary>
    /// The switch beside the setting labelled <paramref name="label"/> set <paramref name="on"/> or off. Every switch in a section of Options
    /// is an <c>Options_Toggle</c>, so it is told apart by the label it stands beside.
    /// </summary>
    private bool SwitchBeside(string label, bool on)
    {
        if (WaitForName(label, 3)?.Parent?.FindFirstChild(cf => cf.ByAutomationId("Options_Toggle")) is not { } toggle
            || toggle.Patterns.Toggle.PatternOrDefault is not { } pattern) return false;

        if ((pattern.ToggleState.Value == ToggleState.On) != on) pattern.Toggle();
        return WaitForFs(() => (pattern.ToggleState.Value == ToggleState.On) == on, 2);
    }

    /// <summary>The candidate whose label reads <paramref name="label"/> picked in the default-action editor.</summary>
    private bool PickCandidate(string label)
    {
        var candidates = WaitForId("DefaultActions_Candidates", 3)?.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)) ?? [];
        if (candidates.FirstOrDefault(c => c.FindFirstDescendant(cf => cf.ByName(label)) is not null) is not { } candidate) return false;

        candidate.Patterns.SelectionItem.PatternOrDefault?.Select();
        return true;
    }
}
