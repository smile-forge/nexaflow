using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// A production project builds for every operating system: plain <c>net10.0</c>, with what only one OS answers behind
/// <c>Nexaflow.IO.Native</c> or the app's <c>Shell/Platform/</c>. The projects that target Windows are listed in
/// <c>windows-targets.txt</c> — those that exist for Windows alone, and those still awaiting their port. A ratchet, like
/// <see cref="NativeCallsRatchetTests"/>: a project newly targeting Windows fails, and a listed one that no longer does fails until
/// its line is deleted.
/// </summary>
[TestClass]
[NoCoverage("whole-repo architecture guard; maps to no single product node")]
public class WindowsTargetRatchetTests
{
    /// <summary>A target framework naming Windows — <c>net10.0-windows</c>, with or without an SDK version.</summary>
    private static readonly Regex WindowsTarget = new(@"<TargetFrameworks?>[^<]*-windows", RegexOptions.Compiled);

    private static readonly string Root = RepoRoot.Locate();

    [TestMethod]
    [TestCategory("Unit")]
    public void No_new_project_targets_Windows()
    {
        var fresh = ProjectsTargetingWindows().Except(Listed()).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, fresh.Count,
            $"{fresh.Count} project(s) target Windows without a line in windows-targets.txt:\n  " + string.Join("\n  ", fresh)
          + "\nA project targets plain net10.0. What .NET does not answer is an interface in Nexaflow.IO.Common, implemented in "
          + "Nexaflow.IO.Native's folder for each OS and handed to what needs it; what Avalonia does not answer is the app's Shell/Platform/.");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void The_windows_targets_list_has_no_stale_entries()
    {
        var targeting = ProjectsTargetingWindows().ToHashSet(StringComparer.Ordinal);
        var gone = Listed().Where(name => !targeting.Contains(name)).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, gone.Count,
            "windows-targets.txt is out of date — these no longer target Windows; delete the lines:\n  " + string.Join("\n  ", gone));
    }

    /// <summary>Every production project under <c>src/</c> whose target framework names Windows, by project name.</summary>
    private static IEnumerable<string> ProjectsTargetingWindows()
        => Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories)
                    .Where(project => !CodeWithoutComments.IsBuildOutput(project))
                    .Where(project => !Relative(project).StartsWith("src/Nexaflow.Tests/", StringComparison.Ordinal))
                    .Where(project => WindowsTarget.IsMatch(File.ReadAllText(project)))
                    .Select(project => Path.GetFileNameWithoutExtension(project));

    private static string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static HashSet<string> Listed()
    {
        var file = Path.Combine(Root, "src", "Nexaflow.Tests", "Nexaflow.Tests.Features.Architecture", "Architecture", "windows-targets.txt");
        return File.ReadAllLines(file)
                   .Select(line => line.Trim())
                   .Where(line => line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
                   .ToHashSet(StringComparer.Ordinal);
    }
}
