using System.IO;
using FellowOakDicom;
using Nexaflow.Features.Common;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Dicom.Services;

/// <summary>
/// The encapsulated reports a study tab has opened: each one's document taken out of its instance and written where the viewer that
/// opens it reads it, registered as coming from the tab — so that viewer's breadcrumb leads back to the study, not to the temp folder —
/// and deleted, with its breadcrumb, when the tab closes.
/// </summary>
internal sealed class DicomReportShelf : IDisposable
{
    /// <summary>Why the reports are on the disk directly: they are the tab's own, extracted to the temp folder.</summary>
    private const string ReportsHere = "reports extracted to the temp folder for the viewer that opens them";

    private readonly DicomIo _io;
    private readonly IReadOnlyDictionary<string, string> _originParams;
    private readonly List<string> _kept = [];

    /// <param name="originParams">The params that open the tab again — what each report's breadcrumb leads back to.</param>
    public DicomReportShelf(DicomIo io, IReadOnlyDictionary<string, string> originParams)
    {
        _io = io;
        _originParams = originParams;
    }

    /// <summary>
    /// The document <paramref name="report"/> carries, written out and registered as coming from <paramref name="container"/>'s tab;
    /// null when the instance holds no document.
    /// </summary>
    public async Task<string?> ExtractAsync(DicomNode report, DicomContainer? container, CancellationToken ct)
    {
        var ds = (await _io.OpenAsync(report.FilePath!, FileReadOption.ReadAll, ct)).Dataset;
        if (!ds.TryGetValues<byte>(DicomTag.EncapsulatedDocument, out var bytes) || bytes.Length == 0)
            return null;

        var ext = report.Instance?.EncapsulatedMimeType switch
        {
            var m when m?.Contains("pdf", StringComparison.OrdinalIgnoreCase) == true => ".pdf",
            var m when m?.Contains("xml", StringComparison.OrdinalIgnoreCase) == true => ".xml",
            _ => ".bin",
        };

        var safeTitle = string.Concat((container?.Title ?? "report").Split(Path.GetInvalidFileNameChars()));
        var kept = Keep(bytes, $"{safeTitle}-{Guid.NewGuid():N}{ext}");
        OriginBreadcrumbs.Register(kept, DicomTabRegistration.StaticPageKind, new Dictionary<string, string>(_originParams),
                                   container?.DisplayTitle ?? "DICOM");
        return kept;
    }

    /// <summary>A report's bytes written where the viewer that opens it reads them.</summary>
    [LocalDiskOnly(ReportsHere)]
    private string Keep(byte[] bytes, string name)
    {
        var path = Path.Combine(CacheLocation.SessionFolder("dicom-reports"), name);
        File.WriteAllBytes(path, bytes);
        _kept.Add(path);
        return path;
    }

    /// <summary>The tab closed: every report it extracted goes, and its breadcrumb with it.</summary>
    [LocalDiskOnly(ReportsHere)]
    public void Dispose()
    {
        foreach (var path in _kept)
        {
            OriginBreadcrumbs.Clear(path);
            try { if (File.Exists(path)) File.Delete(path); } catch { /* still held open by the viewer showing it */ }
        }
        _kept.Clear();
    }
}
