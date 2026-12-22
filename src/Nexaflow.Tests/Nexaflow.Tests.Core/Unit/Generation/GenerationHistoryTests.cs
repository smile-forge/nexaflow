using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Providers.Common;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit.Generation;

/// <summary>
/// A workspace's generation history: each picture added with a thumbnail and read back as it was written by the next session,
/// newest first; past what it keeps the oldest unpinned going with their thumbnails; a picture kept, forgotten or the whole
/// history cleared changing only the history, never the pictures; a query admitting only what it names; and nothing added
/// while it is turned off.
/// </summary>
[TestClass]
[CoversNode("images-generation-history")]
public class GenerationHistoryTests
{
    private static readonly IPictureFitting Thumbnails = new AvaloniaPictureFitting();

    private static readonly DateTimeOffset Monday = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = Path.Combine(TestTemp.Root, "nexaflow-history-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private GenerationHistory History(GenerationHistoryConfig? settings = null) => new(() => Path.Combine(_folder, "generations"), settings ?? new(), Thumbnails);

    private static MadeWith Made(string prompt, int day = 0, MakingKind kind = MakingKind.Drawn, string model = "Z-Image Turbo") => new()
    {
        Kind   = kind,
        Prompt = prompt,
        Model  = new MadeModel("Nexaflow", model.ToLowerInvariant().Replace(' ', '-'), model, HighQuality: false),
        Seed   = 7 + day,
        Width  = 40,
        Height = 20,
        Made   = Monday.AddDays(day),
    };

    private static MediaBytes Picture => new(Nexaflow.Media.Png.PngEncoder.EncodeRgb(new byte[40 * 20 * 3], 40, 20), "image/png");

    /// <summary>A picture file of its own for <paramref name="name"/>, as a model's would be saved.</summary>
    private string Saved(string name)
    {
        var path = Path.Combine(_folder, "pictures", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Picture.Bytes);
        return path;
    }

    [TestMethod]
    public void APictureMade_IsAddedWithAThumbnail_AndTheNextSessionReadsItBackAsItWasWritten_NewestFirst()
    {
        var history = History();
        int changes = 0;
        history.Changed += () => changes++;
        var heron = history.Record(Made("a heron at dawn"), Saved("heron.png"), kept: true, Picture)!;
        history.Record(Made("a fox in snow", day: 1), Saved("fox.png"), kept: false, Picture);

        Assert.AreEqual(2, changes, "each addition is told");
        Assert.IsTrue(File.Exists(heron.Thumbnail), "its thumbnail is kept beside the index");
        var thumbnail = File.ReadAllBytes(heron.Thumbnail!);
        Assert.AreEqual("WEBP", System.Text.Encoding.ASCII.GetString(thumbnail, 8, 4), "as a WebP");

        var read = History().Query(new GenerationQuery());
        CollectionAssert.AreEqual(new[] { "a fox in snow", "a heron at dawn" }, read.Select(e => e.Made.Prompt).ToArray(), "newest first");
        Assert.AreEqual(heron with { Made = read[1].Made }, read[1], "the entry as it was written");
        var made = read[1].Made;
        Assert.AreEqual(("a heron at dawn", (int?)7, "z-image-turbo", Monday, MakingKind.Drawn), (made.Prompt, made.Seed, made.Model.Id, made.Made, made.Kind),
                        "and how it was made");
        Assert.IsFalse(read[0].Kept, "a variation is not kept until it is chosen");
    }

    [TestMethod]
    public void PastWhatItKeeps_TheOldestUnpinnedGo_WithTheirThumbnails_APinnedOneStays()
    {
        var history = History(new GenerationHistoryConfig { Pictures = 3 });
        var first  = history.Record(Made("first"), Saved("1.png"), kept: true, Picture)!;
        var second = history.Record(Made("second", day: 1), Saved("2.png"), kept: true, Picture)!;
        history.Record(Made("third", day: 2), Saved("3.png"), kept: true, Picture);
        history.Pin(first.Id, pinned: true);

        history.Record(Made("fourth", day: 3), Saved("4.png"), kept: true, Picture);

        CollectionAssert.AreEqual(new[] { "fourth", "third", "first" }, history.Query(new GenerationQuery()).Select(e => e.Made.Prompt).ToArray(),
                                  "the oldest unpinned went; the pinned one, older still, stayed");
        Assert.IsFalse(File.Exists(second.Thumbnail), "with its thumbnail");
        Assert.IsTrue(History(new GenerationHistoryConfig { Pictures = 3 }).Query(new GenerationQuery()).Single(e => e.Id == first.Id).Pinned,
                      "the pin is kept");
    }

    [TestMethod]
    public void KeepingForgettingAndClearing_ChangeOnlyTheHistory_NeverThePictures()
    {
        var history = History();
        var draft = Saved("draft.png");
        var fox = history.Record(Made("a fox in snow"), draft, kept: false, Picture)!;
        var heron = history.Record(Made("a heron at dawn", day: 1), Saved("heron.png"), kept: true, Picture)!;

        var chosen = Path.Combine(_folder, "pictures", "fox.png");
        history.Kept(draft, savedAt: chosen);
        var found = History().Find(chosen);
        Assert.IsNotNull(found);
        Assert.AreEqual(fox with { Kept = true, Path = chosen, Made = found.Made }, found, "kept, and saved where it was chosen to go");
        Assert.IsNull(history.Find(draft));

        history.Forget(heron.Id);
        Assert.IsNull(History().Find(heron.Path), "forgotten");
        Assert.IsFalse(File.Exists(heron.Thumbnail), "with its thumbnail");
        Assert.IsTrue(File.Exists(heron.Path), "the picture itself stays");

        history.Clear();
        Assert.AreEqual(0, History().Query(new GenerationQuery()).Count, "cleared");
        Assert.IsTrue(File.Exists(draft), "the pictures themselves stay");
    }

    [TestMethod]
    public void AQuery_AdmitsOnlyWhatItsWordsModelKindTimeAndLimitAdmit()
    {
        var history = History();
        history.Record(Made("a heron at dawn"), Saved("1.png"), kept: true, Picture);
        history.Record(Made("a HERON in flight", day: 1, model: "HiDream O1"), Saved("2.png"), kept: true, Picture);
        history.Record(Made("a heron, filled", day: 2, kind: MakingKind.Filled), Saved("3.png"), kept: true, Picture);
        history.Record(Made("a fox", day: 3), Saved("4.png"), kept: true, Picture);

        string[] Prompts(GenerationQuery query) => [.. history.Query(query).Select(e => e.Made.Prompt)];
        CollectionAssert.AreEqual(new[] { "a heron, filled", "a HERON in flight", "a heron at dawn" }, Prompts(new(Text: "heron")), "words, ignoring case");
        CollectionAssert.AreEqual(new[] { "a HERON in flight" }, Prompts(new(Model: "HiDream O1")), "by the model's name");
        CollectionAssert.AreEqual(new[] { "a HERON in flight" }, Prompts(new(Model: "hidream-o1")), "or its id");
        CollectionAssert.AreEqual(new[] { "a heron, filled" }, Prompts(new(Kind: MakingKind.Filled)));
        CollectionAssert.AreEqual(new[] { "a fox", "a heron, filled" }, Prompts(new(Since: Monday.AddDays(2))));
        CollectionAssert.AreEqual(new[] { "a fox" }, Prompts(new(Limit: 1)), "the newest");
    }

    [TestMethod]
    public void TurnedOff_NothingIsAdded_AndWhatIsThereStays()
    {
        var settings = new GenerationHistoryConfig();
        var history = History(settings);
        history.Record(Made("a heron at dawn"), Saved("1.png"), kept: true, Picture);

        settings.Keep = false;
        Assert.IsFalse(history.IsRecording);
        Assert.IsNull(history.Record(Made("a fox"), Saved("2.png"), kept: true, Picture));
        Assert.AreEqual("a heron at dawn", history.Query(new GenerationQuery()).Single().Made.Prompt);
    }

    [TestMethod]
    [CoversNode("agent-generation-picture-history")]
    public async Task PictureHistory_ListsALineForEach_NewestFirst_NarrowedAsAsked_AndGivesOnesWholeRecordByItsPath()
    {
        var history = History();
        var heron = Saved("heron.png");
        history.Record(Made("a heron at dawn"), heron, kept: true, Picture);
        history.Record(Made(new string('x', 200), day: 1, kind: MakingKind.Filled), Path.Combine(_folder, "never-saved.png"), kept: false, Picture);
        var tool = new PictureHistoryTool(history);

        var listed = await tool.InvokeAsync([], default);
        var lines = listed.ModelText.Split('\n');
        Assert.AreEqual(2, lines.Length, listed.ModelText);
        StringAssert.Contains(lines[0], "filled | Z-Image Turbo | \"" + new string('x', PictureHistoryTool.PromptLength - 1) + "…\"", "the prompt cut short");
        StringAssert.EndsWith(lines[0], "never-saved.png (not saved)");
        StringAssert.Contains(lines[1], "drawn | Z-Image Turbo | \"a heron at dawn\" | seed 7 | " + heron);

        var drawn = await tool.InvokeAsync(new JsonObject { ["kind"] = "drawn", ["query"] = "HERON" }, default);
        Assert.AreEqual(1, drawn.ModelText.Split('\n').Length, drawn.ModelText);
        Assert.IsTrue((await tool.InvokeAsync(new JsonObject { ["kind"] = "painted" }, default)).IsError, "a kind there is not");

        var record = await tool.InvokeAsync(new JsonObject { ["path"] = heron }, default);
        StringAssert.Contains(record.ModelText, "a heron at dawn");
        StringAssert.Contains(record.ModelText, "z-image-turbo", "the whole record, its model's id too");
        Assert.IsTrue((await tool.InvokeAsync(new JsonObject { ["path"] = Path.Combine(_folder, "elsewhere.png") }, default)).IsError);
    }

    [TestMethod]
    public void ItsFolderMoved_AsWhenItsWorkspaceIsRenamed_IsFollowed_ThumbnailsAndAll()
    {
        var folder  = Path.Combine(_folder, "before");
        var history = new GenerationHistory(() => folder, new(), Thumbnails);
        history.Record(Made("a lighthouse"), Saved("one.png"), kept: true, Picture);

        var moved = Path.Combine(_folder, "after");
        Directory.Move(folder, moved);
        folder = moved;
        history.Record(Made("a harbour", day: 1), Saved("two.png"), kept: true, Picture);

        var entries = history.Query(new GenerationQuery());
        CollectionAssert.AreEqual(new[] { "a harbour", "a lighthouse" }, entries.Select(entry => entry.Made.Prompt).ToArray());
        Assert.IsTrue(entries.All(entry => File.Exists(entry.Thumbnail)));
        Assert.IsFalse(Directory.Exists(Path.Combine(_folder, "before")));
    }
}
