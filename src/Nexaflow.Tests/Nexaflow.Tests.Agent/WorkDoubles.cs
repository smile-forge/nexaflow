using System.Text;

using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Serial.Services;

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
        var ops = Add(config, Folder, "Atlas", "Maps the Contoso estate.");
        ops.SetCompletionCriteria(Folder, [new() { Text = "Every site is on the map" }]);
        ops.AddToDo(Folder, "Survey the sites", "Walk each one and note its gate.");
        ops.AddToDo(Folder, "Draw the legend", "Colours for each kind of building.");
        return config;
    }

    /// <summary>A project in a folder of its own under the projects folder, saved as the app saves one.</summary>
    public static ProjectOperations Add(ProjectsConfig config, string folder, string name, string description)
    {
        Directory.CreateDirectory(Path.Combine(config.ProjectDirectory, folder));
        var ops = new ProjectOperations(config);
        ops.ModifyProjectHeader(folder, name, description);
        return ops;
    }

    public static string FolderOf(ProjectsConfig config) => Path.Combine(config.ProjectDirectory, Folder);
}
