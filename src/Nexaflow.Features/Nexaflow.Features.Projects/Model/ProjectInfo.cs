namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A project in memory: what <see cref="ProjectStore"/> keeps in its <c>project.json</c>, and its <see cref="Backlog"/>, whose
/// items each have a file of their own. A project still in the single <c>.project</c> file of an earlier version is read into the
/// same shape (<see cref="ProjectMigration"/> maps the oldest forward), its <see cref="SchemaVersion"/> saying so.
/// </summary>
public class ProjectInfo
{
    /// <summary>The current on-disk schema version: the <c>.nf</c> folder.</summary>
    public const int CurrentSchemaVersion = 3;

    /// <summary>The last version kept in a single <c>.project</c> file.</summary>
    public const int SingleFileSchemaVersion = 2;

    /// <summary>On-disk schema version. Below <see cref="CurrentSchemaVersion"/> the project was read from its single file and
    /// needs upgrading before it can be changed.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>What the project is known by wherever its folder is moved. Empty until it is first written.</summary>
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Markdown.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>The "should this be true?" acceptance list.</summary>
    public List<CompletionCriterion> CompletionCriteria { get; set; } = [];

    public string? SolutionFile { get; set; }
    public DateTime? LastUpdate { get; set; }
    public List<BacklogItem> Backlog { get; set; } = [];

    /// <summary>What the file holds that this version does not know, written back as it was.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }
}
