using System.ComponentModel;
using Nexaflow.Features.Tabular.Detection;
using Nexaflow.Features.Tabular.Streaming;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Tabular.Models;

/// <summary>
/// A delimited file opened as a table: what its first and last lines said it is — its encoding, its shape, the comment lines above its data
/// and whether the last of them was its header — the layout made of it (its <see cref="DataShape"/>: the raw shape and the transforms
/// applied to it), and its rows: read whole when the file is small, which is what lets them be ordered, and a window at a time otherwise,
/// counted in the background.
/// </summary>
public sealed class TabularFile : IDisposable
{
    /// <summary>Below this many bytes the rows are read whole.</summary>
    public const long SmallFileThresholdBytes = 100_000;

    private readonly IVirtualFileSystem _vfs;

    private TabularFile(IVirtualFileSystem vfs, string path, FileSample sample, CsvShape detected, DataShape shape, bool headerFromComment)
    {
        _vfs              = vfs;
        Path              = path;
        Sample            = sample;
        DetectedShape     = detected;
        Shape             = shape;
        HeaderFromComment = headerFromComment;
    }

    public string Path { get; }

    /// <summary>The lines read from each end of the file, and what they said of its encoding, length and lines.</summary>
    public FileSample Sample { get; }

    /// <summary>The shape as detected — before a comment row was taken for its header.</summary>
    public CsvShape DetectedShape { get; }

    /// <summary>The layout the rows are read in: the raw shape and the transforms applied to it.</summary>
    public DataShape Shape { get; }

    /// <summary>Whether the header was a comment row above the data — the detector saw none among the data itself.</summary>
    public bool HeaderFromComment { get; }

    /// <summary>The rows, once <see cref="OpenRowsAsync"/> has opened them.</summary>
    public ITabularRowSource? Rows { get; private set; }

    /// <summary>Whether the file is small enough to be read whole.</summary>
    public bool IsSmall => Sample.FileLength < SmallFileThresholdBytes;

    public string EncodingName => Sample.Encoding.WebName.ToUpperInvariant();

    /// <summary>How many rows the file holds, reckoned from its length and the average length of its sampled lines.</summary>
    public int EstimatedRowCount =>
        (int)Math.Clamp(Sample.FileLength / Math.Max(Sample.AverageLineByteSize, 1), 1, int.MaxValue);

    /// <summary>The comment lines above the data that were skipped — not the one taken for the header.</summary>
    public IReadOnlyList<string> SkippedComments => [.. Sample.LeadingCommentLines.Take(Shape.LeadingCommentCount)];

    /// <summary>The shape in the detector's English, for the assistant.</summary>
    public string ShapeDescription => HeaderFromComment ? DetectedShape.Label + " (header from comment row)" : DetectedShape.Label;

    /// <summary>The field separator in English, for the assistant.</summary>
    public string SeparatorDescription => Shape.Separator switch
    {
        ','  => "comma",
        '\t' => "tab",
        ';'  => "semicolon",
        '|'  => "pipe",
        ' '  => "space",
        null => "unknown",
        var c => $"'{c}'",
    };

    /// <summary>The lines at each end of <paramref name="path"/>, read off the calling thread.</summary>
    public static Task<FileSample> SampleAsync(IVirtualFileSystem vfs, string path)
        => Task.Run(() => LineSamplingReader.ReadAsync(vfs, path));

    /// <summary>
    /// The file <paramref name="sample"/> was read from, as a table: its shape the one <paramref name="pick"/> chooses among those the
    /// detector found, and — where that shape has no header and a comment line above the data splits into exactly its fields — that
    /// comment taken for the header. The convention is the last comment before the data, so they are tried from the last up.
    /// </summary>
    public static async Task<TabularFile> OpenAsync(IVirtualFileSystem vfs, string path, FileSample sample,
                                                    Func<IReadOnlyList<CsvShape>, Task<CsvShape>> pick)
    {
        var detected = await pick(ShapeDetector.DetectAll(sample));
        var raw      = detected;
        var comments = sample.LeadingCommentLines.Count;
        string[]? header = null;
        var fromComment = false;

        if (raw.HasHeader && sample.HeadLines.Count > 0)
            header = SmallFileLoader.TokenizeRow(sample.HeadLines[0], raw);
        else if (!raw.HasHeader && raw.FieldCount > 1)
        {
            for (var i = sample.LeadingCommentLines.Count - 1; i >= 0; i--)
            {
                var tokens = SmallFileLoader.TokenizeRow(sample.LeadingCommentLines[i], raw);
                if (tokens.Length != raw.FieldCount) continue;

                // Only the comments strictly above it are skipped: the readers' header skip consumes the promoted one, and counting it
                // in both would eat the first data row.
                header      = tokens;
                comments    = i;
                fromComment = true;
                raw         = raw with { HasHeader = true };
                break;
            }
        }
        return new TabularFile(vfs, path, sample, detected, new DataShape(raw, header, comments), fromComment);
    }

    /// <summary>Opens the rows: read whole for a small file, a window at a time otherwise.</summary>
    public async Task OpenRowsAsync()
    {
        Rows = IsSmall
            ? await SmallFileLoader.LoadAsync(_vfs, Path, Sample.Encoding, Sample.BomByteCount, Shape)
            : new RowWindowReader(_vfs, Path, Sample.Encoding, Sample.BomByteCount, Shape);
    }

    /// <summary>
    /// Counts the rows of a file read a window at a time, saying how many so far as it goes; the reader takes the count once it is known.
    /// The file stays open while it counts, so a caller letting go of the file waits for this first.
    /// </summary>
    public async Task<int> CountRowsAsync(Action<int> progress, CancellationToken ct)
    {
        var rows = await RowCounter.CountAsync(_vfs, Path, Sample.BomByteCount, Shape.RawShape, progress, ct,
                                               leadingCommentLines: Shape.LeadingCommentCount, encoding: Sample.Encoding);
        (Rows as RowWindowReader)?.SetKnownRowCount(rows);
        return rows;
    }

    /// <summary>
    /// Orders a small file's rows by the column at <paramref name="column"/>, read as <paramref name="type"/>, one way or the other — or,
    /// with no direction, puts them back in file order. Only a file read whole can be ordered; false for any other.
    /// </summary>
    public bool Order(int column, ListSortDirection? direction, CsvDataType type)
    {
        if (Rows is not SmallFileLoader small) return false;
        if (direction is not { } way)
        {
            small.RestoreFileOrder();
            return true;
        }
        var sign = way == ListSortDirection.Ascending ? 1 : -1;
        small.SortByHydratedColumn(column, (a, b) => sign * TypedCellOrder.Compare(a, b, type));
        return true;
    }

    public void Dispose() => Rows?.Dispose();
}
