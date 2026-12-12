using System.Text.Json.Nodes;

using Nexaflow.Features.Dicom.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the DICOM viewer, on <c>dicom/cine.dcm</c> (three frames) of the shared samples: what the model is told of the scan —
/// never who the patient is — that each tool does what it says to the page, and that stepping a frame leaves the viewer as its
/// buttons do.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("dicom-ai-act")]
public class DicomAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Dicom(), async page =>
    {
        await page.SettleUntilAsync(() => ModelOf(page).CurrentBitmap is not null, "the first frame is drawn");
        await body(page);
    });

    private static DicomViewModel ModelOf(OpenedPage page) => (DicomViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:Dicom")]
    [CoversNode("dicom-ai-context")]
    public void TheModelIsToldWhatTheScanIsAndWhichFrameIsUp_AndNeverWhoThePatientIs() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A scan."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "'cine.dcm'");
                StringAssert.Contains(told, "3 frames (frame 1)");
        Assert.IsFalse(told.Contains("Doe") || told.Contains("John") || told.Contains("TEST001"), "the patient is not named to the model");
        Assert.AreEqual(ContextSecurityRisk.Medium, page.ViewModel.GetContextSecurityRisk(), "and the page is held to be as sensitive as a scan is");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_list_contents")]
    [CoversNode("dicom-ai-act-list-contents")]
    public void ListContents_GivesTheModelTheSeries_WithTheImagesItCanShow() => OnUi(async page =>
    {
        var run = await page.CalledAsync("dicom_list_contents");

        run.AssertCalledOnce("dicom_list_contents");
        StringAssert.Contains(run.AnswerToStep(0), "Series");
        StringAssert.Contains(run.AnswerToStep(0), "images 1-");
        Assert.IsFalse(run.AnswerToStep(0).Contains("Doe"), "the patient is not named");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_view_image")]
    [CoversNode("dicom-ai-act-view-image")]
    public void ViewImage_ShowsTheImage_AndRefusesOneTheStudyLacks() => OnUi(async page =>
    {
        var shown = await page.CalledAsync("dicom_view_image", new JsonObject { ["index"] = 1 });
        shown.AssertCalledOnce("dicom_view_image");
        StringAssert.Contains(shown.AnswerToStep(0), "OT image, 4×4px, 3 frame(s)", "the image now on screen");

        var beyond = await page.CalledAsync("dicom_view_image", new JsonObject { ["index"] = 99 });
        StringAssert.Contains(beyond.AnswerToStep(0), "index must be between 1 and");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_get_current_image_info")]
    [CoversNode("dicom-ai-act-current-info")]
    public void CurrentImageInfo_TellsTheModelWhatIsOnScreen() => OnUi(async page =>
    {
        var run = await page.CalledAsync("dicom_get_current_image_info");

        run.AssertCalledOnce("dicom_get_current_image_info");
        StringAssert.Contains(run.AnswerToStep(0), "3 frame(s), showing frame 1");
        Assert.IsFalse(run.AnswerToStep(0).Contains("Doe"), "the patient is not named");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_read_tags")]
    [CoversNode("dicom-ai-act-read-tags")]
    public void ReadTags_GivesTheModelTheTagsOfTheImage_WithThePatientMasked() => OnUi(async page =>
    {
        Assert.IsFalse(ModelOf(page).HidePatientInfo, "the viewer's own switch is off, so the user sees the patient");

        var run = await page.CalledAsync("dicom_read_tags");

        run.AssertCalledOnce("dicom_read_tags");
        StringAssert.Contains(run.AnswerToStep(0), "Modality");
        Assert.IsFalse(run.AnswerToStep(0).Contains("Doe"), "whatever the switch says, the model is not told the patient's name");
        Assert.IsFalse(run.AnswerToStep(0).Contains("TEST001"), "or the patient's number");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_capture_image")]
    [CoversNode("dicom-ai-act-capture")]
    public void Capture_ShowsTheModelTheFrameOnScreen_WhereTheModelSeesPictures() => OnUi(async page =>
    {
        var run = await page.CalledAsync("dicom_capture_image", seesPictures: true);

        run.AssertCalledOnce("dicom_capture_image");
        var attached = run.Model.Conversations[1].SelectMany(message => message.Attachments ?? []).ToList();
        Assert.AreEqual(1, attached.Count, "the frame rides the turn after the call");
        CollectionAssert.AreEqual(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, attached[0].Bytes.Take(4).ToArray(), "a PNG, signature and all");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_next_frame")]
    [AgentCovers("tool:Dicom/dicom_prev_frame")]
    [CoversNode("dicom-ai-act-next-frame")]
    [CoversNode("dicom-ai-act-prev-frame")]
    public void NextFrameAndPrevFrame_StepTheFrame_AndTellTheModelWhereItIs() => OnUi(async page =>
    {
        Assert.AreEqual(0, ModelOf(page).FrameIndex);

        var next = await page.CalledAsync("dicom_next_frame");
        next.AssertCalledOnce("dicom_next_frame");
        StringAssert.Contains(next.AnswerToStep(0), "3 frame(s), showing frame 2");
        Assert.AreEqual(1, ModelOf(page).FrameIndex);
        StringAssert.Contains(page.Context, "3 frames (frame 2)", "what the user sees is what the model is told");

        var prev = await page.CalledAsync("dicom_prev_frame");
        prev.AssertCalledOnce("dicom_prev_frame");
        Assert.AreEqual(0, ModelOf(page).FrameIndex);
    });

    [TestMethod]
    [AgentCovers("action:Dicom/Dicom_NextFrame")]
    [AgentCovers("action:Dicom/Dicom_PrevFrame")]
    [CoversNode("dicom-ai-act-next-frame")]
    public void SteppingAFrame_LeavesTheViewerAsItsButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Dicom());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Dicom());

        byHand.Press("Dicom_NextFrame");
        await byAgent.CalledAsync("dicom_next_frame");
        Assert.AreEqual(1, ModelOf(byHand).FrameIndex);
        Assert.AreEqual(ModelOf(byHand).FrameIndex, ModelOf(byAgent).FrameIndex);
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");

        byHand.Press("Dicom_PrevFrame");
        await byAgent.CalledAsync("dicom_prev_frame");
        Assert.AreEqual(0, ModelOf(byHand).FrameIndex);
        Assert.AreEqual(ModelOf(byHand).FrameIndex, ModelOf(byAgent).FrameIndex);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });
}
