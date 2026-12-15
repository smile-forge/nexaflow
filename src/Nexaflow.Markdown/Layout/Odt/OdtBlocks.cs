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

    /// <summary>Where each block stands among everything the text holds — or null where everything it holds is a block, each where it stands.</summary>
    private readonly int[]? _at;

    private readonly int _count;

    /// <summary>
    /// The blocks <paramref name="text"/>, the text's part, holds — standing where they stood in <paramref name="before"/>, the blocks an earlier
    /// reading of the text found, wherever they stand the same, so a keystroke that moves no block among what the text holds makes nothing of where
    /// they stand.
    /// </summary>
    public OdtBlocks(ContentPart text, OdtBlocks? before = null)
    {
        _text = text;

        var children = text.Node.Children;
        var count = 0;
        for (var index = 0; index < children.Count; index++)
            if (Block(children[index])) count++;

        // Inside something worked out rather than written, everything the text holds is worked out too, and none of it is a block: asked of
        // the first, which stands for them all.
        if (count > 0 && text.ChildAt(First(children)).Derived) count = 0;

        _count = count;
        if (count == children.Count) return;

        _at = before?._at is { } stood && StandTheSame(stood, children, count) ? stood : Where(children, count);

        static int First(IReadOnlyList<ContentNode> children)
        {
            var index = 0;
            while (!Block(children[index])) index++;
            return index;
        }
    }

    /// <summary>Where each of the <paramref name="count"/> blocks among <paramref name="children"/> stands.</summary>
    private static int[] Where(ContentList<ContentNode> children, int count)
    {
        var at = new int[count];
        var found = 0;
        for (var index = 0; index < children.Count && found < at.Length; index++)
            if (Block(children[index])) at[found++] = index;

        return at;
    }

    /// <summary>Whether the <paramref name="count"/> blocks among <paramref name="children"/> stand where <paramref name="stood"/> says.</summary>
    private static bool StandTheSame(int[] stood, ContentList<ContentNode> children, int count)
    {
        if (stood.Length != count) return false;

        var found = 0;
        for (var index = 0; index < children.Count && found < count; index++)
            if (Block(children[index]) && stood[found++] != index) return false;

        return true;
    }

    /// <summary>Whether <paramref name="held"/>, something the text holds, is one of its blocks: an element, and not something a stage hung on it.</summary>
    private static bool Block(ContentNode held) => held is OdtElementNode && !held.IsDerived;

    public int Count => _count;

    /// <summary>Where block <paramref name="block"/> stands among everything the text holds.</summary>
    private int Held(int block) => _at is null ? block : _at[block];

    /// <summary>The part block <paramref name="block"/> is — made the first time it is asked for, and the same part every time after.</summary>
    public ContentPart this[int block] => _text.ChildAt(Held(block));

    /// <summary>The node block <paramref name="block"/> is, with no part made.</summary>
    public ContentNode Node(int block) => _text.Node.Children[Held(block)];

    public IEnumerator<ContentPart> GetEnumerator()
    {
        for (var block = 0; block < _count; block++) yield return this[block];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
