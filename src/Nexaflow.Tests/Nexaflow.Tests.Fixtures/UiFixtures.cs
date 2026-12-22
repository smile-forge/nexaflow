using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// Builds the on-disk material the UI journeys open. It lives here, and is invoked by the suite that owns
/// each format as part of that suite's normal run, because a journey must not construct its own input: the
/// journeys reference nothing but the built application, and anything they had to build would mean linking
/// the very assembly they are supposed to drive through its UI.
/// <para>
/// Everything below is written with the BCL, or — where a real tool is unavoidable — the command line.
/// A fixture that needs a product library to write it (a disk image needs DiscUtils) is built by the suite
/// that already references it, into the same <c>ui</c> corpus folder.
/// </para>
/// </summary>
public static class UiFixtures
{
    /// <summary>The corpus subtree the journeys look in.</summary>
    public static string Root => TestSampleData.Path("ui");

    // ── Projects ──────────────────────────────────────────────────────────────

    public static string ProjectsRoot => Path.Combine(Root, "projects");
    public static string ProjectsActive => Path.Combine(ProjectsRoot, "_projects");
    public static string ProjectsAlpha => Path.Combine(ProjectsActive, "Alpha");

    /// <summary>
    /// A project directory (active + shelf) with a couple of v2 <c>.project</c> files, and the
    /// workspace-scoped config that makes the feature launch <b>enabled</b> — so the real UI (list, buckets,
    /// detail, viewlet) renders instead of the disabled placeholder.
    /// <para>
    /// The config is written as <c>config_0.0.0.1.json</c> rather than under the feature's current version.
    /// ConfigManager migrates the newest <i>older</i> file forward, so any low version loads — which is why
    /// this needs no reference to the assembly that owns the config, and why the fixture does not go stale
    /// when that assembly's version bumps.
    /// </para>
    /// </summary>
    public static void SeedProjects()
    {
        var shelf = Path.Combine(ProjectsRoot, "_shelf");
        var archive = Path.Combine(ProjectsRoot, "_archive");

        Directory.CreateDirectory(archive);
        const string alpha = "a1fa0000-0000-0000-0000-000000000001";
        WriteProject(ProjectsAlpha, alpha, "Alpha", "The alpha project.", ("First task", "NotStarted"), ("Task under way", "AwaitingDesign"));
        WriteProject(Path.Combine(shelf, "Gamma"), "a1fa0000-0000-0000-0000-000000000002", "Gamma", "A shelved project.", ("First task", "NotStarted"));

        // A conversation started from Alpha, which its overview lists.
        var talk = Directory.CreateDirectory(Path.Combine(ProjectsRoot, "Contexts", "Default", "Conversations", "projects-journey")).FullName;
        File.WriteAllText(Path.Combine(talk, "analysis.json"),
            """{ "Summary": "How to go about it.", "KeyDecisionPoints": [ "Journey: start with the reader", "Journey: leave the writer" ] }""");
        File.WriteAllText(Path.Combine(talk, "conversation.json"), $$"""
        {
          "Id": "projects-journey",
          "StartedAt": "2026-01-02T09:00:00",
          "Title": "Plan: Task under way",
          "Messages": [],
          "Origin": { "Kind": "project", "Id": "{{alpha}}" }
        }
        """);

        // Only the Contexts subtree is staged into a test's throwaway config dir; the project folders stay
        // here, so the config points at them. The paths are anchored on RootToken rather than written out:
        // the corpus is reached at a different absolute path wherever the journeys run (Windows Sandbox maps
        // the checkout elsewhere), and staging resolves the token against the root it finds there.
        var cfgDir = Path.Combine(ProjectsRoot, "Contexts", "Default", "projects");
        Directory.CreateDirectory(cfgDir);

        // BacklogStatuses is omitted so the ctor-seeded nine survive (ConfigManager populates the existing
        // instance in place, keeping properties absent from the JSON).
        var json = $$"""
        {
          "EnableProjects": true,
          "ProjectDirectory": {{Str(AnchoredOnRoot(ProjectsActive))}},
          "ShelfDirectory": {{Str(AnchoredOnRoot(shelf))}},
          "ArchiveDirectory": {{Str(AnchoredOnRoot(archive))}}
        }
        """;
        File.WriteAllText(Path.Combine(cfgDir, "config_0.0.0.1.json"), json);
    }

