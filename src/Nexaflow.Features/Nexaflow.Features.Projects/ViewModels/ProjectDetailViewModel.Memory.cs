using Nexaflow.Features.Projects.Model;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>The page's part in its project's memory and plans: the tabs over them, the graph of the project, and what conversations suggest for it.</summary>
public partial class ProjectDetailViewModel
{
    /// <summary>How much of a decision makes the title of the note it is kept as.</summary>
    private const int TitleLength = 80;

    /// <summary>What the Memory tab shows.</summary>
    public ProjectMemoryViewModel Memory { get; }

    /// <summary>The person has the page in front of them.</summary>
    public void Arrive()
    {
        Overview.Arrive();
        ShowOverviewItems();
    }

    internal ProjectGraph GraphOver(IEnumerable<ProjectNote> notes, IEnumerable<LinkedConversation> conversations) =>
        new(_projectPath, notes, Backlog.Select(row => row.ToModel()), Plans.Rows.Where(row => !row.IsNew).Select(row => row.Saved), conversations);

        /// <summary>What the Plans tab shows.</summary>
        public ProjectPlansViewModel Plans { get; }

        /// <summary>Shows a plan, selected; false when the project has none with that id.</summary>
        internal bool ShowPlan(Guid id)
        {
            if (!Plans.ShowPlan(id)) return false;
            SelectedTabIndex = PlansTab;
            return true;
        }

        /// <summary>Each plan and where it stands, as the assistant is told them.</summary>
        internal IReadOnlyList<(string Title, PlanState State)> PlanLines() => [.. Plans.Rows.Where(row => !row.IsNew).Select(row => (row.Saved.Title, row.State))];

    /// <summary>Shows a file of the project in its folder, by its path in the project's.</summary>
    internal void ShowProjectFile(string relativePath)
    {
        if (System.IO.Path.GetDirectoryName(System.IO.Path.Combine(_projectPath, relativePath)) is { Length: > 0 } folder) OpenFilesRequested?.Invoke(folder);
    }

    internal IReadOnlyList<SuggestedDecision> OpenSuggestions(IReadOnlyList<LinkedConversation> conversations) =>
        IsReadOnly ? [] : ProjectSuggestions.Open(_projectPath, conversations);

    /// <summary>Keeps a decision as a note linked to the conversation it was made in, or dismisses it; either way it is not suggested
    /// again. False when that could not be saved.</summary>
    internal bool AnswerSuggestion(SuggestedDecision suggestion, bool keep)
    {
        if (IsReadOnly) return false;
        var saved = TrySave(() =>
        {
            if (keep)
                Memory.Memory.Add(new ProjectNote
                {
                    Group        = NoteGroup.Decision,
                    Title        = TitleOf(suggestion.Decision),
                    Text         = suggestion.Decision,
                    Conversation = suggestion.Conversation.Id,
                    About        = suggestion.Conversation.Item is { } item ? [$"{ProjectGraph.ItemType}:{item:D}"] : [],
                });
            ProjectSuggestions.Answer(_projectPath, suggestion);
        });
        Memory.Refresh();
        ShowOverviewItems();
        return saved;
    }

    /// <summary>The decision's first line, cut between words where it is long.</summary>
    private static string TitleOf(string decision)
    {
        var line = decision.Trim().Split('\n')[0].Trim();
        if (line.Length <= TitleLength) return line;
        var cut = line.LastIndexOf(' ', TitleLength);
        return line[..(cut > 0 ? cut : TitleLength)] + "…";
    }
}
