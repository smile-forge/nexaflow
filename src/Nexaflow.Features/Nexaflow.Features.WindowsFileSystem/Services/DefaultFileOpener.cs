using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.IO.Common;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// Resolves and executes the default "open" action for a file — the logic behind
/// double-clicking a file in the file list, extracted so it can be reused outside the
/// <see cref="FileSystemViewModel"/> (e.g. the cross-feature <see cref="FileSystemObjectHandler"/>).
///
/// Applies the rule: FileExtension &gt; MagicNumber &gt; PerceivedType &gt; ContentType, and at the
/// same specificity level an internal action beats a shell "open" verb. Holds no UI state —
/// <see cref="FileMapManager"/> and <see cref="ShellTypeResolver"/> are process singletons.
/// </summary>
public sealed class DefaultFileOpener
{
    private readonly FileActionManager _actions;
    private readonly IVirtualFileSystem _files;
    private readonly ShellPath _paths;

    public DefaultFileOpener(FileSystemFeatureRegistry registry)
    {
        _actions = new FileActionManager(registry);
        _files   = registry.Vfs;
        _paths   = new ShellPath(_files);
    }

    /// <summary>The bundled experiences whose formats browse <b>in place</b> as a folder: real archives
    /// (<c>/archive</c>) and virtual-disk images (<c>/disk</c>, and its descendants like
    /// <c>/disk/mountable</c>) — see default-filemap.json.</summary>
    private static readonly string[] BrowseInPlaceExperiences = ["/archive", "/disk"];

    /// <summary>
    /// Whether a browsable container should open <b>in place</b> (browse its contents as a folder) rather
    /// than in its own viewer, by default. True only when a browse-in-place experience is the container's
    /// <i>extension-level</i> experience — a real archive (<c>.zip</c>, <c>.tar.gz</c>, <c>.7z</c>) or a disk
    /// image (<c>.vhd</c>, <c>.iso</c>, …). A format mapped to <c>/archive</c> only by
    /// <see cref="FileActions.CriteriaType.OptionalExtension"/> (<c>.docx</c>, <c>.odt</c>, <c>.epub</c>) — or
    /// not mapped there at all (<c>.eml</c>) — keeps its own viewer, so <see cref="GetMatchSpecificity"/>
    /// scores it below the extension level (4) and this is false. A disk's secondary actions ("As Disk",
    /// "Mount") stay on the action strip / context menu, exactly as "As Archive" does for an archive.
    /// Works for any path — in an archive, on a location — because only its name is matched.
    /// </summary>
    public static bool ExpandsInPlace(string path)
    {
        // Extension level and above only, so the file's bytes are never asked for.
        var file = FileSubject.ByName(path);
        return BrowseInPlaceExperiences.Any(exp =>
            FileMapManager.Instance.GetMatchSpecificity(file, exp) >= 4);
    }

    /// <summary>
    /// Opens <paramref name="filePath"/> as <see cref="ChooseAsync"/> says a double-click does. Returns true when the caller should
    /// refresh its view (the chosen internal action changed the file system). Must be called on the STA UI thread
    /// (<see cref="FileActionManager.SnapshotCanPerform"/> touches the OLE clipboard).
    /// </summary>
    public async Task<bool> OpenAsync(string filePath)
    {
        if (await ChooseAsync(filePath) is not { } chosen) return false;
        if (await PerformAsync(chosen, filePath) is { } refresh) return refresh;

        // The user's own default named a Windows verb Windows would not run: the file opens as it would with none set.
        return chosen.IsOverride
               && await ChooseAsync(filePath, honourOverride: false) is { } automatic
               && await PerformAsync(automatic, filePath) is true;
    }

