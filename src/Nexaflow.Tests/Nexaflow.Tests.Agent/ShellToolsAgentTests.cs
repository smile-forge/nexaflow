using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.IO.Common.Shell;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Runtimes;

using NSubstitute;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The tools the assistant has on every page: the window's own, and those a model in one of the workspace's other rows gives.
/// Each is asked of a file pane over a folder of the test's own, in a window that draws nothing; the picture, clip, voice and
/// document models are the test's, so nothing is made by anything that reaches a network.
/// </summary>
[TestClass]
[DoNotParallelize]
public class ShellToolsAgentTests
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private static readonly byte[] Clip = [0, 0, 0, 0x18];

    private static void OnFolder(Func<OpenedPage, FakeWindowHost, string, Task> body, IDesktopWindowList? desktop = null, bool inBackground = false) =>
        UiTurns.OnUi(async () =>
        {
            var folder = TestTemp.CreateSubdirectory("agent-shell-").FullName;
            var tasks  = inBackground ? new BackgroundActivityManager(TestRuntimes.CurrentUi()) : null;
            var (runtime, window) = AgentTest.Windowed(desktop, tasks);
            using var page = await OpenedPage.OpenAsync(PageSamples.Folder(folder), runtime);
            window.AddTab(page.Page);
            window.ActiveTab = page.Page;
            await body(page, window, folder);
        });

    private static string[] Made(string folder, string pattern) => Directory.GetFiles(folder, pattern);

    // ── The window ───────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:shell/get_ribbon_buttons")]
    [CoversNode("chat-interface")]
    public void TheRibbonsButtons_AreListedWithWhatEachOpens() => OnFolder(async (page, _, _) =>
    {
        var answer = await page.AnsweredAsync("get_ribbon_buttons");

        StringAssert.Contains(answer, "Ribbon buttons:");
        StringAssert.Contains(answer, "→ FileSystem");
    });

    [TestMethod]
    [AgentCovers("tool:shell/get_openable_pages")]
    [CoversNode("chat-interface")]
    public void ThePagesThatCanBeOpened_AreListedWithWhatEachTakes() => OnFolder(async (page, _, _) =>
    {
        var answer = await page.AnsweredAsync("get_openable_pages");

        StringAssert.Contains(answer, "- FileSystem (");
        StringAssert.Contains(answer, "- ProductManager (");
    });

    [TestMethod]
    [AgentCovers("tool:shell/open_page")]
    [CoversNode("chat-interface")]
    public void OpenPage_AsksFirst_ThenOpensTheTab() => OnFolder(async (page, window, folder) =>
    {
        var inside = Directory.CreateDirectory(Path.Combine(folder, "inside")).FullName;

        var answer = await page.AskedFirstAsync("open_page",
            new JsonObject { ["page_kind"] = "FileSystem", ["params"] = new JsonObject { ["mode"] = "path", ["path"] = inside } },
            () => window.Tabs.Count == 1);

        StringAssert.Contains(answer, "Opened the FileSystem page");
        await page.SettleUntilAsync(() => window.Tabs.Count == 2, "the tab is opened");
        Assert.AreEqual(inside, window.Tabs[0].PageParams!["path"]);
    });

    [TestMethod]
    [AgentCovers("tool:shell/open_page")]
    [CoversNode("chat-interface")]
    public void OpenPage_OutsideWhatTheUserGave_IsRefused() => OnFolder(async (page, window, _) =>
    {
        var elsewhere = TestTemp.CreateSubdirectory("agent-elsewhere-").FullName;

        var run = await page.CalledAsync("open_page",
            new JsonObject { ["page_kind"] = "FileSystem", ["params"] = new JsonObject { ["mode"] = "path", ["path"] = elsewhere } });

        run.AssertCalledOnce("open_page");
        StringAssert.Contains(run.AnswerToStep(0), "outside what the user has given you");
        Assert.AreEqual(1, window.Tabs.Count);
    });

    [TestMethod]
    [AgentCovers("tool:shell/get_open_windows")]
    [CoversNode("chat-interface")]
    public void TheDesktopsWindows_AreNamedOnlyIfThePersonAllows()
    {
        var desktop = Substitute.For<IDesktopWindowList>();
        desktop.VisibleTitles(Arg.Any<int>()).Returns(["Budget - Calculator", "notes.txt - Notepad"]);

        OnFolder(async (page, window, _) =>
        {
            window.Answers = false;
            var declined = await page.AnsweredAsync("get_open_windows");
            window.Answers = true;
            var allowed = await page.AnsweredAsync("get_open_windows");

            StringAssert.Contains(declined, "declined to share");
            Assert.IsFalse(declined.Contains("Notepad"));
            StringAssert.Contains(allowed, "notes.txt - Notepad");
            StringAssert.Contains(allowed, "Budget - Calculator");
            Assert.AreEqual(2, window.Questions.Count, "the person is asked each time");
        }, desktop);
    }

    // ── What the workspace's other rows make ─────────────────────────────────

    private static IImageGenerationProvider Painter()
    {
        var painter = Substitute.For<IImageGenerationProvider>();
        painter.Name.Returns("painter");
        painter.IsAvailable.Returns(true);
        painter.MaxSources.Returns(1);
        painter.MaxSourcesOf(Arg.Any<string>()).Returns(1);
        painter.Settings.Returns(new ImageSettings([new(1, 1), new(3, 2), new(2, 3)]));
        painter.GenerateImageAsync(Arg.Any<ImageGenerationRequest>(), Arg.Any<CancellationToken>())
               .Returns(Task.FromResult(new GeneratedMedia(new MediaBytes(Png, "image/png"), "a fox, curled up")));
               // What the tools draw with: a substitute answers the contract's batch with nothing, so it is drawn as the contract draws it.
               painter.GenerateImagesAsync(Arg.Any<ImageGenerationRequest>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                      .Returns(call => Drawn(painter, call.Arg<ImageGenerationRequest>(), call.Arg<int>(), call.Arg<CancellationToken>()));
        return painter;
    }

    /// <summary>A batch drawn as <see cref="IImageGenerationProvider.GenerateImagesAsync"/>'s own default draws it: a picture at a time,
    /// each from the seed after the last.</summary>
    private static async IAsyncEnumerable<GeneratedMedia> Drawn(IImageGenerationProvider painter, ImageGenerationRequest asked, int count,
                                                                [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        for (int index = 0; index < Math.Max(1, count); index++)
            yield return await painter.GenerateImageAsync(asked.Seed is { } seed ? asked with { Seed = seed + index } : asked, ct);
    }

    [TestMethod]
    [AgentCovers("tool:shell/generate_image")]
    [CoversNode("agent-generation-tools")]
    public void GenerateImage_SavesThePictureInTheFolder_AndOpensIt() => OnFolder(async (page, window, folder) =>
    {
        var painter = Painter();
        page.Rows[AiAbility.ImageGeneration] = painter;

        var answer = await page.AnsweredAsync("generate_image", new JsonObject { ["prompt"] = "a fox", ["path"] = folder });

        var made = Made(folder, "*.png").Single();
        var saved = File.ReadAllBytes(made);
        Assert.AreEqual(Nexaflow.Media.Pictures.Metadata.PictureDataHash.Of(Png), Nexaflow.Media.Pictures.Metadata.PictureDataHash.Of(saved), "the painter's picture");
        Assert.AreEqual("a fox", MadeWith.FromProperties(Nexaflow.Media.Pictures.Metadata.PictureXmp.Properties(saved, MadeWith.Namespace))?.Prompt,
                        "carrying how it was made");
        StringAssert.Contains(answer, made);
        await painter.Received(1).GenerateImageAsync(Arg.Is<ImageGenerationRequest>(r => r.Prompt == "a fox"), Arg.Any<CancellationToken>());
        await page.SettleUntilAsync(() => window.Tabs.Count == 2, "the picture is opened");
    });

    [TestMethod]
    [AgentCovers("tool:shell/edit_image")]
    [CoversNode("agent-generation-edit-image")]
    public void EditImage_MakesANewPictureFromTheOneNamed_WhichItLeaves() => OnFolder(async (page, _, folder) =>
    {
        var painter = Painter();
        page.Rows[AiAbility.ImageEditing] = painter;
        var photo = Path.Combine(folder, "photo.png");
        File.WriteAllBytes(photo, Png);

        var run = await page.CalledAsync("edit_image",
            new JsonObject { ["instruction"] = "make it night", ["sources"] = new JsonArray(photo), ["path"] = folder });

        run.AssertCalledOnce("edit_image");
        var made = Made(folder, "*.png").Single(file => file != photo);
        StringAssert.Contains(run.AnswerToStep(0), made);
        CollectionAssert.AreEqual(Png, File.ReadAllBytes(photo));
        await painter.Received(1).GenerateImageAsync(Arg.Is<ImageGenerationRequest>(r => r.Prompt == "make it night"), Arg.Any<CancellationToken>());
    });

    [TestMethod]
    [AgentCovers("tool:shell/generate_image")]
    [AgentCovers("action:Images/Images_HowMany")]
    [AgentCovers("action:Images/Images_SamplerSteps")]
    [AgentCovers("action:Images/Images_SamplerGuidance")]
    [AgentCovers("action:Images/Images_SamplerLoraStrength")]
    [CoversNode("images-gen-settings")]
    [CoversNode("images-gen-count")]
    public void GenerateImage_DrawsAsManyAsAsked_WithTheStepsGuidanceAndLoraStrengthAsked() => OnFolder(async (page, _, folder) =>
    {
        var painter = Painter();
        painter.Settings.Returns(new ImageSettings([new(1, 1)])
        {
            Seeds       = true,
            MaxPictures = 2,
            Steps       = new SettingRange(1, 50, 20),
            Guidance    = new SettingRange(1, 10, 4),
            Loras       = [new ImageLora("ink", "Ink", "inked lines") { Strength = new SettingRange(0, 1, 0.8) }],
        });
        page.Rows[AiAbility.ImageGeneration] = painter;

        var answer = await page.AnsweredAsync("generate_image", new JsonObject
        {
            ["prompt"] = "a fox", ["path"] = folder, ["count"] = 2, ["steps"] = 8, ["guidance"] = 3.5, ["lora"] = "ink", ["lora_strength"] = 0.6,
        });

        Assert.AreEqual(2, Made(folder, "*.png").Length, answer);
        await painter.Received(2).GenerateImageAsync(
            Arg.Is<ImageGenerationRequest>(r => r.Steps == 8 && r.Guidance == 3.5 && r.Lora == "ink" && r.LoraStrength == 0.6), Arg.Any<CancellationToken>());
    });

    [TestMethod]
    [AgentCovers("tool:shell/picture_history")]
    [AgentCovers("action:Images/Image_History")]
    [AgentCovers("action:Images/Images_History")]
    [AgentCovers("action:Images/Image_EditHistory")]
    [AgentCovers("action:Images/Image_VariationsHistory")]
    [AgentCovers("action:Images/Image_HistorySearch")]
    [AgentCovers("action:Images/Image_HistoryModel")]
    [AgentCovers("action:Images/Image_HistoryKind")]
    [AgentCovers("action:Images/Image_HistoryPeriod")]
    [AgentCovers("action:Images/Image_HistoryNote")]
    [CoversNode("agent-generation-picture-history")]
    public void PictureHistory_ListsWhatWasDrawn_NarrowedAsAsked_AndOnePicturesWholeRecordByItsPath() => OnFolder(async (page, _, folder) =>
    {
        var painter = Painter();
        painter.ModelName.Returns("Fox Painter");
        page.Rows[AiAbility.ImageGeneration] = painter;
        await page.AnsweredAsync("generate_image", new JsonObject { ["prompt"] = "a fox curled up in the snow", ["path"] = folder });
        var made = Made(folder, "*.png").Single();

        var listed = await page.AnsweredAsync("picture_history", new JsonObject { ["query"] = "curled up", ["model"] = "Fox Painter" });
        StringAssert.Contains(listed, "drawn | Fox Painter | \"a fox curled up in the snow\"");
        StringAssert.Contains(listed, made);
        StringAssert.Contains(await page.AnsweredAsync("picture_history", new JsonObject { ["query"] = "curled up", ["kind"] = "filled" }), "No picture",
                              "narrowed by the kind of making");
        StringAssert.Contains(await page.AnsweredAsync("picture_history", new JsonObject { ["query"] = "curled up", ["period"] = "day" }), made,
                              "narrowed to the past day, which it was drawn in");
        StringAssert.Contains(await page.AnsweredAsync("picture_history", new JsonObject { ["path"] = made }), "Prompt: a fox curled up in the snow",
                              "one picture's whole record");

        File.Delete(made);
        StringAssert.Contains(await page.AnsweredAsync("picture_history", new JsonObject { ["query"] = "curled up" }), made + " (moved or deleted)");
    });

    [TestMethod]
    [AgentCovers("tool:shell/generate_speech")]
    [CoversNode("agent-generation-tools")]
    public void GenerateSpeech_SavesWhatTheVoiceSaid() => OnFolder(async (page, _, folder) =>
    {
        var voice = new FakeSpeaker();
        page.Rows[AiAbility.SpeechOut] = voice;

        var answer = await page.AnsweredAsync("generate_speech", new JsonObject { ["text"] = "Good morning.", ["path"] = folder });

        var made = Made(folder, "*.wav").Single();
        StringAssert.Contains(answer, made);
        CollectionAssert.AreEqual("RIFF"u8.ToArray(), File.ReadAllBytes(made)[..4]);
        CollectionAssert.AreEqual(new[] { "Good morning." }, voice.Texts);
    });

    [TestMethod]
    [AgentCovers("tool:shell/generate_video")]
    [CoversNode("agent-generation-tools")]
    public void GenerateVideo_AsksFirst_ThenMakesTheClipInTheBackground() => OnFolder(async (page, _, folder) =>
    {
        var filmer = Substitute.For<IVideoGenerationProvider>();
        filmer.Name.Returns("filmer");
        filmer.IsAvailable.Returns(true);
        filmer.Lengths.Returns([4, 8]);
        filmer.Settings.Returns(new VideoSettings([new(16, 9), new(9, 16)]));
        filmer.GenerateVideoAsync(Arg.Any<VideoGenerationRequest>(), Arg.Any<CancellationToken>())
              .Returns(Task.FromResult(new GeneratedMedia(new MediaBytes(Clip, "video/mp4"))));
        page.Rows[AiAbility.VideoGeneration] = filmer;

        var answer = await page.AskedFirstAsync("generate_video", new JsonObject { ["prompt"] = "a fox running", ["path"] = folder },
                                                () => Made(folder, "*.mp4").Length == 0);

        StringAssert.Contains(answer, "Started in the background");
        await page.SettleUntilAsync(() => Made(folder, "*.mp4") is [var made] && new FileInfo(made).Length == Clip.Length, "the clip is saved");
    }, inBackground: true);

    // ── Documents ────────────────────────────────────────────────────────────

    /// <summary>A model that does what the document tools ask of one: says what a document is, summarises, translates by
    /// putting each piece in capitals, and answers a question from the first part.</summary>
    internal static ScriptedLlmProvider Reader() => new([])
    {
        Responder = messages =>
        {
            var instructions = messages[0].Text;
            var asked        = messages[^1].Text;
            if (instructions.Contains("You say what a whole document is"))
                return "GENRE: non-fiction\nTOPIC: pets\nAUDIENCE: owners\nINTENT: to inform\nREGISTER: neutral\nLANGUAGE: English";
            if (instructions.Contains("You summarise")) return "Cats purr and dogs bark.";
            if (instructions.Contains("You translate a document"))
            {
                var pieces = asked[asked.IndexOf("Translate each of these into", StringComparison.Ordinal)..];
                pieces = pieces[pieces.IndexOf("@@", StringComparison.Ordinal)..pieces.IndexOf("Answer with the same @@ lines", StringComparison.Ordinal)];
                return string.Join('\n', pieces.Split('\n').Select(line => line.StartsWith("@@", StringComparison.Ordinal) ? line : line.ToUpperInvariant()));
            }
            if (instructions.Contains("You find the parts")) return "1";
            if (instructions.Contains("You answer a question")) return "Cats purr [1].";
            return null;
        },
    };

    private static string Document(string folder)
    {
        var file = Path.Combine(folder, "pets.md");
        File.WriteAllText(file, "# Pets\n\nCats purr.\n\nDogs bark.\n");
        return file;
    }

    private static void OnADocument(string tool, JsonObject arguments, Func<OpenedPage, string, string, Task> then) =>
        OnFolder(async (page, _, folder) =>
        {
            page.Rows[AiAbility.Documents] = Reader();
            var document = Document(folder);
            arguments["document"] = document;
            arguments["path"]     = folder;   // without one it would be a draft, kept in the user's own data

            var answer = await page.AskedFirstAsync(tool, arguments, () => Directory.GetFiles(folder).Length == 1);

            await then(page, folder, answer);
            StringAssert.Contains(File.ReadAllText(document), "Cats purr.", "the document itself is left as it was");
        });

    [TestMethod]
    [AgentCovers("tool:shell/summarize_document")]
    [CoversNode("agent-document-tools")]
    public void SummarizeDocument_AsksFirst_ThenSavesTheSummary() => OnADocument("summarize_document", [], (_, folder, answer) =>
    {
        var summary = Directory.GetFiles(folder).Single(file => !file.EndsWith("pets.md", StringComparison.Ordinal));
        StringAssert.Contains(File.ReadAllText(summary), "Cats purr and dogs bark.");
        StringAssert.Contains(answer, summary);
        return Task.CompletedTask;
    });

    [TestMethod]
    [AgentCovers("tool:shell/translate_document")]
    [CoversNode("agent-document-tools")]
    public void TranslateDocument_AsksFirst_ThenSavesTheTranslation() => OnADocument("translate_document", new JsonObject { ["language"] = "fr" }, (_, folder, answer) =>
    {
        var translation = Directory.GetFiles(folder).Single(file => !file.EndsWith("pets.md", StringComparison.Ordinal));
        StringAssert.Contains(File.ReadAllText(translation), "DOGS BARK.");
        StringAssert.Contains(answer, translation);
        return Task.CompletedTask;
    });

    [TestMethod]
    [AgentCovers("tool:shell/ask_document")]
    [CoversNode("agent-document-tools")]
    public void AskDocument_AsksFirst_ThenAnswersFromTheDocument() => OnFolder(async (page, _, folder) =>
    {
        var reader = Reader();
        page.Rows[AiAbility.Documents] = reader;
        var document = Document(folder);

        var answer = await page.AskedFirstAsync("ask_document",
            new JsonObject { ["document"] = document, ["question"] = "What do cats do?" }, () => reader.Conversations.Count == 0);

        StringAssert.Contains(answer, "Cats purr");
    });
}
