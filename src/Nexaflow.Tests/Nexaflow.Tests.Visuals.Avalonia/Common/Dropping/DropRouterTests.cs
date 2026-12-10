using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Nexaflow.Interaction;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// The window's one drop router, dragged over as the platform reports a drag from another application
/// (<see cref="HeadlessDrag"/>): who is asked, who wins, and what the source is told.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class DropRouterTests
{
    private sealed class Target(params string[] kinds) : IDropTarget
    {
        public DropOffer? Answer { get; init; } = new(DropEffect.Copy);
        public Exception? Throws { get; init; }
        public List<DropRequest> Asked { get; } = [];
        public List<DropRequest> Taken { get; } = [];
        public List<string[]> FilesTaken { get; } = [];
        public int Ended { get; private set; }

        public IReadOnlyList<string> AcceptedKinds => kinds;

        public DropOffer? OfferDrop(DropRequest request)
        {
            Asked.Add(request);
            return Answer;
        }

        public Task AcceptDropAsync(DropRequest request)
        {
            if (Throws is { } failure) throw failure;
            Taken.Add(request);
            FilesTaken.Add([.. request.Payload.Files()]);
            return Task.CompletedTask;
        }

        public void EndDropHover() => Ended++;
    }

    /// <summary>A target that waits — for <paramref name="gate"/>, as one asking what to do would — before taking the drop.</summary>
    private sealed class Waiting(Task gate, Exception? throws = null) : IDropTarget
    {
        public List<string> FilesTaken { get; } = [];

        public IReadOnlyList<string> AcceptedKinds => [DragKinds.Files];

        public DropOffer? OfferDrop(DropRequest request) => new(DropEffect.Copy);

        public async Task AcceptDropAsync(DropRequest request)
        {
            await gate;
            if (throws is not null) throw throws;
            FilesTaken.AddRange(request.Payload.Files());
        }
    }

    private TempDisk _disk = null!;
    private string _dropped = null!;

    [TestInitialize]
    public void MakeTheFileDragged()
    {
        _disk = new TempDisk();
        _dropped = _disk.File("a.txt");
    }

    [TestCleanup]
    public void RemoveTheFileDragged() => _disk.Dispose();

    /// <summary>A file dragged in from another application, as <paramref name="window"/>'s storage hands it out.</summary>
    private DataTransfer Files(Window window)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(TempDisk.Item(window, _dropped)));
        return data;
    }

    private static DataTransfer Words()
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateText("some words"));
        return data;
    }

    private static DataTransfer OwnGesture()
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DataFormat.CreateInProcessFormat<string>("Nexaflow.Tests.Gesture"), "row 3"));
        return data;
    }

    /// <summary>What the drags in a test are told of the right button.</summary>
    private sealed class Buttons
    {
        public bool RightHeld { get; set; }
    }

    /// <summary>A page around <paramref name="child"/>, in a routed window nobody sees.</summary>
    private static void InWindow(Control child, Action<Window, Border, List<Exception>, DropRouter> body,
                                 Func<StyledElement, IDropTarget?>? targetOf = null, Buttons? buttons = null)
    {
        var failures = new List<Exception>();
        var page = new Border { Child = child, Padding = new Thickness(60), Background = Brushes.Gray };
        var window = new Window { Width = 400, Height = 400, Content = page };
        var held = buttons ?? new Buttons();
        var router = DropRouter.Attach(window, failures.Add, targetOf, () => held.RightHeld);
        try
        {
            window.Show();
            body(window, page, failures, router);
        }
        finally
        {
            window.Close();
        }
    }

    private static Border Plain() => new() { Background = Brushes.White };

    [TestMethod]
    public void WhatNothingTakes_IsRefused_RatherThanMoved() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));

            Assert.AreEqual(DragDropEffects.None, drag.Over(child), "left to Avalonia, a hover nobody handles answers all it was allowed");
            Assert.AreEqual(DragDropEffects.None, drag.Drop(child), "and a drop too");
        });
    });

    [TestMethod]
    public void ATarget_IsGivenTheDrag_AndTheSourceIsToldTheOneThingDone() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, target);

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));

            Assert.AreEqual(DragDropEffects.Copy, drag.Over(child));
            Assert.AreEqual(DragDropEffects.Copy, drag.Drop(child));
            Assert.AreEqual(1, target.Taken.Count, "once");
            CollectionAssert.AreEqual(new[] { _dropped }, target.FilesTaken[0]);
            Assert.AreEqual(child.Bounds.Width / 2, target.Taken[0].At.X, 2, "in the surface's own coordinates");
            Assert.AreEqual(1, target.Ended, "and told the hover is over");
        });
    });

    [TestMethod]
    public void ATarget_IsAskedOnlyOfWhatItSaidItTakes() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Image);
        DropSurface.SetTarget(child, target);

        InWindow(child, (window, _, _, _) =>
        {
            Assert.AreEqual(DragDropEffects.None, new HeadlessDrag(window, Files(window)).Over(child));
            Assert.AreEqual(0, target.Asked.Count);
        });
    });

    [TestMethod]
    public void TheInnermostTargetWins() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var inner = new Target(DragKinds.Files);
        var outer = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, inner);

        InWindow(child, (window, page, _, _) =>
        {
            DropSurface.SetTarget(page, outer);
            var drag = new HeadlessDrag(window, Files(window));
            drag.Over(child);
            drag.Drop(child);

            Assert.AreEqual(1, inner.Taken.Count);
            Assert.AreEqual(0, outer.Asked.Count);
        });
    });

    [TestMethod]
    public void ATargetThatPasses_LeavesItToTheSurfaceAroundIt() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var outer = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, new Target(DragKinds.Files) { Answer = null });

        InWindow(child, (window, page, _, _) =>
        {
            DropSurface.SetTarget(page, outer);
            var drag = new HeadlessDrag(window, Files(window));
            drag.Over(child);
            drag.Drop(child);

            Assert.AreEqual(1, outer.Taken.Count);
        });
    });

    [TestMethod]
    public void ATargetThatRefuses_EndsTheAsking() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var outer = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, new Target(DragKinds.Files) { Answer = DropOffer.Refused });

        InWindow(child, (window, page, _, _) =>
        {
            DropSurface.SetTarget(page, outer);

            Assert.AreEqual(DragDropEffects.None, new HeadlessDrag(window, Files(window)).Over(child));
            Assert.AreEqual(0, outer.Asked.Count);
        });
    });

    [TestMethod]
    public void AGestureOfTheAppsOwn_StaysWithTheControlItIsFor() => AvaloniaSession.Run(() =>
    {
        var list = Plain();
        DragDrop.SetAllowDrop(list, true);
        var dropped = 0;
        list.AddHandler(DragDrop.DropEvent, (_, _) => dropped++);

        InWindow(list, (window, page, _, _) =>
        {
            DropSurface.SetTarget(page, new Target(DragKinds.Files));
            var drag = new HeadlessDrag(window, OwnGesture(), DragDropEffects.Move);

            Assert.AreEqual(DragDropEffects.Move, drag.Over(list), "a reorder needs no hover handler of its own");
            drag.Drop(list);
            Assert.AreEqual(1, dropped);
        });
    });

    /// <summary>Allowing drops by the window's leave, not its own, is no handling of its own: the gesture is refused there.</summary>
    [TestMethod]
    public void AGestureOfTheAppsOwn_IsRefusedWhereNothingIsForIt() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        InWindow(child, (window, _, _, _) =>
            Assert.AreEqual(DragDropEffects.None, new HeadlessDrag(window, OwnGesture(), DragDropEffects.Move).Over(child)));
    });

    [TestMethod]
    public void AFileOverAListThatReorders_ReachesThePageAroundIt() => AvaloniaSession.Run(() =>
    {
        var list = Plain();
        DragDrop.SetAllowDrop(list, true);
        list.AddHandler(DragDrop.DropEvent, (_, _) => { });
        var target = new Target(DragKinds.Files);

        InWindow(list, (window, page, _, _) =>
        {
            DropSurface.SetTarget(page, target);
            var drag = new HeadlessDrag(window, Files(window));

            Assert.AreEqual(DragDropEffects.Copy, drag.Over(list));
            drag.Drop(list);
            Assert.AreEqual(1, target.Taken.Count);
        });
    });

    [TestMethod]
    public void FilesMoved_AreNeverReportedMoved_WhichIsLeaveToDeleteThem() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Files) { Answer = new DropOffer(DropEffect.Move) };
        DropSurface.SetTarget(child, target);

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));

            Assert.AreEqual(DragDropEffects.Move, drag.Over(child), "the hover says move");
            Assert.AreEqual(DragDropEffects.None, drag.Drop(child), "the source is not told it may delete");
            Assert.AreEqual(1, target.Taken.Count);
        });
    });

    [TestMethod]
    public void AControlThatTookADropWithoutSayingHow_IsReportedAsOneCopy() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        DragDrop.SetAllowDrop(child, true);
        child.AddHandler(DragDrop.DropEvent, (_, e) => e.Handled = true);

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Words());
            drag.Over(child);

            Assert.AreEqual(DragDropEffects.Copy, drag.Drop(child), "not Copy, Move and Link at once");
        });
    });

    [TestMethod]
    public void AMoveTheSourceDoesNotAllow_IsACopy_AndTheTargetIsAskedForOne() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Files) { Answer = new DropOffer(DropEffect.Move) };
        DropSurface.SetTarget(child, target);

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window), DragDropEffects.Copy);
            drag.Over(child, RawInputModifiers.Shift);

            Assert.AreEqual(DragDropEffects.Copy, drag.Drop(child, RawInputModifiers.Shift));
            Assert.IsFalse(target.Taken[0].Modifiers.HasFlag(KeyModifiers.Shift));
        });
    });

    [TestMethod]
    public void TheHoverIsWhatRemembersTheRightButton_BecauseTheDropCannotBeAsked() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, target);
        var buttons = new Buttons();

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));
            buttons.RightHeld = true;
            drag.Over(child);
            buttons.RightHeld = false;   // let go to drop
            drag.Drop(child);
            drag.Over(child);
            drag.Drop(child);

            Assert.IsTrue(target.Taken[0].AsksChoice);
            Assert.IsFalse(target.Taken[1].AsksChoice, "an ordinary drag takes it back");
        }, buttons: buttons);
    });

    [TestMethod]
    public void ADragTheRightButtonStarted_StaysItsOwn_ThoughTheButtonReadsUpAtTheLastHover() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, target);
        var buttons = new Buttons();

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));
            buttons.RightHeld = true;
            drag.Over(child);
            buttons.RightHeld = false;   // let go to drop, just as the platform reports one more hover
            drag.Over(child);
            drag.Drop(child);

            Assert.IsTrue(target.Taken[0].AsksChoice, "the right button's drag asks, however late the platform's last hover");
        }, buttons: buttons);
    });

    [TestMethod]
    public void TheKeysHeld_AreTheRequestsModifiers() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, target);

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));
            drag.Over(child, RawInputModifiers.Control | RawInputModifiers.Alt);
            drag.Drop(child, RawInputModifiers.Control | RawInputModifiers.Alt);

            Assert.AreEqual(KeyModifiers.Control | KeyModifiers.Alt, target.Taken[0].Modifiers);
        });
    });

    [TestMethod]
    public void AnElementCanStandForATarget_AsAPageDoesForItsViewModel() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Text);

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Words(), DragDropEffects.Copy);
            drag.Over(child);
            drag.Drop(child);

            Assert.AreEqual(1, target.Taken.Count);
        }, element => ReferenceEquals(element, child) ? target : null);
    });

    [TestMethod]
    public void WhatATargetThrows_IsReported_AndTheSourceToldNothingWasDone() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        DropSurface.SetTarget(child, new Target(DragKinds.Files) { Throws = new InvalidOperationException("no") });

        InWindow(child, (window, _, failures, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));
            drag.Over(child);

            Assert.AreEqual(DragDropEffects.None, drag.Drop(child));
            Assert.AreEqual("no", failures.Single().Message);
        });
    });

    /// <summary>What a drop carried is taken while the platform still holds it, so a target that waits first still has it afterwards.</summary>
    [TestMethod]
    public void ATargetThatWaits_StillHasWhatTheDragCarried_AfterTheDropHasReturned() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var gate = new TaskCompletionSource();
        var target = new Waiting(gate.Task);
        DropSurface.SetTarget(child, target);

        InWindow(child, (window, _, failures, _) =>
        {
            var data = Files(window);
            var drag = new HeadlessDrag(window, data);
            drag.Over(child);
            Assert.AreEqual(DragDropEffects.Copy, drag.Drop(child));
            ((IDisposable)data).Dispose();
            Assert.AreEqual(0, target.FilesTaken.Count, "nothing is taken while the target waits");

            gate.SetResult();
            Dispatcher.UIThread.RunJobs();

            CollectionAssert.AreEqual(new[] { _dropped }, target.FilesTaken);
            Assert.AreEqual(0, failures.Count);
        });
    });

    [TestMethod]
    public void WhatATargetThrowsAfterItWaits_IsReported_ThoughTheDropWasAnswered() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var gate = new TaskCompletionSource();
        DropSurface.SetTarget(child, new Waiting(gate.Task, new InvalidOperationException("later")));

        InWindow(child, (window, _, failures, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));
            drag.Over(child);
            Assert.AreEqual(DragDropEffects.Copy, drag.Drop(child));

            gate.SetResult();
            Dispatcher.UIThread.RunJobs();

            Assert.AreEqual("later", failures.Single().Message);
        });
    });

    [TestMethod]
    public void LeavingTheWindow_EndsTheHover() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        var target = new Target(DragKinds.Files);
        DropSurface.SetTarget(child, target);

        InWindow(child, (window, _, _, _) =>
        {
            var drag = new HeadlessDrag(window, Files(window));
            drag.Over(child);
            drag.Leave();
            Dispatcher.UIThread.RunJobs();

            Assert.AreEqual(1, target.Ended);
        });
    });

    [TestMethod]
    public void TheHint_SaysWhatADropWouldDo_ForAsLongAsTheHover() => AvaloniaSession.Run(() =>
    {
        var child = Plain();
        DropSurface.SetTarget(child, new Target(DragKinds.Files) { Answer = new DropOffer(DropEffect.Copy, "Copy here") });

        InWindow(child, (window, _, _, router) =>
        {
            var drag = new HeadlessDrag(window, Files(window));
            drag.Over(child);

            Assert.IsTrue(router.Hint.Popup?.IsOpen, "shown beside the pointer");
            Assert.AreEqual("Copy here", ((TextBlock)((Border)router.Hint.Popup!.Child!).Child!).Text);

            drag.Drop(child);
            Assert.IsFalse(router.Hint.Popup.IsOpen, "and gone with the drop");
        });
    });

    [TestMethod]
    public void TheEffectGiven_IsTheNearestTheSourceAllows()
    {
        Assert.AreEqual(DropEffect.Link, DropRouter.Allowed(DropEffect.Copy, DragDropEffects.Link, shareable: true));
        Assert.AreEqual(DropEffect.Copy, DropRouter.Allowed(DropEffect.Move, DragDropEffects.Copy, shareable: true));
        Assert.AreEqual(DropEffect.None, DropRouter.Allowed(DropEffect.Copy, DragDropEffects.Move, shareable: true), "a move-only file is not copied");
        Assert.AreEqual(DropEffect.Move, DropRouter.Allowed(DropEffect.Copy, DragDropEffects.Move, shareable: false), "a tab loses nothing by moving");
    }
}
