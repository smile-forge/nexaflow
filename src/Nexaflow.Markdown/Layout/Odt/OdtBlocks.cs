using System.Collections;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// The text's blocks, in order: every element <c>office:text</c> holds, each block's part made the first time something asks for it
/// (<see cref="ContentPart.ChildAt"/>) — so pages filled from thousands of blocks make parts only for those an edit reaches and a reader sees, and
/// a filling kept from an earlier reading is matched against this one block by block, by the very blocks they are (<see cref="Node"/>).
/// </summary>
internal sealed class OdtBlocks : IReadOnlyList<ContentPart>
{
    private readonly ContentPart _text;

    /// <summary>Where each block stands among everything the text holds.</summary>
    private readonly int[] _at;

    /// <summary>The blocks <paramref name="text"/>, the text's part, holds.</summary>
    public OdtBlocks(ContentPart text)
    {
        _text = text;

        var children = text.Node.Children;
        var count = 0;
        for (var index = 0; index < children.Count; index++)
            if (Block(children[index])) count++;

        // Inside something worked out rather than written, everything the text holds is worked out too, and none of it is a block: asked of
        // the first, which stands for them all.
        if (count > 0 && text.ChildAt(First(children)).Derived) count = 0;

        _at = new int[count];
        count = 0;
        for (var index = 0; index < children.Count && count < _at.Length; index++)
            if (Block(children[index])) _at[count++] = index;

        static int First(IReadOnlyList<ContentNode> children)
        {
            var index = 0;
            while (!Block(children[index])) index++;
            return index;
        }
    }

    /// <summary>Whether <paramref name="held"/>, something the text holds, is one of its blocks: an element, and not something a stage hung on it.</summary>
    private static bool Block(ContentNode held) => held is OdtElementNode && !held.IsDerived;

    public int Count => _at.Length;

    /// <summary>The part block <paramref name="block"/> is — made the first time it is asked for, and the same part every time after.</summary>
    public ContentPart this[int block] => _text.ChildAt(_at[block]);

    /// <summary>The node block <paramref name="block"/> is, with no part made.</summary>
    public ContentNode Node(int block) => _text.Node.Children[_at[block]];

    public IEnumerator<ContentPart> GetEnumerator()
    {
        for (var block = 0; block < _at.Length; block++) yield return this[block];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
