using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.Session;
using Nexaflow.Session.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// An assembly says which OSes it is for with the standard <see cref="SupportedOSPlatformAttribute"/> /
/// <see cref="UnsupportedOSPlatformAttribute"/>, and the feature catalog and the provider pool pass over one built for another
/// OS before anything of it is loaded. The fixtures are real assemblies written here, each declaring something different.
/// </summary>
[TestClass]
[NoCoverage("feature and provider discovery by platform — infrastructure, no single product node")]
public sealed class PlatformGateTests
{
    private string _dir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(TestTemp.Root, $"platformgate_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch { /* a loaded fixture stays locked until the process ends */ }
    }

    // ── What an assembly declares ────────────────────────────────────────────

    [TestMethod]
    public void AnAssemblyNamingNoPlatform_IsForEveryOs()
    {
        var declared = AssemblyPlatforms.Read(Fixture("Unmarked"));

        Assert.AreEqual(PlatformDeclaration.EveryOs, declared, declared.ToString());
        Assert.IsTrue(declared.FitsThisMachine());
    }

    [TestMethod]
    public void TheSupportedAndUnsupportedPlatforms_AreReadFromTheFile()
    {
        var declared = AssemblyPlatforms.Read(Fixture("Desktop", Supported("windows"), Supported("linux"), Supported("macos"), Unsupported("android")));

        CollectionAssert.AreEqual(new[] { "windows", "linux", "macos" }, declared.Supported.ToArray());
        CollectionAssert.AreEqual(new[] { "android" }, declared.Unsupported.ToArray());
    }

    [TestMethod]
    public void AWindowsTargetFramework_DeclaresWindows()
    {
        // This suite targets net10.0-windows: the SDK writes the attribute the catalog reads off every Windows feature.
        var declared = AssemblyPlatforms.Read(typeof(PlatformGateTests).Assembly.Location);

        Assert.IsTrue(declared.Supported.Any(p => p.StartsWith("windows", StringComparison.OrdinalIgnoreCase)), declared.ToString());
    }

    [TestMethod]
    public void AFileThatIsNotAnAssembly_IsLeftToTheLoaderToRefuse()
    {
        var path = Path.Combine(_dir, "Nexaflow.Features.NotAnAssembly.dll");
        File.WriteAllText(path, "not a portable executable");

        Assert.AreEqual(PlatformDeclaration.EveryOs, AssemblyPlatforms.Read(path));
    }

    [TestMethod]
    [DataRow("windows", "windows", null)]
    [DataRow("Windows7.0", "Windows", "7.0")]
    [DataRow("windows10.0.19041", "windows", "10.0.19041")]
    [DataRow("android21", "android", "21.0")]
    public void APlatformString_SplitsIntoItsNameAndVersion(string platform, string name, string? version)
    {
        var (readName, readVersion) = PlatformDeclaration.Split(platform);

        Assert.AreEqual(name, readName);
        Assert.AreEqual(version is null ? null : Version.Parse(version), readVersion);
    }

    // ── Whether it fits ──────────────────────────────────────────────────────

    /// <summary>A Linux machine at version 6, as <see cref="PlatformDeclaration"/> is asked about it.</summary>
    private static bool OnLinux6(string name, Version? least)
        => string.Equals(name, "linux", StringComparison.OrdinalIgnoreCase) && (least is null || least <= new Version(6, 0));

    [TestMethod]
    public void EveryOsFitsAnywhere() => Assert.IsTrue(PlatformDeclaration.EveryOs.Fits(OnLinux6));

    [TestMethod]
    public void OneSupportedPlatformAmongSeveral_IsEnough()
        => Assert.IsTrue(new PlatformDeclaration(["windows", "linux", "macos"], []).Fits(OnLinux6));

    [TestMethod]
    public void APlatformNotAmongTheSupported_DoesNotFit()
        => Assert.IsFalse(new PlatformDeclaration(["windows"], []).Fits(OnLinux6));

    [TestMethod]
    public void ASupportedVersionAboveThisOne_DoesNotFit()
        => Assert.IsFalse(new PlatformDeclaration(["linux7.0"], []).Fits(OnLinux6));

    [TestMethod]
    public void AnUnsupportedPlatform_NeverFits_ThoughNothingIsSupportedByName()
        => Assert.IsFalse(new PlatformDeclaration([], ["linux"]).Fits(OnLinux6));

    [TestMethod]
    public void UnsupportedFromALaterVersion_StillFitsAnEarlierOne()
        => Assert.IsTrue(new PlatformDeclaration([], ["linux7.0"]).Fits(OnLinux6));

    // ── The feature catalog ──────────────────────────────────────────────────

    [TestMethod]
    public void TheCatalog_PassesOverAFeatureForAnotherOs_WithoutLoadingIt()
    {
        var name = FeatureName("ForAndroid");
        Fixture(name, Supported("android"));

        var catalog = CatalogOverTheFixtures();
        catalog.Initialize((_, _) => { });

        Assert.IsFalse(IsLoaded(name), "an assembly for another OS must never be loaded");
        var passedOver = catalog.NotForThisMachine.Single(a => a.File == name + ".dll");
        CollectionAssert.AreEqual(new[] { "android" }, passedOver.SupportedPlatforms);
    }

