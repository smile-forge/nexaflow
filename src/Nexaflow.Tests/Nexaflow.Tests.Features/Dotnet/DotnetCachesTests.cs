using System;
using System.IO;
using System.Linq;
using Nexaflow.Features.Dotnet.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Dotnet;

/// <summary>
/// What the .NET viewlet keeps between visits — the startup project a solution last ran, and the last outdated-package check — is
/// in the app's cache, which for a test host is its own, never the user's.
/// </summary>
[TestClass]
[CoversNode("dotnet-startup-cache")]
public class DotnetCachesTests
{
    [TestMethod]
    public void AStartupProjectChosen_IsRemembered_InTheHostsOwnCache()
    {
        var name = Guid.NewGuid().ToString("N");
        var solution = Path.Combine(TestTemp.Root, name + ".slnx");
        var project = Path.Combine(TestTemp.Root, name + ".csproj");

        StartupProjectCache.Store(solution, project);

        Assert.IsTrue(StartupProjectCache.TryGet(solution, out var remembered));
        Assert.AreEqual(project, remembered);
        KeptInTheHostsCache("dotnet-startup.json", name);
    }

    [TestMethod]
    [CoversNode("dotnet-nuget-check")]
    public void AnOutdatedPackageCheck_IsKept_InTheHostsOwnCache()
    {
        var name = Guid.NewGuid().ToString("N");
        var target = Path.Combine(TestTemp.Root, name + ".csproj");

        NugetCheckCache.Store(target, [new("A.Package", "1.0.0", "2.0.0")]);

        Assert.IsTrue(NugetCheckCache.TryGet(target, out var updates));
        Assert.AreEqual("2.0.0", updates.Single().Latest);
        KeptInTheHostsCache("nuget-outdated.json", name);
    }

    private static void KeptInTheHostsCache(string file, string name) =>
        StringAssert.Contains(File.ReadAllText(Path.Combine(TestAppData.Root, "local", "cache", file)), name);
}
