using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The surface's pictures, <see cref="NexaTextSurface.Pictures"/>: whatever reads them for the host — beside the document, out of a
/// language pack — the surface draws what it is handed, and lays the page out again when a picture that was on its way arrives.
/// What a host's answer becomes on the page is <c>MarkdownImageTests</c>. UI category: text is set on an STA thread; no window opens.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("md-image-resolver")]
public class MarkdownImageResolverTests
{
    private const string Doc = "![pic alt](pic.png)\n";

    [TestMethod]
    public void TheSurfaceDrawsThePicturesItIsHanded() => VisualsSession.OnUi(() =>
    {
        var view = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Pictures = new Later(Png()) { Here = true } };
        view.Document.Load(Doc);

        Lay(view);

        Assert.AreEqual(1, Drawn(view).Count);
    });

    [TestMethod]
    public void APictureOnItsWay_IsDrawnOnceItArrives() => VisualsSession.OnUi(() =>
    {
        var later = new Later(Png());
        var view = VisualsSession.Staged(new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Pictures = later });
        view.Document.Load(Doc);

        Lay(view);
        Assert.AreEqual(0, Drawn(view).Count, "nothing is drawn of a picture still on its way");

        later.Arrive();
        Pump();
        Lay(view);

        Assert.AreEqual(1, Drawn(view).Count, "the page was not laid out again when the picture came");
    });

    /// <summary>A host whose one picture is on its way until it <see cref="Arrive"/>s.</summary>
    private sealed class Later(byte[] png) : IContentPictures
    {
        public bool Here { get; set; }

        public byte[]? Named(string named) => Here ? png : null;

        public event EventHandler? Arrived;

        public void Arrive()
        {
            Here = true;
            Arrived?.Invoke(this, EventArgs.Empty);
        }
    }

    private static void Lay(NexaTextSurface view)
    {
        view.Measure(new Size(640, 2000));
        view.Arrange(new Rect(0, 0, 640, 2000));
        view.UpdateLayout();
    }

    private static List<IImage> Drawn(NexaTextSurface view)
    {
        var drawn = new List<IImage>();

        foreach (var piece in view.LaidOut.Root.SelfAndDescendants())
            foreach (var mark in piece.Marks)
                if (mark is Nexaflow.Markdown.Layout.PictureMark picture) drawn.Add(((Nexaflow.Visuals.Avalonia.Text.Painting.AvaloniaPicture)picture.Picture).Source);

        return drawn;
    }

    /// <summary>Runs what the UI thread was asked to do since — where the surface lays its page out again.</summary>
    private static void Pump() => Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

    private static byte[] Png()
    {
        using var picture = new WriteableBitmap(new PixelSize(1, 1), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        return picture.Png();
    }
}
