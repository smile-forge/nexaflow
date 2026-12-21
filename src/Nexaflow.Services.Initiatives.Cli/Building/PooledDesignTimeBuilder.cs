using Nexaflow.Syntax.Compiler;

namespace Nexaflow.Services.Initiatives.Cli.Building;

/// <summary>
/// Design-time builds — what the compile host asks to learn a project's compiler arguments — on the resident process's
/// workers rather than in an MSBuild started cold for each: a quarter of a second where a process of its own takes a
/// second, and a fresh working tree asks it of every project it loads.
/// <para>
/// The pool it is handed is the design-time one, not the one <c>nfi build</c> uses: an edit check waits on its answer,
/// and must not queue behind a build of the same tree that takes minutes.
/// </para>
/// </summary>
internal sealed class PooledDesignTimeBuilder(BuildPool pool, string codeRoot) : IDesignTimeBuilder
{
    public IReadOnlyList<(IReadOnlyList<string>? Args, string? Error)> CommandLinesOf(IReadOnlyList<string> csprojs, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(DesignTimeRequest.Deadline);

        var report = pool.Build(new BuildOrder(codeRoot, csprojs, [DesignTimeRequest.Target], DesignTimeRequest.Properties,
                                               Restore: false) { Items = [DesignTimeRequest.CommandLineItem] },
                                deadline.Token);

        if (report.Problem is { } problem)
        {
            // The build as a whole did not happen, which one project hanging is enough to do: asked alone, the others answer.
            if (csprojs.Count > 1 && !cancellation.IsCancellationRequested)
                return [.. csprojs.Select(csproj => CommandLinesOf([csproj], cancellation)[0])];

            var why = cancellation.IsCancellationRequested ? "cancelled"
                    : deadline.IsCancellationRequested ? $"its design-time build took over {DesignTimeRequest.Deadline.TotalMinutes:F0} minutes"
                    : problem;
            return [.. csprojs.Select(_ => ((IReadOnlyList<string>?)null, (string?)why))];
        }

        var built = report.Projects.ToDictionary(p => p.Project, StringComparer.OrdinalIgnoreCase);
        return [.. csprojs.Select(csproj => Answer(csproj, built.GetValueOrDefault(csproj), report, alone: csprojs.Count == 1))];
    }

    private (IReadOnlyList<string>? Args, string? Error) Answer(string csproj, BuiltProject? built, BuildReport report, bool alone)
    {
        if (built is not { Succeeded: true })
            return (null, report.Diagnostics.FirstOrDefault(d => d.Severity == "error" && (alone || IsAbout(d, csproj))) is { } error
                ? $"{error.File}({error.Line},{error.Column}): error {error.Code}: {error.Message}"
                : "its design-time build failed");

        return built.Items?.GetValueOrDefault(DesignTimeRequest.CommandLineItem) is { Count: > 0 } args
            ? (args, null)
            : (null, "its design-time build produced no compiler command line");
    }

    private bool IsAbout(BuildDiagnostic diagnostic, string csproj) =>
        diagnostic.Project.Length > 0
        && string.Equals(Path.GetFullPath(diagnostic.Project, codeRoot), Path.GetFullPath(csproj), StringComparison.OrdinalIgnoreCase);
}
