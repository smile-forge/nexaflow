using System.IO;
using System.Text.Json.Nodes;




using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.IO.Common;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Core.Unit.Voice;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization;

using Nexaflow.Shell.Services;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Nexaflow.Tests.Core.Unit.Generation;

/// <summary>
/// The tools that make things: each offered only where the workspace has a model for it, each working only from what the
/// user has given the assistant and saving only into a folder open in a tab — never over a file already there — or, asked
/// for nowhere, opening what it made as a draft for the user to save; telling the model where it went, or only that it opened.
/// </summary>
[TestClass]
[CoversNode("agent-generation-tools")]
public class GenerationToolsTests
{
    private string _home = "";
    private readonly List<object> _opened = [];

    [TestInitialize]
    public void Setup()
    {
        _home = Path.Combine(TestTemp.Root, "nexaflow-generated-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Context);
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_home, recursive: true);

    /// <summary>A folder open in a tab: the one place the tools may save in, and where they may read pictures from.</summary>
    private string Context => Path.Combine(_home, "context");

    private string Drafts => Path.Combine(_home, "drafts");

    private GeneratedFiles Files => new(new PathScope([], [Context]), Drafts, kind => Path.Combine(_home, "offered", kind.ToString()),
                                        made => { _opened.Add(made); return Task.CompletedTask; });

    /// <summary>A starting picture fitted to a clip's frame as the app does it.</summary>
    private static readonly IPictureFitting Framing = new AvaloniaPictureFitting();

    private static readonly byte[] Drawn = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    [TestMethod]
    public void EachTool_IsOfferedOnlyWhereTheWorkspaceHasAModelForIt()
    {
        string[] Offered(IImageGenerationProvider? images, ITextToSpeechProvider? voice, IVideoGenerationProvider? videos)
            => [.. new GenerationTools(images, null, null, voice, videos, null, Files, Framing).Tools.Select(t => t.Name)];

        CollectionAssert.AreEqual(Array.Empty<string>(), Offered(null, null, null));
        CollectionAssert.AreEqual(new[] { "generate_image" }, Offered(new Painter(), null, null));
        CollectionAssert.AreEqual(new[] { "generate_image", "generate_speech", "generate_video" }, Offered(new Painter(), new FakeSpeaker(), new Filmer()));
        CollectionAssert.AreEqual(new[] { "generate_video" }, new GenerationTools(null, null, null, null, null, new Filmer(), Files, Framing).Tools.Select(t => t.Name).ToArray(),
                                  "a high-quality video model alone offers clips too");
    }

    [TestMethod]
    public async Task APicture_AskedForNowhere_OpensAsADraft_ShownToTheModel_ButNeverGivenIt()
    {
        var painter = new Painter();

        var result = await new GenerateImageTool(painter, null, Files).InvokeAsync(new JsonObject { ["prompt"] = "A red fox, asleep in the snow at dusk", ["shape"] = "landscape" }, default);

        Assert.IsTrue(result.Success, result.ModelText);
        var draft = (DraftFile)_opened.Single();
        Assert.AreEqual("A red fox asleep in the.png", Path.GetFileName(draft.Path), "named from its prompt");
        StringAssert.StartsWith(draft.Path, Drafts, "kept in a temp folder until the user saves it");
        Assert.AreEqual(Path.Combine(_home, "offered", "Picture"), draft.OfferedFolder, "Save as starts in the user's own folder for pictures");
        CollectionAssert.AreEqual(Drawn, File.ReadAllBytes(draft.Path));
        Assert.IsNull(result.Attachments, "a draft is not handed to the conversation");
        Assert.IsFalse(result.ModelText.Contains(draft.Path), "the model is told it opened, not where it is");
        StringAssert.Contains(result.ModelText, "not saved yet");
        CollectionAssert.AreEqual(Drawn, result.Images!.Single().Bytes, "the model sees what it made");
        StringAssert.Contains(result.ModelText, "a fox, curled up", "what the model said about it is passed on");
        Assert.AreEqual(new MediaAspect(3, 2), painter.Asked.Single().Aspect, "landscape, at the model's own proportions for it");
    }

    [TestMethod]
    public async Task APicture_IsAskedForWithWhatItsModelOffers_AndOnlyThat()
    {
        var painter = new Painter
        {
            Settings = new([new(1, 1), new(16, 9), new(9, 16), new(21, 9)])
            {
                Resolutions = ["1K", "2K"], Details = [ImageDetail.Low, ImageDetail.High], Seeds = true, NegativePrompts = true, TransparentBackgrounds = true,
            },
        };
        var tool = new GenerateImageTool(painter, null, Files);

        var offered = tool.Parameters.ToDictionary(p => p.Name);
        Assert.AreEqual("square, landscape, portrait, 1:1, 16:9, 9:16, 21:9", string.Join(", ", offered["shape"].Choices!));
        Assert.AreEqual("1K, 2K", string.Join(", ", offered["resolution"].Choices!));
        Assert.AreEqual("low, high", string.Join(", ", offered["detail"].Choices!));
        Assert.AreEqual("integer", offered["seed"].Type);
        Assert.AreEqual("boolean", offered["transparent_background"].Type);
        Assert.IsTrue(offered.ContainsKey("negative_prompt"));

        var made = await tool.InvokeAsync(new JsonObject
        {
            ["prompt"] = "A lighthouse", ["shape"] = "21:9", ["resolution"] = "2k", ["detail"] = "HIGH", ["seed"] = 42,
            ["negative_prompt"] = " boats ", ["transparent_background"] = true,
        }, default);

        Assert.IsTrue(made.Success, made.ModelText);
        var asked = painter.Asked.Single();
        Assert.AreEqual((new MediaAspect(21, 9), "2K", ImageDetail.High, (int?)42, "boats", true),
                        (asked.Aspect, asked.Resolution, asked.Detail, asked.Seed, asked.NegativePrompt, asked.TransparentBackground),
                        "each as the model names it");

        var refused = await tool.InvokeAsync(new JsonObject { ["prompt"] = "A lighthouse", ["shape"] = "4:3" }, default);
        Assert.IsFalse(refused.Success);
        StringAssert.Contains(refused.ModelText, "21:9", "the refusal says what it does draw");
        Assert.AreEqual(1, painter.Asked.Count, "nothing it does not draw is asked of it");
    }

    [TestMethod]
    public async Task StepsGuidanceAndALorasStrength_AreOfferedWithinTheModelsRanges_AndPassedOn()
    {
        var painter = new Painter
        {
            Settings = new([new(1, 1)])
            {
                Steps    = new SettingRange(20, 80, 50),
                Guidance = new SettingRange(1, 8, 3),
                Loras    = [new ImageLora("ink", "Ink", "Ink and wash.") { Strength = new SettingRange(0.2, 1.2, 1) },
                            new ImageLora("fast", "Fast", "In eight steps.") { OwnSampler = true, NegativePrompts = false }],
            },
        };
        var tool = new GenerateImageTool(painter, null, Files);

        var offered = tool.Parameters.ToDictionary(p => p.Name);
        Assert.AreEqual(("integer", "number", "number"), (offered["steps"].Type, offered["guidance"].Type, offered["lora_strength"].Type));
        StringAssert.Contains(offered["steps"].Description, "20 to 80, 50 its own", "the range, and the model's own");
        StringAssert.Contains(offered["lora_strength"].Description, "ink: from 0.2 to 1.2, 1 its own");
        Assert.IsFalse(offered["lora_strength"].Description.Contains("fast:"), "a distillation is drawn at its own strength");
        Assert.IsFalse(new GenerateImageTool(new Painter(), null, Files).Parameters.Any(p => p.Name is "steps" or "guidance" or "lora_strength"),
                       "a model that lets none be set offers none");

        var made = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a heron", ["steps"] = 30, ["guidance"] = 4.5, ["lora"] = "ink", ["lora_strength"] = 0.6 }, default);
        Assert.IsTrue(made.Success, made.ModelText);
        var asked = painter.Asked.Single();
        Assert.AreEqual(((int?)30, (double?)4.5, (double?)0.6), (asked.Steps, asked.Guidance, asked.LoraStrength));

        foreach (var outside in new[]
                 {
                     new JsonObject { ["prompt"] = "a heron", ["steps"] = 90 },
                     new JsonObject { ["prompt"] = "a heron", ["guidance"] = 9 },
                     new JsonObject { ["prompt"] = "a heron", ["lora"] = "ink", ["lora_strength"] = 2 },
                     new JsonObject { ["prompt"] = "a heron", ["lora"] = "fast", ["steps"] = 30 },
                     new JsonObject { ["prompt"] = "a heron", ["lora_strength"] = 0.5 },
                 })
            Assert.IsFalse((await tool.InvokeAsync(outside, default)).Success, outside.ToJsonString());
        Assert.AreEqual(1, painter.Asked.Count, "nothing outside what the model offers is asked of it");
    }

    [TestMethod]
    [CoversNode("images-made-with")]
    public async Task APicture_CarriesHowItWasMade_InItsFile_AndTheSeedItWasDrawnFrom_IsToldToTheModel()
    {
        var picture = Nexaflow.Media.Png.PngEncoder.EncodeRgb(new byte[2 * 2 * 3], 2, 2);
        var painter = new Painter
        {
            Picture  = picture,
            Used     = new ImageUsed(1234, 28, 3.5, null, null, null),
            Settings = new([new(1, 1)]) { Seeds = true, NegativePrompts = true },
        };
        var made = await new GenerateImageTool(painter, null, Files).InvokeAsync(new JsonObject { ["prompt"] = "a heron", ["negative_prompt"] = "fog" }, default);

        Assert.IsTrue(made.Success, made.ModelText);
        StringAssert.Contains(made.ModelText, "seed 1234", "the model can give it again without seeing the picture");
        var saved = File.ReadAllBytes(((DraftFile)_opened.Single()).Path);
        var record = MadeWith.FromProperties(Nexaflow.Media.Pictures.Metadata.PictureXmp.Properties(saved, MadeWith.Namespace));
        Assert.IsNotNull(record, "the picture says how it was made");
        Assert.AreEqual((MakingKind.Drawn, "a heron", "fog", (int?)1234, (int?)28, true, (double?)3.5, true),
                        (record.Kind, record.Prompt, record.NegativePrompt, record.Seed, record.Steps, record.StepsOwn, record.Guidance, record.GuidanceOwn),
                        "what was asked, and what the model reports it drew with");
        Assert.AreEqual((new MadeModel("painter", "painter", "Painter", false), 2, 2), (record.Model, record.Width, record.Height),
                        "the model as it was, and the size read from the picture where the model gives none");
    }

    [TestMethod]
    [CoversNode("images-variations")]
    public async Task ABatch_IsDrawnFromSeedsOneAfterAnother_EachPictureKeptAndToldToTheModel_OneBatchInEveryRecord()
    {
        var painter = new Painter
        {
            Picture  = Nexaflow.Media.Png.PngEncoder.EncodeRgb(new byte[2 * 2 * 3], 2, 2),
            Settings = new([new(1, 1)]) { Seeds = true, MaxPictures = 3 },
        };
        var tool = new GenerateImageTool(painter, null, Files);
        Assert.IsTrue(tool.Parameters.Any(p => p.Name == "count"), "a model that draws several at once is offered a count");

        var made = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a heron", ["seed"] = 50, ["count"] = 3 }, default);

        Assert.IsTrue(made.Success, made.ModelText);
        CollectionAssert.AreEqual(new int?[] { 50, 51, 52 }, painter.Asked.Select(a => a.Seed).ToList());
        foreach (var seed in new[] { "seed 50", "seed 51", "seed 52" }) StringAssert.Contains(made.ModelText, seed);
        var records = _opened.Cast<DraftFile>()
                             .Select(d => MadeWith.FromProperties(Nexaflow.Media.Pictures.Metadata.PictureXmp.Properties(File.ReadAllBytes(d.Path), MadeWith.Namespace))!)
                             .ToList();
        Assert.AreEqual(3, records.Count, "every picture is kept");
        Assert.AreEqual(1, records.Select(r => r.Batch).Distinct().Count(), "one batch");
        Assert.IsNotNull(records[0].Batch);
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, records.Select(r => r.Index).ToList());
        Assert.IsTrue(records.All(r => r.Count == 3));

        var tooMany = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a heron", ["count"] = 4 }, default);
        Assert.IsFalse(tooMany.Success, "more than the model draws at once is refused");
    }

