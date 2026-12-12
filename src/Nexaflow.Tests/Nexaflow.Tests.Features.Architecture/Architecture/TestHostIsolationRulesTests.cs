using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// No test writes into the user's own app: every test host is set apart as it loads (<c>TestHost/TestHostIsolation.cs</c>,
/// compiled into it by the <c>Directory.Build.targets</c> beside that folder), so its drafts, cache and configuration are in a
/// folder of its own (<see cref="TestAppData"/>). This suite arranges nothing of its own, so what it finds is what a new suite gets.
/// </summary>
[TestClass]
[NoCoverage("whole-repo test-hygiene guard; maps to no single product node")]
public class TestHostIsolationRulesTests
{
    private static readonly string Root = RepoRoot.Locate();

    private static readonly string Sources = Path.Combine(Root, "src");

    private static readonly string TestsRoot = Path.Combine(Sources, "Nexaflow.Tests");

    /// <summary>Setting the variable that says where a host's app data is — to another folder, or back to the user's own.</summary>
    private static readonly Regex Redirection = new(
        @"SetEnvironmentVariable\s*\(\s*(?:[\w.]*(?:ConfigDirVariable|IsolatedRootVariable)\b|""NEXAFLOW_CONFIG_DIR"")",
        RegexOptions.Compiled);

    [TestMethod]
    [TestCategory("Unit")]
    public void A_test_host_keeps_its_drafts_in_a_folder_of_its_own()
        => Assert.AreEqual(Path.Combine(TestAppData.Root, "local", "drafts"), DraftLocation.Root);

        [TestMethod]
        [TestCategory("Unit")]
        public void A_test_host_keeps_its_cache_in_a_folder_of_its_own()
            => Assert.AreEqual(Path.Combine(TestAppData.Root, "local", "cache"), CacheLocation.Root);

    [TestMethod]
    [TestCategory("Unit")]
    public void Only_TestAppData_says_where_a_hosts_app_data_is()
    {
        var offences = Directory.EnumerateFiles(TestsRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file) && Path.GetFileName(file) != "TestAppData.cs")
            .SelectMany(file => File.ReadLines(file)
                .Select((line, i) => (line, at: $"  {Path.GetRelativePath(Root, file)}:{i + 1}: {line.Trim()}"))
                .Where(found => Redirection.IsMatch(found.line))
                .Select(found => found.at))
            .ToList();

        Assert.AreEqual(0, offences.Count,
            $"{offences.Count} line(s) of test code move the host's app data:\n" + string.Join("\n", offences)
            + "\nThe host is set apart already (TestAppData); a test that needs folders of its own hands them to what it makes.");
    }

    /// <summary>A test project elsewhere would be built without the file that sets its host apart.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public void Every_test_host_is_built_where_it_is_set_apart()
    {
        var elsewhere = Directory.EnumerateFiles(Sources, "*.csproj", SearchOption.AllDirectories)
            .Where(project => !project.StartsWith(TestsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .Where(project => File.ReadAllText(project).Contains("Include=\"MSTest\"", StringComparison.Ordinal))
            .Select(project => "  " + Path.GetRelativePath(Root, project))
            .ToList();

        Assert.AreEqual(0, elsewhere.Count, "test projects outside src/Nexaflow.Tests:\n" + string.Join("\n", elsewhere));
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
        || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}");
}
