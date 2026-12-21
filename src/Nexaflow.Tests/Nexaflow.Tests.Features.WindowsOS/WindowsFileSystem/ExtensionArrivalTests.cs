using System.Reflection;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// The file system's extensions are named from the discovery index when its registry is made and built from a feature only
/// when first needed: the first page opens on what this feature holds, a selection loads the actions its files can take, and
/// the rest loads once the page has drawn.
/// </summary>
[TestClass]
[CoversNode("winfs-action-strip")]
public class ExtensionArrivalTests
{
    /// <summary>An index entry whose feature is not loaded until it is resolved — and which counts how often it was.</summary>
    private sealed class Unloaded(Type type) : IDiscoveredType
    {
        public int Resolves { get; private set; }

        public string TypeName => type.FullName!;

        public string? ExperienceId =>
            type.GetProperty("StaticExperienceId", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                ?.GetValue(null) as string;

        public bool IsLoaded => Resolves > 0;

        public bool Implements(Type contract) => contract.IsAssignableFrom(type);

        public Type? Resolve()
        {
            Resolves++;
            return type;
        }
    }

    private sealed class Index(params Unloaded[] entries) : IDiscoveredTypes
    {
        public IReadOnlyList<IDiscoveredType> Implementing<TContract>() where TContract : class =>
            [.. entries.Where(entry => entry.Implements(typeof(TContract)))];
    }

    /// <summary>A place another feature offers: one row, its own.</summary>
    public sealed class OtherPlaces : IThisPcItemProvider
    {
        public string ProviderId => "other";
        public int SortOrder => 50;
        public IReadOnlyList<ThisPcItem> GetItems() => [];
        public Task<ThisPcItemDetail> GetDetailAsync(ThisPcItem item, CancellationToken ct = default) => throw new NotSupportedException();
        public event Action? Changed { add { } remove { } }
        public event Action<string>? DetailChanged { add { } remove { } }
    }

    private readonly Unloaded _executes = new(typeof(ExecuteFile));
    private readonly Unloaded _installs = new(typeof(InstallPackage));
    private readonly Unloaded _places   = new(typeof(OtherPlaces));
    private Action? _afterDrawing;

    private FileSystemFeatureRegistry Registry()
    {
        var shell = Substitute.For<IShellServices>();
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Do<Action>(due => _afterDrawing = due), Arg.Any<UiTimerPriority>())
             .Returns(Substitute.For<IUiTimer>());
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });

        var companions = FileCompanions.Of([]);
        return new FileSystemFeatureRegistry(shell, Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(),
            VirtualFileSystem.Instance, new FileOperationQueue(shell, VirtualFileSystem.Instance, companions), companions,
            new Index(_executes, _installs, _places));
    }

    [TestMethod]
    public void ANewRegistry_LoadsNoFeature_ButNamesEveryExperienceFromTheIndex()
    {
        var registry = Registry();

        Assert.AreEqual(0, _executes.Resolves + _installs.Resolves + _places.Resolves, "no feature is loaded to make the registry");
        Assert.AreEqual(0, registry.BuiltFileActions.Count);
        CollectionAssert.IsSubsetOf(new[] { "/binary/executable", "/binary/installer" }, registry.AllExperiences.ToList());
        Assert.IsTrue(registry.IsLookingForPlaces, "This PC has a place still to come");
        Assert.IsFalse(registry.Arrived.IsCompleted);
    }

    [TestMethod]
    public async Task ASelection_LoadsOnlyTheActionsItsFilesCanTake()
    {
        var registry = Registry();

        await registry.PrepareFileActionsAsync(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/", "/binary", "/binary/executable" });

        Assert.IsTrue(_executes.IsLoaded, "a program's action is loaded for a program");
        Assert.AreEqual(0, _installs.Resolves, "an installer's action is not loaded for a program");
        Assert.AreEqual(typeof(ExecuteFile), registry.BuiltFileActions.Single().GetType());
    }

    [TestMethod]
    public async Task WhatIsLeft_ArrivesOnceThePageHasDrawn()
    {
        var registry = Registry();
        Assert.IsNotNull(_afterDrawing, "the rest waits for the frame that shows the page");

        _afterDrawing!();
        await registry.Arrived.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreEqual(2, registry.BuiltFileActions.Count);
        Assert.IsTrue(registry.ThisPcItemProviders.OfType<OtherPlaces>().Any(), "the place another feature offers has come");
        Assert.IsFalse(registry.IsLookingForPlaces);
    }

    [TestMethod]
    public void APinnedActionOfAFeatureNotLoaded_IsFoundByName()
    {
        var registry = Registry();

        var found = registry.FindFileAction(typeof(InstallPackage).FullName!);

        Assert.IsInstanceOfType<InstallPackage>(found);
        Assert.AreEqual(0, _executes.Resolves, "only the action asked for is loaded");
    }
}
