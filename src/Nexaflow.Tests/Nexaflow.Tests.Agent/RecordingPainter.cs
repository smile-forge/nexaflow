using System.Collections.Concurrent;

using Nexaflow.Providers.Common;

using SkiaSharp;

namespace Nexaflow.Tests.Agent;

/// <summary>A picture model that keeps every request, drawing a flat picture: the size of the first it was given, or about 64 pixels
/// across in the proportions asked.</summary>
internal sealed class RecordingPainter(string name) : IImageGenerationProvider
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
