using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Web.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Web.ViewModels;

/// <summary>
/// Find on page, as a browser's Ctrl+F: what is typed is found as it is typed, every match highlighted in the page, Enter and the
/// arrows step through them, and the bar says which of how many is chosen. Closing it clears the highlights. The browser does the
/// finding (<see cref="ILiveWebPage.FindAsync"/>) and reports back what it found (<see cref="Report"/>).
/// </summary>
public sealed partial class WebFindBar(Func<ILiveWebPage?> live) : ObservableObject
{
    [ObservableProperty] private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count))]
    private string _text = string.Empty;

    [ObservableProperty] private bool _matchCase;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(PreviousCommand))]
    private int _matches;

    /// <summary>Which match is chosen, counted from 1; 0 for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count))]
    private int _active;

    /// <summary>Which of how many matches is chosen; that there are none; nothing before anything is typed.</summary>
    public string Count => Text.Length == 0 ? string.Empty
                         : Matches == 0     ? Str.Get("Web.Find.None")
                         : Str.Format("Web.Find.Count", Math.Max(Active, 1), Matches);

    private bool HasMatches => Matches > 0;

    private bool _quiet;

    /// <summary>Raised each time the browser reports what it found.</summary>
    public event Action? Reported;

    /// <summary>
    /// Opens the bar on <paramref name="text"/> as the person typing it would, and waits up to <paramref name="wait"/> for the browser to say
    /// how many matches it found. False when there is no browser to search, or it said nothing in time.
    /// </summary>
    public async Task<bool> FindAsync(string text, bool matchCase, TimeSpan wait)
    {
        IsOpen = true;
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Heard() => reported.TrySetResult();
        Reported += Heard;
        try
        {
            _quiet = true;
            try { Text = text; MatchCase = matchCase; }
            finally { _quiet = false; }

            if (live() is not { } page) return false;
            if (text.Length == 0)
            {
                page.StopFinding();
                Matches = Active = 0;
                return true;
            }
            await page.FindAsync(text, matchCase);
            return await HeardWithin(reported.Task, wait);
        }
        finally { Reported -= Heard; }
    }

    /// <summary>Chooses the next or the previous match, and waits as <see cref="FindAsync"/> does for the browser to say which. False
    /// when there is nothing to step through, or the browser said nothing in time.</summary>
    public async Task<bool> StepAsync(bool forward, TimeSpan wait)
    {
        if (!HasMatches || live() is not { } page) return false;
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Heard() => reported.TrySetResult();
        Reported += Heard;
        try
        {
            if (forward) page.FindNext();
            else page.FindPrevious();
            return await HeardWithin(reported.Task, wait);
        }
        finally { Reported -= Heard; }
    }

    private static async Task<bool> HeardWithin(Task reported, TimeSpan wait)
        => await Task.WhenAny(reported, Task.Delay(wait)) == reported;

    /// <summary>Opens the bar — or, open, leaves it as it is for the view to put the caret back in.</summary>
    [RelayCommand]
    private void Open() => IsOpen = true;

    [RelayCommand(CanExecute = nameof(HasMatches))]
    private void Next() => live()?.FindNext();

    [RelayCommand(CanExecute = nameof(HasMatches))]
    private void Previous() => live()?.FindPrevious();

    /// <summary>Closes the bar and takes the highlights off the page.</summary>
    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        live()?.StopFinding();
        Matches = Active = 0;
    }

    /// <summary>What the browser has found: how many matches, and which is chosen, counted from 1.</summary>
    public void Report(int matches, int active)
    {
        Matches = Math.Max(matches, 0);
        Active  = Math.Clamp(active, 0, Matches);
        Reported?.Invoke();
    }

    /// <summary>Another page is shown: what was found was the last page's.</summary>
    public void PageChanged() => Matches = Active = 0;

    partial void OnTextChanged(string value) => Search();

    partial void OnMatchCaseChanged(bool value) => Search();

    private void Search()
    {
        if (_quiet || live() is not { } page) return;
        if (Text.Length == 0)
        {
            page.StopFinding();
            Matches = Active = 0;
            return;
        }
        _ = page.FindAsync(Text, MatchCase);
    }
}
