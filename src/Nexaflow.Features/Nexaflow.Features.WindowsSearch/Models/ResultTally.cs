using Nexaflow.Search;
using Nexaflow.Features.Common.Search;

namespace Nexaflow.Features.WindowsSearch.Models;

/// <summary>
/// How a result set stands, row by row: proven, still to be checked, couldn't be checked, or probable.
/// <para>
/// Counted from the rows every time rather than kept as running totals. An increment double-counts the moment a row is swept
/// twice (which "check them" does by design), and a count that drifts from the list is worse than no count.
/// </para>
/// </summary>
public readonly record struct ResultTally(int Verified, int Pending, int Unreadable, int Uncertain)
{
    public static ResultTally Of(IEnumerable<SearchResultEntry> rows)
    {
        int verified = 0, pending = 0, unreadable = 0, uncertain = 0;
        foreach (var row in rows)
        {
            switch (row.State)
            {
                case SearchHitState.Verified:   verified++;   break;
                case SearchHitState.Candidate:  pending++;    break;
                case SearchHitState.Unreadable: unreadable++; break;
                case SearchHitState.Uncertain:  uncertain++;  break;
            }
        }
        return new ResultTally(verified, pending, unreadable, uncertain);
    }
}