    /// <summary>
    /// What a double-click on <paramref name="filePath"/> does — the one answer the double-click and the action strip's marking of
    /// it share. The user's own default (Options → Default Actions) first, where it still applies — a viewer or an app that is
    /// gone does not; then the most specific internal action, which beats Windows' "open" verb at the same specificity; then that
    /// verb; and a type nothing claims and Windows cannot open is looked at, as text or as bytes by what it holds. Null where none
    /// of them takes it. Called on the UI thread, as <see cref="OpenAsync"/> is.
    /// </summary>
    public async Task<DefaultOpening?> ChooseAsync(string filePath, bool honourOverride = true)
    {
        var entry      = new FilePaneItem { Name = Path.GetFileName(filePath), Path = filePath, IsFolder = false };
        var file       = FileSubject.Of(_actions.Vfs, filePath);
        var ext        = Path.GetExtension(filePath);
        await _actions.PrepareAsync([entry], folders: false);
        var canPerform = _actions.SnapshotCanPerform();

        var (internalActions, shellOpenVerb) = await Task.Run(() =>
        {
            // What every file takes — copy, zip, properties — is a command on the file, never a way to open it.
            var actions  = _actions.FilterActions([entry], canPerform.File)
                .Where(action => action.ExperienceId != FileMapManager.EveryFileExperience)
                .ToList();
            var typeInfo = ShellTypeResolver.Resolve(ext);
            var openVerb = typeInfo?.Verbs.FirstOrDefault(v =>
                string.Equals(v.Verb, "open", System.StringComparison.OrdinalIgnoreCase));
            return (actions, openVerb);
        });

        if (honourOverride && DefaultActionRegistry.Instance.Resolve(filePath) is { } preferred && OverrideOf(preferred, internalActions) is { } chosen)
            return chosen;

        var (bestInternal, bestInternalSpec) = MostSpecific(file, internalActions);

        // Shell "open" verb is Extension-level (4); encode priority as spec*2 + (internal?1:0)
        // so that internal wins over shell at the same specificity level.
        int internalPriority = bestInternal  is not null ? bestInternalSpec * 2 + 1 : -1;
        int shellPriority    = shellOpenVerb is not null ? 4 * 2 + 0               : -1;

        if (internalPriority >= shellPriority && bestInternal is not null) return new DefaultOpening.ByAction(bestInternal);
        if (shellOpenVerb is not null) return new DefaultOpening.ByWindowsVerb(shellOpenVerb.Verb);
        return await ViewerForContentAsync(filePath) is { } viewer ? new DefaultOpening.ByAction(viewer) : null;
    }

    /// <summary>
    /// Whether a double-click on <paramref name="path"/> browses into it rather than opening it: a real archive, or a container inside
    /// one that the file map browses in place. A document that merely is a container (.docx, .eml) opens.
    /// </summary>
    public static async ValueTask<bool> BrowsesIntoAsync(IVirtualFileSystem vfs, string path, System.Threading.CancellationToken ct = default)
    {
        var expandable = await vfs.IsContainerAsync(path, ct) || (vfs.IsContainerName(Path.GetFileName(path)) && await vfs.ExistsAsync(path, ct));
        return expandable && ExpandsInPlace(path);
    }

    /// <summary>The user's own default as a choice, or null where what it names is gone.</summary>
    private DefaultOpening? OverrideOf(DefaultActionOverride preferred, IReadOnlyList<IFileAction> internalActions) => preferred.Kind switch
    {
        DefaultActionKind.InternalViewer => ViewerNamedBy(preferred, internalActions) is { } action
            ? new DefaultOpening.ByAction(action) { IsOverride = true }
            : null,
        DefaultActionKind.ExternalApp => ExternalAppRegistry.Instance.FindById(preferred.TargetId) is { } app
            ? new DefaultOpening.ByExternalApp(app) { IsOverride = true }
            : null,
        DefaultActionKind.WindowsVerb => new DefaultOpening.ByWindowsVerb(preferred.TargetId) { IsOverride = true },
        _ => null,
    };

    /// <summary>
    /// The viewer an override names: the action of that experience among those the file takes — or, where it names text or bytes, which the
    /// Default Actions editor offers for every type (<see cref="DefaultActionResolver.CandidatesFor"/>), that experience's viewer whether or
    /// not anything claims the file's type.
    /// </summary>
    private IFileAction? ViewerNamedBy(DefaultActionOverride preferred, IEnumerable<IFileAction> applicable) =>
        applicable.FirstOrDefault(action => string.Equals(action.ExperienceId, preferred.TargetId, System.StringComparison.OrdinalIgnoreCase))
        ?? (string.Equals(preferred.TargetId, TextExperience, System.StringComparison.OrdinalIgnoreCase)
            || string.Equals(preferred.TargetId, BytesExperience, System.StringComparison.OrdinalIgnoreCase)
                ? _actions.ViewerOf(preferred.TargetId)
                : null);

    /// <summary>
    /// Does to <paramref name="filePath"/> what <paramref name="chosen"/> says: whether the view should be read again, or null where
    /// Windows would not run the verb.
    /// </summary>
    private async Task<bool?> PerformAsync(DefaultOpening chosen, string filePath)
    {
        switch (chosen)
        {
            case DefaultOpening.ByAction { Action: var action }:
                // Deliberately unguarded: this class holds no shell handle, so it cannot report anything. The caller (the file
                // pane's opening of a row) catches and names the file — a throw must not be allowed to reach the dispatcher.
                await action.PerformActionAsync(filePath);
                return action.RequiresRefresh;

            case DefaultOpening.ByExternalApp { App: var app }:
                await new CustomAction(app, _files).PerformActionAsync(filePath);
                return false;

            case DefaultOpening.ByWindowsVerb { Verb: var verb }:
                try
                {
                    Process.Start(new ProcessStartInfo(await _paths.RealizeAsync(filePath)) { Verb = verb, UseShellExecute = true });
                    return false;
                }
                catch { return null; }

            default:
                return false;
        }
    }

