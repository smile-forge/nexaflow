using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>A reader at the end of a growing log stays at its end; one scrolled back to read is left where they are.</summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ScrollFollowsEndTests
{
    private static void Grow(StackPanel log, Window window)
    {
        log.Children.Add(new Border { Height = 100 });
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    [TestMethod]
    public void AtTheEnd_ItFollowsTheEnd_AndScrolledBack_ItStays() => AvaloniaSession.Run(() =>
    {
        var log = new StackPanel();
        for (var i = 0; i < 5; i++) log.Children.Add(new Border { Height = 100 });
        var viewer = new ScrollViewer { Content = log, Height = 200 };
        ScrollFollowsEnd.SetIsEnabled(viewer, true);

        Themed.Showing(viewer, window =>
        {
            viewer.ScrollToEnd();
            window.UpdateLayout();

            Grow(log, window);
            Assert.AreEqual(viewer.ScrollBarMaximum.Y, viewer.Offset.Y, 0.5, "the reader was at the end, so the end is followed");

            viewer.Offset = new Vector(0, 50);
            window.UpdateLayout();
            Grow(log, window);
            Assert.AreEqual(50, viewer.Offset.Y, 0.5, "scrolled back to read, they are left there");
        }, height: 200);
    });
}
