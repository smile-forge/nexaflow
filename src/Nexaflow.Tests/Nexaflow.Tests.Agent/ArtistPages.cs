using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.CuttingOut;
using Nexaflow.Features.Images.Editing.Erasing;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Restoring;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Session.Models;
using SkiaSharp;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// What the agent tests of the Artist page share: a photo's page and a layered picture's, a tool's answer to the model, and the proof
/// that a button and the tool that does what it does leave a picture alike — two pages, one worked by hand and one by the agent,
/// described to the model alike.
/// </summary>
internal static partial class ArtistPages
{
    public static ArtistViewModel ModelOf(OpenedPage page) => (ArtistViewModel)page.ViewModel;

    /// <summary>A layered picture of one empty 64 × 48 layer, as <paramref name="change"/> makes it, written to a folder of its own.</summary>
    public static async Task<PageSample> LayeredAsync(Func<LayeredPicture, LayeredPicture>? change = null)
    {
        var folder = TestTemp.CreateSubdirectory("artist-layers-").FullName;
        var files = VirtualFileSystem.Instance;
        using var services = new ImageEditingServices(files, new ImageRecipeStore(TimeSpan.FromHours(1)),
                                                      new RestoredPictures(Path.Combine(folder, "restored"), RestoredPictures.DefaultBudget),
                                                      new CutOutMasks(Path.Combine(folder, "cutouts"), CutOutMasks.DefaultBudget),
                                                      new ErasedPictures(Path.Combine(folder, "erased"), ErasedPictures.DefaultBudget));
        var path = Path.Combine(folder, "canvas.ora");
        var picture = LayeredPicture.Blank(64, 48, LayerBackground.Transparent, "Layer 1");
        await services.WriteLayeredAsync(change?.Invoke(picture) ?? picture, path);
        return Sample(path);
    }

    public static PageSample Sample(string path) => new("Artist", new Dictionary<string, string> { ["path"] = path });

    /// <summary>Calls a tool as the model does, through the agent loop, and gives what the model was answered.</summary>
    public static async Task<string> AnswerAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        return run.AnswerToStep(0);
    }

    /// <summary>Calls a tool as the model does and says it did what it was asked: a parity proof's tool call that was refused would leave
    /// both pages as they were, and alike.</summary>
    public static async Task<string> DoneAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var answer = await AnswerAsync(page, tool, arguments);
        Assert.IsFalse(answer.Contains($"## {tool} (error)", StringComparison.Ordinal), $"{tool} was refused: {answer}");
        return answer;
    }

    /// <summary>What describe_picture tells the model of the page now.</summary>
    public static async Task<string> DescribedAsync(OpenedPage page)
    {
        var answer = await page.Tools.Single(tool => tool.Name == "describe_picture").InvokeAsync([], CancellationToken.None);
        return answer.ModelText;
    }

    /// <summary>What every pixel layer of the page's picture holds, a hash a layer, top first: what describe_picture's bounds cannot tell apart.</summary>
    public static string PixelsOf(OpenedPage page)
    {
        if (ModelOf(page).CurrentDocument?.Picture is not { } picture) return string.Empty;
        var whole = new SKRectI(0, 0, (int)picture.Width, (int)picture.Height);
        return string.Join(",", picture.All.OfType<PixelLayer>().Select(layer => Convert.ToHexString(SHA256.HashData(layer.Pixels.Read(whole)))[..12]));
    }

    /// <summary>
    /// Two pages over one picture each — what <paramref name="sample"/> gives, made twice — in a runtime whose picture models are
    /// <see cref="PictureModelDoubles"/>: the first worked by hand, the second by the agent.
    /// </summary>
    public static async Task<(OpenedPage ByHand, OpenedPage ByAgent, PictureModelDoubles Models)> PairAsync(Func<Task<PageSample>> sample)
    {
        var (runtime, models) = PictureModelDoubles.Runtime();
        return await PairAsync(runtime, sample, models);
    }

    /// <summary>Two pages over one picture each, as <see cref="PairAsync(Func{Task{PageSample}})"/> opens them, in <paramref name="runtime"/>.</summary>
    public static async Task<(OpenedPage ByHand, OpenedPage ByAgent, PictureModelDoubles Models)> PairAsync(WorkspaceRuntime runtime, Func<Task<PageSample>> sample,
                                                                                                          PictureModelDoubles models)
    {
        var byHand = await OpenedPage.OpenAsync(await sample(), runtime);
        var byAgent = await OpenedPage.OpenAsync(await sample(), runtime);
        return (byHand, byAgent, models);
    }

    /// <summary>A photo's copy of its own.</summary>
    public static Task<PageSample> PhotoAsync() => Task.FromResult(PageSamples.Artist().OnACopy());

    /// <summary>How long a picture model's job is given to come due — well inside what a test on the UI thread is given.</summary>
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Says the two pages are described to the model alike, once whatever a button or a tool set going has come due — a picture
    /// model's job finishes over turns of the dispatcher.
    /// </summary>
    public static async Task AssertDescribedAlikeAsync(OpenedPage byHand, OpenedPage byAgent, string because)
    {
        string hand = "", agent = "";
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed < Settling;)
        {
            byHand.Settle();
            byAgent.Settle();
            (hand, agent) = (Comparable(await DescribedAsync(byHand)), Comparable(await DescribedAsync(byAgent)));
            if (hand == agent) return;
            await Task.Delay(25);
        }
        Assert.AreEqual(hand, agent, because);
    }

    /// <summary>
    /// A description less what two pages never share: the panel each shows — a tool leaves the person's panel as it was — and the
    /// ids their layers were each given, a layer named instead by where it stands.
    /// </summary>
    private static string Comparable(string described)
    {
        if (JsonNode.Parse(described) is not JsonObject picture) return described;
    picture.Remove("tool");
        if (picture["annotations"] is JsonArray notes)
            for (int at = 0; at < notes.Count; at++)
                if (notes[at] is JsonObject note) note["id"] = $"#{at}";
        if (picture["layers"] is JsonArray layers)
            for (int at = 0; at < layers.Count; at++)
                if (layers[at] is JsonObject layer)
                {
                    layer["id"] = $"#{at}";
                    // A picture drawn with no seed asked is drawn from one the model chose, a new one each time.
                    if (layer["made"] is JsonValue made && made.TryGetValue(out string? how)) layer["made"] = SeedChosen().Replace(how, "seed #");
                }
        return picture.ToJsonString(Indented);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"seed \d+")]
    private static partial System.Text.RegularExpressions.Regex SeedChosen();

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Says the two pages' recipes are alike by <paramref name="part"/>, once whatever was set going has come due.</summary>
    public static async Task AssertAlikeAsync<T>(OpenedPage byHand, OpenedPage byAgent, Func<ImageRecipe, T> part, string because)
    {
        T hand = default!, agent = default!;
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed < Settling;)
        {
            byHand.Settle();
            byAgent.Settle();
            (hand, agent) = (part(ModelOf(byHand).CurrentRecipe), part(ModelOf(byAgent).CurrentRecipe));
            if (Equals(hand, agent)) return;
            await Task.Delay(25);
        }
        Assert.AreEqual(hand, agent, because);
    }
}
