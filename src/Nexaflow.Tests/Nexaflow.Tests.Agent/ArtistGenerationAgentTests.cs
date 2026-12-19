using System.Collections.Concurrent;
using System.Text.Json.Nodes;

using Avalonia.Controls;

using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Providers.Common;

using NSubstitute;

using SkiaSharp;

using static Nexaflow.Tests.Agent.ArtistPages;


namespace Nexaflow.Tests.Agent;

/// <summary>
/// What the person asks a picture or clip model for from the Artist and viewer pages — a new picture from the start page with its
/// settings, a layer drawn, what is selected filled, the canvas grown into new ground, the picture or a layer changed, a clip made
/// from a picture — asked of the same models in the same words as generate_image, generate_layer, fill_selection, expand_canvas,
/// change_picture and generate_video ask them. Each model here keeps every request it is given, and draws a flat picture the size
/// it was given or asked for.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-edit-ai")]
public class ArtistGenerationAgentTests
{
    /// <summary>A picture model that keeps every request, drawing a flat picture: the size of the first it was given, or about 64 pixels
    /// across in the proportions asked.</summary>
    private sealed class Recorder(string name) : IImageGenerationProvider
    {
        public ConcurrentQueue<ImageGenerationRequest> Asked { get; } = [];

        public string Name => name;
        public DataResidency Residency => DataResidency.LeavesMachine;
        public int MaxSources => 4;
        public int MaxSourcesOf(string model) => 4;
        public bool DrawsFromPromptsOf(string model) => true;
        public bool Masks => true;
        public string ModelName => name;
        public string ModelId => name;

        public ImageSettings Settings { get; } = new([new(1, 1), new(16, 9), new(9, 16)])
        {
            Resolutions = ["512", "1024"],
            Details = [ImageDetail.Low, ImageDetail.High],
            Seeds = true,
            NegativePrompts = true,
            TransparentBackgrounds = true,
            Loras = [new ImageLora("ink", "Ink", "inked lines")],
        };

        public Task<IReadOnlyList<string>> GetAvailableModelsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([name]);

        public Task<GeneratedMedia> GenerateImageAsync(ImageGenerationRequest request, CancellationToken ct = default)
        {
            Asked.Enqueue(request);
            var (width, height) = request.Sources is [var first, ..] && SKBitmap.DecodeBounds(first.Bytes) is { Width: > 0 } given
                ? (given.Width, given.Height)
                : (64 * request.Aspect.Width / Math.Max(request.Aspect.Width, request.Aspect.Height), 64 * request.Aspect.Height / Math.Max(request.Aspect.Width, request.Aspect.Height));
            using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            bitmap.Erase(new SKColor((byte)request.Prompt.Length, 120, 200));
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult(new GeneratedMedia(new MediaBytes(png.ToArray(), "image/png")));
        }
    }

    /// <summary>What a request asks, and of the pictures it is given and the area it is to change, their sizes alone.</summary>
    private sealed record Asked(string Prompt, string Aspect, string? Resolution, ImageDetail? Detail, int? Seed, string? KeepOut, bool Transparent,
                                string? Lora, string Sources, string? Mask)
    {
        public static Asked Of(ImageGenerationRequest request) => new(
            request.Prompt, request.Aspect.ToString(), request.Resolution, request.Detail, request.Seed, request.NegativePrompt, request.TransparentBackground,
            request.Lora, string.Join(",", request.Sources.Select(Size)), request.Mask is { } mask ? Size(mask) : null);

        private static string Size(MediaBytes media) => SKBitmap.DecodeBounds(media.Bytes) is var bounds ? $"{bounds.Width}x{bounds.Height}" : "?";
    }

    /// <summary>A workspace that draws with <paramref name="painter"/> — and, for high quality, <paramref name="high"/> — runs its jobs
    /// in the background, and has a model to talk to.</summary>
    private static WorkspaceRuntime Drawing(params (AiAbility Row, IAiProvider Model)[] rows)
    {
        var (runtime, _) = AgentTest.Windowed(tasks: new BackgroundActivityManager(TestRuntimes.CurrentUi()));
        AgentServices.Configured(runtime.AiService, ModelPlays.Answering("Done."), rows);
        return runtime;
    }

