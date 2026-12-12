using System.Text;

using Nexaflow.Features.Common;
using Nexaflow.Features.Text.Model;
using Nexaflow.Search;

namespace Nexaflow.Features.Text.ViewModels;

/// <summary>
/// What the assistant's tools ask of the page (<see cref="ClientTools.TextEditorTools"/>): lines of the whole file read, found and written —
/// each on the page's own thread, through the same document the reader writes in, so what the assistant does shows on the page, can be
/// taken back, and is saved as the reader's edits are.
/// </summary>
public sealed partial class TextViewModel
{
    internal IShellServices Shell => _shell;

    /// <summary>How many lines the whole file comes to, as it is written now.</summary>
    internal long TotalLines => _text.LineCount;

    /// <summary>
    /// Up to <paramref name="count"/> lines of the whole file from <paramref name="startLine"/> (from one), as written now, each after its
    /// number and a tab.
    /// </summary>
    internal Task<string> ReadNumberedLinesAsync(int startLine, int count, CancellationToken ct) =>
        _shell.RunOnUiAsync(() => Task.FromResult(_text.NumberedLines(startLine, count)));

    /// <summary>
    /// Finds <paramref name="query"/> in the whole file as written now, for the assistant — the lines it is on, each with what is written on
    /// it — and shows the same search on the page, so the reader sees what the assistant found.
    /// </summary>
    internal async Task<string> ToolFindAsync(string query, bool regex, bool caseSensitive, int max, CancellationToken ct)
    {
        // The page shows the very search read below — its case rule too — so what is marked is what the model is told of.
        var request = new SearchRequest(query, IsRegex: regex, MatchCase: caseSensitive);
        var shown = await await _shell.RunOnUiAsync(() =>
        {
            SetSuppressed(() => MatchCase = caseSensitive);
            return Task.FromResult(SearchAsync(request, display: true, ct));
        });
        if (shown.Failed) return shown.Message ?? "That search could not be run.";

        var found = await await _shell.RunOnUiAsync(() => Task.FromResult(_find.ReadAsync(FindRequests.Query(request), max, ct)));

        if (found.Count == 0) return "No matches.";

        var text = new StringBuilder();
        foreach (var (line, written) in found.First) text.Append("line ").Append(line + 1).Append(": ").Append(written).Append('\n');

        return $"{found.Count} match(es) on {found.Lines.Length} line(s). Showing the first {found.First.Count} lines:\n{text}";
    }

    /// <summary>
    /// Writes <paramref name="newText"/> in place of lines <paramref name="startLine"/> to <paramref name="endLine"/> of the whole file
    /// (from nought, both kept), or before <paramref name="startLine"/> where <paramref name="endLine"/> comes before it — one step to take back.
    /// False, where the lines reach further than one window onto a file too long for one document holds.
    /// </summary>
    internal Task<bool> ApplyAiLineEditAsync(long startLine, long endLine, string newText, CancellationToken ct) =>
        _shell.RunOnUiAsync(() => Task.FromResult(_text.WriteLines(startLine, endLine, newText)));

    /// <summary>
    /// Replaces <paramref name="pattern"/> — a regular expression where <paramref name="regex"/> says, otherwise the characters as written — on
    /// lines <paramref name="fromLine"/> to <paramref name="toLine"/> of the whole file, from nought; how many it replaced.
    /// </summary>
    internal Task<int> ApplyAiReplaceAsync(string pattern, string replacement, bool regex, bool caseSensitive, long fromLine, long toLine, CancellationToken ct) =>
        _shell.RunOnUiAsync(() => Task.FromResult(_text.Replace(pattern, replacement, regex, caseSensitive, fromLine, toLine)));

    internal async Task SaveFromToolAsync()
    {
        // Awaited through to the write, so what is said next is the save's outcome: a task with no result would bind to the Action
        // overload, which only asks for the save.
        if (SaveCommand.CanExecute(null))
            await _shell.RunOnUiAsync(async () => { await SaveCommand.ExecuteAsync(null); return true; });
    }
}
