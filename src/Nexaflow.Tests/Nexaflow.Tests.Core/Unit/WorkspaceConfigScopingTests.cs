using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Reflection;
using Nexaflow.Shell;

using Nexaflow.Shell.Models;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Features.Common;
using Nexaflow.Features.Console;
using Nexaflow.Features.Projects;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

[TestClass]
[CoversNode("console-environments-group")]
public class WorkspaceConfigScopingTests
{
    // A provider config with a [Required] property, used to exercise the configured-ness checks.
    private sealed class FakeProviderConfig : IProviderConfig
    {
        public string ConfigName   => "fake";
        public string FriendlyName => "FakeProv";
        [Required] public string ApiKey { get; set; } = "";
    }

    private sealed class NoRequiredConfig
    {
        public string Anything { get; set; } = "";
    }

    // ── A1: the scoping attribute marks Projects/Console, not global configs ──

    [TestMethod]
    public void ScopedConfigs_AreAnnotated_GlobalConfigs_AreNot()
    {
        Assert.IsNotNull(typeof(ProjectsConfig).GetCustomAttribute<WorkspaceScopedConfigAttribute>());
        Assert.IsNotNull(typeof(ConsoleConfig).GetCustomAttribute<WorkspaceScopedConfigAttribute>());
        Assert.IsNull(typeof(ShellConfig).GetCustomAttribute<WorkspaceScopedConfigAttribute>());
    }

    // The wizard only shows config-class steps marked [MandatorySetup]. Shell + Projects opt in;
    // Console does not.
    [TestMethod]
    public void MandatorySetup_GatesWizardSteps()
    {
        Assert.IsNotNull(typeof(ShellConfig).GetCustomAttribute<Nexaflow.Features.Common.MandatorySetupAttribute>());
        Assert.IsNotNull(typeof(ProjectsConfig).GetCustomAttribute<Nexaflow.Features.Common.MandatorySetupAttribute>());
        Assert.IsNull(typeof(ConsoleConfig).GetCustomAttribute<Nexaflow.Features.Common.MandatorySetupAttribute>());
    }

    // ── A3: per-workspace storage round-trips via SaveTo/LoadFrom under an explicit folder ──