    /// <summary>
    /// Shows <paramref name="filePath"/> in the viewer for its type: the user's default where that is a viewer, else
    /// the most specific viewer that takes it. Never the shell's verb nor an external app — this is looking, and what is
    /// looked at may be a script out of a web page (<see cref="FileViewRequest"/>). A type nothing is mapped to — a
    /// script, whose only action is to run it — is shown as text or as bytes, whichever it is. False where no viewer
    /// takes it.
    /// </summary>
    public async Task<bool> OpenInViewerAsync(string filePath)
    {
        if (await ViewerForAsync(filePath) is not { } chosen) return false;

        await chosen.PerformActionAsync(filePath);
        return true;
    }

    /// <summary>
    /// The page <paramref name="filePath"/> is shown in: the one <see cref="OpenInViewerAsync"/> opens a tab with, for the
    /// assistant to make without a tab. Null where no viewer takes it. Called on the UI thread, as that is.
    /// </summary>
    public async Task<PageOpening?> ViewerPageForAsync(string filePath)
        => (await ViewerForAsync(filePath))?.ViewerPageFor(filePath);

    /// <summary>The viewer <see cref="OpenInViewerAsync"/> shows <paramref name="filePath"/> in, or null where none takes it.</summary>
    private async Task<IFileAction?> ViewerForAsync(string filePath)
    {
        var entry      = new FilePaneItem { Name = Path.GetFileName(filePath), Path = filePath, IsFolder = false };
        var file       = FileSubject.Of(_actions.Vfs, filePath);
        await _actions.PrepareAsync([entry], folders: false);
        var canPerform = _actions.SnapshotCanPerform();

        var viewers = await Task.Run(() =>
            _actions.FilterActions([entry], canPerform.File).Where(action => action.OpensViewer).ToList());

        var chosen = DefaultActionRegistry.Instance.Resolve(filePath) is { Kind: DefaultActionKind.InternalViewer } preferred
            ? ViewerNamedBy(preferred, viewers)
            : null;
        return chosen ?? MostSpecific(file, viewers).Action ?? await ViewerForContentAsync(filePath);
    }

    /// <summary>The file map's two roots every file is one of, for a file whose type is mapped to nothing.</summary>
    internal const string TextExperience = "/text", BytesExperience = "/binary";

    /// <summary>The viewer of text or of bytes, by what the file's start holds.</summary>
    private async Task<IFileAction?> ViewerForContentAsync(string filePath)
    {
        var head = new byte[EncodingDetector.TextSniffBytes];
        int read;
        await using (var stream = await _actions.Vfs.OpenReadAsync(filePath, ReadIntent.Sequential))
            read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false);

        var experience = EncodingDetector.HoldsText(head[..read]) ? TextExperience : BytesExperience;
        return _actions.ViewerOf(experience);
    }

    /// <summary>
    /// The highest match-specificity, ties broken by the deeper experience so the specific viewer wins over a broader
    /// ancestor (e.g. "As Code"/"As Markdown" at "/text/…" beat "As Text" at "/text", which the file also matches at
    /// extension level via ancestor propagation).
    /// </summary>
    private static (IFileAction? Action, int Specificity) MostSpecific(FileSubject file, IEnumerable<IFileAction> actions)
    {
        IFileAction? best = null;
        int bestSpec = -1, bestDepth = -1;
        foreach (var action in actions)
        {
            int spec  = FileMapManager.Instance.GetMatchSpecificity(file, action.ExperienceId);
            int depth = ExperienceDepth(action.ExperienceId);
            if (spec > bestSpec || (spec == bestSpec && depth > bestDepth))
                (best, bestSpec, bestDepth) = (action, spec, depth);
        }
        return (best, bestSpec);
    }

    /// <summary>Number of path segments in a hierarchical experience id ("/text/code" → 2, "/text" → 1,
    /// "/" → 0) — the tie-breaker that lets a specific viewer win over a broader ancestor.</summary>
    private static int ExperienceDepth(string experienceId) =>
        experienceId.Trim('/').Split('/', System.StringSplitOptions.RemoveEmptyEntries).Length;
}

/// <summary>
/// What a double-click on a file does (<see cref="DefaultFileOpener.ChooseAsync"/>): run one of the actions, launch one of the
/// user's external apps, or hand the file to Windows with one of its verbs.
/// </summary>
public abstract record DefaultOpening
{
    private DefaultOpening() { }

    /// <summary>The user's own default (Options → Default Actions) chose it, rather than Nexaflow's automatic choice.</summary>
    public bool IsOverride { get; init; }

    /// <summary>An action of the app's own — a viewer, most often.</summary>
    public sealed record ByAction(IFileAction Action) : DefaultOpening;

    /// <summary>One of the user's external apps.</summary>
    public sealed record ByExternalApp(ExternalAppDefinition App) : DefaultOpening;

    /// <summary>Windows, with one of the file type's verbs.</summary>
    public sealed record ByWindowsVerb(string Verb) : DefaultOpening;
}
