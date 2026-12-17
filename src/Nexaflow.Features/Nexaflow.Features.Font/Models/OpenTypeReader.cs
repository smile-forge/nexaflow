using Nexaflow.Fonts;

namespace Nexaflow.Features.Font.Models;

/// <summary>
/// Reads the faces of an OpenType or TrueType font file from its bytes: a single sfnt (<c>.ttf</c>, <c>.otf</c>) or a TrueType
/// collection (<c>.ttc</c>), whose faces share tables. The table directory is <see cref="SfntFile"/>'s; each <see cref="FontFace"/> reads
/// what it says about itself from its own tables. No UI toolkit is involved — this says what the file declares, and leaves drawing it
/// to whoever draws.
/// </summary>
public static class OpenTypeReader
{
    /// <summary>Every face in <paramref name="data"/>, in the file's order. Throws <see cref="InvalidDataException"/> for bytes
    /// that are no font.</summary>
    /// <param name="data">The whole file — kept by the faces, which hand it, or their part of it, to whoever draws them.</param>
    /// <param name="filePath">Where the file is, for the faces to say; null when it is not a file of its own.</param>
    public static IReadOnlyList<FontFace> ReadFaces(byte[] data, string? filePath = null)
    {
        var faces = SfntFile.ReadFaces(data);
        var read = new List<FontFace>(faces.Count);
        foreach (var face in faces)
        {
            if (!face.Tables.ContainsKey(SfntTags.Cmap) && !face.Tables.ContainsKey(SfntTags.Name))
                throw new InvalidDataException("The font has neither a character map nor names.");
            read.Add(new FontFace(face, filePath));
        }
        return read;
    }
}
