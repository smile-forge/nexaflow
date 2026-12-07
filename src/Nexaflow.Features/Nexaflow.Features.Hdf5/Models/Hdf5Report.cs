using System.Globalization;
using System.Text;
using Nexaflow.IO.Hdf5;

namespace Nexaflow.Features.Hdf5.Models;

/// <summary>
/// The words the assistant reads about an HDF5 file, in English for the model whatever the user's language: an object on a line, an
/// object's details, a read block line by line; and the selection a tool's <c>start</c> and <c>count</c> ask for, checked against the
/// dataset before anything is read.
/// </summary>
internal static class Hdf5Report
{
    /// <summary>Most elements one read for the assistant returns.</summary>
    public const ulong ReadLimit = 2000;

    /// <summary>An object as one line: its name and kind, and for a dataset its type and shape.</summary>
    public static string OneLine(Hdf5Object o) => o switch
    {
        { Dataset: { } d } => $"{o.Name} — dataset {d.Type.DisplayName}, shape {Shape(d.Space)}",
        { Problem: { } p } => $"{o.Name} — {o.Kind}: {p}",
        _                  => $"{o.Name} — {o.Kind}",
    };

    public static string Shape(Hdf5Dataspace space) => space.Kind switch
    {
        Hdf5SpaceKind.Scalar => "scalar",
        Hdf5SpaceKind.Null   => "null (no elements)",
        _                    => Hdf5Dataspace.FormatDims(space.Shape.Select(d => (ulong?)d)),
    };

    /// <summary>What the details drawer says of an object: path, kind, and for a dataset its type, shape and storage.</summary>
    public static void AppendObject(StringBuilder sb, Hdf5Object o)
    {
        sb.AppendLine($"  Path: {o.Path}");
        sb.AppendLine($"  Kind: {o.Kind}");
        if (o.Dataset is { } d)
        {
            sb.AppendLine($"  Type: {d.Type.DisplayName} ({d.Type.Size} bytes per element)");
            sb.AppendLine($"  Shape: {Shape(d.Space)}");
            if (d.Space.Kind == Hdf5SpaceKind.Simple) sb.AppendLine($"  Max shape: {Hdf5Dataspace.FormatDims(d.Space.MaxShape)}");
            sb.AppendLine($"  Elements: {d.Space.ElementCount}");
            sb.AppendLine($"  Layout: {d.Layout}");
            if (d.ChunkShape.Count > 0) sb.AppendLine($"  Chunk shape: {Hdf5Dataspace.FormatDims(d.ChunkShape.Select(c => (ulong?)c))}");
            sb.AppendLine($"  Fill value: {d.FillValue ?? "not defined"}");
        }
        if (o.Problem is { } p) sb.AppendLine($"  Problem: {p}");
    }

    /// <summary>
    /// The selection <paramref name="start"/> and <paramref name="count"/> ask for — comma-separated, one number per dimension — or, with
    /// neither, the first elements in C order up to <see cref="ReadLimit"/>. False, with why, when they do not fit the dataspace.
    /// </summary>
    public static bool TrySelection(Hdf5Dataspace space, string? start, string? count, out Hdf5Selection selection, out string why)
    {
        why = string.Empty;
        selection = Hdf5Selection.Scalar;
        if (space.Kind != Hdf5SpaceKind.Simple) return true;
        if (start is null && count is null)
        {
            selection = Hdf5Selection.Walk(space.Shape, ReadLimit).FirstOrDefault() ?? Hdf5Selection.All(space);
            return true;
        }
        if (!TryParseIndices(start ?? string.Join(',', space.Shape.Select(_ => 0)), out var s)
            || !TryParseIndices(count ?? string.Join(',', s.Select((_, d) => space.Shape[d] - s[d])), out var c)
            || s.Count != space.Rank || c.Count != space.Rank)
        {
            why = $"'start' and 'count' need {space.Rank} comma-separated numbers each.";
            return false;
        }
        selection = new Hdf5Selection(s, c);
        try { selection.Validate(space); }
        catch (ArgumentException ex) { why = ex.Message; return false; }
        return true;
    }

    /// <summary>Comma-separated whole numbers, one per dimension.</summary>
    public static bool TryParseIndices(string text, out IReadOnlyList<ulong> values)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var parsed = new ulong[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!ulong.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed[i])) { values = []; return false; }
        values = parsed;
        return true;
    }

    /// <summary>A read block, one line per run of the last dimension, each prefixed with the index of its first element.</summary>
    public static string FormatBlock(Hdf5Block block, Hdf5Selection selection)
    {
        var sb = new StringBuilder();
        if (selection.Rank == 0) return block.Count == 0 ? "(no elements)" : block.Format(0);
        long run = (long)selection.Count[^1];
        var index = selection.Start.ToArray();
        for (long e = 0; e < block.Count; e += run)
        {
            sb.Append('[').Append(string.Join(", ", index)).Append("]: ");
            for (long i = 0; i < run; i++) sb.Append(i == 0 ? string.Empty : ", ").Append(block.Format(e + i));
            sb.AppendLine();
            for (int d = selection.Rank - 2; d >= 0; d--)
            {
                if (++index[d] < selection.Start[d] + selection.Count[d]) break;
                index[d] = selection.Start[d];
            }
        }
        return sb.ToString();
    }
}
