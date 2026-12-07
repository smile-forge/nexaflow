using System.Globalization;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Font.Models;
using Nexaflow.Features.Font.ViewModels;

namespace Nexaflow.Features.Font.ClientTools;

/// <summary>
/// Renders a font from the compare list to a PNG so the AI can actually see the glyph shapes — the sample text (big) plus the
/// alphabet/digits/symbols specimen (small), as the on-screen row sets them, in whatever font it names. Read-only, and drawn off the
/// UI thread from the face's own bytes (<see cref="FontSpecimen"/>). Reference a font by its 1-based index or name; text and size
/// can be overridden.
/// </summary>
public sealed class FontRenderTool(FontViewModel vm) : IClientTool
{
    public string Name => "render_font_preview";

    public IReadOnlyList<AiAbility> Needs => [AiAbility.ImageRecognition];

    public string Description =>
        "Render a font from the compare list to an image you can look at (the sample text plus a small " +
        "alphabet/digits/symbols specimen, in that font). Use it to judge or describe how a font looks. " +
        "Reference the font by its 1-based index or name; omit for the selected font. Optionally override " +
        "the text and point size.";

    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("font", "The font to render: its 1-based index in the compare list, or its name. " +
                    "Omit for the currently selected font.", Required: false),
        new("text", "Text to render. Omit to use the viewer's current preview text.", Required: false),
        new("size", "Point size for the large line. Omit to use the viewer's current size.",
            Required: false, Type: "number"),
    ];

    public ToolSafety Safety => ToolSafety.SafeOperation;
    public bool Parallelizable => true;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var item = vm.ResolveFont(ToolArgs.Str(arguments, "font"));
        if (item is null)
            return ToolResult.Error(
                "No matching font.",
                "No font matched that reference. Reference a font by its 1-based index or name.");
        if (!item.CanRender)
            return ToolResult.Error(
                $"{item.DisplayName} can't be rendered.",
                $"\"{item.DisplayName}\" can't be rendered: {item.LoadError}");

        var text = ToolArgs.Str(arguments, "text") ?? vm.Options.PreviewText;
        var sizePt = double.TryParse(ToolArgs.Str(arguments, "size"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s)
            ? Math.Clamp(s, 6, 200)
            : vm.Options.PreviewSizePt;
        var specimen = vm.Options.SpecimenText;
        var specimenSize = vm.Options.SpecimenSizeDip;

        try
        {
            var faces = await item.Font.ReadFacesAsync().WaitAsync(ct);
            var representative = LoadedFont.RepresentativeOf(faces);
            var face = item.SelectedFace?.Face ?? representative;
            if (face is null || representative is null)
                return ToolResult.Error($"{item.DisplayName} can't be rendered.", $"\"{item.DisplayName}\" has no face that can be read.");

            var png = await Task.Run(() => FontSpecimen.RenderPng(face, representative, text, sizePt * 4.0 / 3.0, specimen, specimenSize), ct);
            return ToolResult.Ok(
                    $"Rendered \"{item.DisplayName}\".",
                    $"An image of \"{text}\" rendered in {item.DisplayName} ({face.FaceName}) at {sizePt:0}pt " +
                    "(with a small alphabet/digits/symbols specimen) is attached for you to look at.")
                with { Images = [new ContextImage(png, "image/png", item.DisplayName)] };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ToolResult.Error($"Couldn't render {item.DisplayName}.", ex.Message);
        }
    }
}
