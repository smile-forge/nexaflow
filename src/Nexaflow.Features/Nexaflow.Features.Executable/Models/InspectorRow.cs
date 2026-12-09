using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common;
using Nexaflow.Interaction.Tree;

namespace Nexaflow.Features.Executable.Models;

/// <summary>
/// What a row's value says about the binary, which the view colours: a valid signature, an opt-in the image left out, a section
/// that is both writable and executable. <see cref="None"/> for an ordinary fact.
/// </summary>
public enum InspectorTone
{
    None,
    Success,
    Warning,
    Danger,
}

/// <summary>
/// One label/value line in an inspector card. <see cref="Target"/> is set when the value names a
/// place in the file, which is what turns the row into a "View in hex" jump.
/// </summary>
public sealed partial class InspectorRow : ObservableObject
{
    public InspectorRow(string label, string? value, string? detail = null, FileByteRange? target = null)
    {
        Label  = label;
        Value  = value ?? string.Empty;
        Detail = detail;
        Target = target;
    }

    public string  Label  { get; }
    public string  Value  { get; }
    public string? Detail { get; }

    /// <summary>The bytes this row describes, when it describes any. Null rows have no hex jump.</summary>
    public FileByteRange? Target { get; }

    public bool CanJump => Target is not null;

    /// <summary>Set while the row is a search hit, so the view can wash it.</summary>
    [ObservableProperty] private bool _isSearchHit;

    /// <summary>What the value says about the binary, coloured by the view — <see cref="InspectorTone.None"/> for an ordinary row.</summary>
    public InspectorTone Tone { get; init; }

    /// <summary>
    /// The number a table orders this row by where its text would order it wrongly — a string's file offset, an export's ordinal.
    /// Null for a row no table sorts.
    /// </summary>
    public long? Position { get; init; }

    /// <summary>
    /// The untruncated text, when <see cref="Label"/> has been shortened for display. Copy uses
    /// this, so shortening a row for layout never costs the user the actual value.
    /// </summary>
    public string? FullText { get; init; }

    /// <summary>Everything a search should look at for this row.</summary>
    public string SearchText => Detail is { Length: > 0 } ? $"{Label} {Value} {Detail}" : $"{Label} {Value}";
}

/// <summary>A titled group of <see cref="InspectorRow"/>s — one card in a section.</summary>
public sealed class InspectorCard(string title, IEnumerable<InspectorRow> rows)
{
    public string Title { get; } = title;
    public ObservableCollection<InspectorRow> Rows { get; } = new(rows);

    /// <summary>Extra note shown under the title, e.g. why a card is empty.</summary>
    public string? Note { get; init; }

    public bool HasRows => Rows.Count > 0;
}

/// <summary>
/// A node in one of the inspector's trees (sections, resources, dependencies). Kept generic so the
/// same template and the same right-click plumbing serve every tree in the page.
/// </summary>
public sealed partial class InspectorNode : ObservableObject, ITreeNode
{
    public InspectorNode(string label, string? detail = null, FileByteRange? target = null)
    {
        Label  = label;
        Detail = detail;
        Target = target;
        Children.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChildren));
    }

    public string  Label  { get; }
    public string? Detail { get; }

    /// <summary>The bytes this node covers, when it covers any.</summary>
    public FileByteRange? Target { get; }

    /// <summary>Payload for node-specific actions — the PE resource behind a resources-tree row, say.</summary>
    public object? Payload { get; init; }

    public ObservableCollection<InspectorNode> Children { get; } = [];

    IReadOnlyList<ITreeNode> ITreeNode.Children => Children;

    /// <summary>Whether the node has nodes under it — what its expander is drawn for.</summary>
    public bool HasChildren => Children.Count > 0;

    public bool CanJump    => Target is not null;
    public bool CanExtract { get; init; }

    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private bool _isSearchHit;

    public string SearchText => Detail is { Length: > 0 } ? $"{Label} {Detail}" : Label;

    /// <summary>This node and every descendant, depth first.</summary>
    public IEnumerable<InspectorNode> Descend()
    {
        yield return this;
        foreach (var child in Children)
            foreach (var node in child.Descend())
                yield return node;
    }

    /// <summary>
    /// The nodes from one of <paramref name="roots"/> down to this one, root first — the path a tree opens to bring it into view —
    /// or null where none of them holds it.
    /// </summary>
    public IReadOnlyList<InspectorNode>? TrailFrom(IEnumerable<InspectorNode> roots)
    {
        foreach (var root in roots)
        {
            var trail = new List<InspectorNode>();
            if (Reaches(root, trail)) return trail;
        }
        return null;
    }

    private bool Reaches(InspectorNode at, List<InspectorNode> trail)
    {
        trail.Add(at);
        if (ReferenceEquals(at, this)) return true;
        foreach (var child in at.Children)
            if (Reaches(child, trail)) return true;
        trail.RemoveAt(trail.Count - 1);
        return false;
    }
}
