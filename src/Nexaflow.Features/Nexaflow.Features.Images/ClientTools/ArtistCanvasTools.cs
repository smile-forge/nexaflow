using System.Globalization;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Images.ClientTools;

/// <summary>
/// A blank canvas made for the assistant on Artist's start screen, as its canvas setup and Create make one: the setup's preset, unit,
/// size, resolution, orientation, background, colour mode and depth set as the person sets them, then Create pressed.
/// </summary>
internal sealed class ArtistCanvasTools(ArtistViewModel artist, IShellServices? shell)
{
    /// <summary>The longest a canvas made is waited for to open in the tab.</summary>
    private static readonly TimeSpan Opening = TimeSpan.FromSeconds(30);

    public IReadOnlyList<IClientTool> All() =>
    [
        new DelegateClientTool(
            "new_canvas",
            "Start a blank canvas on Artist's start screen — a tab with no picture open — as its canvas setup and Create do. 'preset' names "
          + "one of the setup's sizes; or give 'width' and 'height' in 'unit' (px, mm or in) and 'dpi'; 'swap' turns it from portrait to "
          + "landscape or back. 'background' is transparent (the default), white, or #RRGGBB; 'mode' rgb or grey; 'depth' 8, 16 or 32 "
          + "bits. The canvas opens in the tab, ready for edit_layers, generate_layer and the rest.",
            [
                new ClientToolParameter("preset", "One of the setup's sizes, by name — such as A4 or 1080p.", Required: false),
                new ClientToolParameter("width", "The width, in 'unit'.", Required: false, Type: "number"),
                new ClientToolParameter("height", "The height, in 'unit'.", Required: false, Type: "number"),
                new ClientToolParameter("unit", "px, mm or in. px when not given.", Required: false, Choices: ["px", "mm", "in"]),
                new ClientToolParameter("dpi", "Pixels to the inch.", Required: false, Type: "number"),
                new ClientToolParameter("swap", "true to swap its width and height.", Required: false, Type: "boolean"),
                new ClientToolParameter("background", "transparent, white, or #RRGGBB.", Required: false),
                new ClientToolParameter("mode", "rgb or grey.", Required: false, Choices: ["rgb", "grey"]),
                new ClientToolParameter("depth", "8, 16 or 32 bits.", Required: false, Type: "integer"),
            ],
            ToolSafety.SafeOperation,
            async (args, _) => await MakeAsync(args)),
    ];

    private async Task<ToolResult> MakeAsync(JsonObject args)
    {
        var unit = ToolArgs.Str(args, "unit") switch { null or "px" => CanvasUnit.Pixels, "mm" => CanvasUnit.Millimetres, "in" => CanvasUnit.Inches, _ => (CanvasUnit?)null };
        if (unit is null) return ToolResult.Error("no such unit", "unit is px, mm or in.");
        var model = ToolArgs.Str(args, "mode") switch { null or "rgb" => ColourModel.Rgb, "grey" => ColourModel.Grey, _ => (ColourModel?)null };
        var depth = (ToolArgs.IntOrNull(args, "depth") ?? 8) switch { 8 => ChannelDepth.U8, 16 => ChannelDepth.U16, 32 => ChannelDepth.F32, _ => (ChannelDepth?)null };
        if (model is null || depth is null) return ToolResult.Error("no such colour", "mode is rgb or grey; depth is 8, 16 or 32.");
        var background = ToolArgs.Str(args, "background")?.Trim();
        if (background is not (null or "transparent" or "white") && (background.TrimStart('#') is not { Length: 6 } hex || !hex.All(Uri.IsHexDigit)))
            return ToolResult.Error("no such background", "background is transparent, white or #RRGGBB.");
        double? width = ToolArgs.DoubleOrNull(args, "width"), height = ToolArgs.DoubleOrNull(args, "height"), dpi = ToolArgs.DoubleOrNull(args, "dpi");
        var presetName = ToolArgs.Str(args, "preset");

        Task? making = null;
        string? why = null;
        // The canvas is written as a draft and opened in the tab, which reads it in the background: it is made once the tab has it.
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (artist.CurrentDocument is not null && artist.IsContextReady) opened.TrySetResult();
        }
        await OnUi(() =>
        {
            if (!artist.IsStarting) { why = "A picture is open in this tab: a blank canvas is started in a tab with none — open_page opens Artist with no path."; return; }
            var setup = artist.Start.Setup;
            if (presetName is { Length: > 0 })
            {
                if (setup.Presets.FirstOrDefault(p => string.Equals(p.Label, presetName, StringComparison.OrdinalIgnoreCase)) is not { } preset)
                {
                    why = "No size is called that: the setup offers " + string.Join(", ", setup.Presets.Where(p => !p.IsCustom).Select(p => p.Label)) + ".";
                    return;
                }
                setup.Preset = preset;
            }
            setup.Unit = setup.Units.First(u => u.Unit == unit);
            if (width is { } w) setup.WidthText = w.ToString(CultureInfo.CurrentCulture);
            if (height is { } h) setup.HeightText = h.ToString(CultureInfo.CurrentCulture);
            if (dpi is { } d) setup.DpiText = d.ToString(CultureInfo.CurrentCulture);
            if (ToolArgs.Bool(args, "swap")) setup.SwapOrientationCommand.Execute(null);
            switch (background)
            {
                case null or "transparent": setup.Background = CanvasBackgroundKind.Transparent; break;
                case "white": setup.Background = CanvasBackgroundKind.White; break;
                default:
                    setup.Background = CanvasBackgroundKind.Colour;
                    setup.BackgroundColour = ColorSpec.Parse(background);
                    break;
            }
            setup.Model = ColourModelChoice.Of(model.Value);
            setup.Depth = ChannelDepthChoice.Of(depth.Value);
            if (!artist.Start.CreateCommand.CanExecute(null))
            {
                why = setup.SizeNote ?? "The size is not one a canvas can be: give a width and height of at least a pixel each.";
                return;
            }
            artist.PropertyChanged += Watch;
            making = artist.Start.CreateCommand.ExecuteAsync(null);
        });
        if (why is not null) return ToolResult.Error("no canvas", why);
        try
        {
            await making!;
            await opened.Task.WaitAsync(Opening);
        }
        catch (TimeoutException)
        {
            return ToolResult.Error("no canvas", "The canvas was made, but the tab has not opened it yet.");
        }
        finally
        {
            await OnUi(() => artist.PropertyChanged -= Watch);
        }
        var made = await OnUiAsync(() => artist.CurrentDocument?.Picture);
        return made is null
            ? ToolResult.Error("no canvas", "The canvas could not be made.")
            : ToolResult.Ok("canvas made", string.Create(CultureInfo.InvariantCulture,
                $"Made a blank canvas of {made.Width} × {made.Height} pixels at {made.Dpi:0} dpi, {(made.Colour.Model == ColourModel.Grey ? "grey" : "rgb")} {made.Colour.Bits}-bit, open in this tab; describe_picture shows it."));
    }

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
