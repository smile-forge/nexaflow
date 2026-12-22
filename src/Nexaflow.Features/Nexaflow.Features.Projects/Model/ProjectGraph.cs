using System.IO;
using Nexaflow.IO.Common;
using Nexaflow.Services.Initiatives.Graph;
using Nexaflow.Services.Initiatives.Graph.Model;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A project as one graph: its notes in their groups and topics, its backlog items and plans, the conversations started from it and the files
/// the notes name, joined by what is about what. It is made from the project's files and never saved, so it cannot disagree with them.
/// </summary>
[LocalDiskOnly("whether a file a note names is in the project's folder, under the projects folder chosen in the Projects settings")]
public sealed class ProjectGraph
{
    public const string NoteType = "note", ItemType = "item", ConversationType = "conversation", FileType = "file", GroupType = "group", TopicType = "topic", PlanType = "plan";

    private readonly KnowledgeGraph _graph = new();
    private readonly Dictionary<string, GraphNode> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _projectDir;

    public ProjectGraph(string projectDir, IEnumerable<ProjectNote> notes, IEnumerable<BacklogItem> items, IEnumerable<ProjectPlan> plans, IEnumerable<LinkedConversation> conversations)
    {
        _projectDir = projectDir;
        var held = notes.ToList();
        foreach (var plan in plans)
        {
            Node($"{PlanType}:{plan.Id:D}", PlanType, plan.Title);
            if (plan.Item is { } planned) Edge($"{PlanType}:{plan.Id:D}", $"{ItemType}:{planned:D}", "about");
        }
        foreach (var item in items)
        {
            Node(IdOf(item), ItemType, item.Title);
            if (item.Plan is { } from) Edge(IdOf(item), $"{PlanType}:{from:D}", "from");
        }
        foreach (var talk in conversations)
        {
            Node(ConversationId(talk.Id), ConversationType, talk.Title);
            if (talk.Item is { } item) Edge(ConversationId(talk.Id), $"{ItemType}:{item:D}", "about");
        }
        foreach (var note in held) Node(IdOf(note), NoteType, note.Title);

        foreach (var note in held)
        {
            var parent = Node($"{GroupType}:{note.Group}", GroupType, note.Group.ToString()).Id;
            if (note.Topic.Length > 0)
            {
                var topic = Node($"{TopicType}:{note.Group}/{note.Topic}", TopicType, note.Topic).Id;
                Edge(parent, topic, "contains");
                parent = topic;
            }
            Edge(parent, IdOf(note), "contains");
            foreach (var about in note.About)
            {
                if (about.StartsWith(FileType + ":", StringComparison.OrdinalIgnoreCase)) Node(about, FileType, about[(FileType.Length + 1)..]);
                Edge(IdOf(note), about, "about");
            }
            if (note.Conversation is { } from) Edge(IdOf(note), ConversationId(from), "from");
            if (note.ReplacedBy is { } next) Edge($"{NoteType}:{next:D}", IdOf(note), "replaces");
        }
        // What was deleted since a note named it is not in the graph, and nothing leads to it.
        _graph.Edges.RemoveAll(edge => !_nodes.ContainsKey(edge.Source) || !_nodes.ContainsKey(edge.Target));
    }

    public static string IdOf(ProjectNote note) => $"{NoteType}:{note.Id:D}";
    public static string IdOf(BacklogItem item) => $"{ItemType}:{item.Id:D}";
    private static string ConversationId(string id) => $"{ConversationType}:{id}";

    /// <summary>What <paramref name="id"/> stands for, or null for nothing there is.</summary>
    public GraphNode? Find(string id) => _nodes.GetValueOrDefault(id);

    /// <summary>
    /// The id of what <paramref name="name"/> names: an id, the title of a note, item, plan or conversation, or a file in the project's
    /// folder. Null when it names nothing, or when several things share the title.
    /// </summary>
    public string? Resolve(string name)
    {
        name = name.Trim();
        if (_nodes.TryGetValue(name, out var node)) return node.Id;
        var named = _nodes.Values.Where(one => one.Type is NoteType or ItemType or PlanType or ConversationType
                                            && (string.Equals(one.Label, name, StringComparison.OrdinalIgnoreCase)
                                             || one.Id.EndsWith(":" + name, StringComparison.OrdinalIgnoreCase))).Take(2).ToList();
        if (named.Count > 0) return named.Count == 1 ? named[0].Id : null;
        return FileNamed(name) is { } file ? $"{FileType}:{file}" : null;
    }

    /// <summary>What is within <paramref name="steps"/> links of <paramref name="id"/>, nearest first, itself left out.</summary>
    public IReadOnlyList<(GraphNode Node, int Steps)> Around(string id, int steps) =>
        [.. (GraphQuery.Walk(_graph, id, steps) ?? []).Where(found => found.Hops > 0)];

    /// <summary>The path of <paramref name="name"/> within the project's folder, or null when there is no such file in it.</summary>
    private string? FileNamed(string name)
    {
        try
        {
            var root = Path.GetFullPath(_projectDir) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(root, name));
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? Path.GetRelativePath(root, path).Replace('\\', '/') : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private GraphNode Node(string id, string type, string label)
    {
        if (_nodes.TryGetValue(id, out var there)) return there;
        var node = new GraphNode { Id = id, Type = type, Label = label };
        _nodes[id] = node;
        _graph.Nodes.Add(node);
        return node;
    }

    private void Edge(string from, string to, string relationship) =>
        _graph.Edges.Add(new GraphEdge { Source = from, Target = to, Relationship = relationship });
}