    /// <summary>A project as its <c>.nf</c> folder keeps it, made afresh. Its ids are fixed, so seeding again writes the same files.</summary>
    private static void WriteProject(string folder, string id, string name, string description, params (string Title, string Status)[] items)
    {
        var store = Path.Combine(folder, ".nf");
        if (Directory.Exists(store)) Directory.Delete(store, recursive: true);
        File.Delete(Path.Combine(Directory.CreateDirectory(folder).FullName, ".project"));

        var itemsFolder = Directory.CreateDirectory(Path.Combine(store, "items")).FullName;
        var json = $$"""
        {
          "SchemaVersion": 3,
          "Id": "{{id}}",
          "Name": {{Str(name)}},
          "Description": {{Str(description)}},
          "CompletionCriteria": [ { "Text": "ships", "Status": "Should" } ]
        }
        """;
        File.WriteAllText(Path.Combine(store, "project.json"), json);
        for (var i = 0; i < items.Length; i++)
            File.WriteAllText(Path.Combine(itemsFolder, $"00000000-0000-0000-0000-{i + 1:D12}.md"),
                              $"---\ntitle: {items[i].Title}\nstatus: {items[i].Status}\nrank: {(i + 1) * 1024}\n---\ndo it");
    }

    // ── Git ───────────────────────────────────────────────────────────────────

    public static string GitRepo => Path.Combine(Root, "git-repo");

    /// <summary>
    /// A real repository with one commit, a second branch and an uncommitted file — so the Git viewlet's
    /// branch picker has a choice and its status line renders counts rather than "clean". Driven through the
    /// <c>git</c> command line, which produces a genuine repository without linking the library the feature
    /// reads it with. Rebuilt from scratch each time, so a journey that dirties it cannot poison the next run.
    /// </summary>
    public static void SeedGitRepo()
    {
        Delete(GitRepo);
        Directory.CreateDirectory(GitRepo);
        File.WriteAllText(Path.Combine(GitRepo, "readme.md"), "# journey");

        Git("init", "--initial-branch=main");
        Git("config", "user.name", "Tester");
        Git("config", "user.email", "test@example.com");
        Git("config", "commit.gpgsign", "false");
        Git("add", "--all");
        Git("commit", "-m", "initial");
        Git("branch", "feature/journey");

        File.WriteAllText(Path.Combine(GitRepo, "scratch.txt"), "untracked");
    }

    private static void Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = GitRepo,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi)
            ?? throw new InvalidOperationException("git could not be started — is it on PATH?");
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();

        if (p.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed ({p.ExitCode}): {stderr}");
    }

    // ── Disk images ───────────────────────────────────────────────────────────

    /// <summary>Where the disk-image journey looks. Written by the suite that references DiscUtils.</summary>
    public static string DiskFolder => Path.Combine(Root, "disk");

    // ── Product ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The seeded product the Product journey opens — a copy of it, since the journey edits the tree. Written by
    /// ProductUiFixtureTests in Tests.Features, the suite that references ProductStore.
    /// </summary>
    public static string ProductRoot => Path.Combine(Root, "product");

    /// <summary>A product with no nodes — the only state that offers "Add root node".</summary>
    public static string ProductEmptyRoot => Path.Combine(Root, "product-empty");

    // ── Shared ────────────────────────────────────────────────────────────────

    /// <summary>Deletes a fixture folder, clearing the read-only bit git sets on objects under .git.</summary>
    public static void Delete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
        catch { /* best-effort temp cleanup */ }
    }

    /// <summary>Stands for <see cref="Root"/> inside a staged fixture file, so the file does not record where the corpus
    /// happened to be built — a config seeded on the host has to open the same folders inside Windows Sandbox.</summary>
    public const string RootToken = "{ui-fixture-root}";

    /// <summary>The path with its leading <see cref="Root"/> replaced by <see cref="RootToken"/>.</summary>
    private static string AnchoredOnRoot(string path) => RootToken + path[Root.Length..];

    /// <summary>Staged JSON text with <see cref="RootToken"/> replaced by the root the corpus is at now, escaped as
    /// a JSON string body — the anchored paths sit inside string literals.</summary>
    public static string ResolveRootInJson(string json) =>
        json.Replace(RootToken, JsonEncodedText.Encode(Root).ToString(), StringComparison.Ordinal);

    /// <summary>JSON-encodes a string (quoted + escaped) — needed for Windows paths with backslashes.</summary>
    private static string Str(string s) => JsonSerializer.Serialize(s);
}
