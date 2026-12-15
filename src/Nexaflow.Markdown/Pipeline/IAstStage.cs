using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pipeline;

/// <summary>
/// One actor between the parser and the builder: a tree in, a tree out.
///
/// <para>
/// <strong>The one rule every stage obeys is that the tree still prints as the source it came from.</strong>
/// A stage may nest differently, replace a piece with another piece, or hang something underneath — as
/// long as the characters that come back out are the ones that went in. That is what lets the tree,
/// rather than the string, be the thing that is edited: what is drawn points back at it, an edit changes
/// it, and it can always say what it is in source again.
/// </para>
/// <para>
/// Anything a stage wants to say that the characters do not say is a <em>derived</em> part
/// (<see cref="Roles.Derived"/>): zero width, printing as nothing, hung underneath the piece it is about.
/// That is how a stage records what a macro means, which accidental a note actually prints, or which
/// syllable sits under it, without the round trip having to be re-argued each time.
/// </para>
/// <para>
/// <strong>Told what changed, where what made the tree can say.</strong> A parser that read again only what a change reached says
/// what it made again (<see cref="SyntaxChange"/>), and a stage handed that says what it changed in turn — so each works from where
/// the tree changed rather than finding it out again, and the builder lays only what the change reached. A stage that cannot say
/// hands on none, and every stage after it works its tree over whole: one path that is always right, and one that is quick where
/// every stage before it could say.
/// </para>
/// </summary>
public interface IAstStage
{
    /// <summary>What this stage is called, for the failure message when it breaks the one rule.</summary>
    string Name { get; }

    /// <summary>The same content, read further.</summary>
    ContentNode Run(ContentNode tree);

    /// <summary>
    /// The same content, read further — <paramref name="tree"/> made from the tree this stage was handed last by
    /// <paramref name="change"/>, where what made it could say how — and what this stage changed to make it from what it made last;
    /// none, for a stage that works its tree over whole.
    /// </summary>
    StagedTree Run(ContentNode tree, SyntaxChange? change) => new(this.Run(tree), null);
}

/// <summary>
/// A stage that promotes pieces of what it works over into the outline, hanging an outline part on each (<see cref="Kinds.Outline"/>,
/// <see cref="OutlineMark"/>) — markdown's headings. Only what such a stage worked over can hold a piece promoted, so the outline of a unit
/// none of whose stages is one is its blocks alone, counted without looking inside any of them.
/// </summary>
public interface IOutlineStage : IAstStage;

/// <summary>
/// A stage whose finding is slow to make — a spelling checked, a grammar consulted — so it is made in two halves. What it finds
/// is made away from the thread that lays content out, from the characters alone (<see cref="Find"/>); what it found is hung on
/// the tree at once, wherever it has landed (<see cref="Apply"/>).
///
/// <para>
/// Only the engine runs one: it keeps what each finds by the characters it was found in, lays the content without it until it
/// lands, and lays it again when it does. Run as any other stage, it has found nothing yet, and hands the tree back as it was.
/// </para>
/// </summary>
public interface ISlowStage : IAstStage
{
    /// <summary>
    /// What this stage finds in <paramref name="tree"/>, or null where nothing is worth keeping — a reading a later version replaced.
    /// Called on any thread, and of nothing but the characters the tree prints as and what it says it turns on (<see cref="Basis"/>).
    /// </summary>
    object? Find(ContentNode tree);

    /// <summary><paramref name="tree"/> with what was found in its characters hung on it.</summary>
    ContentNode Apply(ContentNode tree, object found);

    /// <summary>Nothing found yet: the tree as it was.</summary>
    ContentNode IAstStage.Run(ContentNode tree) => tree;

    /// <summary>
    /// What, beside the characters, what this stage finds turns on — the version of a whole reading it is found in, and where in it the
    /// tree stands — kept with what it found, compared by value; null where the characters are all it turns on.
    /// </summary>
    object? Basis => null;

    /// <summary>
    /// What this stage's work takes turns with — a whole reading, each version of which is parsed from the last — or null where each piece
    /// is done on its own. Work taking turns with the same thing is done one piece at a time, the newest asked for first: the newer a piece,
    /// the likelier it is what is shown, and the likelier the pieces asked before it were replaced, which <see cref="Find"/> says at once.
    /// </summary>
    object? TakesTurnsWith => null;

    /// <summary><paramref name="tree"/> as it is shown until what this stage finds in it lands: as it was, unless the stage can say something already.</summary>
    ContentNode Meanwhile(ContentNode tree) => tree;

    /// <summary>
    /// <see cref="Apply(ContentNode, object)"/>, told <paramref name="change"/> — what made <paramref name="tree"/> from the tree this stage was handed
    /// last, where what made it could say — and saying what it changed of what it made then; none, for a stage that hangs what it found on the
    /// whole tree.
    /// </summary>
    StagedTree Apply(ContentNode tree, object found, SyntaxChange? change) => new(this.Apply(tree, found), null);

    /// <summary><see cref="Meanwhile(ContentNode)"/>, told <paramref name="change"/> as <see cref="Apply(ContentNode, object, SyntaxChange?)"/> is.</summary>
    StagedTree Meanwhile(ContentNode tree, SyntaxChange? change) => new(this.Meanwhile(tree), null);
}

/// <summary>
/// What a slow stage found, where finding it changed what the stage finds for more of the reading than the tree it was found for — code
/// parsed again, colouring otherwise whatever a comment just opened now runs over: where else, as a later version of the reading stands.
/// </summary>
public interface ISlowFindingReaches
{
    /// <summary>The stretches of the reading, as <paramref name="now"/> — a version of it — stands, that are found otherwise now; none, for another reading.</summary>
    IEnumerable<(int Start, int End)> Reaches(IReadingSyntax now);
}

/// <summary>An <see cref="IAstStage"/> written as a function, for a stage with no state to keep.</summary>
public sealed class AstStage(string name, Func<ContentNode, ContentNode> run) : IAstStage
{
    public string Name { get; } = name;

    public ContentNode Run(ContentNode tree) => run(tree);
}
