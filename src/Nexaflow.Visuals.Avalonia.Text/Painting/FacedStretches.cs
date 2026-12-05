using System.Globalization;
using System.Text;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// The stretches a run of words is set in, with every character its face lacks split off into the face <see cref="FaceFallback"/> sets it in
/// — what <see cref="RunSource"/> hands Avalonia, so its type engine never chooses a face itself. A character is taken whole, with the
/// marks and joiners that make it one (a grapheme cluster), in the face its first character is set in; a control or formatting character
/// stays in the face of what it stands among.
/// </summary>
internal sealed class FacedStretches
{
    private FacedStretches(IReadOnlyList<(int Start, TextRunProperties Setting)> all) => All = all;

    /// <summary>Where each face starts, in order, the first at the start of the run.</summary>
    public IReadOnlyList<(int Start, TextRunProperties Setting)> All { get; }

    /// <summary><paramref name="text"/>'s stretches as <paramref name="asked"/> sets them, each character a face lacks in the face it falls back to.</summary>
    public static FacedStretches Of(string text, IReadOnlyList<(int Start, TextRunProperties Setting)> asked)
    {
        var faced = new List<(int Start, TextRunProperties Setting)>(asked.Count);

        for (var stretch = 0; stretch < asked.Count; stretch++)
        {
            var (start, setting) = asked[stretch];
            var end = stretch + 1 < asked.Count ? Math.Min(text.Length, asked[stretch + 1].Start) : text.Length;
            var fallback = FaceFallback.Of(setting.Typeface);
            var (from, face) = (start, setting.Typeface);

            for (var at = start; at < end;)
            {
                var length = Math.Max(1, StringInfo.GetNextTextElementLength(text.AsSpan(at, end - at)));

                if (Rune.DecodeFromUtf16(text.AsSpan(at, end - at), out var rune, out _) == System.Buffers.OperationStatus.Done && Shown(rune)
                    && fallback.For(rune.Value, setting.CultureInfo ?? CultureInfo.CurrentCulture) is var wanted && !wanted.Equals(face))
                {
                    if (at > from) faced.Add((from, In(setting, face)));
                    (from, face) = (at, wanted);
                }

                at += length;
            }

            faced.Add((from, In(setting, face)));
        }

        return new FacedStretches(faced);
    }

    /// <summary>Whether a character is drawn as a glyph, rather than being a control, a format character or a separator of lines.</summary>
    private static bool Shown(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                                              or UnicodeCategory.ParagraphSeparator);

    /// <summary><paramref name="setting"/> in <paramref name="face"/> — itself, where that is its own face.</summary>
    private static TextRunProperties In(TextRunProperties setting, Typeface face) =>
        face.Equals(setting.Typeface)
            ? setting
            : new GenericTextRunProperties(face, setting.FontRenderingEmSize, setting.TextDecorations, setting.ForegroundBrush, setting.BackgroundBrush,
                                           setting.BaselineAlignment, setting.CultureInfo, setting.FontFeatures);
}
