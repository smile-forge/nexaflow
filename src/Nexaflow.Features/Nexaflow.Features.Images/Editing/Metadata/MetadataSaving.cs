using Nexaflow.Media.Pictures.Metadata;

namespace Nexaflow.Features.Images.Editing.Metadata;

/// <summary>Metadata as a picture the editor saves is to be described by it.</summary>
public static class MetadataSaving
{
    /// <summary>
    /// The blocks as they should describe the saved picture: EXIF says it is upright and
    /// <paramref name="width"/>×<paramref name="height"/>, and drops its thumbnail of the old pixels.
    /// </summary>
    public static MetadataBlocks ForSavedPicture(this MetadataBlocks blocks, int width, int height) =>
        blocks.Exif is null ? blocks : blocks with { Exif = ExifBlock.Upright(blocks.Exif, width, height) };
}
