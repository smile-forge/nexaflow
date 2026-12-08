using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.IO.Terminal;

namespace Nexaflow.Features.Wsl.ViewModels;

// ── Suggestions as the person types ───────────────────────────────────────────
//
// Once typing at the prompt pauses, a list under the cursor offers what could come next (ShellCompletions): lines run here before, the
// folders of this PC open in other tabs, and the distro's own bash completion for the word at the cursor. While it is up, Up and Down
// choose, Tab takes the choice and Esc puts it away; every other key is the shell's as ever, and with no list Tab is bash's own.
public sealed partial class WslShellViewModel
{
    /// <summary>How long typing must pause before suggestions are asked for.</summary>
    private static readonly TimeSpan CompletionPause = TimeSpan.FromMilliseconds(180);

    private readonly ShellCompletions _completions;
    private IUiTimer? _completionDelay;
    private CancellationTokenSource? _completing;
    private TerminalTypedLine? _typed;

    /// <summary>What is suggested for what is being typed, most likely first.</summary>
    public ObservableCollection<ShellCompletion> Completions { get; } = [];

    /// <summary>The suggestion Tab takes.</summary>
    [ObservableProperty] private ShellCompletion? _selectedCompletion;

    /// <summary>Whether the suggestions are up, under the cursor.</summary>
    [ObservableProperty] private bool _completionVisible;

    /// <summary>The shell wrote something: what is typed at the prompt may have changed, and suggestions are asked for once it pauses.</summary>
    private void OnOutputArrived()
    {
        if (!_config.SuggestAsYouType) return;
        var typed = _session.TypedLine;
        if (typed == _typed) return;
        _typed = typed;

        if (typed is not { AtEnd: true } || typed.Text.Trim().Length == 0)
        {
            HideCompletions();
            return;
        }
        _completionDelay ??= _shell.CreateUiDelay(CompletionPause, () => _ = SuggestAsync());
        _completionDelay.Stop();
        _completionDelay.Start();
    }

    private async Task SuggestAsync()
    {
        if (_disposed || _typed is not { } typed || _session.Route.Files.GetProgramHost(CurrentPath) is not { } host) return;

        _completing?.Cancel();
        var asking = _completing = new CancellationTokenSource();
        IReadOnlyList<ShellCompletion>? suggested;
        try
        {
            suggested = await _completions.ForAsync(typed, host, CurrentPath, [.. CommandHistory], OpenWindowsFolders(), asking.Token);
        }
        catch (OperationCanceledException) { return; }

        await _shell.RunOnUiAsync(() =>
        {
            if (_disposed || asking.IsCancellationRequested || _typed != typed || suggested is null) return;
            Completions.Clear();
            foreach (var suggestion in suggested) Completions.Add(suggestion);
            SelectedCompletion = Completions.FirstOrDefault();
            CompletionVisible  = Completions.Count > 0;
        });
    }

    /// <summary>The folders of this PC open in the workspace's file browsers — what a Windows person is likely to want to name.</summary>
    private IReadOnlyList<string> OpenWindowsFolders()
        => [.. _shell.GetOpenTabs()
                     .Where(page => page.PageKind == "FileSystem" && page.PageParams?.GetValueOrDefault("path") is { Length: > 0 })
                     .Select(page => page.PageParams!["path"])
                     .Where(path => Path.IsPathFullyQualified(path) && !_session.Route.Files.IsOnLocation(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Puts the suggestions away, and stops asking for more.</summary>
    private void HideCompletions()
    {
        _completionDelay?.Stop();
        _completing?.Cancel();
        CompletionVisible  = false;
        SelectedCompletion = null;
        Completions.Clear();
    }

    /// <summary>A key while the suggestions are up: Up and Down choose, Tab takes, Esc puts them away. Whether it was theirs.</summary>
    private bool HandleCompletionKey(string sequence)
    {
        if (!CompletionVisible) return false;
        switch (sequence)
        {
            case "\x1b[A" or "\x1bOA":
                StepCompletion(-1);
                return true;
            case "\x1b[B" or "\x1bOB":
                StepCompletion(+1);
                return true;
            case "\t":
                AcceptCompletion(SelectedCompletion);
                return true;
            case "\x1b":
                HideCompletions();
                return true;
            default:
                return false;
        }
    }

    private void StepCompletion(int by)
    {
        if (Completions.Count == 0) return;
        var at = SelectedCompletion is { } selected ? Completions.IndexOf(selected) : -1;
        SelectedCompletion = Completions[(at + by + Completions.Count) % Completions.Count];
    }

    /// <summary>Puts a suggestion in, as if typed: the rest of the word — or, where it does not continue the word, the word replaced — and a
    /// space after a whole word; a line from history replaces the line.</summary>
    [RelayCommand]
    private void AcceptCompletion(ShellCompletion? suggestion)
    {
        if (suggestion is null || _typed is not { } typed) return;
        HideCompletions();

        if (suggestion.ReplacesLine)
        {
            _session.Send(_session.Dialect.ClearInputLine);
            _session.Send(suggestion.Text);
            return;
        }

        var word = ShellCompletions.CurrentWord(typed.Text[..typed.Caret]);
        var put  = suggestion.Text.StartsWith(word, StringComparison.Ordinal)
            ? suggestion.Text[word.Length..]
            : new string('\x7f', word.Length) + suggestion.Text;
        _session.Send(suggestion.EndsWord ? put + " " : put);
    }

    [RelayCommand]
    private void DismissCompletions() => HideCompletions();
}
