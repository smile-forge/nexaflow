using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Ast;

/// <summary>
/// What a document's stages keep of their own work (<see cref="StageMemory"/>): found again by the very piece it was made from, kept apart
/// for each stage, and forgotten a piece or a stage at a time.
/// </summary>
[TestClass]
[CoversNode("windowed-reading")]
public class StageMemoryTests
{
    private static readonly object Naming = new();
    private static readonly object Formatting = new();

    [TestMethod]
    public void WhatAStageKeptIsFoundByThePieceItWasMadeFrom()
    {
        var memory = new StageMemory();
        var piece = ContentNode.Leaf("word", "kept", offset: 0);
        var alike = ContentNode.Leaf("word", "kept", offset: 0);
        var made = ContentNode.Leaf("word", "made", offset: 0);

        memory.Keep(Naming, piece, made);

        Assert.AreSame(made, memory.Recalled<ContentNode>(Naming, piece));
        Assert.IsNull(memory.Recalled<ContentNode>(Naming, alike), "a piece reading alike is another piece: only the same one finds it");
        Assert.IsNull(memory.Recalled<ContentNode>(Formatting, piece), "each stage keeps its own");
        Assert.IsNull(memory.Recalled<string>(Naming, piece), "asked for as something it is not, it is not there");
    }

    [TestMethod]
    public void WhatIsForgottenIsGone_APieceOrAStageAtATime()
    {
        var memory = new StageMemory();
        var one = ContentNode.Leaf("word", "one", offset: 0);
        var two = ContentNode.Leaf("word", "two", offset: 3);

        memory.Keep(Naming, one, "named one");
        memory.Keep(Naming, two, "named two");
        memory.Keep(Formatting, one, "formatted one");

        memory.Forget(Naming, one);
        Assert.IsNull(memory.Recalled<string>(Naming, one));
        Assert.AreEqual("named two", memory.Recalled<string>(Naming, two));
        Assert.AreEqual("formatted one", memory.Recalled<string>(Formatting, one), "forgetting one stage's leaves the others'");

        memory.Forget(Formatting);
        Assert.IsNull(memory.Recalled<string>(Formatting, one));
        Assert.AreEqual("named two", memory.Recalled<string>(Naming, two));
    }

    [TestMethod]
    public void KeptAgain_ThePieceHoldsWhatWasMadeLast()
    {
        var memory = new StageMemory();
        var piece = ContentNode.Leaf("word", "kept", offset: 0);

        memory.Keep(Naming, piece, "first");
        memory.Keep(Naming, piece, "second");

        Assert.AreEqual("second", memory.Recalled<string>(Naming, piece));
    }
}
