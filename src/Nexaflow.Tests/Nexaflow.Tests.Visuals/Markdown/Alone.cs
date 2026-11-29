using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Markdown;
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
using Nexaflow.Markdown.Binding;
using System.Collections.Generic;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Content put on a <see cref="NexaTextSurface"/> of its own — the one control content is ever shown on — with nothing round it: one
/// language's content laid out by the engine as a document lays out what it holds in that language, or a whole document.
///
/// <para>
/// For a test about what content draws and what the surface does with it — where its pieces go, what a press on them means, what it
/// looks like. The surface is drawn in the palette handed over and at its size, so a test's numbers are the palette's own.
/// </para>
/// </summary>
internal static class Alone
{
    /// <summary><paramref name="source"/> as the language <paramref name="language"/> names draws it, in <paramref name="palette"/>, reading what is bound in it from <paramref name="data"/>.</summary>
    public static NexaTextSurface Drawn(string language, string source, LayoutStyle? palette = null, IDataContext? data = null)
    {
        if (!ContentLanguages.Reads(language)) throw new ArgumentException($"no language reads '{language}'", nameof(language));

        var surface = Shown(source, language, palette ?? WpfStyles.FromTheme());
        surface.DataSource = data;
        surface.Cursor = Cursors.Arrow;
        surface.HorizontalAlignment = HorizontalAlignment.Left;
        surface.Margin = new Thickness(0, 4, 0, 10);

        return surface;
    }

    /// <summary>A score on a surface of its own, written in to by nobody, drawn <paramref name="zoom"/> times its natural size.</summary>
    public static NexaTextSurface Engraved(MusicDialect dialect, string source, LayoutStyle palette, double zoom = 1)
    {
        var surface = Shown(source, dialect == MusicDialect.LilyPond ? "lilypond" : "abc", palette, readOnly: true);
        surface.Zoom = zoom;

        return surface;
    }

    /// <summary>A markdown document on a surface of its own, in the dark palette, answered by <paramref name="host"/>.</summary>
    public static NexaTextSurface Document(string markdown, ILayoutActions? host = null, bool readOnly = false) =>
        Shown(markdown, null, WpfStyles.Dark, host, readOnly);

    /// <summary>
    /// <paramref name="source"/> on a surface of its own, written in <paramref name="language"/> — a document where that is null — drawn in
    /// <paramref name="palette"/> at its own text size and tab width, and answered by <paramref name="host"/>.
    /// </summary>
    public static NexaTextSurface Shown(string source, string? language, LayoutStyle palette, ILayoutActions? host = null, bool readOnly = false)
    {
        var surface = new NexaTextSurface
        {
            WrittenIn = language,
            Palette = palette,
            BaseFontSize = palette.TextSize,
            TabWidth = palette.TabWidth,
            IsReadOnly = readOnly,
            Host = host,
        };
        surface.Document.Load(source);

        return surface;
    }

    /// <summary>
    /// Everything painted inside <paramref name="surface"/>, each in the frame of what painted it, once all of it is painted afresh — what a
    /// test of what the content draws reads: the caret, the wash, the words.
    /// </summary>
    public static IReadOnlyList<DrawingGroup> Painted(NexaTextSurface surface)
    {
        Repainted(surface);
        surface.UpdateLayout();

        var drawn = new List<DrawingGroup>();
        Gathered(surface, drawn);

        return drawn;
    }

    private static void Repainted(Visual visual)
    {
        (visual as UIElement)?.InvalidateVisual();
        for (var at = 0; at < VisualTreeHelper.GetChildrenCount(visual); at++)
            if (VisualTreeHelper.GetChild(visual, at) is Visual child) Repainted(child);
    }

    private static void Gathered(Visual visual, List<DrawingGroup> into)
    {
        if (VisualTreeHelper.GetDrawing(visual) is { } drawing) into.Add(drawing);
        for (var at = 0; at < VisualTreeHelper.GetChildrenCount(visual); at++)
            if (VisualTreeHelper.GetChild(visual, at) is Visual child) Gathered(child, into);
    }
}
