using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// What both libraries cost doing the same work — what the <c>bench</c> verb measures: every sample laid and painted by each side a number of
/// times after one run to warm it (its faces read, its caches filled), the median of each kept, per sample and in totals for each set and for
/// the whole corpus. Written as one JSON file a run, beside the runs before it, for the Markdown Layout Bench page to read.
/// </summary>
internal static class Bench
{
    private static readonly JsonSerializerOptions Written = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    /// <summary>The configuration the comparison was built in: Debug checks every pipeline stage's output, which no user pays for.</summary>
    private const string Configuration =
#if DEBUG
        "Debug";
#else
        "Release";
#endif

    /// <summary>Times every one of <paramref name="samples"/> on both sides and writes the run to <paramref name="folder"/>; the file written.</summary>
    public static async Task<string> RunAsync(WpfSide wpf, AvaloniaSide avalonia, IReadOnlyList<Sample> samples, int repeats, string folder,
                                              string? label, string? commit)
    {
        var rows = new List<BenchedSample>(samples.Count);

        foreach (var (sample, index) in samples.Select((sample, index) => (sample, index)))
        {
            Console.Write($"[{index + 1}/{samples.Count}] {sample.Set}/{sample.Name} … ");

            var row = new BenchedSample(sample.Set, sample.Name, await Timed(wpf, sample, repeats), await Timed(avalonia, sample, repeats));
            rows.Add(row);

            Console.WriteLine(row.Wpf.Failure ?? row.Avalonia.Failure ??
                              $"WPF lay {row.Wpf.Lay:0.##} paint {row.Wpf.Paint:0.##} ms · Avalonia lay {row.Avalonia.Lay:0.##} paint {row.Avalonia.Paint:0.##} ms");
        }

        var run = new BenchRun(DateTimeOffset.Now, label ?? string.Empty, commit ?? string.Empty, Configuration, repeats, rows, Totals(rows),
                               [.. rows.GroupBy(row => row.Set).Select(set => new BenchedSet(set.Key, Totals(set)))]);

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"text-parity-bench-{run.When:yyyyMMdd-HHmmss}.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(run, Written));

        return path;
    }

    /// <summary>One side's median laying and painting of <paramref name="sample"/>, after a run to warm it — or why it could not.</summary>
    private static async Task<BenchedSide> Timed(Side side, Sample sample, int repeats)
    {
        if ((await side.RenderAsync(sample)).Failure is { } failed) return new BenchedSide(0, 0, failed);

        var (lays, paints) = (new double[repeats], new double[repeats]);
        for (var at = 0; at < repeats; at++)
        {
            var rendering = await side.RenderAsync(sample);
            (lays[at], paints[at]) = (rendering.LayMs, rendering.PaintMs);
        }

        return new BenchedSide(Median(lays), Median(paints), null);
    }

    /// <summary>What both sides took over <paramref name="rows"/>, counting only the samples both laid and painted.</summary>
    private static BenchedTotals Totals(IEnumerable<BenchedSample> rows)
    {
        var both = rows.Where(row => row.Wpf.Failure is null && row.Avalonia.Failure is null).ToList();

        return new BenchedTotals(both.Sum(row => row.Wpf.Lay), both.Sum(row => row.Wpf.Paint), both.Sum(row => row.Avalonia.Lay),
                                 both.Sum(row => row.Avalonia.Paint), both.Count);
    }

    private static double Median(double[] timings)
    {
        var sorted = timings.Order().ToArray();
        var middle = sorted.Length / 2;

        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}

/// <summary>One run of the bench: when, what it was, what was built, and every sample's timings with their totals.</summary>
internal sealed record BenchRun(DateTimeOffset When, string Label, string Commit, string Configuration, int Repeats, IReadOnlyList<BenchedSample> Samples,
                                BenchedTotals Totals, IReadOnlyList<BenchedSet> Sets);

/// <summary>One sample, as each side laid and painted it.</summary>
internal sealed record BenchedSample(string Set, string Name, BenchedSide Wpf, BenchedSide Avalonia);

/// <summary>One side's median milliseconds laying and painting a sample — or why it could not.</summary>
internal sealed record BenchedSide(double Lay, double Paint, string? Failure);

/// <summary>Both sides' milliseconds over a number of samples.</summary>
internal sealed record BenchedTotals(double WpfLay, double WpfPaint, double AvaloniaLay, double AvaloniaPaint, int Samples);

/// <summary>One set of samples' totals.</summary>
internal sealed record BenchedSet(string Set, BenchedTotals Totals);
