using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Lines;

/// <summary>
/// Groups the lines of a stretch read line by line where nothing says which belong together — text, code no grammar reads — into runs
/// (<see cref="LineGroups"/>). Told what a change made again among the lines, it puts the lines made in the run the first line taken out stood in,
/// so a keystroke makes again the run it was typed in and every other run is the run it was.
/// </summary>
public sealed class LinesGrouped(StageMemory? memory = null) : IAstStage
{
    public string Name => "lines:grouped";

    public ContentNode Run(ContentNode tree) => LineGroups.Grouped(tree, []);

    /// <summary>The tree with its lines grouped, followed from the groups it made last where told what changed since and it kept them.</summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change) => memory is null
        ? new StagedTree(this.Run(tree), null)
        : memory.Staged(typeof(LinesGrouped), tree, change, this.Run, (was, made) => LineGroups.Followed(tree, change!, was, made, static (line, _) => line));
}
