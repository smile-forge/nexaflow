using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.ViewModels;

using SkiaSharp;

namespace Nexaflow.Features.Images.ClientTools;

/// <summary>
/// The picture open in Artist as the user sees it, drawn in the coordinates the assistant's tools take: a layered picture's canvas,
/// or a photo upright as taken, with its edits but not its crop, turns or the size it saves at.
/// </summary>
internal static class ArtistPixels
{
    /// <summary>The picture drawn at <paramref name="scale"/> of those coordinates; null where none is drawn yet.</summary>
    internal static async Task<SKImage?> DrawnAsync(ArtistViewModel artist, double scale)
    {
        if (artist.CurrentDocument is { } document)
        {
            using var renderer = await document.RendererForAsync(document.Picture);
            return renderer?.Composite(scale);
        }
        if (artist.CurrentSession is { } session)
        {
            var own = session.Recipe with { Geometry = RecipeGeometry.Identity, Resize = null, Markup = [] };
            return session.Snapshot(own, new RenderRequest(RenderFrame.Output, scale));
        }
        return null;
    }

    /// <summary>The straight RGBA of <paramref name="part"/> of <paramref name="image"/>, row after row.</summary>
    internal static byte[] Rgba(SKImage image, SKRectI part)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(part.Width, part.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var cut = image.Subset(part);
        cut?.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
        return bitmap.Bytes;
    }
}
