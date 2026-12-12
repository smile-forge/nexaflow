using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Nexaflow.Tests.Features.Writing;

/// <summary>
/// What a release holds a corpus sweep to (<see cref="CorpusFidelity"/>), read from two files kept beside the sweep: the bar — each measure over
/// the corpus with the target a release reaches and the baseline it may never fall below again, and the gates every document passes — and the
/// ledger of documents let through a gate, each with why. A baseline only ever rises and the ledger only ever shrinks: a sweep fails where a
/// measure falls below its baseline, where a document fails a gate the ledger does not name it under, and where one the ledger names passes.
/// <para>
/// The bar, a line each, <c>#</c> starting a comment:
/// <list type="bullet">
/// <item><c>measure &lt;name&gt; &lt;target&gt; &lt;baseline&gt;</c> — <c>recall-median</c>, <c>recall-p25</c>, <c>precision-median</c>,
/// <c>precision-p25</c>, <c>similarity-median</c>, <c>similarity-p25</c>, <c>words-drawn</c> (the share of documents passing the words
/// gate) and <c>lay-p90-ms</c>, where lower is better;</item>
/// <item><c>each words &lt;least&gt;</c> — every document draws at least that share of the reference's first-page words somewhere in it;</item>
/// <item><c>each similarity &lt;tag-prefix&gt; &lt;least&gt;</c> — every document carrying a tag so prefixed has a first page at least that alike.</item>
/// </list>
/// Every document is read, laid and drawn — the gate <c>laid</c>. The ledger is a line each, <c>&lt;id&gt; &lt;gate&gt; &lt;why&gt;</c>.
/// </para>
/// </summary>
internal sealed class CorpusBar
{
    /// <summary>A measure over the corpus: the target a release reaches, and the baseline no sweep may fall below.</summary>
    public sealed record Measure(string Name, double Target, double Baseline)
    {
        /// <summary>Whether less is better — a time.</summary>
        public bool Lower => Name.EndsWith("-ms", StringComparison.Ordinal);

        /// <summary>Whether <paramref name="value"/> is at least as good as <paramref name="than"/>, a hair either way taken as the same.</summary>
        public bool AsGood(double value, double than) => Lower ? value <= than + 0.0005 : value >= than - 0.0005;
    }

    /// <summary>The gate every document is read, laid and drawn by.</summary>
    public const string Laid = "laid";

    /// <summary>The gate every document draws the reference's first-page words by.</summary>
    public const string Words = "words";

    /// <summary>The gate a document carrying a tag the bar names looks like the reference's first page by.</summary>
    public const string Similarity = "similarity";

    private CorpusBar(IReadOnlyList<Measure> measures, double? least, IReadOnlyList<(string Prefix, double Least)> looks,
                      IReadOnlyDictionary<(string Id, string Gate), string> ledger)
    {
        this.Measures = measures;
        this.LeastWords = least;
        this.Looks = looks;
        this.Ledger = ledger;
    }

    public IReadOnlyList<Measure> Measures { get; }

    /// <summary>The share of the reference's first-page words every document draws somewhere, or null where the bar sets none.</summary>
    public double? LeastWords { get; }

    /// <summary>How alike every document carrying a tag with each prefix looks on its first page.</summary>
    public IReadOnlyList<(string Prefix, double Least)> Looks { get; }

    /// <summary>The documents let through a gate, by id and gate, with why.</summary>
    public IReadOnlyDictionary<(string Id, string Gate), string> Ledger { get; }

    /// <summary>The bar written in <paramref name="bar"/>, with the ledger in <paramref name="ledger"/> — none where that file is not there.</summary>
    public static CorpusBar Read(string bar, string ledger)
    {
        var measures = new List<Measure>();
        double? least = null;
        var looks = new List<(string, double)>();

        foreach (var words in Lines(bar))
        {
            switch (words)
            {
                case ["measure", var name, var target, var baseline]:
                    measures.Add(new Measure(name, Number(target), Number(baseline)));
                    break;

                case ["each", Words, var share]:
                    least = Number(share);
                    break;

                case ["each", Similarity, var prefix, var alike]:
                    looks.Add((prefix, Number(alike)));
                    break;

                default:
                    throw new InvalidDataException($"{bar}: a line the bar does not read: {string.Join(' ', words)}");
            }
        }

        var let = new Dictionary<(string, string), string>();
        if (File.Exists(ledger))
            foreach (var words in Lines(ledger))
            {
                if (words.Length < 3 || words[1] is not (Laid or Words or Similarity))
                    throw new InvalidDataException($"{ledger}: a line the ledger does not read — an id, a gate and why: {string.Join(' ', words)}");

                let[(words[0], words[1])] = string.Join(' ', words.Skip(2));
            }

        return new CorpusBar(measures, least, looks, let);
    }

    private static IEnumerable<string[]> Lines(string path) =>
        File.ReadAllLines(path)
            .Select(static line => line.Trim())
            .Where(static line => line.Length > 0 && !line.StartsWith('#'))
            .Select(static line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static double Number(string written) => double.Parse(written, NumberStyles.Float, CultureInfo.InvariantCulture);
}
