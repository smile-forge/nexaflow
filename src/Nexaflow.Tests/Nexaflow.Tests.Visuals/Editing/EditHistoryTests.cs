using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Tests.Visuals.Editing;

/// <summary>
/// What can be taken back: the change each step wrote and the change that takes it back, a step being a stretch of writing in
/// one place, and whether what is written is what was saved.
/// </summary>
[TestClass]
[CoversNode("markdown-block-undo")]
public class EditHistoryTests
{
    [TestMethod]
    public void TypingASentenceIsOneThingDone()
    {
        var history = new EditHistory();
        var state = WrittenState.Of("A paragraph.", 0);
        var first = state;

        foreach (var character in "Several words typed ")
        {
            var next = state.OnceWritten(w => w.Writing(character.ToString()));
            Remember(history, state, next);
            state = next;
        }

        Assert.AreEqual(first, TakenBack(history, state), "one step back is before the sentence, not before its last letter");
        Assert.IsFalse(history.CanUndo);
    }

    [TestMethod]
    public void WritingSomewhereElseIsTheNextStep()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("First.\n\nSecond.", 0);

        var one = start.OnceWritten(w => w.Writing("A"));
        Remember(history, start, one);

        var elsewhere = one.MoveCaretTo(9);
        var two = elsewhere.OnceWritten(w => w.Writing("B"));
        Remember(history, one, two);

        Assert.AreEqual("AFirst.\n\nSecond.", TakenBack(history, two)!.Document.ToString(), "only the second place written in is taken back");
        Assert.AreEqual("First.\n\nSecond.", TakenBack(history, one)!.Document.ToString());
    }

    [TestMethod]
    public void BackspaceCarriesOnFromTypingInTheSamePlace()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("x", 1);

        var typed = start.OnceWritten(w => w.Writing("yz"));
        Remember(history, start, typed);

        var erased = typed.OnceWritten(w => w.ErasingBack());
        Remember(history, typed, erased);

        Assert.AreEqual(start, TakenBack(history, erased), "a slip put right is part of the same writing");
    }

    [TestMethod]
    public void WhatWasTakenBackCanBeWrittenAgain_UntilSomethingElseIsWritten()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("x", 1);
        var typed = start.OnceWritten(w => w.Writing("y"));
        Remember(history, start, typed);

        var back = TakenBack(history, typed)!;
        Assert.IsTrue(history.CanRedo);
        Assert.AreEqual(typed, TakenForward(history, back));

        TakenBack(history, typed);
        Remember(history, start, start.OnceWritten(w => w.Writing("z")));
        Assert.IsFalse(history.CanRedo, "writing something new forgets what could have been written again");
    }

    [TestMethod]
    public void AfterAnUndoTheNextEditIsAStepOfItsOwn()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("x", 1);
        var typed = start.OnceWritten(w => w.Writing("y"));
        Remember(history, start, typed);
        Remember(history, typed, typed.OnceWritten(w => w.Writing("z")));

        var back = TakenBack(history, typed.OnceWritten(w => w.Writing("z")))!;
        var again = back.OnceWritten(w => w.Writing("q"));
        Remember(history, back, again);

        Assert.AreEqual(back, TakenBack(history, again));
    }

    [TestMethod]
    public void NothingToTakeBackIsNothing()
    {
        var history = new EditHistory();

        Assert.IsNull(TakenBack(history, WrittenState.Of("x", 0)));
        Assert.IsNull(TakenForward(history, WrittenState.Of("x", 0)));
    }

    [TestMethod]
    public void OnlySoManyStepsAreKept()
    {
        var history = new EditHistory();
        var state = WrittenState.Of(string.Empty, 0);

        for (var step = 0; step < EditHistory.Limit + 20; step++)
        {
            history.Break();
            var next = state.OnceWritten(w => w.Writing("a"));
            Remember(history, state, next);
            state = next;
        }

        var undone = 0;
        while (TakenBack(history, state) is { } back) { state = back; undone++; }

        Assert.AreEqual(EditHistory.Limit, undone);
    }

    [TestMethod]
    public void BackspacingPastWhatWasTypedTakesBackToBeforeIt()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("abc", 3);
        var state = start;

        foreach (var next in new Func<WrittenState, WrittenState>[] { s => s.OnceWritten(w => w.Writing("d")), s => s.OnceWritten(w => w.ErasingBack()), s => s.OnceWritten(w => w.ErasingBack()) })
        {
            var after = next(state);
            Remember(history, state, after);
            state = after;
        }

        Assert.AreEqual("ab", state.Document.ToString());
        Assert.AreEqual(start, TakenBack(history, state), "typing and putting it right, and a letter more, are one stretch of writing");
        Assert.IsFalse(history.CanUndo);
    }

    [TestMethod]
    public void WhatWasSavedIsKnown_UntilSomethingElseIsWritten()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("x", 1);
        Assert.IsTrue(history.IsAtSaved, "what is shown afresh is what was saved");

        var typed = start.OnceWritten(w => w.Writing("y"));
        Remember(history, start, typed);
        Assert.IsFalse(history.IsAtSaved);

        var back = TakenBack(history, typed)!;
        Assert.IsTrue(history.IsAtSaved, "every step since taken back");

        var again = TakenForward(history, back)!;
        Assert.IsFalse(history.IsAtSaved);

        history.MarkSaved();
        Assert.IsTrue(history.IsAtSaved);

        var more = again.OnceWritten(w => w.Writing("z"));
        Remember(history, again, more);
        Assert.IsFalse(history.IsAtSaved, "writing after a save is a step of its own");
        Assert.IsTrue(TakenBack(history, more) is not null && history.IsAtSaved, "and taking it back is what was saved");
    }

    [TestMethod]
    public void WritingAfterTakingBackPastWhatWasSaved_LosesTheWayBackToIt()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("x", 1);
        var typed = start.OnceWritten(w => w.Writing("y"));
        Remember(history, start, typed);
        history.MarkSaved();

        var back = TakenBack(history, typed)!;
        Remember(history, back, back.OnceWritten(w => w.Writing("q")));

        Assert.IsFalse(history.IsAtSaved);
        Assert.IsTrue(TakenBack(history, back.OnceWritten(w => w.Writing("q"))) is not null);
        Assert.IsFalse(history.IsAtSaved, "what was saved was only ever forward of here, and writing forgot it");
    }

    [TestMethod]
    public void ADocumentChangedBehindTheHistory_IsNotWrittenInto()
    {
        var history = new EditHistory();
        var start = WrittenState.Of("one", 3);
        Remember(history, start, start.OnceWritten(w => w.Writing(" two")));

        Assert.IsNull(TakenBack(history, WrittenState.Of("something else entirely", 0)), "its changes are true of the document it left, not this one");
        Assert.IsFalse(history.CanUndo, "and it is let go rather than kept to be written into the wrong place");
    }

    [TestMethod]
    public void AStepHoldsWhatItWrote_SoAFewHugeOnesAreAllThatIsKept()
    {
        var history = new EditHistory();
        var state = WrittenState.Of(string.Empty, 0);
        var huge = new string('w', EditHistory.TextLimit / 3);

        for (var step = 0; step < 4; step++)
        {
            history.Break();
            var next = state.OnceWritten(w => w.Writing(huge));
            Remember(history, state, next);
            state = next;
        }

        var undone = 0;
        while (TakenBack(history, state) is { } back) { state = back; undone++; }

        Assert.AreEqual(3, undone, "four steps of a third of the limit each hold more than it, so the oldest goes");
}

