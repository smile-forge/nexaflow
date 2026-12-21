using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.Features.Dicom.Services;

namespace Nexaflow.Features.Dicom.ViewModels;

/// <summary>
/// The page as the assistant sees it: a context line, its tools — list the study, show an image, read the image on screen and its tags,
/// step its frames, capture it — and how it should treat the page. What it is told is <see cref="DicomAssistantWords"/>'s, and never
/// identifies the patient, whatever the page's Hide-patient switch says.
/// </summary>
public sealed partial class DicomViewModel
{
    public bool IsContextReady => !IsLoading;

    public string GetContext() =>
        DicomAssistantWords.Context(IsLoading, Container, SelectedNode?.Instance, FrameIndex, WindowWidth, WindowCenter);

    /// <summary>A stable per-tab scope so two pinned DICOM tabs expose distinctly-named tool contexts
    /// rather than collapsing first-wins.</summary>
    public string? GetSecurityContext()
    {
        var id = _originParams.TryGetValue("path", out var p) && !string.IsNullOrEmpty(p) ? p
               : _originParams.TryGetValue("paths", out var ps) && !string.IsNullOrEmpty(ps) ? ps
               : Container?.Title;
        return $"dicom:{id}";
    }

    /// <summary>The scan's files this tab shows.</summary>
    public ContextGrant GetContextGrant()
        => _originParams.TryGetValue("path", out var p) && !string.IsNullOrEmpty(p) ? ContextGrant.OfFile(p)
         : _originParams.TryGetValue("paths", out var ps) && !string.IsNullOrEmpty(ps) ? ContextGrant.OfFiles(ps.Split('|', StringSplitOptions.RemoveEmptyEntries))
         : ContextGrant.None;

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool("dicom_list_contents",
            "List the de-identified structure of the open container: each series with its modality, description, body part, image count and the 1-based image index range you can pass to dicom_view_image. No patient identifiers.",
            [], ToolSafety.SafeOperation, (_, _) => Task.FromResult(DicomAssistantWords.Contents(Container))),

        new DelegateClientTool("dicom_view_image",
            "Display a specific image (so you can then capture it). Argument 'index' is 1-based, from dicom_list_contents.",
            [new ClientToolParameter("index", "1-based image index within the container", Required: true, Type: "number")],
            ToolSafety.SafeOperation, async (args, _) => await ViewImageResultAsync(ToolArgs.Int(args, "index", 0))),

        new DelegateClientTool("dicom_get_current_image_info",
            "Report the currently displayed image's modality, series, geometry, frame position and window/level. No patient identifiers.",
            [], ToolSafety.SafeOperation, (_, _) => Task.FromResult(CurrentImageResult())),

        new DelegateClientTool("dicom_read_tags",
            "Read the current image's DICOM tags (de-identified — patient identifiers are masked). Optional 'query' filters by tag id, name or value.",
            [new ClientToolParameter("query", "optional filter over tag id / name / value", Required: false)],
            ToolSafety.SafeOperation, (args, _) => ReadTagsResultAsync(ToolArgs.Str(args, "query"))),

        new DelegateClientTool("dicom_next_frame", "Advance to the next frame of a multi-frame image.",
            [], ToolSafety.SafeOperation, (_, _) => { NextFrame(); return Task.FromResult(CurrentImageResult()); }),

        new DelegateClientTool("dicom_prev_frame", "Go to the previous frame of a multi-frame image.",
            [], ToolSafety.SafeOperation, (_, _) => { PrevFrame(); return Task.FromResult(CurrentImageResult()); }),

