using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>One change of the project's history as the overview shows it.</summary>
/// <param name="IsNew">The assistant made it since the person was last here.</param>
public sealed record OverviewChange(string When, string Who, string What, bool IsNew);

/// <summary>A backlog item as the overview shows it.</summary>
public sealed record OverviewItem(Guid Id, string Title, string StatusLabel, string StatusSwatch, string Note);

/// <summary>A run of a task that waits for the person, as the overview shows it.</summary>
public sealed record OverviewRun(Guid Task, string Title, string Note);

/// <summary>A conversation as the overview shows it.</summary>
public sealed record OverviewConversation(LinkedConversation Conversation)
{
    public string Title   => Conversation.Title;
    public string When    => ProjectTimes.Shown(Conversation.StartedAt);
    public string Summary => Conversation.Summary.Length > 0 ? Conversation.Summary : Str.Get("Projects.Overview.NotSummarised");
    public IReadOnlyList<string> Decisions => Conversation.Decisions;
    public bool HasDecisions => Decisions.Count > 0;
}

/// <summary>
/// The tab a project opens on: what has happened in it, what the assistant did marked since the person was last here, what is under
/// way, what waits on somebody, and the conversations started from it. It is made from the page's own backlog and the project's
/// history each time it is shown, and as they change while it shows.
/// </summary>
public sealed partial class ProjectOverviewViewModel : ObservableObject
{
    /// <summary>How many changes are listed.</summary>
    private const int ChangesShown = 40;

    private readonly ProjectDetailViewModel _page;
    private readonly ProjectOperations _ops;
    private readonly IShellServices? _shell;
    private readonly IAIService? _ai;
    private readonly ProjectVisits? _visits;

    private Guid _project;
    private DateTime? _lastVisit;
    private int _loadsOfConversations;

    /// <summary>What the assistant has done since the person was last here, in a sentence.</summary>
    [ObservableProperty] private string _sinceText = string.Empty;

    /// <summary>The project's changes, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoChanges))]
    private IReadOnlyList<OverviewChange> _changes = [];

    /// <summary>The items started and not finished, in the backlog's order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNothingUnderWay))]
    private IReadOnlyList<OverviewItem> _underWay = [];

    /// <summary>The open items that wait on somebody or something, in the backlog's order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNothingWaiting))]
    private IReadOnlyList<OverviewItem> _waiting = [];

    /// <summary>The conversations started from the project, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoConversations))]
    private IReadOnlyList<OverviewConversation> _conversations = [];

    public bool HasNoChanges       => Changes.Count == 0;
    public bool HasNothingUnderWay => UnderWay.Count == 0;
    public bool HasNothingWaiting  => Waiting.Count == 0;
    public bool HasNoConversations => Conversations.Count == 0;

    internal ProjectOverviewViewModel(ProjectDetailViewModel page, ProjectOperations ops, IShellServices? shell, IAIService? ai, ProjectVisits? visits)
    {
        _page   = page;
        _ops    = ops;
        _shell  = shell;
        _ai     = ai;
        _visits = visits;
        if (_ai is not null) _ai.ConversationArtifactSaved += OnConversationNoted;
    }

    /// <summary>The page is open on <paramref name="project"/>: from here on, this is the visit. Empty for a project with no id yet.</summary>
    private bool _isHere;

    /// <summary>The project the page is of. Empty for one with no id yet.</summary>
    internal void Of(Guid project)
    {
        if (project == _project || project == Guid.Empty) return;
        _project = project;
        if (_isHere) BeginVisit();
    }

    /// <summary>The person has the page in front of them: from here on, this is the visit. A page only pinned to a conversation is never
    /// visited, so what the assistant does through it is still news.</summary>
    internal void Arrive()
    {
        if (_isHere) return;
        _isHere = true;
        if (_project != Guid.Empty) BeginVisit();
    }

    private void BeginVisit()
    {
        _lastVisit = _visits?.LastVisit(_project);
        _visits?.Remember(_project, _ops.Now);
    }

    /// <summary>The page closed.</summary>
    internal void Leave()
    {
        if (_ai is not null) _ai.ConversationArtifactSaved -= OnConversationNoted;
        if (_isHere && _project != Guid.Empty) _visits?.Remember(_project, _ops.Now);
    }

