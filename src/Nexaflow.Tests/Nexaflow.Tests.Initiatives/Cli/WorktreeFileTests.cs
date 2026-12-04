using System;
using System.Collections.Generic;
using System.IO;
using LibGit2Sharp;
using Nexaflow.Services.Initiatives.Cli;
using Nexaflow.Services.Initiatives.Cli.Daemon;
using Nexaflow.Services.Initiatives.Product.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Initiatives.Cli;

/// <summary>
/// Which tree a worktree's files are read from: its own. A file its branch deleted is gone there, however many other trees
/// still hold it — never answered, nor edited, from the main checkout's copy as if it were the branch's. Moving a file's
/// last type out deleted it in the worktree, and <c>graph cat</c> went on printing the main checkout's copy, rebuilt graph
/// or not.
/// </summary>
[TestClass]
[CoversNode("initiatives-root-locator")]
[DoNotParallelize]
public class WorktreeFileTests
{
    private static readonly Signature Sig = new("Tester", "test@example.com", DateTimeOffset.Now);

    private readonly List<string> _temp = [];
    private string _main = "";
    private string _worktree = "";

    [TestInitialize]
    public void Setup()
    {
        _main = NewDir("nfi-wtfile-main-");
        Repository.Init(_main);
        Directory.CreateDirectory(Path.Combine(_main, "src"));
        File.WriteAllText(Path.Combine(_main, "src", "Gone.cs"), "namespace D;\npublic class Gone { }\n");
        File.WriteAllText(Path.Combine(_main, "src", "Kept.cs"), "namespace D;\npublic class Kept { }\n");
        File.WriteAllText(Path.Combine(_main, ".gitignore"), "/.product/\n");
        new ProductStore(_main).Initialize("Files");

        using (var repo = new Repository(_main))
        {
            Commands.Stage(repo, "*");
            repo.Commit("init", Sig, Sig, new CommitOptions());
        }

        _worktree = Path.Combine(NewDir("nfi-wtfile-wt-"), "tree");
        using (var repo = new Repository(_main))
            repo.Worktrees.Add("feature-files", _worktree, isLocked: false);

        // The branch deletes one file and changes the other.
        Directory.CreateDirectory(Path.Combine(_worktree, "src"));
        File.Delete(Path.Combine(_worktree, "src", "Gone.cs"));
        File.WriteAllText(Path.Combine(_worktree, "src", "Kept.cs"), "namespace D;\npublic class Kept { int _branch; }\n");
    }

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var dir in _temp)
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir, recursive: true);
            }
            catch { /* best-effort */ }
    }

    private string NewDir(string prefix)
    {
        var dir = Path.Combine(TestTemp.Root, prefix + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(dir);
        _temp.Add(dir);
        return dir;
    }

    /// <summary>Runs a verb as the daemon does, from <paramref name="from"/>, with what it printed. The console is the
    /// process's, which is why this class runs alone.</summary>
    private static (int Code, string Said, string Error) Run(string from, params string[] args)
    {
        var (output, error)    = (new StringWriter(), new StringWriter());
        var (wasOut, wasError) = (Console.Out, Console.Error);
        Console.SetOut(output);
        Console.SetError(error);
        try
        {
            using (RequestScope.Begin(output, error, from))
                return (Program.Execute(args), output.ToString(), error.ToString());
        }
        finally
        {
            Console.SetOut(wasOut);
            Console.SetError(wasError);
        }
    }

    [TestMethod]
    public void AFileTheBranchDeleted_IsGoneThere_AndSaysTheMainCheckoutHasIt()
    {
        var (code, said, error) = Run(_worktree, "graph", "cat", "file:src/Gone.cs");

        Assert.AreNotEqual(0, code, said);
        Assert.IsFalse(said.Contains("class Gone", StringComparison.Ordinal), "the main checkout's copy is not the branch's");
        StringAssert.Contains(error, "src/Gone.cs is not in this worktree");
        StringAssert.Contains(error, "--main reads it there");
    }

    [TestMethod]
    public void WithMain_TheMainCheckoutsCopyIsRead()
    {
        var (code, said, error) = Run(_worktree, "graph", "cat", "file:src/Gone.cs", "--main");

        Assert.AreEqual(0, code, error);
        StringAssert.Contains(said, "public class Gone");
    }

    [TestMethod]
    public void AFileTheBranchChanged_IsReadAsTheBranchHasIt()
    {
        var (code, said, error) = Run(_worktree, "graph", "cat", "file:src/Kept.cs");

        Assert.AreEqual(0, code, error);
        StringAssert.Contains(said, "int _branch;");
    }

    [TestMethod]
    public void AnEditToAFileTheBranchDeleted_IsRefused_AndTheMainCheckoutIsUntouched()
    {
        var (code, said, error) = Run(_worktree, "graph", "edit", "substitute", "file:src/Gone.cs",
                                      "--find", "class Gone", "--text", "class Changed", "--no-check");

        Assert.AreNotEqual(0, code, said);
        Assert.AreEqual("namespace D;\npublic class Gone { }\n", File.ReadAllText(Path.Combine(_main, "src", "Gone.cs")),
                        "an edit from the worktree never lands in another tree" + error);
    }
}
