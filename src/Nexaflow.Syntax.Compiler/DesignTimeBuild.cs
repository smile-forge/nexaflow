using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Nexaflow.Syntax.Compiler;

/// <summary>
/// The compiler command line a project is built with, as MSBuild's design-time build reports it: every source,
/// reference, analyzer, define and switch, resolved exactly as <c>dotnet build</c> would resolve them.
/// <para>
/// Asked for with <c>-getItem:CscCommandLineArgs</c> on the <c>Compile</c> target with compiler execution skipped,
/// which is the same request an IDE makes to populate IntelliSense — so it writes nothing a build would not. Who runs it
/// is the caller's <see cref="IDesignTimeBuilder"/>. The answer is kept on disk against the files that decide it (the project, its restore output,
/// the <c>Directory.Build.*</c> files above it), so a fresh process does not pay for it again.
/// </para>
/// </summary>
internal static class DesignTimeBuild
{
    internal sealed record Arguments(IReadOnlyList<string> Args, string Stamp);

    /// <summary>What a project's design-time build came to: its compiler arguments, or why there are none.</summary>
    internal readonly record struct Answer(Arguments? Arguments, string? Error);

    /// <summary>Each project's compiler arguments, from the cache where nothing that decides them has changed and from one
    /// build of all the rest: a build's cost is mostly its own, so asking for a dozen together costs little more than one.</summary>
    public static IReadOnlyDictionary<string, Answer> For(IReadOnlyList<string> csprojs, IDesignTimeBuilder builder, CancellationToken cancellation)
    {
        var answers = new Dictionary<string, Answer>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<(string Project, string Stamp)>();
        foreach (var csproj in csprojs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var stamp = StampOf(csproj);
            if (Kept(csproj, stamp) is { } kept) answers[csproj] = new(kept, null);
            else missing.Add((csproj, stamp));
        }
        if (missing.Count == 0) return answers;

        var built = builder.CommandLinesOf([.. missing.Select(m => m.Project)], cancellation);
        for (var i = 0; i < missing.Count; i++)
        {
            var (csproj, stamp) = missing[i];
            if (built[i].Args is not { } args)
            {
                answers[csproj] = new(null, built[i].Error);
                continue;
            }
            var arguments = new Arguments(args, stamp);
            Keep(csproj, arguments);
            answers[csproj] = new(arguments, null);
        }
        return answers;
    }

    private static Arguments? Kept(string csproj, string stamp)
    {
        var cache = CacheFileFor(csproj);
        try
        {
            return File.Exists(cache) && JsonSerializer.Deserialize<Arguments>(File.ReadAllText(cache)) is { } kept
                && kept.Stamp == stamp && kept.Args.Count > 0 ? kept : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static void Keep(string csproj, Arguments arguments)
    {
        var cache = CacheFileFor(csproj);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            File.WriteAllText(cache, JsonSerializer.Serialize(arguments));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* next time pays again */ }
    }

    /// <summary>
    /// What the compiler arguments are a function of, as write times: the project, what restore produced for it, and
    /// every <c>Directory.Build.props</c> / <c>.targets</c> above it. Any of them moving means the arguments might
    /// have, and one design-time build is cheaper than reasoning about which.
    /// </summary>
    private static string StampOf(string csproj)
    {
        var parts = new StringBuilder();
        void Add(string path)
        {
            if (File.Exists(path)) parts.Append(path).Append('=').Append(File.GetLastWriteTimeUtc(path).Ticks).Append(';');
        }

        Add(csproj);
        var dir = Path.GetDirectoryName(csproj);
        foreach (var assets in Directory.Exists(Path.Combine(dir!, "obj"))
                     ? Directory.EnumerateFiles(Path.Combine(dir!, "obj"), "project.assets.json", SearchOption.AllDirectories)
                     : [])
            Add(assets);

        // Which sources exist, by name: a default glob picks up a file the moment it is created, and the arguments
        // listing it are then out of date although nothing above has moved.
        foreach (var source in Directory.EnumerateFiles(dir!, "*.cs", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                                        .Where(p => !IsBuildOutput(p, dir!)).Order(StringComparer.OrdinalIgnoreCase))
            parts.Append(source).Append(';');

        for (var up = dir; up is { Length: > 0 }; up = Path.GetDirectoryName(up))
        {
            Add(Path.Combine(up, "Directory.Build.props"));
            Add(Path.Combine(up, "Directory.Build.targets"));
            Add(Path.Combine(up, "Directory.Packages.props"));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(parts.ToString())));
    }

    private static bool IsBuildOutput(string path, string projectDirectory)
    {
        var relative = Path.GetRelativePath(projectDirectory, path);
        return relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string CacheFileFor(string csproj)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(csproj).ToUpperInvariant())))[..24];
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "Smile", "nfi", "compile", key + ".json");
    }
}
