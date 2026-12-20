using System.Text.Json.Nodes;

using Avalonia.Controls;
using Nexaflow.Features.Hdf5.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Trees;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the HDF5 page, on <c>hdf5/experiment.h5</c> of the shared samples: what the model is told of the file and of what is
/// selected, what its reading tools give it of any object, and that selecting one leaves the page as a pick in the tree does.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("hdf5-ai-act")]
public class Hdf5AgentTests
{
    private static Hdf5ViewModel ModelOf(OpenedPage page) => (Hdf5ViewModel)page.ViewModel;

    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Hdf5(), body);

    private static Task ShownAsync(OpenedPage page, string path) => page.SettleUntilAsync(
        () => ModelOf(page).Current?.Path == path && ModelOf(page).IsContextReady && ModelOf(page).Table is { Window.Count: > 0 },
        $"'{path}' is shown with its rows");

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Hdf5")]
    [CoversNode("hdf5-ai-context")]
    public void TheModelIsToldTheTreeAndWhatIsSelected() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("An experiment's readings."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "HDF5 viewer on ");
        StringAssert.Contains(told, "experiment.h5.");
        StringAssert.Contains(told, "measurements");
        StringAssert.Contains(told, "Selected: /");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Hdf5/hdf5_list")]
    [CoversNode("hdf5-ai-act-list")]
    public void List_GivesTheModelAGroupsMembers() => OnUi(async page =>
    {
        var run = await page.CalledAsync("hdf5_list", new JsonObject { ["path"] = "/measurements" });

        run.AssertCalledOnce("hdf5_list");
        StringAssert.Contains(run.AnswerToStep(0), "temperature");
        StringAssert.Contains(run.AnswerToStep(0), "matrix");
        Assert.AreEqual("/", ModelOf(page).Current!.Path, "reading a group does not go to it");
    });

    [TestMethod]
    [AgentCovers("tool:Hdf5/hdf5_describe")]
    [CoversNode("hdf5-ai-act-describe")]
    public void Describe_GivesTheModelAnObjectsDetailsWithoutSelectingIt() => OnUi(async page =>
    {
        var run = await page.CalledAsync("hdf5_describe", new JsonObject { ["path"] = "/measurements/temperature" });

        run.AssertCalledOnce("hdf5_describe");
        StringAssert.Contains(run.AnswerToStep(0), "/measurements/temperature");
        StringAssert.Contains(run.AnswerToStep(0), "Attributes (");
        Assert.AreEqual("/", ModelOf(page).Current!.Path);

        var missing = await page.CalledAsync("hdf5_describe", new JsonObject { ["path"] = "/measurements/nothing" });

        StringAssert.Contains(missing.AnswerToStep(0), "Nothing in this file is at /measurements/nothing.");
    });

    [TestMethod]
    [AgentCovers("tool:Hdf5/hdf5_read")]
    [CoversNode("hdf5-ai-act-read")]
    public void Read_GivesTheModelTheElementsItAskedFor() => OnUi(async page =>
    {
        var run = await page.CalledAsync("hdf5_read",
            new JsonObject { ["path"] = "/measurements/counter", ["start"] = "3", ["count"] = "4" });

        run.AssertCalledOnce("hdf5_read");
        StringAssert.Contains(run.AnswerToStep(0), "3, 4, 5, 6");
        Assert.IsFalse(run.AnswerToStep(0).Contains("3, 4, 5, 6, 7"), "as many as were asked for");
    });

    // ── Showing ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Hdf5/hdf5_select")]
    [CoversNode("hdf5-ai-act-select")]
    public void Select_ShowsTheUserTheSliceAndRowAskedFor() => OnUi(async page =>
    {
        var run = await page.CalledAsync("hdf5_select",
            new JsonObject { ["path"] = "/measurements/frames", ["row"] = 4, ["indices"] = "2,0,0" });

        run.AssertCalledOnce("hdf5_select");
        var model = ModelOf(page);
        Assert.AreEqual("/measurements/frames", model.Current!.Path);
        Assert.AreEqual(4, model.Table!.FocalRow);
        Assert.AreEqual(2, (int)model.Table.Slice.FixedIndices.Single().Index);
        StringAssert.Contains(run.AnswerToStep(0), "dimension 0 held at 2", "and the model is told what is now in view");
    });

    [TestMethod]
    [AgentCovers("tool:Hdf5/hdf5_select")]
    [AgentCovers("action:Hdf5/Hdf5_Tree")]
    [CoversNode("hdf5-ai-act-select")]
    public void Select_LeavesThePageAsAPickInTheTreeDoes() => UiTurns.OnUi(async () =>
    {
        const string path = "/measurements/temperature";
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hdf5());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hdf5());

        var group = ModelOf(byHand).Roots[0].Children.Single(node => node.Object?.Path == "/measurements");
        group.IsExpanded = true;
        await byHand.SettleUntilAsync(() => group.Children.Any(node => node.Object?.Path == path), "the group lists its members");
        byHand.Named<NexaTree>("Hdf5_Tree").SelectedNode = group.Children.Single(node => node.Object?.Path == path);
        await ShownAsync(byHand, path);

        var run = await byAgent.CalledAsync("hdf5_select", new JsonObject { ["path"] = path });
        await ShownAsync(byAgent, path);

        run.AssertCalledOnce("hdf5_select");
        Assert.AreEqual(byHand.Context, byAgent.Context, "the same tree open, the same object and rows shown");
    });

    private static async Task SelectedAsync(OpenedPage page, string path)
    {
        await page.CalledAsync("hdf5_select", new JsonObject { ["path"] = path });
        await ShownAsync(page, path);
    }

    private static Task ReadyAsync(OpenedPage page) =>
        page.SettleUntilAsync(() => ModelOf(page).IsContextReady && ModelOf(page).Table is { Window.Count: > 0 }, "the rows are read");

    [TestMethod]
    [AgentCovers("tool:Hdf5/hdf5_set_view")]
    [AgentCovers("action:Hdf5/Hdf5_DetailsToggle")]
    [AgentCovers("action:Hdf5/Hdf5_TreeFilter")]
    [AgentCovers("action:Hdf5/Hdf5_AttributeFilter")]
    [CoversNode("hdf5-ai-act-set-view")]
    public void SettingTheFilters_AndTheDetails_LeavesThePageAsTypingAndTheToggleDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hdf5());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hdf5());
        await SelectedAsync(byHand, "/measurements/temperature");
        await SelectedAsync(byAgent, "/measurements/temperature");

        var closed = ModelOf(byHand).DetailsOpen;
        byHand.Toggle("Hdf5_DetailsToggle");
        await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["details"] = !closed });
        Assert.AreEqual(!closed, ModelOf(byHand).DetailsOpen);
        Assert.AreEqual(ModelOf(byHand).DetailsOpen, ModelOf(byAgent).DetailsOpen);

        byHand.TypeInto("Hdf5_TreeFilter", "temp");
        await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["tree_filter"] = "temp" });
        Assert.AreEqual("temp", ModelOf(byAgent).TreeFilter);
        Assert.AreEqual(byHand.Context, byAgent.Context, "the same tree shown, and so the same told");

        byHand.TypeInto("Hdf5_AttributeFilter", "zzz");
        await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["attribute_filter"] = "zzz" });
        Assert.AreEqual("zzz", ModelOf(byAgent).AttributeFilter);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.TypeInto("Hdf5_TreeFilter", "");
        await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["tree_filter"] = "" });
        Assert.AreEqual(string.Empty, ModelOf(byAgent).TreeFilter, "empty text clears the filter");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        StringAssert.Contains((await byAgent.CalledAsync("hdf5_set_view")).AnswerToStep(0), "Give at least one");
    });

    [TestMethod]
    [AgentCovers("tool:Hdf5/hdf5_set_view")]
    [AgentCovers("action:Hdf5/Hdf5_SliceRowAxis")]
    [AgentCovers("action:Hdf5/Hdf5_SliceColAxis")]
    [AgentCovers("action:Hdf5/Hdf5_ColumnOffset")]
    [CoversNode("hdf5-ai-act-set-view")]
    public void SettingTheAxes_AndTheColumnWindow_LeavesThePageAsTheSliceBarDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hdf5());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hdf5());
        await SelectedAsync(byHand, "/measurements/frames");
        await SelectedAsync(byAgent, "/measurements/frames");

        byHand.Pick("Hdf5_SliceRowAxis", ModelOf(byHand).Table!.Slice.Axes[0]);
        await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["row_axis"] = 0 });
        await ReadyAsync(byHand); await ReadyAsync(byAgent);
        Assert.AreEqual(0, ModelOf(byAgent).Table!.Slice.RowAxis!.Dimension);
        Assert.AreEqual(ModelOf(byHand).Table!.Slice.ColumnAxis!.Dimension, ModelOf(byAgent).Table!.Slice.ColumnAxis!.Dimension);
        Assert.AreEqual(byHand.Context, byAgent.Context, "the same rows shown, and so the same told");

        byHand.Pick("Hdf5_SliceColAxis", ModelOf(byHand).Table!.Slice.Axes[1]);
        await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["column_axis"] = 1 });
        await ReadyAsync(byHand); await ReadyAsync(byAgent);
        Assert.AreEqual(1, ModelOf(byAgent).Table!.Slice.ColumnAxis!.Dimension);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        StringAssert.Contains((await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["row_axis"] = 9 })).AnswerToStep(0), "A dimension is 0 to 2");

        await SelectedAsync(byHand, "/measurements/matrix");
        await SelectedAsync(byAgent, "/measurements/matrix");
        byHand.Named<Slider>("Hdf5_ColumnOffset").Value = 20;
        byHand.Settle();
        await byAgent.CalledAsync("hdf5_set_view", new JsonObject { ["column_offset"] = 20 });
        await ReadyAsync(byHand); await ReadyAsync(byAgent);
        Assert.AreEqual(20, ModelOf(byAgent).Table!.Slice.ColumnOffset);
        Assert.AreEqual(ModelOf(byHand).Table!.Slice.ColumnOffset, ModelOf(byAgent).Table!.Slice.ColumnOffset);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });
}
