using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// A workspace given its assistant, from its settings: a provider's key and address, a column for one of the models that provider lists,
/// and that model put to answering — then the panel closed, and the bar answers on it. What is applied is the workspace's: the panel
/// opened again shows it.
/// </summary>
[TestClass]
[CoversNode("opt-manage-ai")]
public class ConfigureAssistantJourneyTests : AssistantJourney
{
    /// <summary>The ability grid's rows, one for each ability, the one that answers second.</summary>
    private const int Abilities = 11, Answering = 1;

    protected override bool ModelsAssigned => false;

    [TestMethod]
    [SecondLaunch(SecondLaunchReason.SecondState, "It starts from a workspace with no model, which the bar's journey cannot be without.")]
    [JourneyCovers("node:opt-manage-ai")]
    [JourneyCovers("node:configure-workspace")]
    public void A_workspace_is_given_a_model_and_answers_on_it()
    {
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "Default FileSystem tab did not load.");
        ChatSays("Are you there", ScriptedReply.Says("Here, and listening."));

        RunStep("a provider is set up, and one of its models put to answering", SetUp);
        RunStep("the bar answers on it", () => Check("A question is answered", () => AskTheAiBar("Are you there?") && BarComesToSay("Here, and listening.")));
        RunStep("the panel shows what was applied", ShownAgain);
        AssertJourney();
    }

    private void SetUp()
    {
        if (OpenPanel() is not { } sections) return;

        SelectSection(sections, "OpenAI", "cfg_BaseUrl");
        Check("The provider's key is typed", () => TypeKey("cfg_ApiKey", "scripted"));
        Check("and its address", () => EnterSetting("cfg_BaseUrl", Model.Url));
        CheckInvoke("Apply keeps them", "WorkspacePanel_Apply");

        SelectSection(sections, "AI", "AiGrid_AddColumn");
        CheckDoes("A model can be added", "AiGrid_AddColumn", () => WaitForId("AiGrid_Provider", 5) is not null);
        Check("from the provider just set up", () => ChooseSetting("AiGrid_Provider", "OpenAI"));
        Check("which lists its own", () => WaitForFs(() => ChooseSetting("AiGrid_Model", Chat), 15));
        var cells = CountOf("AiGrid_Cell");
        CheckDoes("Added, it is a column of the grid", "AiGrid_ConfirmAdd", () => WaitForFs(() => CountOf("AiGrid_Cell") == cells + Abilities, 5));
        Check("Its cell in the answering row puts it to that", () =>
        {
            var columns = CountOf("AiGrid_Cell") / Abilities;
            return PressNth("AiGrid_Cell", Answering * columns + columns - 1);
        });
        CheckInvoke("Apply keeps the grid", "WorkspacePanel_Apply");
        Check("Close closes the panel", ClosePanel);
    }

    private void ShownAgain()
    {
        if (OpenPanel() is not { } sections) return;
        SelectSection(sections, "OpenAI", "cfg_BaseUrl");
        Check("The provider's address is there", () => WaitForFs(() => WaitForId("cfg_BaseUrl", 2)?.AsTextBox().Text == Model.Url, 3));
        SelectSection(sections, "AI", "AiGrid_Cell");
        Check("so is the model's column", () => TextShows(Chat));
        CheckDoes("Nothing changed, it closes at once", "WorkspacePanel_Close", () => WaitForGone("WorkspacePanel_CloseX"));
    }

    private AutomationElement? OpenPanel()
    {
        Check("Configure workspace… opens the workspace's settings", () =>
            FromSelectorMenu("Configure workspace") && WaitForId("WorkspacePanel_SectionList", 10) is not null);
        return WaitForId("WorkspacePanel_SectionList", 1);
    }

    /// <summary>Closing takes the edits up in a window that replaces the one held.</summary>
    private bool ClosePanel()
    {
        if (!PressNth("WorkspacePanel_Close", 0)) return false;
        FollowReplacedShellWindow();
        return WaitForGone("WorkspacePanel_CloseX");
    }

    /// <summary>A masked box, typed into and left; what it holds is not there to be read back.</summary>
    private bool TypeKey(string automationId, string text)
    {
        if (WaitForId(automationId, 5) is not { } box) return false;
        box.Focus();
        if (!InFront()) return false;
        Keyboard.Type(text);
        Keyboard.Type(VirtualKeyShort.TAB);
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
        return true;
    }
}
