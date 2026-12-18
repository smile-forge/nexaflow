using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Contracts;

using Nexaflow.AiHost.Provisioning;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Media.Png;
using Nexaflow.Providers.Common;
using Nexaflow.Providers.Local;
using Nexaflow.AiHost.Catalog;


namespace Nexaflow.Providers.AiHost;

/// <summary>
/// Pictures Nexaflow draws itself, in its AI host: from a prompt — Z-Image Turbo for everyday pictures, HiDream-O1 and
/// MOSS-Image for high-quality ones, each at the sizes it was trained on — and, by a model that works from pictures
/// (FLUX.2 [klein]), from pictures given to it: changed, restyled or combined, or drawn again only under a mask, at the
/// first picture's proportions. Each model draws by the method its catalog entry names. Its parts load when a picture is
/// asked for — an image model is not kept resident beside the language and speech models — and stay until the room is
/// needed. Each denoising step is shown on the activity as it finishes. Nothing leaves this machine.
/// </summary>
public sealed class OwnedImageGenerationProvider : IImageGenerationProvider, ILocalModelCatalog, IAsyncDisposable
{
    private readonly OwnedModelRuntime _runtime;
    private readonly HostedModel?       _model;

    private readonly IPictureDecoder _pictures;

    /// <param name="pictures">The OS's codecs a picture to work from, and a mask, are decoded by.</param>
    public OwnedImageGenerationProvider(IBackgroundActivityManager activities, IModelAssetStore assets, IAiHost host, HostHolds holds,
                                        MachineCards hardware, IPictureDecoder pictures, ProviderModel model)
    {
    _pictures = pictures;
        _runtime = new OwnedModelRuntime(activities, assets, host, holds, hardware);
        _model   = OwnedModels.OfKind(ModelKind.ImageGeneration).FirstOrDefault(m => m.Id == model.Model);
        assets.Changed += OnAssetChanged;
        _runtime.ReachabilityChanged += (_, _) => AvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public string Name => OwnedLlmProvider.ProviderName;
    public ModelHarness Harness => ModelHarness.Owned;
    public DataResidency Residency => DataResidency.StaysOnMachine;

    /// <summary>The image models this machine can run: they are built for CUDA only.</summary>
    public IReadOnlyList<CatalogModel> Catalog => [.. _runtime.Runnable(ModelKind.ImageGeneration).Select(_runtime.CatalogOf)];

    public IReadOnlyList<UnrunnableModel> Unrunnable => [.. _runtime.Unrunnable(ModelKind.ImageGeneration)];

    public LocalRuntime? RuntimeOf(string modelId) => _runtime.Runtime;

    public bool LoadsOnDemand => true;

    public IReadOnlyList<PlacementNeed> NeedsOf(string modelId)
        => OwnedModels.OfKind(ModelKind.ImageGeneration).FirstOrDefault(m => m.Id == modelId) is { } model ? _runtime.NeedsOf(model) : [];

    public bool IsAvailable => _model is not null && _runtime.Reachable && _runtime.IsHere(_model);

    public event EventHandler? AvailabilityChanged;

    private void OnAssetChanged(object? sender, ModelAsset asset)
    {
        if (_model is not null && _runtime.IsFileOf(_model, asset)) AvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public int MaxSources => SourcesOf(_model);

    public int MaxSourcesOf(string model) => SourcesOf(OwnedModels.OfKind(ModelKind.ImageGeneration).FirstOrDefault(m => m.Id == model));

    private static int SourcesOf(HostedModel? model) => model?.Sampler?.Editing?.Sources ?? 0;

    /// <summary>A model that says at what size it draws each shape draws from prompts; one that says none only changes pictures.</summary>
    public bool DrawsFromPromptsOf(string model) =>
        OwnedModels.OfKind(ModelKind.ImageGeneration).FirstOrDefault(m => m.Id == model)?.Sampler is { Sizes.Count: > 0 };

    public bool Masks => _model?.Sampler?.Editing?.Masks ?? false;

    /// <summary>Its model's shapes at the sizes it was trained on, from any seed, with a negative prompt and its LoRAs where
    /// it takes them; one of a name it does not have draws nothing, so it offers a square alone.</summary>
    public ImageSettings Settings => _model?.Sampler is { } ? SettingsOf(_model) : new([new(1, 1)]);

    public string ModelName => _model?.Catalog.DisplayName ?? "";

    public string ModelId => _model?.Id ?? "";

    internal static ImageSettings SettingsOf(HostedModel model)
    {
        var sampler = model.Sampler!;
        // A model that only changes pictures keeps each one's proportions, and has no shapes of its own to offer.
        return new(sampler.Sizes.Count == 0
                   ? [new(1, 1)]
                   : [.. Enum.GetValues<MediaShape>().Select(shape => sampler.Sizes[OwnedModels.Shape(shape)]).Select(size => MediaAspect.Of(size.Width, size.Height))])
        {
            Seeds           = true,
            NegativePrompts = sampler.NegativePrompts,
            Loras           = [.. model.Loras.Select(l => l.Offer)],
            KeepsSourceProportions = sampler.Editing is not null,
            MaxPictures            = Draw.MaxCount,
            Steps                  = sampler.StepRange is { } steps ? new SettingRange(steps.Min, steps.Max, sampler.Steps) : null,
            Guidance               = sampler.GuidanceRange is { } guidance
                                         ? new SettingRange(OwnedModels.Rounded(guidance.Min), OwnedModels.Rounded(guidance.Max), OwnedModels.Rounded(sampler.Guidance))
                                         : null,
        };
    }

    public Task<IReadOnlyList<string>> GetAvailableModelsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>([.. _runtime.Runnable(ModelKind.ImageGeneration).Select(m => m.Id)]);

    public Task CooldownAsync(CancellationToken ct = default) => _model is null ? Task.CompletedTask : _runtime.CooldownAsync(_model, ct);

    /// <summary>Draws at the job priority: speech and replies take the GPU between its steps.</summary>
    public async Task<GeneratedMedia> GenerateImageAsync(ImageGenerationRequest request, CancellationToken ct = default)
    {
        GeneratedMedia? made = null;
        await foreach (var picture in GenerateImagesAsync(request, 1, ct)) made ??= picture;
        return made!;
    }

    /// <summary>
    /// <paramref name="count"/> pictures of one request in one drawing, from seeds one after another, each yielded as the host
    /// decodes it — the prompt, the pictures worked from and the LoRA are read once for them all.
    /// </summary>
    public async IAsyncEnumerable<GeneratedMedia> GenerateImagesAsync(ImageGenerationRequest request, int count,
                                                                      [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        if (_model is null) throw new LlmProviderException($"{Name} has no image model of that name.");
        if (_model.Sampler is not { } sampler) throw new LlmProviderException($"{_model.Id} does not say how it samples.");
        if (request.Sources.Count > MaxSources)
            throw new ArgumentException(MaxSources == 0 ? $"{_model.Catalog.DisplayName} draws from a prompt only."
                                                        : $"{_model.Catalog.DisplayName} works from at most {MaxSources} picture(s).", nameof(request));
        if (request.Sources.Count == 0 && sampler.Sizes.Count == 0)
            throw new ArgumentException($"{_model.Catalog.DisplayName} changes pictures; it draws nothing from a prompt alone.", nameof(request));
        if (request.Mask is not null && (!Masks || request.Sources.Count == 0))
            throw new ArgumentException(Masks ? "A mask lies over a picture to work from." : $"{_model.Catalog.DisplayName} takes no mask.", nameof(request));

        var settings = SettingsOf(_model);
        if (settings.Refusal(request) is { } refused) throw new ArgumentException($"{_model.Catalog.DisplayName}: {refused}", nameof(request));
        if (count < 1 || count > settings.MaxPictures)
            throw new ArgumentException($"{_model.Catalog.DisplayName} draws 1 to {settings.MaxPictures} pictures at once.", nameof(count));
        if (ImageSeeds.Refusal(request.Seed, count) is { } crowded) throw new ArgumentException(crowded, nameof(request));

        // A picture made from sources is drawn at the size its model reads the first at, which the host decides; one from a
        // prompt alone at the size the model draws its shape at.
        var sources = Readable(request.Sources);
        var (width, height) = sources.Count > 0
            ? (0, 0)
            : sampler.Sizes.Values.First(size => new MediaAspect(size.Width, size.Height) == request.Aspect);
        byte[]? mask = request.Mask is { } stencil ? Redrawn(stencil, sources[0]) : null;
        var model = _runtime.Ready(_model);
        // The seeds it chooses are ones a person can type back in: whole numbers of 0 or more, as the record reports them.
        int seed = request.Seed ?? ImageSeeds.First(count);

        // A LoRA's files come the first time a picture asks for it; its trigger leads the prompt it is drawn with.
        var lora = _model.Loras.FirstOrDefault(l => l.Offer.Id == request.Lora);
        DrawingLora? drawingLora = null;
        if (lora is not null)
        {
            await _runtime.FetchAsync(_model, $"the {lora.Offer.Name} LoRA for {_model.Catalog.DisplayName}", lora.Files, ct);
            drawingLora = new DrawingLora(lora.Id, request.LoraStrength is { } strength ? (float)strength : lora.Strength);
        }
        string prompt = lora?.Prompted(request.Prompt) ?? request.Prompt;
        string? negative = string.IsNullOrWhiteSpace(request.NegativePrompt) ? null : request.NegativePrompt;
        // A LoRA that draws in its own steps is guided as it was made to be, in the host: neither is the sampler's to report.
        bool ownSampler = lora?.Offer.OwnSampler == true;
        int? steps = ownSampler ? null : request.Steps ?? sampler.Steps;
        double? guidance = ownSampler ? null : request.Guidance ?? OwnedModels.Rounded(sampler.Guidance);
        double? loraStrength = drawingLora is null ? null : OwnedModels.Rounded(drawingLora.Strength);

        var label    = sources.Count > 0 ? $"Editing with {_model.Catalog.DisplayName}" : $"Drawing with {_model.Catalog.DisplayName}";
        var activity = _runtime.Activities.StartActivity(label + "…");
        var host     = _runtime.Host;
        host.Environment = _runtime.Environment;
        var shared   = new List<SharedBytes>();   // the pictures and mask as the host reads them, closed once it has

        async Task<IAsyncEnumerator<HostReply>> SendAsync()
        {
            var drawingSources = new List<DrawingSource>(sources.Count);
            foreach (var source in sources)
            {
                var rgb = await host.ShareAsync(source.Rgb, ct);
                shared.Add(rgb);
                drawingSources.Add(new DrawingSource(source.Width, source.Height, rgb));
            }
            SharedBytes? covered = null;
            if (mask is not null) shared.Add(covered = await host.ShareAsync(mask, ct));
            return host.SendAsync(id => new Draw(id, model, prompt, width, height, seed, RequestPriority.Job, negative, drawingLora)
                                        {
                                            Sources = drawingSources, Mask = covered, Count = count,
                                            Steps = request.Steps, Guidance = request.Guidance is { } guided ? (float)guided : null,
                                        },
                                  OwnedModelRuntime.StallLimit, ct).GetAsyncEnumerator(ct);
        }

        // The activity is settled once: failed or stopped where the drawing was, completed otherwise — however the batch is left.
        bool settled = false;
        int landed = 0;
        IAsyncEnumerator<HostReply>? replies = null;
        try
        {
            while (true)
            {
                GeneratedMedia? picture = null;
                try
                {
                    replies ??= await SendAsync();
                    if (!await replies.MoveNextAsync()) break;
                    switch (replies.Current)
                    {
                        case Progress { Total: > 0 } progress:
                            activity.Update($"{label} — step {progress.Done} of {progress.Total}");
                            break;
                        case Drawn drawn:
                            using (drawn.Rgb)
                                picture = new GeneratedMedia(new MediaBytes(PngEncoder.EncodeRgb(drawn.Rgb.Span, drawn.Width, drawn.Height), "image/png"))
                                {
                                    Used = new ImageUsed((int)drawn.Seed, steps, guidance, loraStrength, drawn.Width, drawn.Height),
                                };
                            break;
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException && ct.IsCancellationRequested || ex is AiHostException or LlmProviderException)
                {
                    settled = true;
                    if (ex is OperationCanceledException) activity.Complete();
                    else activity.Fail(ex.Message);
                    if (ex is AiHostException failed) throw new LlmProviderException($"{Name} could not draw it: {failed.Message}", failed);
                    throw;
                }
                if (picture is null) continue;
                landed++;
                yield return picture;
            }
            if (landed == 0)
            {
                settled = true;
                activity.Fail("The AI host finished without a picture.");
                throw new LlmProviderException("The AI host finished without a picture.");
            }
        }
        finally
        {
            if (!settled) activity.Complete();
            if (replies is not null) await replies.DisposeAsync();
            foreach (var bytes in shared) bytes.Dispose();
        }
    }

    /// <summary>Each picture to work from as its pixels, at the size it is: the host reads each at the size its model reads it at.</summary>
    /// <exception cref="ArgumentException">A picture cannot be read.</exception>
    private List<RgbPicture> Readable(IReadOnlyList<MediaBytes> pictures)
    {
        var sources = new List<RgbPicture>(pictures.Count);
        foreach (var picture in pictures)
        {
            RgbPicture rgb;
            try { rgb = _pictures.DecodeRgb(picture.Bytes); }
            catch (InvalidDataException ex) { throw new ArgumentException($"A picture to work from cannot be read: {ex.Message}", nameof(pictures), ex); }
            sources.Add(rgb);
        }
        return sources;
    }

    /// <summary>
    /// What a mask says is drawn again, as the host takes it: the mask's transparent part — a PNG the size of the first source
    /// — 255 where it is drawn again and 0 where the source is kept.
    /// </summary>
    /// <exception cref="ArgumentException">The mask cannot be read, or is not the first source's size.</exception>
    private byte[] Redrawn(MediaBytes stencil, RgbPicture first)
    {
        AlphaPicture alpha;
        try { alpha = _pictures.DecodeAlpha(stencil.Bytes); }
        catch (InvalidDataException ex) { throw new ArgumentException($"The mask cannot be read: {ex.Message}", nameof(stencil), ex); }
        if ((alpha.Width, alpha.Height) != (first.Width, first.Height))
            throw new ArgumentException($"The mask is {alpha.Width}x{alpha.Height}, not the {first.Width}x{first.Height} of the picture it lies over.", nameof(stencil));
        var redrawn = new byte[alpha.Alpha.Length];
        for (int i = 0; i < redrawn.Length; i++) redrawn[i] = (byte)(255 - alpha.Alpha[i]);
        return redrawn;
    }

    public ValueTask DisposeAsync()
    {
        _runtime.Assets.Changed -= OnAssetChanged;
        return ValueTask.CompletedTask;
    }
}
