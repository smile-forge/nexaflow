using System.Globalization;
using Nexaflow.Localization;

namespace Nexaflow.FilePane;

/// <summary>
/// Files named alike — IMG_0001.jpg to IMG_0400.jpg, log.1 to log.30 — shown as one row where an arrangement gathered them
/// (<see cref="FilePaneStacks.Gather"/>), its files opened beneath it and shut again
/// (<see cref="FilePaneListing.ToggleStack"/>). It reads as its files do: their type, their size together, the newest change.
/// Chosen, it stands for its files (<see cref="FilePaneListing.EntriesOf"/>), so copying, deleting or zipping it does each.
/// </summary>
public sealed class FilePaneStack : FilePaneItem
{
    private FilePaneStack(string key, IReadOnlyList<FilePaneItem> members)
    {
        Key     = key;
        Members = members;
    }

    /// <summary>A stack of <paramref name="members"/>, in the order shown beneath it — at least two.</summary>
    public static FilePaneStack Of(string key, IReadOnlyList<FilePaneItem> members)
    {
        var oldest = members.Min(member => member.Modified);
        var newest = members.Max(member => member.Modified);
        return new FilePaneStack(key, members)
        {
            Path     = members[0].Path,
            Name     = Str.Format("FilePane.Stack.Name", members[0].Name, members[^1].Name),
            TypeName = Str.Format("FilePane.Stack.Type", members.Count, members[0].TypeLabel),
            Size     = members.Sum(member => member.Size),
            Modified = newest,
            Mark     = new FilePaneMark(Str.Format("FilePane.Stack.Count", members.Count),
                                        Str.Format("FilePane.Stack.Tip", members.Count, Day(oldest), Day(newest)), FilePaneTone.Muted),
        };
    }

    private static string Day(DateTime at) => at.ToString("d MMM yyyy", CultureInfo.CurrentCulture);

    /// <summary>What the stack is known by from one reading of the place to the next: its group and the shape of its names.</summary>
    public string Key { get; }

    /// <summary>Its files, in the order shown beneath it.</summary>
    public IReadOnlyList<FilePaneItem> Members { get; internal set; }

    public override bool IsStack => true;
}

/// <summary>
/// Finds files named alike and gathers each run into a <see cref="FilePaneStack"/>. Alike is the same name with every run of
/// digits standing for any number — IMG_0001.jpg and IMG_0400.jpg are both img_#.jpg — so a camera's photos, numbered logs,
/// a scanner's pages and dated screenshots gather, and names with no digit never do.
/// </summary>
public static class FilePaneStacks
{
    /// <summary>The fewest files named alike that gather: fewer read as easily one by one.</summary>
    public const int Least = 5;

    /// <summary>
    /// <paramref name="rows"/> with each run of at least <paramref name="least"/> files named alike made one stack, standing where
    /// the first of them stood, its files in the order their numbers run. Folders and places never gather.
    /// </summary>
    public static IReadOnlyList<FilePaneItem> Gather(IReadOnlyList<FilePaneItem> rows, string groupKey, int least = Least)
    {
        var shapes = new Dictionary<FilePaneItem, string>(ReferenceEqualityComparer.Instance);
        var alike  = new Dictionary<string, List<FilePaneItem>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.IsFolder || row.Place is not null || row is FilePaneStack || ShapeOf(row.Name) is not { } shape) continue;
            shapes[row] = shape;
            if (!alike.TryGetValue(shape, out var run)) alike[shape] = run = [];
            run.Add(row);
        }

        var stacks = new Dictionary<string, FilePaneStack>(StringComparer.Ordinal);
        foreach (var (shape, run) in alike)
        {
            if (run.Count < least) continue;
            run.Sort((x, y) => CompareNatural(x.Name, y.Name));
            stacks[shape] = FilePaneStack.Of(groupKey + "/" + shape, run);
        }
        if (stacks.Count == 0) return rows;

        var gathered = new List<FilePaneItem>(rows.Count);
        var placed   = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (shapes.TryGetValue(row, out var shape) && stacks.TryGetValue(shape, out var stack))
            {
                if (placed.Add(shape)) gathered.Add(stack);
                continue;
            }
            gathered.Add(row);
        }
        return gathered;
    }

    /// <summary>A name with each run of digits as one '#', in lower case — "IMG_0001.jpg" is "img_#.jpg" — or null where it has no digit.</summary>
    public static string? ShapeOf(string name)
    {
        var shape  = new System.Text.StringBuilder(name.Length);
        var digits = false;
        var inRun  = false;
        foreach (var c in name)
        {
            if (char.IsAsciiDigit(c))
            {
                if (!inRun) shape.Append('#');
                inRun = digits = true;
                continue;
            }
            shape.Append(char.ToLowerInvariant(c));
            inRun = false;
        }
        return digits ? shape.ToString() : null;
    }

    /// <summary>Names in the order their numbers run — page2 before page10 — and otherwise as letters, case aside.</summary>
    public static int CompareNatural(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var fromA = i;
                var fromB = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var x = a.AsSpan(fromA, i - fromA).TrimStart('0');
                var y = b.AsSpan(fromB, j - fromB).TrimStart('0');
                if (x.Length != y.Length) return x.Length.CompareTo(y.Length);
                var byDigits = x.SequenceCompareTo(y);
                if (byDigits != 0) return byDigits;
                continue;
            }
            var byLetter = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
            if (byLetter != 0) return byLetter;
            i++;
            j++;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}