    /// <summary>Two pages over <paramref name="sample"/> in <paramref name="runtime"/>, each handing the tools called on it the same rows.</summary>
    private static async Task<(OpenedPage ByHand, OpenedPage ByAgent)> OpenAsync(WorkspaceRuntime runtime, Func<Task<PageSample>> sample,
                                                                               params (AiAbility Row, IAiProvider Model)[] rows)
    {
        var hand = await OpenedPage.OpenAsync(await sample(), runtime);
        var agent = await OpenedPage.OpenAsync(await sample(), runtime);
        // Both: a tool called from either page asks the workspace's models again, and it has these.
        foreach (var (row, model) in rows) hand.Rows[row] = agent.Rows[row] = model;
        return (hand, agent);
    }

    /// <summary>The next request <paramref name="painter"/> is given, once it is.</summary>
    private static async Task<Asked> NextAsync(OpenedPage page, Recorder painter, int before, string because)
    {
        await page.SettleUntilAsync(() => painter.Asked.Count > before, because, turns: 400);
        return Asked.Of(painter.Asked.ElementAt(before));
    }

    private static int LayersOf(OpenedPage page) => ModelOf(page).CurrentDocument?.Picture.All.Count() ?? 0;

    private static Task<PageSample> BlankAsync() => Task.FromResult(new PageSample("Artist", new Dictionary<string, string>()));

    private static async Task SelectAsync(params OpenedPage[] pages)
    {
        foreach (var page in pages)
            await DoneAsync(page, "select_in_picture", new JsonObject
            {
                ["shapes"] = new JsonArray(new JsonObject { ["shape"] = "rectangle", ["box"] = new JsonArray(10, 8, 40, 30) }),
            });
    }

    [TestMethod]
    [AgentCovers("action:Images/Images_StartGenerate")]
    [AgentCovers("action:Images/Images_GeneratePrompt")]
    [AgentCovers("action:Images/Images_GenerateShape")]
    [AgentCovers("action:Images/Images_GenerateSize")]
    [AgentCovers("action:Images/Images_GenerateQuality")]
    [AgentCovers("action:Images/Images_GenerateDetail")]
    [AgentCovers("action:Images/Images_GenerateSeed")]
    [AgentCovers("action:Images/Images_GenerateKeepOut")]
    [AgentCovers("action:Images/Images_GenerateLora")]
    [AgentCovers("action:Images/Images_GenerateTransparent")]
    [CoversNode("images-gen-settings")]
    public void APictureFromTheStartPage_IsAskedForAsGenerateImageAsksForIt() => UiTurns.OnUi(async () =>
    {
        var (standard, high) = (new Recorder("standard"), new Recorder("high"));
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.ImageGeneration, standard), (AiAbility.HighQualityImageGeneration, high) };
        var (byHand, byAgent) = await OpenAsync(Drawing(rows), BlankAsync, rows);
        using var hand = byHand;
        using var agent = byAgent;
        var options = ModelOf(hand).Start.Generation!;

        // The quality first, as it chooses the model whose settings the rest are offered from.
        var quality = options.Qualities[^1];
        hand.Pick("Images_GenerateQuality", quality);
        hand.TypeInto("Images_GeneratePrompt", "a fox asleep in the snow");
        var (shape, size, detail, lora) = (options.Aspects[^1], options.Resolutions[^1], options.Details[^1], options.Loras[^1]);
        hand.Pick("Images_GenerateShape", shape);
        hand.Pick("Images_GenerateSize", size);
        hand.Pick("Images_GenerateDetail", detail);
        hand.Pick("Images_GenerateLora", lora);
        hand.TypeInto("Images_GenerateSeed", "42");
        hand.TypeInto("Images_GenerateKeepOut", "people");
        hand.Toggle("Images_GenerateTransparent");
        hand.Press("Images_StartGenerate");
        var byButtons = await NextAsync(hand, high, 0, "the start page asked the high-quality model");

