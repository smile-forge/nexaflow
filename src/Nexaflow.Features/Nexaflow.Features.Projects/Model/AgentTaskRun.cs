namespace Nexaflow.Features.Projects.Model;

/// <summary>How a run of a task stands. Kept in its file by name, so a name here is never changed.</summary>
public enum TaskRunState
{
    Running,

    /// <summary>It asked something and does nothing until it is answered.</summary>
    Waiting,

    Finished,

    /// <summary>The person stopped it.</summary>
    Stopped,

    /// <summary>It used up its time or its steps.</summary>
    LimitReached,

    /// <summary>No model answered, or something went wrong.</summary>
    Failed,

    /// <summary>Nexaflow closed while it ran.</summary>
    Interrupted,
}

/// <summary>A call the run made, and what came of it in a line.</summary>
public sealed record TaskRunCall(DateTime At, string Tool, string Summary, bool Failed);

/// <summary>A call the run asks to make: the tool, and what it was given.</summary>
public sealed record TaskAskedCall(string Tool, string Arguments);

/// <summary>What the run asks the person: why, in its own words, and the calls it would make.</summary>
public sealed record TaskQuestion(DateTime At, string Why, IReadOnlyList<TaskAskedCall> Calls);

/// <summary>One run of a task, from its start to its end: what the person reviews.</summary>
public sealed class AgentTaskRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Task { get; set; }

    /// <summary>The task's title as it stood.</summary>
    public string Title { get; set; } = string.Empty;

    public TaskRunState State { get; set; }
    public DateTime Started { get; set; }
    public DateTime? Ended { get; set; }

    /// <summary>How long it has worked, in seconds, waiting left out.</summary>
    public int Worked { get; set; }

    public int Steps { get; set; }

    /// <summary>What it said when it ended, in markdown; or why it failed.</summary>
    public string Report { get; set; } = string.Empty;

    /// <summary>What it waits to be told, or null.</summary>
    public TaskQuestion? Question { get; set; }

    /// <summary>Every call it made, in order.</summary>
    public List<TaskRunCall> Calls { get; set; } = [];

    /// <summary>The project's files created or changed while it ran, by their paths in the project's folder — whoever changed them.</summary>
    public List<string> Files { get; set; } = [];

    /// <summary>The person has looked it over.</summary>
    public bool Reviewed { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsLive => State is TaskRunState.Running or TaskRunState.Waiting;

    /// <summary>Waits for the person: to be answered, or to be looked over.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsPerson => State == TaskRunState.Waiting || (!IsLive && !Reviewed);
}
