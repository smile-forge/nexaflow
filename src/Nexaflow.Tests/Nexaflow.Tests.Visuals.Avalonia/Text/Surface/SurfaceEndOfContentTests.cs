using Avalonia.Controls.Primitives;
using Avalonia.Input;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Surface;

/// <summary>
/// The foot of what is written, on a surface that scrolls itself: going to the last line, or to the very end with Ctrl+End, brings it onto the
/// page with the caret's line on it — in text short enough to be laid whole and text long enough to be laid a stretch at a time, ending with a
/// line end (whose line after it is a line of its own, numbered beside the page) or without one.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class SurfaceEndOfContentTests
{
    private static (NexaTextSurface Surface, EditedDocument Document, ContentEditor Editor) Shown(int lines, bool closed)
    {
        var text = string.Join("\n", Enumerable.Range(1, lines).Select(line => $"Line {line} - lorem ipsum dolor sit amet consectetur."));
        var document = new EditedDocument(closed ? text + "\n" : text);
        var editor = new ContentEditor(document);
        var surface = new NexaTextSurface
        {
            Document = document,
            Editor = editor,
            WrittenIn = TextParser.Language,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        return (surface, document, editor);
    }

    /// <summary>The lines numbered on the page, from one: the first and the last.</summary>
    private static (int First, int Last) Numbered(NexaTextSurface surface)
    {
        var shown = surface.LinesShown();
        return (shown[0].Number, shown[^1].Number);
    }

    [TestMethod]
    [DataRow(300, true)]
    [DataRow(2000, true)]
    [DataRow(2000, false)]
    public void GoingToTheLastLine_BringsTheFootOfTheTextOntoThePage(int lines, bool closed) => AvaloniaSession.Run(() =>
    {
        var (surface, _, editor) = Shown(lines, closed);

        Themed.Showing(surface, window =>
        {
            // Centred where it can be: the end of the text holds the page from going further, and the line is on it.
            editor.ScrollToLine(lines - 1, ShownPlace.Centre);
            Themed.Settle(window);

            Assert.AreEqual(surface.ScrollableHeight, surface.VerticalOffset, 0.5, "the page goes as far down as it can");
            Assert.AreEqual(closed ? lines + 1 : lines, Numbered(surface).Last, "down to the last line, numbered");
            Assert.IsTrue(Numbered(surface).First <= lines, "with the line gone to on it");
        }, height: 600);
    });

    [TestMethod]
    [DataRow(300, true)]
    [DataRow(2000, true)]
    [DataRow(2000, false)]
    public void CtrlEnd_PutsTheCaretAtTheEnd_WithItsLineOnThePage(int lines, bool closed) => AvaloniaSession.Run(() =>
    {
        var (surface, document, editor) = Shown(lines, closed);

        Themed.Showing(surface, window =>
        {
            surface.Focus();
            Themed.Settle(window);

            surface.Pressed(Key.End, KeyModifiers.Control);
            Themed.Settle(window);

            Assert.AreEqual(document.Current.Length, editor.Caret, "the caret is at the very end");
            Assert.AreEqual(surface.ScrollableHeight, surface.VerticalOffset, 0.5, "and the page has come down to it");

            var caretLine = document.Current.LineOf(editor.Caret) + 1;
            var (first, last) = Numbered(surface);
            Assert.IsTrue(first <= caretLine && caretLine <= last, $"the caret's line, {caretLine}, is on the page ({first} to {last})");

            // And back to the top, and down again: the same place, not a screen or a stretch short of it.
            surface.Pressed(Key.Home, KeyModifiers.Control);
            Themed.Settle(window);
            surface.Pressed(Key.End, KeyModifiers.Control);
            Themed.Settle(window);
            Assert.AreEqual(surface.ScrollableHeight, surface.VerticalOffset, 0.5);
        }, height: 600);
    });
}
