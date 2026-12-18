using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.IO.Common;
using Nexaflow.Providers.Common;

namespace Nexaflow.Assistant.Generation;

/// <summary>
/// What becomes of a picture a model made, drawn or edited alike: while Enhanced AI Protection Mode is on it passes the
/// picture check first — withheld where it is unfit for a general audience, or where the check could not run — then it is
/// kept where it was asked to be, opened, and shown to the model.
/// </summary>
internal static class PictureKeeping
{
    /// <summary>A picture checked and kept: where it went, and what the model is shown of it.</summary>
    internal sealed record KeptPicture(MadeFile File, ContextImage Picture);

    /// <summary>Why <paramref name="count"/> pictures cannot be asked for: past what the model draws at once, or from a seed that leaves no room for them.</summary>
    public static string? CountRefusal(int count, int max, int? seed) =>
        count < 1 || count > max
            ? max == 1 ? "'count' is 1: the model draws one picture at a time." : $"'count' is 1 to {max}."
            : ImageSeeds.Refusal(seed, count);

    /// <summary>
    /// <paramref name="count"/> pictures of <paramref name="asked"/> drawn by <paramref name="model"/>, each checked, carrying how it was made
    /// and kept as soon as it lands — told to <paramref name="landed"/> by its place in the batch, with null for one withheld. One picture is
    /// told to the model as one always is; a batch as a line each, its file and its seed. A failure before any picture landed is the
    /// provider's to throw; after, the batch ends with what it drew.
    /// </summary>
    public static async Task<ToolResult> DrawAsync(IImageGenerationProvider model, ImageGenerationRequest asked, int count, Func<GeneratedMedia, MadeWith> recordOf,
                                                   IPictureCheck? check, GeneratedFiles files, string? path, string about, Action<int, string?>? landed,
                                                   CancellationToken ct)
    {
        var batch = count > 1 ? Guid.NewGuid().ToString("N") : null;
        var lines = new List<string>();
        var saved = new List<string>();
        ToolResult? single = null;
        int index = 0, keptCount = 0;
        try
        {
            await foreach (var made in model.GenerateImagesAsync(asked, count, ct).WithCancellation(ct))
            {
                var record = recordOf(made) with { Batch = batch, Index = index, Count = count };
                var (kept, refused) = await KeepAsync(made, record, check, files, Numbered(path, index, count), count > 1 ? $"{about} {index + 1}" : about, ct);
                landed?.Invoke(index, kept?.File.Path);
                if (count == 1) single = kept is { } one ? GeneratedFiles.Made(one.File, made.Note, one.Picture, record.Seed) : refused;
                else lines.Add(Line(index, kept?.File, record.Seed));
                if (kept is not null) keptCount++;
                if (kept is { File.Draft: false } file) saved.Add(file.File.Path);
                index++;
            }
        }
        catch (LlmProviderException ex) when (count > 1 && index > 0)
        {
            lines.Add($"The rest could not be drawn: {ex.Message}");
        }
        if (count == 1) return single ?? ToolResult.Error("could not draw it", "The model gave back no picture.");
        return ToolResult.Ok($"made {keptCount} of {count} pictures", string.Join('\n', lines)) with
        {
            Attachments = saved.Count == 0 ? null : saved,
        };
    }

    /// <summary>A batch's picture, in a line: where it went and the seed it was drawn from, or that it was withheld.</summary>
    private static string Line(int index, MadeFile? file, int? seed)
    {
        var drawn = seed is { } s ? $" (seed {s})" : "";
        return file switch
        {
            null                              => $"{index + 1}: withheld — Enhanced AI Protection Mode found it unfit for a general audience.",
            { Draft: true, Opened: true }     => $"{index + 1}: opened for the user as a draft, not saved yet{drawn}.",
            { Draft: true }                   => $"{index + 1}: kept as a draft at {file.Value.Path}{drawn}.",
            _                                 => $"{index + 1}: saved to {file.Value.Path}{drawn}.",
        };
    }

    /// <summary>Where a batch's picture is saved where a file was named: that name numbered, "heron 2.png"; a folder, or one picture, as asked.</summary>
    internal static string? Numbered(string? asked, int index, int count)
    {
        if (count == 1 || string.IsNullOrWhiteSpace(asked)) return asked;
        var trimmed = asked.Trim();
        if (Path.EndsInDirectorySeparator(trimmed) || !Path.HasExtension(trimmed) || Directory.Exists(trimmed)) return asked;
        return Path.Combine(Path.GetDirectoryName(trimmed) ?? "", $"{Path.GetFileNameWithoutExtension(trimmed)} {index + 1}{Path.GetExtension(trimmed)}");
    }

    /// <summary>The picture checked, carrying <paramref name="record"/>, and saved; the refusal to tell the model where the check withheld it.</summary>
    public static async Task<(KeptPicture? Kept, ToolResult? Refused)> KeepAsync(GeneratedMedia made, MadeWith record, IPictureCheck? check, GeneratedFiles files,
                                                                               string? path, string about, CancellationToken ct)
    {
        if (check is not null)
        {
            bool fit;
            try { fit = await check.FitForGeneralAudienceAsync(made.Media, ct); }
            catch (InvalidOperationException ex)
            {
                return (null, ToolResult.Error("not checked", $"The picture was not shown: Enhanced AI Protection Mode checks every picture, and its check could not run. {ex.Message}"));
            }
            if (!fit)
                return (null, ToolResult.Error("withheld", "The picture was withheld: Enhanced AI Protection Mode found it unfit for a general audience. "
                                                          + "Say so briefly and calmly, and offer to draw a version that keeps to a general audience."));
        }

        var media = PictureRecords.Carrying(made.Media, record);
        var saved = await files.KeepAsync(media, MadeKind.Picture, path, about, ct);
        // A draft is kept once it is chosen, laid or saved; a picture saved where it was asked for already is.
        files.History?.Record(record, saved.Path, kept: !saved.Draft && !DraftLocation.Holds(saved.Path), media);
        return (new KeptPicture(saved, new ContextImage(media.Bytes, media.MimeType, Path.GetFileName(saved.Path))), null);
    }
}
