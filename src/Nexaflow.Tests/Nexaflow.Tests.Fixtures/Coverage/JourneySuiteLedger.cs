using System.Text.RegularExpressions;

namespace Nexaflow.Tests.Fixtures;

/// <summary>The four UI journey suites, each a folder of <c>Nexaflow.Tests.UIJourneys</c> named as the member is.</summary>
public enum JourneySuite
{
    /// <summary>A user of the mouse and their eyes: no view they open, and nothing the shell offers, ends in a crash.</summary>
    Mouse,

    /// <summary>A user of the keyboard alone: the same, without the mouse.</summary>
    Keyboard,

    /// <summary>What each feature offers can be done through its UI, and does what it says: content made is checked, and a setting
    /// changed changes what it governs. What a unit test already proves whole is left to it.</summary>
    Ux,

    /// <summary>What each feature offers a model, a local model can do.</summary>
    Ai,
}

/// <summary>
/// What a journey suite covers, held against every item it must: a ratchet, as <c>automation-ids-without-a-journey.txt</c> is. Each
/// item is a key, <c>kind:name</c>. A journey names the keys it covers with <see cref="JourneyCoversAttribute"/>; a key none covers
/// is listed in the suite's <c>still-to-cover.txt</c>, and the list only shrinks — a new item no journey covers fails until a
/// journey covers it or it is listed, and a listed key that is covered, or names nothing, fails until it is taken off. The UX suite
/// also has <c>left-to-unit-tests.txt</c>: an item a unit test proves whole, each naming that test, counts as covered there.
/// </summary>
public static class JourneySuiteLedger
{
    private static readonly Regex Declared = new(@"JourneyCovers\(\s*""([^""]+)""\s*\)", RegexOptions.Compiled);

    /// <summary>
    /// What a sweep of the sample corpus covers, named once: every extension the corpus holds a file of, in each family the viewer map
    /// (<see cref="Nexaflow.Tests.Features.Fixtures.ViewerMap"/>) says which viewer opens — the files such a sweep opens one by one.
    /// </summary>
    public const string SampledViewers = "viewer:sampled";

    /// <summary>The viewer keys <see cref="SampledViewers"/> stands for.</summary>
    public static IReadOnlySet<string> SampledViewerKeys() =>
        Nexaflow.Tests.Features.Fixtures.ViewerMap.BySet
            .SelectMany(set => TestSampleData.FileNames(set.SubDir))
            .Select(name => Path.GetExtension(name).ToLowerInvariant())
            .Where(extension => extension.Length > 1)
            .Select(extension => "viewer:" + extension)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The suite's folder in the journey project.</summary>
    public static string Folder(JourneySuite suite)
        => Path.Combine(TestSampleData.RepoRoot, "src", "Nexaflow.Tests", "Nexaflow.Tests.UIJourneys", suite.ToString());

    /// <summary>The suite's list of what it does not cover yet.</summary>
    public static string StillToCoverFile(JourneySuite suite) => Path.Combine(Folder(suite), "still-to-cover.txt");

    /// <summary>The UX suite's list of what a unit test proves whole, each with the test that does.</summary>
    public static string LeftToUnitTestsFile => Path.Combine(Folder(JourneySuite.Ux), "left-to-unit-tests.txt");

    /// <summary>
    /// What is wrong with the suite's ledger for every key of <paramref name="kind"/>, given <paramref name="keys"/>, every item of
    /// that kind there is — empty when every key is covered or listed, nothing listed is covered, and everything named exists.
    /// </summary>
    public static IReadOnlyList<string> Problems(JourneySuite suite, string kind, IReadOnlySet<string> keys)
    {
        var prefix   = kind + ":";
        var covered  = Covered(suite).Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var listed   = Entries(StillToCoverFile(suite)).Select(entry => entry.Key)
                                                       .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
                                                       .ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var key in keys.Order(StringComparer.Ordinal))
            if (!covered.Contains(key) && !listed.Contains(key))
                problems.Add($"{key} — no {suite} journey covers it and {Name(StillToCoverFile(suite))} does not list it: cover it, or list it");
        foreach (var key in listed.Order(StringComparer.Ordinal))
        {
            if (covered.Contains(key)) problems.Add($"{key} — covered now: take it off {Name(StillToCoverFile(suite))}");
            else if (!keys.Contains(key)) problems.Add($"{key} — names nothing that exists: take it off {Name(StillToCoverFile(suite))}");
        }
        foreach (var key in covered.Order(StringComparer.Ordinal))
            if (!keys.Contains(key) && !listed.Contains(key))
                problems.Add($"{key} — a {suite} journey says it covers this, and nothing of that name exists");
        return problems;
    }

    /// <summary>The keys the suite's journeys say they cover, and for the UX suite those a unit test proves whole.</summary>
    public static IReadOnlySet<string> Covered(JourneySuite suite)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        if (Directory.Exists(Folder(suite)))
            foreach (var file in Directory.EnumerateFiles(Folder(suite), "*.cs", SearchOption.AllDirectories))
                foreach (Match match in Declared.Matches(File.ReadAllText(file)))
                {
                    if (match.Groups[1].Value == SampledViewers) covered.UnionWith(SampledViewerKeys());
                    else covered.Add(match.Groups[1].Value);
                }
        if (suite == JourneySuite.Ux)
            foreach (var entry in Entries(LeftToUnitTestsFile))
                covered.Add(entry.Key);
        return covered;
    }

    /// <summary>The entries of <c>left-to-unit-tests.txt</c> that do not name the unit test proving them.</summary>
    public static IReadOnlyList<string> UnitTestEntriesNamingNoTest()
        => [.. Entries(LeftToUnitTestsFile).Where(entry => entry.Note.Length == 0).Select(entry => entry.Key)];

    /// <summary>A ledger's entries: a key, then anything after it on the line; blank lines and <c>#</c> comments skipped.</summary>
    private static IEnumerable<(string Key, string Note)> Entries(string path)
    {
        if (!File.Exists(path)) yield break;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var split = line.IndexOfAny([' ', '\t']);
            yield return split < 0 ? (line, "") : (line[..split], line[split..].Trim());
        }
    }

    private static string Name(string path) => $"{Path.GetFileName(Path.GetDirectoryName(path))}/{Path.GetFileName(path)}";
}
