using Nexaflow.Features.Web.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Web.ViewModels;

/// <summary>What kind of place an address-bar suggestion goes to.</summary>
public enum WebSuggestionKind
{
    /// <summary>The address typed, as it reads.</summary>
    Address,

    /// <summary>A search for the words typed.</summary>
    Search,

    /// <summary>A page from the workspace's history.</summary>
    Visited,
}

/// <summary>One row under the address bar: what it shows — a heading over a line of detail — and where Enter, or a click, takes the tab.</summary>
public sealed record WebSuggestion(WebSuggestionKind Kind, string Heading, string Detail, Uri Address)
{
    public bool IsAddress => Kind == WebSuggestionKind.Address;
    public bool IsSearch  => Kind == WebSuggestionKind.Search;

    /// <summary>A page from the history, which can be taken out of it.</summary>
    public bool IsVisited => Kind == WebSuggestionKind.Visited;

    /// <summary>Where <paramref name="destination"/>, what <paramref name="typed"/> reads as, goes: the address, or the search.</summary>
    public static WebSuggestion For(string typed, AddressBarDestination destination)
        => destination.IsSearch
            ? new WebSuggestion(WebSuggestionKind.Search, typed.Trim(), Str.Get("Web.Address.Search"), destination.Address)
            : new WebSuggestion(WebSuggestionKind.Address, destination.Address.ToString(), Str.Get("Web.Address.Go"), destination.Address);

    /// <summary>A page visited: its title over its address, or its address alone when it had no title.</summary>
    public static WebSuggestion FromHistory(WebVisit page)
        => new(WebSuggestionKind.Visited, page.Title.Length > 0 ? page.Title : page.Address.ToString(), page.Address.ToString(), page.Address);
}
