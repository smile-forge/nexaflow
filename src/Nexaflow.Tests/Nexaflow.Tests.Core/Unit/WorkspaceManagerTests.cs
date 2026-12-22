using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Nexaflow.Shell;

using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Fixtures;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// Exercises every workspace write-to-disk action (clone, rename, delete, persist) end-to-end against a
/// temp <see cref="ConfigManager"/> base dir, asserting the bytes written read back as expected. Each test makes its own
/// configuration over a fresh base dir, and its own <see cref="WorkspaceManager"/> kept in it, as the session makes its own.
/// </summary>
[TestClass]
[CoversNode("workspaces")]
public class WorkspaceManagerTests
{
    private string _baseDir = string.Empty;

    /// <summary>The test's configuration, over its own base dir.</summary>
    private ConfigManager _config = null!;

    /// <summary>The saved list under test, made per test as the session makes its own.</summary>
    private WorkspaceManager _saved = null!;

    [TestInitialize]
    public void Setup()
    {
        _baseDir = Path.Combine(TestTemp.Root, "nexaflow-ws-" + Guid.NewGuid().ToString("N"));
        _config  = TestRuntimes.ConfigIn(_baseDir);
        _saved   = new WorkspaceManager(new WorkspacesConfig(), TestRuntimes.Providers, _config, TestRuntimes.LoggerFor<WorkspaceManager>());   // baseline: one default workspace
    }

    [TestCleanup]
    public void Teardown()
    {
        try { if (Directory.Exists(_baseDir)) Directory.Delete(_baseDir, recursive: true); }
        catch { /* best effort */ }
    }

    // Initialise the manager with a known set of workspaces (each carries its own on-disk folder under temp).
    private void InitWith(params Workspace[] workspaces) => _saved = TestRuntimes.SavedListIn(_config, workspaces);

    // Reads back the persisted workspaces list straight from disk to verify what SaveWorkspaces wrote.
    private WorkspacesConfig LoadPersisted()
    {
        var file = Directory.GetFiles(Path.Combine(_baseDir, "workcontexts"), "config_*.json").Single();
        return JsonSerializer.Deserialize<WorkspacesConfig>(File.ReadAllText(file))!;
    }

    // Skips disk-loading of shared services so a workspace's hand-set AiConfig/Persona survive into CloneWorkspace.
    private static void StubSharedServices(Workspace p)
        => typeof(Workspace).GetProperty(nameof(Workspace.Ribbon))!
        .SetValue(p, new WorkspaceRibbon(() => p.Dir));

    // ── UniqueWorkspaceName ──

    [TestMethod]
    public void UniqueWorkspaceName_AppendsSuffixOnCollision()
    {
        InitWith(new Workspace { Name = "Dev" });
        Assert.AreEqual("New",   _saved.UniqueWorkspaceName("New"));
        Assert.AreEqual("Dev 2", _saved.UniqueWorkspaceName("Dev"));
    }

    // ── CloneWorkspace ──

    [TestMethod]
    [CoversNode("ws-clone")]
    public void CloneWorkspace_CopiesConfig_RoundTrips_AndExcludesConversations()
    {
        var source = new Workspace { Name = "Source" };
        source.AiConfig.Columns.Add(new ProviderModelPair { Id = "c1", ProviderName = "Prov", Model = "m1" });
        source.AiConfig.Assignments["GeneralIntelligence"] = AbilityChain.Of("c1");
        source.Persona.Name         = "TestPersona";
        source.Persona.SystemPrompt = "Be brief.";
        InitWith(source);
        StubSharedServices(source);

        // A conversation in the source must NOT follow the clone.
        ConversationStore.Save(source.ConversationsDir,
            new ConversationRecord { Id = "conv", Title = "secret" });

        _saved.CloneWorkspace(source, "Clone");

        var destDir = WorkspaceManager.WorkspaceDir(_config, "Clone");

        var ai = new AiConfig();
        _config.LoadFrom(destDir, ai, ai.ConfigName);
        Assert.AreEqual(1,    ai.Columns.Count);
        Assert.AreEqual("c1", ai.Columns[0].Id);
        CollectionAssert.AreEqual(new[] { "c1" }, ai.Assignments["GeneralIntelligence"].ColumnIds.ToArray());

        var persona = new AiPersonaConfig();
        _config.LoadFrom(destDir, persona, persona.ConfigName);
        Assert.AreEqual("TestPersona", persona.Name);
        Assert.AreEqual("Be brief.",   persona.SystemPrompt);

        Assert.IsFalse(Directory.Exists(Path.Combine(destDir, "Conversations")),
            "Clone must not copy the source's conversations.");
    }

