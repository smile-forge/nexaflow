using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// <c>report [--out folder] [--only part-of-a-name]</c> compares every sample and writes a page saying where the two sides part;
/// <c>view --only part-of-a-name</c> shows the first sample it names live on both sides; <c>bench [--out folder] [--label what]
/// [--commit id] [--repeats n] [--only …]</c> times them; <c>trees</c> and <c>probe</c> read where two layouts part.
/// </summary>
internal static class Program
{
    [STAThread]
    public static async Task<int> Main(string[] args)
    {
        var verb = args.FirstOrDefault() ?? "report";
        var only = Option(args, "--only");

        Str.Source = new EnglishStrings(EnglishStringTable.Load());

        using var wpf = new WpfSide();
        using var avalonia = new AvaloniaSide();

        switch (verb)
        {
            case "report":
                return await Report(wpf, avalonia, Option(args, "--out") ?? Kept("text-parity"), only);

            case "probe":
                await Probe.Run(wpf, avalonia, Option(args, "--text") ?? "", Option(args, "--family") ?? "Segoe UI",
                                double.TryParse(Option(args, "--size"), out var size) ? size : 13,
                                double.TryParse(Option(args, "--room"), out var room) ? room : double.PositiveInfinity,
                                Enum.TryParse<Nexaflow.Markdown.Layout.LayoutAlign>(Option(args, "--align"), true, out var align) ? align : Nexaflow.Markdown.Layout.LayoutAlign.Left,
                                int.TryParse(Option(args, "--weight"), out var weight) ? weight : 400, Option(args, "--font"));
                return 0;

            case "view":
                if (Corpus.All(only).FirstOrDefault() is not { } shown)
                {
                    Console.Error.WriteLine($"no sample's name holds '{only}'");
                    return 2;
                }

                return await View.Run(wpf, avalonia, shown);

            case "bench":
                Console.WriteLine(await Bench.RunAsync(wpf, avalonia, Corpus.All(only), int.TryParse(Option(args, "--repeats"), out var repeats) ? Math.Max(1, repeats) : 5,
                                                       Option(args, "--out") ?? Kept("text-parity-bench"),
                                                       Option(args, "--label"), Option(args, "--commit")));
                return 0;

            case "trees":
                return await Trees(wpf, avalonia, only, double.TryParse(Option(args, "--past"), out var past) ? past : 0.5, args.Contains("--in-order"));

            default:
                Console.Error.WriteLine($"unknown verb '{verb}': report, view, bench, trees or probe");
                return 2;
        }
    }

    /// <summary>
    /// Where what a verb writes is kept unless it is told otherwise: beside the app's other measurements, under the local application data,
    /// so a report or a run stays to be read and compared after the tool has gone.
    /// </summary>
    private static string Kept(string folder) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nexaflow", folder);

    private static async Task<int> Report(WpfSide wpf, AvaloniaSide avalonia, string folder, string? only)
    {
        var samples = Corpus.All(only);
        var compared = new List<Compared>(samples.Count);
        var differences = new Dictionary<Compared, byte[]>();

        foreach (var (sample, index) in samples.Select((sample, index) => (sample, index)))
        {
            Console.Write($"[{index + 1}/{samples.Count}] {sample.Set}/{sample.Name} … ");

            var (left, right) = (await wpf.RenderAsync(sample), await avalonia.RenderAsync(sample));
            LayoutAgreement? layout = left.Snapshot is { } a && right.Snapshot is { } b ? LaidSnapshot.Compare(a, b) : null;

            PixelAgreement? pixels = null;
            byte[]? difference = null;
            if (left.Failure is null && right.Failure is null) (pixels, difference) = PixelComparison.Compare(left, right);

            var row = new Compared(sample, left, right, layout, pixels, Folder(sample, index));
            compared.Add(row);
            if (difference is not null) differences[row] = difference;

            Console.WriteLine(left.Failure ?? right.Failure ?? $"tree {(layout?.Same == true ? "same" : "parts")}, furthest {layout?.Furthest:0.##} px, {pixels?.Seen * 100:0.##}% pixels apart");
        }

        var page = await ParityReport.WriteAsync(folder, compared, wpf, avalonia, row => differences.GetValueOrDefault(row));
        Console.WriteLine(page);

        return 0;
    }

    /// <summary>Prints, for each sample, the pairs of matching edges in the two laid trees that stand furthest apart.</summary>
    private static async Task<int> Trees(WpfSide wpf, AvaloniaSide avalonia, string? only, double past, bool inOrder)
    {
        foreach (var sample in Corpus.All(only))
        {
            var (left, right) = (await wpf.RenderAsync(sample), await avalonia.RenderAsync(sample));
            Console.WriteLine($"== {sample.Set}/{sample.Name}  WPF {left.Snapshot?.Width:0.###}×{left.Snapshot?.Height:0.###}  Avalonia {right.Snapshot?.Width:0.###}×{right.Snapshot?.Height:0.###}");
            if (left.Snapshot is not { } a || right.Snapshot is not { } b)
            {
                Console.WriteLine($"   {left.Failure ?? right.Failure}");
                continue;
            }

            foreach (var line in TreeDifferences.Of(a, b, past, 25, inOrder)) Console.WriteLine("   " + line);
        }

        return 0;
    }

    private static string Folder(Sample sample, int index) =>
        $"{index:000}-{string.Concat(($"{sample.Set}-{sample.Name}").Select(c => char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '_'))}";

    private static string? Option(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    private sealed class EnglishStrings(IReadOnlyDictionary<string, string> strings) : ILocalizedStringSource
    {
        public string? Find(string key) => strings.GetValueOrDefault(key);
    }
}
