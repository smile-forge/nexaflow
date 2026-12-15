using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pipeline;

/// <summary>
/// What the stages of one document's reading keep of their own work from one reading to the next, for a stage that asks — kept by the
/// piece each was made from, so a piece read again as the same object finds what was made of it last time, and one nothing holds any
/// more lets go of what was made of it.
///
/// <para>
/// The engine holds one for each document it reads, hands it to the language's stages with the showing (<see cref="Engine.ContentShowing.Memory"/>)
/// and to its edit handling with the edit (<see cref="Engine.Editing.ContentEdit.Memory"/>), and decides nothing with it: which edit
/// changes what a stage made is the stage's to know, and the edit handling's, which forgets what an edit reaches beyond the piece it
/// writes in. What a stage keeps turns on its piece and on whatever else the stage says it turns on, which the stage keeps beside it
/// and holds against what it is handed — a count carried in from the pieces before, the facts a document's other parts say.
/// </para>
/// <para>
/// Only what a stage asks to keep is kept, and only while the piece it was made from is held by the reading — so a stage that keeps
/// nothing costs nothing, and a piece written over takes what was made of it with it.
/// </para>
/// </summary>
public sealed class StageMemory
{
    /// <summary>What each stage kept, by the piece it was made from.</summary>
    private readonly ConcurrentDictionary<object, ConditionalWeakTable<ContentNode, object>> _kept = new();

    /// <summary>What each stage kept of its work on the document as a whole, by the stage.</summary>
    private readonly ConcurrentDictionary<object, object> _whole = new();

    /// <summary>What <paramref name="stage"/> kept of its work on the whole document, or null where it kept nothing.</summary>
    public T? Recalled<T>(object stage) where T : class => _whole.TryGetValue(stage, out var made) ? made as T : null;

    /// <summary>Keeps <paramref name="made"/> as what <paramref name="stage"/> made of the whole document, in the place of what it made before.</summary>
    public void Keep(object stage, object made) => _whole[stage] = made;

    /// <summary>What <paramref name="stage"/> kept of what it made from <paramref name="piece"/>, or null where it kept nothing for it.</summary>
    public T? Recalled<T>(object stage, ContentNode piece) where T : class =>
        _kept.TryGetValue(stage, out var kept) && kept.TryGetValue(piece, out var made) ? made as T : null;

    /// <summary>Keeps <paramref name="made"/> as what <paramref name="stage"/> made of <paramref name="piece"/>, for as long as the piece is held.</summary>
    public void Keep(object stage, ContentNode piece, object made) =>
        _kept.GetOrAdd(stage, static _ => new ConditionalWeakTable<ContentNode, object>()).AddOrUpdate(piece, made);

    /// <summary>Forgets what <paramref name="stage"/> made of <paramref name="piece"/>.</summary>
    public void Forget(object stage, ContentNode piece)
    {
        if (_kept.TryGetValue(stage, out var kept)) kept.Remove(piece);
    }

    /// <summary>Forgets everything <paramref name="stage"/> kept — what an edit found that everything the stage made turns on changed.</summary>
    public void Forget(object stage)
    {
        _kept.TryRemove(stage, out _);
        _whole.TryRemove(stage, out _);
    }

    /// <summary>What <paramref name="stage"/> made of the whole of <paramref name="tree"/> — the tree it handed on — or null where it kept none.</summary>
    public ContentNode? Made(object stage, ContentNode tree) => Recalled<MadeOf>((stage, Whole), tree)?.Tree;

    /// <summary>
    /// What a stage makes of <paramref name="tree"/>, told <paramref name="change"/>: followed by <paramref name="follow"/> from what it made of the tree
    /// the change was made from — handed that tree and what it made of it — where it kept that and <paramref name="follow"/> can say; made whole by
    /// <paramref name="whole"/> otherwise, with no change to tell. Kept either way, for the next tree it is handed.
    /// </summary>
    public StagedTree Staged(object stage, ContentNode tree, SyntaxChange? change, Func<ContentNode, ContentNode> whole,
                             Func<ContentNode, ContentNode, StagedTree?> follow)
    {
        var staged = change is not null && this.Made(stage, change.Before) is { } before && follow(change.Before, before) is { } followed
            ? followed
            : new StagedTree(whole(tree), null);

        this.Keep((stage, Whole), tree, new MadeOf(staged.Tree));
        return staged;
    }

    /// <summary>What a stage's work on the whole tree is kept under, beside what it keeps of each piece.</summary>
    private static readonly object Whole = new();

    /// <summary>What a stage made of a whole tree.</summary>
    private sealed record MadeOf(ContentNode Tree);
}
