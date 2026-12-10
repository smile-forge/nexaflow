using System.IO;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Plugins;

namespace Nexaflow.Features.Writing.Model;

/// <summary>Which of the formats the Writing sub-features supply a file is, by its extension.</summary>
internal static class WritingFormats
{
    /// <summary>
    /// The first format, in the order the sub-features ask for, whose extensions take <paramref name="path"/>'s — loading each it asks, so a
    /// page is opened naming its format where it can — or null where none does.
    /// </summary>
    public static IWritingFormat? Claiming(IReadOnlyList<ISubfeatureHandle<IWritingFormat>> formats, string path)
    {
        var extension = Path.GetExtension(path);
        foreach (var handle in formats)
            if (handle.Value.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) return handle.Value;

        return null;
    }
}
