using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Conversion;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using static Nexaflow.Tests.Core.Unit.UiTurns;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// How a page reaches what converts its content: the one page-text service the conversion feature serves the others, handed to any
/// feature that asks; the conversions every feature registers, found by the kind of content a page offers, and only those this
/// machine can run; and the models a conversion runs on offered as one — what they cost, fetched together, saying once they are here.
/// </summary>
[TestClass]
[CoversNode("conversion")]
public class ConversionWiringTests
{
    /// <summary>A feature asking for what another serves, as a page registration does.</summary>
    public sealed class Asking(IContentConversions conversions, IPageTexts? texts = null)
    {
        public IContentConversions Conversions { get; } = conversions;
        public IPageTexts? Texts { get; } = texts;
    }

    [TestMethod]
    public void WhatAFeatureServesTheOthers_IsHandedToThem_AndConversionsAreFoundByTheContentAPageOffers()
    {
        var runtime = TestRuntimes.FactoryWith(null, _ => { }).CreateUnstarted(TestRuntimes.Saved(new Workspace()));

        var asking = (Asking)TestRuntimes.Features.Injector.Instantiate(typeof(Asking), runtime);

        Assert.IsInstanceOfType<PageTexts>(asking.Texts, "the conversion feature's page texts, the one feature that serves them");
        Assert.IsTrue(TestRuntimes.Features.GetContentConversions(runtime).Any(conversion => conversion is PagesToMarkdown && conversion.To == "markdown"),
                      "the conversion feature's pages to Markdown is registered");
        Assert.AreEqual(0, asking.Conversions.For(typeof(PagePictures)).Count, "page reading is not here: nothing offers to convert pages");
    }

    private static IToolModels Models(ToolModelsState state, long bytes)
    {
        var models = Substitute.For<IToolModels>();
        models.State.Returns(state);
        models.DownloadBytes.Returns(bytes);
        models.DownloadFailure.Returns((string?)null);
        return models;
    }

    [TestMethod]
    public void ModelsOfferedAsOne_SayWhatTheyCost_AreFetchedTogether_AndSayOnceThatTheyAreHere() => OnUi(async () =>
    {
        var missing = Models(ToolModelsState.NotDownloaded, 3000);
        var here = Models(ToolModelsState.Ready, 0);
        using var offer = new ModelsOffer([missing, here], TestRuntimes.CurrentUi());
        int ready = 0;
        offer.Ready += (_, _) => ready++;

        Assert.IsTrue(offer.CanRun);
        Assert.IsFalse(offer.IsReady);
        Assert.IsTrue(offer.CanDownload);
        Assert.AreEqual(3000, offer.MissingBytes, "what the rest still costs");

        offer.Download();
        missing.Received(1).Download();
        here.DidNotReceive().Download();

        missing.State.Returns(ToolModelsState.Ready);
        missing.Changed += Raise.Event();
        await Until(() => ready == 1);
        Assert.IsTrue(offer.IsReady);

        missing.Changed += Raise.Event();
        await Task.Delay(100);
        Assert.AreEqual(1, ready, "it says so once");
    });

    [TestMethod]
    public void ModelsThisMachineCannotRun_AreNotOffered()
    {
        using var offer = new ModelsOffer([Models(ToolModelsState.Unavailable, 3000)], TestRuntimes.CurrentUi());

        Assert.IsFalse(offer.CanRun);
        Assert.IsFalse(offer.CanDownload);
    }
}
