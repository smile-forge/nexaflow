using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nexaflow.Icons;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Tests.Visuals.Avalonia.Icons;

/// <summary>
/// A control's hold on a picture the shell draws: what is answered at once is in hand at once, what arrives later redraws it, and
/// the ticket for it is given up when the control leaves the tree, forgets, or moves to a screen of another scaling. The pictures
/// themselves are the shell's pixels as they were drawn, made once.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Icons has no node in the product tree")]
public class ShellIconRequestTests
{
    /// <summary>Two pixels, premultiplied BGRA: opaque blue, and half-transparent red.</summary>
    private static ShellIconPixels TwoPixels() => new(2, 1, [255, 0, 0, 255, 0, 0, 128, 128]);

    [TestMethod]
    public void APicture_IsTheShellsPixels_MadeOnce() => AvaloniaSession.Run(() =>
    {
        var pixels = TwoPixels();
        var picture = ShellIconBitmaps.Of(pixels);

        Assert.AreEqual(new global::Avalonia.PixelSize(2, 1), picture.PixelSize);
        Assert.AreSame(picture, ShellIconBitmaps.Of(pixels), "the same pixels made a second picture");

        var read = new byte[pixels.Pixels.Length];
        var pinned = System.Runtime.InteropServices.GCHandle.Alloc(read, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { picture.CopyPixels(new global::Avalonia.PixelRect(0, 0, 2, 1), pinned.AddrOfPinnedObject(), read.Length, pixels.Stride); }
        finally { pinned.Free(); }
        CollectionAssert.AreEqual(pixels.Pixels, read);
    });

    [TestMethod]
    public void WhatIsAnsweredAtOnce_IsInHandAtOnce() => AvaloniaSession.Run(() =>
    {
        var request = new ShellIconRequest(new Border());

        request.Ask(_ => new ShellIconLookup(TwoPixels(), null));

        Assert.IsFalse(request.IsStale);
        Assert.IsInstanceOfType<Bitmap>(request.Icon);
    });

    [TestMethod]
    public void WhatArrivesLater_IsTakenWhenItArrives() => AvaloniaSession.Run(() =>
    {
        var request = new ShellIconRequest(new Border());
        Action<ShellIconPixels>? arrive = null;

        request.Ask(arrived => { arrive = arrived; return new ShellIconLookup(null, new Ticket()); });
        Assert.IsNull(request.Icon);

        arrive!(TwoPixels());
        Assert.IsNotNull(request.Icon);
    });

    [TestMethod]
    public void Forgetting_GivesUpTheTicket_AndAsksAgainNextTime() => AvaloniaSession.Run(() =>
    {
        var request = new ShellIconRequest(new Border());
        var ticket = new Ticket();
        request.Ask(_ => new ShellIconLookup(null, ticket));

        request.Forget();

        Assert.IsTrue(ticket.GivenUp);
        Assert.IsTrue(request.IsStale);
    });

    [TestMethod]
    public void AControlLeavingTheTree_StopsWaiting() => AvaloniaSession.Run(() =>
    {
        var row = new Border();
        var request = new ShellIconRequest(row);
        var window = new Window { Content = row };
        window.Show();
        var ticket = new Ticket();
        request.Ask(_ => new ShellIconLookup(null, ticket));

        window.Content = null;

        Assert.IsTrue(ticket.GivenUp, "a row out of the tree still waits for its picture");
        Assert.IsTrue(request.IsStale, "a row back in the tree would not ask again");
        window.Close();
    });

    [TestMethod]
    public void AScreenOfAnotherScaling_IsAskedForAgain_AtItsScaling() => AvaloniaSession.Run(() =>
    {
        var row = new Border();
        var request = new ShellIconRequest(row);
        var window = new Window { Content = row };
        window.Show();
        request.Ask(_ => new ShellIconLookup(TwoPixels(), null));

        window.SetRenderScaling(2);

        Assert.IsTrue(request.IsStale, "a picture drawn for one scaling is kept on a screen of another");
        Assert.AreEqual(2, request.Scaling);
        window.Close();
    });

    [TestMethod]
    public void AnAnswer_IsHandedToTheUiThread()
    {
        var ui = AvaloniaSession.Run(() => Environment.CurrentManagedThreadId);
        var thread = AvaloniaSession.Run(() => DispatcherAnswerThread.For(Dispatcher.UIThread));
        int? answeredOn = null;

        thread.Post(() => answeredOn = Environment.CurrentManagedThreadId);
        AvaloniaSession.Settle();

        Assert.AreEqual(ui, answeredOn, "the answer was not handed to the UI thread");
        Assert.AreSame(thread, AvaloniaSession.Run(() => DispatcherAnswerThread.For(Dispatcher.UIThread)), "a dispatcher has two answer threads");
    }

    private sealed class Ticket : IDisposable
    {
        public bool GivenUp { get; private set; }

        public void Dispose() => GivenUp = true;
    }
}
