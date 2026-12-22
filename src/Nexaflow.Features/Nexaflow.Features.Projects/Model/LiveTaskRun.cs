using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A task being run: it stands where the person would, answering what the assistant asks from the task's mandate, or holding the work
/// until the person answers. It counts what the run uses and stops it at its limits, and keeps the run's record on disk as it goes.
/// </summary>
public sealed class LiveTaskRun : IAIResponseHandler
{
    /// <summary>The share of its time or steps after which the run is told to finish.</summary>
    private const double NearlyUsed = 0.8;

    /// <summary>How much of a call's arguments a question shows.</summary>
    private const int ArgumentsShown = 600;

    /// <summary>Tools of a run's own that never ask, beside those of its page.</summary>
    private static readonly string[] _unasked = ["file_tools", "show_edits", "get_client_commands"];

    private readonly AgentTask _task;
    private readonly AgentTasks _tasks;
    private readonly IShellServices _shell;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<string> _allowedNow = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<IClientTool> _pageTools = [];
    private TaskCompletionSource<bool>? _answer;
    private TaskRunState? _endAs;
    private bool _toldToFinish;

    internal LiveTaskRun(AgentTask task, AgentTasks tasks, IShellServices shell, DateTime now)
    {
        (_task, _tasks, _shell) = (task, tasks, shell);
        Record = new AgentTaskRun { Task = task.Id, Title = task.Title, Started = now, State = TaskRunState.Running };
    }

    /// <summary>The run's record as it stands.</summary>
    public AgentTaskRun Record { get; }

    /// <summary>What it is doing now, in a line.</summary>
    public string Doing { get; private set; } = string.Empty;

    /// <summary>The run changed. Raised on the UI thread.</summary>
    public event Action? Changed;

    public int? StepLimit => _task.Steps;

    /// <summary>Signalled once the run is to stop.</summary>
    internal CancellationToken Stopping => _stop.Token;

    /// <summary>Runs the task over <paramref name="page"/> to its end, however it ends.</summary>
    internal async Task RunAsync(IAIService ai, TaskPage page, TimeProvider clock)
    {
        _pageTools = page.GetClientTools();
        Keep();
        var ticks = _shell.CreateUiTimer(TimeSpan.FromSeconds(1), Tick);
        ticks.Start();
        try
        {
            var reply = await ai.RunAgentAsync(page, _task.Text, includeContext: true, this, _stop.Token);
            lock (_gate)
            {
                if (reply?.Text is { Length: > 0 } text) Record.Report = text;
                Record.State = _endAs ?? (reply is null ? TaskRunState.Failed : Record.Steps >= _task.Steps ? TaskRunState.LimitReached : TaskRunState.Finished);
            }
        }
        catch (OperationCanceledException) { Record.State = _endAs ?? TaskRunState.Stopped; }
        catch (Exception ex) { (Record.State, Record.Report) = (TaskRunState.Failed, ex.Message); }   // whatever failed, the run ends and says so
        finally { ticks.Stop(); }

        Record.Question = null;
        Record.Ended    = clock.GetUtcNow().UtcDateTime;
        Record.Files    = [.. await Task.Run(() => _tasks.FilesChangedSince(Record.Started))];
        Keep();
    }

    /// <summary>Stops the run where it is.</summary>
    public void Stop() => End(TaskRunState.Stopped);

    /// <summary>Ends a run that could not be begun, saying why.</summary>
    internal void Fail(string why)
    {
        if (!Record.IsLive) return;
        (Record.State, Record.Report, Record.Ended) = (TaskRunState.Failed, why, DateTime.UtcNow);
        Keep();
    }

    /// <summary>Answers what the run waits on: whether it may, and <paramref name="always"/> for the rest of the run.</summary>
    public void Answer(bool allow, bool always = false)
    {
        TaskCompletionSource<bool>? waiting;
        lock (_gate)
        {
            if (Record.Question is not { } asked) return;
            if (allow && always) foreach (var call in asked.Calls) _allowedNow.Add(call.Tool);
            Record.Question = null;
            Record.State    = TaskRunState.Running;
            (waiting, _answer) = (_answer, null);
        }
        Keep();
        waiting?.TrySetResult(allow);
    }

