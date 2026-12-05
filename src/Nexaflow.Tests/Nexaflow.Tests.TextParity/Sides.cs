using System.Diagnostics;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Tests.TextParity;

/// <summary>One sample as one side laid and painted it: its picture, its laid tree, and what laying and painting it cost.</summary>
internal sealed record Rendering(int Width, int Height, byte[] Pixels, LaidSnapshot? Snapshot, double LayMs, double PaintMs, string? Failure)
{
    public static Rendering Failed(string why) => new(0, 0, [], null, 0, 0, why);
}

/// <summary>
/// One toolkit's text library, on a thread of its own: it lays a sample in its own medium, paints it with its own painter into pixels, and
/// runs whatever else is asked of it where its toolkit lives.
/// </summary>
internal abstract class Side : IDisposable
{
    /// <summary>The tallest picture of content that flows that is compared: past it, the rest of a long document is laid but not painted.</summary>
    public const int Tallest = 16_000;

    /// <summary>What content that flows is painted on: the app's own dark surface.</summary>
    public static readonly LayoutColor Ground = new(0xFF, 0x0F, 0x13, 0x20);

    public abstract string Name { get; }

    /// <summary>Runs <paramref name="work"/> on the side's own thread and hands back what it answered.</summary>
    public abstract Task<T> RunAsync<T>(Func<T> work);

    public Task<Rendering> RenderAsync(Sample sample) => RunAsync(() =>
    {
        try
        {
            return sample.Sheet is { } sheet ? Sheet(sample, sheet) : Flowing(sample);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Rendering.Failed($"{ex.GetType().Name}: {ex.Message}");
        }
    });

    /// <summary>The medium this side lays in, on its own thread.</summary>
    protected abstract ILayoutMedium Medium { get; }

    /// <summary>The medium this side lays in, for work run on its thread (<see cref="RunAsync{T}"/>).</summary>
    public ILayoutMedium Laying => Medium;

    /// <summary>The style content that flows is laid in on a screen — dark — and paper is printed in — light.</summary>
    protected abstract LayoutStyle Style(bool paper);

    /// <summary>
    /// <paramref name="piece"/> painted over <paramref name="width"/> by <paramref name="height"/> from the top left, on <paramref name="ground"/>,
    /// words with no ink of their own in <paramref name="ink"/>: premultiplied blue, green, red and alpha, four bytes a pixel.
    /// </summary>
    protected abstract byte[] Painted(LayoutPiece piece, int width, int height, LayoutInk ink, LayoutColor ground);

    /// <summary>Pixels written as a PNG file, by this side's own encoder.</summary>
    public abstract Task<byte[]> PngAsync(byte[] pixels, int width, int height);

    private Rendering Flowing(Sample sample)
    {
        var style = Style(paper: false);

        var clock = Stopwatch.StartNew();
        var laid = OffScreen.Lay(Medium, style, sample.Language, sample.Source, Sample.Room);
        var lay = clock.Elapsed.TotalMilliseconds;

        var width = (int)Math.Ceiling(Sample.Room);
        var height = Math.Clamp((int)Math.Ceiling(laid.Height), 1, Tallest);

        clock.Restart();
        var pixels = Painted(laid.Root, width, height, style.Text, Ground);
        var paint = clock.Elapsed.TotalMilliseconds;

        return new Rendering(width, height, pixels, LaidSnapshot.Of(laid.Root, laid.Width, laid.Height), lay, paint, null);
    }

    private Rendering Sheet(Sample sample, int index)
    {
        var style = Style(paper: true);

        var clock = Stopwatch.StartNew();
        using var sheets = sample.Printed(style).Lay(Sample.Paper, Medium);
        if (index >= sheets.Count) return Rendering.Failed($"the document lays {sheets.Count} sheet(s)");

        var sheet = sheets.SheetAsync(index, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        var lay = clock.Elapsed.TotalMilliseconds;

        var (width, height) = ((int)Math.Ceiling(Sample.Paper.Width), (int)Math.Ceiling(Sample.Paper.Height));

        clock.Restart();
        var pixels = Painted(sheet, width, height, sheets.Ink, LayoutColor.Of(0xFF, 0xFF, 0xFF));
        var paint = clock.Elapsed.TotalMilliseconds;

        return new Rendering(width, height, pixels, LaidSnapshot.Of(sheet, Sample.Paper.Width, Sample.Paper.Height), lay, paint, null);
    }

    public abstract void Dispose();
}
