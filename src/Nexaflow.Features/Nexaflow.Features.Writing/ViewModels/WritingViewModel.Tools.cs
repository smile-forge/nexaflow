using Nexaflow.Interaction;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Writing.ViewModels;

/// <summary>How a write the assistant asked for went.</summary>
internal enum ToolWriting
{
    /// <summary>Written in the document, unsaved.</summary>
    Written,

    /// <summary>Nothing written: what was asked for changes nothing, or cannot be written where it was asked.</summary>
    Unchanged,

    /// <summary>Nothing written: another program is writing the file, so editing could not start.</summary>
    NotEditing,
}

/// <summary>
/// The page as the assistant reads and writes it (<see cref="ClientTools.WritingTools"/>): the document in its format's units
/// (<see cref="IWritingFormat.UnitsOf"/>), what of it is on screen, and its edits — made on the UI thread as the reader's own are, once
/// editing has started, so the reader sees them and can take them back.
/// </summary>
public sealed partial class WritingViewModel
{
    /// <summary>The stretch of source the page shows — where it starts and where it ends, -1 where it shows none. Set by the view.</summary>
    public Func<(int From, int Until)>? ShownStretch { get; set; }

    /// <summary>The document as it now is, in its format's units.</summary>
    internal IDocumentUnits Units => Format.UnitsOf(Source);

    /// <summary>The first and last of <paramref name="units"/> on screen, or null where the page shows none of them. Asked on the UI thread.</summary>
    internal (int First, int Last)? UnitsShown(IDocumentUnits units)
    {
        if (ShownStretch?.Invoke() is not (var from, var until) || from < 0 || units.Count == 0) return null;

        var first = units.UnitAt(from);
        return (first, Math.Max(first, units.UnitAt(Math.Max(until - 1, from))));
    }

    /// <summary>The words on screen, a unit to a line, put on the clipboard — false where another program held it open.</summary>
    internal async Task<bool> CopyShownAsync()
    {
        var words = await _shell.RunOnUiAsync(() =>
        {
            var units = Units;
            return Task.FromResult(UnitsShown(units) is (var first, var last)
                ? string.Join("\n", Enumerable.Range(first, last - first + 1).Select(index => units[index]))
                : string.Empty);
        });

        return await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(words));
    }

    /// <summary>
    /// Writes what <paramref name="edit"/> makes of the document as it now is — on the UI thread, as the reader's own edits are, and editing
    /// started first where it has not.
    /// </summary>
    internal Task<ToolWriting> WriteFromToolAsync(Func<IDocumentUnits, ContentChange?> edit) => _shell.RunOnUiAsync(async () =>
    {
        if (!await EnsureEditingAsync()) return ToolWriting.NotEditing;
        if (edit(Units) is not { Writes.Count: > 0 } change) return ToolWriting.Unchanged;

        Document.Write(change);
        return ToolWriting.Written;
    });
}