    private void End(TaskRunState state)
    {
        lock (_gate)
        {
            if (_endAs is not null || !Record.IsLive) return;
            _endAs = state;
        }
        _stop.Cancel();
    }

    private void Tick()
    {
        if (Record.State != TaskRunState.Running) return;
        Record.Worked++;
        if (Record.Worked >= _task.Minutes * 60) End(TaskRunState.LimitReached);
        Changed?.Invoke();
    }

    /// <summary>Writes the record and tells who shows it. A run whose record cannot be kept is stopped: nobody could review it.</summary>
    private void Keep()
    {
        try { lock (_gate) _tasks.Save(Record); }
        catch (ProjectFileException ex)
        {
            Record.Report = ex.Reason;
            End(TaskRunState.Failed);
        }
        _ = _shell.RunOnUiAsync(() => Changed?.Invoke());
    }

    // ── What the assistant asks of whoever it works for ──

    public async Task<bool> RequestToolBatchApprovalAsync(string explanationMarkdown, IReadOnlyList<ToolCall> batch, CancellationToken ct)
    {
        var asked = batch.Where(Asks).ToList();
        if (asked.Count == 0) return true;

        TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _answer         = answer;
            Record.State    = TaskRunState.Waiting;
            Record.Question = new TaskQuestion(DateTime.UtcNow, explanationMarkdown.Trim(), [.. asked.Select(call => new TaskAskedCall(call.Tool, Shown(call)))]);
        }
        Keep();
        Asked?.Invoke();
        return await answer.Task.WaitAsync(ct);
    }

    /// <summary>The run has asked the person something.</summary>
    internal event Action? Asked;

    /// <summary>Whether a call is the person's to answer: it asks first, and neither the task nor an answer before allows it.</summary>
    private bool Asks(ToolCall call)
    {
        if (TaskMandate.Covers(_task.May, call.Tool) || _allowedNow.Contains(call.Tool) || _unasked.Contains(call.Tool, StringComparer.OrdinalIgnoreCase)) return false;
        return _pageTools.FirstOrDefault(tool => string.Equals(tool.Name, call.Tool, StringComparison.OrdinalIgnoreCase)) is not { } known
            || known.SafetyOf(call.Arguments) == ToolSafety.RequiresApproval;
    }

    private static string Shown(ToolCall call)
    {
        var text = string.Join("\n", call.Arguments.Select(one => $"{one.Key}: {one.Value}"));
        return text.Length <= ArgumentsShown ? text : text[..ArgumentsShown] + "…";
    }

    /// <summary>Never: a plan approved lets every later call run unasked, past what the task may do.</summary>
    public Task<bool> RequestPlanApprovalAsync(ClientPlan plan, CancellationToken ct) => Task.FromResult(false);

    public void OnToolBatchStarting(IReadOnlyList<ToolCall> batch)
    {
        lock (_gate) Record.Steps++;
    }

    public void OnToolBatchFinished(IReadOnlyList<ToolRunResult> results)
    {
        lock (_gate) Record.Calls.AddRange(results.Select(one => new TaskRunCall(DateTime.UtcNow, one.Tool, one.Result.Summary, one.Result.IsError)));
        Keep();
    }

    public IReadOnlyList<string> TakeInterjections()
    {
        lock (_gate)
        {
            if (_toldToFinish || (Record.Steps < _task.Steps * NearlyUsed && Record.Worked < _task.Minutes * 60 * NearlyUsed)) return [];
            _toldToFinish = true;
        }
        return ["You have used most of your time or steps. Finish what you are on, save it, and reply with your report."];
    }

    public void ReportProgress(string message)
    {
        Doing = message;
        _ = _shell.RunOnUiAsync(() => Changed?.Invoke());
    }

    public void BeginResponse(string userText) { }
    public void ShowFinal(string finalMarkdown) { }   // the reply is taken when the run returns
    public void Abort() { }
}
