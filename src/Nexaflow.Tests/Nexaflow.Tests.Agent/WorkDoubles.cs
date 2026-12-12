using System.Text;

using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Serial.Services;
using Nexaflow.Features.WindowsSearch;
using Nexaflow.Features.WindowsSearch.Services;

namespace Nexaflow.Tests.Agent;

/// <summary>The far end of a serial port that is not there: how it was opened, what was written to it, and what a test says it
/// sends back. No port of this computer is opened.</summary>
internal sealed class FakeSerialEnd : ISerialLink
{
    public bool IsOpen { get; private set; }

    public List<(string Port, SerialSettings Settings)> Openings { get; } = [];

    public List<byte[]> Written { get; } = [];

    /// <summary>What the far end sends on each write, or null for silence.</summary>
    public string? Replies { get; set; }

    /// <summary>True for a port another program holds.</summary>
    public bool Held { get; set; }

    public event Action<byte[]>? Received;

    public event Action<string>? Faulted;

    public void Open(string port, SerialSettings settings)
    {
        if (Held) throw new UnauthorizedAccessException();
        Openings.Add((port, settings));
        IsOpen = true;
    }

    public void Close() => IsOpen = false;

    public Task WriteAsync(byte[] data, CancellationToken ct)
    {
        Written.Add(data);
        if (Replies is { } reply) Arrive(reply);
        return Task.CompletedTask;
    }

    /// <summary>The far end sends <paramref name="text"/>.</summary>
    public void Arrive(string text) => Received?.Invoke(Encoding.UTF8.GetBytes(text));

    public void Unplug(string why) => Faulted?.Invoke(why);

    public bool Dtr { get; set; }

    public bool Rts { get; set; }

    public void Dispose() => IsOpen = false;
}

/// <summary>A search index that holds what a test says it does. The Windows Search index is never asked.</summary>
internal sealed class FakeSearchIndex : ISearchIndex
{
    /// <summary>The files the index knows: every query of it finds these.</summary>
    public List<string> Holds { get; } = [];

    /// <summary>True for an index whose service is not running.</summary>
    public bool Down { get; set; }

    public IndexCoverageKind Covers { get; set; } = IndexCoverageKind.Full;

    /// <summary>Where each query asked was asked.</summary>
    public List<string> Asked { get; } = [];

    public Task<SearchResults> SearchAsync(ParsedQuery parsed, string root, CancellationToken ct, int maxResults = 500)
    {
        Asked.Add(root);
        return Task.FromResult(Answer());
    }

    public Task<SearchResults> SearchAcrossAsync(ParsedQuery parsed, IReadOnlyList<string> drives, CancellationToken ct, int maxResults = 500)
    {
        Asked.Add(string.Join('|', drives));
        return Task.FromResult(Answer());
    }

    public IndexCoverageKind Coverage(string path) => Covers;

    public IReadOnlyList<IndexScopeRule> RulesFor(string path) => [new(path, IsIncluded: true, IsDefault: false)];

    public void Dispose() { }

    private SearchResults Answer() => Down
        ? new([], SearchOrigin.IndexUnavailable)
        : new([.. Holds.Select(path => new SearchResultEntry
        {
            FilePath  = path,
            FileName  = Path.GetFileName(path),
            Directory = Path.GetDirectoryName(path) ?? string.Empty,
        })], SearchOrigin.Index);
}

/// <summary>A projects folder of the test's own: one project, Atlas, described, with one criterion and two backlog items. The
/// user's projects are neither read nor written.</summary>
internal static class ProjectFixture
{
    public const string Folder = "atlas";

    /// <summary>A new projects folder, and the settings that name it and its shelf and archive beneath the same temp folder.</summary>
    public static ProjectsConfig Create()
    {
        var root = TestTemp.CreateSubdirectory("projects-").FullName;
        var config = new ProjectsConfig
        {
            EnableProjects   = true,
            ProjectDirectory = Path.Combine(root, "active"),
            ArchiveDirectory = Path.Combine(root, "archive"),
            ShelfDirectory   = Path.Combine(root, "shelf"),
        };
        ProjectOperations.SaveProjectAt(Path.Combine(config.ProjectDirectory, Folder), new ProjectInfo
        {
            Name               = "Atlas",
            Description        = "Maps the Contoso estate.",
            CompletionCriteria = [new() { Text = "Every site is on the map" }],
            Backlog            =
            [
                new() { Title = "Survey the sites", Description = "Walk each one and note its gate." },
                new() { Title = "Draw the legend", Description = "Colours for each kind of building." },
            ],
        });
        return config;
    }

    public static string FolderOf(ProjectsConfig config) => Path.Combine(config.ProjectDirectory, Folder);
}
