using System.Collections.ObjectModel;

using Nexaflow.Features.Code.Commands;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.Code.ViewModels;

/// <summary>
/// The page's text commands (<see cref="BuiltInTextEditorCommands"/>): the floating panel's groups — Checksum, Encode, Decode — and the
/// footer's Lines, each run over a context built from the live document and what is picked out of it.
/// </summary>
public sealed partial class CodeViewModel
{
    /// <summary>Mirrors whether the editor has anything picked out — what the selection-only commands come and go with.</summary>
    private bool _hasSelection;

    /// <summary>The floating panel's command-group dropdowns (Checksum / Encode / Decode). Selection-only
    /// groups and entries are dropped when there is no selection, so the panel never offers a no-op.</summary>
    public ObservableCollection<EditorCommandGroupVm> CommandGroups { get; } = [];

    /// <summary>Whether the floating panel has a group to offer — none, for a file read over its blocks.</summary>
    public bool HasCommandGroups => CommandGroups.Count > 0;

    /// <summary>The "Lines" group, surfaced from the footer's line-ending indicator (EOL conversions, plus
    /// prose line ops for plain text). Built again only when the file comes to be held whole or not.</summary>
    public IReadOnlyList<EditorCommandVm> LineCommands { get; private set; } = [];

    /// <summary>
    /// The commands available for this file: the built-ins, minus line-reordering/munging for code/markup (only meaningful on
    /// prose/data) — and none for a file read over its blocks, which every command would first have to make one string.
    /// </summary>
    private IEnumerable<ITextEditorCommand> AvailableCommands =>
        !_code.IsWhole ? [] : BuiltInTextEditorCommands.All.Where(c => IsPlainText || !c.PlainTextOnly);

    private void BuildCommands()
    {
        LineCommands = AvailableCommands.Where(c => c.Group == "Lines")
            .Select(c => new EditorCommandVm(c, this)).ToList();
        OnPropertyChanged(nameof(LineCommands));
        RebuildCommandGroups();
    }

    /// <summary>Rebuilds the floating panel's groups for the current selection state: the "Lines" group is
    /// excluded (it's in the footer), and selection-scoped commands appear only when there is a selection — so
    /// Encode/Decode (all selection-scoped) vanish entirely and Checksum drops its "of selection" entries.</summary>
    private void RebuildCommandGroups()
    {
        CommandGroups.Clear();
        var groups = AvailableCommands
            .Where(c => c.Group != "Lines")
            .Where(c => c.Scope != TextEditScope.Selection || _hasSelection)
            .GroupBy(c => c.Group);
        foreach (var group in groups)
            CommandGroups.Add(new EditorCommandGroupVm(
                group.Key,
                group.First().GroupTitle,
                group.Select(c => new EditorCommandVm(c, this)).ToList()));

        OnPropertyChanged(nameof(HasCommandGroups));
    }

    /// <summary>The panel is rebuilt only when whether anything is picked out flips, so dragging within a selection doesn't churn the menu.</summary>
    private void OnEditorSelectionChanged(object? sender, EventArgs e)
    {
        if (Editor.HasSelection == _hasSelection) return;
        _hasSelection = Editor.HasSelection;
        RebuildCommandGroups();
    }

    /// <summary>The commands the page offers for this file — what the menus list — by the names they are known by.</summary>
    internal IReadOnlyList<ITextEditorCommand> OfferedCommands => AvailableCommands.ToList();

    internal void RunEditorCommand(ITextEditorCommand cmd) =>
        ExecuteEditorCommand(cmd, (label, value) => _ = CopyResultAsync(label, value), _shell.ShowError);

    /// <summary>
    /// Runs <paramref name="cmd"/> over the live document and what is picked out of it, handing what it answers to <paramref name="showResult"/>
    /// and what it refuses with to <paramref name="showError"/>; false where the file is not held whole, so there is no document to run it over.
    /// </summary>
    internal bool ExecuteEditorCommand(ITextEditorCommand cmd, Action<string, string> showResult, Action<string> showError)
    {
        if (_code.WholeText() is not { } text) return false;

        var ctx = new TextEditorContext
        {
            DocumentText     = text,
            SelectedText     = Editor.SelectedText(),
            HasSelection     = Editor.HasSelection,
            CanEdit          = !IsReadOnlyMode,
            Encoding         = SelectedEncoding.Encoding,
            Eol              = SelectedEol.Eol,
            ReplaceDocument  = _code.WriteAll,
            ReplaceSelection = Editor.ReplaceSelection,
            ShowResult       = showResult,
            ShowError        = showError,
        };

        if (!cmd.CanExecute(ctx))
        {
            showError(cmd.Scope == TextEditScope.Selection && !ctx.HasSelection
                ? Str.Get("Code.Editor.SelectFirst")
                : Str.Get("Code.Editor.DocumentReadOnly"));
            return true;
        }

        cmd.Execute(ctx);
        RecomputeLineEndingLabel(); // an EOL-conversion command may have changed the terminator
        return true;
    }

    /// <summary>A command's result, put on the clipboard and told — through the notification service's toast — once it is there.</summary>
    private async Task CopyResultAsync(string label, string value)
    {
        if (await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(value)))
            _shell.ShowNotification(Str.Format("Code.Editor.Copied", label, value));
    }
}
