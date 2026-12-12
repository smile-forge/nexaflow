using LibGit2Sharp;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A repository of the test's own for the Git viewlet: a tagged release, a file moved since, a merged pull request, a branch not
/// yet merged, a linked worktree, a stash, and work of each kind not yet committed. Its one remote is a folder beside it, which is
/// no forge: nothing is asked of a network.
/// </summary>
internal static class GitFixture
{
    /// <summary>The subject of the commit that added a second widget, after the release.</summary>
    public const string SecondSubject = "Add a gadget to the list";

    public const string StashMessage = "half-done sprockets";

    /// <summary>The repository's folder, its linked worktree a folder beside it.</summary>
    public static string Create()
    {
        var parent = TestTemp.CreateSubdirectory("agent-git-").FullName;
        var folder = Path.Combine(parent, "widgets");
        Repository.Init(folder);

        using var repo = new Repository(folder);
        repo.Refs.UpdateTarget("HEAD", "refs/heads/main");   // whatever this machine calls a first branch

        Write(folder, "widgets.txt", "alpha\n");
        Write(folder, "notes.txt", "Widgets come in boxes.\nEach box holds ten of them.\nEvery box is blue.\n");
        Commit(repo, "Add the widget list", "widgets.txt", "notes.txt");
        repo.ApplyTag("v1.0.0");

        Directory.CreateDirectory(Path.Combine(folder, "docs"));
        File.Move(Path.Combine(folder, "notes.txt"), Path.Combine(folder, "docs", "notes.txt"));
        Write(folder, "widgets.txt", "alpha\ngadget\n");
        Commit(repo, SecondSubject, "widgets.txt", "notes.txt", "docs/notes.txt");

        var main = repo.Head;
        Commands.Checkout(repo, repo.CreateBranch("feature/polish"));
        Write(folder, "polish.txt", "shine\n");
        Commit(repo, "Polish the widgets", "polish.txt");
        Commands.Checkout(repo, main);
        repo.Merge(repo.Branches["feature/polish"], Ada(), new MergeOptions { FastForwardStrategy = FastForwardStrategy.NoFastForward, CommitOnSuccess = false });
        repo.Commit("Merge pull request #7 from contoso/feature/polish\n\nPolish the widgets", Ada(), Ada());

        main = repo.Head;
        Commands.Checkout(repo, repo.CreateBranch("feature/paint"));
        Write(folder, "paint.txt", "red\n");
        Commit(repo, "Paint the widgets", "paint.txt");
        Commands.Checkout(repo, main);

        repo.Worktrees.Add("held", Path.Combine(parent, "held"), isLocked: false);

        Write(folder, "widgets.txt", "alpha\ngadget\nsprocket\n");
        repo.Stashes.Add(Ada(), StashMessage);

        Write(folder, "new.txt", "fresh\n");
        Commands.Stage(repo, "new.txt");
        Write(folder, "widgets.txt", "alpha\ngadget\ncog\n");
        Write(folder, "scratch.txt", "notes to self\n");

        repo.Network.Remotes.Add("origin", Path.Combine(parent, "upstream.git"));
        return folder;
    }

    /// <summary>What the repository holds that a tool could change: where HEAD stands, its branches, and each file's state.</summary>
    public static string State(string folder)
    {
        using var repo = new Repository(folder);
        return string.Join('\n', [
            $"HEAD {repo.Head.FriendlyName} {repo.Head.Tip.Sha}",
            .. repo.Branches.Select(branch => $"{branch.FriendlyName} {branch.Tip.Sha}"),
            .. repo.RetrieveStatus().Select(entry => $"{entry.FilePath} {entry.State}"),
            $"stashes {repo.Stashes.Count()}",
        ]);
    }

    private static Signature Ada() => new("Ada Contoso", "ada@contoso.test", DateTimeOffset.Now);

    private static void Write(string folder, string file, string text) => File.WriteAllText(Path.Combine(folder, file), text);

    private static void Commit(Repository repo, string message, params string[] files)
    {
        foreach (var file in files) Commands.Stage(repo, file);
        repo.Commit(message, Ada(), Ada());
    }
}
