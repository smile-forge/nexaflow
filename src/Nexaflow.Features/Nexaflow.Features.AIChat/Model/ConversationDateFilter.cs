using Nexaflow.Features.Common;

namespace Nexaflow.Features.AIChat.Model;

/// <summary>
/// The date ranges the conversation browser lists by, each named by an invariant id whatever language the labels are in, and judged on a
/// conversation's last activity rather than when it began — so one started weeks ago and spoken to today is still in view, by the same
/// rule the retention purge keeps it by (<see cref="ConversationPurgeTask.LastActivity"/>).
/// </summary>
public static class ConversationDateFilter
{
    public const string Today     = "Today";
    public const string Last7Days = "Last 7 days";
    public const string ThisMonth = "This month";
    public const string ThisYear  = "This year";

    /// <summary>Every range, narrowest first.</summary>
    public static IReadOnlyList<string> All { get; } = [Today, Last7Days, ThisMonth, ThisYear];

    /// <summary>The earliest last activity range <paramref name="id"/> keeps, as of <paramref name="now"/>; an unknown id is the last 7 days.</summary>
    public static DateTime Cutoff(string id, DateTime now) => id switch
    {
        Today     => now.Date,
        ThisMonth => new DateTime(now.Year, now.Month, 1),
        ThisYear  => new DateTime(now.Year, 1, 1),
        _         => now.AddDays(-7),
    };

    /// <summary>Whether <paramref name="record"/> was last active within range <paramref name="id"/>, as of <paramref name="now"/>.</summary>
    public static bool Keeps(string id, ConversationRecord record, DateTime now)
        => ConversationPurgeTask.LastActivity(record) >= Cutoff(id, now);
}
