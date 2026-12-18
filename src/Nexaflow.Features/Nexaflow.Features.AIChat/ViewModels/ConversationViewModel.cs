using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.AIChat.Model;
using Nexaflow.Features.AIChat.ViewModels.Timeline;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Localization;
using Nexaflow.IO.Common;
using Nexaflow.Interaction;

namespace Nexaflow.Features.AIChat.ViewModels;

/// <summary>
/// View-model for a single conversation page: the thread as it is drawn (<see cref="Timeline"/>), the pages and files pinned to it as
/// context, the preview of the selected one and the token footer — and the agent's turns rendered into the thread as they run. What a
/// conversation puts in front of the model is the model's: the prompt (<see cref="ConversationPrompt"/>), what stands in for older
/// messages (<see cref="ConversationMemory"/>), the pinned pages' tools (<see cref="PinnedToolUnion"/>) and the analysis kept for it
/// (<see cref="ConversationAnalysisStore"/>).
/// </summary>
public partial class ConversationViewModel : ObservableObject, IPageViewModel, IAIResponseHandler, IContextItemReceiver, IFilePageSource
{
    private readonly IAIService    _aiService;
    private readonly IShellServices _shell;
    private readonly IVirtualFileSystem _files;
    private readonly AiChatConfig  _config;
    private readonly Page          _ownerPage;

    /// <summary>True once an exchange has been appended in this open session — gates analysis on close.</summary>
    private bool _contentAddedThisSession;

    /// <summary>Suppresses context/attachment persistence while we repopulate from a loaded record.</summary>
    private bool _restoring;

    /// <summary>Detached pages this conversation created (via the context-area menu) and must close
    /// when they leave the context area or the conversation tab closes. Dragged tabs are NOT here —
    /// the tab strip owns those.</summary>
    private readonly HashSet<Page> _ownedContextPages = [];

    /// <summary>What stands in for the conversation's older messages: an earlier session's analysis, and this session's notes.</summary>
    private readonly ConversationMemory _memory = new();

    /// <summary>The handles the prompt labels security contexts by and the tool union routes by — one set for the conversation.</summary>
    private readonly SecurityContextNames _contextNames = new();

    /// <summary>Condensing is under way: the next request waits for it rather than replaying what is being condensed.</summary>
    private bool _condensing;

    /// <summary>How many reads of a saved conversation are under way.</summary>
    private int _reads;