    /// <summary>Shows the project as it now stands.</summary>
    internal void Show(IReadOnlyList<ProjectActivityEntry> history, IEnumerable<BacklogItemViewModel> backlog, IReadOnlyList<AgentTaskRun> runs)
    {
        ForYou = Kept(ForYou, runs.Where(run => run.NeedsPerson).Select(run => new OverviewRun(run.Task, run.Title, $"{ProjectWords.State(run.State)}  ·  {ProjectTimes.Shown(run.Started)}")));
        var fresh = history.Count(IsNew);
        Changes = Kept(Changes, history.Reverse().Take(ChangesShown).Select(entry =>
            new OverviewChange(ProjectTimes.Shown(entry.At), ProjectWords.Actor(entry.By), ProjectWords.Change(entry, _page.Config), IsNew(entry))));
        SinceText = _lastVisit is not { } last ? Str.Get("Projects.Overview.FirstVisit")
                  : fresh == 0                 ? Str.Format("Projects.Overview.NothingNewFormat", ProjectTimes.Shown(last))
                  :                              Str.Format("Projects.Overview.NewFormat", fresh, ProjectTimes.Shown(last));

        var open = backlog.Where(row => !_ops.IsClosed(row.StatusKey)).ToList();
        UnderWay = Kept(UnderWay, open.Where(row => _ops.IsUnderWay(row.StatusKey)).Select(Item));
        Waiting  = Kept(Waiting, open.Where(row => row.IsWaiting).Select(Item));
    }

    /// <summary>The rows shown where <paramref name="now"/> says the same: rows drawn again for nothing lose a press that lands meanwhile.</summary>
    private static IReadOnlyList<T> Kept<T>(IReadOnlyList<T> shown, IEnumerable<T> now)
    {
        var rows = now.ToList();
        return shown.SequenceEqual(rows) ? shown : rows;
    }

    private bool IsNew(ProjectActivityEntry entry) => entry.By == ProjectActor.Agent && entry.At > _lastVisit;

    private static OverviewItem Item(BacklogItemViewModel row) => new(row.Id, row.Title, row.StatusLabel, row.StatusSwatch, row.RowNote);

    /// <summary>The conversations started from the project, newest first.</summary>
    internal async Task<IReadOnlyList<LinkedConversation>> ReadConversationsAsync() =>
        _ai is null ? [] : await ProjectConversations.LoadAsync(_ai, _project);

    /// <summary>Lists the conversations again. Only the last asked for is shown, whichever is read first.</summary>
    public async Task ShowConversationsAsync()
    {
        var load = ++_loadsOfConversations;
        var read = await ReadConversationsAsync();
        if (load != _loadsOfConversations) return;
        Conversations = [.. read.Select(conversation => new OverviewConversation(conversation))];
        Suggestions   = _page.OpenSuggestions(read);
    }

    /// <summary>A conversation has just been summarised, which may be one of these.</summary>
    private void OnConversationNoted(string conversation) => _ = _shell?.RunOnUiAsync(() => _ = ShowConversationsAsync());

    [RelayCommand]
    private void OpenItem(OverviewItem item) => _page.ShowItem(item.Id);

    [RelayCommand]
    private void OpenConversation(OverviewConversation conversation) => _page.OpenConversation(conversation.Conversation.Id);

    /// <summary>What was decided in the project's conversations and is neither in its memory nor dismissed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    private IReadOnlyList<SuggestedDecision> _suggestions = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    [RelayCommand]
    private void KeepSuggestion(SuggestedDecision suggestion)
    {
        if (_page.AnswerSuggestion(suggestion, keep: true)) Suggestions = [.. Suggestions.Where(one => one != suggestion)];
    }

    [RelayCommand]
    private void DismissSuggestion(SuggestedDecision suggestion)
    {
        if (_page.AnswerSuggestion(suggestion, keep: false)) Suggestions = [.. Suggestions.Where(one => one != suggestion)];
    }

    /// <summary>The runs of the project's tasks that wait to be answered or looked over, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasForYou))]
    private IReadOnlyList<OverviewRun> _forYou = [];

    public bool HasForYou => ForYou.Count > 0;

    [RelayCommand]
    private void OpenTask(OverviewRun run) => _page.ShowTask(run.Task);
}