    [TestMethod]
    public void TheCatalog_LoadsAFeatureForThisOs_AndOneNamingNone()
    {
        var forHere = FeatureName("ForWindows");
        var anywhere = FeatureName("Anywhere");
        Fixture(forHere, Supported(ThisOs));
        Fixture(anywhere);

        var catalog = CatalogOverTheFixtures();
        catalog.Initialize((_, _) => { });

        Assert.IsTrue(IsLoaded(forHere), "a feature for this OS is scanned as ever");
        Assert.IsTrue(IsLoaded(anywhere), "naming no platform means every OS");
        Assert.AreEqual(0, catalog.NotForThisMachine.Count);
    }

    // ── Trusting a cached index ──────────────────────────────────────────────

    private static readonly FeatureFileStamp[] Stamp = [new() { Name = "Nexaflow.Features.A.dll", Length = 1, WriteUtcTicks = 1 }];

    private static FeatureCatalog.CatalogIndex Cached(Action<FeatureCatalog.CatalogIndex>? change = null)
    {
        var index = new FeatureCatalog.CatalogIndex { Version = "1", Files = [.. Stamp], Runtime = RuntimeInformation.RuntimeIdentifier };
        change?.Invoke(index);
        return index;
    }

    private static bool Current(FeatureCatalog.CatalogIndex index) =>
        FeatureCatalog.IsCurrent(index, "1", Stamp, platforms => platforms.Fits(OnLinux6));

    [TestMethod]
    public void ACachedIndexBuiltHere_IsTrusted() => Assert.IsTrue(Current(Cached()));

    [TestMethod]
    public void ACachedIndexFromAnotherRuntime_IsRebuilt()
        => Assert.IsFalse(Current(Cached(index => index.Runtime = "some-other-rid")));

    [TestMethod]
    public void ACachedIndexHoldingAnAssemblyNoLongerForThisOs_IsRebuilt()
        => Assert.IsFalse(Current(Cached(index => index.Assemblies.Add(FeatureCatalog.AssemblyEntry.For("Nexaflow.Features.A.dll",
                                                                                                         new(["windows"], []))))));

    [TestMethod]
    public void ACachedIndexThatPassedOverAnAssemblyNowForThisOs_IsRebuilt()
        => Assert.IsFalse(Current(Cached(index => index.NotForThisMachine.Add(FeatureCatalog.AssemblyEntry.For("Nexaflow.Features.A.dll",
                                                                                                                 new(["linux"], []))))));

    [TestMethod]
    public void ACachedIndexStillPassingOverAnAssemblyForAnotherOs_IsTrusted()
        => Assert.IsTrue(Current(Cached(index => index.NotForThisMachine.Add(FeatureCatalog.AssemblyEntry.For("Nexaflow.Features.A.dll",
                                                                                                                new(["android"], []))))));

    // ── The provider pool ────────────────────────────────────────────────────

    [TestMethod]
    public void TheProviderPool_PassesOverAProviderForAnotherOs_WithoutLoadingIt()
    {
        var name = $"Nexaflow.Providers.PlatformGate{Guid.NewGuid():N}";
        var path = Fixture(name, Supported("android"));

        var providers = new ProviderManager(TestRuntimes.Config, activityManager: null, assets: null, residency: null, services: [],
                                            TestRuntimes.LoggerFor<ProviderManager>());
        providers.LoadAssembly(path);

        Assert.IsFalse(IsLoaded(name));
    }

    // ── Fixtures ─────────────────────────────────────────────────────────────

    private static string ThisOs => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "macos";

    private static (Type Attribute, string Platform) Supported(string platform) => (typeof(SupportedOSPlatformAttribute), platform);
    private static (Type Attribute, string Platform) Unsupported(string platform) => (typeof(UnsupportedOSPlatformAttribute), platform);

    /// <summary>A name the catalog sweeps as a feature, never used before in this process.</summary>
    private static string FeatureName(string what) => $"Nexaflow.Features.PlatformGate{what}{Guid.NewGuid():N}";

    /// <summary>Writes an assembly named <paramref name="name"/> into the fixture folder, declaring <paramref name="marks"/>.</summary>
    private string Fixture(string name, params (Type Attribute, string Platform)[] marks)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        foreach (var (attribute, platform) in marks)
            builder.SetCustomAttribute(new CustomAttributeBuilder(attribute.GetConstructor([typeof(string)])!, [platform]));
        builder.DefineDynamicModule(name).DefineType(name + ".Marker", TypeAttributes.Public | TypeAttributes.Class).CreateType();

        var path = Path.Combine(_dir, name + ".dll");
        builder.Save(path);
        return path;
    }

    /// <summary>A catalog sweeping the fixture folder for features, its index kept beside them.</summary>
    private FeatureCatalog CatalogOverTheFixtures() =>
        new(_dir, "platform-gate", typeof(ObsoleteAttribute), [typeof(FeatureCatalog).Assembly], TestRuntimes.LoggerFor<FeatureCatalog>(),
            featureDir: _dir);

    private static bool IsLoaded(string name) =>
        AppDomain.CurrentDomain.GetAssemblies().Any(a => string.Equals(a.GetName().Name, name, StringComparison.Ordinal));
}
