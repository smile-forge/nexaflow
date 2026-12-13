using System.Runtime.InteropServices;

using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>A node's parts, copied for a stage to put some of them in other parts' places.</summary>
internal static class OdtChildren
{
    /// <summary><paramref name="children"/> as an array of their own, copied as a span where they are held as one.</summary>
    public static ContentNode[] Copied(IReadOnlyList<ContentNode> children) => children switch
    {
        ContentNode[] held => held.AsSpan().ToArray(),
        List<ContentNode> held => CollectionsMarshal.AsSpan(held).ToArray(),
        _ => [.. children],
    };

    /// <summary>A piece's own parts, copied to be written over: read where they are held.</summary>
    public static ContentNode[] Copied(ContentList<ContentNode> children) => children.AsSpan().ToArray();
}
