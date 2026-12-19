using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// The address bar's behaviour: the page's address until it is typed in; typed in, where Enter goes — the address the text reads as,
/// or a search — offered first, then the visited pages it matches, never the same page twice; Up and Down choose, Enter goes to the
/// one chosen, Escape puts the page's address back, and the page moving on while it is typed in leaves the text alone. A page offered
/// can be taken out of the history, or the whole history cleared.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-address-bar")]
public class WebAddressBarTests
{
    private string _folder = null!;
    private WebHistory _history = null!;
    private readonly List<Uri> _went = [];

    [TestInitialize]
    public async Task Setup()
    {
        _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-webbar-" + Guid.NewGuid().ToString("N"))).FullName;
        var local = Substitute.For<IWorkspaceLocalData>();
        local.FolderFor(Arg.Any<string>()).Returns(call => Path.Combine(_folder, call.Arg<string>()));
        _history = new WebHistory(local, new WebConfig());
        await _history.RecordVisitAsync(new Uri("https://news.example.com/"), "Morning news");
        await _history.RecordVisitAsync(new Uri("https://news.example.com/sport"), "Sport");
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    private WebAddressBar Bar(string page = "https://start.example/")
    {
        var bar = new WebAddressBar(new WebConfig(), _history, _went.Add);
        bar.Show(page);
        return bar;
    }

    private static async Task Typed(WebAddressBar bar, string text, int offered)
    {
        bar.BeginEditing();
        bar.Text = text;
        for (var tries = 0; tries < 200 && bar.Suggestions.Count != offered; tries++) await Task.Delay(10);
        Assert.AreEqual(offered, bar.Suggestions.Count, $"what '{text}' offers");
    }

    [TestMethod]
    public async Task Words_OfferASearchFirst_ThenThePagesVisitedTheyMatch()
    {
        var bar = Bar();
        await Typed(bar, "news", offered: 3);

        Assert.IsTrue(bar.Suggestions[0].IsSearch);
        Assert.AreEqual("https://www.google.com/search?q=news", bar.Suggestions[0].Address.AbsoluteUri);
        CollectionAssert.AreEquivalent(new[] { "Morning news", "Sport" }, bar.Suggestions.Skip(1).Select(s => s.Heading).ToArray());
        Assert.IsTrue(bar.Suggestions.Skip(1).All(s => s.IsVisited));
        Assert.AreSame(bar.Suggestions[0], bar.Selected, "Enter goes where the text reads, until another is chosen");
        Assert.IsTrue(bar.IsOffering);
        Assert.IsTrue(bar.OffersVisited, "so clearing the history is offered too");
    }

    [TestMethod]
    public async Task AnAddress_IsOfferedFirst_AndAVisitedPageAtTheSameAddressIsNotOfferedAgain()
    {
        var bar = Bar();
        await Typed(bar, "news.example.com", offered: 2);

        Assert.IsTrue(bar.Suggestions[0].IsAddress);
        Assert.AreEqual("https://news.example.com/", bar.Suggestions[0].Address.AbsoluteUri);
        Assert.AreEqual("Sport", bar.Suggestions[1].Heading, "the front page is the address itself");
    }

    [TestMethod]
    public async Task Enter_GoesToTheOneChosen_WhichDownAndUpMoveThroughAndStopAtTheEnds()
    {
        var bar = Bar();
        await Typed(bar, "news.example.com", offered: 2);

        bar.MoveSelection(-1);
        Assert.AreSame(bar.Suggestions[0], bar.Selected, "Up at the first stays there");
        bar.MoveSelection(1);
        bar.MoveSelection(1);
        Assert.AreSame(bar.Suggestions[1], bar.Selected, "Down at the last stays there");

        bar.Commit();

        Assert.AreEqual("https://news.example.com/sport", _went.Single().AbsoluteUri);
        Assert.IsFalse(bar.IsEditing);
        Assert.IsFalse(bar.IsOffering);
        Assert.AreEqual("https://news.example.com/sport", bar.Text, "the bar shows where it went");
    }

    [TestMethod]
    public async Task Escape_PutsThePagesAddressBack_WhichThePageMovingOnWhileTypingDidNotOverwrite()
    {
        var bar = Bar("https://first.example/");
        await Typed(bar, "half typed", offered: 1);

        bar.Show("https://second.example/");
        Assert.AreEqual("half typed", bar.Text, "the page moving on leaves what is being typed alone");

        bar.Cancel();

        Assert.AreEqual("https://second.example/", bar.Text, "the page's address as it now is");
        Assert.IsFalse(bar.IsOffering);
        Assert.AreEqual(0, _went.Count, "Escape goes nowhere");
    }

    [TestMethod]
    public void NothingTyped_GoesNowhere_AndOffersNothing()
    {
        var bar = Bar();
        bar.BeginEditing();
        bar.Text = "   ";

        bar.Commit();

        Assert.AreEqual(0, _went.Count);
        Assert.IsFalse(bar.IsOffering);
    }

    [TestMethod]
    public async Task TypingOn_KeepsTheListOpen_RatherThanClosingAndOpeningItAtEachKey()
    {
        var bar = Bar();
        bar.BeginEditing();
        await Typed(bar, "news", offered: 3);
        var offering = new List<bool>();
        bar.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WebAddressBar.IsOffering)) offering.Add(bar.IsOffering); };

        bar.Text = "news.";
        bar.Text = "news.e";

        Assert.IsTrue(offering.Count > 0, "the list follows the text");
        Assert.IsTrue(offering.All(open => open), "never said to be closed between keystrokes, so its popup is not built again for each");
    }

    [TestMethod]
    public async Task APageOffered_CanBeTakenOutOfTheHistory_AndTheWholeHistoryCleared()
    {
        var bar = Bar();
        await Typed(bar, "news", offered: 3);

        var sport = bar.Suggestions.Single(s => s.Heading == "Sport");
        bar.Selected = sport;
        bar.RemoveSuggestion(sport);

        Assert.IsFalse(bar.Suggestions.Contains(sport));
        Assert.IsNotNull(bar.Selected, "another is chosen in its place");
        Assert.IsFalse((await _history.SuggestAsync("sport", 8)).Any(), "taken out of the history, not only the list");

        await bar.ClearHistoryCommand.ExecuteAsync(null);

        Assert.IsFalse(bar.OffersVisited);
        Assert.IsTrue(bar.Suggestions.Single().IsSearch, "where the text goes is still offered");
        Assert.AreEqual(0, (await _history.SuggestAsync("news", 8)).Count);
    }
}
