using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

using Nexaflow.Features.AIChat;
using Nexaflow.Features.AIChat.ViewModels;
using Nexaflow.Features.AIChat.Views;
using Nexaflow.Features.Common;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

using NSubstitute;

using Page = Nexaflow.Features.Common.Page;
using Nexaflow.Session;
using Avalonia.Threading;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The AI Chat page as the Avalonia shell draws it: every control its journey names carries its AutomationId; the list is a list, so
/// Enter on the selected conversation opens it; the dropdown picks the date range; a range with nothing in it says so; and the analysis
/// overlay shows only the parts an analysis produced.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("aichat-browser")]
public class AiChatPageTests
{
    private const string AnalysisJson =
        "{\"summary\":\"Worked out the retry backoff.\",\"topic\":\"Retries\",\"keyDecisionPoints\":[\"Exponential, capped at 30s\"]}";

    private static ConversationRecord Record(string id, int daysAgo) => new()
    {
        Id    = id,
        Title = $"About {id}",
        Messages = [new ConversationMessage { Text = $"message in {id}", IsUser = true, Timestamp = DateTime.Now.AddDays(-daysAgo) }],
    };

    private static (AiChatViewModel Model, IShellServices Shell) Browser(params ConversationRecord[] records)
    {
        var ai = Substitute.For<IAIService>();
        ai.LoadConversationsAsync().Returns(Task.FromResult<IEnumerable<ConversationRecord>>(records));
        ai.LoadConversationArtifactAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult<string?>(null));
        ai.LoadConversationArtifactAsync("analysed", ConversationAnalysisTask.ArtifactName).Returns(Task.FromResult<string?>(AnalysisJson));

        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        return (new AiChatViewModel(ai, shell, new AiChatConfig { Retention = ConversationRetention.Forever }, new Page()), shell);
    }

    private static (AiChatPage View, Window Window) Show(AiChatViewModel vm)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var view   = new AiChatPage(vm);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return (view, window);
    }

    private static T? ById<T>(Control root, string id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == id && c.IsEffectivelyVisible);

    private static List<string> VisibleTexts(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

    [TestMethod]
    public void TheControlsTheJourneyNames_CarryTheirIds() => HeadlessShell.RunAsync(async () =>
    {
        var (vm, _) = Browser(Record("recent", 0));
        await vm.RefreshAsync();
        var (view, window) = Show(vm);

        Assert.AreEqual("AiChatPage", AutomationProperties.GetAutomationId(view));
        foreach (var id in new[] { "AiChat_DateFilter", "AiChat_Conversations", "AiChat_NewConversation",
                                   "AiChat_OpenConversation", "AiChat_ShowAnalysis", "AiChat_DeleteConversation" })
            Assert.IsNotNull(ById<Control>(view, id), $"{id} is on screen");
        CollectionAssert.Contains(VisibleTexts(view), "About recent");
        CollectionAssert.Contains(VisibleTexts(view), "1 messages");
        window.Close();
    });

    [TestMethod]
    [CoversNode("aichat-row-actions")]
    public void EnterOnTheSelectedConversation_OpensIt() => HeadlessShell.RunAsync(async () =>
    {
        var (vm, shell) = Browser(Record("first", 0), Record("second", 1));
        await vm.RefreshAsync();
        var (view, window) = Show(vm);

        var list = ById<ListBox>(view, "AiChat_Conversations")!;
        list.SelectedIndex = 1;
        list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = list });

        shell.Received(1).OpenTab(ConversationTabRegistration.StaticPageKind,
            Arg.Is<Dictionary<string, string>>(p => p["conversationId"] == "second"));
        window.Close();
    });

    [TestMethod]
    [CoversNode("aichat-browser-filter")]
    public void TheDropdown_PicksTheRange_AndAnEmptyRangeSaysSo() => HeadlessShell.RunAsync(async () =>
    {
        var (vm, _) = Browser(Record("last-month", 40));
        await vm.RefreshAsync();
        var (view, window) = Show(vm);

        const string empty = "No conversations in this range. Pick a wider one, or start a new conversation.";
        CollectionAssert.Contains(VisibleTexts(view), empty, "nothing in the last 7 days");

        var dropdown = ById<ComboBox>(view, "AiChat_DateFilter")!;
        dropdown.SelectedItem = vm.Filters.Single(f => f.Id == "This year");
        window.UpdateLayout();

        Assert.AreEqual("This year", vm.SelectedFilter);
        CollectionAssert.DoesNotContain(VisibleTexts(view), empty);
        CollectionAssert.Contains(VisibleTexts(view), "About last-month");
        window.Close();
    });

    [TestMethod]
    [CoversNode("aichat-analysis-sections")]
    public void TheAnalysis_ShowsOnlyThePartsItHas() => HeadlessShell.RunAsync(async () =>
    {
        var (vm, _) = Browser(Record("analysed", 0));
        await vm.RefreshAsync();
        var (view, window) = Show(vm);
        var row = vm.Items.Single();
        await row.LoadAsync();

        ById<Button>(view, "AiChat_ShowAnalysis")!.Command!.Execute(row);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var shown = VisibleTexts(view);
        CollectionAssert.Contains(shown, "Topic");
        CollectionAssert.Contains(shown, "Retries");
        CollectionAssert.Contains(shown, "Key Decision Points");
        CollectionAssert.Contains(shown, "• Exponential, capped at 30s");
        CollectionAssert.DoesNotContain(shown, "Tone", "a part the analysis has nothing for is left out, not headed and empty");
        CollectionAssert.DoesNotContain(shown, "Important Facts");

        ById<Button>(view, "AiChat_CloseAnalysis")!.Command!.Execute(null);
        window.UpdateLayout();
        Assert.IsNull(ById<Button>(view, "AiChat_CloseAnalysis"), "the overlay closes");
        window.Close();
    });
}
