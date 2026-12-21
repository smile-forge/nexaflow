using System.Collections.Concurrent;
using Avalonia.Media;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Visuals.Avalonia.Text.Fonts;

/// <summary>
/// The faces text is set in, each made once for the life of the process and shared by every builder — so setting a run of words never
/// looks a font up again, and a face named in a block's settings is found once.
///
/// <para>
/// Nothing here is released: a typeface is a small description of a face and the fonts behind it are Avalonia's to keep. What is held is
/// the faces the builders and the documents name, which is a handful.
/// </para>
/// </summary>
public static class Typefaces
{
    private static readonly ConcurrentDictionary<(FontFamily Family, FontWeight Weight, FontStyle Style), Typeface> Made = new();

    private static readonly ConcurrentDictionary<string, FontFamily> Named = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The typeface for <paramref name="family"/> at a weight and slant.</summary>
    public static Typeface Of(FontFamily family, FontWeight weight, FontStyle style) =>
        Made.GetOrAdd((family, weight, style), static face => new Typeface(face.Family, face.Style, face.Weight, FontStretch.Normal));

    /// <summary>
    /// The family a document names by <paramref name="name"/> — a word cloud's <c>font:</c>, a run's face: the families it names, one or
    /// several separated by commas, each setting what those before it lack, that faces on this machine answer to (<see cref="SystemFaces"/>);
    /// the platform's own family where none does (<see cref="SystemFaces.Usual"/>), never a face Avalonia matched a like name to.
    /// </summary>
    public static FontFamily Family(string name) => Named.GetOrAdd(name, static named =>
    {
        var held = named.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(SystemFaces.Instance.Address)
            .OfType<string>()
            .ToList();

        return new FontFamily(held.Count == 0 ? SystemFaces.Instance.Usual : string.Join(", ", held));
    });
}
