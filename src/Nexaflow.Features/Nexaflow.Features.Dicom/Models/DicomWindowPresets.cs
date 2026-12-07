namespace Nexaflow.Features.Dicom.Models;

/// <summary>
/// The windows the toolbar offers, by the key its buttons pass. The CT ones are the standard width and centre in Hounsfield units,
/// and still useful on any greyscale image; <see cref="Default"/> is whatever window the image itself declared, and
/// <see cref="Custom"/> is what the window becomes once it is dragged by hand, so that no preset stays lit.
/// </summary>
public static class DicomWindowPresets
{
    public const string Default = "default";
    public const string Custom = "custom";

    /// <summary>The window a CT preset sets; false for <see cref="Default"/>, <see cref="Custom"/> and any key it does not know.</summary>
    public static bool TryGet(string key, out double width, out double center)
    {
        (width, center) = key switch
        {
            "bone" => (2000d, 400d),
            "lung" => (1500d, -600d),
            "soft" => (400d, 40d),
            "brain" => (80d, 40d),
            _ => (0d, 0d),
        };
        return width > 0;
    }
}