[TestMethod]
public void WhereTheStepBeingWrittenBeganIsWhatTakingItBackWouldPutBack()
{
    var history = new EditHistory();
    var first = WrittenState.Of("Total: 10", 9);

    Assert.IsNull(history.Begun(first.Document, first.State, first.Document), "nothing written, and no step open");

    var once = first.OnceWritten(w => w.Writing("0"));
    Assert.AreEqual("Total: 10", history.Begun(first.Document, first.State, once.Document)?.Before.ToString(), "the first letter of a step: where it starts from");
    Remember(history, first, once);

    var twice = once.OnceWritten(w => w.Writing("0"));
    var begun = history.Begun(once.Document, once.State, twice.Document);
    Assert.AreEqual("Total: 10", begun?.Before.ToString(), "carrying on: where the step began, not the letter before");
    Assert.AreEqual((9, 0, "00"), (begun!.Value.Written.Start, begun.Value.Written.Length, begun.Value.Written.Text), "and the step's writing as one stretch");
    Remember(history, once, twice);

    Assert.AreEqual("Total: 10", history.Begun(twice.Document, twice.State, twice.Document)?.Before.ToString(), "and so while nothing more is written");

    history.Break();
    Assert.IsNull(history.Begun(twice.Document, twice.State, twice.Document), "the step ended: nothing is being written");
    }

    /// <summary>Says to <paramref name="history"/> that <paramref name="before"/> was written to make <paramref name="after"/>.</summary>
    private static void Remember(EditHistory history, WrittenState before, WrittenState after) =>
        history.Record(before.Document, before.State, after.Document, after.State);

    /// <summary>What <paramref name="now"/> comes to with the last step taken back, and where the reader stood before it — or null where there is nothing to take back.</summary>
    private static WrittenState? TakenBack(EditHistory history, WrittenState now) =>
        history.Undo(now.Document) is { } back ? new WrittenState(back.Source, back.Place) : null;

    /// <summary>What <paramref name="now"/> comes to with the last step taken back written again, and where the reader stood after it — or null where nothing was taken back.</summary>
    private static WrittenState? TakenForward(EditHistory history, WrittenState now) =>
        history.Redo(now.Document) is { } again ? new WrittenState(again.Source, again.Place) : null;
}
