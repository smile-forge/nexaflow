using System.Collections;

namespace Nexaflow.Features.WindowsFileSystem.Model;

/// <summary>
/// What a launch field — an external app's path, arguments or working folder — offers to complete as it is typed:
/// <c>#</c> starts one of the file tokens an app is launched with (<c>#file</c>, <c>#filepath</c>, …) and <c>%</c> an
/// environment variable's name. Matching only; the field's popup is the view's.
/// </summary>
public static class TokenCompletions
{
    /// <summary>The characters that start a completion.</summary>
    public const char FileToken = '#', EnvironmentVariable = '%';

    private static readonly IReadOnlyList<string> FileTokens = ["file", "filenoext", "filepath", "pathonly"];

    // Read once: the process's environment does not change under the reader in any way worth following here.
    private static readonly Lazy<IReadOnlyList<string>> EnvironmentNames = new(() =>
    {
        var names = new List<string>();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            if (entry.Key is string name) names.Add(name);
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    });

    /// <summary>True when <paramref name="c"/> starts a completion.</summary>
    public static bool IsTrigger(char c) => c is FileToken or EnvironmentVariable;

    /// <summary>What <paramref name="prefix"/>, typed after <paramref name="trigger"/>, may complete to, in order.</summary>
    public static IReadOnlyList<string> Matching(char trigger, string prefix)
    {
        var source = trigger == FileToken ? FileTokens : EnvironmentNames.Value;
        return prefix.Length == 0
            ? source
            : [.. source.Where(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// True when <paramref name="c"/> can be part of what follows <paramref name="trigger"/>: a letter or digit, a file
    /// token's <c>[N]</c>, an environment name's underscores and parentheses (<c>ProgramFiles(x86)</c>). Anything else ends
    /// the completion.
    /// </summary>
    public static bool Continues(char c, char trigger)
    {
        if (char.IsLetterOrDigit(c)) return true;
        if (trigger == FileToken && c is '[' or ']') return true;
        if (trigger == EnvironmentVariable && c is '_' or '(' or ')') return true;
        return false;
    }
}
