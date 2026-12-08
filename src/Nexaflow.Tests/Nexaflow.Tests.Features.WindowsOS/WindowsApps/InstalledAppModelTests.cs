using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsApps;

/// <summary>
/// The installed-apps model, with no page around it: how each column orders, what the name filter lets through, and what
/// the disk says about an app. Nothing here scans or touches a real installed app.
/// </summary>
[TestClass]
public class InstalledAppModelTests
{
    private static InstalledApp App(string name, string? publisher = null, string? version = null, long? size = null,
                                    DateTime? installed = null, AppSource source = AppSource.Win32)
        => new() { Name = name, Publisher = publisher, Version = version, SizeBytes = size, InstallDate = installed, Source = source };

    private static string[] Ordered(string key, bool ascending, params InstalledApp[] apps) =>
        apps.OrderBy(a => a, InstalledAppOrder.By(key, ascending)).Select(a => a.Name).ToArray();

    // ── Order ─────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("windowsapps-sort")]
    public void Versions_OrderPartByPart_SoTenComesAfterNine()
    {
        var apps = new[] { App("A", version: "10.0.1"), App("B", version: "9.2"), App("C", version: "9.10"), App("D", version: "9") };

        CollectionAssert.AreEqual(new[] { "D", "B", "C", "A" }, Ordered(InstalledAppOrder.Version, true, apps));
    }

    [TestMethod]
    [CoversNode("windowsapps-sort")]
    public void WhatAnAppDidNotReport_SortsLast_WhicheverWayTheColumnRuns()
    {
        var apps = new[]
        {
            App("Unknown", size: null), App("Small", size: 10), App("Zero", size: 0), App("Large", size: 500),
        };

        CollectionAssert.AreEqual(new[] { "Small", "Large", "Unknown", "Zero" }, Ordered(InstalledAppOrder.Size, true, apps));
        CollectionAssert.AreEqual(new[] { "Large", "Small", "Unknown", "Zero" }, Ordered(InstalledAppOrder.Size, false, apps),
                                  "a dash is not the smallest size, nor the largest");
    }

    [TestMethod]
    [CoversNode("windowsapps-sort")]
    public void Ties_FallBackToTheName_AndAnUnknownKeyOrdersByName()
    {
        var apps = new[] { App("Bravo", publisher: "Contoso"), App("Alpha", publisher: "Contoso"), App("Charlie", publisher: "Adatum") };

        CollectionAssert.AreEqual(new[] { "Charlie", "Alpha", "Bravo" }, Ordered(InstalledAppOrder.Publisher, true, apps));
        CollectionAssert.AreEqual(new[] { "Alpha", "Bravo", "Charlie" }, Ordered("NoSuchColumn", true, apps));
    }

    // ── Name filter ───────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("windowsapps-filter")]
    public void TheFilter_IsTypedWords_ASearch_OrAPinnedSet_MostSpecificAsGiven()
    {
        Assert.IsFalse(AppNameFilter.Typed("  ").NarrowsAnything, "blank words narrow nothing");
        Assert.IsTrue(AppNameFilter.Typed("tos").Matches("Contoso"));

        var pattern = AppNameFilter.Searched(new SearchRequest(@"^con\w+$", IsRegex: true));
        Assert.IsTrue(pattern.Matches("Contoso"));
        Assert.IsFalse(pattern.Matches("My Contoso"));

        var pinned = AppNameFilter.Pinned(["Contoso"]);
        Assert.IsTrue(pinned.Matches("CONTOSO"));
        Assert.IsFalse(pinned.Matches("Contoso Viewer"), "a pinned set is exactly the apps named");
    }

    // ── On disk ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("cleanup-broken")]
    public void ALeftover_IsAWin32RecordWithNeitherFolderNorUninstaller_AndAStorePackageNeverIs()
    {
        var gone = new InstalledApp { Name = "Ghost", InstallLocation = @"C:\no\such\folder", UninstallString = null };
        var msi  = gone with { UninstallString = "MsiExec.exe /X{00000000-0000-0000-0000-000000000000}" };
        var pkg  = gone with { Source = AppSource.Store };

        Assert.IsTrue(AppOnDisk.Probe(gone).IsLeftover);
        Assert.IsFalse(AppOnDisk.Probe(msi).IsLeftover, "msiexec removes a product whose files are gone");
        Assert.IsFalse(AppOnDisk.Probe(pkg).IsLeftover, "Windows keeps a Store package's record itself");
    }
}
