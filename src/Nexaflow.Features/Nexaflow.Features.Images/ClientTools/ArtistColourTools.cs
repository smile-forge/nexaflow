using System.Globalization;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.ViewModels;

using SkiaSharp;

namespace Nexaflow.Features.Images.ClientTools;

/// <summary>
/// The colours of part of the picture open in Artist, read off its pixels as the user sees them, for the assistant: to match a
/// colour exactly — "the same green as his coat" — or to say what colour something is.
/// </summary>
internal sealed class ArtistColourTools(ArtistViewModel artist, IShellServices? shell)
{
    /// <summary>The longest side a part is read at, in pixels: more says nothing more of its colours.</summary>
    private const int ReadEdge = 1024;

    public IReadOnlyList<IClientTool> All() =>
    [
        new DelegateClientTool(
            "read_colours",
            "The colours of part of the picture as the user sees it, read off its pixels: their average, and the main colours with how "
          + "much of it each covers, as #RRGGBB — to match a colour exactly (\"the same green as his coat\") or say what colour "
          + "something is. Give 'at' for a point, 'box' for a box, or 'selection' for what is selected — select a thing first with "
          + "select_in_picture to read it alone. " + ArtistTools.Coordinates,
            [
                new ClientToolParameter("at", "A point, [x, y], read with the pixels round it.", Required: false, Type: "array", ItemType: "number"),
                new ClientToolParameter("radius", "How far round 'at' is read, in pixels: 0 to 64 (4).", Required: false, Type: "integer"),
                new ClientToolParameter("box", "A box, [left, top, right, bottom].", Required: false, Type: "array", ItemType: "number"),
                new ClientToolParameter("selection", "true to read what is selected.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, _) => await ReadAsync(args),
            parallelizable: true),
    ];

    private async Task<ToolResult> ReadAsync(JsonObject args)
    {
        bool selected = ToolArgs.Bool(args, "selection");
        PictureBox? box = null;
        if (args["at"] is { } at)
        {
            if (ArtistTools.Numbers(at) is not [var x, var y]) return ToolResult.Error("no such point", "Give 'at' as [x, y].");
            int radius = ToolArgs.IntOrNull(args, "radius") ?? 4;
            if (radius is < 0 or > 64) return ToolResult.Error("no such radius", "'radius' is 0 to 64 pixels.");
            box = new PictureBox(x - radius, y - radius, x + radius + 1, y + radius + 1);
        }
        else if (args["box"] is { } given && (!ArtistTools.TryBox(given, out box) || box is null))
            return ToolResult.Error("no such box", "Give 'box' as [left, top, right, bottom].");
        if (box is null && !selected) return ToolResult.Error("nothing to read", "Give 'at', 'box' or 'selection'.");

        // What is read, at what scale of the tools' coordinates, and how much of each pixel counts: all of a box's, a selection's
        // as much as it is selected.
        var asked = await OnUiAsync(() => box is { } b ? Boxed(b) : Selected());
        if (asked is not var (part, scale, weights)) return ToolResult.Error("nothing there", box is null ? "Nothing is selected." : "That lies outside the picture.");
        using var drawn = await ArtistPixels.DrawnAsync(artist, scale);
        if (drawn is null) return ToolResult.Error("not drawn yet", "No picture is open, or it is not drawn yet.");
        part = SKRectI.Intersect(part, new SKRectI(0, 0, drawn.Width, drawn.Height));
        if (part.IsEmpty) return ToolResult.Error("nothing there", "That lies outside the picture.");

        var pixels = ArtistPixels.Rgba(drawn, part);
        var reading = ColourReading.Of(pixels, weights?.Invoke(part));
        if (reading is null) return ToolResult.Error("nothing to read", "Nothing shows there: it is all transparent.");
        string where = box is { } read
            ? string.Create(CultureInfo.InvariantCulture, $"{read.Left:0},{read.Top:0},{read.Right:0},{read.Bottom:0}")
            : "the selection";
        return ToolResult.Ok($"read the colours of {where}", $"Over {where}: on average {Hex(reading.Average)}; mostly "
                                                          + string.Join(", ", reading.Main.Select(m => string.Create(CultureInfo.InvariantCulture, $"{Hex(m.Colour)} ({m.Share:P0})")))
                                                          + ".");
    }

    /// <summary>A box, read at a scale that keeps its longer side within <see cref="ReadEdge"/>, every pixel counting whole.</summary>
    private static (SKRectI Part, double Scale, Func<SKRectI, byte[]>? Weights)? Boxed(PictureBox box)
    {
        double scale = Math.Min(1, ReadEdge / Math.Max(box.Right - box.Left, box.Bottom - box.Top));
        var part = SKRectI.Round(new SKRect((float)(box.Left * scale), (float)(box.Top * scale), (float)(box.Right * scale), (float)(box.Bottom * scale)));
        return part.Width < 1 || part.Height < 1 ? null : (part, scale, null);
    }

    /// <summary>What is selected, read where it lies at the scale it is held at — a canvas's selection at the canvas's own, a
    /// photo's at the size it is shown — each pixel counting as much as it is selected.</summary>
    private (SKRectI Part, double Scale, Func<SKRectI, byte[]>? Weights)? Selected()
    {
        if (artist.CurrentDocument is { } document)
        {
            var coverage = document.Picture.Selection;
            if (coverage.IsEmpty || LayerEdits.CoveredArea(coverage) is not { } area) return null;
            return (area, 1, coverage.Read);
        }
        var marks = artist.Editor.RegionMarks;
        if (marks.Shown is not { IsEmpty: false } shown || LayerEdits.CoveredArea(shown.Coverage) is not { } covered || marks.ShownScale <= 0) return null;
        return (covered, marks.ShownScale, shown.Coverage.Read);
    }

    private static string Hex(SKColor colour) => $"#{colour.Red:X2}{colour.Green:X2}{colour.Blue:X2}";

    private Task OnUi(Action action)
    {
        if (shell is not null) return shell.RunOnUiAsync(action);
        action();
        return Task.CompletedTask;
    }

    private async Task<T> OnUiAsync<T>(Func<T> read)
    {
        T value = default!;
        await OnUi(() => value = read());
        return value;
    }
}

/// <summary>What colours a part of a picture holds: their average, and the main ones with the share of it each covers.</summary>
internal sealed record ColourReading(SKColor Average, IReadOnlyList<(SKColor Colour, double Share)> Main)
{
    /// <summary>The most main colours named, and the share each past the first has to cover to be named.</summary>
    private const int Named = 3;
    private const double Least = 0.03;

    /// <summary>
    /// Reads straight RGBA <paramref name="rgba"/>, each pixel counting as much as it shows — and, where <paramref name="weights"/>
    /// are given, one byte a pixel, as much as it is selected. The main colours are the fullest of the colours a pixel falls among
    /// at 16 levels a channel, each given as the average of what fell in it. Null where nothing counts at all.
    /// </summary>
    public static ColourReading? Of(ReadOnlySpan<byte> rgba, ReadOnlySpan<byte> weights)
    {
        var buckets = new (double Weight, double R, double G, double B)[4096];
        double total = 0, r = 0, g = 0, b = 0;
        for (int at = 0, pixel = 0; at + 3 < rgba.Length; at += 4, pixel++)
        {
            double weight = rgba[at + 3] / 255.0 * (weights.IsEmpty ? 1 : weights[pixel] / 255.0);
            if (weight <= 0) continue;
            byte red = rgba[at], green = rgba[at + 1], blue = rgba[at + 2];
            total += weight;
            r += red * weight;
            g += green * weight;
            b += blue * weight;
            ref var bucket = ref buckets[(red >> 4 << 8) | (green >> 4 << 4) | (blue >> 4)];
            bucket = (bucket.Weight + weight, bucket.R + red * weight, bucket.G + green * weight, bucket.B + blue * weight);
        }
        if (total <= 0) return null;

        var main = buckets.Where(bucket => bucket.Weight > 0)
                          .OrderByDescending(bucket => bucket.Weight)
                          .Select(bucket => (Colour: Mean(bucket.R, bucket.G, bucket.B, bucket.Weight), Share: bucket.Weight / total))
                          .Where((found, rank) => rank == 0 || found.Share >= Least)
                          .Take(Named)
                          .ToList();
        return new ColourReading(Mean(r, g, b, total), main);
    }

    private static SKColor Mean(double r, double g, double b, double weight) =>
        new((byte)Math.Round(r / weight), (byte)Math.Round(g / weight), (byte)Math.Round(b / weight));
}
