namespace Nexaflow.Features.Projects.Model;

/// <summary>Where a plan stands. Only that it was agreed is kept; the rest follows from the backlog items it became.</summary>
public enum PlanState
{
    Draft,
    Agreed,
    UnderWay,
    Done,
}

/// <summary>A step of a plan: what becomes a backlog item when the plan is agreed.</summary>
public sealed record PlanStep(string Title, string Detail);

/// <summary>A plan for the project's work, written by the person and the assistant together. Its steps are the task-list lines of its
/// markdown.</summary>
public sealed class ProjectPlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;

    /// <summary>Markdown.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The backlog item it plans, or null for a plan of the project's own.</summary>
    public Guid? Item { get; set; }

    /// <summary>Who wrote it.</summary>
    public ProjectActor By { get; set; }

    public DateTime? Created { get; set; }
    public DateTime? Changed { get; set; }

    /// <summary>When the person agreed it, in UTC; null while it is a draft.</summary>
    public DateTime? Agreed { get; set; }

    /// <summary>
    /// The steps in <paramref name="text"/>: each task-list line that is not indented (<c>- [ ] …</c>), with the indented lines
    /// beneath it as its detail. A step already ticked is done, and is no step to take.
    /// </summary>
    public static IReadOnlyList<PlanStep> StepsIn(string text)
    {
        var steps  = new List<PlanStep>();
        var fenced = false;
        string? title = null;
        var detail = new List<string>();
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal)) fenced = !fenced;
            var isTask = !fenced && line.Length > 5 && line[0] is '-' or '*' or '+' && line[1] == ' ' && line[2] == '[' && line[4] == ']' && line[5] == ' ';
            if (!isTask && title is not null && (line.Length == 0 || line[0] is ' ' or '\t'))
            {
                detail.Add(line);
                continue;
            }
            Finish();
            if (isTask && line[3] == ' ') title = line[6..].Trim();
        }
        Finish();
        return steps;

        void Finish()
        {
            if (!string.IsNullOrWhiteSpace(title))
            {
                var indent = detail.Where(line => line.Trim().Length > 0).Select(line => line.Length - line.TrimStart().Length).DefaultIfEmpty(0).Min();
                steps.Add(new PlanStep(title, string.Join("\n", detail.Select(line => line.Length > indent ? line[indent..] : string.Empty)).Trim('\n')));
            }
            title = null;
            detail.Clear();
        }
    }
}
