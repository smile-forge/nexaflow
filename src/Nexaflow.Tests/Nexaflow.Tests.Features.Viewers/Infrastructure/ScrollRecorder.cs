using Nexaflow.Markdown.Editing;

namespace Nexaflow.Tests.Features.Infrastructure;

/// <summary>
/// What a page's editor asks of whatever shows it, kept for a test to read: the lines it asked to be put on screen, and where. It takes what
/// the editor hands it as a view does — the caret and what is picked out stand where they were put — and draws nothing.
/// </summary>
public sealed class ScrollRecorder : IContentEditorView
{
    private readonly ContentEditor _editor;

    /// <summary>Shows <paramref name="editor"/> from now on, keeping what it asks.</summary>
    public ScrollRecorder(ContentEditor editor)
    {
        _editor = editor;
        editor.Attach(this);
    }

    /// <summary>Every line the editor asked to be put on screen, from nought, with where — in the order it asked.</summary>
    public List<(int Line, ShownPlace Place)> Shown { get; } = [];

    public void Take(EditState next) => _editor.Stood(next);

    public void Write(ContentChange change)
    {
        var before = _editor.State;
        var document = _editor.Document.Current.Apply(change);
        var after = new EditState(Math.Clamp(change.Caret, 0, document.Length));
        _editor.Document.Wrote(before, after, document);
        _editor.Stood(after);
    }

    public void ShowLine(int line, ShownPlace place) => Shown.Add((line, place));

    public IReadOnlyList<(int Start, int End)> Foldable() => [];

    /// <summary>Every edit the editor asked to be made, in the order it asked.</summary>
    public List<ContentEditing> Made { get; } = [];

    public void Make(ContentEditing edit) => Made.Add(edit);

    public void Undo()
    {
        if (_editor.Document.Undo() is { } state) _editor.Stood(state);
    }

    public void Redo()
    {
        if (_editor.Document.Redo() is { } state) _editor.Stood(state);
    }

    public Nexaflow.Markdown.Engine.SourceStats Stats() => new([]);

    public IWrittenSource Written => Nexaflow.Markdown.Engine.SourceParser.Plain(_editor.Document.Current);

}
