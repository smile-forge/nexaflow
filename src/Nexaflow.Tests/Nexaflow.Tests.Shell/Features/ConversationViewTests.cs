using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.VisualTree;

using Nexaflow.Features.AIChat;
using Nexaflow.Features.AIChat.ViewModels;
using Nexaflow.Features.AIChat.ViewModels.Timeline;
using Nexaflow.Features.AIChat.Views;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

using Page = Nexaflow.Features.Common.Page;
using Avalonia.Threading;
using Avalonia.Interactivity;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// One conversation as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries its
/// AutomationId; each entry of the thread is drawn by the template for its type, the reply being written growing one document; an approval
/// is answered in place; a "?" hit washes its bubble; selecting a pinned page opens its preview beside the thread, which closes to nothing
/// and comes back at the width it was dragged to; the banner folds to a summary; the add-context menu lists the open tabs; and nothing
/// moves while Windows has animation off.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("aichat-conversation-view")]
public class ConversationViewTests
{
    private sealed class PinnedVm(string context) : IPageViewModel
    {
        public string GetContext() => context;
    }

    private sealed class PreviewedVm : IPageViewModel, IContextPreview
    {
        public string GetContext() => "previewed context";
        public object CreateContextPreview() => new TextContextPreview("12 lines", "first line\nsecond line");
    }

    private static Page PageOf(string kind, IPageViewModel vm)
    {
        var page = new Page { PageKind = kind, Title = kind, Icon = "📄", ViewModelFactory = () => vm };
        page.GetOrCreateViewModel();
        return page;
    }

    private static ConversationRecord Seeded() => new()
    {
        Id    = "convo-1",
        Title = "Seeded",
        Messages =
        [
            new ConversationMessage { Text = "first question", IsUser = true,  Timestamp = DateTime.Now.AddMinutes(-3) },
            new ConversationMessage { Text = "first answer",   IsUser = false, Timestamp = DateTime.Now.AddMinutes(-2) },
        ],
        Attachments = [System.IO.Path.Combine(TestTemp.Root, "gone-" + Guid.NewGuid().ToString("N") + ".txt")],
    };