    [ObservableProperty] private ConversationRecord? _conversation;
    [ObservableProperty] private string _title = Str.Get("AIChat.Conversation.Title");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TokenFooterText))]
    private int _estimatedTokens;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TokenFooterText))]
    private int? _contextWindow;

    /// <summary>The footer's reading: the conversation's reckoned size against the model's context window, when that is known.</summary>
    public string TokenFooterText => ContextWindow is { } window
        ? Str.Format("AIChat.Conversation.Footer.TokensFormat", EstimatedTokens, window)
        : Str.Format("AIChat.Conversation.Footer.TokensUnknownFormat", EstimatedTokens);

    public ObservableCollection<ConversationMessage>  Messages     { get; } = [];
    public ObservableCollection<ContextItemViewModel> ContextItems { get; } = [];
    public ObservableCollection<string>               Attachments  { get; } = [];

    /// <summary>One chip per attachment, in <see cref="Attachments"/>' order, each saying whether its file is still there.</summary>
    public ObservableCollection<AttachmentRow>        AttachmentRows { get; } = [];

    /// <summary>Drives the "drag tabs or files here" empty-state, which stands where the first chip will.</summary>
    public bool HasContextItems => ContextCount > 0;

    // ── Collapsed banner ──────────────────────────────────────────────────

    /// <summary>How many entries the collapsed summary names before it starts counting.</summary>
    private const int CollapsedSummaryLimit = 3;

    /// <summary>Collapses the banner to a single summary row. Chrome state, deliberately not persisted:
    /// a conversation reopens showing what the model can see.</summary>
    [ObservableProperty] private bool _isContextCollapsed;

    [RelayCommand]
    private void ToggleContextCollapsed() => IsContextCollapsed = !IsContextCollapsed;

    /// <summary>The first few pinned pages and attachments, identity only — the collapsed row is a
    /// reminder of what's pinned, not a place to unpin it.</summary>
    public IReadOnlyList<ContextSummaryEntry> CollapsedContext
        => [.. ContextSummary().Take(CollapsedSummaryLimit)];

    /// <summary>"and 2 more" once the summary is capped, so a truncated row never reads as the whole list.</summary>
    public string CollapsedContextOverflow
        => HasCollapsedOverflow ? Str.Format("AIChat.Conversation.Context.OverflowFormat", ContextCount - CollapsedSummaryLimit) : string.Empty;

    public bool HasCollapsedOverflow => ContextCount > CollapsedSummaryLimit;
    public bool HasNoContext         => ContextCount == 0;

    private int ContextCount => ContextItems.Count + Attachments.Count;

    private IEnumerable<ContextSummaryEntry> ContextSummary()
        => ContextItems.Select(c => new ContextSummaryEntry(
                    c.Page.Icon ?? string.Empty, c.Page.Title, c.Page.SecurityRisk))
            // An attachment is a file the user chose by name — there is no scope behind it to rate.
            .Concat(Attachments.Select(a => new ContextSummaryEntry(
                    "📎", Path.GetFileName(a), ContextSecurityRisk.Low)));

    private void NotifyCollapsedSummary()
    {
        OnPropertyChanged(nameof(CollapsedContext));
        OnPropertyChanged(nameof(CollapsedContextOverflow));
        OnPropertyChanged(nameof(HasCollapsedOverflow));
        OnPropertyChanged(nameof(HasNoContext));
        OnPropertyChanged(nameof(HasContextItems));
    }

    /// <summary>The chip whose preview is open, or null when the panel is collapsed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewOpen))]
    [NotifyPropertyChangedFor(nameof(PreviewTitle))]
    private ContextItemViewModel? _selectedContextItem;

    /// <summary>The selected page's own read-only view (<see cref="IContextPreview"/>), or null when it
    /// offers none — in which case the panel falls back to an identity placeholder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewContent))]
    private object? _previewContent;

    public bool   IsPreviewOpen     => SelectedContextItem is not null;
    public bool   HasPreviewContent => PreviewContent is not null;
    public string PreviewTitle      => SelectedContextItem?.Page.Title ?? string.Empty;

    /// <summary>The context text this page contributes to the prompt — shown in the placeholder so an
    /// un-previewable page still tells you what the AI actually sees of it.</summary>
    public string PreviewFallbackText =>
        SelectedContextItem is { } item ? ContextSources.PageText(item.Page) : string.Empty;

    /// <summary>The rendered thread: user/assistant bubbles plus live agent activity (tool batches,
    /// approval prompts, the "considering/running" line). Tool/activity items are session-only — only
    /// <see cref="Messages"/> is persisted.</summary>
    public ObservableCollection<object> Timeline { get; } = [];

    /// <summary>True while an agent turn is in flight.</summary>
    [ObservableProperty] private bool _isAgentRunning;

    /// <summary>Messages the user submitted while the current turn was generating, awaiting delivery to
    /// the model at the next turn boundary. Shown as faint "queued" chips.</summary>
    public ObservableCollection<string> PendingInterjections { get; } = [];

    /// <summary>Whether any message waits for the next turn boundary — the queued strip shows only then.</summary>
    public bool HasPendingInterjections => PendingInterjections.Count > 0;

    // Current in-flight turn: the user messages (original + delivered interjections) to persist on
    // ShowFinal / revert on Abort, the live activity line, and every Timeline item added this turn.
    private readonly List<ConversationMessage> _pendingUserMessages = [];
    private TimelineActivity? _activity;
    private TimelineToolBatch? _currentToolBatch;
    private TimelineReplyDraft? _draft;   // accumulates consecutive tool steps into one entry
    private readonly List<object> _turnItems = [];

    public ConversationViewModel(IAIService aiService, IShellServices shell, IVirtualFileSystem files, AiChatConfig config, Page ownerPage)
    {
        _aiService = aiService;
        _shell     = shell;
        _files     = files;
        _config    = config;
        _ownerPage = ownerPage;

        Messages.CollectionChanged    += (_, _) => RecomputeTokens();
        ContextItems.CollectionChanged += (_, _) =>
        {
            RecomputeTokens();
            OnPropertyChanged(nameof(IsContextReady));
            NotifyCollapsedSummary();
            SyncContext();
        };
        Attachments.CollectionChanged  += (_, _) =>
        {
            RecomputeTokens();
            NotifyCollapsedSummary();
            ShowAttachments();
            SyncAttachments();
        };
        PendingInterjections.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPendingInterjections));

        _ownerPage.Closed += OnOwnerClosed;
    }

    /// <summary>
    /// On tab close, the conversation is forgotten by the models that kept it, and a background analysis of it is queued when
    /// analysis is enabled and content was added this session. Replaces any prior analysis (covers the full current transcript).
    /// </summary>
    private void OnOwnerClosed(object? sender, EventArgs e)
    {
        _ownerPage.Closed -= OnOwnerClosed;

        // Drop risk-badge subscriptions so pinned (possibly long-lived) page view-models don't keep
        // this conversation alive.
        UntrackAllRisk();

        // Close every detached page we created — they have no tab to own their lifecycle.
        // Must run regardless of analysis settings.
        foreach (var p in _ownedContextPages) p.RaiseClosed();
        _ownedContextPages.Clear();

        // The conversation is closed with its page: the models that kept it between turns let it go. Its record stays.
        if (Conversation is { } closed) _ = _aiService.ForgetConversationAsync(closed.Id);

        if (!_config.IsAnalysisEnabled) return;
        if (Conversation is not { Messages.Count: > 0 }) return;

        // Analyze when the transcript changed this session, OR when this conversation has no prior
        // analysis yet (so opening + closing an older, never-summarized conversation still generates one).
        if (!_contentAddedThisSession && _memory.Analysis is not null) return;

        _shell.QueueBackgroundTask(new ConversationAnalysisTask(_aiService, Conversation));
    }

    /// <summary>A re-open that names a conversation loads it here.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue("conversationId", out var id))
            _ = LoadAsync(id);
    }

    /// <summary>Loads a persisted conversation by id and pulls the model context window. The page is not ready to be asked about
    /// until it has: what it would tell the model is the conversation that is still being read.</summary>
    public async Task LoadAsync(string conversationId)
    {
        _reads++;
        OnPropertyChanged(nameof(IsContextReady));
        try { await ReadSavedAsync(conversationId); }
        finally
        {
            _reads--;
            OnPropertyChanged(nameof(IsContextReady));
        }
    }

    /// <summary>The saved conversation read into the page, its pinned pages rebuilt and the model's context window asked for.</summary>
    private async Task ReadSavedAsync(string conversationId)
    {
        var all = await _aiService.LoadConversationsAsync();
        var rec = all.FirstOrDefault(c => c.Id == conversationId);
        if (rec is null) return;

        // Hit ids are thread positions, so loading a different conversation into this tab invalidates
        // every one of them.
        ClearSearch();

        Conversation = rec;
        Title        = DisplayTitle(rec);
        Messages.Clear();
        Timeline.Clear();
        foreach (var m in rec.Messages.OrderBy(m => m.Timestamp))
        {
            Messages.Add(m);
            Timeline.Add(m.IsUser ? new TimelineUserMessage(m) : (object)new TimelineAssistantMessage(m.Text));
        }
        MarkLastUserMessage();

        // Repopulate attachments + the pinned-context panel from the saved record. Guarded so the
        // collection-changed handlers don't re-persist (and briefly write an empty state) mid-restore.
        _restoring = true;
        try
        {
            // Reactivating the tab re-runs this (IPageViewModel.Reinitialize), so start from empty — otherwise
            // every reactivation stacks another copy of the saved context onto the strip.
            ClearContext();

            Attachments.Clear();
            foreach (var a in rec.Attachments)
                Attachments.Add(a);

            // IAIService rebuilds the page definitions; we realize them and own their lifetime.
            foreach (var page in _aiService.RestoreContextPages(rec))
            {
                if (page.GetOrCreateViewModel() is ILoadsWhenUsed used) _ = used.EnsureLoadedAsync();   // realized and read, as a page added is
                _ownedContextPages.Add(page);
                AddContextItem(page);
            }
        }
        finally { _restoring = false; }

        UpdateBreadcrumb();

        // Resume context: a prior analysis stands in for the messages it covers; this session starts with no notes of its own.
        _memory.Resume(await ConversationAnalysisStore.LoadAsync(_aiService, rec.Id));

        try { ContextWindow = await _aiService.GetConversationContextWindowAsync(); }
        catch { ContextWindow = null; }

        RecomputeTokens();
    }

    /// <summary>Default title carried by a fresh record until the first exchange derives a real one.</summary>
    private const string DefaultTitle = "New conversation";

    /// <summary>The title shown for <paramref name="record"/>: its own, or — while a fresh record still carries the
    /// invariant <see cref="DefaultTitle"/> — the localized name of a new conversation.</summary>
    internal static string DisplayTitle(ConversationRecord record)
        => string.Equals(record.Title, DefaultTitle, StringComparison.Ordinal)
            ? Str.Get("AIChat.Conversation.NewTitle")
            : record.Title;

    /// <summary>
    /// Initializes a brand-new, empty conversation. The record is held in memory and only
    /// persisted on the first completed exchange, so abandoned blank conversations never clutter
    /// the browser.
    /// </summary>
    public async Task StartNew()
    {
        Conversation = new ConversationRecord();
        Title        = DisplayTitle(Conversation);
        Messages.Clear();
        Attachments.Clear();
        _memory.Resume(null);
        UpdateBreadcrumb();

        try { ContextWindow = await _aiService.GetConversationContextWindowAsync(); }
        catch { ContextWindow = null; }

        RecomputeTokens();
    }

    /// <summary>Another conversation loaded in the page, or a new one started: the models let go of the one it held.</summary>
    partial void OnConversationChanged(ConversationRecord? oldValue, ConversationRecord? newValue)
    {
        if (oldValue is not null && oldValue.Id != newValue?.Id) _ = _aiService.ForgetConversationAsync(oldValue.Id);
    }

    /// <summary>
    /// Seeds and runs a first turn from an external opener (e.g. the Projects "Task to AI" / "Plan with
    /// AI" buttons open this tab with an <c>initialPrompt</c> param). Echoes the prompt as the user
    /// message and runs the agent, rendering into the timeline like any other turn — the context pinned
    /// by <see cref="LoadAsync"/> / <see cref="StartNew"/> is already in place, so the agent sees it.
    /// </summary>
    public async Task SendSeedAsync(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt) || IsAgentRunning) return;

        BeginResponse(prompt);   // echo the user message + "considering" placeholder
        try
        {
            var response = await _aiService.RunAgentAsync(this, prompt, includeContext: true, this);
            if (response is null || response.Kind != AiResponseKind.Message)
                Abort();   // prefill / cancelled / no provider — drop the unfinished turn
        }
        catch { Abort(); }
    }

    // ── IAIResponseHandler (inline agent rendering) ───────────────────────
    // The agent loop drives these; everything is rendered into Timeline. Marshalled to the UI thread.

    /// <summary>The conversation the page holds, by its id: every turn asked here, typed or spoken, is a turn of it.</summary>
    public string? ConversationName => Conversation?.Id;

    /// <summary>A new turn: echo the user's message and show a "considering" placeholder.</summary>
    public void BeginResponse(string userText) => OnUi(() =>
    {
        _turnItems.Clear();
        _pendingUserMessages.Clear();
        _currentToolBatch = null;
        _draft            = null;

        var user = new ConversationMessage { Text = userText, IsUser = true, Timestamp = DateTime.Now };
        _pendingUserMessages.Add(user);
        Messages.Add(user);                                      // token counting

        // Before MarkLastUserMessage: it suppresses the rewind affordance while a turn is in flight.
        IsAgentRunning = true;
        AddTurnItem(new TimelineUserMessage(user));
        MarkLastUserMessage();
        _activity = new TimelineActivity { Text = Str.Get("AIChat.Conversation.Activity.Considering") };
        AddTurnItem(_activity);
    });

    /// <summary>
    /// A turn the user did not ask for: work this conversation set going has ended while the user was here. What came of it is kept
    /// as any ended work is — the assistant's, not the user's words — and the assistant's reply follows it.
    /// </summary>
    public void BeginFollowUp(string about, string outcome) => OnUi(() =>
    {
        _turnItems.Clear();
        _pendingUserMessages.Clear();
        _currentToolBatch = null;
        _draft            = null;

        var said = new ConversationMessage { Text = outcome, IsUser = false, Timestamp = DateTime.Now };
        Timeline.Add(new TimelineAssistantMessage(outcome));
        Messages.Add(said);
        Conversation?.Messages.Add(said);

        IsAgentRunning = true;
        _activity = new TimelineActivity { Text = Str.Get("AIChat.Conversation.Activity.Considering") };
        AddTurnItem(_activity);
    });

    /// <summary>Queue a message submitted mid-response; delivered to the model at the next turn boundary.</summary>
    public void Enqueue(string text) => OnUi(() =>
    {
        if (!string.IsNullOrWhiteSpace(text)) PendingInterjections.Add(text);
    });

    /// <summary>Drain queued interjections, committing them into the current turn (bubbles + persistence),
    /// and return their text for the loop to feed the model.</summary>
    public IReadOnlyList<string> TakeInterjections()
    {
        IReadOnlyList<string> taken = [];
        OnUi(() =>
        {
            if (PendingInterjections.Count == 0) return;
            var texts = PendingInterjections.ToList();
            PendingInterjections.Clear();
            foreach (var t in texts)
            {
                var msg = new ConversationMessage { Text = t, IsUser = true, Timestamp = DateTime.Now };
                _pendingUserMessages.Add(msg);
                Messages.Add(msg);
                var bubble = new TimelineUserMessage(msg);
                InsertBeforeActivity(bubble);
                _turnItems.Add(bubble);
            }
            MarkLastUserMessage();
            _currentToolBatch = null;   // tools after an interjection form a new group below it
            taken = texts;
        });
        return taken;
    }

    /// <summary>Drain interjections still queued after the run ended (cleared, not committed) — the
    /// shell re-runs them as a fresh turn.</summary>
    public IReadOnlyList<string> DrainQueue()
    {
        IReadOnlyList<string> taken = [];
        OnUi(() =>
        {
            if (PendingInterjections.Count == 0) return;
            taken = PendingInterjections.ToList();
            PendingInterjections.Clear();
        });
        return taken;
    }

    public void ReportProgress(string message) => OnUi(() =>
    {
        if (_activity is not null) _activity.Text = message;
    });

    /// <summary>The reply being written: one bubble per model step, growing above the live line.</summary>
    public void ShowReplyDraft(string draftMarkdown) => OnUi(() =>
    {
        if (_draft is null)
        {
            _draft = new TimelineReplyDraft();
            InsertBeforeActivity(_draft);
            _turnItems.Add(_draft);
        }
        _draft.Text = draftMarkdown;
    });

    /// <summary>A step ended without answering. Kept, its prose stays as narration and the tools that follow
    /// group below it; otherwise its bubble goes, because an approval prompt or a retry carries the words.</summary>
    public void EndReplyDraft(bool keep) => OnUi(() =>
    {
        if (_draft is null) return;

        if (keep) _currentToolBatch = null;
        else      RemoveDraft();
        _draft = null;
    });

    public void OnToolBatchStarting(IReadOnlyList<ToolCall> batch) { }

    /// <summary>Fold a completed batch into this turn's single collapsed "Ran N tools" entry (created on
    /// the first batch, reused for later steps), above the live line.</summary>
    public void OnToolBatchFinished(IReadOnlyList<ToolRunResult> results) => OnUi(() =>
    {
        if (_currentToolBatch is null)
        {
            _currentToolBatch = new TimelineToolBatch();
            InsertBeforeActivity(_currentToolBatch);
            _turnItems.Add(_currentToolBatch);
        }

        foreach (var r in results)
            _currentToolBatch.Tools.Add(new TimelineToolRun(r.Tool, r.Result.IsError, r.Result.Summary));

        if (_activity is not null) _activity.Text = Str.Get("AIChat.Conversation.Activity.Considering");   // back to thinking
    });

    // The model's prose is the *explanation* and the tool list is the *question*; an empty explanation collapses in the template.
    public Task<bool> RequestToolBatchApprovalAsync(string explanationMarkdown, IReadOnlyList<ToolCall> batch, CancellationToken ct)
        => RequestApproval(explanationMarkdown, BuildBatchSummary(batch), ct);

    public Task<bool> RequestPlanApprovalAsync(ClientPlan plan, CancellationToken ct)
        => RequestApproval(plan.Title, Str.Format("AIChat.Conversation.Approval.PlanFormat", plan.Title), ct);

    public Task<bool> RequestContextReleaseAsync(IReadOnlyList<string> destinations, CancellationToken ct)
    {
        var to = string.Join(", ", destinations);
        return RequestApproval(
            Str.Format("AIChat.Conversation.ContextRelease.Explanation", to),
            Str.Format("AIChat.Conversation.ContextRelease.Question", to), ct);
    }

    private Task<bool> RequestApproval(string explanation, string summary, CancellationToken ct)
        => _shell.RunOnUiAsync(() =>
        {
            var item = new TimelineApproval(explanation, summary);
            InsertBeforeActivity(item);
            _turnItems.Add(item);
            ct.Register(item.Cancel);
            return item.Decision;
        });

    /// <summary>
    /// Render the final answer and persist the exchange (original prompt + any interjections). A model can end a turn saying nothing —
    /// most often after a denied or exhausted tool batch — which is reported as a session-only notice; only the user's message is kept.
    /// </summary>
    public void ShowFinal(string finalMarkdown) => OnUi(async () =>
    {
        RemoveActivity();
        RemoveDraft();   // the answer takes the place of the draft it was written as

        var empty = string.IsNullOrWhiteSpace(finalMarkdown);
        ConversationMessage? assistant = null;

        if (empty)
        {
            AddTurnItem(new TimelineNotice(Str.Get("AIChat.Conversation.Notice.NoReply")));
        }
        else
        {
            AddTurnItem(new TimelineAssistantMessage(finalMarkdown));
            assistant = new ConversationMessage { Text = finalMarkdown, IsUser = false, Timestamp = DateTime.Now };
            Messages.Add(assistant);
        }

        IsAgentRunning = false;

        var users = _pendingUserMessages.ToList();
        _turnItems.Clear();
        _pendingUserMessages.Clear();
        _currentToolBatch = null;
        if (users.Count > 0) await PersistExchangeAsync(users, assistant);
        await KeepEndedMeanwhileAsync();
        await CondenseIfOutgrownAsync();
    });

    /// <summary>
    /// Once this session's messages outgrow their room in the model's context (<see cref="ConversationMemory.Outgrown"/>), the older of
    /// them are condensed into notes, from a request on the newest kept word for word; the notes so far are carried into the new ones.
    /// Nothing is dropped unread.
    /// </summary>
    private async Task CondenseIfOutgrownAsync()
    {
        if (Conversation is not { } conversation || ContextWindow is not int window || _condensing) return;
        var messages = conversation.Messages;
        if (_memory.Outgrown(messages, window) is not { } span) return;

        _condensing = true;
        OnPropertyChanged(nameof(IsContextReady));
        try
        {
            var older = messages.Skip(span.From).Take(span.Keep - span.From).Select(m => (m.IsUser ? "User" : "Assistant", m.Text)).ToList();
            if (await _aiService.CondenseConversationAsync(older, _memory.SessionNotes) is { } notes)
                _memory.Condensed(notes, span.Keep);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* the newest-first fit of the prompt still bounds what is replayed */ }
        finally
        {
            _condensing = false;
            OnPropertyChanged(nameof(IsContextReady));
        }
    }

    /// <summary>Cancel / error / prefill: drop the unfinished turn's items (it isn't persisted).</summary>
    public void Abort() => OnUi(async () =>
    {
        RemoveActivity();
        foreach (var item in _turnItems) Timeline.Remove(item);
        foreach (var u in _pendingUserMessages) Messages.Remove(u);
        _turnItems.Clear();
        _pendingUserMessages.Clear();
        PendingInterjections.Clear();
        _currentToolBatch = null;
        _draft            = null;
        IsAgentRunning = false;
        MarkLastUserMessage();
        await KeepEndedMeanwhileAsync();
    });

    /// <summary>What background work set going here came to while a turn was in progress, kept for when it ends.</summary>
    private readonly List<string> _endedMeanwhile = [];

    /// <summary>
    /// Work a run here set going in the background has ended: what came of it joins the conversation as the assistant's word,
    /// kept like any other, so what follows can build on it — after the turn in progress, when one is.
    /// </summary>
    public void BackgroundJobEnded(string outcome) => OnUi(async () =>
    {
        if (IsAgentRunning) { _endedMeanwhile.Add(outcome); return; }
        await KeepEndedAsync([outcome]);
    });

    private async Task KeepEndedAsync(IReadOnlyList<string> outcomes)
    {
        foreach (var outcome in outcomes)
        {
            var said = new ConversationMessage { Text = outcome, IsUser = false, Timestamp = DateTime.Now };
            Timeline.Add(new TimelineAssistantMessage(outcome));
            Messages.Add(said);
            Conversation?.Messages.Add(said);
        }
        if (Conversation is null) return;
        try { await _aiService.SaveConversationAsync(Conversation); }
        catch { /* persistence failures shouldn't kill the UI */ }
    }

    /// <summary>Keeps what background work came to while the turn that has just ended was in progress.</summary>
    private async Task KeepEndedMeanwhileAsync()
    {
        if (_endedMeanwhile.Count == 0) return;
        var outcomes = _endedMeanwhile.ToList();
        _endedMeanwhile.Clear();
        await KeepEndedAsync(outcomes);
    }

    /// <param name="assistant">Null when the model said nothing — the user's message is still kept, because
    /// it happened; inventing an assistant message to pair with it would not be true.</param>
    private async Task PersistExchangeAsync(IReadOnlyList<ConversationMessage> users, ConversationMessage? assistant)
    {
        if (Conversation is null) return;

        foreach (var u in users) Conversation.Messages.Add(u);
        if (assistant is not null) Conversation.Messages.Add(assistant);
        Conversation.Attachments = [.. Attachments];
        _contentAddedThisSession = true;
        MarkLastUserMessage();

        // A fresh conversation keeps the placeholder title until its first user message names it.
        if (string.Equals(Conversation.Title, DefaultTitle, StringComparison.Ordinal))
        {
            Conversation.DeriveTitle();
            Title = DisplayTitle(Conversation);
            UpdateBreadcrumb();
        }

        try { await _aiService.SaveConversationAsync(Conversation); }
        catch { /* persistence failures shouldn't kill the UI */ }
    }

    // ── Timestamps + rewind ───────────────────────────────────────────────

    /// <summary>Rewind is offered on the newest user message only, so exactly one bubble carries the button.
    /// Also re-reads every relative timestamp ("5 minutes ago" ages), which is cheap and only needs to be
    /// right when the thread actually changes.</summary>
    private void MarkLastUserMessage()
    {
        TimelineUserMessage? last = null;
        foreach (var item in Timeline)
        {
            if (item is not TimelineUserMessage user) continue;
            user.IsLast = false;
            user.RefreshTimestamp();
            last = user;
        }
        if (last is not null && !IsAgentRunning) last.IsLast = true;
    }

    /// <summary>
    /// Rewinds the conversation to <paramref name="target"/>: everything from that message onward is
    /// dropped — from the timeline, the token count and the saved record — and its text is handed back to
    /// the AI input box so it can be edited and re-sent.
    /// <para>
    /// Disabled while a turn is in flight: a running agent owns <see cref="Messages"/> through
    /// <c>_pendingUserMessages</c>, and truncating underneath it would leave the turn writing into a
    /// conversation that no longer exists.
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task RewindTo(TimelineUserMessage? target)
    {
        if (target is null || IsAgentRunning || Conversation is null) return;

        var cut = Messages.IndexOf(target.Message);
        if (cut < 0) return;

        for (int i = Messages.Count - 1; i >= cut; i--) Messages.RemoveAt(i);

        var recordCut = Conversation.Messages.IndexOf(target.Message);
        if (recordCut >= 0)
            Conversation.Messages.RemoveRange(recordCut, Conversation.Messages.Count - recordCut);

        // The analysis and this session's notes count messages from the start; any covering what was cut would speak of things gone.
        _memory.Truncated(Conversation.Messages.Count);

        RebuildTimeline();
        _contentAddedThisSession = true;

        _shell.InsertChatInput(target.Text);

        try { await _aiService.SaveConversationAsync(Conversation); }
        catch { /* the in-memory rewind already happened; a failed write shouldn't undo it */ }
    }

    /// <summary>Re-renders the thread from <see cref="Messages"/>. Live agent items (tool batches, the
    /// activity line, approvals) are session-only and there is no turn in flight when this runs.</summary>
    private void RebuildTimeline()
    {
        // Rewinding renumbers the thread, so the search's positions would land on bubbles that were
        // never matched.
        ClearSearch();

        Timeline.Clear();
        foreach (var m in Messages)
            Timeline.Add(m.IsUser ? new TimelineUserMessage(m) : (object)new TimelineAssistantMessage(m.Text));
        MarkLastUserMessage();
        RecomputeTokens();
    }

    private void AddTurnItem(object item) { Timeline.Add(item); _turnItems.Add(item); }

    private void InsertBeforeActivity(object item)
    {
        var idx = _activity is not null ? Timeline.IndexOf(_activity) : -1;
        if (idx >= 0) Timeline.Insert(idx, item);
        else          Timeline.Add(item);
    }

    private void RemoveActivity()
    {
        if (_activity is not null) { Timeline.Remove(_activity); _turnItems.Remove(_activity); _activity = null; }
    }

    private void RemoveDraft()
    {
        if (_draft is not null) { Timeline.Remove(_draft); _turnItems.Remove(_draft); _draft = null; }
    }

    private static string BuildBatchSummary(IReadOnlyList<ToolCall> batch)
    {
        if (batch.Count == 1) return Str.Format("AIChat.Conversation.Approval.RunFormat", batch[0].Tool);
        var grouped = batch.GroupBy(c => c.Tool).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key);
        return Str.Format("AIChat.Conversation.Approval.RunFormat", string.Join(", ", grouped));
    }

    // Run UI work on the workspace UI thread (inline if already there) via the shell — no dispatcher here.
    private void OnUi(Action action) => _ = _shell.RunOnUiAsync(action);

    /// <summary>
    /// Mirrors the pinned context into the record and persists it (so it repopulates on reopen).
    /// Skipped while restoring; a brand-new chat is left unsaved until its first exchange to avoid
    /// cluttering the browser with empty conversations.
    /// </summary>
    private void SyncContext()
    {
        if (_restoring || Conversation is null) return;

        _aiService.SetConversationContext(Conversation, ContextItems.Select(c => c.Page));

        if (Conversation.Messages.Count > 0)
            _ = _aiService.SaveConversationAsync(Conversation);
    }

    /// <summary>
    /// Mirrors dropped-file attachments into the record and persists them, so files pinned as context
    /// survive close/reopen even without a following message exchange. Skipped while restoring and for
    /// not-yet-persisted (empty) conversations (those save on their first exchange).
    /// </summary>
    private void SyncAttachments()
    {
        if (_restoring || Conversation is null) return;

        Conversation.Attachments = [.. Attachments];

        if (Conversation.Messages.Count > 0)
            _ = _aiService.SaveConversationAsync(Conversation);
    }

    /// <summary>How long a duplicate-add pulse stays lit.</summary>
    private const int FlashMs = 900;

    /// <summary>
    /// Adds a page-as-context chip. A page that's already pinned isn't added twice — instead the existing
    /// chip pulses, so a repeated drag reads as "it's already there" rather than as nothing happening.
    /// </summary>
    public void AddContextItem(Page page)
    {
        if (page is null || ReferenceEquals(page, _ownerPage)) return;

        if (FindExisting(page) is { } existing)
        {
            Flash(existing);
            return;
        }

        ContextItems.Add(new ContextItemViewModel(page));
        TrackRisk(page);
    }

    /// <summary>
    /// Identity, not reference. Restoring a saved conversation rebuilds its context as <em>fresh</em>
    /// <see cref="Page"/> objects, and the same folder can be open as two different tab objects — in both
    /// cases reference equality says "new" when the user means "same thing". Two pages are the same context
    /// when they'd be restored from the same <c>ContextRef</c>: identical page kind and parameters.
    /// </summary>
    private ContextItemViewModel? FindExisting(Page page)
        => ContextItems.FirstOrDefault(c => ReferenceEquals(c.Page, page) || SameTarget(c.Page, page));

    private static bool SameTarget(Page a, Page b)
        => !string.IsNullOrEmpty(a.PageKind)
           && string.Equals(a.PageKind, b.PageKind, StringComparison.Ordinal)
           && SameParams(a.PageParams, b.PageParams);

    private static bool SameParams(Dictionary<string, string>? a, Dictionary<string, string>? b)
    {
        var left  = a ?? [];
        var right = b ?? [];
        if (left.Count != right.Count) return false;
        foreach (var (key, value) in left)
            if (!right.TryGetValue(key, out var other) || !string.Equals(value, other, StringComparison.Ordinal))
                return false;
        return true;
    }

    private void Flash(ContextItemViewModel item) => _ = FlashAsync(item);

    private async Task FlashAsync(ContextItemViewModel item)
    {
        await _shell.RunOnUiAsync(() => item.IsFlashing = true);
        await Task.Delay(FlashMs);
        await _shell.RunOnUiAsync(() => item.IsFlashing = false);
    }

    public void RemoveContextItem(Page page)
    {
        if (FindExisting(page) is { } item) RemoveContextItem(item);
    }

    private void RemoveContextItem(ContextItemViewModel item)
    {
        if (ReferenceEquals(item, SelectedContextItem)) SelectedContextItem = null;

        ContextItems.Remove(item);
        UntrackRisk(item.Page);

        // A detached page we created has no tab — close it when it leaves the context area.
        if (_ownedContextPages.Remove(item.Page))
            item.Page.RaiseClosed();
    }

    /// <summary>
    /// Empties the strip: drops risk subscriptions and closes every page we own (a restored or
    /// menu-added page has no tab to own its lifetime). Called before a (re)load — without it a second
    /// <c>Reinitialize</c> restores the saved context <em>again</em>, as new Page objects, and the strip
    /// grows a duplicate set every time the tab is reactivated.
    /// </summary>
    private void ClearContext()
    {
        SelectedContextItem = null;

        foreach (var item in ContextItems) UntrackRisk(item.Page);
        foreach (var page in _ownedContextPages) page.RaiseClosed();

        _ownedContextPages.Clear();
        ContextItems.Clear();
    }

    // ── Selection + preview panel ─────────────────────────────────────────

    /// <summary>Clicking a chip selects it (and opens the preview); clicking the selected one closes it.</summary>
    [RelayCommand]
    private void SelectContextItem(ContextItemViewModel? item)
        => SelectedContextItem = ReferenceEquals(item, SelectedContextItem) ? null : item;

    /// <summary>The panel's own close button — deselects, which collapses it.</summary>
    [RelayCommand]
    private void ClosePreview() => SelectedContextItem = null;

    partial void OnSelectedContextItemChanged(ContextItemViewModel? oldValue, ContextItemViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;

        // Built fresh per selection and dropped on deselect — a page's live tab view is already parented
        // in the tab host and cannot be re-hosted here, so IContextPreview hands back a preview of its own.
        PreviewContent = newValue is null ? null : BuildPreview(newValue.Page);
        OnPropertyChanged(nameof(PreviewFallbackText));
    }

    private static object? BuildPreview(Page page)
    {
        if (page.ViewModel is not IContextPreview previewable) return null;
        try   { return previewable.CreateContextPreview(); }
        catch { return null; }   // a broken preview must not take the conversation down with it
    }

    // ── Live security-risk badge + context readiness ──────────────────────
    // Keep each pinned page's SecurityRisk mirrored from its view-model and refreshed whenever that
    // view-model changes (e.g. a file-system tab navigates to a riskier folder), so the chip badge is
    // always truthful. The same subscription drives IsContextReady, so a pinned page finishing its
    // background gather (e.g. SystemInfo) re-evaluates the aggregate and wakes a held AI send.
    // Subscriptions are torn down on remove / conversation close to avoid leaks.

    private readonly Dictionary<Page, PropertyChangedEventHandler> _riskSubscriptions = [];

    private void TrackRisk(Page page)
    {
        // The summary pills carry the badge too, and the risk is only known once UpdateRisk has run —
        // after the collection change that first raised them. Re-raise here or a freshly pinned page
        // shows in the collapsed row unbadged.
        UpdateRisk(page);
        OnPropertyChanged(nameof(IsContextReady));
        NotifyCollapsedSummary();
        if (_riskSubscriptions.ContainsKey(page)) return;
        if (page.ViewModel is not INotifyPropertyChanged source) return;

        PropertyChangedEventHandler handler = (_, _) =>
        {
            UpdateRisk(page);
            OnPropertyChanged(nameof(IsContextReady));
            NotifyCollapsedSummary();
        };
        _riskSubscriptions[page] = handler;
        source.PropertyChanged += handler;
    }

    private void UntrackRisk(Page page)
    {
        if (!_riskSubscriptions.Remove(page, out var handler)) return;
        if (page.ViewModel is INotifyPropertyChanged source)
            source.PropertyChanged -= handler;
    }

    private void UntrackAllRisk()
    {
        foreach (var (page, handler) in _riskSubscriptions)
            if (page.ViewModel is INotifyPropertyChanged source)
                source.PropertyChanged -= handler;
        _riskSubscriptions.Clear();
    }

    /// <summary>A conversation's context is as high-risk as the riskiest page pinned in it — those pages' contents
    /// are what the model reads.</summary>
    public ContextSecurityRisk GetContextSecurityRisk()
        => ContextItems.Select(c => c.Page.SecurityRisk).DefaultIfEmpty(ContextSecurityRisk.Low).Max();

    private static void UpdateRisk(Page page)
        => page.SecurityRisk = page.ViewModel?.GetContextSecurityRisk() ?? ContextSecurityRisk.Low;

    [RelayCommand]
    private void RemoveContextItemCmd(ContextItemViewModel item) => RemoveContextItem(item);

    /// <summary>The workspace's open tabs that aren't this conversation and aren't pinned already — the
    /// "Open tabs" submenu of the context-area menu. Same targets drag-and-drop offers, reachable without
    /// a drag. Evaluated fresh each access, since tabs open and close while the menu is closed.</summary>
    public IReadOnlyList<Page> AvailableOpenTabs
        => [.. _shell.GetOpenTabs()
                     .Where(tab => !ReferenceEquals(tab, _ownerPage) && FindExisting(tab) is null)];

    /// <summary>Pins an already-open tab as a context item. Unlike <see cref="AddContextPage"/> this takes
    /// no ownership — the tab strip owns the page, and unpinning must not close it.</summary>
    [RelayCommand]
    private void AddOpenTab(Page page) => AddContextItem(page);

    /// <summary>Lightweight page definitions that can be created context-free and pinned here (e.g.
    /// "Projects" when enabled), for the context-area menu — which reads each page's Title/Icon.
    /// Evaluated fresh each access (reflects live enablement) and excludes already-pinned kinds.</summary>
    public IReadOnlyList<Page> AvailableContextPages
        => [.. _shell.GetContextItemPages().Where(cand => ContextItems.All(c => c.Page.PageKind != cand.PageKind))];

    /// <summary>Pins a context-free page (built by the menu) as a context item: realizes its content
    /// and takes ownership of its lifecycle (closed when removed / when this conversation closes).</summary>
    [RelayCommand]
    private void AddContextPage(Page page)
    {
        if (page is null) return;

        // Already pinned — pulse the chip rather than build a second page we'd then have to throw away.
        if (FindExisting(page) is { } existing)
        {
            Flash(existing);
            return;
        }

        // Realized so GetContext/GetClientTools resolve, and read: with no view to show it, nothing else starts a page that reads when used.
        if (page.GetOrCreateViewModel() is ILoadsWhenUsed used) _ = used.EnsureLoadedAsync();
        _ownedContextPages.Add(page);
        AddContextItem(page);
    }

    [RelayCommand]
    private void RemoveAttachmentCmd(string path) => RemoveAttachment(path);

    public void AddAttachment(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (Attachments.Contains(path)) return;
        Attachments.Add(path);
    }

    public void RemoveAttachment(string path) => Attachments.Remove(path);

    /// <summary>
    /// Keeps <see cref="AttachmentRows"/> one chip per attachment, in order. A chip still attached keeps its row, and so what
    /// is known of its file; a new one asks the file system whether its file is there.
    /// </summary>
    private void ShowAttachments()
    {
        var kept = new Dictionary<string, AttachmentRow>(StringComparer.Ordinal);
        foreach (var row in AttachmentRows) kept.TryAdd(row.Path, row);

        var rows = new List<AttachmentRow>(Attachments.Count);
        foreach (var path in Attachments)
        {
            if (!kept.Remove(path, out var row))
            {
                row = new AttachmentRow(path);
                _ = CheckPresenceAsync(row);
            }
            rows.Add(row);
        }
        AttachmentRows.SyncTo(rows);
    }

    /// <summary>
    /// Marks <paramref name="row"/> missing when the file system finds nothing at its path. Asked off the UI thread, since an
    /// attachment may be anywhere a location reaches; one the file system cannot reach counts as not there.
    /// </summary>
    private async Task CheckPresenceAsync(AttachmentRow row)
    {
        bool present;
        try { present = await _files.ExistsAsync(row.Path).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { present = false; }

        if (!present) OnUi(() => row.IsMissing = true);
    }

    /// <summary>The footer's figure: the messages, each pinned page's context and the attachments' paths, reckoned together.</summary>
    private void RecomputeTokens()
    {
        long words = 0;
        foreach (var m in Messages)     words += TokenEstimate.Words(m.Text);
        foreach (var c in ContextItems) words += TokenEstimate.Words(ContextSources.PageText(c.Page));
        foreach (var a in Attachments)  words += TokenEstimate.Words(a);

        EstimatedTokens = (int)Math.Min(int.MaxValue, TokenEstimate.OfWords(words));
    }

    private void UpdateBreadcrumb()
    {
        _ownerPage.Title = Title;
        _ownerPage.Breadcrumbs.Clear();
        _ownerPage.Breadcrumbs.Add(new BreadcrumbSegment
        {
            Label          = Str.Get("AIChat.Browser.Header"),
            TargetPageKind = AIChatTabRegistration.StaticPageKind,
        });
        _ownerPage.Breadcrumbs.Add(new BreadcrumbSegment { Label = Title });
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    /// <summary>Ready only when every pinned context item is ready — a page still gathering its data
    /// (e.g. SystemInfo's background scan) holds the whole conversation's send — and this session's older
    /// messages are not being condensed (<see cref="CondenseIfOutgrownAsync"/>), and no saved conversation is still being read. Re-evaluated whenever a
    /// pinned page changes (risk subscription), the set of items changes, or condensing starts or ends.</summary>
    public bool IsContextReady =>
        !_condensing && _reads == 0 && ContextItems.All(c => c.Page.ViewModel?.IsContextReady ?? true);

    /// <summary>The context handed to the AI on every call — see <see cref="ConversationPrompt"/>.</summary>
    public string GetContext()
        => ConversationPrompt.Build(
            [.. ContextItems.Select(c => c.Page)],
            [.. Attachments],
            Conversation?.Messages ?? [],
            _memory,
            ContextWindow,
            _contextNames);

    /// <summary>The union of every pinned page's client tools — see <see cref="PinnedToolUnion"/>.</summary>
    public IReadOnlyList<IClientTool> GetClientTools()
        => PinnedToolUnion.Of(ContextItems.Select(c => c.Page), _contextNames);

    /// <summary>What the pinned pages put in front of the assistant together, with the files dropped on the conversation —
    /// all its tools may reach by path.</summary>
    public ContextGrant GetContextGrant()
    {
        var grant = ContextGrant.OfFiles(Attachments);
        foreach (var c in ContextItems)
            if (c.Page.ViewModel is IPageViewModel vm) grant = grant.With(vm.GetContextGrant());
        return grant;
    }

    /// <summary>Files are worked on through their pages where a page pinned here offers it: a folder.</summary>
    public bool OffersFilePages => FilePageSources.Any();

    /// <summary>The page a file opens in, answered by the first pinned page that shows it; else why none does.</summary>
    public async Task<FilePageAnswer> PageForFileAsync(string file, CancellationToken ct)
    {
        FilePageAnswer? refused = null;
        foreach (var source in FilePageSources.ToList())
        {
            var answer = await source.PageForFileAsync(file, ct);
            if (answer.Page is not null) return answer;
            refused ??= answer;
        }
        return refused ?? FilePageAnswer.Refused("No folder is pinned to this conversation: files are worked on only inside a folder pinned to it.");
    }

    /// <summary>The pinned pages whose files can be worked on through their pages.</summary>
    private IEnumerable<IFilePageSource> FilePageSources
        => ContextItems.Select(c => c.Page.ViewModel).OfType<IFilePageSource>().Where(s => s.OffersFilePages);
}
