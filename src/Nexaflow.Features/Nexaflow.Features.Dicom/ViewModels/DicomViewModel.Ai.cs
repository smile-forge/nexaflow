using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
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
}
