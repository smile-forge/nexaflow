using System;
using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Languages;
using Nexaflow.Markdown.Engine.Music;
using Nexaflow.Markdown.Layout.Scores;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Music.Abc;
using Nexaflow.Markdown.Binding;
using System.Collections.Generic;
using Avalonia.VisualTree;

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

        var surface = Shown(source, language, palette ?? AvaloniaStyles.FromTheme());
        surface.DataSource = data;
        surface.Cursor = new Cursor(StandardCursorType.Arrow);
        surface.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        surface.Margin = new Thickness(0, 4, 0, 10);

        return surface;
    }

    /// <summary>A score on a surface of its own, written in to by nobody.</summary>
    public static NexaTextSurface Engraved(MusicDialect dialect, string source, LayoutStyle palette) =>
        Shown(source, dialect == MusicDialect.LilyPond ? "lilypond" : "abc", palette, readOnly: true);

    /// <summary>A markdown document on a surface of its own, in the dark palette, answered by <paramref name="host"/>.</summary>
    public static NexaTextSurface Document(string markdown, ILayoutActions? host = null, bool readOnly = false) =>
        Shown(markdown, ContentLanguages.MarkdownLanguage, AvaloniaStyles.Dark, host, readOnly);

    /// <summary>
    /// <paramref name="source"/> on a surface of its own, written in <paramref name="language"/> — <see cref="ContentLanguages.MarkdownLanguage"/> for a document — drawn in
    /// <paramref name="palette"/> at its own text size and tab width, and answered by <paramref name="host"/>: standing on a stage of its own
    /// (<see cref="VisualsSession.Staged"/>), as a surface stands on a page, so it is laid, takes the keyboard and paints as one does. A test
    /// that puts it in something of its own takes it off the stage first (<see cref="VisualsSession.Unstaged"/>).
    /// </summary>
    public static NexaTextSurface Shown(string source, string language, LayoutStyle palette, ILayoutActions? host = null, bool readOnly = false)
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

        return VisualsSession.Staged(surface);
    }

    /// <summary>
    /// Everything painted inside <paramref name="surface"/>, each visual's own drawing in its own frame — what a test of what the content
    /// draws reads: the caret, the wash, the words. Asked of each visual afresh, as the renderer asks it.
    /// </summary>
    public static IReadOnlyList<DrawingGroup> Painted(NexaTextSurface surface)
    {
        surface.UpdateLayout();

        var drawn = new List<DrawingGroup>();
        foreach (var visual in surface.GetSelfAndVisualDescendants())
        {
    if (visual.OwnDrawing() is { Children.Count: > 0 } drawing) drawn.Add(drawing);
        }

        return drawn;
    }
}