    [TestMethod]
    [CoversNode("images-generation-history")]
    public async Task EveryPictureKept_IsAddedToTheWorkspacesHistory_ABatchsDraftsAsNotYetKept()
    {
        var painter = new Painter
        {
            Picture  = Nexaflow.Media.Png.PngEncoder.EncodeRgb(new byte[2 * 2 * 3], 2, 2),
            Settings = new([new(1, 1)]) { Seeds = true, MaxPictures = 2 },
        };
        var history = new GenerationHistory(() => Path.Combine(_home, "generations"), new GenerationHistoryConfig(), Framing);
        var files = new GeneratedFiles(new PathScope([], [Context]), Drafts, kind => Path.Combine(_home, "offered", kind.ToString()),
                                       made => { _opened.Add(made); return Task.CompletedTask; }, history: history);
        var tool = new GenerateImageTool(painter, null, files);

        var saved = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a heron", ["seed"] = 50, ["path"] = Path.Combine(Context, "heron.png") }, default);
        var batch = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["seed"] = 60, ["count"] = 2 }, default);

        Assert.IsTrue(saved.Success && batch.Success, saved.ModelText + batch.ModelText);
        var entries = history.Query(new GenerationQuery());
        CollectionAssert.AreEqual(new[] { ("a fox", (int?)61, false), ("a fox", (int?)60, false), ("a heron", (int?)50, true) },
                                  entries.Select(e => (e.Made.Prompt, e.Made.Seed, e.Kept)).ToArray(),
                                  "each picture as it was drawn; one saved where it was asked for is kept, a batch's drafts wait to be chosen");
        Assert.AreEqual(Path.Combine(Context, "heron.png"), entries[2].Path);
    }

    [TestMethod]
    public void ASettingNoModelOffers_IsNotOffered_AndOneOnlyHighQualityOffers_SaysSo()
    {
        var standard = new Painter();
        var high     = new Painter { Settings = new([new(1, 1)]) { Seeds = true } };

        var names = new GenerateImageTool(standard, null, Files).Parameters.Select(p => p.Name).ToList();
        CollectionAssert.IsSubsetOf(new[] { "prompt", "shape", "path" }, names);
        CollectionAssert.DoesNotContain(names, "seed");
        CollectionAssert.DoesNotContain(names, "resolution");

        var both = new GenerateImageTool(standard, high, Files).Parameters.ToDictionary(p => p.Name);
        StringAssert.Contains(both["seed"].Description, "High quality only.");
        StringAssert.Contains(both["shape"].Description, "Standard quality: 1:1, 3:2, 2:3; high: 1:1.");
    }

    /// <summary>A model with a negative prompt and three LoRAs: a distillation told nothing to keep out, a style, and one meant for adults only.</summary>
    private static readonly ImageSettings WithLoras = new([new(1, 1)])
    {
        NegativePrompts = true,
        Loras =
        [
            new("fast", "Fast", "In eight steps.") { NegativePrompts = false },
            new("ink", "Ink", "Ink and wash."),
            new("bare", "Bare", "For adults only.") { Adult = true },
        ],
    };

    [TestMethod]
    public void TheLorasAModelDrawsWith_AreOffered_OneMeantForAdultsOnly_OnlyWhileProtectionIsOff()
    {
        var high = new Painter { Settings = WithLoras };

        var lora = new GenerateImageTool(new Painter(), high, Files).Parameters.Single(p => p.Name == "lora");
        var allowed = new GenerateImageTool(new Painter(), high, Files, allowsAdultContent: true).Parameters.Single(p => p.Name == "lora");

        CollectionAssert.AreEqual(new[] { "fast", "ink" }, lora.Choices!.ToArray());
        StringAssert.Contains(lora.Description, "ink: Ink and wash.", "each said what it does, for the model to choose by");
        StringAssert.Contains(lora.Description, "High quality only.");
        Assert.IsFalse(lora.Description.Contains("bare"), "one meant for adults only is not even named");
        CollectionAssert.AreEqual(new[] { "fast", "ink", "bare" }, allowed.Choices!.ToArray());
        Assert.IsFalse(new GenerateImageTool(new Painter(), null, Files).Parameters.Any(p => p.Name == "lora"), "a model that takes none is offered none");
    }

    [TestMethod]
    public async Task APictureWithALora_AsksTheModelForIt_AndOneNotOfferedOrToldWhatItTakesNot_IsRefused()
    {
        var painter = new Painter { Settings = WithLoras };
        var tool = new GenerateImageTool(painter, null, Files);

        var drawn   = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["lora"] = "ink", ["negative_prompt"] = "people" }, default);
        var adult   = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["lora"] = "bare" }, default);
        var keptOut = await tool.InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["lora"] = "fast", ["negative_prompt"] = "people" }, default);
        var allowed = await new GenerateImageTool(painter, null, Files, allowsAdultContent: true).InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["lora"] = "bare" }, default);

        Assert.IsFalse(drawn.IsError, drawn.ModelText);
        Assert.IsTrue(adult.IsError, "not offered while Enhanced AI Protection Mode is on");
        StringAssert.Contains(adult.ModelText, "Its LoRAs are fast, ink, not bare.");
        Assert.IsTrue(keptOut.IsError);
        StringAssert.Contains(keptOut.ModelText, "With Fast it is told nothing to keep out.");
        Assert.IsFalse(allowed.IsError, allowed.ModelText);
        CollectionAssert.AreEqual(new[] { ("ink", "people"), ("bare", (string?)null) }, painter.Asked.Select(a => (a.Lora, a.NegativePrompt)).ToArray(),
                                  "only what was offered reaches the model");
    }

    [TestMethod]
    public void TheChoicesOffered_LeaveOutALoraMeantForAdultsOnly_UnlessProtectionIsOff()
    {
        Assert.AreEqual(2, GenerateImageTool.Offerable(WithLoras, allowsAdultContent: false).Loras.Count);
        Assert.AreSame(WithLoras, GenerateImageTool.Offerable(WithLoras, allowsAdultContent: true), "allowed, nothing is left out");
        var none = new ImageSettings([new(1, 1)]);
        Assert.AreSame(none, GenerateImageTool.Offerable(none, allowsAdultContent: false), "a model with none for adults is offered as it is");
    }

    /// <summary>A picture check that answers as told, or cannot run; the pictures it was shown.</summary>
    private sealed class Check(bool fit, string? failure = null) : IPictureCheck
    {
        public readonly List<MediaBytes> Shown = [];

        public Task<bool> FitForGeneralAudienceAsync(MediaBytes picture, CancellationToken ct)
        {
            Shown.Add(picture);
            return failure is null ? Task.FromResult(fit) : Task.FromException<bool>(new InvalidOperationException(failure));
        }
    }

    [TestMethod]
    public async Task WhileProtected_APictureJudgedUnfit_IsWithheld_NeitherSavedNorShown()
    {
        var check = new Check(fit: false);

        var result = await new GenerateImageTool(new Painter(), null, Files, check: check).InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["path"] = Context }, default);

        Assert.IsTrue(result.IsError);
        StringAssert.Contains(result.ModelText, "withheld");
        StringAssert.Contains(result.ModelText, "offer to draw a version that keeps to a general audience");
        CollectionAssert.AreEqual(Drawn, check.Shown.Single().Bytes, "the picture drawn is what was checked");
        Assert.AreEqual(0, Directory.GetFiles(Context).Length, "nothing is kept");
        Assert.AreEqual(0, _opened.Count, "nothing is shown");
    }

    [TestMethod]
    public async Task WhileProtected_APictureWhoseCheckCannotRun_IsNotShown_AndAPictureJudgedFit_IsKeptAsAlways()
    {
        var broken = await new GenerateImageTool(new Painter(), null, Files, check: new Check(fit: true, failure: "the classifier would not download"))
            .InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["path"] = Context }, default);
        var fit = await new GenerateImageTool(new Painter(), null, Files, check: new Check(fit: true))
            .InvokeAsync(new JsonObject { ["prompt"] = "a fox", ["path"] = Context }, default);

        Assert.IsTrue(broken.IsError, "it fails closed");
        StringAssert.Contains(broken.ModelText, "the classifier would not download");
        Assert.IsFalse(fit.IsError, fit.ModelText);
        Assert.AreEqual(1, Directory.GetFiles(Context).Length, "only the picture judged fit is kept");
    }

    [TestMethod]
    public async Task APicture_AskedIntoAFolderOpenInATab_IsSavedThere_Opened_AndToldToTheModel()
    {
        var result = await new GenerateImageTool(new Painter(), null, Files).InvokeAsync(
            new JsonObject { ["prompt"] = "fox", ["path"] = Path.Combine(Context, "art") + Path.DirectorySeparatorChar }, default);

        var saved = Path.Combine(Context, "art", "fox.png");
        Assert.IsTrue(result.Success, result.ModelText);
        CollectionAssert.AreEqual(Drawn, File.ReadAllBytes(saved));
        CollectionAssert.AreEqual(new object[] { saved }, _opened, "opened as a double-click would");
        CollectionAssert.AreEqual(new[] { saved }, result.Attachments!.ToArray(), "the conversation carries the file");
        StringAssert.Contains(result.ModelText, saved);
    }

    [TestMethod]
    [DataRow("above", DisplayName = "the folder above the one open")]
    [DataRow("beside", DisplayName = "a folder beside it")]
    [DataRow("climbing", DisplayName = "a '..' climbing out")]
    [DataRow("relative", DisplayName = "a relative path")]
    public async Task APlaceOutsideWhatTheUserGave_IsRefused_BeforeAnythingIsMade(string where)
    {
        var asked = where switch
        {
            "above"    => _home,
            "beside"   => Path.Combine(_home, "contexts", "fox.png"),
            "climbing" => Path.Combine(Context, "..", "fox.png"),
            _          => "fox.png",
        };
        var painter = new Painter();
        var voice   = new FakeSpeaker();
        var filmer  = new Filmer();

        var picture   = await new GenerateImageTool(painter, null, Files).InvokeAsync(new JsonObject { ["prompt"] = "fox", ["path"] = asked }, default);
        var recording = await new GenerateSpeechTool(voice, Files).InvokeAsync(new JsonObject { ["text"] = "Hello.", ["path"] = asked }, default);
        var clip      = await new GenerateVideoTool(filmer, null, Files, Framing).InvokeAsync(new JsonObject { ["prompt"] = "waves", ["path"] = asked }, default);

        foreach (var result in new[] { picture, recording, clip }) Assert.IsTrue(result.IsError, result.ModelText);
        Assert.AreEqual(0, painter.Asked.Count + voice.Said.Count + filmer.Asked.Count, "nothing is made to be thrown away");
        Assert.AreEqual(0, _opened.Count);
        Assert.AreEqual(1, Directory.GetFileSystemEntries(_home).Length, "nothing is written anywhere");
    }

    [TestMethod]
    public async Task APicture_NeverReplacesOneAlreadyThere()
    {
        var tool = new GenerateImageTool(new Painter(), null, Files);

        await tool.InvokeAsync(new JsonObject { ["prompt"] = "fox", ["path"] = Context }, default);
        var second = await tool.InvokeAsync(new JsonObject { ["prompt"] = "fox", ["path"] = Context }, default);

        Assert.AreEqual(Path.Combine(Context, "fox (2).png"), second.Attachments!.Single());
        Assert.AreEqual(2, Directory.GetFiles(Context).Length);
    }

    [TestMethod]
    public async Task WithBothQualities_StandardDraws_UnlessHighIsAskedFor_WhichIsApprovedAndAnnouncedFirst()
    {
        var standard = new Painter();
        var high     = new Painter();
        var tool     = new GenerateImageTool(standard, high, Files);
        var asked    = new JsonObject { ["prompt"] = "a fox", ["quality"] = "high" };

        CollectionAssert.AreEqual(new[] { "standard", "high" }, tool.Parameters.Single(p => p.Name == "quality").Choices!.ToArray());
        Assert.AreEqual(ToolSafety.SafeOperation, tool.SafetyOf(new JsonObject { ["prompt"] = "a fox" }));
        Assert.AreEqual(Str.Get("Shell.Generate.Announce.DrawingPicture"), tool.Announce(new JsonObject { ["prompt"] = "a fox" })!.Doing,
                        "a standard picture is named for what it does, not for its tool");
        Assert.AreEqual(ToolSafety.RequiresApproval, tool.SafetyOf(asked), "a high-quality picture is slow and dearer");
        Assert.AreEqual(Str.Get("Shell.Generate.Announce.HighQualityPicture"), tool.Announce(asked)!.Target);

        await tool.InvokeAsync(new JsonObject { ["prompt"] = "a fox" }, default);
        await tool.InvokeAsync(asked, default);

        Assert.AreEqual(1, standard.Asked.Count);
        Assert.AreEqual(1, high.Asked.Count);
    }

    [TestMethod]
    public void WithOneQuality_ThereIsNothingToChoose()
    {
        Assert.IsFalse(new GenerateImageTool(new Painter(), null, Files).Parameters.Any(p => p.Name == "quality"));
        var onlyHigh = new GenerateImageTool(null, new Painter(), Files);
        Assert.IsFalse(onlyHigh.Parameters.Any(p => p.Name == "quality"));
        Assert.AreEqual(ToolSafety.RequiresApproval, onlyHigh.SafetyOf(new JsonObject { ["prompt"] = "a fox" }),
                        "the high-quality model is approved first even when it is the only one");
    }

    [TestMethod]
    public void GenerateImage_DrawsFromADescriptionAlone_PicturesToWorkFromAreEditImages()
    {
        var tool = new GenerateImageTool(new Painter { Sources = 3, Masking = true }, new Painter { Sources = 0 }, Files);

        Assert.IsFalse(tool.Parameters.Any(p => p.Name is "sources" or "mask"), "a model that edits too still only draws here");
        StringAssert.Contains(tool.Description, "from a description");
    }

    [TestMethod]
    public void TheFileAskedFor_IsAFolderToNameItIn_OrAFileGivenWhatWasMadesExtension()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Context, "art")).FullName;

        Assert.AreEqual(Path.Combine(folder, "a fox.png"), GeneratedFiles.Target(folder, "a fox", ".png"));
        Assert.AreEqual(Path.Combine(Context, "new", "a fox.png"), GeneratedFiles.Target(Path.Combine(Context, "new") + @"\", "a fox", ".png"), "a path ending in a separator is a folder");
        Assert.AreEqual(Path.Combine(folder, "cover.png"), GeneratedFiles.Target(Path.Combine(folder, "cover.jpg"), "a fox", ".png"));
        Assert.IsNull(GeneratedFiles.Target("cover", "a fox", ".png"), "a relative path names no place");
    }

    [TestMethod]
    [DataRow("A red fox, asleep in the snow at dusk", "A red fox asleep in the")]
    [DataRow("C:\\ <> | ?", "C")]
    [DataRow("…", "generated")]
    public void AFileIsNamedFromTheFirstWordsOfWhatWasAskedFor(string about, string name)
        => Assert.AreEqual(name, GeneratedFiles.NameFrom(about));

    [TestMethod]
    public async Task EditImage_TakesPicturesAndAMask_AsItsModelDoes_AndTheyReachIt()
    {
        var source = Path.Combine(Context, "fox.png");
        File.WriteAllBytes(source, Drawn);
        var editor = new Painter { Sources = 2, Masking = true };
        var unmasked = new EditImageTool(new Painter { Sources = 1 }, Files);

        CollectionAssert.IsSubsetOf(new[] { "instruction", "sources", "mask" }, new EditImageTool(editor, Files).Parameters.Select(p => p.Name).ToArray());
        Assert.IsFalse(unmasked.Parameters.Any(p => p.Name == "mask"), "a mask only for a model that masks");
        StringAssert.Contains(new EditImageTool(editor, Files).Parameters.Single(p => p.Name == "sources").Description, "1 to 2");

        var result = await new EditImageTool(editor, Files).InvokeAsync(
            new JsonObject { ["instruction"] = "make it night", ["sources"] = new JsonArray(source), ["mask"] = source }, default);

        Assert.IsTrue(result.Success, result.ModelText);
        var asked = editor.Asked.Single();
        Assert.AreEqual("make it night", asked.Prompt);
        CollectionAssert.AreEqual(Drawn, asked.Sources.Single().Bytes);
        Assert.AreEqual("image/png", asked.Sources.Single().MimeType);
        Assert.IsNotNull(asked.Mask);
        Assert.IsTrue(_opened.Count == 1, "what it made opens for the user");
    }

    [TestMethod]
    public async Task AnEdit_RunsInTheBackground_NeedsAPicture_AndKeepsTheFirstOnesProportions_WhereItsModelDoes()
    {
        var source = Path.Combine(Context, "fox.png");
        File.WriteAllBytes(source, Drawn);
        var keeps = new Painter { Sources = 2, Settings = new([new(1, 1)]) { KeepsSourceProportions = true } };
        var tool  = new EditImageTool(keeps, Files);

        Assert.IsTrue(tool.RunsInBackground([]), "an edit is one of the workspace's jobs");
        Assert.IsFalse(tool.Parameters.Any(p => p.Name == "shape"), "its proportions are the picture's");
        Assert.IsTrue((await tool.InvokeAsync(new JsonObject { ["instruction"] = "make it night" }, default)).IsError, "an edit needs a picture");
        Assert.IsTrue((await tool.InvokeAsync(new JsonObject { ["instruction"] = "make it night", ["sources"] = new JsonArray(source, source, source) }, default)).IsError,
                      "no more pictures than its model reads");
        Assert.IsTrue((await tool.InvokeAsync(new JsonObject { ["instruction"] = "make it night", ["sources"] = new JsonArray(source) }, default)).Success);
        Assert.AreEqual(1, keeps.Asked.Count);
        Assert.ThrowsExactly<ArgumentException>(() => new EditImageTool(new Painter { Sources = 0 }, Files), "a model that only draws edits nothing");
    }

    [TestMethod]
    public void EditImage_IsOfferedOnlyWhereTheImageEditingRowHasAModelThatWorksFromPictures()
    {
        string[] Offered(IImageGenerationProvider? edits) => [.. new GenerationTools(new Painter(), null, edits, null, null, null, Files, Framing).Tools.Select(t => t.Name)];

        CollectionAssert.AreEqual(new[] { "generate_image", "edit_image" }, Offered(new Painter { Sources = 1 }));
        CollectionAssert.AreEqual(new[] { "generate_image" }, Offered(new Painter { Sources = 0 }));
        CollectionAssert.AreEqual(new[] { "generate_image" }, Offered(null));
        CollectionAssert.AreEqual(new[] { "edit_image" }, new GenerationTools(null, null, new Painter(), null, null, null, Files, Framing).Tools.Select(t => t.Name).ToArray(),
                                  "a workspace that edits without drawing offers edits alone");
    }

    [TestMethod]
    public async Task APictureToWorkFrom_IsReadOnlyWhereTheUserGaveIt_OpenInATab_OrInAFolderOpenInOne()
    {
        var outside = Path.Combine(_home, "fox.png");
        File.WriteAllBytes(outside, Drawn);
        var editor = new Painter { Sources = 1 };

        var refused = await new EditImageTool(editor, Files).InvokeAsync(
            new JsonObject { ["instruction"] = "night", ["sources"] = new JsonArray(outside) }, default);
        var openAlone = new GeneratedFiles(new PathScope([outside], []), Drafts, _ => _home, _ => Task.CompletedTask);
        var given = await new EditImageTool(editor, openAlone).InvokeAsync(
            new JsonObject { ["instruction"] = "night", ["sources"] = new JsonArray(outside) }, default);

        Assert.IsTrue(refused.IsError);
        StringAssert.Contains(refused.ModelText, "outside what the user has given you");
        Assert.IsTrue(given.Success, given.ModelText);
        Assert.AreEqual(1, editor.Asked.Count, "only the picture open in a tab reached the model");
    }

    [TestMethod]
    public async Task APictureThatCannotBeRead_OrAFailedDrawing_IsToldToTheModel_AndNothingIsSaved()
    {
        var editor = new Painter { Sources = 1 };
        var missing = await new EditImageTool(editor, Files).InvokeAsync(
            new JsonObject { ["instruction"] = "night", ["sources"] = new JsonArray(Path.Combine(Context, "nope.png")) }, default);
        var refused = await new GenerateImageTool(new Painter { Refusal = "the picture was withheld: people" }, null, Files).InvokeAsync(
            new JsonObject { ["prompt"] = "a crowd" }, default);

        Assert.IsTrue(missing.IsError);
        StringAssert.Contains(missing.ModelText, "nope.png");
        Assert.AreEqual(0, editor.Asked.Count, "nothing is asked of the model with a source missing");
        Assert.IsTrue(refused.IsError);
        StringAssert.Contains(refused.ModelText, "withheld: people");
        Assert.IsFalse(Directory.Exists(Drafts));
        Assert.AreEqual(0, _opened.Count);
    }

    [TestMethod]
    public async Task Text_IsReadOutASentenceAtATime_IntoAWav()
    {
        var voice = new FakeSpeaker();

        var result = await new GenerateSpeechTool(voice, Files).InvokeAsync(
            new JsonObject { ["text"] = "Bonjour à tous. Voici les nouvelles du jour.", ["language"] = "FR", ["path"] = Context }, default);

        Assert.IsTrue(result.Success, result.ModelText);
        CollectionAssert.AreEqual(new[] { ("Bonjour à tous.", "fr"), ("Voici les nouvelles du jour.", "fr") }, voice.Said.Select(s => (s.Text, s.Language)).ToArray());

        var wav = File.ReadAllBytes(result.Attachments!.Single());
        Assert.AreEqual(".wav", Path.GetExtension(result.Attachments!.Single()));
        Assert.AreEqual("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.AreEqual(44 + voice.Said.Sum(s => s.Text.Length) * FakeSpeaker.SamplesPerChar * 2, wav.Length, "every sentence's audio, in one file");
        Assert.IsNull(result.Images, "a recording is not shown to the model");
    }

    [TestMethod]
    public async Task AClip_IsApprovedFirst_AndMadeAtTheNearestLengthTheModelHas()
    {
        var filmer = new Filmer();
        var tool   = new GenerateVideoTool(filmer, null, Files, Framing);

        Assert.AreEqual(ToolSafety.RequiresApproval, tool.Safety, "a clip costs minutes and money");
        CollectionAssert.AreEqual(new[] { "landscape", "portrait", "16:9", "9:16" }, tool.Parameters.Single(p => p.Name == "shape").Choices!.ToArray());
        Assert.AreEqual(4, GenerateVideoTool.Nearest(filmer.Lengths, 5));
        Assert.AreEqual(12, GenerateVideoTool.Nearest(filmer.Lengths, 10), "between two, the longer");

        var result = await tool.InvokeAsync(new JsonObject { ["prompt"] = "waves at night", ["seconds"] = 7, ["shape"] = "square", ["path"] = Context }, default);

        Assert.IsTrue(result.Success, result.ModelText);
        Assert.AreEqual(new VideoGenerationRequest("waves at night", new MediaAspect(16, 9), 8), filmer.Asked.Single());
        Assert.AreEqual(Path.Combine(Context, "waves at night.mp4"), result.Attachments!.Single());
    }

    [TestMethod]
    public async Task AClip_AtASizeThatMakesOnlySomeLengths_IsMadeAtOneOfThem_AndAnotherIsRefused()
    {
        var filmer = new Filmer
        {
            Made     = [4, 6, 8],
            Settings = new([new(16, 9), new(9, 16)]) { Resolutions = [new("720p"), new("1080p") { OnlyLengths = [8] }], Seeds = true },
        };
        var tool = new GenerateVideoTool(filmer, null, Files, Framing);

        var made = await tool.InvokeAsync(new JsonObject { ["prompt"] = "rain on a window", ["resolution"] = "1080P", ["seconds"] = 4, ["path"] = Context }, default);
        Assert.IsFalse(made.Success, "1080p makes 8 seconds only");
        StringAssert.Contains(made.ModelText, "8 seconds only");

        made = await tool.InvokeAsync(new JsonObject { ["prompt"] = "rain on a window", ["resolution"] = "1080p", ["shape"] = "9:16", ["seed"] = 3, ["path"] = Context }, default);
        Assert.IsTrue(made.Success, made.ModelText);
        Assert.AreEqual(new VideoGenerationRequest("rain on a window", new MediaAspect(9, 16), 8) { Resolution = "1080p", Seed = 3 }, filmer.Asked.Single(),
                        "no length asked: the one it makes at that size");
    }

    [TestMethod]
    public void AClip_IsAnnouncedAtTheLengthItWillRun()
    {
        var announced = new GenerateVideoTool(new Filmer(), null, Files, Framing).Announce(new JsonObject { ["prompt"] = "waves", ["seconds"] = 5 })!;

        Assert.AreEqual(Str.Format("Shell.Generate.Announce.VideoFormat", 4), announced.Target);
        Assert.AreEqual(Str.Format("Shell.Generate.Announce.MakingVideoFormat", 4), announced.Doing);
    }

    [TestMethod]
    public async Task AFirstFrame_IsCutAndScaledToTheSizeTheModelStartsFrom()
    {
        var frame = Path.Combine(Context, "wide.png");
        File.WriteAllBytes(frame, Picture(300, 100));
        var filmer = new Filmer { Frame = (64, 128) };

        var result = await new GenerateVideoTool(filmer, null, Files, Framing).InvokeAsync(
            new JsonObject { ["prompt"] = "the sun rises", ["shape"] = "portrait", ["first_frame"] = frame }, default);

        Assert.IsTrue(result.Success, result.ModelText);
        var sent = filmer.Asked.Single().FirstFrame!;
        Assert.AreEqual("image/png", sent.MimeType);
        using var decoded = new Bitmap(new MemoryStream(sent.Bytes));
        Assert.AreEqual((64, 128), (decoded.PixelSize.Width, decoded.PixelSize.Height));
    }

    [TestMethod]
    public async Task AClipFromAPicture_IsMadeByTheHighQualityModel_AndOneFromADescriptionByTheFastOne()
    {
        var frame = Path.Combine(Context, "start.png");
        File.WriteAllBytes(frame, Picture(64, 36));
        var fast   = new Filmer { Pictures = false, Made = [5] };
        var finest = new Filmer { Made = [5] };
        var tool   = new GenerateVideoTool(fast, finest, Files, Framing);

        Assert.IsTrue(tool.Parameters.Any(p => p.Name == "first_frame"), "the high-quality model starts from a picture, so the tool takes one");

        Assert.IsTrue((await tool.InvokeAsync(new JsonObject { ["prompt"] = "a fox in the snow" }, default)).Success);
        Assert.IsTrue((await tool.InvokeAsync(new JsonObject { ["prompt"] = "the fox sits down", ["first_frame"] = frame }, default)).Success);

        Assert.AreEqual("a fox in the snow", fast.Asked.Single().Prompt, "from a description: the fast model");
        Assert.AreEqual("the fox sits down", finest.Asked.Single().Prompt, "from a picture: the high-quality model");
        Assert.IsNotNull(finest.Asked.Single().FirstFrame);
    }

    [TestMethod]
    public void WhereTheModelForPicturesMakesOtherLengths_TheToolSaysWhich()
    {
        var tool = new GenerateVideoTool(new Filmer { Pictures = false, Made = [5] }, new Filmer { Made = [4, 8] }, Files, Framing);

        StringAssert.Contains(tool.Parameters.Single(p => p.Name == "seconds").Description, "5 seconds (4, 8 seconds from a picture)");
    }

    [TestMethod]
    public void WhereNoModelStartsFromAPicture_NoneIsOffered()
    {
        var tool = new GenerateVideoTool(new Filmer { Pictures = false }, null, Files, Framing);

        Assert.IsFalse(tool.Parameters.Any(p => p.Name == "first_frame"));
    }

    private static byte[] Picture(int width, int height)
    {
        using var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var output = new MemoryStream();
        bitmap.Save(output);
        return output.ToArray();
    }

    private sealed class Painter : IImageGenerationProvider
    {
        public int Sources { get; init; } = 1;
        public bool Masking { get; init; }
        public string? Refusal { get; init; }
        public readonly List<ImageGenerationRequest> Asked = [];
        public byte[] Picture { get; init; } = Drawn;
        public ImageUsed? Used { get; init; }

        public string Name => "painter";
        public DataResidency Residency => DataResidency.LeavesMachine;
        public int MaxSources => Sources;

        public int MaxSourcesOf(string model) => Sources;
        public bool Masks => Masking;
        public ImageSettings Settings { get; init; } = new([new(1, 1), new(3, 2), new(2, 3)]);
        public Task<IReadOnlyList<string>> GetAvailableModelsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<GeneratedMedia> GenerateImageAsync(ImageGenerationRequest request, CancellationToken ct = default)
        {
            Asked.Add(request);
            return Refusal is { } refusal
                ? Task.FromException<GeneratedMedia>(new LlmProviderException(refusal))
                : Task.FromResult(new GeneratedMedia(new MediaBytes(Picture, "image/png"), "a fox, curled up") { Used = Used });
        }

        public string ModelName => "Painter";

        public string ModelId => "painter";
    }

    private sealed class Filmer : IVideoGenerationProvider
    {
        public (int Width, int Height)? Frame { get; init; }
        public bool Pictures { get; init; } = true;
        public IReadOnlyList<int> Made { get; init; } = [4, 8, 12];
        public readonly List<VideoGenerationRequest> Asked = [];

        public string Name => "filmer";
        public DataResidency Residency => DataResidency.LeavesMachine;
        public IReadOnlyList<int> Lengths => Made;
        public bool StartsFromImages => Pictures;
        public VideoSettings Settings { get; init; } = new([new(16, 9), new(9, 16)]);
        public (int Width, int Height)? FirstFrameSize(MediaAspect aspect, string? resolution) => Frame;
        public Task<IReadOnlyList<string>> GetAvailableModelsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<GeneratedMedia> GenerateVideoAsync(VideoGenerationRequest request, CancellationToken ct = default)
        {
            Asked.Add(request);
            return Task.FromResult(new GeneratedMedia(new MediaBytes([0, 0, 0, 0x18], "video/mp4")));
        }
    }
}