    // ── RenameWorkspace ──

    [TestMethod]
    public void RenameWorkspace_MovesDataFolder_AndPersistsNewName()
    {
        var p = new Workspace { Name = "Original" };
        InitWith(p);
        Directory.CreateDirectory(p.Dir);
        File.WriteAllText(Path.Combine(p.Dir, "marker.txt"), "payload");
        var oldDir = p.Dir;

        _saved.RenameWorkspace(p, "Renamed");

        Assert.AreEqual("Renamed", p.Name);
        Assert.IsFalse(Directory.Exists(oldDir), "Old folder should be gone after the move.");
        Assert.IsTrue(File.Exists(Path.Combine(p.Dir, "marker.txt")), "Data should follow the rename.");
        Assert.AreEqual("payload", File.ReadAllText(Path.Combine(p.Dir, "marker.txt")));

        CollectionAssert.AreEqual(new[] { "Renamed" }, LoadPersisted().Contexts.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void RenameWorkspace_SameName_StillPersists()
    {
        var p = new Workspace { Name = "Keep", Color = "#222222" };
        InitWith(p);

        _saved.RenameWorkspace(p, "Keep");   // no folder move, but must save

        var saved = LoadPersisted();
        Assert.AreEqual("Keep",    saved.Contexts.Single().Name);
        Assert.AreEqual("#222222", saved.Contexts.Single().Color);
    }

    [TestMethod]
    public void RenameWorkspace_AndItsRibbonAndConnections_AreSavedWhereItIsNow()
    {
        var p = new Workspace { Name = "Original" };
        InitWith(p);
        p.EnsureSharedServicesLoaded();
        p.Ribbon!.Save([new RibbonEntry { Label = "Before", PageKind = "Notes" }], by: this);
        var oldDir = p.Dir;

        _saved.RenameWorkspace(p, "Renamed");
        p.Ribbon.Save([new RibbonEntry { Label = "After", PageKind = "Notes" }], by: this);
        p.Connections!.Save(new ConnectionProfile("nas", "sftp", "NAS", "nas.local"));

        Assert.IsFalse(Directory.Exists(oldDir), "nothing is written under the name it had");
        Assert.AreEqual("After", new WorkspaceRibbon(() => p.Dir).Entries.Single().Label);
        Assert.AreEqual("nas", new WorkspaceConnections(() => p.Dir, _config, _config.Credentials).All.Single().Id);
    }

    // ── ApplyRows: the list as Options edits it ──

    /// <summary>A workspace with something in its folder that says whose it is.</summary>
    private static Workspace Marked(Workspace workspace)
    {
        Directory.CreateDirectory(workspace.Dir);
        File.WriteAllText(Path.Combine(workspace.Dir, "marker.txt"), workspace.Name);
        return workspace;
    }

    private static string MarkOf(Workspace workspace) => File.ReadAllText(Path.Combine(workspace.Dir, "marker.txt"));

    private static WorkspaceRow Row(Workspace saved, string? name = null) => new(name ?? saved.Name, saved.Color, saved.Icon, saved);

    private IReadOnlyList<Workspace> ApplyRows(params WorkspaceRow[] rows) => _saved.ApplyRows(rows, isShown: _ => false, close: _ => { });

    [TestMethod]
    public void ApplyRows_ARenamedRow_KeepsItsFolder_AndTheOrderIsTheRows()
    {
        var a = new Workspace { Name = "A" };
        var b = new Workspace { Name = "B" };
        InitWith(a, b);
        Marked(a);
        Marked(b);
        var oldDir = b.Dir;

        ApplyRows(Row(b, " Desk "), Row(a));

        Assert.AreEqual("Desk", b.Name);
        Assert.AreEqual("B", MarkOf(b), "its settings follow its name");
        Assert.IsFalse(Directory.Exists(oldDir));
        CollectionAssert.AreEqual(new[] { "Desk", "A" }, LoadPersisted().Contexts.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void ApplyRows_TwoThatSwapNames_EachKeepsItsOwnFolder()
    {
        var a = new Workspace { Name = "A" };
        var b = new Workspace { Name = "B" };
        InitWith(a, b);
        Marked(a);
        Marked(b);

        ApplyRows(Row(a, "B"), Row(b, "A"));

        Assert.AreEqual("A", MarkOf(a));
        Assert.AreEqual("B", MarkOf(b));
        Assert.AreEqual(2, Directory.GetDirectories(Path.Combine(_baseDir, "Contexts")).Length);
    }

    [TestMethod]
    public void ApplyRows_ARowTakingADeletedOnesName_KeepsItsOwnFolder_NotTheDeletedOnes()
    {
        var gone = new Workspace { Name = "Work" };
        var kept = new Workspace { Name = "Work 2" };
        InitWith(gone, kept);
        Marked(gone);
        Marked(kept);
        var closed = new List<Workspace>();

        _saved.ApplyRows([Row(kept, "Work")], isShown: _ => false, close: closed.Add);

        Assert.AreEqual("Work 2", MarkOf(kept));
        CollectionAssert.AreEqual(new[] { gone }, closed);
        Assert.AreSame(kept, _saved.Workspaces.Single());
        Assert.AreEqual(1, Directory.GetDirectories(Path.Combine(_baseDir, "Contexts")).Length, "what the deleted one kept is gone");
    }

    [TestMethod]
    public void ApplyRows_ACloneOfADeletedWorkspace_StillHasItsSettings()
    {
        var source = new Workspace { Name = "Source" };
        InitWith(source);
        StubSharedServices(source);
        source.Persona.Name = "TestPersona";

        var clone = _saved.ApplyRows([new WorkspaceRow("Clone", "#123456", "★", Saved: null, CloneOf: source)], isShown: _ => false, close: _ => { }).Single();

        var persona = new AiPersonaConfig();
        _config.LoadFrom(clone.Dir, persona, persona.ConfigName);
        Assert.AreEqual("TestPersona", persona.Name);
        Assert.AreEqual("#123456", clone.Color);
        Assert.AreSame(clone, _saved.Workspaces.Single());
    }

    [TestMethod]
    public void ApplyRows_AWorkspaceAWindowShows_IsNotDeleted()
    {
        var shown = new Workspace { Name = "Shown" };
        var other = new Workspace { Name = "Other" };
        InitWith(shown, other);

        _saved.ApplyRows([Row(other)], isShown: w => w == shown, close: _ => Assert.Fail("it is still in use"));

        CollectionAssert.Contains(_saved.Workspaces, shown);
    }

    [TestMethod]
    [DataRow(true, "A", "B")]
    [DataRow(false, "A", " a ")]
    [DataRow(false, "A", " ")]
    [DataRow(false, "A", "x/y")]
    [DataRow(false, "A", "dots.")]
    [DataRow(false, "A", WorkspaceManager.OrphanQuarantineDir)]
    public void AreUsableNames_EachAFoldersName_AndNoTwoTheSame(bool usable, string first, string second)
        => Assert.AreEqual(usable, WorkspaceManager.AreUsableNames([first, second]));

    [TestMethod]
    public void ApplyRows_WithANameThatCannotBeUsed_ChangesNothing()
    {
        var a = new Workspace { Name = "A" };
        var b = new Workspace { Name = "B" };
        InitWith(a, b);

        Assert.ThrowsExactly<ArgumentException>(() => ApplyRows(Row(a, "B"), Row(b)));

        Assert.AreEqual("A", a.Name);
    }

    // ── DeleteWorkspace ──

    [TestMethod]
    [CoversNode("ws-delete")]
    public void DeleteWorkspace_RemovesFolderConversations_AndList_AndPersists()
    {
        var keep   = new Workspace { Name = "Keep" };
        var doomed = new Workspace { Name = "Doomed" };
        InitWith(keep, doomed);

        ConversationStore.Save(doomed.ConversationsDir,
            new ConversationRecord { Id = "conv1", Title = "t" });
        Assert.IsTrue(Directory.Exists(doomed.Dir));

        Assert.IsTrue(_saved.DeleteWorkspace(doomed));

        Assert.IsFalse(Directory.Exists(doomed.Dir), "Folder + conversations must be deleted.");
        Assert.IsFalse(_saved.Workspaces.Contains(doomed));
        Assert.IsTrue(_saved.Workspaces.Contains(keep));
        CollectionAssert.AreEqual(new[] { "Keep" }, LoadPersisted().Contexts.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    [CoversNode("ws-delete")]
    public void DeleteWorkspace_LastRemaining_IsRefused()
    {
        var only = new Workspace { Name = "Only" };
        InitWith(only);
        Directory.CreateDirectory(only.Dir);

        Assert.IsFalse(_saved.DeleteWorkspace(only));
        Assert.IsTrue(Directory.Exists(only.Dir));
        Assert.IsTrue(_saved.Workspaces.Contains(only));
    }

    // ── RemoveWorkspace (Options batch path) ──

    [TestMethod]
    public void RemoveWorkspace_DeletesDataFolder_AndList()
    {
        var a = new Workspace { Name = "A" };
        var b = new Workspace { Name = "B" };
        InitWith(a, b);
        Directory.CreateDirectory(b.Dir);
        File.WriteAllText(Path.Combine(b.Dir, "x.txt"), "1");

        Assert.IsTrue(_saved.RemoveWorkspace(b));
        Assert.IsFalse(Directory.Exists(b.Dir));
        Assert.IsFalse(_saved.Workspaces.Contains(b));
    }

    // ── SaveWorkspaces ──

    [TestMethod]
    public void SaveWorkspaces_PersistsNameColourIcon()
    {
        InitWith(new Workspace { Name = "One", Color = "#111111", Icon = "A" });
        _saved.AddWorkspace("Two");

        _saved.SaveWorkspaces();

        var saved = LoadPersisted();
        CollectionAssert.AreEqual(new[] { "One", "Two" }, saved.Contexts.Select(c => c.Name).ToArray());
        var one = saved.Contexts.First(c => c.Name == "One");
        Assert.AreEqual("#111111", one.Color);
        Assert.AreEqual("A",       one.Icon);
    }

    [TestMethod]
    public void SaveWorkspaces_PersistsEveryStoredField_AndNothingRuntimeOnly()
    {
        var workspace = new Workspace
        {
            Name                   = "Dev",
            Color                  = "#ABCDEF",
            Icon                   = "\u25C6",
            SuppressSessionRestore = true,
            DefaultTabs            = [new DefaultTabDescriptor { PageKind = "Terminal", Pane = 1, IsActive = true }],
            LastSessionTabs        = [new DefaultTabDescriptor { PageKind = "Markdown", Title = "notes.md" }],
            LastWindowPlacement    = new WindowPlacement(new PixelRect(100, 80, 1500, 980), Maximized: true,
                                         new MonitorArea("dell", new PixelRect(1920, 0, 4480, 1440),
                                                         new PixelRect(1920, 0, 4480, 1400), IsPrimary: false)),
            IsInUse                = true,   // transient UI flag — must not reach the file
        };
        InitWith(workspace);

        _saved.SaveWorkspaces();

        var saved = LoadPersisted().Contexts.Single();
        Assert.AreEqual("Dev",      saved.Name);
        Assert.AreEqual("#ABCDEF",  saved.Color);
        Assert.AreEqual("\u25C6",   saved.Icon);
        Assert.IsTrue(saved.SuppressSessionRestore);
        Assert.AreEqual("Terminal", saved.DefaultTabs.Single().PageKind);
        Assert.AreEqual(1,          saved.DefaultTabs.Single().Pane);
        Assert.IsTrue(saved.DefaultTabs.Single().IsActive);
        Assert.AreEqual("Markdown", saved.LastSessionTabs?.Single().PageKind);
        Assert.AreEqual("notes.md", saved.LastSessionTabs?.Single().Title);
        Assert.AreEqual(workspace.LastWindowPlacement, saved.LastWindowPlacement, "monitor, rectangle and state come back whole");
        Assert.IsFalse(saved.IsInUse, "IsInUse marks a live row in the editor and is never persisted");
    }

    // ── A workspace list the app cannot run on ──

    [TestMethod]
    public void AWorkspaceListThatIsNotUsable_IsMadeUsable_RatherThanTakingTheAppDown()
    {
        // Everything a hand-edited or half-written workcontexts.json can hold that would otherwise throw:
        // the name is the data folder (Path.Combine on null), and startup indexes the first workspace.
        var config = new WorkspacesConfig
        {
            Contexts =
            [
                null!,
                new Workspace { Name = null!, Color = null!, Icon = "  " },
                new Workspace { Name = "  Dev  " },
                new Workspace { Name = "DEV" },                              // the same folder, case-insensitively
                new Workspace { Name = "Re:ports/Q1" },                      // not a folder name
                new Workspace
                {
                    Name = "Tabs", DefaultTabs = [null!], LastSessionTabs = [null!],
                    LastWindowPlacement = new WindowPlacement(new PixelRect(0, 0, 0, 0), false, null!),
                },
            ],
        };

        var names = config.Contexts.Select(c => c.Name).ToArray();
        CollectionAssert.AreEqual(new[] { "Default", "Dev", "DEV 2", "ReportsQ1", "Tabs" }, names);
        Assert.AreEqual(new Workspace().Color, config.Contexts[0].Color, "a blank colour would not bind to a brush");
        Assert.AreEqual(new Workspace().Icon,  config.Contexts[0].Icon);

        var tabs = config.Contexts.Single(c => c.Name == "Tabs");
        Assert.IsFalse(names.Contains("Re:ports/Q1"), "the characters a folder name cannot hold are dropped");
        Assert.AreEqual(0, tabs.DefaultTabs.Count, "an entry that is not there cannot open a tab");
        Assert.IsNull(tabs.LastSessionTabs, "and a session holding nothing is no offer at all");
        Assert.IsNull(tabs.LastWindowPlacement, "a placement with no size or monitor is never applied");

        // The folder for every surviving name resolves, which is what startup does before anything else.
        foreach (var workspace in config.Contexts)
            Assert.IsFalse(string.IsNullOrWhiteSpace(WorkspaceManager.WorkspaceDir(_config, workspace.Name)));

        _saved = new WorkspaceManager(config, TestRuntimes.Providers, _config, TestRuntimes.LoggerFor<WorkspaceManager>());
        Assert.AreEqual(5, _saved.Workspaces.Count);
    }

    [TestMethod]
    public void AnEmptyWorkspaceList_StillYieldsOne_BecauseStartupOpensTheFirst()
    {
        var config = new WorkspacesConfig { Contexts = [] };

        Assert.AreEqual(1, config.Contexts.Count);
        Assert.AreEqual("Default", config.Contexts[0].Name);
    }

    [TestMethod]
    public void AListThatCouldNotBeRead_IsRebuiltFromTheDataFolders_WithTheirContentsIntact()
    {
        // What is left after workcontexts.json is lost: the folders, each holding a workspace's notes,
        // conversations and settings, and a list that names none of them.
        var root = Path.Combine(_baseDir, "Contexts");
        Directory.CreateDirectory(Path.Combine(root, "Dev", "Conversations"));
        File.WriteAllText(Path.Combine(root, "Dev", "Conversations", "chat.json"), "{}");
        Directory.CreateDirectory(Path.Combine(root, "Research"));
        Directory.CreateDirectory(Path.Combine(root, WorkspaceManager.OrphanQuarantineDir, "Old"));

        var config = new WorkspacesConfig { Contexts = [new Workspace { Name = "Dev" }] };

        var recovered = WorkspaceManager.RecoverWorkspacesFromDataFolders(config, _config);

        CollectionAssert.AreEqual(new[] { "Research" }, recovered.ToArray(),
            "only a folder no entry names; the quarantine bin was put aside deliberately");
        CollectionAssert.AreEquivalent(new[] { "Dev", "Research" },
                                       config.Contexts.Select(c => c.Name).ToArray());
        Assert.IsTrue(File.Exists(Path.Combine(root, "Dev", "Conversations", "chat.json")),
            "the folders are read for their names and never touched");

        // And the recovered list is what a save then writes, so the recovery survives the session.
        _saved = new WorkspaceManager(config, TestRuntimes.Providers, _config, TestRuntimes.LoggerFor<WorkspaceManager>());
        _saved.SaveWorkspaces();
        CollectionAssert.AreEquivalent(new[] { "Dev", "Research" },
                                       LoadPersisted().Contexts.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void RecoveringAListThatNamesEveryFolder_ChangesNothing()
    {
        var root = Path.Combine(_baseDir, "Contexts");
        Directory.CreateDirectory(Path.Combine(root, "Dev"));
        var config = new WorkspacesConfig { Contexts = [new Workspace { Name = "Dev", Color = "#111111" }] };

        Assert.AreEqual(0, WorkspaceManager.RecoverWorkspacesFromDataFolders(config, _config).Count);
        Assert.AreEqual("#111111", config.Contexts.Single().Color, "a workspace already in the list is left alone");
    }

    // ── QuarantineOrphanedDataFolders ──

    private string QuarantineDir => Path.Combine(_baseDir, "Contexts", WorkspaceManager.OrphanQuarantineDir);

    [TestMethod]
    public void QuarantineOrphanedDataFolders_MovesUnreferenced_KeepsLive_WhenAuthoritative()
    {
        var keep = new Workspace { Name = "Keep" };
        InitWith(keep);
        Directory.CreateDirectory(keep.Dir);                        // referenced → survives

        var orphan = WorkspaceManager.WorkspaceDir(_config, "GhostFromReset"); // no matching workspace → quarantined
        Directory.CreateDirectory(orphan);
        File.WriteAllText(Path.Combine(orphan, "conv.json"), "{}");

        var moved = _saved.QuarantineOrphanedDataFolders(listIsAuthoritative: true);

        Assert.IsTrue(Directory.Exists(keep.Dir), "A live workspace's folder must never be moved.");
        Assert.IsFalse(Directory.Exists(orphan),  "An unreferenced folder must leave its original location.");
        CollectionAssert.AreEqual(new[] { "GhostFromReset" }, moved.ToArray());

        // Data is preserved, not deleted — it (and its contents) sit in the quarantine bin.
        var landed = Path.Combine(QuarantineDir, "GhostFromReset");
        Assert.IsTrue(Directory.Exists(landed));
        Assert.AreEqual("{}", File.ReadAllText(Path.Combine(landed, "conv.json")));
    }

    [TestMethod]
    public void QuarantineOrphanedDataFolders_PreservesInPlace_WhenListNotAuthoritative()
    {
        var keep = new Workspace { Name = "Keep" };
        InitWith(keep);

        var orphan = WorkspaceManager.WorkspaceDir(_config, "GhostFromReset");
        Directory.CreateDirectory(orphan);

        var moved = _saved.QuarantineOrphanedDataFolders(listIsAuthoritative: false);

        Assert.AreEqual(0, moved.Count);
        Assert.IsTrue(Directory.Exists(orphan),
            "A defaulted/untrusted list must never move folders — every folder looks orphaned then.");
        Assert.IsFalse(Directory.Exists(QuarantineDir));
    }

    [TestMethod]
    public void QuarantineOrphanedDataFolders_NoOp_WhenAllFoldersReferenced()
    {
        var a = new Workspace { Name = "A" };
        var b = new Workspace { Name = "B" };
        InitWith(a, b);
        Directory.CreateDirectory(a.Dir);
        Directory.CreateDirectory(b.Dir);

        var moved = _saved.QuarantineOrphanedDataFolders(listIsAuthoritative: true);

        Assert.AreEqual(0, moved.Count);
        Assert.IsTrue(Directory.Exists(a.Dir));
        Assert.IsTrue(Directory.Exists(b.Dir));
        Assert.IsFalse(Directory.Exists(QuarantineDir));
    }

    [TestMethod]
    public void QuarantineOrphanedDataFolders_SkipsBin_AndDeDupesNameCollision()
    {
        var keep = new Workspace { Name = "Keep" };
        InitWith(keep);

        // A prior quarantine already holds a "Ghost"; a fresh orphan of the same name must not collide.
        Directory.CreateDirectory(Path.Combine(QuarantineDir, "Ghost"));
        var orphan = WorkspaceManager.WorkspaceDir(_config, "Ghost");
        Directory.CreateDirectory(orphan);

        var moved = _saved.QuarantineOrphanedDataFolders(listIsAuthoritative: true);

        CollectionAssert.AreEqual(new[] { "Ghost" }, moved.ToArray());
        Assert.IsFalse(Directory.Exists(orphan));
        Assert.IsTrue(Directory.Exists(Path.Combine(QuarantineDir, "Ghost")),     "Pre-existing bin entry untouched.");
        Assert.IsTrue(Directory.Exists(Path.Combine(QuarantineDir, "Ghost (2)")), "Collision gets a suffixed slot.");
    }

    // ── Standby runtimes (the window a resident app keeps ready) ──
}
