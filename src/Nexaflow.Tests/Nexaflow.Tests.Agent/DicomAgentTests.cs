using System.Text.Json.Nodes;

using Avalonia.Controls;
using Nexaflow.Features.Dicom.Models;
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

    private static async Task<(OpenedPage, OpenedPage)> TwoDrawnAsync()
    {
        var byHand = await OpenedPage.OpenAsync(PageSamples.Dicom());
        var byAgent = await OpenedPage.OpenAsync(PageSamples.Dicom());
        foreach (var page in new[] { byHand, byAgent })
            await page.SettleUntilAsync(() => ModelOf(page).CurrentBitmap is not null, "the first frame is drawn");
        return (byHand, byAgent);
    }

    private static void AssertSameWindow(OpenedPage byHand, OpenedPage byAgent)
    {
        Assert.AreEqual(ModelOf(byHand).WindowWidth, ModelOf(byAgent).WindowWidth);
        Assert.AreEqual(ModelOf(byHand).WindowCenter, ModelOf(byAgent).WindowCenter);
        Assert.AreEqual(ModelOf(byHand).ActivePreset, ModelOf(byAgent).ActivePreset);
        Assert.AreEqual(ModelOf(byHand).Invert, ModelOf(byAgent).Invert);
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");
    }

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_set_window")]
    [AgentCovers("action:Dicom/Dicom_Preset_Default")]
    [AgentCovers("action:Dicom/Dicom_Preset_Bone")]
    [AgentCovers("action:Dicom/Dicom_Preset_Brain")]
    [AgentCovers("action:Dicom/Dicom_Preset_Lung")]
    [AgentCovers("action:Dicom/Dicom_Preset_Soft")]
    [AgentCovers("action:Dicom/Dicom_Invert")]
    [CoversNode("dicom-ai-act-set-window")]
    public void SettingTheWindow_LeavesTheViewerAsItsButtonsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoDrawnAsync();
        using var _ = byHand; using var __ = byAgent;

        foreach (var preset in new[] { "Bone", "Lung", "Soft", "Brain", "Default" })
        {
            var button = byHand.Named<RadioButton>($"Dicom_Preset_{preset}");   // a click runs the button's command
                        button.Command!.Execute(button.CommandParameter);
                        byHand.Settle();
            await byAgent.CalledAsync("dicom_set_window", new JsonObject { ["preset"] = preset.ToLowerInvariant() });
            Assert.AreEqual(preset.ToLowerInvariant(), ModelOf(byAgent).ActivePreset);
            AssertSameWindow(byHand, byAgent);
        }

        byHand.Toggle("Dicom_Invert");
        var inverted = await byAgent.CalledAsync("dicom_set_window", new JsonObject { ["invert"] = true });
        Assert.IsTrue(ModelOf(byAgent).Invert);
        StringAssert.Contains(inverted.AnswerToStep(0), "Inverted");
        AssertSameWindow(byHand, byAgent);

        var own = await byAgent.CalledAsync("dicom_set_window", new JsonObject { ["width"] = 100, ["center"] = 50 });
        Assert.AreEqual(100, ModelOf(byAgent).WindowWidth);
        Assert.AreEqual(50, ModelOf(byAgent).WindowCenter);
        Assert.AreEqual("custom", ModelOf(byAgent).ActivePreset, "a window of the model's own lights no preset, as a drag does");
        StringAssert.Contains(own.AnswerToStep(0), "window 100/level 50");

        StringAssert.Contains((await byAgent.CalledAsync("dicom_set_window", new JsonObject { ["preset"] = "xray" })).AnswerToStep(0), "must be one of");
        StringAssert.Contains((await byAgent.CalledAsync("dicom_set_window")).AnswerToStep(0), "Give a 'preset'");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_go_to_frame")]
    [AgentCovers("tool:Dicom/dicom_play_cine")]
    [AgentCovers("action:Dicom/Dicom_FrameSlider")]
    [AgentCovers("action:Dicom/Dicom_CinePlay")]
    [CoversNode("dicom-ai-act-go-to-frame")]
    [CoversNode("dicom-ai-act-play-cine")]
    public void GoingToAFrame_AndPlayingTheCine_LeaveTheViewerAsTheSliderAndPlayButtonDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoDrawnAsync();
        using var _ = byHand; using var __ = byAgent;

        byHand.Named<Slider>("Dicom_FrameSlider").Value = 2;
        byHand.Settle();
        var went = await byAgent.CalledAsync("dicom_go_to_frame", new JsonObject { ["frame"] = 3 });
        Assert.AreEqual(2, ModelOf(byHand).FrameIndex);
        Assert.AreEqual(ModelOf(byHand).FrameIndex, ModelOf(byAgent).FrameIndex);
        StringAssert.Contains(went.AnswerToStep(0), "showing frame 3");
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");

        StringAssert.Contains((await byAgent.CalledAsync("dicom_go_to_frame", new JsonObject { ["frame"] = 9 })).AnswerToStep(0), "between 1 and 3");
        Assert.AreEqual(2, ModelOf(byAgent).FrameIndex, "a frame the image lacks leaves it where it was");

        byHand.Toggle("Dicom_CinePlay");
        await byAgent.CalledAsync("dicom_play_cine");
        Assert.IsTrue(ModelOf(byHand).IsCine);
        Assert.AreEqual(ModelOf(byHand).IsCine, ModelOf(byAgent).IsCine);

        byHand.Toggle("Dicom_CinePlay");
        await byAgent.CalledAsync("dicom_play_cine", new JsonObject { ["play"] = false });
        Assert.IsFalse(ModelOf(byHand).IsCine);
        Assert.AreEqual(ModelOf(byHand).IsCine, ModelOf(byAgent).IsCine);
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_measure")]
    [AgentCovers("tool:Dicom/dicom_list_measurements")]
    [AgentCovers("tool:Dicom/dicom_clear_measurements")]
    [AgentCovers("action:Dicom/Dicom_ClearMeasurements")]
    [CoversNode("dicom-ai-act-measure")]
    [CoversNode("dicom-ai-act-list-measurements")]
    [CoversNode("dicom-ai-act-clear-measurements")]
    public void Measuring_DrawsOnTheFrameAsTheMouseDoes_AndClearingEmptiesIt() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoDrawnAsync();
        using var _ = byHand; using var __ = byAgent;
        var hand = ModelOf(byHand).Measure;
        var agent = ModelOf(byAgent).Measure;

        // what two clicks of the length tool, three of the angle tool and two of each region tool do
        hand.ActiveTool = MeasurementTool.Length; hand.Place(new ImagePoint(0, 0)); hand.Place(new ImagePoint(3, 0));
        hand.ActiveTool = MeasurementTool.Angle; hand.Place(new ImagePoint(3, 0)); hand.Place(new ImagePoint(0, 0)); hand.Place(new ImagePoint(0, 3));
        hand.ActiveTool = MeasurementTool.Rectangle; hand.Place(new ImagePoint(0, 0)); hand.Place(new ImagePoint(2, 2));
        hand.ActiveTool = MeasurementTool.Ellipse; hand.Place(new ImagePoint(1, 1)); hand.Place(new ImagePoint(4, 3));

        await byAgent.CalledAsync("dicom_measure", new JsonObject { ["tool"] = "length", ["x1"] = 0, ["y1"] = 0, ["x2"] = 3, ["y2"] = 0 });
        await byAgent.CalledAsync("dicom_measure", new JsonObject { ["tool"] = "angle", ["x1"] = 3, ["y1"] = 0, ["x2"] = 0, ["y2"] = 0, ["x3"] = 0, ["y3"] = 3 });
        await byAgent.CalledAsync("dicom_measure", new JsonObject { ["tool"] = "rectangle", ["x1"] = 0, ["y1"] = 0, ["x2"] = 2, ["y2"] = 2 });
        var last = await byAgent.CalledAsync("dicom_measure", new JsonObject { ["tool"] = "ellipse", ["x1"] = 1, ["y1"] = 1, ["x2"] = 4, ["y2"] = 3 });

        Assert.AreEqual(4, agent.Current.Count);
        CollectionAssert.AreEqual(hand.Current.Select(m => (m.Tool, m.Label)).ToList(), agent.Current.Select(m => (m.Tool, m.Label)).ToList());
        CollectionAssert.AreEqual(hand.Current.SelectMany(m => m.Points).ToList(), agent.Current.SelectMany(m => m.Points).ToList());
        StringAssert.Contains(last.AnswerToStep(0), agent.Current[3].Label);

        var listed = await byAgent.CalledAsync("dicom_list_measurements");
        foreach (var made in agent.Current) StringAssert.Contains(listed.AnswerToStep(0), made.Label);

        StringAssert.Contains((await byAgent.CalledAsync("dicom_measure", new JsonObject { ["tool"] = "length", ["x1"] = 0, ["y1"] = 0, ["x2"] = 99, ["y2"] = 0 })).AnswerToStep(0), "must lie on the image");
        StringAssert.Contains((await byAgent.CalledAsync("dicom_measure", new JsonObject { ["tool"] = "length", ["x1"] = 0, ["y1"] = 0 })).AnswerToStep(0), "needs x2 and y2");
        Assert.AreEqual(4, agent.Current.Count, "a measure that is refused draws nothing");

        byHand.Press("Dicom_ClearMeasurements");
        await byAgent.CalledAsync("dicom_clear_measurements");
        Assert.AreEqual(0, hand.Current.Count);
        Assert.AreEqual(0, agent.Current.Count);
        StringAssert.Contains((await byAgent.CalledAsync("dicom_list_measurements")).AnswerToStep(0), "Nothing is measured");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_measure")]
    [CoversNode("dicom-ai-act-measure")]
    public void Probing_ReadsThePixelAsTheProbeToolDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoDrawnAsync();
        using var _ = byHand; using var __ = byAgent;

        byHand.Choose("Dicom_Tool_Probe");
        ModelOf(byHand).ProbeAt(new ImagePoint(1, 2));
        Assert.AreNotEqual(string.Empty, ModelOf(byHand).ProbeText, "the pixel can be read");

        var probed = await byAgent.CalledAsync("dicom_measure", new JsonObject { ["tool"] = "probe", ["x1"] = 1, ["y1"] = 2 });
        StringAssert.Contains(probed.AnswerToStep(0), ModelOf(byHand).ProbeText);
        Assert.AreEqual(0, ModelOf(byAgent).Measure.Current.Count, "a probe draws nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Dicom/dicom_hide_patient")]
    [AgentCovers("action:Dicom/Dicom_HidePatient")]
    [CoversNode("dicom-ai-act-hide-patient")]
    public void HidingThePatient_LeavesTheViewerAsTheSwitchDoes_AndTheModelCannotShowThemAgain() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoDrawnAsync();
        using var _ = byHand; using var __ = byAgent;

        byHand.Toggle("Dicom_HidePatient");
        await byAgent.CalledAsync("dicom_hide_patient");
        Assert.IsTrue(ModelOf(byHand).HidePatientInfo);
        Assert.AreEqual(ModelOf(byHand).HidePatientInfo, ModelOf(byAgent).HidePatientInfo);
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");

        await byAgent.CalledAsync("dicom_hide_patient");
        Assert.IsTrue(ModelOf(byAgent).HidePatientInfo, "asking again does not show them");
        CollectionAssert.DoesNotContain(ModelOf(byAgent).GetClientTools().Select(t => t.Name).ToList(), "dicom_show_patient");
    });
}
