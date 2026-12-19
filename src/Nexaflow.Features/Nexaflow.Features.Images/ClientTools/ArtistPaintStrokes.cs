using System.Text.Json.Nodes;

using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Theming;

using SkiaSharp;

namespace Nexaflow.Features.Images.ClientTools;

/// <summary>
/// A brush or eraser stroke painted on the active layer for the assistant, as the Paint panel's tip paints one: its settings set as
/// the panel's sliders set them, pressed at the first point and drawn through the rest — then the panel's own put back, so the
/// person's brush is as they left it.
/// </summary>
internal static class ArtistPaintStrokes
{
    /// <summary>Paints the stroke <paramref name="op"/> asks for; why it could not be, or null once it is painted.</summary>
    /// <remarks>On the UI thread, the layer to paint already active.</remarks>
    internal static string? Paint(ArtistViewModel artist, JsonObject op)
    {
        var points = (op["points"] as JsonArray)?.Select(ArtistTools.Numbers).ToList();
        if (points is not { Count: >= 1 } || points.Any(p => p is not { Length: 2 }))
            return "paint takes points as [[x, y], …] in the order drawn — one for a dab";
        var tool = op["tool"]?.GetValue<string>() switch
        {
            null or "brush" => PaintTool.Brush,
            "eraser" => PaintTool.Eraser,
            _ => (PaintTool?)null,
        };
        if (tool is null) return "paint's tool is brush or eraser";
        double? size = Number(op["size"]), hardness = Number(op["hardness"]), opacity = Number(op["opacity"]), flow = Number(op["flow"]), intensity = Number(op["intensity"]);
        if (size is < 1 or > 500) return "size is 1 to 500 pixels";
        if (hardness is < 0 or > 100) return "hardness is 0 to 100";
        if (opacity is < 1 or > 100 || flow is < 1 or > 100) return "opacity and flow are 1 to 100";
        if (intensity is < -4 or > 10) return "intensity is -4 to 10 stops";
        var colour = op["colour"]?.GetValue<string>();
        if (colour is not null && (colour.Trim().TrimStart('#') is not { Length: 6 } hex || !hex.All(Uri.IsHexDigit))) return "a colour is #RRGGBB";
        var painting = artist.Painting;
        if (intensity is not null && !painting.PaintsLight) return "intensity paints light, which only a 32-bit picture holds";

        var editor = artist.Editor;
        var kept = (painting.Tool, painting.Size, painting.Hardness, painting.Opacity, painting.Flow, painting.Intensity, editor.InkColour);
        try
        {
            painting.Tool = tool.Value;
            if (size is { } s) painting.Size = s;
            if (hardness is { } h) painting.Hardness = h;
            if (opacity is { } o) painting.Opacity = o;
            if (flow is { } f) painting.Flow = f;
            if (intensity is { } i) painting.Intensity = i;
            if (colour is not null) editor.InkColour = ColorSpec.Parse(colour);
            if (!painting.BeginStroke(new SKPoint((float)points[0]![0], (float)points[0]![1]), 1f))
                return "the active layer takes no paint: paint a pixel layer, or its mask";
            foreach (var point in points.Skip(1)) painting.ContinueStroke(new SKPoint((float)point![0], (float)point[1]), 1f);
            painting.EndStroke();
            return null;
        }
        finally
        {
            (painting.Tool, painting.Size, painting.Hardness, painting.Opacity, painting.Flow, painting.Intensity, editor.InkColour) = kept;
        }
    }

    private static double? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;
}
