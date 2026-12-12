using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Tests.Core.AgentPages;

/// <summary>
/// The person a request is made for: approves or declines what the agent asks, and keeps what it was shown — the tool batches put to
/// it, the plans, the drafts of the reply and the final answer.
/// </summary>
internal sealed class RecordingApprover : IAIResponseHandler
{
    public bool BatchResult = true;
    public bool PlanResult  = true;
    public int  BatchRequests;
    public int  PlanRequests;
    public string? Final;
    public string? LastExplanation;

    /// <summary>The calls of every batch put to the user for approval, in order.</summary>
    public List<IReadOnlyList<ToolCall>> Batches { get; } = [];

    /// <summary>Every draft shown, in order, and how each draft ended.</summary>
    public List<string> Drafts { get; } = [];
    public List<bool>   DraftEnds { get; } = [];

    public bool ContextReleaseResult;
    public List<IReadOnlyList<string>> ContextReleaseRequests { get; } = [];

    public Task<bool> RequestContextReleaseAsync(IReadOnlyList<string> destinations, CancellationToken ct)
    { ContextReleaseRequests.Add(destinations); return Task.FromResult(ContextReleaseResult); }

    public void BeginResponse(string userText) { }
    public Task<bool> RequestToolBatchApprovalAsync(string explanation, IReadOnlyList<ToolCall> batch, CancellationToken ct)
    { BatchRequests++; LastExplanation = explanation; Batches.Add(batch); return Task.FromResult(BatchResult); }
    public Task<bool> RequestPlanApprovalAsync(ClientPlan plan, CancellationToken ct)
    { PlanRequests++; return Task.FromResult(PlanResult); }
    public void ReportProgress(string message) { }
    public void ShowReplyDraft(string draftMarkdown) => Drafts.Add(draftMarkdown);
    public void EndReplyDraft(bool keep) => DraftEnds.Add(keep);
    public void ShowFinal(string finalMarkdown) => Final = finalMarkdown;
    public void Abort() { }
}
