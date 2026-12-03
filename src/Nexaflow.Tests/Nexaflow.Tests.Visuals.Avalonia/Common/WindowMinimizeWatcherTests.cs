using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common;

namespace Nexaflow.Tests.Visuals.Avalonia.Common;

/// <summary>A view hears its window minimised and restored while it watches, and nothing once it has stopped.</summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class WindowMinimizeWatcherTests
{
    [TestMethod]
    public void AView_HearsItsWindowMinimisedAndRestored_UntilItStops() => AvaloniaSession.Run(() =>
    {
        var view = new Border();
        var window = new Window { Content = view };
        window.Show();
        try
        {
            var heard = new List<bool>();
            var watcher = WindowMinimizeWatcher.Attach(view, heard.Add);

            window.WindowState = WindowState.Minimized;
            window.WindowState = WindowState.Normal;
            watcher.Dispose();
            window.WindowState = WindowState.Minimized;

            CollectionAssert.AreEqual(new[] { true, false }, heard);
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    public void AViewInNoWindow_HearsNothing_AndStopsCleanly() => AvaloniaSession.Run(() =>
    {
        var heard = new List<bool>();
        using var watcher = WindowMinimizeWatcher.Attach(new Border(), heard.Add);
        Assert.AreEqual(0, heard.Count);
    });
}
