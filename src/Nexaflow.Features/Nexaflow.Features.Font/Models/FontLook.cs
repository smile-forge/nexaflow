namespace Nexaflow.Features.Font.Models;

/// <summary>
/// What a piece of text should be set in: an installed family by name, with the weight, slant and width to pick its face by; or
/// one face read from a file, which whoever draws it loads from the face's own bytes for as long as <see cref="Lifetime"/> lasts.
/// Says nothing of how — a view turns it into its toolkit's font.
/// </summary>
public sealed record FontLook(string? InstalledFamily, FontFace? Face, int Weight, FontSlant Slant, int WidthClass, CancellationToken Lifetime)
{
    /// <summary>An installed family, in <paramref name="face"/>'s style where one is given, its regular one otherwise.</summary>
    public static FontLook Installed(string family, FontFace? face = null) =>
        new(family, null, face?.Weight ?? 400, face?.Slant ?? FontSlant.Upright, face?.WidthClass ?? 5, CancellationToken.None);

    /// <summary>A face from a file, held while <paramref name="lifetime"/> lasts.</summary>
    public static FontLook Of(FontFace face, CancellationToken lifetime) =>
        new(null, face, face.Weight, face.Slant, face.WidthClass, lifetime);
}
