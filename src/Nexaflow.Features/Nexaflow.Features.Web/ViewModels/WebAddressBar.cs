using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Web.Model;
using Nexaflow.Interaction;

namespace Nexaflow.Features.Web.ViewModels;

/// <summary>
/// The Web tab's address bar. While nothing is typed in it, it shows the page's address. Typed in, it offers what it will do under
/// it: first where Enter takes the text — the address it reads as, or a search for it (<see cref="WebAddresses.FromAddressBar"/>) —
/// then the pages from the workspace's history it matches (<see cref="WebHistory"/>). Up and Down choose among them, Enter goes to
/// the one chosen, Escape puts the page's address back; a page offered can be taken out of the history, or the history cleared.
/// </summary>
public partial class WebAddressBar : ObservableObject
{
    /// <summary>The most pages from the history offered under what was typed.</summary>
    public const int MostOffered = 8;

    private readonly WebConfig _config;
    private readonly WebHistory? _history;
    private readonly Action<Uri> _go;
    private string _address = string.Empty;
    private bool _showing;
    private int _asked;

    /// <summary>What is in the bar: the page's address, or what is being typed over it.</summary>
    [ObservableProperty] private string _text = string.Empty;

    /// <summary>True while the bar is being typed in: the page's address no longer overwrites it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffering))]
    private bool _isEditing;

    /// <summary>The suggestion Enter goes to: the first, until Up or Down chooses another.</summary>
    [ObservableProperty] private WebSuggestion? _selected;

    /// <summary>Whether any page from the history is offered — and so whether clearing the history is.</summary>
    [ObservableProperty] private bool _offersVisited;

    /// <param name="config">The workspace's Web settings: where words are searched for.</param>
    /// <param name="history">The workspace's history, which pages are offered from; none, and only the text's own destination is.</param>
    /// <param name="go">Takes the tab to an address.</param>
    public WebAddressBar(WebConfig config, WebHistory? history, Action<Uri> go)
    {
        _config  = config;
        _history = history;
        _go      = go;
        Suggestions.CollectionChanged += (_, _) =>
        {
            OffersVisited = Suggestions.Any(suggestion => suggestion.IsVisited);
            OnPropertyChanged(nameof(IsOffering));
        };
    }

    /// <summary>What is offered under the bar, in order — replaced whole as the text changes, so the list never stands empty between
    /// one keystroke's offer and the next, which would close the popup under the bar and open it again.</summary>
    public RangeObservableCollection<WebSuggestion> Suggestions { get; } = [];

    /// <summary>Whether the suggestions are shown: while typing, with anything to offer.</summary>
    public bool IsOffering => IsEditing && Suggestions.Count > 0;

    /// <summary>The page is now at <paramref name="address"/>: shown in the bar, unless it is being typed in.</summary>
    public void Show(string address)
    {
        _address = address;
        if (!IsEditing) ShowText(address);
    }

    /// <summary>Typing begins: from here the suggestions follow the text.</summary>
    public void BeginEditing() => IsEditing = true;

    /// <summary>Typing ends without going anywhere: the page's address is back, and nothing is offered.</summary>
    [RelayCommand]
    public void Cancel()
    {
        IsEditing = false;
        Offer([]);
        ShowText(_address);
    }

    /// <summary>Goes where Enter takes the bar: the suggestion chosen, or where the text reads as. Nothing when nothing is typed.</summary>
    [RelayCommand]
    public void Commit()
    {
        if ((Selected?.Address ?? WebAddresses.FromAddressBar(Text, _config)?.Address) is not { } address) return;
        Take(address);
    }

    /// <summary>Goes where <paramref name="typed"/> reads as — an address, or a search for it — as typing it in the bar and pressing Enter
    /// does. False when it reads as nothing.</summary>
    public bool Go(string typed)
    {
        if (WebAddresses.FromAddressBar(typed, _config)?.Address is not { } address) return false;
        Take(address);
        return true;
    }

    private void Take(Uri address)
    {
        IsEditing = false;
        Offer([]);
        ShowText(address.ToString());
        _go(address);
    }

    /// <summary>Chooses the suggestion <paramref name="step"/> rows down — up when negative — stopping at the first and the last.</summary>
    public void MoveSelection(int step)
    {
        if (Suggestions.Count == 0) return;
        var at = Selected is { } chosen ? Suggestions.IndexOf(chosen) : -1;
        Selected = Suggestions[Math.Clamp(at + step, 0, Suggestions.Count - 1)];
    }

    /// <summary>Takes the page <paramref name="suggestion"/> offers out of the history, and from what is offered.</summary>
    [RelayCommand]
    public void RemoveSuggestion(WebSuggestion? suggestion)
    {
        if (suggestion is not { IsVisited: true } || _history is null) return;

        _ = _history.ForgetAsync(suggestion.Address);
        var at = Suggestions.IndexOf(suggestion);
        Suggestions.Remove(suggestion);
        if (ReferenceEquals(Selected, suggestion) || Selected is null)
            Selected = Suggestions.Count == 0 ? null : Suggestions[Math.Clamp(at, 0, Suggestions.Count - 1)];
    }

    /// <summary>Empties the workspace's history, and takes its pages from what is offered.</summary>
    [RelayCommand]
    public async Task ClearHistoryAsync()
    {
        if (_history is null) return;
        await _history.ClearAsync();
        Offer([.. Suggestions.Where(suggestion => !suggestion.IsVisited)]);
    }

    partial void OnTextChanged(string value)
    {
        if (_showing || !IsEditing) return;
        _ = OfferAsync(value);
    }

    /// <summary>
    /// Offers what <paramref name="typed"/> leads to: its own destination at once, then — once the history answers, and only if
    /// nothing has been typed since — the pages it matches, less the one the destination already is.
    /// </summary>
    private async Task OfferAsync(string typed)
    {
        var asked = ++_asked;
        if (WebAddresses.FromAddressBar(typed, _config) is not { } destination)
        {
            Offer([]);
            return;
        }

        var lead = WebSuggestion.For(typed, destination);
        Offer([lead]);
        if (_history is null) return;

        var pages = await _history.SuggestAsync(typed, MostOffered);
        if (asked != _asked || !IsEditing) return;

        Offer([lead, .. pages.Where(page => page.Address != destination.Address).Select(WebSuggestion.FromHistory)]);
    }

    private void Offer(IReadOnlyList<WebSuggestion> suggestions)
    {
        Suggestions.ReplaceAll(suggestions);
        Selected = Suggestions.FirstOrDefault();
    }

    /// <summary>Puts <paramref name="text"/> in the bar without it being taken as typed.</summary>
    private void ShowText(string text)
    {
        _showing = true;
        try { Text = text; }
        finally { _showing = false; }
    }
}
