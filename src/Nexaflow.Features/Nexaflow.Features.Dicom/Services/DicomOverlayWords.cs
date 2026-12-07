using System.Globalization;
using FellowOakDicom;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.Localization;

namespace Nexaflow.Features.Dicom.Services;

/// <summary>
/// The words written in the image's corners: the technical line top-left — modality, size, the live window and, for a multi-frame
/// image, where it is in the sequence — and the patient line top-right. They are written again for every frame drawn (cine, a
/// window/level drag), so their wording is looked up once per tab rather than once per frame.
/// </summary>
internal sealed class DicomOverlayWords
{
    private readonly string _technical = Str.Get("Dicom.Overlay.TechFormat");
    private readonly string _technicalFrame = Str.Get("Dicom.Overlay.TechFrameFormat");
    private readonly string _patient = Str.Get("Dicom.Overlay.PatientFormat");
    private readonly string _patientBirth = Str.Get("Dicom.Overlay.PatientBirthFormat");
    private readonly string _unknownPatientName = Str.Get("Dicom.Tree.UnknownPatientName");

    /// <summary>The technical line for <paramref name="info"/> at the window shown; a frame counter only when there is more than one.</summary>
    public string Technical(DicomInstanceInfo info, double windowWidth, double windowCenter, int frameIndex, int frameCount) =>
        frameCount > 1
            ? string.Format(CultureInfo.CurrentCulture, _technicalFrame, info.Modality, info.Columns, info.Rows,
                windowWidth, windowCenter, frameIndex + 1, frameCount)
            : string.Format(CultureInfo.CurrentCulture, _technical, info.Modality, info.Columns, info.Rows,
                windowWidth, windowCenter);

    /// <summary>The patient's name, ID and, when recorded, date of birth, from the header the renderer read — never handed to the
    /// assistant. Empty when there is no header, or it cannot be read.</summary>
    public string Patient(DicomDataset? dataset)
    {
        if (dataset is null) return string.Empty;
        try
        {
            var name = DicomTags.PersonName(dataset, DicomTag.PatientName, _unknownPatientName);
            var id = DicomTags.Str(dataset, DicomTag.PatientID, "—");
            var dob = DicomTags.Date(dataset, DicomTag.PatientBirthDate);
            return string.IsNullOrEmpty(dob)
                ? string.Format(CultureInfo.CurrentCulture, _patient, name, id)
                : string.Format(CultureInfo.CurrentCulture, _patientBirth, name, id, dob);
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>What the technical line says in place of the image when it cannot be drawn: the transfer syntax — fo-dicom's name
    /// for it, or the shown language's word when the instance carries no file meta information — and why.</summary>
    public static string RenderFailed(DicomInstanceInfo info, string reason)
    {
        var syntax = string.IsNullOrEmpty(info.TransferSyntaxUid) ? Str.Get("Dicom.Overlay.UnknownTransferSyntax") : info.TransferSyntaxName;
        return Str.Format("Dicom.Overlay.RenderFailedFormat", syntax, info.TransferSyntaxUid, reason);
    }
}