        var run = await agent.CalledAsync("generate_image", new JsonObject
        {
            ["prompt"] = "a fox asleep in the snow", ["shape"] = shape.Value, ["resolution"] = size.Value, ["quality"] = quality.Value,
            ["detail"] = detail.Value, ["lora"] = lora.Value, ["seed"] = 42, ["negative_prompt"] = "people", ["transparent_background"] = true,
        });
        run.AssertCalledOnce("generate_image");
        Assert.AreEqual(byButtons, await NextAsync(agent, high, 1, "generate_image asked the high-quality model"), "the start page and generate_image ask alike");
        Assert.IsTrue(standard.Asked.IsEmpty, "high quality chosen, the standard model is asked nothing");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersGenerate")]
    [AgentCovers("action:Images/Image_LayersGenerateGo")]
    [CoversNode("images-edit-ai-generate-layer")]
    public void ALayerDrawn_IsAskedForAsGenerateLayerAsksForIt() => UiTurns.OnUi(async () =>
    {
        var painter = new Recorder("painter");
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.ImageGeneration, painter), (AiAbility.ImageEditing, painter) };
        var (byHand, byAgent) = await OpenAsync(Drawing(rows), () => LayeredAsync(), rows);
        using var hand = byHand;
        using var agent = byAgent;
        int layers = LayersOf(hand);

        hand.Press("Image_LayersGenerate");
        hand.TypeInto("Images_GeneratePrompt", "a red kite");
        hand.Press("Image_LayersGenerateGo");
        var byButtons = await NextAsync(hand, painter, 0, "the layers panel asked for a layer");
        await DoneAsync(agent, "generate_layer", new JsonObject { ["description"] = "a red kite" });
        var byTool = await NextAsync(agent, painter, 1, "generate_layer asked for a layer");

        Assert.AreEqual(byButtons with { Seed = null }, byTool with { Seed = null }, "the layers panel and generate_layer ask alike");
        await hand.SettleUntilAsync(() => LayersOf(hand) == layers + 1 && LayersOf(agent) == layers + 1, "the layer drawn lands on each", turns: 400);
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_SelectGenerateFill")]
    [AgentCovers("action:Images/Image_SelectFillPrompt")]
    [AgentCovers("action:Images/Image_SelectFillGo")]
    [CoversNode("images-edit-ai-fill-selection")]
    public void WhatIsSelected_IsFilledAsFillSelectionFillsIt() => UiTurns.OnUi(async () =>
    {
        var painter = new Recorder("painter");
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.ImageGeneration, painter), (AiAbility.ImageEditing, painter) };
        var (byHand, byAgent) = await OpenAsync(Drawing(rows), () => LayeredAsync(), rows);
        using var hand = byHand;
        using var agent = byAgent;
        await SelectAsync(hand, agent);
        hand.Choose("Image_EditToolSelect");



        hand.Press("Image_SelectGenerateFill");
        hand.TypeInto("Image_SelectFillPrompt", "a red kite");
        hand.Press("Image_SelectFillGo");
        var byButtons = await NextAsync(hand, painter, 0, "the selection's Fill asked");
        await DoneAsync(agent, "fill_selection", new JsonObject { ["description"] = "a red kite" });
        var byTool = await NextAsync(agent, painter, 1, "fill_selection asked");

        Assert.AreEqual(byButtons with { Seed = null }, byTool with { Seed = null }, "the selection's Fill and fill_selection ask alike");
        await AssertDescribedAlikeAsync(hand, agent, "the selection filled by hand and by fill_selection");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditCropGenerate")]
    [AgentCovers("action:Images/Image_EditCropGeneratePrompt")]
    [AgentCovers("action:Images/Image_EditCropGenerateGo")]
    [CoversNode("images-edit-ai-expand-canvas")]
    public void ACropReachingPastThePhoto_IsFilledAsExpandCanvasFillsIt() => UiTurns.OnUi(async () =>
    {
        var painter = new Recorder("painter");
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.ImageGeneration, painter), (AiAbility.ImageEditing, painter) };
        var (byHand, byAgent) = await OpenAsync(Drawing(rows), PhotoAsync, rows);
        using var hand = byHand;
        using var agent = byAgent;
        hand.Choose("Image_EditToolCrop");
        hand.Toggle("Image_EditCropGenerate");

