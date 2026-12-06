using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Locate;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Locate;

/// <summary>
/// One lasso (<see cref="LassoAdorner"/>): drawn on round its control, it breathes until it is dismissed — as a style's looping
/// animation on the loop's class, since Avalonia refuses to run a looping one as a task, and a refused task left faulted takes the app
/// down with an unobserved exception.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class LassoAdornerTests
{
    [TestMethod]
    public void ALasso_BreathesWhileShown_AndStopsWhenDismissed_LeavingNoFaultedTask() => AvaloniaSession.Run(() =>
    {
        var faulted = new List<Exception>();
        void Seen(object? sender, UnobservedTaskExceptionEventArgs e) => faulted.Add(e.Exception);
        TaskScheduler.UnobservedTaskException += Seen;
        try
        {
            var target = new Button { Content = "Here", Width = 120, Height = 26 };
            var root = new Grid { Children = { target } };
            var window = new Window { Width = 400, Height = 300, Content = root };
            window.Show();
            Themed.Settle(window);

            var layer = AdornerLayer.GetAdornerLayer(root)!;
            var lasso = new LassoAdorner(target, 1, 1);
            layer.Children.Add(lasso);
            Themed.Settle(window);

            Assert.IsTrue(lasso.Loop.Classes.Contains("breathing"), "drawn on, it breathes");

            lasso.Dismiss(layer);
            Assert.IsFalse(lasso.Loop.Classes.Contains("breathing"), "dismissed, it stops breathing");

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.AreEqual(0, faulted.Count, "no animation it ran was refused: " + string.Join(Environment.NewLine, faulted));
            window.Close();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Seen;
        }
    });
}
