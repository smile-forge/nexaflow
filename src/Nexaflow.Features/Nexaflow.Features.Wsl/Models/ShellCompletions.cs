using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;

namespace Nexaflow.Features.Wsl.Models;

/// <summary>What a suggestion is, which says how it is shown and what it replaces.</summary>
public enum CompletionKind
{
    /// <summary>A whole command line run here before: it replaces the line.</summary>
    History,

    /// <summary>A program, builtin or alias the shell runs by name.</summary>
    Command,

    /// <summary>A folder of the distro.</summary>
    Folder,

    /// <summary>A file of the distro.</summary>
    File,

    /// <summary>What the command's own completion offers: an option, a subcommand, a branch, a package.</summary>
    Argument,

    /// <summary>A folder of this PC open in another tab, by the path the distro reaches it at (<c>/mnt/c/…</c>).</summary>
    WindowsFolder,
}

/// <summary>One suggestion for what is being typed.</summary>
/// <param name="Text">What it puts in: the whole line for history, the word otherwise.</param>
/// <param name="Kind">What it is.</param>
public sealed record ShellCompletion(string Text, CompletionKind Kind)
{
    /// <summary>What it is, at a glance.</summary>
    public string Glyph => Kind switch
    {
        CompletionKind.History       => "↺",
        CompletionKind.Command       => "❯",
        CompletionKind.Folder        => "📁",
        CompletionKind.File          => "📄",
        CompletionKind.WindowsFolder => "🪟",
        _                            => "•",
    };

    /// <summary>Whether it replaces the whole line rather than the word being typed.</summary>
    public bool ReplacesLine => Kind == CompletionKind.History;

    /// <summary>Whether accepting it ends the word — a folder is gone into rather than ended.</summary>
    public bool EndsWord => Kind is not (CompletionKind.Folder or CompletionKind.History) && !Text.EndsWith('/');
}

/// <summary>
/// Suggestions for a line being typed at a distro's prompt: the lines run here before that it begins, the folders of this PC open in other
/// tabs as the distro reaches them, and what the distro's own bash completion offers for the word at the cursor — programs for the first
/// word; for the rest, whatever the command's completion knows (options, subcommands, git branches, packages) or else the files there. The
/// completion runs in the distro, in the shell's folder, with no terminal.
/// </summary>
public sealed class ShellCompletions
{
    /// <summary>The most suggestions offered at once.</summary>
    public const int MostShown = 40;

    /// <summary>
    /// The suggestions for <paramref name="typed"/>, most likely first. <paramref name="history"/> is most recent first; <paramref name="openFolders"/>
    /// are folders of this PC open in other tabs. Null when the distro could not be asked — what was suggested stands.
    /// </summary>
    public async Task<IReadOnlyList<ShellCompletion>?> ForAsync(TerminalTypedLine typed, IProgramHost host, string folder,
                                                                IReadOnlyList<string> history, IReadOnlyList<string> openFolders,
                                                                CancellationToken ct)
    {
        var head = typed.Text[..typed.Caret];
        var word = CurrentWord(head);
        var suggested = new List<ShellCompletion>();

        foreach (var line in history)
            if (line.Length > head.Length && line.StartsWith(head, StringComparison.Ordinal))
                suggested.Add(new ShellCompletion(line, CompletionKind.History));

        ProgramExit asked;
        try
        {
            asked = await host.RunProgramAsync(
                new ProgramRun("bash", ["--noprofile", "--norc", "-c", Script.ReplaceLineEndings("\n"), "nexaflow-complete", head, .. openFolders],
                               folder), null, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception unasked) when (unasked is LocationException or ArgumentException)
        {
            return suggested.Count > 0 ? suggested : null;
        }

        foreach (var offered in asked.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (Parse(offered, word) is { } suggestion && suggestion.Text != word && suggested.All(s => s.Text != suggestion.Text))
                suggested.Add(suggestion);
        return suggested.Take(MostShown).ToList();
    }

    /// <summary>The word the cursor ends: from after the last space before it.</summary>
    public static string CurrentWord(string head) => head[(head.LastIndexOf(' ') + 1)..];



    /// <summary>One line the completion script printed: its kind, a tab, the suggestion. A folder of this PC is offered only where it
    /// continues the word, and written as the shell reads it, quoted where it must be.</summary>
    private static ShellCompletion? Parse(string line, string word)
    {
        var tab = line.IndexOf('\t');
        if (tab != 1 || line.Length <= 2) return null;
        var text = line[2..].TrimEnd('\r');
        switch (line[0])
        {
            case 'c': return new ShellCompletion(text, CompletionKind.Command);
            case 'd': return new ShellCompletion(text, CompletionKind.Folder);
            case 'f': return new ShellCompletion(text, CompletionKind.File);
            case 'w':
                var unquoted = word.Trim('\'', '"');
                return text.StartsWith(unquoted, StringComparison.Ordinal)
                    ? new ShellCompletion(text.AsSpan().ContainsAny(" '\"$`\\!&;|<>()*?[]#~") ? PosixShellDialect.Quote(text) : text,
                                          CompletionKind.WindowsFolder)
                    : null;
            default: return new ShellCompletion(text, CompletionKind.Argument);
        }
    }

    /// <summary>
    /// Asks bash what completes the line it is given ($1, up to the cursor), as bash itself would at a prompt: programs, builtins and
    /// aliases for the first word; for the rest, the folders of this PC it is given after the line ($2…, as wslpath names them where the
    /// distro mounts this PC's drives), then the command's own completion function where bash-completion has one, or else the files. Each
    /// suggestion printed as its kind (c, d, f, a, or w for a folder of this PC), a tab, and the suggestion — a folder ending in /.
    /// </summary>
    internal const string Script = """
        head=$1; shift
        [ -r /usr/share/bash-completion/bash_completion ] && . /usr/share/bash-completion/bash_completion >/dev/null 2>&1
        read -ra words <<< "$head"
        case $head in ''|*[[:space:]]) words+=("");; esac
        cword=$(( ${#words[@]} - 1 ))
        cur=${words[cword]}
        if (( cword > 0 )); then
          for p in "$@"; do u=$(wslpath -u "$p" 2>/dev/null) && printf 'w\t%s/\n' "${u%/}"; done
        fi
        if (( cword == 0 )); then
          compgen -A function -abck -- "$cur" 2>/dev/null | sort -u | head -n 60 | sed 's/^/c\t/'
          exit 0
        fi
        cmd=${words[0]}
        spec=$(complete -p -- "$cmd" 2>/dev/null)
        if [ -z "$spec" ] && declare -F _completion_loader >/dev/null; then
          _completion_loader "$cmd" >/dev/null 2>&1
          spec=$(complete -p -- "$cmd" 2>/dev/null)
        fi
        COMP_WORDS=("${words[@]}"); COMP_CWORD=$cword; COMP_LINE=$head; COMP_POINT=${#head}; COMPREPLY=()
        if [[ $spec =~ -F[[:space:]]+([^[:space:]]+) ]]; then
          "${BASH_REMATCH[1]}" "$cmd" "$cur" "${words[cword-1]}" >/dev/null 2>&1
          for r in "${COMPREPLY[@]}"; do
            r=${r%% }
            if [ -d "$r" ]; then printf 'd\t%s/\n' "${r%/}"; else printf 'a\t%s\n' "$r"; fi
          done | sort -u | head -n 60
        else
          compgen -f -- "$cur" 2>/dev/null | head -n 60 | while IFS= read -r r; do
            if [ -d "$r" ]; then printf 'd\t%s/\n' "$r"; else printf 'f\t%s\n' "$r"; fi
          done
        fi
        """;
}
