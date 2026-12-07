namespace Nexaflow.Features.Json.Models;

/// <summary>
/// Where a windowed file's top-level items start on disk: a sparse map from an item's depth-1 index to the byte it starts at, filled as
/// batches are read, and the offsets a read has already failed at, so a batch that cannot be parsed is not asked for again.
/// <para>
/// A window loads forward and backward from any item by seeking to the nearest offset it knows at or before that item — parsing starts
/// there, so the batch it reads begins at that known index, not the one asked for. Where nothing is known yet the offset is estimated
/// from the average item's size.
/// </para>
/// </summary>
internal sealed class JsonOffsetIndex
{
    private readonly SortedList<int, long> _known = [];
    private readonly HashSet<long> _failed = [];

    /// <summary>The bytes an average top-level item takes, from the file's ends — what an index nothing is known about is estimated by.</summary>
    public long AverageItemBytes { get; set; } = 512;

    /// <summary>Whether any offset is known yet.</summary>
    public bool IsEmpty => _known.Count == 0;

    /// <summary>Forgets every offset and every failure, for a file read again from the start.</summary>
    public void Clear()
    {
        _known.Clear();
        _failed.Clear();
        AverageItemBytes = 512;
    }

    /// <summary>Item <paramref name="index"/> starts at <paramref name="offset"/>.</summary>
    public void Record(int index, long offset) => _known[index] = offset;

    /// <summary>Where item <paramref name="index"/> starts, where that is known; otherwise <paramref name="unknown"/>.</summary>
    public long OffsetOf(int index, long unknown) => _known.GetValueOrDefault(index, unknown);

    /// <summary>
    /// The nearest known item at or before <paramref name="requested"/>, and where it starts — the place a read for that item seeks to.
    /// With nothing known that early, the first item and a linear estimate of where <paramref name="requested"/> lies.
    /// </summary>
    public (int Index, long Offset) Nearest(int requested)
    {
        for (var i = _known.Count - 1; i >= 0; i--)
            if (_known.Keys[i] <= requested)
                return (_known.Keys[i], _known.Values[i]);
        return (0, requested * AverageItemBytes);
    }

    /// <summary>Whether a read at <paramref name="offset"/> has already failed.</summary>
    public bool HasFailed(long offset) => _failed.Contains(offset);

    /// <summary>A read at <paramref name="offset"/> failed: it is not tried again for this file.</summary>
    public void MarkFailed(long offset) => _failed.Add(offset);
}