    /// <summary>A shell that runs what is marshalled to the UI thread there and then — the tests are on it already.</summary>
    private static IShellServices Shell(params Page[] openTabs)
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });

        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => call.Arg<Func<Task<bool>>>()());
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        shell.GetOpenTabs().Returns(openTabs);
        shell.GetContextItemPages().Returns([]);
        return shell;
    }

    private static async Task<ConversationViewModel> LoadedAsync(IShellServices? shell = null, ConversationRecord? record = null)
    {
        var rec = record ?? Seeded();
        var ai  = Substitute.For<IAIService>();
        ai.LoadConversationsAsync().Returns(Task.FromResult<IEnumerable<ConversationRecord>>([rec]));
        ai.LoadConversationArtifactAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult<string?>(null));
        ai.RestoreContextPages(Arg.Any<ConversationRecord>()).Returns([]);
        ai.GetConversationContextWindowAsync().Returns(Task.FromResult<int?>(8000));

        var files = Substitute.For<IVirtualFileSystem>();
        files.ExistsAsync(Arg.Any<string>()).Returns(new ValueTask<bool>(false));

        var vm = new ConversationViewModel(ai, shell ?? Shell(), files, new AiChatConfig(), new Page());
        await vm.LoadAsync(rec.Id);
        return vm;
    }

    private static (ConversationView View, Window Window) Show(ConversationViewModel vm)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var view   = new ConversationView(vm);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        ViewRegistry.SetRegistry(window, new ViewRegistry(model => model == typeof(TextContextPreview) ? typeof(TextContextPreviewView) : null));
        window.Show();
        Settle(window);
        return (view, window);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T? ById<T>(Control root, string id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == id && c.IsEffectivelyVisible);

    private static List<string> VisibleTexts(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

    [TestMethod]
    public void TheControlsTheJourneyNames_CarryTheirIds() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await LoadedAsync();
        var (view, window) = Show(vm);

        Assert.AreEqual("ConversationView", AutomationProperties.GetAutomationId(view));
        foreach (var id in new[] { "Conversation_ToggleContext", "Conversation_AddContext", "Conversation_Thread", "Conversation_TokenFooter",
                                   "Conversation_Rewind", "Conversation_AttachmentRemove" })
            Assert.IsNotNull(ById<Control>(view, id), $"{id} is on screen");

        Assert.AreEqual(1, view.GetVisualDescendants().OfType<Button>()
                               .Count(b => AutomationProperties.GetAutomationId(b) == "Conversation_Rewind" && b.IsEffectivelyVisible),
                        "only the newest user message offers rewind");
        CollectionAssert.Contains(VisibleTexts(view), vm.TokenFooterText, "the footer reads the conversation's size against the window");
        StringAssert.Contains(vm.TokenFooterText, "8,000");
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("aichat-thread")]
    public void EachEntryOfTheThread_IsDrawnByItsTemplate_AndTheDraftGrowsOneDocument() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await LoadedAsync();
        var (view, window) = Show(vm);

        vm.BeginResponse("why");
        vm.ShowReplyDraft("Let me look.");
        vm.EndReplyDraft(keep: true);
        vm.OnToolBatchFinished([new("read_file", ToolResult.Ok("read 3 lines")), new("write_file", ToolResult.Error("denied", "no"))]);
        vm.ShowReplyDraft("The build");
        Settle(window);

        var drafts = vm.Timeline.OfType<TimelineReplyDraft>().ToList();
        var growing = drafts[^1];
        var surface = view.GetVisualDescendants().OfType<NexaTextSurface>().Single(s => ReferenceEquals(s.Document, growing.Document));
        vm.ShowReplyDraft("The build failed.");
        Settle(window);
        Assert.AreSame(growing.Document, surface.Document, "the bubble keeps its document while the reply grows");
        Assert.AreEqual("The build failed.", growing.Document.ToString());

        Assert.IsTrue(view.GetVisualDescendants().OfType<Border>().Any(b => b.Classes.Contains("bubble") && b.Classes.Contains("user")));
        var batch = ById<ToggleButton>(view, "Conversation_ToolBatchExpand")!;
        CollectionAssert.DoesNotContain(VisibleTexts(view), "read_file", "a batch starts folded");
        Assert.IsTrue(view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "⚠" && t.IsEffectivelyVisible),
                      "a folded batch with a failure says so");
        batch.IsChecked = true;
        Settle(window);
        CollectionAssert.Contains(VisibleTexts(view), "read_file");
        Assert.IsTrue(view.GetVisualDescendants().OfType<TextBlock>()
                          .Any(t => t.Text == "denied" && t.Classes.Contains("error")), "a failed tool's summary reads as an error");
        Assert.AreEqual(3, view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Classes.Contains("dot")), "the agent is working");

        vm.ShowFinal("The build failed.");
        Settle(window);
        Assert.AreEqual(0, view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Classes.Contains("dot")), "the turn has ended");
        Assert.AreEqual(2, view.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("assistant") && b.IsEffectivelyVisible
                                                                                  && b.DataContext is TimelineAssistantMessage),
                        "the answer has its bubble beside the seeded one");
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("aichat-approvals")]
    public void AnApproval_IsAnsweredInPlace() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await LoadedAsync();
        var (view, window) = Show(vm);

        vm.BeginResponse("tidy up");
        var decision = vm.RequestToolBatchApprovalAsync("I'll delete the temp files.", [new ToolCall("delete_file", new System.Text.Json.Nodes.JsonObject())], CancellationToken.None);
        Settle(window);

        CollectionAssert.Contains(VisibleTexts(view), "Run delete_file?");
        var accept = ById<Button>(view, "Conversation_ApprovalAccept")!;
        Assert.IsNotNull(ById<Button>(view, "Conversation_ApprovalDeny"));
        accept.Command!.Execute(accept.CommandParameter);
        Settle(window);

        Assert.IsTrue(await decision);
        Assert.IsNull(ById<Button>(view, "Conversation_ApprovalAccept"), "the answers give way to what was answered");
        CollectionAssert.Contains(VisibleTexts(view), "✓ Approved");
        CollectionAssert.DoesNotContain(VisibleTexts(view), "✕ Declined");
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("aichat-conversation-search")]
    public void ASearchHit_WashesItsBubble() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await LoadedAsync();
        var (view, window) = Show(vm);

        await vm.SearchAsync(new SearchRequest("answer"), display: true, CancellationToken.None);
        Settle(window);

        var bubbles = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("bubble")).ToList();
        Assert.IsTrue(bubbles.Single(b => b.DataContext is TimelineAssistantMessage).Classes.Contains("hit"));
        Assert.IsFalse(bubbles.Single(b => b.DataContext is TimelineUserMessage).Classes.Contains("hit"));
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("aichat-preview-pane")]
    public void SelectingAChip_OpensItsPreview_WhichKeepsTheWidthItWasDraggedTo() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await LoadedAsync();
        var (view, window) = Show(vm);
        var columns = view.FindControl<Grid>("Layout")!.ColumnDefinitions;
        Assert.AreEqual(0, columns[2].Width.Value, "no preview while nothing is selected");

        vm.AddContextItem(PageOf("Plain", new PinnedVm("what the model is given")));
        vm.AddContextItem(PageOf("Previewed", new PreviewedVm()));
        Settle(window);

        var chips = view.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetAutomationId(b) == "Conversation_ContextChip").ToList();
        Assert.AreEqual(2, chips.Count);

        // A page with no preview of its own: the panel says what the model sees of it.
        chips[0].Command!.Execute(chips[0].CommandParameter);
        Settle(window);
        Assert.IsTrue(chips[0].Classes.Contains("selected"));
        Assert.AreEqual(new GridLength(35, GridUnitType.Star), columns[2].Width, "it opens at its share of the width");
        Assert.AreEqual(5, columns[1].Width.Value, "with the drag handle beside it");
        CollectionAssert.Contains(VisibleTexts(view), "what the model is given");

        // A page that hands one out: drawn by the view the registry names for it.
        chips[1].Command!.Execute(chips[1].CommandParameter);
        Settle(window);
        Assert.IsNotNull(view.GetVisualDescendants().OfType<TextContextPreviewView>().SingleOrDefault(v => v.IsEffectivelyVisible));
        CollectionAssert.Contains(VisibleTexts(view), "12 lines");

        columns[2].Width = new GridLength(300);   // as the splitter leaves it
        ById<Button>(view, "Conversation_ClosePreview")!.Command!.Execute(null);
        Settle(window);
        Assert.AreEqual(0, columns[2].Width.Value, "closed, it takes no room");
        Assert.AreEqual(0, columns[1].Width.Value);
        Assert.IsFalse(chips[1].Classes.Contains("selected"));

        chips[0].Command!.Execute(chips[0].CommandParameter);
        Settle(window);
        Assert.AreEqual(new GridLength(300), columns[2].Width, "reopened, it comes back at the width it was dragged to");
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("aichat-context-collapse")]
    public void Collapsing_FoldsTheChipsToASummary_AndTurnsTheArrow() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await LoadedAsync();
        var (view, window) = Show(vm);
        vm.AddContextItem(PageOf("Plain", new PinnedVm("context")));
        Settle(window);

        ById<Button>(view, "Conversation_ToggleContext")!.Command!.Execute(null);
        Settle(window);

        Assert.IsNull(ById<Button>(view, "Conversation_ContextChip"), "the chips fold away");
        Assert.IsNull(ById<Button>(view, "Conversation_AddContext"));
        Assert.IsTrue(view.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(p => p.Classes.Contains("arrow")).Classes.Contains("collapsed"));
        CollectionAssert.Contains(VisibleTexts(view), "Plain", "the summary names what is pinned");
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("aichat-context-menu")]
    public void TheAddContextMenu_ListsTheOpenTabs_AndPinsOneWithoutTakingIt() => HeadlessShell.RunAsync(async () =>
    {
        var tab = PageOf("Notes", new PinnedVm("notes"));
        var vm  = await LoadedAsync(Shell(tab));
        var (view, window) = Show(vm);

        var add = ById<Button>(view, "Conversation_AddContext")!;
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        var menu = (MenuFlyout)FlyoutBase.GetAttachedFlyout(add)!;
        Assert.IsTrue(menu.IsOpen);

        var openTabs = menu.Items.OfType<MenuItem>().First();
        Assert.AreEqual("Open tabs", openTabs.Header);
        var item = openTabs.Items.OfType<MenuItem>().Single();
        Assert.AreEqual("📄  Notes", item.Header);
        item.Command!.Execute(item.CommandParameter);
        menu.Hide();
        Settle(window);

        Assert.AreSame(tab, vm.ContextItems.Single().Page);
        Assert.IsNotNull(ById<Button>(view, "Conversation_ContextChip"));

        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        var again = (MenuFlyout)FlyoutBase.GetAttachedFlyout(add)!;
        Assert.AreNotSame(menu, again, "each opening lists what can be pinned then");
        Assert.IsFalse(again.Items.OfType<MenuItem>().First().IsEnabled, "a tab already pinned is not offered again");
        again.Hide();
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    public void WithAnimationOff_NothingMoves() => HeadlessShell.RunAsync(async () =>
    {
        var was = MotionPolicy.Enabled;
        try
        {
            MotionPolicy.Enabled = true;
            var vm = await LoadedAsync();
            var (view, window) = Show(vm);
            Assert.IsTrue(view.Classes.Contains("motion"));

            MotionPolicy.Enabled = false;
            Assert.IsFalse(view.Classes.Contains("motion"), "the view follows the setting live");
            window.Close();
            view.Dispose();
        }
        finally { MotionPolicy.Enabled = was; }
    });
}
