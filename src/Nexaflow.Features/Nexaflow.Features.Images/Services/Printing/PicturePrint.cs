using System.Runtime.InteropServices;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using SkiaSharp;

namespace Nexaflow.Features.Images.Services.Printing;

/// <summary>
/// A picture to print — a photo as edited, or a layered picture's composite — laid on paper as its options say, a sheet for each of its
/// tiles (<see cref="PicturePrintLayout"/>), drawn from the picture rendered at full size for the printer and never the screen's preview:
/// reduced to no more pixels than the printer lays down at the size it is printed.
/// </summary>
/// <param name="title">What the print job is called.</param>
/// <param name="landscape">Whether the sheet is turned landscape for it.</param>
/// <param name="size">The picture's size in pixels, as it prints.</param>
/// <param name="dpi">The picture's resolution: what actual size means for it.</param>
/// <param name="options">How it is laid on paper.</param>
/// <param name="render">The picture at full size; null where a picture tool it needs has not made its part yet.</param>
public sealed class PicturePrint(string title, bool landscape, SKSizeI size, double dpi, PrintOptions options, Func<Task<SKImage?>> render)
    : IPrintable
{
    public string Title => title;

    public bool? Landscape => landscape;

    public async Task<IPrintedSheets?> LayAsync(PrintSheet sheet, ILayoutMedium medium, CancellationToken ct)
    {
        var tiles = PicturePrintLayout.Tiles(size, dpi, options, new SKSize((float)sheet.Area.Width, (float)sheet.Area.Height));
        if (tiles.Count == 0) return null;

        var rendered = await render();
        if (rendered is null) return null;

        // No more pixels than the printer lays down at the printed size.
        var ratio = Math.Min(1, PicturePrintLayout.Scale(tiles) / 96 * Math.Max(72, sheet.Dpi));
        if (ratio >= 1) return new PictureSheets(rendered, tiles, medium);

        int width = Math.Max(1, (int)Math.Round(rendered.Width * ratio)), height = Math.Max(1, (int)Math.Round(rendered.Height * ratio));
        double across = (double)width / rendered.Width, down = (double)height / rendered.Height;

        SKImage reduced;
        using (rendered) reduced = await Task.Run(() => Reduced(rendered, width, height), ct);

        return new PictureSheets(reduced, [.. tiles.Select(tile => tile with
        {
            Source = new SKRectI((int)Math.Floor(tile.Source.Left * across), (int)Math.Floor(tile.Source.Top * down),
                                 (int)Math.Ceiling(tile.Source.Right * across), (int)Math.Ceiling(tile.Source.Bottom * down)),
        })], medium);
    }

    private static SKImage Reduced(SKImage image, int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
                            ?? throw new InvalidOperationException("No memory to make the picture the printer's size.");
        using var paint = new SKPaint { IsAntialias = true };
        surface.Canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        return surface.Snapshot();
    }
}

/// <summary>
/// A printed picture's sheets, one for each tile: its part of the picture, read out of it as the sheet is asked for — so a picture printed
/// across many sheets holds the one rendering and a sheet's part at a time — and drawn where the tile is laid on paper.
/// </summary>
internal sealed class PictureSheets(SKImage picture, IReadOnlyList<PrintedTile> tiles, ILayoutMedium medium) : IPrintedSheets
{
    public int Count => tiles.Count;

    public LayoutInk Ink { get; } = medium.Ink(LayoutColors.Black);

    public ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct)
    {
        var tile = tiles[index];
        var build = new LayoutBuilder(medium);
        build.Open(PrintPieces.Sheet, stops: LayoutStops.None);

        if (Part(tile.Source) is { } part)
        {
            build.Open(PrintPieces.Picture, stops: LayoutStops.None);
            build.Draw(new PictureMark(medium.Picture(part), new LayoutRect(tile.Page.Left, tile.Page.Top, tile.Page.Width, tile.Page.Height)));
            build.Close();
        }

        build.Close();
        return new(build.Seal().Root);
    }

    /// <summary>What of the picture <paramref name="source"/> covers, inside it; null where none of it is.</summary>
    private LayoutPixels? Part(SKRectI source)
    {
        int across = Math.Min(source.Width, picture.Width - source.Left), down = Math.Min(source.Height, picture.Height - source.Top);
        if (across <= 0 || down <= 0) return null;

        var bgra = new byte[across * down * 4];
        var pinned = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(across, down, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            if (!picture.ReadPixels(info, pinned.AddrOfPinnedObject(), across * 4, source.Left, source.Top))
                throw new InvalidOperationException("The picture could not be read for printing.");
        }
        finally
        {
            pinned.Free();
        }

        return new LayoutPixels(bgra, across, down);
    }

    public void Dispose() => picture.Dispose();
}
