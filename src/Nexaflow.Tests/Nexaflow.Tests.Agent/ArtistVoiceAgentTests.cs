using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.Common;
using Nexaflow.Providers.Common;
using Nexaflow.Session.Services;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Runtimes;

using NSubstitute;

using SkiaSharp;

using static Nexaflow.Tests.Agent.ArtistPages;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The assistant editing a photo for someone who talks to it and watches the screen: it finds and shows the one they mean, changes
/// that alone with the picture-editing model and picks the conversation up once the change lands, reads a colour off the picture to
/// match it, saves the picture beside the photo under the name asked and closes the tab — and its saves write what the person's
/// Save and Save a copy write.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-edit-ai")]
public class ArtistVoiceAgentTests
{
    /// <summary>A workspace that draws with <paramref name="painter"/>, runs its jobs in the background, answers a save dialog with
    /// the name it suggests where it suggests it, and has a window; and a page of <paramref name="sample"/> in front in it.</summary>
    private static async Task<(OpenedPage Page, FakeWindowHost Window)> InFrontAsync(PageSample sample, RecordingPainter painter)
    {
        var pickers = Substitute.For<IFilePickers>();
        pickers.PickSaveFileAsync(default, default!, default!, default!, default, default, default)
               .ReturnsForAnyArgs(call => Task.FromResult<string?>(Path.Combine((string)call[4]!, (string)call[2])));
        var (runtime, window) = AgentTest.Windowed(tasks: new BackgroundActivityManager(TestRuntimes.CurrentUi()), pickers: pickers);
        PictureModelDoubles.For(runtime);
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.ImageGeneration, painter), (AiAbility.ImageEditing, painter) };
        AgentServices.Configured(runtime.AiService, ModelPlays.Answering("Done."), rows);
        var page = await OpenedPage.OpenAsync(sample, runtime);
        foreach (var (row, model) in rows) page.Rows[row] = model;
        // Handed to the shell as a tab it opened: in the window, and known to it as that window's.
        runtime.ShellServices.AdoptTab(page.Page);
        page.Settle();
        window.ActiveTab = page.Page;
        return (page, window);
    }

    /// <summary>The box the answer of a find gives the one numbered <paramref name="number"/>.</summary>
    private static double[] BoxOf(string answer, int number)
    {
        var found = Regex.Match(answer, $@"{number}: \d+ ?% sure at (-?[\d.]+),(-?[\d.]+),(-?[\d.]+),(-?[\d.]+)");
        Assert.IsTrue(found.Success, $"the answer numbers find {number} with its box: {answer}");
        return [.. found.Groups.Values.Skip(1).Select(g => double.Parse(g.Value, CultureInfo.InvariantCulture))];
    }

    private static async Task<double[]> SelectedAsync(OpenedPage page) =>
        [.. (JsonNode.Parse(await DescribedAsync(page))!["selection"]!["bounds"] as JsonArray)!.Select(n => n!.GetValue<double>())];

    /// <summary>A picture file's size and a hash of its pixels, decoded.</summary>
    private static string Decoded(string path)
    {
        using var bitmap = SKBitmap.Decode(path);
        Assert.IsNotNull(bitmap, $"{Path.GetFileName(path)} is a picture");
        return $"{bitmap.Width}x{bitmap.Height} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bitmap.Bytes))[..16]}";
    }

    [TestMethod]
    [AgentCovers("tool:Artist/read_colours")]
    [AgentCovers("tool:shell/close_page")]
    [CoversNode("images-ai-act-select-in-picture")]
    [CoversNode("images-edit-ai-change-picture")]
    [CoversNode("chat-interface")]
    public void APhoto_IsEditedAsThePersonWatches_ThenSavedBesideItUnderANewName_AndClosed() => UiTurns.OnUi(async () =>
    {
        var painter = new RecordingPainter("painter");
        var photo = await PhotoAsync();
        var (opened, window) = await InFrontAsync(photo, painter);
        using var page = opened;

        // "See the guy on the right?" — everyone found, numbered, then the one on the right kept alone, for the person to see.
        var found = await DoneAsync(page, "select_in_picture", new JsonObject { ["find"] = "person" });
        var right = BoxOf(found, 2);
        Assert.IsTrue(right[0] > BoxOf(found, 1)[2], $"the second found stands right of the first: {found}");
        StringAssert.Contains(await DoneAsync(page, "select_in_picture", new JsonObject { ["find"] = "person", ["which"] = 2 }), "Kept number 2 alone");
        var shown = await SelectedAsync(page);
        Assert.AreEqual(right[0], shown[0], 2, "the one on the right alone is selected");
        Assert.AreEqual(right[2], shown[2], 2, "the one on the right alone is selected");

        // "Rotate him to face more forward" — that alone asked of the editing model, and the conversation picked up once it lands.
        await DoneAsync(page, "change_picture", new JsonObject { ["instruction"] = "turn him to face a little more forward", ["what"] = "selection" });
        await page.SettleUntilAsync(() => window.PickedUp.Count == 1, "the change landed and the assistant picked the conversation up", turns: 600);
        StringAssert.Contains(window.PickedUp[0].Outcome, "has landed as the layer");
        Assert.IsTrue(painter.Asked.TryPeek(out var turning) && turning.Mask is not null, "the selection went to the model as the mask of what it changes");
        Assert.AreEqual("turn him to face a little more forward", turning.Prompt);

        // "Change his hat to dark green, like his coat" — the coat's colour read off the picture, the hat alone changed to it.
        var coat = await DoneAsync(page, "read_colours", new JsonObject { ["box"] = new JsonArray(right[0], (right[1] + right[3]) / 2, right[2], right[3]) });
        var green = Regex.Match(coat, "on average (#[0-9A-F]{6})").Groups[1].Value;
        Assert.AreNotEqual("", green, $"the coat's colour is told as #RRGGBB: {coat}");
        double hatBottom = right[1] + (right[3] - right[1]) / 5;
        await DoneAsync(page, "select_in_picture", new JsonObject
        {
            ["find"] = "person", ["which"] = 2,
            ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = new JsonArray(right[0], right[1], right[2], hatBottom), ["mode"] = "intersect" }),
        });
        Assert.AreEqual(hatBottom, (await SelectedAsync(page))[3], 2, "the top of him alone is selected");
        await DoneAsync(page, "change_picture", new JsonObject { ["instruction"] = $"make his hat dark green, {green}, to match his coat", ["what"] = "selection" });
        await page.SettleUntilAsync(() => window.PickedUp.Count == 2, "the hat's change landed and the assistant picked the conversation up", turns: 600);
        StringAssert.Contains(painter.Asked.Last().Prompt, green);

        // "Save it with a new name, underscore fixed, and close it."
        var name = Path.GetFileNameWithoutExtension(photo.Params["path"]) + "_fixed.png";
        var run = await page.CalledAsync("save_picture", new JsonObject { ["name"] = name });
        run.AssertCalledOnce("save_picture");
        Assert.AreEqual(1, run.Approver.BatchRequests, "the person is asked before the file is written");
        var saved = Path.Combine(Path.GetDirectoryName(photo.Params["path"])!, name);
        StringAssert.StartsWith(Decoded(saved), $"{ModelOf(page).CurrentDocument!.Picture.Width}x{ModelOf(page).CurrentDocument!.Picture.Height} ",
                                "the picture as it shows is saved beside the photo, at its size");
        await page.SettleUntilAsync(() => !ModelOf(page).HoldsUnsavedEdits, "the draft is kept");
        await DoneAsync(page, "close_page");
        CollectionAssert.DoesNotContain(window.Tabs.ToList(), page.Page, "the tab is closed");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditSaveCopy")]
    [AgentCovers("tool:Artist/save_picture")]
    public void SavingACopy_WritesWhatSaveACopyWrites() => UiTurns.OnUi(async () =>
    {
        var painter = new RecordingPainter("painter");
        var (byHand, _) = await InFrontAsync(await PhotoAsync(), painter);
        var (byAgent, _) = await InFrontAsync(await PhotoAsync(), painter);
        using var hand = byHand;
        using var agent = byAgent;
        foreach (var page in new[] { hand, agent })
            await DoneAsync(page, "edit_picture", new JsonObject { ["adjust"] = new JsonObject { ["exposure"] = 1, ["contrast"] = 20 } });

        var before = Directory.GetFiles(ModelOf(hand).PictureFolder!).ToHashSet();
        hand.Press("Image_EditSaveCopy");
        string? written = null;
        await hand.SettleUntilAsync(() => (written = Directory.GetFiles(ModelOf(hand).PictureFolder!).FirstOrDefault(f => !before.Contains(f))) is not null,
                                    "Save a copy wrote its file", turns: 600);
        var name = Path.GetFileName(written!);
        await DoneAsync(agent, "save_picture", new JsonObject { ["name"] = name });

        Assert.AreEqual(Decoded(written!), Decoded(Path.Combine(ModelOf(agent).PictureFolder!, name)), "save_picture writes the copy Save a copy writes");
        StringAssert.Contains(await AnswerAsync(agent, "save_picture", new JsonObject { ["name"] = name }), "already", "a file already there is never written over");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditSave")]
    public void SavingWhereItIsKept_WritesWhatSaveWrites() => UiTurns.OnUi(async () =>
    {
        var painter = new RecordingPainter("painter");
        var (byHand, _) = await InFrontAsync(await LayeredAsync(), painter);
        var (byAgent, _) = await InFrontAsync(await LayeredAsync(), painter);
        using var hand = byHand;
        using var agent = byAgent;
        foreach (var page in new[] { hand, agent })
        {
            await DoneAsync(page, "edit_layers", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add", ["kind"] = "pixels" }) });
            await DoneAsync(page, "select_in_picture", new JsonObject { ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = new JsonArray(4, 4, 30, 20) }) });
            await DoneAsync(page, "edit_layers", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "fill", ["colour"] = "#2E5A3C" }) });
        }

        hand.Press("Image_EditSave");
        await hand.SettleUntilAsync(() => !ModelOf(hand).HoldsUnsavedEdits && !ModelOf(hand).Editor.IsSaving, "Save wrote the picture", turns: 600);
        await DoneAsync(agent, "save_picture");

        Assert.AreEqual(Kept(ModelOf(hand).CurrentPath!), Kept(ModelOf(agent).CurrentPath!), "save_picture keeps the picture as Save keeps it");
    });

    /// <summary>What a layered file holds: its layers' pictures, in order, and the picture they make together.</summary>
    private static string Kept(string path)
    {
        using var file = ZipFile.OpenRead(path);
        return string.Join(" ", file.Entries.Where(e => e.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName, StringComparer.Ordinal)
                                    .Select(e =>
                                    {
                                        using var read = e.Open();
                                        using var bitmap = SKBitmap.Decode(read);
                                        return $"{bitmap.Width}x{bitmap.Height}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bitmap.Bytes))[..12]}";
                                    }));
    }
}
