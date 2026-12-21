using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Stages;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Prose;

namespace Nexaflow.Tests.Visuals.Markdown.Prose;

/// <summary>
/// A picture in a document: read by the host — beside the document, or anywhere else — decoded, fitted, and drawn into the page.
///
/// <para>
/// <strong>Where a picture comes from is the host's, and where it goes is the builder's.</strong> A name in
/// the source means nothing on its own — the same <c>![](pic.png)</c> is a file on disk in one document and a
/// frame of a language pack in another — so a stage resolves it and hangs the picture on the node, and by the
/// time a builder sees it there is nothing left to look up.
/// </para>
/// <para>
/// These are the behaviours <c>MarkdownImageResolverTests</c> pinned on the FlowDocument renderer, asked of
/// the layout tree instead.
/// </para>
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("md-image-resolver")]
public class MarkdownImageTests
{
    private const string Doc = "![pic alt](pic.png)\n";

    [TestMethod]
    public void WhatTheHostReadsIsDrawn_DecodedOnceAndShared() => UiThread.Run(() =>
    {
        var png = Png(1, 1);
        var host = new Answering(named => named == "pic.png" ? png : null);

        var first = Pictures(Lay(Doc, host)).Single();

        Assert.IsInstanceOfType<Bitmap>(first, "the host's bytes are decoded");
        Assert.AreSame(first, Pictures(Lay(Doc, host)).Single(), "the same bytes are decoded once, and every view of the page shares the one picture");
    });

    [TestMethod]
    public void APictureBesideTheDocument_IsReadThroughTheFileSystem() => UiThread.Run(() => WithPngOnDisk(folder =>
    {
        Assert.AreEqual(1, Pictures(Lay(Doc, new DocumentPictures(VirtualFileSystem.Instance, folder))).Count);
    }));

    [TestMethod]
    public void BytesThatAreNoPicture_AreTheWordsWrittenInstead() => UiThread.Run(() =>
    {
        var laid = Lay(Doc, _ => [1, 2, 3]);

        Assert.AreEqual(0, Pictures(laid).Count);
        StringAssert.Contains(Drawn(laid), "pic alt");
    });

    [TestMethod]
    public void AndWhereNothingIsFoundTheWordsWrittenInsteadAreDrawn() => UiThread.Run(() =>
    {
        var laid = Lay(Doc, new Answering(_ => throw new InvalidOperationException("host bug")));

        Assert.AreEqual(0, Pictures(laid).Count, "nothing was found, so nothing is drawn as a picture");
        StringAssert.Contains(Drawn(laid), "pic alt", "which is the whole point of alt text");
    });

    [TestMethod]
    public void APictureIsFittedDownAndNeverUp() => UiThread.Run(() =>
    {
        var huge = Box(Lay(Doc, _ => Png(4000, 2000)));
        var tiny = Box(Lay(Doc, _ => Png(12, 8)));

        Assert.AreEqual(600, huge.Width, 0.5, "a picture bigger than the page is brought down to fit");
        Assert.AreEqual(300, huge.Height, 0.5, "and keeps its proportions coming down");

        Assert.AreEqual(12, tiny.Width, 0.5, "a small picture is left alone rather than blown up to fill");
        Assert.AreEqual(8, tiny.Height, 0.5);
    });

    [TestMethod]
    public void AWidthAfterABarIsTheWidthDrawn_KeepingThePicturesProportions() => UiThread.Run(() =>
    {
        var down = Box(Lay("![pic alt|300](pic.png)\n", _ => Png(4000, 2000)));
        Assert.AreEqual(300, down.Width, 0.5);
        Assert.AreEqual(150, down.Height, 0.5);

        var up = Box(Lay("![pic alt|48](pic.png)\n", _ => Png(12, 8)));
        Assert.AreEqual(48, up.Width, 0.5, "asked for, a small picture is drawn bigger");
        Assert.AreEqual(32, up.Height, 0.5);
    });

    [TestMethod]
    public void AWidthAndAHeightAreBothKept() => UiThread.Run(() =>
    {
        var box = Box(Lay("![pic alt|300x100](pic.png)\n", _ => Png(4000, 2000)));

        Assert.AreEqual(300, box.Width, 0.5);
        Assert.AreEqual(100, box.Height, 0.5);
    });

