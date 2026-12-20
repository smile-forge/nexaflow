using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Svg.ViewModels;

namespace Nexaflow.Features.Svg.ClientTools;

/// <summary>
/// The AI tools the SVG viewer exposes. Both only read the loaded artwork, so they auto-run. <c>render_svg_image</c> rasterizes it to a
/// PNG — off the UI thread, straight from the recorded picture — so the model can actually see the vector art.
/// </summary>
internal static class SvgTools
{
    private const int MaxDimension = 1024;

    public static IReadOnlyList<IClientTool> For(SvgViewModel vm) =>
    [
        new DelegateClientTool(
            "render_svg_image",
            "Render this SVG to a raster image and return it so you can see the artwork.",
            [],
            ToolSafety.SafeOperation,
            (_, ct) => RenderAsync(vm, ct),
            exemptFromRepeatGuard: true) { Needs = [AiAbility.ImageRecognition] },

        new DelegateClientTool(
            "get_svg_info",
            "Get the SVG's dimensions, viewBox and drawable-element count.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(ToolResult.Ok(
                $"{vm.FileName}: {vm.DimensionsText}, {vm.ElementCount:N0} elements.", vm.DescribeInfo())),
            parallelizable: true),

      new DelegateClientTool(
          "set_checkerboard",
          "Show or hide the transparency checkerboard behind the art on the user's screen, as the toolbar's Checkerboard toggle does. Without 'show' it flips. render_svg_image is not affected.",
          [new ClientToolParameter("show", "true to show the checkerboard, false for the plain canvas.", Required: false, Type: "boolean")],
          ToolSafety.SafeOperation,
          (args, _) => Task.FromResult(SetCheckerboard(vm, args))) { OnScreenOnly = true },
    ];

    private static ToolResult SetCheckerboard(SvgViewModel vm, JsonObject args)
    {
        vm.ShowCheckerboard = ToolArgs.Bool(args, "show", !vm.ShowCheckerboard);
        return ToolResult.Ok($"Checkerboard {(vm.ShowCheckerboard ? "shown" : "hidden")}.");
    }

    private static async Task<ToolResult> RenderAsync(SvgViewModel vm, CancellationToken ct)
    {
        if (vm.Artwork is null)
            return ToolResult.Error("The SVG isn't loaded yet.");

        var png = await vm.File.RenderPngAsync(MaxDimension).WaitAsync(ct);
        if (png is not { Length: > 0 })
            return ToolResult.Error("Couldn't render the SVG.");

        return ToolResult.Ok($"Rendered {vm.FileName}.", "A raster render of the SVG is attached for you to look at.")
            with { Images = [new ContextImage(png, "image/png", vm.FileName)] };
    }
}
