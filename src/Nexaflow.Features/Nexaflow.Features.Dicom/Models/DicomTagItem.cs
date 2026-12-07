namespace Nexaflow.Features.Dicom.Models;

/// <summary>One row in the DICOM tag drawer: the tag id, its dictionary name, VR and formatted value.</summary>
public sealed record DicomTagItem(string Tag, string Name, string Vr, string Value)
{
    /// <summary>Whether the drawer's filter, or the assistant's query, finds this row: by its tag id, its name or its value, in any case.</summary>
    public bool Matches(string query) =>
        Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Tag.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Value.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>The row as one line of text, tab-separated, as the drawer's Copy row writes it.</summary>
    public string AsRow => $"{Tag}\t{Name}\t{Value}";
}
