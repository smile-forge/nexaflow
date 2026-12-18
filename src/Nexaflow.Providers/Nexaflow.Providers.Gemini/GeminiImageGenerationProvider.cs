using Google.GenAI;
using Google.GenAI.Types;
using Nexaflow.Providers.Common;

namespace Nexaflow.Providers.Gemini;

/// <summary>
/// Google's image models. Gemini's own (gemini-…-image) draw from a prompt or work from up to three pictures in ten
/// proportions — from Gemini 3 at 1K, 2K or 4K, but for the Lite ones — and may say something about what they drew;
/// Imagen draws from a prompt only, in five.
/// </summary>
public sealed class GeminiImageGenerationProvider : IImageGenerationProvider
{
    /// <summary>How many pictures a Gemini image model is given to work from — the most it is documented to work well with.</summary>
    private const int GeminiSources = 3;

    private readonly GeminiConfig               _config;
    private readonly IBackgroundActivityManager _activityManager;
    private readonly string                     _model;
    private Client?                             _client;

    public GeminiImageGenerationProvider(IBackgroundActivityManager activityManager, GeminiConfig config, ProviderModel model)
    {
        _activityManager = activityManager;
        _config          = config;
        _model           = model.Model;
    }

    public string Name => GeminiLlmProvider.ProviderName;

    public string? LastModelListError { get; private set; }

    private Client Client => _client ??= new Client(apiKey: _config.ApiKey);

    public DataResidency Residency => DataResidency.LeavesMachine;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(_config.ApiKey);

    public int MaxSources => MaxSourcesOf(_model);

    public int MaxSourcesOf(string model) => IsImagen(model) ? 0 : GeminiSources;

    public bool Masks => false;

    public ImageSettings Settings => SettingsOf(_model);

    public string ModelName => _model;

    public string ModelId => _model;

    /// <summary>What each model draws with; the first of each shape is the one it was drawn in before any other was offered. Imagen
    /// draws up to <see cref="ImagenPictures"/> pictures in a request, Gemini's own image models one at a time.</summary>
    internal static ImageSettings SettingsOf(string model) => IsImagen(model)
        ? new([new(1, 1), new(16, 9), new(9, 16), new(4, 3), new(3, 4)]) { MaxPictures = ImagenPictures }
        : new([new(1, 1), new(16, 9), new(9, 16), new(3, 2), new(2, 3), new(4, 3), new(3, 4), new(5, 4), new(4, 5), new(21, 9)])
        {
            Resolutions = model.StartsWith("gemini-2", StringComparison.OrdinalIgnoreCase) || model.Contains("lite", StringComparison.OrdinalIgnoreCase)
                ? []
                : ["1K", "2K", "4K"],
        };

    /// <summary>The most pictures Imagen draws in one request.</summary>
    internal const int ImagenPictures = 4;

    public async Task<IReadOnlyList<string>> GetAvailableModelsAsync(CancellationToken ct = default)
    {
        try
        {
            var names = await GeminiModels.ListAsync(Client, IsImageModel, ct);
            LastModelListError = null;
            return names;
        }
        catch (Exception ex)
        {
            LastModelListError = ex.Message;
            return [];
        }
    }

