using System.Text;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Dicom.Models;

namespace Nexaflow.Features.Dicom.Services;

/// <summary>
/// What the assistant is told about a study, in English, and only ever de-identified: the context line, the series list with the
/// index ranges <c>dicom_view_image</c> takes, the image on screen, and the tags it reads. Never a patient's name, ID or date of birth —
/// whatever the tab's Hide-patient switch says.
/// </summary>
internal static class DicomAssistantWords
{
    /// <summary>How the assistant should treat the page.</summary>
    public const string Guidance =
        "This is a medical DICOM viewer that changes nothing on disk. To understand the study: dicom_list_contents gives the " +
        "series (modality, description, body part, image counts, index ranges); dicom_view_image displays a " +
        "chosen image and dicom_capture_image lets you actually see it; dicom_read_tags exposes its metadata. " +
        "On the person's screen you can change the window (dicom_set_window), go to a frame (dicom_go_to_frame), play the cine (dicom_play_cine), measure (dicom_measure, dicom_list_measurements, dicom_clear_measurements) and hide the patient's details (dicom_hide_patient). " +
                "Patient-identifying data (name, ID, date of birth, accession, physician/institution) is deliberately " +
        "withheld from your context and every tool — describe imaging findings and study structure only, and " +
        "never claim to know the patient's identity.";

    /// <summary>The most tags one read hands back; a query narrows the rest.</summary>
    private const int TagsAtOnce = 250;

    /// <summary>The page as the assistant's context describes it.</summary>
    public static string Context(bool loading, DicomContainer? container, DicomInstanceInfo? shown, int frameIndex,
                                 double windowWidth, double windowCenter)
    {
        if (loading) return "A DICOM container is still loading.";
        if (container is null || container.IsEmpty) return "An empty DICOM viewer (no content found).";

        var selText = shown is null ? "" :
            $" Currently viewing a {shown.Modality} image" +
            (string.IsNullOrEmpty(shown.SeriesDescription) ? "" : $" from series \"{shown.SeriesDescription}\"") +
            (string.IsNullOrEmpty(shown.BodyPart) ? "" : $" ({shown.BodyPart})") +
            $", {shown.Columns}×{shown.Rows}" +
            (shown.Frames > 1 ? $", {shown.Frames} frames (frame {frameIndex + 1})" : "") +
            $", window {windowWidth:0}/level {windowCenter:0}.";
        return $"A DICOM viewer showing '{container.Title}': {container.Summary}.{selText} " +
               "Call dicom_list_contents for the series/image list, dicom_view_image to display a chosen image, " +
               "dicom_capture_image to see it, dicom_read_tags for its metadata. Patient identifiers are withheld.";
    }

    /// <summary>
    /// Each series of <paramref name="container"/> with its modality, description, body part, image count and the 1-based index range
    /// of its images — the container's flat, tree-ordered image list grouped back into series by the series list they share.
    /// </summary>
    public static ToolResult Contents(DicomContainer? container)
    {
        if (container is null || container.IsEmpty) return ToolResult.Error("No DICOM content loaded.");

        var sb = new StringBuilder();
        sb.AppendLine(container.Summary + ".");

        var images = container.Images;
        int i = 0, seriesNo = 0;
        while (i < images.Count)
        {
            var series = images[i].SeriesImages;
            var start = i;
            while (i < images.Count && ReferenceEquals(images[i].SeriesImages, series)) i++;
            seriesNo++;
            var info = images[start].Instance!;
            var desc = string.IsNullOrEmpty(info.SeriesDescription) ? "" : $" \"{info.SeriesDescription}\"";
            var body = string.IsNullOrEmpty(info.BodyPart) ? "" : $", {info.BodyPart}";
            var frames = info.Frames > 1 ? $", {info.Frames} frames each" : "";
            var study = string.IsNullOrEmpty(info.StudyDescription) ? "" : $" [study: {info.StudyDescription}]";
            sb.AppendLine($"Series {seriesNo}: {info.Modality}{desc}{body} — images {start + 1}-{i} ({i - start} image(s){frames}){study}");
        }
        if (container.Reports.Count > 0)
            sb.AppendLine($"{container.Reports.Count} encapsulated report(s).");

        return ToolResult.Ok(container.Summary, sb.ToString().TrimEnd());
    }

    /// <summary>The image on screen: modality, series, body part, size, frames, the frame shown and the window.</summary>
    public static string ImageInfo(DicomInstanceInfo? shown, int frameIndex, double windowWidth, double windowCenter)
    {
        if (shown is null) return "No image is selected.";
        var series = string.IsNullOrEmpty(shown.SeriesDescription) ? "" : $", series \"{shown.SeriesDescription}\"";
        var body = string.IsNullOrEmpty(shown.BodyPart) ? "" : $", {shown.BodyPart}";
        return $"{shown.Modality} image{series}{body}, {shown.Columns}×{shown.Rows}px, {shown.Frames} frame(s), showing frame " +
               $"{frameIndex + 1}, window {windowWidth:0}/level {windowCenter:0}, transfer syntax {shown.TransferSyntaxName}.";
    }

    /// <summary>The image on screen as a tool's answer.</summary>
    public static ToolResult ImageResult(DicomInstanceInfo? shown, int frameIndex, double windowWidth, double windowCenter) =>
        shown is null
            ? ToolResult.Error("No image is selected.")
            : ToolResult.Ok($"{shown.Modality} {shown.Columns}×{shown.Rows}", ImageInfo(shown, frameIndex, windowWidth, windowCenter));

    /// <summary>The tags <paramref name="query"/> finds — every one when it is empty — a line each, up to <see cref="TagsAtOnce"/>.</summary>
    public static ToolResult Tags(IReadOnlyList<DicomTagItem> tags, string? query)
    {
        var found = string.IsNullOrEmpty(query) ? tags : tags.Where(t => t.Matches(query)).ToList();
        if (found.Count == 0) return ToolResult.Ok("No matching tags.", "No matching tags.");

        var text = string.Join("\n", found.Take(TagsAtOnce).Select(t => $"{t.Tag} {t.Name} [{t.Vr}] = {t.Value}"));
        if (found.Count > TagsAtOnce) text += $"\n… (+{found.Count - TagsAtOnce} more; narrow with 'query')";
        return ToolResult.Ok($"{found.Count} tag(s).", text);
    }
}
