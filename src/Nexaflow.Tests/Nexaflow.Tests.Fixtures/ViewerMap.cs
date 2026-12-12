namespace Nexaflow.Tests.Features.Fixtures;

/// <summary>
/// Sample-set sub-directory → the AutomationId of the viewer its files should default-open in.
/// One map, two enforcement points: the per-file UI smoke (<see cref="SampleFileViewerTests"/>)
/// and the filemap completeness guard (<c>Architecture/FeatureTouchPointTests</c>). When you add
/// a viewer feature, add its row here (plus the sample set and the default-filemap.json entries).
/// </summary>
public static class ViewerMap
{
    public static readonly (string SubDir, string ViewerId)[] BySet =
    [
        ("markdown", "WritingView"),
        // A tune is not a markdown document, but it opens in the markdown tab — as the one fenced
        // block it is, saved back with no fence. Same viewer, different experience id.
        ("music",    "WritingView"),
        ("tabular",  "TabularView"),
        ("text",     "TextView"),
        ("json",     "JsonView"),
        ("logs",     "LogView"),
        ("binary",   "HexView"),
        ("images",   "ImageView"),
        ("model3d",  "Model3DView"),
        ("model3d-formats", "Model3DView"),
        ("model3d-binary", "Model3DView"),
        ("audio",    "AudioView"),
        ("audio-formats", "AudioView"),
        ("video",    "VideoView"),
        ("video-formats", "VideoView"),
        ("font",     "FontView"),
        ("svg",      "SvgView"),
        ("rtf",      "WritingView"),
        ("odt",      "WritingView"),
        ("email",    "EmailView"),
        ("dicom",    "DicomView"),
        ("hdf5",     "Hdf5View"),
        // corrupt.pdf is in this set on purpose: an unreadable PDF must still open the reader tab with an
        // honest panel, so the view has to construct even when PdfPig can't parse a thing.
        ("pdf",      "PdfView"),
    ];
}
