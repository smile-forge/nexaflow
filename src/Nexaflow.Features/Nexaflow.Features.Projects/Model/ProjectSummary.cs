using System.IO;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// One project as a bucket's list knows it: its folder, the name it goes by (the folder's when the project names
/// none), its markdown description, how many backlog items it holds, when it was last written, and the Mermaid pie of its
/// backlog by status, which is worked out when it is first shown. Nothing here is in the display language.
/// </summary>
/// <param name="FolderName">The project's folder, under its bucket's root — the id the read tools and a search's hits speak.</param>
/// <param name="FolderPath">The folder's absolute path: what is opened, moved and shown in the explorer.</param>
public sealed record ProjectSummary(
    string FolderName,
    string FolderPath,
    string DisplayName,
    string Description,
    int BacklogCount,
    DateTime? LastUpdate)
{
    private readonly Lazy<string>? _statusChart;

    /// <summary>The summary of the project in <paramref name="folder"/>, read through <paramref name="ops"/>.</summary>
    /// <param name="statusChart">Makes <see cref="StatusChart"/>, which opens every backlog item.</param>
    public static ProjectSummary Of(ProjectOperations ops, string folder, ProjectInfo info, int backlogCount, Func<string> statusChart) => new(
        folder,
        Path.Combine(ops.RootPath, folder),
        string.IsNullOrWhiteSpace(info.Name) ? folder : info.Name,
        info.Description,
        backlogCount,
        info.LastUpdate,
        new Lazy<string>(statusChart));

    private ProjectSummary(string folderName, string folderPath, string displayName, string description, int backlogCount,
                           DateTime? lastUpdate, Lazy<string> statusChart)
        : this(folderName, folderPath, displayName, description, backlogCount, lastUpdate) => _statusChart = statusChart;

    /// <summary>The project in <paramref name="folder"/> whose file cannot be read: listed under its folder's name, saying why.</summary>
    public static ProjectSummary Unreadable(ProjectOperations ops, string folder, string reason)
        => new(folder, Path.Combine(ops.RootPath, folder), folder, string.Empty, 0, null) { ReadFailure = reason };

    /// <summary>The backlog-by-status pie as a fenced Mermaid block; empty for an empty backlog.</summary>
    public string StatusChart => _statusChart?.Value ?? string.Empty;

    /// <summary>Why the project cannot be read, or null when it was.</summary>
    public string? ReadFailure { get; init; }

    /// <summary>The first two non-empty lines of the description, joined: what a list row shows under the name.</summary>
    public string DescriptionPreview => Preview(Description);

    /// <summary>The summary pane's document: the status pie, then the description, whichever of them there is.</summary>
    public string DetailMarkdown =>
        string.Join("\n\n", new[] { StatusChart, Description }.Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>The backlog count as the assistant reads it: English, whatever the display language.</summary>
    public string CountsForModel => ReadFailure is { } why ? $"it cannot be read: {why}"
        : BacklogCount == 0 ? "No backlog items" : $"{BacklogCount} backlog item(s)";

    /// <summary>The first two non-empty lines of <paramref name="description"/>, joined by a space.</summary>
    public static string Preview(string description) =>
        string.IsNullOrWhiteSpace(description)
            ? string.Empty
            : string.Join(" ", description.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2));
}
