using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Nexaflow.Interaction;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// The window's clipboard router, over a clipboard of the test's own: where a paste goes, what it is handed, what pastes for
/// itself, and how a control with no view-model reaches the clipboard.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ClipboardRouterTests
{
    private sealed class PasteBox(params string[] kinds) : Border, IPasteTarget
    {
        public List<IDragPayload> Pasted { get; } = [];
        public Exception? Throws { get; init; }

        public IReadOnlyList<string> PasteKinds => kinds;

        public Task PasteAsync(IDragPayload pasted)
        {
            if (Throws is { } failure) throw failure;
            Pasted.Add(pasted);
            return Task.CompletedTask;
        }
    }

    /// <summary>A page around <paramref name="child"/>, in a routed window nobody sees.</summary>
    private static void InWindow(Control child, MemoryClipboard clipboard, Action<Window, ClipboardRouter, List<Exception>> body,
                                 Func<IPasteTarget?>? pageTarget = null)
    {
        var failures = new List<Exception>();
        var window = new Window
        {
            Width = 400, Height = 400,
            Content = new Border { Child = child, Padding = new Thickness(40), Background = Brushes.Gray },
        };
        var router = ClipboardRouter.Attach(window, clipboard, failures.Add, pageTarget: pageTarget);
        try
        {
            window.Show();
            body(window, router, failures);
        }
        finally
        {
            window.Close();
        }
    }

    private static MemoryClipboard Holding(IDragPayload payload)
    {
        var clipboard = new MemoryClipboard();
        clipboard.Hold(payload);
        return clipboard;
    }

    [TestMethod]
    public void APaste_GoesToTheTargetNearestWhereItWasAsked_WithWhatTheClipboardHeld() => AvaloniaSession.Run(() =>
    {
        var inner = new PasteBox(DragKinds.Text);
        var outer = new PasteBox(DragKinds.Text) { Child = inner };

        InWindow(outer, Holding(ComposedPayload.OfText("pasted words")), (_, _, failures) =>
        {
            Assert.IsTrue(ClipboardRouter.Paste(inner));

            Assert.AreEqual("pasted words", inner.Pasted.Single().Text());
            Assert.AreEqual(0, outer.Pasted.Count, "the nearest takes it");
            Assert.AreEqual(0, failures.Count);
        });
    });

    [TestMethod]
    public void ThePasteKeys_PasteWhereTheFocusIs() => AvaloniaSession.Run(() =>
    {
        var box = new PasteBox(DragKinds.Text) { Focusable = true, Background = Brushes.White };

        InWindow(box, Holding(ComposedPayload.OfText("typed in")), (window, _, _) =>
        {
            box.Focus();
            window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
            window.KeyPress(Key.Insert, RawInputModifiers.Shift, PhysicalKey.Insert, null);

            Assert.AreEqual(2, box.Pasted.Count);
            Assert.AreEqual("typed in", box.Pasted[0].Text());
        });
    });

    /// <summary>A paste pressed while a copy is still being made waits for it, and pastes what was copied — not what was there before.</summary>
    [TestMethod]
    public void ThePasteKeys_PressedWhileACopyIsBeingMade_PasteTheCopy() => AvaloniaSession.Run(() =>
    {
        var box = new PasteBox(DragKinds.Text) { Focusable = true, Background = Brushes.White };
        var clipboard = Holding(ComposedPayload.OfText("held before"));

        InWindow(box, clipboard, (window, _, failures) =>
        {
            var made = new TaskCompletionSource<IDragPayload?>();
            var copied = clipboard.WriteAsync(_ => made.Task);
            box.Focus();
            window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
            Assert.AreEqual(0, box.Pasted.Count, "nothing is pasted while the copy is being made");

            made.SetResult(ComposedPayload.OfText("just copied"));
            Dispatcher.UIThread.RunJobs();

            Assert.IsTrue(copied.IsCompletedSuccessfully && copied.Result, "the copy was made");
            Assert.AreEqual("just copied", box.Pasted.Single().Text(), "and is what was pasted");
            Assert.AreEqual(0, failures.Count);
        });
    });

    [TestMethod]
    public void ATargetThatCannotTakeWhatIsHeld_LeavesItToTheOneAroundIt() => AvaloniaSession.Run(() =>
    {
        var words = new PasteBox(DragKinds.Text);
        var pictures = new PasteBox(DragKinds.Image) { Child = words };

        InWindow(pictures, Holding(ComposedPayload.OfImage([1, 2, 3])), (_, router, _) =>
        {
            Assert.AreSame(pictures, router.TargetFor(words));

            ClipboardRouter.Paste(words);

            Assert.AreEqual(0, words.Pasted.Count);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, pictures.Pasted.Single().Image());
        });
    });

    [TestMethod]
    public void NothingIsOffered_WhereNoTargetTakesWhatIsHeld() => AvaloniaSession.Run(() =>
    {
        var words = new PasteBox(DragKinds.Text);

        InWindow(words, Holding(ComposedPayload.OfImage([1])), (_, _, _) =>
        {
            Assert.IsFalse(ClipboardRouter.CanPaste(words));
            Assert.IsFalse(ClipboardRouter.Paste(words));
        });
    });

    [TestMethod]
    public void APasteBegunInATextBox_IsTheBoxs_NotThePageAroundIt() => AvaloniaSession.Run(() =>
    {
        var box = new TextBox();
        var page = new PasteBox(DragKinds.Text) { Child = box };

        InWindow(page, Holding(ComposedPayload.OfText("words")), (_, router, _) =>
            Assert.IsNull(router.TargetFor(box), "a text box pastes for itself"), pageTarget: () => page);
    });

    [TestMethod]
    public void APasteBegunInAControlThatPastesItself_IsItsOwn() => AvaloniaSession.Run(() =>
    {
        var editor = new Border();
        ClipboardRouter.SetPastesItself(editor, true);
        var page = new PasteBox(DragKinds.Text) { Child = editor };

        InWindow(page, Holding(ComposedPayload.OfText("words")), (_, router, _) =>
            Assert.IsNull(router.TargetFor(editor), "an editor pastes for itself"), pageTarget: () => page);
    });

    [TestMethod]
    public void WithNothingNearerToTakeIt_TheActivePageTakesThePaste() => AvaloniaSession.Run(() =>
    {
        var plain = new Border();
        var page = new PasteBox(DragKinds.Files);

        InWindow(plain, Holding(ComposedPayload.OfFiles([@"C:\copied\a.txt"], cut: true)), (_, _, _) =>
        {
            ClipboardRouter.Paste(plain);

            var pasted = page.Pasted.Single();
            CollectionAssert.AreEqual(new[] { @"C:\copied\a.txt" }, pasted.Files().ToArray());
            Assert.IsTrue(pasted.Contains(DragKinds.FilesCut), "a cut is still a cut once taken");
        }, pageTarget: () => page);
    });

    [TestMethod]
    public void WhatATargetThrows_IsReported() => AvaloniaSession.Run(() =>
    {
        var box = new PasteBox(DragKinds.Text) { Throws = new InvalidOperationException("no") };

        InWindow(box, Holding(ComposedPayload.OfText("words")), (_, _, failures) =>
        {
            ClipboardRouter.Paste(box);
            Assert.AreEqual("no", failures.Single().Message);
        });
    });

    [TestMethod]
    public void AControlWithNoViewModel_WritesToTheClipboardItsWindowOffers() => AvaloniaSession.Run(() =>
    {
        var clipboard = new MemoryClipboard();
        var below = new Border();
        var window = new Window { Content = new Border { Child = below } };

        // Inherited by everything the window shows: set on the window, read from far below it.
        ClipboardRouter.SetClipboard(window, clipboard);

        Assert.IsTrue(ClipboardRouter.Write(below, ComposedPayload.OfText("copied")).GetAwaiter().GetResult());
        Assert.AreEqual("copied", clipboard.Held?.Text());
        window.Close();
    });

    [TestMethod]
    public void ADialog_ReachesTheClipboardOfTheWindowThatOwnsIt() => AvaloniaSession.Run(() =>
    {
        var clipboard = new MemoryClipboard();
        var owner = new Window { Width = 50, Height = 50 };
        ClipboardRouter.SetClipboard(owner, clipboard);
        owner.Show();

        var inDialog = new Border();
        var dialog = new Window { Content = new Border { Child = inDialog } };
        dialog.Show(owner);
        try
        {
            Assert.AreSame(clipboard, ClipboardRouter.ClipboardFor(inDialog));
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    });

    [TestMethod]
    public void Writing_FromSomethingShownNowhere_SaysNothingWasWritten() => AvaloniaSession.Run(() =>
        Assert.IsFalse(ClipboardRouter.Write(new Border(), ComposedPayload.OfText("lost")).GetAwaiter().GetResult()));
}
