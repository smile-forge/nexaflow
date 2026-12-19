using System.ComponentModel;
using System.Text.Json.Nodes;

using NSubstitute;

using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.IO.Common;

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
}
