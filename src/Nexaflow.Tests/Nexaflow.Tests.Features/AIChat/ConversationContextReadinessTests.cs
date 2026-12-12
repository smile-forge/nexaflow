using System.ComponentModel;
using System.Runtime.ExceptionServices;

using NSubstitute;
using Nexaflow.Features.AIChat;
using Nexaflow.Features.AIChat.ViewModels;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;
using Page = Nexaflow.Features.Common.Page;
using Nexaflow.IO.Common;

namespace Nexaflow.Tests.Features.AIChat;

/// <summary>
/// The conversation's <see cref="ConversationViewModel.IsContextReady"/> aggregates the readiness of
/// every pinned context item, and must re-raise when a pinned page finishes gathering — that's the
/// signal the shell's held send waits on.
/// </summary>
[TestClass]
[CoversNode("aichat-context-pinning")]
public class ConversationContextReadinessTests
{
    // ── Fakes (hand-rolled INPC so the test project needs no MVVM source generator) ──

    private sealed class FakeContextVm : IPageViewModel, INotifyPropertyChanged
    {
        private bool _ready;
        public bool Ready
        {
            get => _ready;
            set
            {
                if (_ready == value) return;
                _ready = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsContextReady)));
            }
        }

        public string GetContext() => "fake context";
        public bool IsContextReady => _ready;
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <param name="id">Distinguishes two pinned pages. The strip dedups by page kind + parameters (so a
    /// restored conversation doesn't stack a second copy of its own context), which makes two pages with
    /// the same kind and no parameters genuinely the <em>same</em> item — hence the id.</param>
    private static Page PinnedPage(IPageViewModel vm, string id = "1")
    {
        var page = new Page
        {
            PageKind       = "Fake",
            Title          = "Fake",
            PageParams     = new Dictionary<string, string> { ["id"] = id },
            ViewModelFactory = () => vm,
        };
        page.GetOrCreateViewModel();   // made, as a pinned page is, so the aggregate can read it
        return page;
    }

    private static ConversationViewModel NewConversation()
        => new(Substitute.For<IAIService>(), Substitute.For<IShellServices>(), Substitute.For<IVirtualFileSystem>(), new AiChatConfig(), new Page());

    // The conversation is a UI-thread view-model. The whole body runs on one STA thread so the view-models live on
    // the same thread that raises their PropertyChanged.
    private static void Sta(Action body)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) ExceptionDispatchInfo.Throw(error);
    }

    // ── Tests ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void IsContextReady_NoPinnedItems_True()
    {
        Assert.IsTrue(NewConversation().IsContextReady);
    }

    [TestMethod]
    public void IsContextReady_PinnedItemStillGathering_False() => Sta(() =>
    {
        var convo = NewConversation();
        convo.AddContextItem(PinnedPage(new FakeContextVm { Ready = false }));

        Assert.IsFalse(convo.IsContextReady);
    });

    [TestMethod]
    public void IsContextReady_AllPinnedReady_True() => Sta(() =>
    {
        var convo = NewConversation();
        convo.AddContextItem(PinnedPage(new FakeContextVm { Ready = true }, "a"));
        convo.AddContextItem(PinnedPage(new FakeContextVm { Ready = true }, "b"));

        Assert.IsTrue(convo.IsContextReady);
    });

    [TestMethod]
    public void IsContextReady_OneOfManyNotReady_False() => Sta(() =>
    {
        var convo = NewConversation();
        convo.AddContextItem(PinnedPage(new FakeContextVm { Ready = true }, "a"));
        convo.AddContextItem(PinnedPage(new FakeContextVm { Ready = false }, "b"));

        Assert.IsFalse(convo.IsContextReady);
    });

    [TestMethod]
    public void PinnedItemBecomingReady_FlipsAggregate_AndRaisesPropertyChanged() => Sta(() =>
    {
        // The wake-the-held-send path: a pinned page finishing its gather re-raises the conversation's
        // IsContextReady (via the live risk/readiness subscription) so the shell's await resumes.
        var convo = NewConversation();
        var child = new FakeContextVm { Ready = false };
        convo.AddContextItem(PinnedPage(child));

        var raised = false;
        convo.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ConversationViewModel.IsContextReady)) raised = true;
        };

        child.Ready = true;

        Assert.IsTrue(convo.IsContextReady);
        Assert.IsTrue(raised);
    });

    [TestMethod]
    public void IsContextReady_WhileASavedConversationIsStillRead_False() => Sta(() =>
    {
        var read = new TaskCompletionSource<IEnumerable<ConversationRecord>>();
        var ai = Substitute.For<IAIService>();
        ai.LoadConversationsAsync().Returns(read.Task);
        var convo = new ConversationViewModel(ai, Substitute.For<IShellServices>(), Substitute.For<IVirtualFileSystem>(), new AiChatConfig(), new Page());
        var raised = 0;
        convo.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ConversationViewModel.IsContextReady)) raised++;
        };

        var loading = convo.LoadAsync("a-conversation");

        Assert.IsFalse(convo.IsContextReady, "what it would tell the model is still being read");
        read.SetResult([]);
        loading.GetAwaiter().GetResult();
        Assert.IsTrue(convo.IsContextReady);
        Assert.AreEqual(2, raised, "a send held for it is told when to go");
    });
}
