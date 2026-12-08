using System.Diagnostics;
using Nexaflow.Features.Dotnet.Services;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Dotnet.Models;

/// <summary>
/// A folder holding .NET targets, and the <c>dotnet</c> that works on them: the solutions and projects found in it, the projects a
/// solution could run and the one remembered for it, the verbs run against a target, and the packages a target has updates for.
/// Nothing here is shown or decides what is shown — the viewlet's view-model stands over it, and the assistant's tools reach it
/// through that.
/// </summary>
public sealed class DotnetFolder
{
    /// <summary>The location's host the folder is on, which runs every <c>dotnet</c> command; null for a folder of this PC.</summary>
    private readonly IProgramHost? _host;

    /// <param name="files">The file system the folder is named in: a folder on a location is read through the Windows folder
    /// showing it and built by the location's host.</param>
    /// <param name="folderPath">The folder, as browsed.</param>
    public DotnetFolder(IVirtualFileSystem files, string folderPath)
    {
        FolderPath = folderPath;
        _host      = files.GetProgramHost(folderPath);
        Targets    = DotnetTargetScanner.Scan(files.ResolveOnDisk(folderPath) ?? folderPath);
    }

    /// <summary>The folder, as browsed — the working directory every verb runs in.</summary>
    public string FolderPath { get; }

    /// <summary>The solutions and projects directly in the folder, solutions first.</summary>
    public IReadOnlyList<DotnetTarget> Targets { get; }

    /// <summary>The target a verb acts on until someone picks another: a solution when there is one, else the first project.</summary>
    public DotnetTarget? PreferredTarget => Targets.FirstOrDefault(t => t.IsSolution) ?? Targets.FirstOrDefault();

    /// <summary>The target whose display name is <paramref name="name"/>, ignoring case; null when none is.</summary>
    public DotnetTarget? FindTarget(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? null
            : Targets.FirstOrDefault(t => string.Equals(t.DisplayName, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The projects of <paramref name="target"/> that <c>dotnet run</c> could launch: none when it is a project, which is
    /// its own run target, or nothing.</summary>
    public IReadOnlyList<DotnetTarget> RunnableProjectsOf(DotnetTarget? target) =>
        target is { IsSolution: true } ? SolutionReader.RunnableProjects(target.Path) : [];

    /// <summary>The project a solution runs: the one last chosen for it while that is still one of <paramref name="runnable"/>,
    /// else the best guess, the first of them.</summary>
    public DotnetTarget? StartupProjectOf(DotnetTarget? solution, IReadOnlyList<DotnetTarget> runnable)
    {
        if (solution is { IsSolution: true } && StartupProjectCache.TryGet(solution.Path, out var stored)
            && runnable.FirstOrDefault(p => string.Equals(p.Path, stored, StringComparison.OrdinalIgnoreCase)) is { } remembered)
            return remembered;

        return runnable.FirstOrDefault();
    }

    /// <summary>Remembers that <paramref name="project"/> is what <paramref name="solution"/> runs — a pick someone made, never a
    /// guess, which remembered would freeze.</summary>
    public void RememberStartupProject(DotnetTarget solution, DotnetTarget project) =>
        StartupProjectCache.Store(solution.Path, project.Path);

    /// <summary>Runs <c>dotnet <paramref name="verb"/></c> against <paramref name="target"/> in the folder, on the host the folder
    /// is on, telling <paramref name="onLine"/> each line it writes. Cancelling kills the process tree.</summary>
    public Task<DotnetCli.Result> RunAsync(string verb, DotnetTarget target, IProgress<string>? onLine, CancellationToken ct) =>
        DotnetCli.RunAsync(verb, target, FolderPath, _host, onLine, ct);

    /// <summary>The updates <paramref name="target"/>'s packages had when last checked, if that was recent enough to stand.</summary>
    public bool TryRecentUpdates(DotnetTarget target, out IReadOnlyList<NugetUpdateChecker.PackageUpdate> updates) =>
        NugetCheckCache.TryGet(target.Path, out updates);

    /// <summary>A background check of <paramref name="target"/>'s packages, for the shell to run and report.</summary>
    public NugetUpdateCheckTask UpdateCheckOf(DotnetTarget target) => new(target, _host);

    /// <summary>Keeps what a check of <paramref name="target"/> found, so the next visit within a day need not ask again.</summary>
    public void RememberUpdates(DotnetTarget target, IReadOnlyList<NugetUpdateChecker.PackageUpdate> updates) =>
        NugetCheckCache.Store(target.Path, updates);

    /// <summary>Checks <paramref name="target"/>'s packages now, whatever was found before, and keeps the answer when the check
    /// could run — a target not yet restored answers nothing, which is not kept.</summary>
    public async Task<IReadOnlyList<NugetUpdateChecker.PackageUpdate>> CheckUpdatesAsync(DotnetTarget target, CancellationToken ct)
    {
        var result = await NugetUpdateChecker.CheckAsync(target, _host, ct);
        if (result.Checked)
            RememberUpdates(target, result.Updates);
        return result.Updates;
    }

    /// <summary>Opens <paramref name="target"/> with the app Windows has for it — Visual Studio for a solution, say. Throws when
    /// nothing can.</summary>
    public static void Open(DotnetTarget target) =>
        Process.Start(new ProcessStartInfo(target.Path) { UseShellExecute = true })?.Dispose();
}
