using System.Text.Json.Nodes;

using Nexaflow.Features.Images.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the picture viewer, over the first three pictures of the <c>images</c> sample set: what the model is told of the set and
/// the picture on screen, that each tool does what it says to the page, and that stepping leaves the viewer as its buttons do.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-ai-act")]
public class ImagesAgentTests
{
    private static readonly string[] Files = PageSamples.Images().Params["paths"].Split('|').Select(Path.GetFileName).ToArray()!;

    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Images(), async page =>
    {
        await page.SettleUntilAsync(() => page.Context.Contains("px"), "the first picture is read, so its size is known");
        await body(page);
    });

    private static ImageViewModel ModelOf(OpenedPage page) => (ImageViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:Images")]
    [CoversNode("images-ai-context")]
    public void TheModelIsToldWhichPictureIsUp_WhereItIsInTheSet_AndHowBigItIs() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A picture."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, $"'{Files[0]}' (1 of 3)");
        StringAssert.Contains(told, "carousel");
        StringAssert.Contains(told, "px");
        Assert.IsFalse(told.Contains("It has edits"), "a picture nobody has touched does not say it was");
    });

    [TestMethod]
    [AgentCovers("tool:Images/get_image_info")]
    [CoversNode("images-ai-act-get-image-info")]
    public void GetImageInfo_TellsTheModelWhatThePictureIs_AndWhereItIsInTheSet() => OnUi(async page =>
    {
        var run = await page.CalledAsync("get_image_info");

        run.AssertCalledOnce("get_image_info");
        StringAssert.Contains(run.AnswerToStep(0), Files[0]);
        StringAssert.Contains(run.AnswerToStep(0), "Position: 1 of 3");
        Assert.AreEqual(0, ModelOf(page).CurrentIndex, "asking moves nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Images/capture_image")]
    [CoversNode("images-ai-act-capture-image")]
    public void CaptureImage_ShowsTheModelThePictureOnScreen_WhereTheModelSeesPictures() => OnUi(async page =>
    {
        var run = await page.CalledAsync("capture_image", seesPictures: true);

        run.AssertCalledOnce("capture_image");
        var attached = run.Model.Conversations[1].SelectMany(message => message.Attachments ?? []).ToList();
        Assert.AreEqual(1, attached.Count, "the picture rides the turn after the call");
        CollectionAssert.AreEqual(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, attached[0].Bytes.Take(4).ToArray(), "a PNG, signature and all");
    });

    [TestMethod]
    [AgentCovers("tool:Images/next_image")]
    [AgentCovers("tool:Images/previous_image")]
    [CoversNode("images-ai-act-next-image")]
    [CoversNode("images-ai-act-previous-image")]
    public void NextAndPreviousImage_MoveTheViewer_StopAtTheEnds_AndTellTheModelWhereItIs() => OnUi(async page =>
    {
        var stayed = await page.CalledAsync("previous_image");
        StringAssert.Contains(stayed.AnswerToStep(0), "Already at the first image (1 of 3)");

        var next = await page.CalledAsync("next_image");
        next.AssertCalledOnce("next_image");
        StringAssert.Contains(next.AnswerToStep(0), $"Now showing '{Files[1]}' (2 of 3)");
        Assert.AreEqual(1, ModelOf(page).CurrentIndex);
        StringAssert.Contains(page.Context, $"'{Files[1]}' (2 of 3)", "what the user sees is what the model is told");

        var back = await page.CalledAsync("previous_image");
        back.AssertCalledOnce("previous_image");
        Assert.AreEqual(0, ModelOf(page).CurrentIndex);
    });

    [TestMethod]
    [AgentCovers("tool:Images/read_page")]
    [CoversNode("images-ai-act-read-page")]
    public void ReadPage_SaysSoHonestly_WhereThisMachineCannotReadPages() => OnUi(async page =>
    {
        var run = await page.CalledAsync("read_page");

        run.AssertCalledOnce("read_page");
        StringAssert.Contains(run.AnswerToStep(0), "Page reading cannot run on this machine");
        Assert.AreEqual(0, ModelOf(page).CurrentIndex, "and nothing on the page changes");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_Next")]
    [AgentCovers("action:Images/Image_Previous")]
    [CoversNode("images-ai-act-next-image")]
    public void Stepping_LeavesTheViewerAsItsButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Images());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Images());
        await byHand.SettleUntilAsync(() => byHand.Context.Contains("px") && byAgent.Context.Contains("px"), "both pictures are read");

        byHand.Press("Image_Next");
        await byAgent.CalledAsync("next_image");
        Assert.AreEqual(1, ModelOf(byHand).CurrentIndex);
        Assert.AreEqual(ModelOf(byHand).CurrentIndex, ModelOf(byAgent).CurrentIndex);

        byHand.Press("Image_Previous");
        await byAgent.CalledAsync("previous_image");
        Assert.AreEqual(0, ModelOf(byHand).CurrentIndex);
        Assert.AreEqual(ModelOf(byHand).CurrentIndex, ModelOf(byAgent).CurrentIndex);
        await byHand.SettleUntilAsync(() => byHand.Context == byAgent.Context, "and so is what the model is told of it");
    });
}
