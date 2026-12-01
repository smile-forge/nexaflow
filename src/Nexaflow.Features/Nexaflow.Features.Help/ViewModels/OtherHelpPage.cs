using Nexaflow.Features.Common.Help;

namespace Nexaflow.Features.Help;

/// <summary>Another help page the live search matched, as the list under the search box shows it: its title, how often, and where first.</summary>
internal sealed record OtherHelpPage(HelpSearchResult Found)
{
    public HelpTopic Topic => Found.Topic;

    public string Preview => Found.Preview;

    public string CountLabel => HelpMatchCount.Said(Found.MatchCount);
}

/// <summary>How many matches a help page has, said in the user's language.</summary>
internal static class HelpMatchCount
{
    public static string Said(int matches) => matches == 1
        ? Nexaflow.Localization.Str.Get("Help.OtherPages.Match")
        : Nexaflow.Localization.Str.Format("Help.OtherPages.Matches", matches);
}
