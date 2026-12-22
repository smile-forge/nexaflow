using Nexaflow.Assistant;
using Nexaflow.Session.Services;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Core.Unit.Requests;

/// <summary>What is sent while the bar answers: kept until the run takes it up, and then part of what the answer is to.</summary>
[TestClass]
[CoversNode("aibar-queue")]
public class BarReplyQueueTests
{
    private static BarReply Answering(string request)
    {
        var ui = Substitute.For<IUiThread>();
        ui.IsCurrent.Returns(true);
        var reply = new BarReply(ui, Substitute.For<IBarReplyHost>());
        reply.BeginResponse(request);
        return reply;
    }

    [TestMethod]
    public void WordsTakenUp_ArePartOfWhatWasAnswered_AndAreTakenOnce()
    {
        var reply = Answering("count the files");
        reply.Enqueue("only the markdown ones");

        CollectionAssert.AreEqual(new[] { "only the markdown ones" }, reply.TakeInterjections().ToArray());
        Assert.AreEqual(0, reply.TakeInterjections().Count);
        reply.ShowFinal("One.");

        Assert.AreEqual(("count the files\nonly the markdown ones", "One."), reply.Conversation.Exchanges.Single());
    }

    [TestMethod]
    public void WordsNeverTakenUp_AreLeftToRunAfter_AndAreNoPartOfTheAnswer()
    {
        var reply = Answering("count the files");
        reply.Enqueue("and the folders");
        reply.Enqueue("  ");
        reply.ShowFinal("Two.");

        CollectionAssert.AreEqual(new[] { "and the folders" }, reply.DrainQueue().ToArray());
        Assert.AreEqual("count the files", reply.Conversation.Exchanges.Single().Request);
    }
}
