using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nexaflow.Shell;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Tests.Fixtures;
using System.Reflection;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// <see cref="FeatureManager.Instantiate"/> never returns null: every way it can fail is a wiring defect, and
/// each one throws with enough detail to act on.
/// <para>
/// Returning null instead is how a feature disappears. The caller enumerating implementations skips it,
/// nothing throws, nothing logs, and the symptom arrives months later as "that never worked". A missing
/// <see cref="WorkspaceRuntime.AiService"/> is no exception to this: <c>WorkspaceManager.BootstrapServices</c>
/// builds one unconditionally, so a workspace with no AI provider configured still has a service that answers
/// as much. Null there means the runtime isn't live, not that the user skipped setup.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("feature DI failure semantics — no single product node")]
public class FeatureDiFailureTests
{
    // ── Defects are loud ──────────────────────────────────────────────────────

    [TestMethod]
    public void UnknownConstructorParameter_Throws_NamingTheTypeAndParameter()
    {
        var ex = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestRuntimes.Features.Injector.Instantiate(typeof(NeedsSomethingUninjectable), TestRuntimes.Unstarted()));

        // The message has to carry enough to act on: whoever hits this is looking at a feature that isn't
        // there, with no other clue as to why.
        StringAssert.Contains(ex.Message, nameof(NeedsSomethingUninjectable));
        StringAssert.Contains(ex.Message, "connectionString");
    }

    [TestMethod]
    public void UnregisteredGlobalConfig_Throws()
    {
        // The exact shape that let PdfTextExtractor look healthy while resolving to nothing: a config type
        // that is never registered because no assembly activation ever produced it.
        var ex = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestRuntimes.Features.Injector.Instantiate(typeof(NeedsAnUnregisteredConfig), TestRuntimes.Unstarted()));

        StringAssert.Contains(ex.Message, nameof(UnregisteredConfig));
        StringAssert.Contains(ex.Message, "not registered");
    }

    [TestMethod]
    public void NoPublicConstructor_Throws()
    {
        var ex = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestRuntimes.Features.Injector.Instantiate(typeof(NoPublicCtor), TestRuntimes.Unstarted()));

        StringAssert.Contains(ex.Message, "no public constructor");
    }

    [TestMethod]
    public void ThrowingConstructor_PropagatesTheOriginalException()
    {
        // Not wrapped in TargetInvocationException, and not swallowed: the feature author needs their own
        // exception and their own stack, not "your feature doesn't exist".
        var ex = Assert.ThrowsExactly<NotSupportedException>(
            () => TestRuntimes.Features.Injector.Instantiate(typeof(ExplodingCtor), TestRuntimes.Unstarted()));

        Assert.AreEqual("deliberate", ex.Message);
    }

    [TestMethod]
    public async Task AnEndedRuntime_BuildsNothing_RatherThanHoldingServicesAgain()
    {
        // A runtime that ended has let its services go. A feature built against it would hold them again, with nothing left to
        // release them, so it is refused here instead.
        var ws = TestRuntimes.Unstarted();
        await ws.DisposeAsync();

        var ex = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestRuntimes.Features.Injector.Instantiate(typeof(NeedsAiService), ws));

        StringAssert.Contains(ex.Message, "after it ended");
    }

    [TestMethod]
    public void ViableConstructor_IsPreferredOverAnUnsatisfiableOne()
    {
        // One broken overload must not sentence a type that is perfectly buildable another way.
        var built = TestRuntimes.Features.Injector.Instantiate(typeof(TwoCtorsOneViable), WiredRuntime());

        Assert.IsInstanceOfType<TwoCtorsOneViable>(built);
    }

    [TestMethod]
    public void SuccessfulBuild_NeverReturnsNull()
    {
        Assert.IsNotNull(TestRuntimes.Features.Injector.Instantiate(typeof(NeedsAiService), WiredRuntime()));
    }

    [TestMethod]
    public void AFileSystemParameter_GetsTheRuntimesOwn_NotTheSharedInstance()
    {
        // The shared VirtualFileSystem.Instance cannot see the locations a runtime connected; a feature handed it
        // would find every remote path missing.
        var ws    = WiredRuntime();
        var built = (NeedsFileSystem)TestRuntimes.Features.Injector.Instantiate(typeof(NeedsFileSystem), ws);

        Assert.AreSame(ws.Vfs, built.Vfs);
    }

    [TestMethod]
    public void AWorkspaceLocalDataParameter_IsAFolderOfTheFeaturesOwn_InTheWorkspacesLocalFolder()
    {
        var ws    = WiredRuntime();
        var built = (NeedsLocalData)TestRuntimes.Features.Injector.Instantiate(typeof(NeedsLocalData), ws);

        Assert.AreEqual(Path.Combine(ws.Workspace.LocalDir, "Web"), built.Local.FolderFor("Web"));
    }

    // ── A feature's own services ─────────────────────────────────────────────

    [TestMethod]
    public void AFeatureService_IsOnePerRuntime_SharedByEverythingAskingForIt()
    {
        // Two page kinds of one feature share what one runtime holds — the Images viewer's and Artist's recipe store — so
        // both must be handed the same instance, and another runtime its own.
        var ws = WiredRuntime();
        var first  = (NeedsTheService)TestRuntimes.Features.Injector.Instantiate(typeof(NeedsTheService), ws);
        var second = (AlsoNeedsTheService)TestRuntimes.Features.Injector.Instantiate(typeof(AlsoNeedsTheService), ws);
        var elsewhere = (NeedsTheService)TestRuntimes.Features.Injector.Instantiate(typeof(NeedsTheService), WiredRuntime());

        Assert.AreSame(first.Service, second.Service);
        Assert.AreNotSame(first.Service, elsewhere.Service);
        Assert.AreSame(ws.Vfs, first.Service.Vfs, "built with the same injection its consumers get");
    }

    [TestMethod]
    public void AFeatureService_IsDisposed_WhenItsRuntimeRenewsItsServices()
    {
        var ws = WiredRuntime();
        var service = ((NeedsTheService)TestRuntimes.Features.Injector.Instantiate(typeof(NeedsTheService), ws)).Service;

        ws.Features.Reset();

        Assert.IsTrue(service.Disposed);
        var rebuilt = ((NeedsTheService)TestRuntimes.Features.Injector.Instantiate(typeof(NeedsTheService), ws)).Service;
        Assert.AreNotSame(service, rebuilt, "the runtime renewed gets a service built against its new services");
    }

    [TestMethod]
    public async Task AFeatureService_IsDisposed_WhenItsRuntimeEnds()
    {
        var ws = WiredRuntime();
        var service = ((NeedsTheService)TestRuntimes.Features.Injector.Instantiate(typeof(NeedsTheService), ws)).Service;

        await ws.DisposeAsync();

        Assert.IsTrue(service.Disposed);
    }

    [TestMethod]
    public void AFeatureServiceNeedingItself_Throws_RatherThanRecursing()
    {
        var ex = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestRuntimes.Features.Injector.Instantiate(typeof(NeedsTheCircle), WiredRuntime()));

        StringAssert.Contains(ex.Message, nameof(CircularService));
    }

    [TestMethod]
    public void AnUnmarkedClassOfAFeatures_IsStillNotSupplied()
    {
        // Only what a feature marks is built for it: anything else is the defect it always was.
        var ex = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestRuntimes.Features.Injector.Instantiate(typeof(NeedsAnUnmarkedClass), WiredRuntime()));

        StringAssert.Contains(ex.Message, nameof(UnmarkedClass));
    }

    // ── The change is safe against the real feature set ───────────────────────

    [TestMethod]
    public void EveryShippedImplementationOfAnEnumeratedContract_Builds()
    {
        // The regression guard for making Instantiate throw at all. The contracts below are resolved by
        // enumerating every implementation across the shipped feature assemblies, so a single unbuildable type
        // would now take out file search or the object-handoff chain for everyone.
        var workspace = WiredRuntime();
        var defects = new List<string>();

        foreach (var type in Contracts().SelectMany(TestRuntimes.Features.Catalog.TypesImplementing))
        {
            try { TestRuntimes.Features.Injector.Instantiate(type, workspace); }
            catch (Exception ex) { defects.Add($"{type.FullName}: {ex.Message}"); }
        }

        Assert.AreEqual(0, defects.Count, string.Join("\n", defects));
    }

    [TestMethod]
    public void EveryContractTheFeatureManagerEnumerates_BuildsForARuntime()
    {
        // Every implementation the feature manager enumerates for a runtime, found by asking it as the shell does rather than from a
        // list kept here: a breadcrumb filter the DI could not build once failed the window's binding to its panes, which left every
        // tab's close mark and click acting on nothing. A contract added to the manager is covered the day it is added.
        var workspace = WiredRuntime();
        var defects   = new List<string>();
        var asked     = 0;

        foreach (var method in typeof(FeatureManager).GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(EnumeratesAContract))
        {
            asked++;
            object?[] args = method.GetParameters().Length == 1 ? [workspace] : ["", workspace];
            try { method.Invoke(TestRuntimes.Features, args); }
            catch (TargetInvocationException ex) { defects.Add($"{method.Name}: {ex.InnerException?.Message}"); }
        }

        Assert.IsTrue(asked >= 10, $"only {asked} enumeration(s) found on the feature manager; the shape this test looks for has changed");
        Assert.AreEqual(0, defects.Count, string.Join("\n", defects));
    }

    /// <summary>A <c>Get…</c> that builds every discovered implementation of a contract for a runtime: it takes the runtime (after a
    /// kind, for those that pick one by it) and answers the contract, or a list of it.</summary>
    private static bool EnumeratesAContract(MethodInfo method)
    {
        if (!method.Name.StartsWith("Get", StringComparison.Ordinal)) return false;
        var parameters = method.GetParameters().Select(p => p.ParameterType).ToArray();
        bool takesARuntime = parameters.Length switch
        {
            1 => parameters[0] == typeof(WorkspaceRuntime),
            2 => parameters[0] == typeof(string) && parameters[1] == typeof(WorkspaceRuntime),
            _ => false,
        };
        if (!takesARuntime) return false;
        var answers = method.ReturnType;
        if (answers.IsGenericType && answers.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) answers = answers.GetGenericArguments()[0];
        return answers.IsInterface;
    }

    private static IEnumerable<Type> Contracts() =>
        [typeof(IFileTextExtractor), typeof(IGenericObjectHandler), typeof(IPageRegistration)];

    /// <summary>
    /// A runtime in the state the app hands to features: built with its shell services and an assistant, exactly as the app
    /// builds one for a workspace with no AI provider configured.
    /// </summary>
    private static WorkspaceRuntime WiredRuntime() => TestRuntimes.Unstarted();

    // ── Doubles ──────────────────────────────────────────────────────────────

    private sealed class NeedsSomethingUninjectable
    {
        public NeedsSomethingUninjectable(string connectionString) => _ = connectionString;
    }

    private sealed class UnregisteredConfig : IFeatureConfig
    {
        // Never activated by the catalog, so FeatureManager never registers it.
        public string ConfigName   => "never-registered-test-config";
        public string FriendlyName => "Never Registered";
    }

    private sealed class NeedsAnUnregisteredConfig
    {
        public NeedsAnUnregisteredConfig(UnregisteredConfig config) => _ = config;
    }

    private sealed class NoPublicCtor
    {
        private NoPublicCtor() { }
    }

    private sealed class ExplodingCtor
    {
        public ExplodingCtor() => throw new NotSupportedException("deliberate");
    }

    private sealed class NeedsAiService
    {
        public NeedsAiService(IAIService ai) => _ = ai;
    }

    private sealed class TwoCtorsOneViable
    {
        public TwoCtorsOneViable(IShellServices shell, string nonsense) { _ = shell; _ = nonsense; }
        public TwoCtorsOneViable(IShellServices shell) => _ = shell;
    }

    private sealed class NeedsFileSystem(Nexaflow.IO.Common.IVirtualFileSystem vfs)
    {
        public Nexaflow.IO.Common.IVirtualFileSystem Vfs { get; } = vfs;
    }

    private sealed class NeedsLocalData(IWorkspaceLocalData local)
    {
        public IWorkspaceLocalData Local { get; } = local;
    }

    [FeatureService]
    public sealed class SharedService(Nexaflow.IO.Common.IVirtualFileSystem vfs) : IDisposable
    {
        public Nexaflow.IO.Common.IVirtualFileSystem Vfs { get; } = vfs;

        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    private sealed class NeedsTheService(SharedService service)
    {
        public SharedService Service { get; } = service;
    }

    private sealed class AlsoNeedsTheService(SharedService service)
    {
        public SharedService Service { get; } = service;
    }

    [FeatureService]
    public sealed class CircularService(CircularService self)
    {
        public CircularService Self { get; } = self;
    }

    private sealed class NeedsTheCircle(CircularService service)
    {
        public CircularService Service { get; } = service;
    }

    public sealed class UnmarkedClass;

    private sealed class NeedsAnUnmarkedClass(UnmarkedClass unmarked)
    {
        public UnmarkedClass Unmarked { get; } = unmarked;
    }
}