    [TestMethod]
    public void SaveTo_ThenLoadFrom_RoundTripsScopedConfig()
    {
        var dir = Path.Combine(TestTemp.Root, "nexaflow-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var saved = new ProjectsConfig { ProjectDirectory = @"X:\Custom\Projects" };
            TestRuntimes.Config.SaveTo(dir, saved, saved.ConfigName);

            // The file lands under <dir>\<ConfigName>\, mirroring Contexts\<workspace>\projects\.
            Assert.IsTrue(Directory.Exists(Path.Combine(dir, saved.ConfigName)));

            var loaded = new ProjectsConfig();
            TestRuntimes.Config.LoadFrom(dir, loaded, loaded.ConfigName);
            Assert.AreEqual(@"X:\Custom\Projects", loaded.ProjectDirectory);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // The launch picker's "always use this environment for this location" writes a folder binding through
    // the per-workspace store (Contexts\<workspace>\console\), the same place the Configure panel reads it
    // back from — so a saved binding must survive a SaveTo/LoadFrom round-trip to show up in Options.
    [TestMethod]
    public void ConsoleConfig_FolderBindings_RoundTripPerWorkspace()
    {
        var dir = Path.Combine(TestTemp.Root, "nexaflow-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var saved = new ConsoleConfig();
            saved.BindFolder(@"C:\proj", "Command Prompt", StringComparison.OrdinalIgnoreCase);
            TestRuntimes.Config.SaveTo(dir, saved, saved.ConfigName);

            Assert.IsTrue(Directory.Exists(Path.Combine(dir, saved.ConfigName)));

            var loaded = new ConsoleConfig();
            TestRuntimes.Config.LoadFrom(dir, loaded, loaded.ConfigName);
            Assert.AreEqual("Command Prompt", loaded.FindBoundEnvName(@"C:\proj", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    public void LoadFrom_MissingFile_KeepsDefaults()
    {
        var dir = Path.Combine(TestTemp.Root, "nexaflow-test-" + Guid.NewGuid().ToString("N"));
        var cfg = new ProjectsConfig { ProjectDirectory = @"C:\Default" };
        TestRuntimes.Config.LoadFrom(dir, cfg, cfg.ConfigName);   // no file — no-op
        Assert.AreEqual(@"C:\Default", cfg.ProjectDirectory);
    }

    // ── Required-property gate (used by the wizard + ability grid) ──

    [TestMethod]
    public void AConfigIsComplete_WhenEveryRequiredSettingIsFilled()
    {
        Assert.IsTrue(ConfigRequirements.IsComplete(new NoRequiredConfig()));
        Assert.IsFalse(ConfigRequirements.IsComplete(new FakeProviderConfig { ApiKey = "" }));
        Assert.IsTrue(ConfigRequirements.IsComplete(new FakeProviderConfig { ApiKey = "sk-123" }));
    }

    // ── Wizard predicate: is the startup workspace usable as-is? ──

    [TestMethod]
    public void IsWorkspaceConfigured_NoAssignments_False()
    {
        var p = new Workspace();
        Assert.IsFalse(WorkspaceManager.HasAnsweringModel(p, TestRuntimes.Providers));
    }

    [TestMethod]
    public void AGrid_LoadsTheProvidersOfItsAssignedColumns_AndNexaflowsOwnWhileItsLocalColumnIsToBeSetUp()
    {
        var ai = new AiConfig();
        ai.Columns.Add(new ProviderModelPair { Id = "c1", ProviderName = "Cloud", Model = "m", Kind = ModelKind.Language, AssemblyFileName = "Nexaflow.Providers.Cloud.dll" });
        ai.Columns.Add(new ProviderModelPair { Id = "c2", ProviderName = "Unused", Model = "m", Kind = ModelKind.Language, AssemblyFileName = "Nexaflow.Providers.Unused.dll" });
        ai.Assignments["Disambiguation"] = AbilityChain.Of("c1");
        ai.LocalSeeded = true;

        CollectionAssert.AreEquivalent(new[] { "Nexaflow.Providers.Cloud.dll" }, Workspace.ProviderAssembliesOf(ai).ToList(),
            "a column no job is given loads nothing, and nor do Nexaflow's own models when no job uses them");

        ai.LocalSeeded = false;
        CollectionAssert.Contains(Workspace.ProviderAssembliesOf(ai).ToList(), LocalColumns.Assemblies[0],
            "a grid whose Local column is still to be set up needs Nexaflow's own models to set it up");
    }

    [TestMethod]
    public void IsWorkspaceConfigured_AssignedButNoProviderConfig_False()
    {
        var p = new Workspace();
        var col = new ProviderModelPair { Id = "c1", ProviderName = "FakeProv", Model = "m" };
        p.AiConfig.Columns = new List<ProviderModelPair> { col };
        p.AiConfig.Assignments["Disambiguation"] = AbilityChain.Of("c1");

        Assert.IsFalse(WorkspaceManager.HasAnsweringModel(p, TestRuntimes.Providers));
    }

    [TestMethod]
    public void IsWorkspaceConfigured_AssignedWithSatisfiedProvider_True()
    {
        var p = new Workspace();
        var col = new ProviderModelPair { Id = "c1", ProviderName = "FakeProv", Model = "m" };
        p.AiConfig.Columns = new List<ProviderModelPair> { col };
        p.AiConfig.Assignments["Disambiguation"] = AbilityChain.Of("c1");
        SetProviderConfigs(p, new FakeProviderConfig { ApiKey = "sk-123" });

        Assert.IsTrue(WorkspaceManager.HasAnsweringModel(p, TestRuntimes.Providers));
    }

    [TestMethod]
    public void IsWorkspaceConfigured_AssignedButProviderMissingKey_False()
    {
        var p = new Workspace();
        var col = new ProviderModelPair { Id = "c1", ProviderName = "FakeProv", Model = "m" };
        p.AiConfig.Columns = new List<ProviderModelPair> { col };
        p.AiConfig.Assignments["Disambiguation"] = AbilityChain.Of("c1");
        SetProviderConfigs(p, new FakeProviderConfig { ApiKey = "" });

        Assert.IsFalse(WorkspaceManager.HasAnsweringModel(p, TestRuntimes.Providers));
    }

    // Workspace.ProviderConfigs is loaded from disk in production; set it directly here.
    private static void SetProviderConfigs(Workspace p, params IProviderConfig[] configs)
        => typeof(Workspace).GetProperty(nameof(Workspace.ProviderConfigs))!
            .SetValue(p, (IReadOnlyList<IProviderConfig>)configs);
}