    [TestMethod]
    public void WhereNothingIsFound_TheSizeIsNoPartOfTheWordsDrawnInstead() => UiThread.Run(() =>
    {
        var drawn = Drawn(Lay("![pic alt|300](pic.png)\n", _ => null));

        StringAssert.Contains(drawn, "pic alt");
        Assert.IsFalse(drawn.Contains("300"), $"the size was drawn as words: '{drawn}'");
    });

    [TestMethod]
    public void APictureSitsInTheSentenceItWasWrittenIn() => UiThread.Run(() =>
    {
        var laid = Lay("Before ![pic alt](pic.png) after.\n", _ => Png(20, 10));

        var words = laid.Root.SelfAndDescendants()
            .Where(piece => piece.Kind == LayoutPieces.Words)
            .Select(piece => Math.Round(piece.Bounds.Y))
            .Distinct()
            .ToList();

        Assert.AreEqual(1, words.Count,
            "the sentence broke into more than one line round a picture that should have sat in it");
    });

    [TestMethod]
    public void AndItStandsForTheCharactersItWasWrittenAs() => UiThread.Run(() =>
    {
        var picture = Pieces(Lay(Doc, _ => Png(20, 10)), LayoutPieces.Picture).Single();

        Assert.IsNotNull(picture.Part, "a press on the picture has to mean the ![…](…) somebody typed");
        Assert.AreEqual(Doc.IndexOf('!'), picture.Part!.Start);
    });

    [TestMethod]
    public void AnImageNobodyResolvedIsStillTheLinkItWasWritten() => UiThread.Run(() =>
    {
        // No stage ran at all, which is every surface that was never given a way to find a picture.
        var laid = Laying.Lay(ContentLanguages.MarkdownLanguage, Doc, 480, AvaloniaStyles.Dark);

        Assert.AreEqual(0, Pictures(laid).Count);
        StringAssert.Contains(Drawn(laid), "pic alt");
    });

    // ── Reading the answers ─────────────────────────────────────────────────

    private static Laid Lay(string source, Func<string, byte[]?> host) => Lay(source, new Answering(host));

    private static Laid Lay(string source, IContentPictures pictures) =>
        Laying.Lay(ContentLanguages.MarkdownLanguage, source, 480, inputs: new ContentInputs(Pictures: SurfacePictures.Finding(pictures)));

    /// <summary>A host answering every name from <paramref name="answer"/>, with nothing ever on its way.</summary>
    private sealed class Answering(Func<string, byte[]?> answer) : IContentPictures
    {
        public byte[]? Named(string named) => answer(named);

        public event EventHandler? Arrived { add { } remove { } }
    }

    private static List<PictureMark> Marks(Laid laid)
    {
        var found = new List<PictureMark>();

        foreach (var piece in laid.Root.SelfAndDescendants())
            foreach (var mark in piece.Marks)
                if (mark is PictureMark picture) found.Add(picture);

        return found;
    }

    private static List<IImage> Pictures(Laid laid) => [.. Marks(laid).Select(mark => ((AvaloniaPicture)mark.Picture).Source)];

    private static LayoutRect Box(Laid laid) => Marks(laid).Single().Bounds;

    private static List<LayoutPiece> Pieces(Laid laid, string kind) =>
        [.. laid.Root.SelfAndDescendants().Where(piece => piece.Kind == kind)];

    private static string Drawn(Laid laid) =>
        string.Concat(laid.Root.SelfAndDescendants()
                          .Where(piece => piece.Words is not null)
                          .Select(piece => piece.Words!.Glyphs.Text));

    /// <summary>A blank picture <paramref name="wide"/> by <paramref name="tall"/>, as the bytes of a PNG.</summary>
    private static byte[] Png(int wide, int tall)
    {
        using var picture = new WriteableBitmap(new PixelSize(wide, tall), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        return picture.Png();
    }

    /// <summary>A real pic.png in a throwaway folder, read the way a page reads the pictures beside its document.</summary>
    private static void WithPngOnDisk(Action<string> body)
    {
        var folder = Path.Combine(TestTemp.Root, "nf-md-pic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            File.WriteAllBytes(Path.Combine(folder, "pic.png"), Png(1, 1));

            body(folder);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch { /* best effort */ }
        }
    }
}