        var editor = ModelOf(hand).Editor;
        var shown = editor.ShownCrop!.Value;
        editor.BeginCropDrag(Nexaflow.Features.Images.Editing.Rendering.CropHandle.Right, new SKPoint(shown.Right, shown.MidY));
        editor.ContinueCropDrag(new SKPoint(shown.Right + shown.Width / 4, shown.MidY));
        editor.EndCropDrag();
        hand.Settle();
        var area = editor.NewArea ?? throw new AssertFailedException("the crop reaches past the photo's right edge");

        hand.TypeInto("Image_EditCropGeneratePrompt", "more of the meadow");
        hand.Press("Image_EditCropGenerateGo");
        var byButtons = await NextAsync(hand, painter, 0, "the crop's new ground was asked for");
        await DoneAsync(agent, "expand_canvas", new JsonObject
        {
            ["left"] = area.Left, ["top"] = area.Top, ["right"] = area.Right, ["bottom"] = area.Bottom, ["description"] = "more of the meadow",
        });
        var byTool = await NextAsync(agent, painter, 1, "expand_canvas asked");

        Assert.AreEqual(byButtons with { Seed = null }, byTool with { Seed = null }, "the crop's new ground and expand_canvas ask alike");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_LayersCanvasGenerate")]
    [AgentCovers("action:Images/Image_LayersCanvasGeneratePrompt")]
    [AgentCovers("action:Images/Image_LayersCanvasGenerateGo")]
    [CoversNode("images-edit-ai-expand-canvas")]
    public void ACanvasGrown_IsFilledAsExpandCanvasFillsIt() => UiTurns.OnUi(async () =>
    {
        var painter = new Recorder("painter");
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.ImageGeneration, painter), (AiAbility.ImageEditing, painter) };
        var (byHand, byAgent) = await OpenAsync(Drawing(rows), () => LayeredAsync(), rows);
        using var hand = byHand;
        using var agent = byAgent;
        var picture = ModelOf(hand).CurrentDocument!.Picture;


        hand.TypeInto("Image_LayersCanvasWidth", ((int)picture.Width + 20).ToString(System.Globalization.CultureInfo.InvariantCulture));
        hand.TypeInto("Image_LayersCanvasHeight", ((int)picture.Height + 10).ToString(System.Globalization.CultureInfo.InvariantCulture));
        hand.Choose("Image_LayersAnchorTopLeft");
        hand.Toggle("Image_LayersCanvasGenerate");
        hand.TypeInto("Image_LayersCanvasGeneratePrompt", "more sky");
        hand.Press("Image_LayersCanvasGenerateGo");
        var byButtons = await NextAsync(hand, painter, 0, "the canvas's new ground was asked for");
        await DoneAsync(agent, "expand_canvas", new JsonObject { ["right"] = 20, ["bottom"] = 10, ["description"] = "more sky" });
        var byTool = await NextAsync(agent, painter, 1, "expand_canvas asked");

        Assert.AreEqual(byButtons with { Seed = null }, byTool with { Seed = null }, "the canvas grown into new ground and expand_canvas ask alike");
        await AssertDescribedAlikeAsync(hand, agent, "the canvas grown by hand and by expand_canvas");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_EditChangeWhole")]
    [AgentCovers("action:Images/Image_EditChangeLayer")]
    [AgentCovers("action:Images/Image_EditChangePrompt")]
    [AgentCovers("action:Images/Image_EditChangeGo")]
    [CoversNode("images-edit-ai-change-picture")]
    public void ThePictureOrALayer_IsChangedAsChangePictureChangesIt() => UiTurns.OnUi(async () =>
    {
        var painter = new Recorder("painter");
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.ImageGeneration, painter), (AiAbility.ImageEditing, painter) };
        var (byHand, byAgent) = await OpenAsync(Drawing(rows), () => LayeredAsync(), rows);
        using var hand = byHand;
        using var agent = byAgent;

