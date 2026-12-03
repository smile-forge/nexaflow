using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Locate;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Locate;

/// <summary>
/// The tour a <c>locate:</c> link runs (<see cref="LocateTour"/>): a lasso round each control in turn, each staying for
/// its five seconds or until the reader clicks — whichever comes first — a control still being opened waited for, one
/// that never comes passed over, and nothing left on screen when it ends. The dispatcher is pumped so the tour's timers
/// actually tick.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class LocateTourTests
{
    private const string A = "Step_A", B = "Step_B", C = "Step_C", Later = "Step_Later";

    [TestMethod]
    public void ItLassoesEachControlInTurn_AndLeavesNothingBehind() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var shown = new List<string>();

        var tour = LocateTour.Start(scene.Root, [A, B, C], scene.Brisk());
        tour.StepShown += (_, target) => shown.Add(AutomationProperties.GetAutomationId(target)!);
        var result = scene.Pump(tour);

        CollectionAssert.AreEqual(new[] { A, B, C }, shown, "in the order the link named them");
        Assert.AreEqual(3, result.Shown);
        Assert.AreEqual(0, result.Missing.Count);
        Assert.IsFalse(result.Cancelled);
        scene.PumpFor(TimeSpan.FromMilliseconds(400));
        Assert.AreEqual(0, scene.Lassos, "the last lasso is taken down with the tour");
    });

    [TestMethod]
    public void ALassoIsSeenByUiAutomation_AsTheStepOfTheChainItIs() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var tour = LocateTour.Start(scene.Root, [A, B], scene.Brisk() with { StepDuration = TimeSpan.FromSeconds(30) });
        string? seen = null, named = null;
        tour.StepShown += (_, _) =>
        {
            var lasso = scene.Layer.Children.Single(child => child is LassoAdorner);
            (seen, named) = (AutomationProperties.GetAutomationId(lasso), AutomationProperties.GetName(lasso));
            tour.Cancel();
        };

        scene.Pump(tour);

        Assert.AreEqual(LassoAdorner.AutomationIdValue, seen);
        Assert.AreEqual("1 / 2", named);
    });

    [TestMethod]
    public void AClickMovesItOn_RatherThanWaitingOutTheFiveSeconds() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var tour = LocateTour.Start(scene.Root, [A, B],
                                    scene.Brisk() with { StepDuration = TimeSpan.FromSeconds(30), ClickGrace = TimeSpan.Zero });
        // Each lasso is answered with a click somewhere in the window, as a reader doing what it points at would.
        tour.StepShown += (_, _) => Dispatcher.UIThread.Post(scene.Click, DispatcherPriority.Background);

        var clock = Stopwatch.StartNew();
        var result = scene.Pump(tour);

        Assert.AreEqual(2, result.Shown);
        Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(10), $"clicks ended both steps, not the timer ({clock.Elapsed})");
    });

    [TestMethod]
    public void EscStopsIt() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var tour = LocateTour.Start(scene.Root, [A, B], scene.Brisk() with { StepDuration = TimeSpan.FromSeconds(30) });
        tour.StepShown += (_, _) => Dispatcher.UIThread.Post(scene.Escape, DispatcherPriority.Background);

        var result = scene.Pump(tour);

        Assert.IsTrue(result.Cancelled);
        Assert.AreEqual(1, result.Shown);
    });

    [TestMethod]
    public void AControlStillOpening_IsWaitedFor() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        scene.Panel(Later).IsVisible = false;   // as if the panel holding it is not open yet
        var tour = LocateTour.Start(scene.Root, [Later], scene.Brisk() with { AppearWithin = TimeSpan.FromSeconds(3) });
        scene.After(TimeSpan.FromMilliseconds(120), () => scene.Panel(Later).IsVisible = true);

        var result = scene.Pump(tour);

        Assert.AreEqual(1, result.Shown, "it arrived while the tour was still looking");
        Assert.AreEqual(0, result.Missing.Count);
    });

    [TestMethod]
    public void AControlThatNeverComes_IsPassedOver_AndSaidSo() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();

        var result = scene.Pump(LocateTour.Start(scene.Root, ["Step_Nowhere", A], scene.Brisk()));

        CollectionAssert.AreEqual(new[] { "Step_Nowhere" }, result.Missing.ToArray());
        Assert.AreEqual(1, result.Shown, "the rest of the chain still runs");
    });

    [TestMethod]
    public void NothingToDrawOn_IsEveryStepMissing() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var orphan = new Grid();   // in no window, so no adorner layer above it

        var result = scene.Pump(LocateTour.Start(orphan, [A]));

        Assert.AreEqual(0, result.Shown);
        CollectionAssert.AreEqual(new[] { A }, result.Missing.ToArray(), "so the host can say so rather than doing nothing");
    });

    [TestMethod]
    public void AControlThatGoesAway_EndsItsStep() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var tour = LocateTour.Start(scene.Root, [A, B], scene.Brisk() with { StepDuration = TimeSpan.FromSeconds(30) });
        tour.StepShown += (index, _) =>
        {
            // The first step's control is taken away under it; the second is left to prove the long step timer was not
            // what ended the first.
            if (index == 0) scene.After(TimeSpan.FromMilliseconds(60), () => scene.Panel(A).IsVisible = false);
            else scene.After(TimeSpan.FromMilliseconds(40), tour.Cancel);
        };

        var result = scene.Pump(tour);

        Assert.AreEqual(2, result.Shown, "its tab closed under it, so the tour moved on rather than pointing at nothing");
    });

    [TestMethod]
    public void StoppingIt_TakesTheLassoDown() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var tour = LocateTour.Start(scene.Root, [A, B, C], scene.Brisk() with { StepDuration = TimeSpan.FromSeconds(30) });
        tour.StepShown += (_, _) => scene.After(TimeSpan.FromMilliseconds(40), tour.Cancel);

        var result = scene.Pump(tour);

        Assert.IsTrue(result.Cancelled);
        Assert.AreEqual(1, result.Shown, "the rest of the chain is dropped");
        scene.PumpFor(TimeSpan.FromMilliseconds(400));
        Assert.AreEqual(0, scene.Lassos);
    });

    [TestMethod]
    public void ASecondTour_StopsTheFirst() => AvaloniaSession.Run(() =>
    {
        using var scene = new Scene();
        var first = LocateTour.Start(scene.Root, [A, B, C], scene.Brisk() with { StepDuration = TimeSpan.FromSeconds(30) });
        scene.PumpFor(TimeSpan.FromMilliseconds(200));

        var second = LocateTour.Start(scene.Root, [C], scene.Brisk());
        var result = scene.Pump(second);

        Assert.IsTrue(first.Completion.IsCompleted && first.Completion.Result.Cancelled, "one tour per root at a time");
        Assert.AreEqual(1, result.Shown);
        scene.PumpFor(TimeSpan.FromMilliseconds(400));
        Assert.AreEqual(0, scene.Lassos);
    });

    // ── A window with four buttons, each in a panel of its own ──────────────────────────────

    private sealed class Scene : IDisposable
    {
        private readonly Dictionary<string, Border> _panels = new(StringComparer.Ordinal);
        private readonly List<Button> _buttons = [];
        private readonly Window _window;

        public Scene()
        {
            var stack = new StackPanel();
            foreach (var id in new[] { A, B, C, Later })
            {
                var button = new Button { Content = id, Width = 120, Height = 26 };
                AutomationProperties.SetAutomationId(button, id);
                var panel = new Border { Child = button };
                _buttons.Add(button);
                _panels[id] = panel;
                stack.Children.Add(panel);
            }

            Root = new Grid();
            Root.Children.Add(stack);
            _window = new Window { Width = 600, Height = 400, Content = Root };
            _window.Show();
            Themed.Settle(_window);
        }

        public Grid Root { get; }

        public AdornerLayer Layer => AdornerLayer.GetAdornerLayer(Root)!;

        public int Lassos => Layer.Children.Count(child => child is LassoAdorner);

        public Border Panel(string id) => _panels[id];

        /// <summary>The same tour a reader gets, wound on: the waits are what is being tested, not how long they are.</summary>
        public LocateOptions Brisk() => new()
        {
            StepDuration = TimeSpan.FromMilliseconds(120),
            AppearWithin = TimeSpan.FromMilliseconds(300),
            ClickGrace   = TimeSpan.FromMilliseconds(20),
            PollInterval = TimeSpan.FromMilliseconds(20),
        };

        /// <summary>A click on the first button, through the window, as the reader's would come.</summary>
        public void Click()
        {
            var at = _buttons[0].TranslatePoint(new Point(10, 10), _window)!.Value;
            _window.MouseDown(at, MouseButton.Left);
            _window.MouseUp(at, MouseButton.Left);
        }

        /// <summary>Esc, where the focus is: on the first button, as a window in use has it somewhere.</summary>
        public void Escape()
        {
            _buttons[0].Focus();
            _window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        }

        public void After(TimeSpan delay, Action action) => DispatcherTimer.RunOnce(() =>
        {
            action();
            Themed.Settle(_window);
        }, delay);

        /// <summary>Runs the dispatcher until the tour finishes — its timers only tick while it does.</summary>
        public LocateResult Pump(LocateTour tour)
        {
            var frame = new DispatcherFrame();
            tour.Completion.ContinueWith(_ => frame.Continue = false, TaskContinuationOptions.ExecuteSynchronously);
            using var guard = DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromSeconds(20), DispatcherPriority.Send);
            Dispatcher.UIThread.PushFrame(frame);

            Assert.IsTrue(tour.Completion.IsCompleted, "the tour never finished");
            return tour.Completion.Result;
        }

        public void PumpFor(TimeSpan time)
        {
            var frame = new DispatcherFrame();
            using var timer = DispatcherTimer.RunOnce(() => frame.Continue = false, time, DispatcherPriority.Send);
            Dispatcher.UIThread.PushFrame(frame);
        }

        public void Dispose() => _window.Close();
    }
}
