using System.ComponentModel;
using System.Text.Json.Nodes;

using NSubstitute;

using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Interaction;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Web page, on <c>code/page.html</c> of the shared samples. Avalonia's headless platform starts no browser, so what
/// only the live page can do — picture itself and scroll — is done here by a page of the tests' own, handed to the view-model as the
/// view hands it the browser; what a browser reports of its travels is said the same way.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("web-viewer-ai-act")]
public class HtmlAgentTests
{
    private static HtmlViewModel ModelOf(OpenedPage page) => (HtmlViewModel)page.ViewModel;

    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Html(), body);

    /// <summary>A page three views tall that knows where it is scrolled to, and pictures differently at each place.</summary>
    private sealed class TallPage : ILiveWebPage
    {
        private const double View = 600, Height = 1800;

        public double Top { get; private set; }

        public byte[] Picture => [0x89, (byte)'P', (byte)'N', (byte)'G', (byte)(Top / 50)];

        public Task<byte[]?> CapturePngAsync(double maxEdge, CancellationToken ct) => Task.FromResult<byte[]?>(Picture);

        public Task<WebScrollInfo?> ReadScrollAsync(CancellationToken ct) => Task.FromResult<WebScrollInfo?>(new(Top, Height, View));

        public Task ScrollByViewportFractionAsync(double fraction, CancellationToken ct)
        {
            Top = Math.Clamp(Top + View * fraction, 0, Height - View);
            return Task.CompletedTask;
        }

        public void Navigate(Uri address) { }
        public void GoBack() { }
        public void GoForward() { }
        public void Reload() { }

        public Task FindAsync(string term, bool matchCase) => Task.CompletedTask;
        public void FindNext() { }
        public void FindPrevious() { }
        public void StopFinding() { }
        public void SetZoom(double factor) { }
        public void Print() { }
        public void ProceedPast(Uri address) { }

        public void SetMuted(bool muted) { }
    }

    private static IReadOnlyList<byte[]> PicturesShown(PageAgentRun run)
        => [.. run.Model.Conversations[1].SelectMany(message => message.Attachments ?? []).Select(attached => attached.Bytes!)];

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Html")]
    [CoversNode("web-viewer-ai-context")]
    public void TheModelIsToldTheAddressAndTitle_AndThatItMustLook() => OnUi(async page =>
    {
        var loading = await page.AskAsync("What is this?", ModelPlays.Answering("A page."));

        StringAssert.Contains(loading.Instructions(), "test-samples/code/page.html' (loading).");
        StringAssert.Contains(loading.Instructions(), "Call capture_web_page");

        ModelOf(page).ReportNavigationCompleted(ModelOf(page).CurrentUrl, "Sample");
        var arrived = await page.AskAsync("And now?", ModelPlays.Answering("It has loaded."));

        StringAssert.Contains(arrived.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(arrived.Instructions(), "page.html' titled \"Sample\".");
    });

    [TestMethod]
    [AgentCovers("context:Html")]
    [CoversNode("web-viewer-ai-context")]
    public void ThePageIsReadyOnceItsAddressIsWorkedOut() => UiTurns.OnUi(async () =>
    {
        // A file that has to be fetched before a browser can open it: inside an archive, or on a location.
        var fetched = new TaskCompletionSource<string>();
        var files = Substitute.For<IVirtualFileSystem>();
        files.MaterializeFileAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ValueTask<string>(fetched.Task));
        var model = new HtmlViewModel(PageSamples.Html().Params["path"], files, Substitute.For<IShellServices>());
        var saidReady = false;
        ((INotifyPropertyChanged)model).PropertyChanged +=
            (_, e) => saidReady |= e.PropertyName == nameof(IPageViewModel.IsContextReady);

        Assert.IsFalse(((IPageViewModel)model).IsContextReady, "there is no address to tell of yet");
        fetched.SetResult(PageSamples.Html().Params["path"]);
        await model.Loaded;

        Assert.IsTrue(((IPageViewModel)model).IsContextReady);
        Assert.IsTrue(saidReady, "whatever waits on the page hears that it is ready");
        StringAssert.Contains(model.GetContext(), "page.html");
    });

    // ── Looking ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Html/capture_web_page")]
    [CoversNode("web-viewer-ai-act-capture-web-page")]
    public void Capture_ShowsTheModelWhatIsOnScreen_AndHowMuchOfThePageThatIs() => OnUi(async page =>
    {
        var live = new TallPage();
        ModelOf(page).Live = live;

        var run = await page.CalledAsync("capture_web_page", seesPictures: true);

        run.AssertCalledOnce("capture_web_page");
        StringAssert.Contains(run.AnswerToStep(0), "covers about 0–33% of the full page");
        CollectionAssert.AreEqual(live.Picture, PicturesShown(run).Single(), "the picture rides the turn after the call");
    });

    [TestMethod]
    [AgentCovers("tool:Html/capture_web_page")]
    [CoversNode("web-viewer-ai-act-capture-web-page")]
    public void Capture_SaysSo_WhereThereIsNothingToPicture() => OnUi(async page =>
    {
        var run = await page.CalledAsync("capture_web_page", seesPictures: true);

        StringAssert.Contains(run.AnswerToStep(0), "Couldn't capture the page image.");
        Assert.AreEqual(0, PicturesShown(run).Count);
    });

    [TestMethod]
    [AgentCovers("tool:Html/scroll_web_page")]
    [CoversNode("web-viewer-ai-act-scroll-web-page")]
    public void Scroll_MovesThePageDownAndUp_AndShowsWhereItCameTo() => OnUi(async page =>
    {
        var live = new TallPage();
        ModelOf(page).Live = live;

        var down = await page.CalledAsync("scroll_web_page", new JsonObject { ["direction"] = "down" }, seesPictures: true);

        down.AssertCalledOnce("scroll_web_page");
        Assert.AreEqual(450, live.Top, "three quarters of the view");
        StringAssert.Contains(down.AnswerToStep(0), "covers about 25–58%");
        CollectionAssert.AreEqual(live.Picture, PicturesShown(down).Single(), "pictured after it moved");

        var up = await page.CalledAsync("scroll_web_page", new JsonObject { ["direction"] = "up" }, seesPictures: true);

        Assert.AreEqual(0, live.Top);
        StringAssert.Contains(up.AnswerToStep(0), "covers about 0–33%");
    });

    // ── Going places, and finding things ──────────────────────────────────────

    /// <summary>A browser that notes what it was asked and answers a search as the real one does: with how many matches, and which.</summary>
    private sealed class NotedPage : ILiveWebPage
    {
        public readonly List<string> Asked = [];

        public HtmlViewModel? Model { get; set; }

        private WebFindBar Bar => Model!.FindBar;

        public void Navigate(Uri address) => Asked.Add("go " + address.AbsoluteUri);
        public void GoBack()    => Asked.Add("back");
        public void GoForward() => Asked.Add("forward");
        public void Reload()    => Asked.Add("reload");

        public Task FindAsync(string term, bool matchCase)
        {
            Asked.Add(matchCase ? $"find {term} (case)" : $"find {term}");
            Bar.Report(3, 1);
            return Task.CompletedTask;
        }

        public void FindNext()
        {
            Asked.Add("next");
            Bar.Report(3, Bar.Active % 3 + 1);
        }

        public void FindPrevious()
        {
            Asked.Add("previous");
            Bar.Report(3, Bar.Active <= 1 ? 3 : Bar.Active - 1);
        }

        public void StopFinding() => Asked.Add("stop finding");
        public void SetZoom(double factor) { }
        public void Print() { }
        public void ProceedPast(Uri address) { }
        public void SetMuted(bool muted) { }

        public Task<byte[]?> CapturePngAsync(double maxEdge, CancellationToken ct) => Task.FromResult<byte[]?>(null);
        public Task<WebScrollInfo?> ReadScrollAsync(CancellationToken ct) => Task.FromResult<WebScrollInfo?>(null);
        public Task ScrollByViewportFractionAsync(double fraction, CancellationToken ct) => Task.CompletedTask;
    }

    private static NotedPage Browsing(OpenedPage page)
    {
        var browser = new NotedPage { Model = ModelOf(page) };
        ModelOf(page).Live = browser;
        return browser;
    }

    [TestMethod]
    [AgentCovers("tool:Html/navigate_web_page")]
    [AgentCovers("action:Web/Web_Address")]
    [CoversNode("web-viewer-ai-act-navigate-web-page")]
    public void Navigate_GoesWhereTheAddressBarGoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Html());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Html());
        var hand  = Browsing(byHand);
        var agent = Browsing(byAgent);

        var bar = ModelOf(byHand).AddressBar;
        bar.BeginEditing();
        bar.Text = "example.com/news";
        bar.Commit();
        var answer = await byAgent.AskedFirstAsync("navigate_web_page", new JsonObject { ["address"] = "example.com/news" }, () => agent.Asked.Count == 0);

        Assert.AreEqual(1, hand.Asked.Count);
        StringAssert.StartsWith(hand.Asked[0], "go https://example.com/news");
        CollectionAssert.AreEqual(hand.Asked, agent.Asked, "the tab goes where the bar takes it");
        Assert.AreEqual(ModelOf(byHand).AddressBar.Text, ModelOf(byAgent).AddressBar.Text);
        StringAssert.Contains(answer, "example.com/news");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var search = await byAgent.CalledAsync("navigate_web_page", new JsonObject { ["address"] = "weather in leeds" });
        Assert.AreEqual(2, agent.Asked.Count, search.AnswerToStep(0));
        Assert.IsFalse(agent.Asked[1].StartsWith("go https://weather", StringComparison.Ordinal), "words are searched for, not taken as a host");

        var nothing = await byAgent.CalledAsync("navigate_web_page", new JsonObject { ["address"] = "   " });
        StringAssert.Contains(nothing.AnswerToStep(0), "Say which address");
        Assert.AreEqual(2, agent.Asked.Count);
    });

    [TestMethod]
    [AgentCovers("tool:Html/web_page_history")]
    [AgentCovers("action:Web/Web_Back")]
    [AgentCovers("action:Web/Web_Forward")]
    [AgentCovers("action:Web/Web_Reload")]
    [AgentCovers("action:Web/Web_CrashedReload")]
    [CoversNode("web-viewer-ai-act-web-page-history")]
    public void History_StepsAndReloadsAsTheToolbarButtonsDo_AndAStoppedPageComesBack() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Html());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Html());
        var hand  = Browsing(byHand);
        var agent = Browsing(byAgent);

        var none = await byAgent.AnsweredAsync("web_page_history", new JsonObject { ["action"] = "back" });
        StringAssert.Contains(none, "no earlier page");
        Assert.AreEqual(0, agent.Asked.Count);

        ModelOf(byHand).CanGoBack = ModelOf(byAgent).CanGoBack = true;
        ModelOf(byHand).CanGoForward = ModelOf(byAgent).CanGoForward = true;

        async Task SameAsync(string button, string action, string asked)
        {
            byHand.Press(button);
            await byAgent.AnsweredAsync("web_page_history", new JsonObject { ["action"] = action });
            Assert.AreEqual(asked, hand.Asked[^1]);
            CollectionAssert.AreEqual(hand.Asked, agent.Asked, $"{action} asks the browser as {button} does");
            Assert.AreEqual(byHand.Context, byAgent.Context);
        }

        await SameAsync("Web_Back", "back", "back");
        await SameAsync("Web_Forward", "forward", "forward");
        await SameAsync("Web_Reload", "reload", "reload");

        ModelOf(byHand).ReportCrash();
        ModelOf(byAgent).ReportCrash();
        await SameAsync("Web_CrashedReload", "reload", "reload");
        Assert.IsFalse(ModelOf(byHand).IsCrashed);
        Assert.IsFalse(ModelOf(byAgent).IsCrashed, "reloading a page that stopped brings it back, as its own button does");
    });

    [TestMethod]
    [AgentCovers("tool:Html/find_in_web_page")]
    [AgentCovers("tool:Html/step_web_page_find")]
    [AgentCovers("action:Web/Web_Find")]
    [AgentCovers("action:Web/Web_FindText")]
    [AgentCovers("action:Web/Web_FindMatchCase")]
    [AgentCovers("action:Web/Web_FindNext")]
    [AgentCovers("action:Web/Web_FindPrevious")]
    [AgentCovers("action:Web/Web_FindClose")]
    [CoversNode("web-viewer-ai-act-find-in-web-page")]
    [CoversNode("web-viewer-ai-act-step-web-page-find")]
    public void Find_UsesTheFindBarTheUserSees_AndSaysWhatItFound() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Html());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Html());
        var hand  = Browsing(byHand);
        var agent = Browsing(byAgent);
        var handBar  = ModelOf(byHand).FindBar;
        var agentBar = ModelOf(byAgent).FindBar;

        byHand.Press("Web_Find");
        byHand.TypeInto("Web_FindText", "needle");
        byHand.Toggle("Web_FindMatchCase");
        var found = await byAgent.AnsweredAsync("find_in_web_page", new JsonObject { ["text"] = "needle", ["match_case"] = true });

        Assert.AreEqual("find needle (case)", hand.Asked[^1]);
        Assert.AreEqual(hand.Asked[^1], agent.Asked[^1], "the browser is asked as the bar asks it");
        Assert.IsTrue(agentBar.IsOpen, "the bar the user sees is open, with the search in it");
        Assert.AreEqual("needle", agentBar.Text);
        Assert.IsTrue(agentBar.MatchCase);
        Assert.AreEqual(handBar.Count, agentBar.Count);
        StringAssert.Contains(found, "found 3 time(s)");
        StringAssert.Contains(found, "match 1 is chosen");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        async Task SameAsync(string button, string direction, string asked)
        {
            byHand.Press(button);
            var answer = await byAgent.AnsweredAsync("step_web_page_find", new JsonObject { ["direction"] = direction });
            Assert.AreEqual(asked, hand.Asked[^1]);
            Assert.AreEqual(asked, agent.Asked[^1]);
            Assert.AreEqual(handBar.Active, agentBar.Active, $"{direction} chooses the match {button} does");
            Assert.AreEqual(handBar.Count, agentBar.Count);
            StringAssert.Contains(answer, $"match {agentBar.Active} is chosen");
        }

        await SameAsync("Web_FindNext", "next", "next");
        Assert.AreEqual(2, agentBar.Active);
        await SameAsync("Web_FindPrevious", "previous", "previous");
        Assert.AreEqual(1, agentBar.Active);

        byHand.Press("Web_FindClose");
        await byAgent.AnsweredAsync("step_web_page_find", new JsonObject { ["direction"] = "close" });
        Assert.IsFalse(handBar.IsOpen);
        Assert.AreEqual(handBar.IsOpen, agentBar.IsOpen);
        Assert.AreEqual(handBar.Matches, agentBar.Matches);
        Assert.AreEqual("stop finding", agent.Asked[^1]);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var nothing = await byAgent.CalledAsync("step_web_page_find", new JsonObject { ["direction"] = "next" });
        StringAssert.Contains(nothing.AnswerToStep(0), "nothing found to step through");

        var cleared = await byAgent.AnsweredAsync("find_in_web_page", new JsonObject { ["text"] = "" });
        StringAssert.Contains(cleared, "cleared");
    });

    [TestMethod]
    [AgentCovers("tool:Html/pin_web_page")]
    [AgentCovers("action:Web/Web_Pin")]
    [CoversNode("web-viewer-ai-act-pin-web-page")]
    public void Pin_PutsThePageOnTheRibbonAsTheStarDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (handRuntime, handWindow)   = AgentTest.Windowed();
        var (agentRuntime, agentWindow) = AgentTest.Windowed();
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Html(), handRuntime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Html(), agentRuntime);

        var file = await byAgent.CalledAsync("pin_web_page");
        StringAssert.Contains(file.AnswerToStep(0), "Only a web page can be pinned");
        Assert.AreEqual(0, agentWindow.Pins.Count);

        ModelOf(byHand).ReportNavigationStarting("https://www.bbc.co.uk/news");
        ModelOf(byAgent).ReportNavigationStarting("https://www.bbc.co.uk/news");
        byHand.Press("Web_Pin");
        var answer = await byAgent.AskedFirstAsync("pin_web_page", null, () => agentWindow.Pins.Count == 0);

        Assert.AreEqual(1, handWindow.Pins.Count);
        Assert.AreEqual(1, agentWindow.Pins.Count);
        Assert.AreEqual(handWindow.Pins[0].Payload.Read(DragKinds.Link), agentWindow.Pins[0].Payload.Read(DragKinds.Link));
        Assert.AreEqual("https://www.bbc.co.uk/news", agentWindow.Pins[0].Payload.Read(DragKinds.Link));
        StringAssert.Contains(answer, "Pinned");
    });

    // ── The workspace's downloads ─────────────────────────────────────────────

    private sealed class Coming(string name, long total) : IWebDownloadRequest, IWebDownloadTransfer
    {
        public Uri Source { get; } = new("https://files.example/" + name);
        public string SuggestedName => name;
        public long? TotalBytes => total;
        public long Received { get; private set; }
        public long? Total => total;
        public WebDownloadState State { get; private set; } = WebDownloadState.Running;
        public event Action? Changed;

        public IWebDownloadTransfer SaveTo(string path) => this;
        public void Decline() { }

        public void End(WebDownloadState state)
        {
            Received = state == WebDownloadState.Done ? total : Received;
            State    = state;
            Changed?.Invoke();
        }

        public void Cancel() => End(WebDownloadState.Cancelled);
    }

    private static async Task<(WebDownload Download, Coming Transfer)> DownloadingAsync(OpenedPage page, string name)
    {
        var downloads = ModelOf(page).Downloads;
        Assert.IsNotNull(downloads, "a Web tab opened in the shell joins the workspace's downloads");
        var transfer = new Coming(name, 2048);
        await downloads.StartAsync(transfer);
        return (downloads.Items[0], transfer);
    }

    [TestMethod]
    [AgentCovers("tool:Html/list_web_downloads")]
    [CoversNode("web-viewer-ai-act-list-web-downloads")]
    public void ListDownloads_SaysWhatTheFlyoutListsAndHowEachStands() => OnUi(async page =>
    {
        var none = await page.AnsweredAsync("list_web_downloads");
        StringAssert.Contains(none, "Nothing has been downloaded");

        var name = $"agent-{Guid.NewGuid():N}.zip";
        var (download, transfer) = await DownloadingAsync(page, name);
        var running = await page.AnsweredAsync("list_web_downloads");
        StringAssert.Contains(running, name);
        StringAssert.Contains(running, "Running");
        StringAssert.Contains(running, download.Path);
        StringAssert.Contains(running, "https://files.example/" + name);

        transfer.End(WebDownloadState.Done);
        StringAssert.Contains(await page.AnsweredAsync("list_web_downloads"), "Done");
    });

    [TestMethod]
    [AgentCovers("tool:Html/cancel_web_download")]
    [AgentCovers("action:Web/Web_DownloadCancel")]
    [CoversNode("web-viewer-ai-act-cancel-web-download")]
    public void CancelDownload_StopsItAsTheButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Html());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Html());
        var name = $"agent-{Guid.NewGuid():N}.zip";
        var (handDownload, handTransfer)   = await DownloadingAsync(byHand, name);
        var (agentDownload, agentTransfer) = await DownloadingAsync(byAgent, name);

        handDownload.CancelCommand.Execute(null);
        var answer = await byAgent.AskedFirstAsync("cancel_web_download", new JsonObject { ["file_name"] = agentDownload.FileName },
                                                   () => agentTransfer.State == WebDownloadState.Running);

        Assert.AreEqual(WebDownloadState.Cancelled, handTransfer.State);
        Assert.AreEqual(handTransfer.State, agentTransfer.State);
        Assert.AreEqual(handDownload.State, agentDownload.State);
        Assert.AreEqual(handDownload.Status, agentDownload.Status);
        StringAssert.Contains(answer, "cancelled");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var again = await byAgent.CalledAsync("cancel_web_download", new JsonObject { ["file_name"] = agentDownload.FileName });
        StringAssert.Contains(again.AnswerToStep(0), "is not coming in");
        var unknown = await byAgent.CalledAsync("cancel_web_download", new JsonObject { ["file_name"] = "nothing.zip" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No download is named");
    });

    [TestMethod]
    [AgentCovers("tool:Html/open_web_download")]
    [AgentCovers("tool:Html/show_web_download_in_folder")]
    [AgentCovers("action:Web/Web_DownloadOpen")]
    [AgentCovers("action:Web/Web_DownloadFolder")]
    [CoversNode("web-viewer-ai-act-open-web-download")]
    [CoversNode("web-viewer-ai-act-show-web-download-in-folder")]
    public void OpenAndShowInFolder_HandThePathToTheShellAsTheButtonsDo() => UiTurns.OnUi(async () =>
    {
        var (handRuntime, handWindow)   = AgentTest.Windowed();
        var (agentRuntime, agentWindow) = AgentTest.Windowed();
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Html(), handRuntime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Html(), agentRuntime);
        var name = $"agent-{Guid.NewGuid():N}.zip";
        var (handDownload, handTransfer)   = await DownloadingAsync(byHand, name);
        var (agentDownload, agentTransfer) = await DownloadingAsync(byAgent, name);
        var args = new JsonObject { ["file_name"] = agentDownload.FileName };

        var early = await byAgent.CalledAsync("open_web_download", (JsonObject)args.DeepClone());
        StringAssert.Contains(early.AnswerToStep(0), "has not finished");

        handTransfer.End(WebDownloadState.Done);
        agentTransfer.End(WebDownloadState.Done);
        var before = agentWindow.Tabs.Count;
        handDownload.OpenCommand.Execute(null);
        var opened = await byAgent.AskedFirstAsync("open_web_download", (JsonObject)args.DeepClone(), () => agentWindow.Tabs.Count == before);
        StringAssert.Contains(opened, "is opened");
        Assert.AreEqual(handWindow.Tabs.Count, agentWindow.Tabs.Count, "the shell is handed the file as the button hands it");

        handDownload.ShowInFolderCommand.Execute(null);
        var shown = await byAgent.AnsweredAsync("show_web_download_in_folder", (JsonObject)args.DeepClone());
        StringAssert.Contains(shown, "folder");
        byHand.Settle();
        byAgent.Settle();
        await byAgent.SettleUntilAsync(() => agentWindow.Tabs.Count == handWindow.Tabs.Count, $"the folder is opened (hand {handWindow.Tabs.Count})");
        Assert.AreEqual(handWindow.Tabs.Count, agentWindow.Tabs.Count, "and the folder as the button hands it");
    });
}
