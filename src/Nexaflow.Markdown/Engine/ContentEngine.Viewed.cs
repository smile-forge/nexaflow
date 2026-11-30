namespace Nexaflow.Markdown.Engine;

public sealed partial class ContentEngine
{
    private ContentView? _view;

    /// <summary>The engine's view of the page it lays, in the content's own units — what shows the content reads and moves.</summary>
    public ContentView View => _view ??= new ContentView(this);
}