    internal static bool IsImageModel(string model) =>
        IsImagen(model) || (model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase) && model.Contains("-image", StringComparison.OrdinalIgnoreCase));

    internal static bool IsImagen(string model) => model.StartsWith("imagen", StringComparison.OrdinalIgnoreCase);

    public async Task<GeneratedMedia> GenerateImageAsync(ImageGenerationRequest request, CancellationToken ct = default) =>
        (await BatchAsync(request, 1, ct))[0];

    /// <summary><paramref name="count"/> pictures of one request in one call; Imagen answers with them all at once.</summary>
    public async IAsyncEnumerable<GeneratedMedia> GenerateImagesAsync(ImageGenerationRequest request, int count,
                                                                      [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var made in await BatchAsync(request, count, ct)) yield return made;
    }

    private async Task<IReadOnlyList<GeneratedMedia>> BatchAsync(ImageGenerationRequest request, int count, CancellationToken ct)
    {
        if (request.Sources.Count > MaxSources)
            throw new ArgumentException($"{_model} works from at most {MaxSources} picture(s).", nameof(request));
        if (request.Mask is not null)
            throw new ArgumentException($"{_model} takes no mask.", nameof(request));
        if (Settings.Refusal(request) is { } refused) throw new ArgumentException($"{_model}: {refused}", nameof(request));
        if (count < 1 || count > Settings.MaxPictures)
            throw new ArgumentException($"{_model} draws 1 to {Settings.MaxPictures} pictures at once.", nameof(count));

        var activity = _activityManager.StartActivity($"Gemini image ({_model})…");
        try
        {
            IReadOnlyList<GeneratedMedia> made = IsImagen(_model) ? await DrawAsync(request, count, ct) : [await ConverseAsync(request, ct)];
            activity.Complete();
            return made;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            activity.Complete();
            throw;
        }
        catch (Exception ex)
        {
            activity.Fail(ex.Message);
            throw ex as LlmProviderException ?? new LlmProviderException($"Gemini image failed: {ex.Message}", ex);
        }
    }

    private async Task<IReadOnlyList<GeneratedMedia>> DrawAsync(ImageGenerationRequest request, int count, CancellationToken ct) =>
        ReadDrawn(await Client.Models.GenerateImagesAsync(_model, request.Prompt, DrawConfig(request, count), ct));

    /// <summary>What Imagen is asked for: <paramref name="count"/> pictures in the request's proportions.</summary>
    internal static GenerateImagesConfig DrawConfig(ImageGenerationRequest request, int count) =>
        new() { NumberOfImages = count, AspectRatio = request.Aspect.ToString() };

    /// <summary>Every picture Imagen drew, in order, leaving out any it withheld; where it withheld them all, why.</summary>
    internal static IReadOnlyList<GeneratedMedia> ReadDrawn(GenerateImagesResponse response)
    {
        var drawn = response.GeneratedImages ?? [];
        var made  = drawn.Where(d => d.Image?.ImageBytes is { Length: > 0 })
                         .Select(d => new GeneratedMedia(new MediaBytes(d.Image!.ImageBytes!, d.Image.MimeType ?? "image/png"), d.EnhancedPrompt))
                         .ToList();
        if (made.Count > 0) return made;
        throw new LlmProviderException(drawn.Select(d => d.RaiFilteredReason).FirstOrDefault(reason => reason is not null) is { } withheld
                                           ? $"the picture was withheld: {withheld}"
                                           : "no picture came back");
    }

    private async Task<GeneratedMedia> ConverseAsync(ImageGenerationRequest request, CancellationToken ct)
    {
        var config = new GenerateContentConfig
        {
            ResponseModalities = ["TEXT", "IMAGE"],
            ImageConfig        = new ImageConfig { AspectRatio = request.Aspect.ToString(), ImageSize = request.Resolution?.ToUpperInvariant() },
        };
        var response = await Client.Models.GenerateContentAsync(_model, Ask(request), config, ct);
        return Read(response);
    }

    /// <summary>The prompt, then the pictures it speaks of.</summary>
    internal static Content Ask(ImageGenerationRequest request) => new()
    {
        Role  = "user",
        Parts =
        [
            new Part { Text = request.Prompt },
            .. request.Sources.Select(s => new Part { InlineData = new Blob { Data = s.Bytes, MimeType = s.MimeType } }),
        ],
    };

    /// <summary>The picture a reply holds, with whatever it said beside it.</summary>
    internal static GeneratedMedia Read(GenerateContentResponse response)
    {
        var candidate = response.Candidates?.FirstOrDefault();
        var parts     = candidate?.Content?.Parts ?? [];
        var picture   = parts.FirstOrDefault(p => p.InlineData is { Data.Length: > 0 } blob
                                                  && (blob.MimeType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ?? false));
        var said = string.Join("\n", parts.Where(p => p.Thought != true && !string.IsNullOrWhiteSpace(p.Text)).Select(p => p.Text!.Trim()));
        if (picture?.InlineData is not { } blob)
            throw new LlmProviderException(said.Length > 0 ? $"no picture came back: {said}"
                                                            : $"no picture came back ({candidate?.FinishReason?.ToString() ?? "no answer"})");
        return new GeneratedMedia(new MediaBytes(blob.Data!, blob.MimeType!), said.Length > 0 ? said : null);
    }
}
