using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Markdown;
using ContentElement = Nexaflow.Visuals.Text.Editing.ContentElement;
using Nexaflow.Markdown.Engine.Languages;
using Nexaflow.Markdown.Engine.Music;
using Nexaflow.Visuals.Text.Markdown.Music.Abc;
using Nexaflow.Markdown.Layout.Scores;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Music.Abc;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// One language's content drawn on an element of its own: laid out by the engine, as a document lays out what it holds in
/// that language, and shown with nothing round it.
///
/// <para>
/// For a test about what a language draws — where its pieces go, what it looks like — rather than about a document. What a
/// document adds, writing in the content and answering what its pieces offer, is tested on a <see cref="NexaTextSurface"/>,
/// where it happens.
/// </para>
/// </summary>
internal static class Alone
{
    /// <summary><paramref name="source"/> as the language <paramref name="language"/> names draws it, in <paramref name="palette"/>, told what the host says.</summary>
    public static ContentElement Drawn(string language, string source, LayoutStyle? palette = null, ContentInputs? inputs = null)
    {
        if (!ContentLanguages.Reads(language)) throw new ArgumentException($"no language reads '{language}'", nameof(language));

        var style = palette ?? WpfStyles.FromTheme();
        return new ContentElement(source, style, new ContentEngine(WpfMedium.OnThisThread, WpfStyles.Dark, inputs), language)
        {
            Cursor = Cursors.Arrow,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 10),
        };
    }

    /// <summary>A score on an element of its own, written in to by nobody.</summary>
    public static ContentElement Engraved(MusicDialect dialect, string source, LayoutStyle palette, double zoom = 1)
    {
        var named = dialect == MusicDialect.LilyPond ? "lilypond" : "abc";

        return new(source, palette, new ContentEngine(WpfMedium.OnThisThread, WpfStyles.Dark), named) { IsReadOnly = true, Zoom = zoom };
    }
}
