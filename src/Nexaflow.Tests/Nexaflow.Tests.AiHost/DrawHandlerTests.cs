using Nexaflow.AiHost;
using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Drawing;
using Nexaflow.AiHost.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.AiHost;

/// <summary>A drawing of several pictures: one request, its pictures from seeds one after another, each sent as it is made.
/// The drawing method is a stand-in that hands back each seed's picture, so no model's files are needed; the real methods'
/// passes are each model's own tests, which need its files.</summary>
[TestClass]
[CoversNode("images-variations")]
public class DrawHandlerTests
{
    /// <summary>Draws nothing: each picture is a pixel holding its pass, handed back after the pass's two steps.</summary>
    private sealed class Passes : IDrawingMethod
    {
        public DrawingMethod Method => DrawingMethod.ZImage;
        public bool Draws(int width, int height) => true;
        public (int Width, int Height) ReadSize(int width, int height) => (width, height);
        public bool TakesNegativePrompts => false;
        public bool TakesLoras => false;
        public int MaxSources => 0;
        public bool Masks => false;

        public async Task DrawAsync(Draw request, DrawingModel model, Func<string, Task> stage, Func<int, int, Task> stepped,
                                    Func<long, SharedBytes, Task> drawn, ModelRegistry.Room room, CancellationToken ct)
        {
            var seeds = DrawingBatch.Seeds(request);
            for (int pass = 0; pass < seeds.Count; pass++)
            {
                var passStepped = DrawingBatch.Pass(stepped, pass, seeds.Count);
                await passStepped(1, 2);
                await passStepped(2, 2);
                await drawn(seeds[pass], SharedBytes.Of([(byte)pass, 0, 0]));
            }
        }
    }

    private static Draw Heron(int count) => new(7, "z-image-turbo", "a heron", 1024, 1024, 41, RequestPriority.Job) { Count = count };

    [TestMethod]
    public async Task ADrawingOfThree_IsAnsweredWithThreePictures_FromSeedsOneAfterAnother_ItsStepsCountedAcrossThem()
    {
        using var host = HeldModelsTests.HostWith(24L << 30);
        var handler = new DrawHandler(host.Registry, new RequestModels(host.Held), [new Passes()]);

        var replies = await InProcessHost.RunAsync(handler, Heron(3));

        var drawn = replies.OfType<Drawn>().ToList();
        CollectionAssert.AreEqual(new long[] { 41, 42, 43 }, drawn.Select(d => d.Seed).ToList(), "each picture says the seed it was drawn from");
        CollectionAssert.AreEqual(new byte[] { 0, 1, 2 }, drawn.Select(d => d.Rgb.Span[0]).ToList(), "in the order they were drawn");
        Assert.IsTrue(drawn.All(d => (d.Width, d.Height) == (1024, 1024)));
        CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4, 5, 6 },
                                  replies.OfType<Progress>().Where(p => p.Stage == DrawHandler.Drawing).Select(p => p.Done).ToList());
        Assert.IsTrue(replies.OfType<Progress>().Where(p => p.Stage == DrawHandler.Drawing).All(p => p.Total == 6),
                      "the steps are the batch's: three pictures of two steps each");
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(Draw.MaxCount + 1)]
    public async Task ADrawingOfNoPictures_OrOfMoreThanOneDrawingMakes_IsRefused(int count)
    {
        using var host = HeldModelsTests.HostWith(24L << 30);
        var handler = new DrawHandler(host.Registry, new RequestModels(host.Held), [new Passes()]);

        var refused = await Assert.ThrowsExactlyAsync<HostRequestException>(() => InProcessHost.RunAsync(handler, Heron(count)));

        Assert.AreEqual(HostErrorKind.Invalid, refused.Kind, refused.Message);
    }
}
