using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// How wide a stretch of text is set, remembered. Measuring a word is shaping it, and a document that has not changed around a word is
/// measured again on every keystroke; this answers from what was measured before.
///
/// <para>
/// Only the width is kept, never the shaped text, so nothing here is ever drawn from and nothing drawn is shared. Asked with the stretch
/// itself rather than a copy of it, so a line broken into words makes no string for a word it has seen. Bounded: past <see cref="Most"/>
/// words it starts again, which costs one measuring of each word it meets.
/// </para>
/// </summary>
public static class TextWidths
{
    private const int Most = 1 << 16;

    private static readonly ConcurrentDictionary<(Typeface Face, double Size, LayoutFontFeatures Features), In> Faces = new();

    private static int _known;

    /// <summary>How wide <paramref name="text"/> is set in <paramref name="face"/> at <paramref name="size"/>, trailing space left off.</summary>
    public static double Of(string text, AvaloniaFace face, double size) => Set(face, size).Of(text).Width;

    /// <summary>
    /// What measures text set in <paramref name="face"/> at <paramref name="size"/>, shaped with <paramref name="features"/> of the font's own —
    /// found once for a run of words, not once a word.
    /// </summary>
    public static In Set(AvaloniaFace face, double size, LayoutFontFeatures features = LayoutFontFeatures.FontsOwn) =>
        Faces.GetOrAdd((face.Typeface, size, features), static (_, made) => new In(made.Face, made.Size, made.Features), (Face: face, Size: size, Features: features));

    /// <summary>The widths of one face at one size, shaped with the same features.</summary>
    public sealed class In
    {
        private readonly TextRunProperties _run;
        private readonly LineSetting _line;
        private readonly ConcurrentDictionary<string, (double Width, double Advance)> _widths = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, (double Width, double Advance)>.AlternateLookup<ReadOnlySpan<char>> _looking;

        internal In(AvaloniaFace face, double size, LayoutFontFeatures features)
        {
            _run = AvaloniaLine.Run(face, size, features);
            _line = new LineSetting(_run, TextAlignment.Left, TextWrapping.NoWrap);
            _looking = _widths.GetAlternateLookup<ReadOnlySpan<char>>();
        }

        /// <summary>
        /// How wide <paramref name="text"/> is set, trailing space left off — and how far along it moves whatever is set after it, which
        /// is that and the trailing space.
        /// </summary>
        public (double Width, double Advance) Of(ReadOnlySpan<char> text)
        {
            if (_looking.TryGetValue(text, out var width)) return width;

            if (Interlocked.Increment(ref _known) > Most)
            {
                Faces.Clear();
                Interlocked.Exchange(ref _known, 0);
            }

            var written = text.ToString();
            using (var line = TextFormatter.Current.FormatLine(new RunSource(written, FacedStretches.Of(written, [(0, _run)])), 0, double.PositiveInfinity, _line, null))
                width = line is null ? default : (line.Width, line.WidthIncludingTrailingWhitespace);

            _widths[written] = width;
            return width;
        }
    }
}
