using System.Threading;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Features;

/// <summary>An engine showing a page's document as its surface would, for a page asking what only what shows the document can say.</summary>
public static class PageEngines
{
    /// <summary>An engine showing <paramref name="editor"/>'s document written in <paramref name="language"/>, as the page's surface shows it.</summary>
    public static ContentEngine Show(ContentEditor editor, string? language)
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, new SynchronizationContext());
        engine.Show(new ShownAs(AvaloniaStyles.Light) { Language = language });
        engine.Editor = editor;
        return engine;
    }
}
