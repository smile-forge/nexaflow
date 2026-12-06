using Nexaflow.Localization;
using Nexaflow.Shell.ViewModels.Overlays;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.ViewModels;

/// <summary>
/// The shell's two built-in questions: the yes/no confirmation every feature reaches through <c>IShellServices.ConfirmAsync</c> /
/// <c>ShowConfirmation</c>, and the text prompt behind <c>ShowPrompt</c>. Each is one request object that the overlay host shows and
/// drops the moment it is answered, so what a caller depends on is asserted here: its callback runs exactly once, the host is clear
/// before it runs, and a question that supersedes another never leaves the first caller waiting.
/// </summary>
[TestClass]
public class OverlayCoordinatorTests
{
    private static OverlayCoordinator Make() => new(() => false, () => false, () => { }, () => { });

    // A coordinator with the Options panel open, as the shell reports it: the panel object is pushed in and the flag reads true
    // until something clears it.
    private static OverlayCoordinator MakeWithOptionsOpen(object panel, Action onCloseOptions)
    {
        var open = true;
        var o = new OverlayCoordinator(() => open, () => false, () => { open = false; onCloseOptions(); }, () => { });
        o.OptionsPanel = panel;
        return o;
    }

    // ── Closing a settings panel that holds edits ─────────────────────────────

    [TestMethod]
    [CoversNode("configure-workspace")]
    public void APanelWithNothingUnapplied_ClosesWithoutAsking()
    {
        var o = Make();
        var closed = 0;

        o.CloseOrAskAboutEdits([], apply: () => throw new AssertFailedException("nothing to apply"), "Apply", () => closed++);

        Assert.AreEqual(1, closed);
        Assert.IsNull(o.Confirmation);
    }

    [TestMethod]
    [CoversNode("configure-workspace")]
    public void APanelWithEdits_AsksFirst_NamingThePagesThatHoldThem()
    {
        var o = Make();
        var closed = 0;

        o.CloseOrAskAboutEdits(["AI", "Ollama"], apply: () => true, "Apply", () => closed++);

        Assert.AreEqual(0, closed, "nothing closes while the question is open");
        Assert.AreEqual(Str.Format("Shell.Prompt.Unapplied.Body", "AI, Ollama"), o.Confirmation!.Prompt);
        Assert.IsTrue(o.Confirmation.HasAlternate, "Discard is offered beside Apply and Keep editing");
    }

    [TestMethod]
    [CoversNode("configure-workspace")]
    public void Apply_AppliesThenCloses_ButAFailedApplyKeepsThePanelOpen()
    {
        var o = Make();
        var (applied, closed) = (0, 0);

        o.CloseOrAskAboutEdits(["AI"], apply: () => { applied++; return true; }, "Apply", () => closed++);
        o.Confirmation!.ConfirmCommand.Execute(null);
        Assert.AreEqual((1, 1), (applied, closed));

        o.CloseOrAskAboutEdits(["AI"], apply: () => false, "Apply", () => closed++);
        o.Confirmation!.ConfirmCommand.Execute(null);
        Assert.AreEqual(1, closed, "edits that could not be saved are not thrown away by closing");
    }

    [TestMethod]
    [CoversNode("configure-workspace")]
    public void Discard_Closes_AndKeepEditing_LeavesThePanelOpen()
    {
        var o = Make();
        var (applied, closed) = (0, 0);

        o.CloseOrAskAboutEdits(["AI"], apply: () => { applied++; return true; }, "Apply", () => closed++);
        o.Confirmation!.CancelCommand.Execute(null);
        Assert.AreEqual((0, 0), (applied, closed), "keep editing does nothing");
        Assert.IsNull(o.Confirmation);

        o.CloseOrAskAboutEdits(["AI"], apply: () => { applied++; return true; }, "Apply", () => closed++);
        o.Confirmation!.AlternateCommand.Execute(null);
        Assert.AreEqual((0, 1), (applied, closed), "discard closes without applying");
        Assert.IsNull(o.Confirmation);
    }

