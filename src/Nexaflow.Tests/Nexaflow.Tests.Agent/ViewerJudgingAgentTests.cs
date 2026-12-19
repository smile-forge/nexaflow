using System.Text.Json.Nodes;

using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.Features.Images.Model;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Media.Pictures.Metadata;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Runtimes;

using SkiaSharp;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// Judging pictures in the viewer, by its stars, its reject button and Keep sharpest, and by rate_picture and keep_sharpest alike:
/// each over its own copy of a set of shots — a burst of one scene taken three times a second apart, each blurred less or more,
/// and a picture alone — as JPEGs that say when they were taken and hold a rating.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images-ai-act")]
public class ViewerJudgingAgentTests
{
    private static readonly DateTime Noon = new(2026, 6, 1, 12, 0, 0);

    private static ImageViewModel ModelOf(OpenedPage page) => (ImageViewModel)page.ViewModel;

    /// <summary>The set of shots, written afresh: its own folder, so what is rated is this page's alone.</summary>
    internal static PageSample Shots(int count = 4)
    {
        var dir = TestTemp.CreateSubdirectory("agent-shots-").FullName;
        var editing = new ImageEditingServices(VirtualFileSystem.Instance);
        string[] paths =
        [
            Shot(editing, dir, "a.jpg", Noon, blur: 1.5f),
            Shot(editing, dir, "b.jpg", Noon.AddSeconds(1), blur: 0),
            Shot(editing, dir, "c.jpg", Noon.AddSeconds(2), blur: 3),
            Shot(editing, dir, "d.jpg", null, blur: 0),
        ];
        return new PageSample("Images", new Dictionary<string, string> { ["paths"] = string.Join('|', paths.Take(count)) });
    }

    private static string Shot(ImageEditingServices editing, string dir, string name, DateTime? taken, float blur)
    {
        using var scene = new SKBitmap(320, 240);
        using (var canvas = new SKCanvas(scene))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            if (blur > 0) paint.ImageFilter = SKImageFilter.CreateBlur(blur, blur);
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(320, 0), [new SKColor(20, 30, 40), new SKColor(200, 210, 220)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, 320, 240, paint);
            paint.Shader = null;
            for (int i = 0; i < 6; i++)
            {
                paint.Color = i % 2 == 0 ? new SKColor(250, 250, 250) : new SKColor(10, 10, 10);
                canvas.DrawRect(20 + i * 45, 40 + (i % 3) * 50, 30, 30, paint);
                canvas.DrawCircle(40 + i * 45, 190, 12, paint);
            }
        }
        using var data = scene.Encode(SKEncodedImageFormat.Jpeg, 95);
        var file = data.ToArray();
        if (taken is { } when) file = editing.Metadata.Write(file, ImageContainer.Jpeg, new MetadataBlocks { Exif = ExifShots.Block(when) });
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, file);
        return path;
    }

    private static string Ratings(OpenedPage page) => string.Join(",", ModelOf(page).Thumbnails.Select(t => t.Rating.Stars));

    [TestMethod]
    [AgentCovers("action:Images/Image_RateStar1")]
    [AgentCovers("action:Images/Image_RateStar2")]
    [AgentCovers("action:Images/Image_RateStar3")]
    [AgentCovers("action:Images/Image_RateStar4")]
    [AgentCovers("action:Images/Image_RateStar5")]
    [AgentCovers("action:Images/Image_RateReject")]
    [AgentCovers("tool:Images/rate_picture")]
    public void Stars_AndARejection_JudgeThePictureAsRatePictureJudgesIt() => UiTurns.OnUi(async () =>
    {
        using var hand = await OpenedPage.OpenAsync(Shots());
        using var agent = await OpenedPage.OpenAsync(Shots());

        for (int stars = 1; stars <= 5; stars++)
        {
            hand.Press($"Image_RateStar{stars}");
            await agent.AnsweredAsync("rate_picture", new JsonObject { ["stars"] = stars });
            Assert.AreEqual(PictureRating.FromStars(stars), ModelOf(hand).CurrentRating, $"{stars} stars pressed");
            Assert.AreEqual(Ratings(hand), Ratings(agent), $"{stars} stars pressed and rate_picture's {stars}");
        }

        hand.Press("Image_RateReject");
        StringAssert.Contains(await agent.AnsweredAsync("rate_picture", new JsonObject { ["reject"] = true }), "rejected");
        Assert.AreEqual(Ratings(hand), Ratings(agent), "Reject and rate_picture's reject");

        hand.Press("Image_RateReject");
        await agent.AnsweredAsync("rate_picture", new JsonObject { ["reject"] = false });
        Assert.AreEqual(PictureRating.None, ModelOf(hand).CurrentRating, "Reject pressed again takes the rejection back");
        Assert.AreEqual(Ratings(hand), Ratings(agent), "Reject pressed again and rate_picture's reject false");

        StringAssert.Contains(await agent.AnsweredAsync("get_image_info"), "Rating: unrated", "the model is told the picture's rating");
    });

    [TestMethod]
    [AgentCovers("action:Images/Image_KeepSharpest")]
    [AgentCovers("tool:Images/keep_sharpest")]
    [CoversNode("images-bursts")]
    public void KeepingTheSharpest_RejectsWhatKeepSharpestRejects() => UiTurns.OnUi(async () =>
    {
        var (runtime, window) = AgentTest.Windowed();
        window.Answers = true;   // the person agrees to Keep sharpest's question
        using var hand = await OpenedPage.OpenAsync(Shots(), runtime);
        using var agent = await OpenedPage.OpenAsync(Shots(), runtime);

        hand.Toggle("Image_Bursts");
        await hand.SettleUntilAsync(() => !ModelOf(hand).IsFindingBursts, "the set read for bursts", turns: 600);
        hand.Press("Image_KeepSharpest");
        await hand.SettleUntilAsync(() => ModelOf(hand).Thumbnails.Any(t => t.IsRejected), "Keep sharpest rejected the rest", turns: 200);

        var run = await agent.CalledAsync("keep_sharpest");
        run.AssertCalledOnce("keep_sharpest");
        Assert.AreEqual(1, run.Approver.BatchRequests, "the person is asked before anything is rejected");
        StringAssert.Contains(run.AnswerToStep(0), "rejected 2");
        Assert.AreEqual(Ratings(hand), Ratings(agent), "Keep sharpest and keep_sharpest reject alike");
        Assert.AreEqual("-1,0,-1,0", Ratings(agent), "the burst's two softer shots rejected, its sharpest and the picture alone kept");
    });
}
