using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Generation;
using Nexaflow.AiHost.Models;

namespace Nexaflow.AiHost.Drawing;

/// <summary>
/// Draws with Z-Image's three parts: the prompt read once, then the sampler's Euler steps through the denoiser, then the
/// latents decoded. Each part is held only for its own stage: once a stage is done its part is idle, and the registry
/// may unload it to make room for the next — so a picture needs room for its largest part, not all three at once.
/// </summary>
internal sealed class ZImageDrawing(ModelRegistry models, GpuScheduler gpu) : IDrawingMethod
{
    public DrawingMethod Method => DrawingMethod.ZImage;

    public bool Draws(int width, int height) => ZImageSampler.Draws(width, height);

    public (int Width, int Height) ReadSize(int width, int height) => throw new NotSupportedException("Z-Image draws from a prompt alone.");

    public bool TakesNegativePrompts => false;

    public bool TakesLoras => false;

    public int MaxSources => 0;

    public bool Masks => false;

    public async Task DrawAsync(Draw request, DrawingModel model, Func<string, Task> stage, Func<int, int, Task> stepped, Func<long, SharedBytes, Task> drawn, ModelRegistry.Room room, CancellationToken ct)
    {
        var lane  = gpu.Open(request.Priority);
        int h = request.Height / ZImageSampler.PixelsPerLatent, w = request.Width / ZImageSampler.PixelsPerLatent;
        var seeds = DrawingBatch.Seeds(request);

        (float[] Caption, int Rows, int Width) caption;
        using (var lease = await models.AcquireAsync(model.Parts[DrawingParts.PromptEncoder], resident: false, stage, ct, room))
        {
            var encoder = lease.As<ZImagePromptEncoder>();
            await stepped(0, model.Steps * seeds.Count);
            using (await lane.NextAsync(model.Parts[DrawingParts.PromptEncoder].Device, ct))
            {
                ct.ThrowIfCancellationRequested();
                caption = encoder.Encode(encoder.Tokenize(request.Prompt));
            }
        }
        var (rows, padding, rowPositions) = ZImageSampler.PromptRows(caption.Caption, caption.Rows, caption.Width);
        var positions = ZImageSampler.ImagePositions(h, w, padding.Length);
        var sigmas    = ZImageSampler.Sigmas(model.Steps, model.Shift);

        for (int pass = 0; pass < seeds.Count; pass++)
        {
            var passStepped = DrawingBatch.Pass(stepped, pass, seeds.Count);
            var latents = ZImageSampler.Noise(seeds[pass], h, w);
            using (var lease = await models.AcquireAsync(model.Parts[DrawingParts.Denoiser], resident: false, stage, ct, room))
            {
                var denoiser = lease.As<ZImageDenoiser>();
                for (int step = 0; step < model.Steps; step++)
                {
                    float[] velocity;
                    using (await lane.NextAsync(model.Parts[DrawingParts.Denoiser].Device, ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        velocity = denoiser.Velocity(ZImageSampler.Patchify(latents, h, w), positions, rows, padding, rowPositions,
                                                     1f - sigmas[step], lastStep: step == model.Steps - 1);
                    }
                    ZImageSampler.Step(latents, velocity, h, w, sigmas[step + 1] - sigmas[step]);
                    await passStepped(step + 1, model.Steps);
                }
            }

            float[] pixels;
            using (var lease = await models.AcquireAsync(model.Parts[DrawingParts.Decoder], resident: false, stage, ct, room))
            using (await lane.NextAsync(model.Parts[DrawingParts.Decoder].Device, ct))
            {
                ct.ThrowIfCancellationRequested();
                pixels = lease.As<ZImageDecoder>().Decode(latents, h, w);
            }
            await drawn(seeds[pass], DecodedPixels.Rgb(pixels, request.Height, request.Width));
        }
    }
}