        hand.Choose("Image_EditToolAdjust");
        int asked = 0;
        foreach (var (button, what) in new[] { ("Image_EditChangeWhole", "picture"), ("Image_EditChangeLayer", "layer") })
        {
            hand.Choose(button);
            hand.TypeInto("Image_EditChangePrompt", "make it night");
            hand.Press("Image_EditChangeGo");
            var byButtons = await NextAsync(hand, painter, asked++, $"{button}'s change was asked for");
            await DoneAsync(agent, "change_picture", new JsonObject { ["instruction"] = "make it night", ["what"] = what });
            var byTool = await NextAsync(agent, painter, asked++, $"change_picture's {what} was asked for");
            Assert.AreEqual(byButtons with { Seed = null }, byTool with { Seed = null }, $"{button} and change_picture's {what} ask alike");
        }
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_MakeVideo")]
    [AgentCovers("action:Images/Image_MakeVideoDescription")]
    [AgentCovers("action:Images/Image_MakeVideoPortrait")]
    [AgentCovers("action:Images/Image_MakeVideoLandscape")]
    [AgentCovers("action:Images/Image_MakeVideoLength")]
    [AgentCovers("action:Images/Image_MakeVideoStart")]
    [CoversNode("agent-generation-tools")]
    public void AClipFromThePictureShown_IsAskedForAsGenerateVideoAsksForIt() => UiTurns.OnUi(async () =>
    {
        var asked = new ConcurrentQueue<VideoGenerationRequest>();
        var filmer = Substitute.For<IVideoGenerationProvider>();
        filmer.Name.Returns("filmer");
        filmer.IsAvailable.Returns(true);
        filmer.StartsFromImages.Returns(true);
        filmer.Lengths.Returns([4, 8]);
        filmer.Settings.Returns(new VideoSettings([new(16, 9), new(9, 16)]));
        filmer.GenerateVideoAsync(Arg.Do<VideoGenerationRequest>(asked.Enqueue), Arg.Any<CancellationToken>())
              .Returns(Task.FromResult(new GeneratedMedia(new MediaBytes([0, 0, 0, 0x18], "video/mp4"))));
        var rows = new (AiAbility, IAiProvider)[] { (AiAbility.VideoGeneration, filmer) };
        // A picture generate_video takes as it is: the viewer hands any picture it shows over as a PNG.
        var picture = TestSampleData.Files("images").Order(StringComparer.Ordinal).First(path => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg");
        var (byHand, byAgent) = await OpenAsync(Drawing(rows), () => Task.FromResult(new PageSample("Images", new Dictionary<string, string> { ["paths"] = picture })), rows);
        using var hand = byHand;
        using var agent = byAgent;

        static (string Prompt, string Aspect, int Seconds, string? Frame) Of(VideoGenerationRequest request) =>
            (request.Prompt, request.Aspect.ToString(), request.Seconds, request.FirstFrame is { } frame && SKBitmap.DecodeBounds(frame.Bytes) is var b ? $"{b.Width}x{b.Height}" : null);

        int made = 0;
        foreach (var (button, shape, seconds) in new[] { ("Image_MakeVideoPortrait", "portrait", 4), ("Image_MakeVideoLandscape", "landscape", 8) })
        {
            hand.Press("Image_MakeVideo");
            await hand.SettleUntilAsync(() => hand.Named<TextBox>("Image_MakeVideoDescription").IsEffectivelyVisible, "the box opens");
            hand.TypeInto("Image_MakeVideoDescription", "the fox wakes and runs off");
            hand.Choose(button);
            hand.Pick("Image_MakeVideoLength", hand.Named<ComboBox>("Image_MakeVideoLength").Items.OfType<ClipLength>().First(length => length.Seconds == seconds));
            hand.Press("Image_MakeVideoStart");
            await hand.SettleUntilAsync(() => asked.Count > made, $"{button}'s clip was asked for", turns: 400);
            var byButtons = Of(asked.ElementAt(made++));

            var run = await agent.CalledAsync("generate_video", new JsonObject
            {
                ["prompt"] = "the fox wakes and runs off", ["shape"] = shape, ["seconds"] = seconds, ["first_frame"] = picture,
            });
            run.AssertCalledOnce("generate_video");
            await agent.SettleUntilAsync(() => asked.Count > made, $"generate_video's {shape} clip was asked for: {run.AnswerToStep(0)}", turns: 400);
            Assert.AreEqual(byButtons, Of(asked.ElementAt(made++)), $"{button} and generate_video's {shape} clip from the picture ask alike");
        }
    });
}
