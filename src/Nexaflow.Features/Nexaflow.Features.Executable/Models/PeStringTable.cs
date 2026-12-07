using System.Collections.Generic;
using System.Threading;
using Nexaflow.Features.Common;
using Nexaflow.IO.Pe;
using Nexaflow.Localization;

namespace Nexaflow.Features.Executable.Models;

/// <summary>
/// The readable runs of text in a binary, a row each: the text, where in the file it sits, and how it is encoded and in which section.
/// Swept and built off the UI thread in one go — a hundred thousand rows is seconds of work, which handing over would freeze the window
/// for just as surely as the sweep.
/// </summary>
internal sealed class PeStringTable
{
    /// <summary>Ceiling on rows. Beyond this the table stops being readable long before it stops being buildable.</summary>
    public const int MaxRows = 100_000;

    /// <summary>
    /// Longest run shown in a row. A packed installer yields runs tens of thousands of characters long, and laying one of those out
    /// builds an enormous line nobody can read; well past anything readable at a glance, and far short of that. The whole run is
    /// kept for Copy.
    /// </summary>
    public const int MaxDisplayedCharacters = 400;

    private PeStringTable(IReadOnlyList<InspectorRow> rows, int minimum, int ascii, int utf16)
    {
        Rows    = rows;
        Minimum = minimum;
        Ascii   = ascii;
        Utf16   = utf16;
    }

    /// <summary>No rows — before a sweep, and while one is being redone.</summary>
    public static PeStringTable Empty { get; } = new([], 0, 0, 0);

    public IReadOnlyList<InspectorRow> Rows { get; }

    /// <summary>The fewest characters a run had to have to be kept.</summary>
    public int Minimum { get; }

    public int Ascii { get; }
    public int Utf16 { get; }

    /// <summary>How many runs, of what encodings, at what minimum length — and whether the ceiling cut the sweep short.</summary>
    public string Summary =>
        Rows.Count >= MaxRows
            ? Str.Format("Executable.Strings.SummaryCappedFormat", Rows.Count, Minimum, Ascii, Utf16)
            : Str.Format("Executable.Strings.SummaryFormat", Rows.Count, Minimum, Ascii, Utf16);

    /// <summary>Sweeps <paramref name="image"/> for runs of at least <paramref name="minimum"/> characters. Long-running: call it off the UI thread.</summary>
    public static PeStringTable Extract(PeImage image, string filePath, int minimum, CancellationToken ct)
    {
        var rows = new List<InspectorRow>();
        int ascii = 0, utf16 = 0;

        foreach (var hit in PeStrings.Extract(image, minimum, MaxRows, ct))
        {
            if (hit.Encoding == PeStringEncoding.Ascii) ascii++; else utf16++;

            bool   shortened = hit.Value.Length > MaxDisplayedCharacters;
            string shown     = shortened ? hit.Value[..MaxDisplayedCharacters] + "…" : hit.Value;

            rows.Add(new InspectorRow(
                shown,
                $"0x{hit.Offset:X8}",
                $"{hit.Encoding}{(hit.Section is { } s ? $"  {s}" : "")}" +
                (shortened ? "  " + Str.Format("Executable.Strings.CharsFormat", hit.Value.Length) : ""),
                new FileByteRange(filePath, hit.Offset,
                                  hit.Value.Length * (hit.Encoding == PeStringEncoding.Utf16 ? 2 : 1),
                                  "String"))
            {
                FullText = shortened ? hit.Value : null,
                Position = hit.Offset,
            });
        }

        return new PeStringTable(rows, minimum, ascii, utf16);
    }
}
