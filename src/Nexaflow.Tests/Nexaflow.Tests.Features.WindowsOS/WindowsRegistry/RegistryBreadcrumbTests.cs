using Microsoft.Win32;

using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsRegistry;
using Nexaflow.Features.WindowsRegistry.ViewModels;
using Nexaflow.Tests.Fixtures;

using NSubstitute;

namespace Nexaflow.Tests.Features.WindowsRegistry;

/// <summary>
/// What a registry page's crumbs offer beside them: the keys at that level, read when asked and gone to when picked; the hives beside a
/// hive; and nothing beside the key a tab is rooted at, which is as high as that tab goes. Read against a subtree of the test's own.
/// </summary>
[TestClass]
[CoversNode("chrome-breadcrumb-dropdown")]
[CoversNode("registry-key-tree")]
public class RegistryBreadcrumbTests
{
    private string _sub = "";

    [TestInitialize]
    public void Setup()
    {
        _sub = @"Software\NexaflowTests\" + Guid.NewGuid().ToString("N");
        foreach (var name in new[] { "beta", "alpha", @"alpha\inner" }) Registry.CurrentUser.CreateSubKey($@"{_sub}\{name}").Dispose();
    }

    [TestCleanup]
    public void Teardown() => Registry.CurrentUser.DeleteSubKeyTree(_sub, throwOnMissingSubKey: false);

    private static (Page Page, RegistryViewModel Model) Open(Dictionary<string, string> at)
    {
        var page = new RegistryPageRegistration(Substitute.For<IShellServices>()).CreatePageDefinition(at);
        return (page, (RegistryViewModel)page.ViewModelFactory!());
    }

    private static Task<IReadOnlyList<BreadcrumbSegment>> Beside(BreadcrumbSegment crumb) => crumb.SiblingsReader!(CancellationToken.None);

    [TestMethod]
    public async Task BesideAKey_AreTheKeysUnderTheOneAboveIt_AndThePickedOneIsGoneTo()
    {
        var (page, model) = Open(new() { ["hive"] = "HKCU" });
        model.NavigateTo($@"HKCU\{_sub}\alpha\inner");
        var alpha = page.Breadcrumbs[^2];

        // Made since the page came here: what is beside a key is read when it is asked for.
        Registry.CurrentUser.CreateSubKey($@"{_sub}\gamma").Dispose();
        var beside = await Beside(alpha);

        CollectionAssert.AreEqual(new[] { "alpha", "beta", "gamma" }, beside.Select(crumb => crumb.Label).ToArray());
        Assert.AreEqual(alpha.Path, beside[0].Path, "itself among them, known by its path");

        beside[1].Navigate!();
        Assert.AreEqual($@"HKCU\{_sub}\beta", model.CurrentKeyPath);
        Assert.AreEqual("beta", page.Breadcrumbs[^1].Label);
    }

    [TestMethod]
    public async Task BesideAHive_AreTheHives()
    {
        var (page, model) = Open(new() { ["hive"] = "HKCU" });

        var beside = await Beside(page.Breadcrumbs[0]);

        CollectionAssert.AreEqual(new[] { "HKCU", "HKLM", "HKCR" }, beside.Select(crumb => crumb.Label).ToArray());
        beside[1].Navigate!();
        Assert.AreEqual("HKLM", model.CurrentKeyPath);
    }

    [TestMethod]
    public void ATabRootedAtAKey_OffersNothingBesideIt_ButDoesBelowIt()
    {
        var (page, model) = Open(new() { ["hive"] = "HKCU", ["path"] = _sub });
        Assert.IsNull(page.Breadcrumbs.Single().SiblingsReader);

        model.NavigateTo($@"HKCU\{_sub}\alpha");

        Assert.IsNull(page.Breadcrumbs[0].SiblingsReader);
        Assert.IsNotNull(page.Breadcrumbs[1].SiblingsReader);
    }
}
