namespace Nexaflow.Features.Logs.Model;

/// <summary>
/// A span of time a log's lines are kept within, as the reader writes one: a day and, optionally, the time on it — the start of the day where
/// a range starts without one, its last moment where a range ends without one.
/// </summary>
public static class LogTimeRange
{
    /// <summary>When a range starting on <paramref name="day"/> at <paramref name="time"/> starts — the day's start where the time says none; null with no day.</summary>
    public static DateTime? Start(DateTime? day, string time) =>
        day is not { } d ? null : TimeSpan.TryParse(time, out var at) ? d.Date.Add(at) : d.Date;

    /// <summary>When a range ending on <paramref name="day"/> at <paramref name="time"/> ends — the day's last moment where the time says none; null with no day.</summary>
    public static DateTime? End(DateTime? day, string time) =>
        day is not { } d ? null : TimeSpan.TryParse(time, out var at) ? d.Date.Add(at) : d.Date.AddDays(1).AddTicks(-1);

    /// <summary>Whether <paramref name="stamp"/> falls between <paramref name="start"/> and <paramref name="end"/>, either open where it is null.</summary>
    public static bool Holds(DateTime stamp, DateTime? start, DateTime? end) =>
        (start is null || stamp >= start) && (end is null || stamp <= end);
}
