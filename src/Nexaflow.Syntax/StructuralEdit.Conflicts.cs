using System;
using System.Collections.Generic;
using System.Linq;

namespace Nexaflow.Syntax;

/// <summary>
/// Git's merge conflicts in a file's text: where each one is, and one resolved to our side, theirs, or both.
/// <para>
/// Resolved by hand, a conflict is a substitution whose find is the whole hunk, markers and all, and whose text is the
/// lines to keep, typed out again — where a line dropped, changed or re-indented on the way is a mistake nothing catches.
/// Resolving names the side instead: what is kept is the file's own lines exactly as they stand, endings included, so
/// nothing is retyped and nothing is placed.
/// </para>
/// </summary>
public static partial class StructuralEdit
{
    /// <summary>The side of a conflict to keep: ours (above <c>=======</c>), theirs (below it), or both, ours first.</summary>
    public enum ConflictSide { Ours, Theirs, Both }

    /// <summary>
    /// One conflict, by the zero-based lines of its markers: <see cref="Opener"/> (<c>&lt;&lt;&lt;&lt;&lt;&lt;&lt;</c>), the
    /// common ancestor's <see cref="Base"/> (<c>|||||||</c>, written only in diff3 style), <see cref="Divider"/>
    /// (<c>=======</c>) and <see cref="Closer"/> (<c>&gt;&gt;&gt;&gt;&gt;&gt;&gt;</c>).
    /// </summary>
    public sealed record Conflict(int Opener, int? Base, int Divider, int Closer, string OursLabel, string TheirsLabel)
    {
        /// <summary>The opener's line, counted from 1 as an editor counts.</summary>
        public int Line => Opener + 1;
    }

    /// <summary>Whether <paramref name="line"/> is one of git's conflict markers: seven of <c>&lt;</c>, <c>|</c>,
    /// <c>=</c> or <c>&gt;</c> at its start, then nothing — or, after any but <c>=</c>, a space and a label.</summary>
    public static bool IsConflictMarker(string line)
    {
        line = line.TrimEnd('\r');
        if (line.Length < 7 || line[0] is not ('<' or '|' or '=' or '>')) return false;
        for (var i = 1; i < 7; i++)
            if (line[i] != line[0]) return false;
        return line.Length == 7 || (line[7] == ' ' && line[0] != '=');
    }

    /// <summary>
    /// Every conflict in <paramref name="source"/>, in the order they stand. A marker outside a conflict is text — a
    /// Markdown heading is underlined with <c>=======</c> — but one out of place inside a conflict, a conflict opened
    /// inside another or one never closed leaves where it ends a guess, so <paramref name="error"/> says where and nothing
    /// is returned.
    /// </summary>
    public static IReadOnlyList<Conflict> ConflictsIn(string source, out string? error)
    {
        error = null;
        var lines = source.Split('\n');
        var found = new List<Conflict>();
        int? opener = null, ancestor = null, divider = null;

        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n].TrimEnd('\r');
            if (!IsConflictMarker(line)) continue;

            switch (line[0])
            {
                case '<' when opener is null:
                    (opener, ancestor, divider) = (n, null, null);
                    break;
                case '|' when opener is not null && ancestor is null && divider is null:
                    ancestor = n;
                    break;
                case '=' when opener is not null && divider is null:
                    divider = n;
                    break;
                case '>' when opener is not null && divider is not null:
                    found.Add(new Conflict(opener.Value, ancestor, divider.Value, n,
                                           Label(lines[opener.Value]), Label(line)));
                    opener = null;
                    break;
                default:
                    if (opener is null) continue;
                    error = $"line {n + 1} ({line}) is out of place in the conflict opened at line {opener + 1}, so where "
                          + "that conflict ends cannot be told.";
                    return [];
            }
        }

        if (opener is not null)
        {
            error = $"the conflict opened at line {opener + 1} is never closed with a >>>>>>> line.";
            return [];
        }
        return found;

        static string Label(string marker) => marker.TrimEnd('\r').Length > 8 ? marker.TrimEnd('\r')[8..] : "";
    }

    /// <summary>
    /// The text with a conflict resolved: <paramref name="number"/> (counted from 1), or every one when
    /// <paramref name="all"/>, replaced by the lines of the side taken. With neither, a file holding one conflict
    /// resolves it and a file holding several is refused, naming each — as a substitution matching more than once is.
    /// </summary>
    public static Result ResolveConflict(string source, ConflictSide take, int? number, bool all)
    {
        var conflicts = ConflictsIn(source, out var error);
        if (error is not null) return Result.Fail($"{error} Nothing was changed.");
        if (conflicts.Count == 0) return Result.Fail("there is no conflict in this file: it holds no <<<<<<< ... >>>>>>> markers.");
        if (number is not null && all) return Result.Fail("--hunk names one conflict and --all takes every one: give one of them.");
        if (number is { } asked && (asked < 1 || asked > conflicts.Count))
            return Result.Fail($"there is no conflict {asked}: this file holds {conflicts.Count} - {Listed(conflicts)}.");
        if (number is null && !all && conflicts.Count > 1)
            return Result.Fail($"this file holds {conflicts.Count} conflicts - {Listed(conflicts)}. Name one with --hunk <n>, "
                             + "or take the same side of every one with --all.");

        IReadOnlyList<Conflict> chosen = number is { } one ? [conflicts[one - 1]] : conflicts;
        var lines = source.Split('\n');
        var kept  = new List<string>(lines.Length);
        var next  = 0;
        foreach (var c in chosen)
        {
            kept.AddRange(lines[next..c.Opener]);
            if (take is ConflictSide.Ours or ConflictSide.Both) kept.AddRange(lines[(c.Opener + 1)..(c.Base ?? c.Divider)]);
            if (take is ConflictSide.Theirs or ConflictSide.Both) kept.AddRange(lines[(c.Divider + 1)..c.Closer]);
            next = c.Closer + 1;
        }
        kept.AddRange(lines[next..]);

        // A closer on the last line had no line break after it, so neither does what replaces it.
        var text = string.Join('\n', kept);
        if (!source.EndsWith('\n') && text.EndsWith('\r')) text = text[..^1];

        var notes = new List<string>();
        if (ConflictsIn(text, out _) is { Count: > 0 } left)
            notes.Add($"{left.Count} conflict(s) left in the file - {Listed(left)}");

        var side = take switch { ConflictSide.Ours => "ours", ConflictSide.Theirs => "theirs", _ => "both sides" };
        var what = chosen.Count == 1 ? $"the conflict at line {chosen[0].Line}" : $"{chosen.Count} conflicts";
        return new Result(true, $"took {side} of {what}", text, HunkOf(source, text), notes, ChangeOf(source, text));
    }

    private static string Listed(IReadOnlyList<Conflict> conflicts) =>
        string.Join(", ", conflicts.Select((c, i) =>
            $"{i + 1} at line {c.Line}" + (c.OursLabel.Length + c.TheirsLabel.Length > 0 ? $" ({c.OursLabel} / {c.TheirsLabel})" : "")));
}
