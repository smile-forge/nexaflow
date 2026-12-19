namespace Nexaflow.Features.Common;

/// <summary>
/// One picture in a workspace's generation history: how it was made, where it was saved, whether it was kept, and a thumbnail
/// that stays after the picture moves or goes.
/// </summary>
/// <param name="Id">The entry's own id.</param>
/// <param name="Made">How the picture was made; when, in <see cref="MadeWith.Made"/>.</param>
/// <param name="Path">Where the picture was saved: a draft's path until it was kept somewhere else.</param>
/// <param name="Kept">Saved where it was asked for, laid on a canvas, or chosen from its batch; a variation let go is not.</param>
/// <param name="Pinned">Never dropped to make room for newer pictures.</param>
/// <param name="Thumbnail">The thumbnail's file; null where none could be made.</param>
public sealed record GenerationEntry(string Id, MadeWith Made, string Path, bool Kept, bool Pinned, string? Thumbnail);

/// <summary>Which of the history's entries to list; each part left null admits any.</summary>
/// <param name="Text">Words the prompt holds, ignoring case.</param>
/// <param name="Model">The model's name or id.</param>
/// <param name="Kind">What kind of making it was.</param>
/// <param name="Since">Made at or after this.</param>
/// <param name="Limit">At most this many, the newest.</param>
public sealed record GenerationQuery(string? Text = null, string? Model = null, MakingKind? Kind = null, DateTimeOffset? Since = null, int? Limit = null);

/// <summary>How far back the history is looked through, as its browser offers it and picture_history takes it: each named as a
/// past day, week, month or year.</summary>
public static class GenerationPeriods
{
    public static IReadOnlyList<(string Name, TimeSpan Back)> All { get; } =
    [
        ("Day", TimeSpan.FromDays(1)),
        ("Week", TimeSpan.FromDays(7)),
        ("Month", TimeSpan.FromDays(30)),
        ("Year", TimeSpan.FromDays(365)),
    ];
}

/// <summary>
/// A workspace's generation history: every picture its models made, newest first, with how it was made. It is the
/// workspace's own, like its conversations, and records nothing while the person has turned it off.
/// </summary>
public interface IGenerationHistory
{
    /// <summary>Pictures are being recorded as they are made.</summary>
    bool IsRecording { get; }

    /// <summary>The entries <paramref name="query"/> admits, newest first.</summary>
    IReadOnlyList<GenerationEntry> Query(GenerationQuery query);

    /// <summary>The entry for the picture at <paramref name="path"/>; null where none was made there.</summary>
    GenerationEntry? Find(string path);

    /// <summary>The picture at <paramref name="path"/> was kept — laid on a canvas, or chosen from its batch — and, where
    /// <paramref name="savedAt"/> says, saved there.</summary>
    void Kept(string path, string? savedAt = null);

    /// <summary>Pins the entry <paramref name="id"/>, or lets it go again with the oldest when room is needed.</summary>
    void Pin(string id, bool pinned);

    /// <summary>Takes the entry <paramref name="id"/> and its thumbnail out of the history; the picture itself stays.</summary>
    void Forget(string id);

    /// <summary>Takes every entry out of the history; the pictures themselves stay.</summary>
    void Clear();

    /// <summary>An entry was added, changed or taken out. Raised on whichever thread changed it.</summary>
    event Action? Changed;
}