        new DelegateClientTool("dicom_set_window",
            "Set the image's window and level as the toolbar does: a 'preset' (default restores the image's own window; bone, lung, soft and brain are the CT windows), or a 'width' and 'center' of your own; 'invert' flips the greyscale. Give at least one.",
            [
                new ClientToolParameter("preset", "A window preset.", Required: false, Choices: ["default", "bone", "lung", "soft", "brain"]),
                new ClientToolParameter("width", "Window width.", Required: false, Type: "number"),
                new ClientToolParameter("center", "Window level (centre).", Required: false, Type: "number"),
                new ClientToolParameter("invert", "True to invert the greyscale, false to restore it.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation, (args, _) => SetWindowResultAsync(args)) { OnScreenOnly = true },

        new DelegateClientTool("dicom_go_to_frame",
            "Show a given frame of a multi-frame image, as the frame slider does. 'frame' is 1-based.",
            [new ClientToolParameter("frame", "1-based frame number", Required: true, Type: "number")],
            ToolSafety.SafeOperation, (args, _) => GoToFrameResultAsync(ToolArgs.Int(args, "frame", 0))) { OnScreenOnly = true },

        new DelegateClientTool("dicom_play_cine",
            "Start or stop the cine loop of a multi-frame image, as the play button does.",
            [new ClientToolParameter("play", "True to play (the default), false to stop.", Required: false, Type: "boolean")],
            ToolSafety.SafeOperation, (args, _) => PlayCineResultAsync(ToolArgs.Bool(args, "play", true))) { OnScreenOnly = true },

        new DelegateClientTool("dicom_measure",
            "Measure on the image on screen, in its source pixels (x across from the left, y down from the top). 'tool' length takes x1,y1 to x2,y2 and answers in mm; angle takes the arm x1,y1, the vertex x2,y2 and the arm x3,y3; rectangle and ellipse take opposite corners x1,y1 and x2,y2 and answer area and intensity; probe takes the point x1,y1 and reads the pixel value (HU for CT). All but probe stay drawn on the frame.",
            [
                new ClientToolParameter("tool", "What to measure.", Choices: ["length", "angle", "rectangle", "ellipse", "probe"]),
                new ClientToolParameter("x1", "First point, x.", Type: "number"),
                new ClientToolParameter("y1", "First point, y.", Type: "number"),
                new ClientToolParameter("x2", "Second point, x (not for probe).", Required: false, Type: "number"),
                new ClientToolParameter("y2", "Second point, y (not for probe).", Required: false, Type: "number"),
                new ClientToolParameter("x3", "Third point, x (angle only).", Required: false, Type: "number"),
                new ClientToolParameter("y3", "Third point, y (angle only).", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation, (args, _) => MeasureResultAsync(args)) { OnScreenOnly = true },

        new DelegateClientTool("dicom_list_measurements",
            "List the measurements drawn on the frame on screen - the person's and yours - each with its tool, points and readout.",
            [], ToolSafety.SafeOperation, (_, _) => ListMeasurementsResultAsync()),

        new DelegateClientTool("dicom_clear_measurements",
            "Remove every measurement drawn on the frame on screen, as the Clear button does.",
            [], ToolSafety.SafeOperation, (_, _) => ClearMeasurementsResultAsync()) { OnScreenOnly = true },

        new DelegateClientTool("dicom_hide_patient",
            "Hide the patient's identifying details on the person's screen, as the Hide patient switch does. Showing them again is the person's to do.",
            [], ToolSafety.SafeOperation, (_, _) => HidePatientResultAsync()) { OnScreenOnly = true },

        new DelegateClientTool("dicom_capture_image",
            "Capture the current image at its present window/level as a PNG for you to look at.",
            [], ToolSafety.SafeOperation, (_, _) => Task.FromResult(CaptureImageResult())) { Needs = [AiAbility.ImageRecognition] },
    ];

    public ContextSecurityRisk GetContextSecurityRisk() => ContextSecurityRisk.Medium;

    public string? GetAiSystemPromptGuidance() => DicomAssistantWords.Guidance;

    private ToolResult CurrentImageResult() =>
        DicomAssistantWords.ImageResult(SelectedNode?.Instance, FrameIndex, WindowWidth, WindowCenter);

    private async Task<ToolResult> ViewImageResultAsync(int index)
    {
        if (Container is null || Container.IsEmpty) return ToolResult.Error("No DICOM content loaded.");
        if (index < 1 || index > Container.Images.Count)
            return ToolResult.Error($"index must be between 1 and {Container.Images.Count}.");

        SelectedNode = Container.Images[index - 1];   // the tree and the pane follow
        await _showing;                               // drawn before the assistant captures it
        return ToolResult.Ok($"Now viewing image {index}.",
            DicomAssistantWords.ImageInfo(SelectedNode?.Instance, FrameIndex, WindowWidth, WindowCenter));
    }

    private async Task<ToolResult> ReadTagsResultAsync(string? query)
    {
        if (SelectedNode?.FilePath is not { } path) return ToolResult.Error("No instance is selected.");

        // ALWAYS de-identified for the AI, regardless of the UI's Hide-patient toggle.
        var tags = await DicomTagReader.ReadAsync(_io, path, hidePatient: true, DicomTagWording.Assistant, _cts.Token);
        return DicomAssistantWords.Tags(tags, query);
    }

    private ToolResult CaptureImageResult()
    {
        if (CurrentBitmap is not { } shown) return ToolResult.Error("No image is currently displayed.");
        try
        {
            using var png = new MemoryStream();
            shown.Save(png);
            var img = new ContextImage(png.ToArray(), "image/png", SelectedNode?.Instance?.Modality);
            return ToolResult.Ok("Captured the current image.", "Captured the current DICOM image (attached).")
                with { Images = [img] };
        }
        catch (Exception ex) { return ToolResult.Error($"Capture failed: {ex.Message}"); }
    }

    private const string MeasureTools = "length, angle, rectangle, ellipse, probe";

    private async Task<ToolResult> SetWindowResultAsync(JsonObject args)
    {
        var preset = ToolArgs.Str(args, "preset");
        var width = ToolArgs.DoubleOrNull(args, "width");
        var center = ToolArgs.DoubleOrNull(args, "center");
        bool? invert = args.ContainsKey("invert") ? ToolArgs.Bool(args, "invert") : null;
        if (preset is null && width is null && center is null && invert is null)
            return ToolResult.Error("Give a 'preset', a 'width' and/or 'center', or 'invert'.");
        if (preset is not null && !(preset == DicomWindowPresets.Default || DicomWindowPresets.TryGet(preset, out _, out _)))
            return ToolResult.Error("'preset' must be one of default, bone, lung, soft, brain.");

        var rendered = await _shell.RunOnUiAsync(() =>
        {
            if (_renderer is null || !HasImage) return Task.FromResult<Task?>(null);
            if (preset is not null) ApplyWindowPreset(preset);
            if (width is not null || center is not null) SetWindow(width ?? WindowWidth, center ?? WindowCenter);
            if (invert is { } flip) Invert = flip;
            return Task.FromResult<Task?>(RenderAsync());
        });
        if (rendered is null) return ToolResult.Error("No image is on screen.");
        await rendered;
        return await _shell.RunOnUiAsync(() => Task.FromResult(ToolResult.Ok($"window {WindowWidth:0}/{WindowCenter:0}",
            CurrentImageResult().ModelText + (Invert ? " Inverted." : ""))));
    }

    private async Task<ToolResult> GoToFrameResultAsync(int frame)
    {
        var rendered = await _shell.RunOnUiAsync(() => Task.FromResult<Task?>(HasImage && MultiFrame && frame >= 1 && frame <= FrameCount ? Show(frame) : null));
        if (rendered is null)
            return await _shell.RunOnUiAsync(() => Task.FromResult(MultiFrame
                ? ToolResult.Error($"'frame' must be between 1 and {FrameCount}.")
                : ToolResult.Error("The image on screen has one frame.")));
        await rendered;
        return await _shell.RunOnUiAsync(() => Task.FromResult(CurrentImageResult()));

        Task Show(int number)
        {
            StopCine();
            FrameIndex = number - 1;
            return RenderAsync();
        }
    }

    private Task<ToolResult> PlayCineResultAsync(bool play) => _shell.RunOnUiAsync(() =>
    {
        if (!MultiFrame) return Task.FromResult(ToolResult.Error("The image on screen has one frame."));
        IsCine = play;
        return Task.FromResult(ToolResult.Ok(play ? "playing" : "stopped", play ? "The cine loop is playing." : "The cine loop is stopped."));
    });

    private Task<ToolResult> MeasureResultAsync(JsonObject args)
    {
        var name = ToolArgs.Str(args, "tool")?.ToLowerInvariant();
        MeasurementTool? tool = name switch
        {
            "length" => MeasurementTool.Length, "angle" => MeasurementTool.Angle, "rectangle" => MeasurementTool.Rectangle,
            "ellipse" => MeasurementTool.Ellipse, "probe" => MeasurementTool.Probe, _ => null,
        };
        if (tool is not { } chosen) return Task.FromResult(ToolResult.Error($"'tool' must be one of {MeasureTools}."));

        var points = new List<ImagePoint>();
        for (var i = 1; i <= Math.Max(1, chosen.PointsNeeded()); i++)
        {
            if (ToolArgs.DoubleOrNull(args, $"x{i}") is not { } x || ToolArgs.DoubleOrNull(args, $"y{i}") is not { } y)
                return Task.FromResult(ToolResult.Error($"A {name} needs x{i} and y{i}."));
            points.Add(new ImagePoint(x, y));
        }

        return _shell.RunOnUiAsync(() =>
        {
            if (!HasImage || SelectedNode?.Instance is not { IsImage: true } shown) return Task.FromResult(ToolResult.Error("No image is on screen."));
            if (points.Any(p => p.X < 0 || p.Y < 0 || p.X > shown.Columns || p.Y > shown.Rows))
                return Task.FromResult(ToolResult.Error($"Points must lie on the image: x from 0 to {shown.Columns}, y from 0 to {shown.Rows}."));

            if (chosen == MeasurementTool.Probe)
                return Task.FromResult(Measure.ProbeAt(points[0]) is { } read
                    ? ToolResult.Ok("probed", read)
                    : ToolResult.Error("This image's pixels cannot be read."));

            var made = Measure.Commit(chosen, points);
            return Task.FromResult(ToolResult.Ok($"{name}: {made.Label}", $"Drawn on frame {FrameIndex + 1}: {name} {made.Label}"));
        });
    }

    private Task<ToolResult> ListMeasurementsResultAsync() => _shell.RunOnUiAsync(() =>
    {
        if (!HasImage) return Task.FromResult(ToolResult.Error("No image is on screen."));
        if (Measure.Current.Count == 0) return Task.FromResult(ToolResult.Ok("none", $"Nothing is measured on frame {FrameIndex + 1}."));
        var lines = Measure.Current.Select(m => $"{m.Tool.ToString().ToLowerInvariant()} at "
            + string.Join(" ", m.Points.Select(p => $"({p.X:0.#},{p.Y:0.#})")) + $" = {m.Label}");
        return Task.FromResult(ToolResult.Ok($"{Measure.Current.Count} measurement(s)", string.Join("\n", lines)));
    });

    private Task<ToolResult> ClearMeasurementsResultAsync() => _shell.RunOnUiAsync(() =>
    {
        if (!HasImage) return Task.FromResult(ToolResult.Error("No image is on screen."));
        var removed = Measure.Current.Count;
        Measure.Clear();
        return Task.FromResult(ToolResult.Ok("cleared", $"Removed {removed} measurement(s) from frame {FrameIndex + 1}."));
    });

    private Task<ToolResult> HidePatientResultAsync() => _shell.RunOnUiAsync(() =>
    {
        HidePatientInfo = true;
        return Task.FromResult(ToolResult.Ok("hidden", "The patient's details are hidden on the person's screen."));
    });
}
