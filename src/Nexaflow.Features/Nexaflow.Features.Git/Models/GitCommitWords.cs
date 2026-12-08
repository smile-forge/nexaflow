using Nexaflow.Features.Git.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.Git.Models;

/// <summary>
/// How the tip commit reads on the Git bar: its short hash, its subject and how long ago it was made, in the coarse units a
/// glance wants — "just now", "3h ago", "2mo ago". The moment it is read against is given, so the wording does not depend on
/// when it is asked.
/// </summary>
public static class GitCommitWords
{
    /// <summary>The tip commit's line — hash, subject and age — or empty when the repository has no commit yet.</summary>
    public static string LastCommitLine(GitStatus status, DateTimeOffset now)
    {
        if (status.LastCommitHash is not { } hash) return string.Empty;

        var age     = status.LastCommitWhen is { } when ? Age(when, now) : null;
        var subject = status.LastCommitSubject?.Trim();
        return string.IsNullOrEmpty(subject)
            ? $"{hash}  {age}"
            : $"{hash}  {subject}  ·  {age}";
    }

    /// <summary>How long before <paramref name="now"/> a commit made at <paramref name="when"/> was, in its largest whole unit.</summary>
    public static string Age(DateTimeOffset when, DateTimeOffset now)
    {
        var d = now - when;
        if (d.TotalMinutes < 1)   return Str.Get("Git.Commit.JustNow");
        if (d.TotalMinutes < 60)  return Str.Format("Git.Commit.MinutesAgoFormat", (int)d.TotalMinutes);
        if (d.TotalHours   < 24)  return Str.Format("Git.Commit.HoursAgoFormat", (int)d.TotalHours);
        if (d.TotalDays    < 30)  return Str.Format("Git.Commit.DaysAgoFormat", (int)d.TotalDays);
        if (d.TotalDays    < 365) return Str.Format("Git.Commit.MonthsAgoFormat", (int)(d.TotalDays / 30));
        return Str.Format("Git.Commit.YearsAgoFormat", (int)(d.TotalDays / 365));
    }
}