    // ── The confirmation ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void Confirming_RunsTheCallbackOnce_WithTheHostAlreadyClear()
    {
        var o = Make();
        var confirms = 0;
        object? hostWhenItRan = "unset";
        o.ShowConfirmation("Delete", "Really?", () => { confirms++; hostWhenItRan = o.ActiveModal; });

        var request = o.Confirmation!;
        Assert.AreSame(request, o.ActiveModal, "the host renders the request itself");

        request.ConfirmCommand.Execute(null);
        request.ConfirmCommand.Execute(null);

        Assert.AreEqual(1, confirms, "a second click on an answered dialog must not re-run the action");
        Assert.IsNull(hostWhenItRan, "the dialog is gone before the action runs");
        Assert.IsFalse(o.ConfirmationVisible);
        Assert.IsNull(o.ActiveModal);
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void Cancelling_RunsTheCancelPath_AndNeverTheConfirmOne()
    {
        var o = Make();
        var cancelled = false;
        o.ShowConfirmation("Delete", "Really?", () => Assert.Fail("confirm must not fire"), () => cancelled = true);

        o.Confirmation!.CancelCommand.Execute(null);

        Assert.IsTrue(cancelled);
        Assert.IsNull(o.Confirmation);
        Assert.IsNull(o.ActiveModal);
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void BlankButtonLabels_FallBackToTheGenericPair()
    {
        var o = Make();

        o.ShowConfirmation("T", "P", () => { }, confirmLabel: " ", cancelLabel: null);
        Assert.AreEqual(Str.Get("Interaction.Confirm.Confirm"), o.Confirmation!.ConfirmLabel);
        Assert.AreEqual(Str.Get("Interaction.Confirm.Cancel"),  o.Confirmation.CancelLabel);

        o.ShowConfirmation("T", "P", () => { }, confirmLabel: "Delete", cancelLabel: "Keep");
        Assert.AreEqual("Delete", o.Confirmation!.ConfirmLabel);
        Assert.AreEqual("Keep",   o.Confirmation.CancelLabel);
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void ASecondQuestion_ReplacesTheFirst_WhichIsAnsweredCancel()
    {
        var o = Make();
        var firstCancelled = false;
        o.ShowConfirmation("First", "?", () => Assert.Fail("nobody said yes to the first question"), () => firstCancelled = true);

        o.ShowConfirmation("Second", "?", () => { });

        Assert.IsTrue(firstCancelled, "an awaiting ConfirmAsync completes instead of hanging on an unreachable dialog");
        Assert.AreEqual("Second", o.Confirmation!.Title, "the dialog shows the question its buttons answer");
        Assert.AreSame(o.Confirmation, o.ActiveModal);
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void ACallbackThatAsksAgain_OpensAFreshQuestion()
    {
        var o = Make();
        o.ShowConfirmation("First", "?", () => o.ShowConfirmation("Then", "?", () => { }));

        o.Confirmation!.ConfirmCommand.Execute(null);

        Assert.AreEqual("Then", o.Confirmation?.Title);
        Assert.AreSame(o.Confirmation, o.ActiveModal);
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void CloseOverlay_AnswersAnOpenConfirmationCancel()
    {
        var o = Make();
        var cancelled = false;
        o.ShowConfirmation("T", "P", () => Assert.Fail("confirm must not fire"), () => cancelled = true);

        o.CloseOverlay();

        Assert.IsTrue(cancelled);
        Assert.IsNull(o.ActiveModal);
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void OpeningAndAnswering_EachRaiseConfirmationVisible()
    {
        var o = Make();
        var raised = new List<string?>();
        o.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        o.ShowConfirmation("T", "P", () => { });
        o.Confirmation!.ConfirmCommand.Execute(null);

        // The window's view-model re-raises this name, and a page drawn in a native window of its own hides it on the first and
        // restores it on the second — a missed notification leaves the dialog hidden or the page blank.
        Assert.AreEqual(2, raised.Count(n => n == nameof(OverlayCoordinator.ConfirmationVisible)));
    }

    // ── The prompt ────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("chrome-prompt-input")]
    public void Prompt_HandsBackTheEditedValue_Once()
    {
        var o = Make();
        var got = new List<string>();
        o.ShowPrompt("Rename", "Name", "old.txt", got.Add);

        var request = o.Prompt!;
        Assert.AreSame(request, o.ActiveModal);
        Assert.AreEqual("old.txt", request.Value, "the box starts from the seed");

        request.Value = "new.txt";
        request.ConfirmCommand.Execute(null);
        request.ConfirmCommand.Execute(null);

        CollectionAssert.AreEqual(new[] { "new.txt" }, got);
        Assert.IsFalse(o.PromptVisible);
        Assert.IsNull(o.ActiveModal);
    }

    [TestMethod]
    [CoversNode("chrome-prompt-input")]
    public void Prompt_Cancel_RunsTheCancelPath_AndNeverTheConfirmOne()
    {
        var o = Make();
        var cancelled = false;
        o.ShowPrompt("Rename", "Name", "old.txt", _ => Assert.Fail("confirm must not fire"), () => cancelled = true);

        o.Prompt!.CancelCommand.Execute(null);

        Assert.IsTrue(cancelled);
        Assert.IsNull(o.Prompt);
    }

    // ── Layers ────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    [CoversNode("chrome-prompt-input")]
    public void AConfirmationRaisedOverAPrompt_HandsTheHostBackToThePrompt()
    {
        var o = Make();
        o.ShowPrompt("Save as", "File name", "a.txt", _ => { });
        o.ShowConfirmation("Overwrite?", "a.txt exists.", () => { });

        Assert.AreSame(o.Confirmation, o.ActiveModal, "the confirmation outranks the prompt");

        o.Confirmation!.ConfirmCommand.Execute(null);

        Assert.AreSame(o.Prompt, o.ActiveModal, "the prompt comes back once the confirmation is answered");
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void AQuestionRaisedFromAPanel_LayersAboveIt_LeavingThePanelOpenBehind()
    {
        var panel = new object();
        var o = MakeWithOptionsOpen(panel, () => Assert.Fail("asking a question must not close the panel"));

        // The Options page's own Delete button: the question it raises has to be reachable, which it is only if it renders
        // somewhere other than the host the panel occupies.
        o.ShowConfirmation("Remove workspace", "Remove “Dev”?", () => { });

        Assert.AreSame(o.Confirmation, o.ActiveModal, "the question is on the layer above the panel");
        Assert.AreSame(panel, o.ActiveOverlay, "and the panel it was raised from is still shown beneath it");

        o.Confirmation!.ConfirmCommand.Execute(null);

        Assert.IsNull(o.ActiveModal);
        Assert.AreSame(panel, o.ActiveOverlay, "the same panel instance — its unapplied edits were never torn down");
    }

    [TestMethod]
    [CoversNode("chrome-prompt-confirm")]
    public void CloseOverlay_WithAPanelOpen_AnswersTheQuestionAndKeepsThePanel()
    {
        var panel = new object();
        var panelClosed = false;
        var o = MakeWithOptionsOpen(panel, () => panelClosed = true);

        var cancelled = false;
        o.ShowConfirmation("Remove workspace", "Remove “Dev”?", () => Assert.Fail("confirm must not fire"), () => cancelled = true);

        o.CloseOverlay();   // Escape, or the backdrop

        Assert.IsTrue(cancelled, "the topmost thing open is the question, so that is what closes");
        Assert.IsFalse(panelClosed, "one Escape does not also close the panel behind it");
        Assert.AreSame(panel, o.ActiveOverlay);

        o.CloseOverlay();   // a second Escape, with nothing above it now

        Assert.IsTrue(panelClosed);
    }
}
