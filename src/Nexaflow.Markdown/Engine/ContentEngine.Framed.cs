namespace Nexaflow.Markdown.Engine;

public sealed partial class ContentEngine
{
    private ContentFrame? _frame;

    /// <summary>What a paint of the content draws — what whatever draws it reads.</summary>
    public ContentFrame Frame => _frame ??= new ContentFrame(this);
}
