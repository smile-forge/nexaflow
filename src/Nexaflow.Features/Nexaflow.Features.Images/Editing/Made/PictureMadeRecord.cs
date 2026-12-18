using System.IO;
using System.Text.Json;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Media.Pictures.Metadata;

namespace Nexaflow.Features.Images.Editing.Made;

/// <summary>A picture's <see cref="MadeWith"/>: read from the XMP its file carries, and passed whole to another page.</summary>
internal static class PictureMadeRecord
{
    /// <summary>The record <paramref name="file"/> carries — its own, else one another app wrote (<see cref="ForeignRecords"/>); null
    /// where it carries none.</summary>
    public static MadeWith? Of(byte[] file) => MadeWith.FromProperties(PictureXmp.Properties(file, MadeWith.Namespace)) ?? ForeignRecords.Of(file);

    /// <summary>The record the picture at <paramref name="path"/> carries; null where it carries none or cannot be read.</summary>
    public static async Task<MadeWith?> ReadAsync(IVirtualFileSystem files, string path, CancellationToken ct = default)
    {
        try
        {
            return Of(await files.ReadAllBytesAsync(path, ct));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The record as text, to be handed to a page that opens with it.</summary>
    public static string Encode(MadeWith made) =>
        JsonSerializer.Serialize(made.Properties().ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal));

    /// <summary>The record <see cref="Encode"/> wrote; null where the text is not one.</summary>
    public static MadeWith? Decode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string[]>>(text) is { } properties
                ? MadeWith.FromProperties(properties.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.Ordinal))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
