using System.Text.RegularExpressions;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// Every <c>AutomationProperties.AutomationId</c> the hand-authored views declare: the one inventory of what a person can reach by name,
/// which the guards over the journeys and over the agent's tools both hold their lists against. An id given by a markup extension
/// (<c>{Binding …}</c>) is a value of the run, not a name, and is not in it.
/// </summary>
public static class AutomationIdInventory
{
    private static readonly Regex IdRe = new(@"AutomationProperties\.AutomationId\s*=\s*""([^""]+)""", RegexOptions.Compiled);

    /// <summary>Every literal id in a view (<c>.axaml</c>) under <c>src/</c> of <paramref name="repoRoot"/>, mapped to the repo-relative path of the view that declares it first.</summary>
    public static IReadOnlyDictionary<string, string> Declared(string repoRoot)
    {
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Views(repoRoot))
        {
            var relative = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            foreach (Match match in IdRe.Matches(File.ReadAllText(file)))
            {
                var id = match.Groups[1].Value.Trim();
                if (id.Length == 0 || id.StartsWith('{')) continue;
                ids.TryAdd(id, relative);
            }
        }
        return ids;
    }

    /// <summary>The hand-authored views under <c>src/</c>, of both toolkits, in a stable order.</summary>
    private static IEnumerable<string> Views(string repoRoot) =>
        Directory.EnumerateFiles(Path.Combine(repoRoot, "src"), "*.axaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Order(StringComparer.Ordinal);
}
