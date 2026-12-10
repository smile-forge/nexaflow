using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Nexaflow.Interaction;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Prose;
using Nexaflow.Media.Png;

namespace Nexaflow.IO.Documents;

/// <summary>
/// What a copy of content goes on a clipboard as, and what a paste off one comes to — for a page placing the copies its text asks
/// for and answering its pastes. A copy goes on as the words a reader sees, its Markdown as the app's own kind, its marked-up text
/// and its rich text for a rich destination (Word, WordPad, Outlook, mail), a picture it draws as PNG, and whether it is a block of columns; whatever it is
/// pasted into takes the one it can use. Everything is spelled from what the engine laid out for the copy, never read again.
/// </summary>
public static class ContentClipboard
{
    /// <summary>What a copy that is a block of columns is marked with, as editors that pick out columns mark theirs.</summary>
    public const string ColumnFormat = "MSDEVColumnSelect";

    /// <summary>The kinds a paste is read from: the app's Markdown, marked-up text and words.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [DragKinds.Markdown, DragKinds.Html, DragKinds.Text];

    /// <summary>The words of a copy: what a reader sees, a blank line between blocks.</summary>
    private static readonly TextDocumentWriter Text = new();

    /// <summary>The marked-up text of a copy, each heading with the name a link reaches it by.</summary>
    private static readonly HtmlDocumentWriter Html = new(new HtmlWriting { Anchors = true });

    /// <summary>The rich text of a copy.</summary>
    private static readonly RtfDocumentWriter Rich = new();

    /// <summary>The words a reader sees in <paramref name="copy"/>, with the marks taken off — what a plain destination is pasted.</summary>
    public static string PlainWords(ContentCopy copy) => copy.Words ?? (copy.Shown is { } shown ? Text.Written(shown) : copy.Markdown);

    /// <summary>
    /// <paramref name="copy"/> marked up, as a clipboard carries HTML — for a rich destination: Word, Outlook, mail. Empty where nothing
    /// in it is marked up.
    /// </summary>
    public static string MarkedUp(ContentCopy copy) => copy.Shown is { } shown ? WrapCfHtml(Html.Written(shown)) : string.Empty;

    /// <summary>
    /// <paramref name="copy"/> as rich text — what a word processor takes where it prefers RTF to HTML, WordPad among them. Empty where
    /// nothing in it is set as it looks.
    /// </summary>
    public static string RichText(ContentCopy copy) => copy.Shown is { } shown ? Rich.Written(shown) : string.Empty;

    /// <summary>
    /// <paramref name="copy"/> as what goes on a clipboard: its words, its Markdown as the app's own kind, its marked-up text, and —
    /// for a block that draws a picture — the picture, as PNG. A document takes the picture, an editor takes the Markdown, and
    /// neither has to be asked which was meant.
    /// </summary>
    public static ComposedPayload Payload(ContentCopy copy)
    {
        // Words copied as drawn are no Markdown: a paste reads them as they look from the marked-up text instead.
        var payload = ComposedPayload.OfText(PlainWords(copy));
        if (copy.Words is null) payload = payload.With(DragKinds.Markdown, copy.Markdown);
        if (MarkedUp(copy) is { Length: > 0 } html) payload = payload.With(DragKinds.Html, html);
        if (RichText(copy) is { Length: > 0 } rtf) payload = payload.With(DragKinds.Rtf, rtf);
        if (copy.Picture is { } picture && Png(picture) is { } png) payload = payload.With(DragKinds.Image, png);
        if (copy.Column) payload = payload.With(ColumnFormat, string.Empty);
        return payload;
    }

    /// <summary>
    /// Puts <paramref name="copy"/> on <paramref name="clipboard"/>, and says whether it went on: false where there is no clipboard,
    /// or another application held it open.
    /// </summary>
    public static Task<bool> PlaceAsync(IShellClipboard? clipboard, ContentCopy copy)
        => clipboard?.WriteAsync(Payload(copy)) ?? Task.FromResult(false);

    /// <summary>What <paramref name="pasted"/> comes to: its words, and the best Markdown it carries.</summary>
    public static ContentPaste Read(IDragPayload pasted)
    {
        var words = pasted.Text();

        return new ContentPaste(words ?? string.Empty, HtmlToMarkdown.Best(pasted.Read(DragKinds.Markdown) as string, pasted.Html(), words) ?? string.Empty);
    }

    /// <summary>
    /// What is on <paramref name="clipboard"/>, as a paste: null where there is no clipboard, nothing on it is words, or it could
    /// not be read.
    /// </summary>
    public static async Task<ContentPaste?> ReadAsync(IShellClipboard? clipboard)
    {
        if (clipboard is null) return null;

        try
        {
            var read = Read(await clipboard.ReadAsync(Kinds));
            return read.Words.Length > 0 || read.Markdown.Length > 0 ? read : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A picture as PNG, set on white as the page it was copied from is — null for one that holds no pixels. A picture drawn whole
    /// keeps every pixel as it drew it.
    /// </summary>
    private static byte[]? Png(LayoutPicture picture)
    {
        if (picture.Pixels(double.PositiveInfinity) is not { } drawn) return null;

        var rgb = new byte[drawn.Across * drawn.Down * 3];
        for (int from = 0, to = 0; from < drawn.Bytes.Length; from += 4, to += 3)
        {
            int alpha = drawn.Bytes[from + 3];
            rgb[to]     = OnWhite(drawn.Bytes[from + 2], alpha);
            rgb[to + 1] = OnWhite(drawn.Bytes[from + 1], alpha);
            rgb[to + 2] = OnWhite(drawn.Bytes[from], alpha);
        }

        return PngEncoder.EncodeRgb(rgb, drawn.Across, drawn.Down);
    }

    private static byte OnWhite(byte channel, int alpha) => (byte)((channel * alpha + 255 * (255 - alpha) + 127) / 255);

    private static string WrapCfHtml(string fragment)
    {
        const string headerFmt =
            "Version:0.9\r\nStartHTML:{0:00000000}\r\nEndHTML:{1:00000000}\r\n" +
            "StartFragment:{2:00000000}\r\nEndFragment:{3:00000000}\r\n";
        const string pre  = "<html><body><!--StartFragment-->";
        const string post = "<!--EndFragment--></body></html>";

        var enc       = Encoding.UTF8;
        int headerLen = enc.GetByteCount(string.Format(headerFmt, 0, 0, 0, 0));
        int startFrag = headerLen + enc.GetByteCount(pre);
        int endFrag   = startFrag + enc.GetByteCount(fragment);
        int endHtml   = endFrag   + enc.GetByteCount(post);

        return string.Format(headerFmt, headerLen, endHtml, startFrag, endFrag) + pre + fragment + post;
    }
}
