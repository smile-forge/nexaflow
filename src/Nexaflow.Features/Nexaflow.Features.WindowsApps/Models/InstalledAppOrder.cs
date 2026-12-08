namespace Nexaflow.Features.WindowsApps.Models;

/// <summary>
/// How the installed-apps list orders by a column, named by the column's sort key. Names, publishers and sources compare as
/// words in the reader's culture, ignoring case; versions part by part, so 10.0 follows 9.2; dates and sizes as what they
/// are. An app that did not report the value comes after every app that did, whichever way the column runs, so the blanks
/// never crowd the top; ties fall back to the name, so one order is always the same order.
/// </summary>
public static class InstalledAppOrder
{
    public const string Name        = "Name";
    public const string Publisher   = "Publisher";
    public const string Version     = "Version";
    public const string InstallDate = "InstallDate";
    public const string Size        = "SizeBytes";
    public const string Source      = "Source";

    /// <summary>Orders by the column <paramref name="key"/> names; an unknown key orders by name.</summary>
    public static IComparer<InstalledApp> By(string key, bool ascending) => new Order(key, ascending ? 1 : -1);

    private sealed class Order(string key, int way) : IComparer<InstalledApp>
    {
        public int Compare(InstalledApp? x, InstalledApp? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return 1;
            if (y is null) return -1;

            var order = key switch
            {
                Publisher   => Known(x.Publisher, y.Publisher, Words),
                Version     => Known(x.Version, y.Version, Versions),
                InstallDate => Known(x.InstallDate, y.InstallDate),
                Size        => Known(Reported(x.SizeBytes), Reported(y.SizeBytes)),
                Source      => Words(InstalledAppText.Source(x), InstalledAppText.Source(y)) * way,
                _           => Words(x.Name, y.Name) * way,
            };
            return order != 0 ? order : Words(x.Name, y.Name);
        }

        private int Known(string? a, string? b, Comparison<string> compare)
        {
            var aBlank = string.IsNullOrWhiteSpace(a);
            var bBlank = string.IsNullOrWhiteSpace(b);
            if (aBlank || bBlank) return aBlank == bBlank ? 0 : aBlank ? 1 : -1;
            return compare(a!, b!) * way;
        }

        private int Known<T>(T? a, T? b) where T : struct, IComparable<T>
        {
            if (a is null || b is null) return (a is null) == (b is null) ? 0 : a is null ? 1 : -1;
            return a.Value.CompareTo(b.Value) * way;
        }

        /// <summary>A size of nothing is a size nobody reported: the list shows it as a dash.</summary>
        private static long? Reported(long? bytes) => bytes is > 0 ? bytes : null;

        private static int Words(string a, string b) => string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);

        /// <summary>Part by part, numerically where both parts are numbers: 1.10 after 1.9, and 2 before 2.1.</summary>
        private static int Versions(string a, string b)
        {
            var left  = a.Split(VersionSeparators, StringSplitOptions.RemoveEmptyEntries);
            var right = b.Split(VersionSeparators, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
            {
                var part = long.TryParse(left[i], out var l) && long.TryParse(right[i], out var r)
                    ? l.CompareTo(r)
                    : string.Compare(left[i], right[i], StringComparison.OrdinalIgnoreCase);
                if (part != 0) return part;
            }
            return left.Length.CompareTo(right.Length);
        }

        private static readonly char[] VersionSeparators = ['.', '-', '+', ' ', '_'];
    }
}
