using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Email.ViewModels;
using Nexaflow.Features.Email.Views;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Email page as the Avalonia shell draws it, on the shell's own application and themes: every control its journey and help page
/// name carries its AutomationId, each body view is drawn on a surface of its own with its button in the accent, a form the message
/// lacks offers no button, a field it lacks is not shown, a search marks what it found in the body on screen and follows the reader to
/// another view, washes the header row and frames the attachment tile it matched, the zoom sizes the body, and closing the page lets go
/// of the message.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("email-ui")]
public class EmailViewTests
{
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        shell.HandleObject(Arg.Any<string>()).Returns(true);
        return shell;
    }

    private static async Task<EmailViewModel> Page(string sample, IShellServices? shell = null)
    {
        var page = new EmailViewModel(TestSampleData.Path("email", sample), shell ?? Shell(), VirtualFileSystem.Instance);
        await page.Loaded;
        return page;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>
    /// Turns the dispatcher until <paramref name="done"/> holds — so many turns of it, not so much time — for what lands a few frames on, as the
    /// expander's content does once it has opened.
    /// </summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 50 && !done(); turn++)
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static Task<SearchOutcome> Search(EmailViewModel page, string term) =>
        page.SearchAsync(new SearchRequest(term), display: true, CancellationToken.None);

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(EmailView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(EmailViewModel));

    [TestMethod]
    public void TheView_CarriesTheIdsItsJourneyAndHelpPageName() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("simple.eml");
        var view = new EmailView(page);
        var window = Show(view);

        CollectionAssert.IsSubsetOf(new[]
        {
            "EmailView", "Email_AllHeaders", "Email_Rendered", "Email_PlainText", "Email_HtmlSource", "Email_OpenInBrowser",
            "Email_RenderedBody", "Email_AttachmentTile", "Email_ZoomLabel",
        }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Email_HeaderRow"), "the raw headers start folded away");

        page.HeadersExpanded = true;
        await Until(window, () => Ids(view).Contains("Email_HeaderRow"), "and are listed once the expander opens");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-body-modes")]
    public void EachBodyView_IsDrawnOnASurfaceOfItsOwn_AndItsButtonTakesTheAccent() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("simple.eml");
        var view = new EmailView(page);
        var window = Show(view);

        foreach (var (show, body, button) in new (Action Show, string Body, string Button)[]
                 {
                     (() => page.ShowPlainTextCommand.Execute(null),  "Email_PlainTextBody",  "Email_PlainText"),
                     (() => page.ShowHtmlSourceCommand.Execute(null), "Email_HtmlSourceBody", "Email_HtmlSource"),
                     (() => page.ShowRenderedCommand.Execute(null),   "Email_RenderedBody",   "Email_Rendered"),
                 })
        {
            show();
            Settle(window);

            var shown = view.GetVisualDescendants().OfType<NexaTextSurface>().Where(s => s.IsEffectivelyVisible)
                .Select(AutomationProperties.GetAutomationId).ToArray();
            CollectionAssert.AreEqual(new[] { body }, shown, $"{button} shows its own surface and only that");

            var accented = new[] { "Email_Rendered", "Email_PlainText", "Email_HtmlSource" }
                .Where(id => Named<Button>(view, id).Classes.Contains("shown")).ToArray();
            CollectionAssert.AreEqual(new[] { button }, accented, "the view on screen is the one in the accent");
        }

        Assert.AreEqual("html", Named<NexaTextSurface>(view, "Email_HtmlSourceBody").WrittenIn);
        Assert.IsNotNull(ContentLanguages.For("html"), "the HTML source is coloured by a language the surface knows");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-body-modes")]
    public void AMessageWithNoHtml_OffersNeitherItsSourceNorTheBrowser() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("forwarded.eml");
        var view = new EmailView(page);
        var window = Show(view);

        var ids = Ids(view);
        Assert.IsTrue(ids.Contains("Email_PlainText"), "it has a text part");
        Assert.IsFalse(ids.Contains("Email_HtmlSource"), "and no HTML, so no source to show");
        Assert.IsFalse(ids.Contains("Email_OpenInBrowser"), "nor anything for a browser to lay out");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-envelope")]
    public void AFieldTheMessageLacks_IsNotShown_AndTheOnesItHasCanBeSelected() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("simple.eml");
        var view = new EmailView(page);
        var window = Show(view);

        TextBlock Caption(string key) => view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == Str.Get(key));
        Assert.IsTrue(Caption("Email.Header.From").IsEffectivelyVisible);
        Assert.IsFalse(Caption("Email.Header.Cc").IsEffectivelyVisible, "simple.eml has no Cc, so its row is dropped, not left blank");

        var from = view.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.Text == page.From);
        Assert.IsTrue(from.IsEffectivelyVisible, "the sender's address is shown as text that can be selected and copied");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-find")]
    public void ASearch_MarksTheBodyOnScreen_AndFollowsTheReaderToAnotherView() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("simple.eml");
        var view = new EmailView(page);
        var window = Show(view);
        var plain = Named<NexaTextSurface>(view, "Email_PlainTextBody");
        var rendered = Named<NexaTextSurface>(view, "Email_RenderedBody");

        page.ShowPlainTextCommand.Execute(null);
        Settle(window);
        await Search(page, "quarterly");
        Settle(window);
        Assert.AreEqual(1, plain.Found.Count, "the plain text marks its one match");
        Assert.AreEqual(1, page.SearchMatchCount);

        page.ShowRenderedCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(1, rendered.Found.Count, "switching view carries the search over to what is now shown");
        Assert.AreEqual(1, page.SearchMatchCount, "so the chip still counts what the reader sees");
        Assert.IsTrue(page.IsSearchActive);

        page.ClearSearchCommand.Execute(null);
        Settle(window);
        Assert.IsFalse(page.IsSearchActive);

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-raw-headers")]
    public void AHeaderASearchMatched_WashesItsRow() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("simple.eml");
        var view = new EmailView(page);
        var window = Show(view);

        page.HeadersExpanded = true;
        await Until(window, () => Ids(view).Contains("Email_HeaderRow"), "the expander opens onto its rows");
        await Search(page, "simple-001");
        Settle(window);

        var rows = view.GetVisualDescendants().OfType<Border>().Where(b => AutomationProperties.GetAutomationId(b) == "Email_HeaderRow").ToList();
        Assert.IsTrue(rows.Count > 1);
        Assert.AreEqual(1, rows.Count(row => row.Classes.Contains("found")), "only the Message-ID row matched");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-attachment-strip")]
    public void ATileASearchMatched_IsFramed_AndPressingOneOpensItsAttachment() => HeadlessShell.RunAsync(async () =>
    {
        var shell = Shell();
        var page = await Page("simple.eml", shell);
        var view = new EmailView(page);
        var window = Show(view);
        var tile = Named<Button>(view, "Email_AttachmentTile");

        Assert.AreEqual("notes.txt", AutomationProperties.GetName(tile), "the tile reads as its attachment's name");
        await Search(page, "revenue");
        Settle(window);
        Assert.IsTrue(tile.Classes.Contains("found"), "the word is inside notes.txt, so its tile is framed");

        // What a press runs: the command the tile is bound to, with the attachment it stands for.
        Assert.IsTrue(tile.Command!.CanExecute(tile.CommandParameter));
        tile.Command.Execute(tile.CommandParameter);
        shell.Received().HandleObject(Arg.Is<string>(path => path.EndsWith("notes.txt", StringComparison.OrdinalIgnoreCase)));

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-body")]
    public void TheZoom_SizesEveryFormOfTheBody() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("simple.eml");
        var view = new EmailView(page);
        var window = Show(view);

        page.Zoom.ZoomInCommand.Execute(null);
        Settle(window);

        foreach (var body in view.GetVisualDescendants().OfType<NexaTextSurface>())
            Assert.AreEqual(page.Zoom.FontSize, body.BaseFontSize, $"{AutomationProperties.GetAutomationId(body)} follows the zoom");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("email-body")]
    public void ClosingThePage_LetsGoOfTheMessage() => HeadlessShell.RunAsync(async () =>
    {
        var page = await Page("inline-image.eml");
        Assert.IsNotNull(page.MarkdownPictures, "the body's picture was written out to be shown");

        var view = new EmailView(page);
        var window = Show(view);
        view.Dispose();
        window.Close();

        var read = page.GetClientTools().Single(tool => tool.Name == "read_email");
        var result = await read.InvokeAsync(new System.Text.Json.Nodes.JsonObject(), CancellationToken.None);
        Assert.IsTrue(result.IsError, "a closed page holds no message to read");
    });
}
