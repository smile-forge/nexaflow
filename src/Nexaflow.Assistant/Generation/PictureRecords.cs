using Nexaflow.Features.Common;
using Nexaflow.Media.Pictures.Metadata;
using Nexaflow.Providers.Common;

namespace Nexaflow.Assistant.Generation;

/// <summary>
/// How a picture was made, recorded where every picture passes — <c>generate_image</c> and <c>edit_image</c>, whoever asked —
/// and carried in its file as XMP.
/// </summary>
internal static class PictureRecords
{
    private static readonly string? AppVersion = typeof(PictureRecords).Assembly.GetName().Version?.ToString(3);

    /// <summary>
    /// The record of <paramref name="made"/>, drawn by <paramref name="model"/> as <paramref name="asked"/>: what the model reports
    /// it used where it says, what was asked where it does not, and the size read from the picture where it gives none.
    /// </summary>
    /// <param name="sources">For an edit, the hash of each picture it worked from.</param>
    public static MadeWith Of(MakingKind kind, ImageGenerationRequest asked, IImageGenerationProvider model, bool highQuality, GeneratedMedia made,
                              IReadOnlyList<string> sources, MadeArea? area)
    {
        var used = made.Used;
        var (width, height) = used is { Width: > 0, Height: > 0 } ? (used.Width.Value, used.Height.Value) : PictureMeasure.Of(made.Media.Bytes) ?? (0, 0);
        return new MadeWith
        {
            Kind                  = kind,
            Prompt                = asked.Prompt,
            NegativePrompt        = asked.NegativePrompt,
            Model                 = new MadeModel(model.Name, model.ModelId, model.ModelName, highQuality),
            Aspect                = asked.Aspect.ToString(),
            Resolution            = asked.Resolution,
            Detail                = asked.Detail is { } detail ? GenerateImageTool.DetailName(detail) : null,
            Width                 = width,
            Height                = height,
            Seed                  = used?.Seed ?? asked.Seed,
            Steps                 = used?.Steps ?? asked.Steps,
            StepsOwn              = asked.Steps is null,
            Guidance              = used?.Guidance ?? asked.Guidance,
            GuidanceOwn           = asked.Guidance is null,
            Lora                  = asked.Lora,
            LoraStrength          = asked.Lora is null ? null : used?.LoraStrength ?? asked.LoraStrength,
            TransparentBackground = asked.TransparentBackground,
            Sources               = sources,
            Masked                = asked.Mask is not null,
            Area                  = area,
            Made                  = DateTimeOffset.UtcNow,
            App                   = AppVersion,
        };
    }

    /// <summary>The hash of each picture an edit works from, by its picture data alone.</summary>
    public static IReadOnlyList<string> SourcesOf(IEnumerable<MediaBytes> sources) => [.. sources.Select(s => PictureDataHash.Of(s.Bytes))];

    /// <summary><paramref name="media"/> carrying <paramref name="made"/> in its XMP, where its kind of file has a place for it.</summary>
    public static MediaBytes Carrying(MediaBytes media, MadeWith made) =>
        media with { Bytes = PictureXmp.WithProperties(media.Bytes, MadeWith.Namespace, MadeWith.Prefix, made.Properties(), MadeWith.Lists) };
}
