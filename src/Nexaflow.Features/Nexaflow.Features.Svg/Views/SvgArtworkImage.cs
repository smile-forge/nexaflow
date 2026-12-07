using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Nexaflow.Features.Svg.Models;

namespace Nexaflow.Features.Svg.Views;

/// <summary>
/// <see cref="SvgArtwork"/> as an Avalonia image. An <c>Image</c> lays it out at the artwork's own size, and it is drawn by playing the
/// recorded picture back on the compositor's Skia canvas through the transform the frame carries — so the shapes are redrawn at whatever
/// zoom the pan/zoom surface shows them, crisp, never a scaled bitmap. Each frame that draws it holds the artwork until the compositor is
/// done with that frame, so closing the page never frees a picture a frame in flight still means to draw.
/// </summary>
public sealed class SvgArtworkImage(SvgArtwork artwork) : IImage
{
    /// <summary>Artwork to the image an <c>Image</c> shows; null stays null.</summary>
    public static IValueConverter FromArtwork { get; } =
        new FuncValueConverter<SvgArtwork?, IImage?>(art => art is null ? null : new SvgArtworkImage(art));

    public SvgArtwork Artwork { get; } = artwork;

    public Size Size => new(Artwork.Width, Artwork.Height);

    public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
    {
        if (sourceRect.Width <= 0 || sourceRect.Height <= 0 || destRect.Width <= 0 || destRect.Height <= 0) return;
        if (Artwork.Hold() is not { } hold) return;

        var placed = Matrix.CreateTranslation(-sourceRect.X, -sourceRect.Y)
                   * Matrix.CreateScale(destRect.Width / sourceRect.Width, destRect.Height / sourceRect.Height)
                   * Matrix.CreateTranslation(destRect.X, destRect.Y);

        using (context.PushClip(destRect))
        using (context.PushTransform(placed))
            context.Custom(new Playback(new Rect(Size), hold));
    }

    /// <summary>One frame's playback of the picture, holding it until the compositor lets the frame go.</summary>
    private sealed class Playback(Rect bounds, SvgArtwork.ArtworkHold hold) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;

        public bool HitTest(Point p) => bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } skia) return;
            using var lease = skia.Lease();
            hold.Draw(lease.SkCanvas);
        }

        public void Dispose() => hold.Dispose();
    }
}
