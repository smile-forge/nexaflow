using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Icons;

namespace Nexaflow.Features.Common
{
    /// <summary>
    /// A context action offered for one or more <b>files</b> in the file browser (open in a viewer,
    /// delete, run an external app, …). Matched to a file by its hierarchical <see cref="ExperienceId"/>
    /// via <c>FileMapManager</c> — unlike <see cref="IFolderAction"/>, which matches structurally. Viewer-
    /// opening actions live in the owning feature; system actions (copy/rename/…) live in Core. Discovered
    /// by <c>FileSystemFeatureRegistry</c> (NOT <c>FeatureManager</c>); see <see cref="ICacheable"/> for the
    /// per-<c>WorkContext</c> caching rule and <see cref="IFileCreateAction"/> for "new file" actions.
    /// </summary>
    public interface IFileAction
    {
        bool IsDestructive { get; }
        bool SupportsMultipleFiles { get; }
        /// <summary>The glyph the action's button wears — and, while <see cref="IconResource"/> is still being drawn or cannot
        /// be, the one it shows instead.</summary>
        IconRef Icon { get; }
        string DisplayName { get; }

        /// <summary>The button's UI Automation id. Invariant, unlike <see cref="DisplayName"/>, which is in the reader's
        /// language; an action built once per registered thing (a shell verb, an external app) names that thing.</summary>
        string AutomationId => GetType().Name;

        /// <summary>
        /// Hierarchical experience identifier, e.g. "/binary/installer" or "/image".
        /// FileMapManager uses this to match the action against file selection criteria.
        /// Child IDs automatically satisfy parent experiences (hierarchy propagates upward).
        /// Each implementation must also expose a
        /// <c>public static string? StaticExperienceId { get; }</c> so that
        /// <c>FeatureManager</c> can build the experience list via reflection
        /// without instantiation.
        /// </summary>
        string ExperienceId { get; }

        /// <summary>
        /// Human-readable description of the experience, shown in the File Type Actions
        /// Options panel when selecting which experience a mapping applies to.
        /// </summary>
        string ExperienceDescription { get; }

        bool RequiresRefresh { get; }

        bool CanPerformAction { get; }

        /// <summary>
        /// A picture in a Windows file's resources to draw instead of the <see cref="Icon"/> glyph — a registered verb's own
        /// program icon, say. Named, not loaded: the view draws it when it is shown, off the UI thread, and keeps the glyph
        /// until it arrives.
        /// </summary>
        ShellIconRef? IconResource => null;

        /// <summary>
        /// Optional tooltip shown on the action button, supplementing <see cref="DisplayName"/>.
        /// Defaults to <c>null</c> (tooltip falls back to DisplayName in the view).
        /// </summary>
        string? Tooltip => null;

        /// <summary>
        /// Whether this action may be pinned to the ribbon (and dragged there). Defaults to
        /// <c>true</c>; set <c>false</c> for synthetic/menu actions that can't be rehydrated
        /// from a ribbon button (e.g. the file browser's "New" button).
        /// </summary>
        bool IsRibbonPinnable => true;

        /// <summary>
        /// True when this action opens the file in an internal Nexaflow viewer tab (Text, Image,
        /// JSON, …) — as opposed to a utility action (delete/rename/properties) or an external
        /// launch (open-with, shell verb, custom app). The "Define New" wizard lists only
        /// viewer actions when mapping a file type to an internal viewer. Defaults to <c>false</c>.
        /// </summary>
        bool OpensViewer => false;

        /// <summary>
        /// The page this action shows <paramref name="filePath"/> in, the one its tab is opened with, for an action that
        /// <see cref="OpensViewer"/>; null for any other action, and for a file this one does not show. The assistant makes this
        /// page without a tab to use the viewer's own tools on a file in a folder the user has open, so it is the page a tab
        /// would show. Defaults to null.
        /// </summary>
        PageOpening? ViewerPageFor(string filePath) => null;

        /// <summary>
        /// Whether the action strip shows its success-tick flash after this action runs. Defaults
        /// to <c>true</c>. Chooser/gateway actions whose completion can't be detected reliably set
        /// this <c>false</c> — e.g. the "Open With" dialog, which doesn't report cancellation
        /// consistently across Windows versions, so a tick would be misleading.
        /// </summary>
        bool ShowsSuccessTick => true;

        /// <summary>
        /// True when this action hands the path to an external process that may need the file's
        /// <b>neighbours</b> — a dependency DLL, a sidecar, an installer's payload. Such an action is
        /// offered only where the whole subtree really is on disk: a plain path, or one under a
        /// pass-through mount (which resolves to a real directory). It is <b>suppressed</b> inside an
        /// archive, where materialising produces one lone temp file and the process would fail in
        /// confusing ways — better not to offer it than to offer a half-truth.
        /// <para>
        /// Implementations that set this must run against the <i>resolved real</i> path
        /// (<c>IVirtualFileSystem.TryResolveReal</c>), not the virtual one. Defaults to <c>false</c>:
        /// an action that only reads bytes through the VFS is safe everywhere.
        /// </para>
        /// </summary>
        bool RequiresFullyBackedPath => false;

        /// <summary>
        /// True when this action changes the file with Windows' own file calls, or hands it to a Windows tool that does — mounting
        /// a disk image, removing an edits sidecar. Only a file in a folder of this PC may be changed so: a location's file — a WSL
        /// distro's, though Windows shows it as a folder — changes only through the location, which keeps its exact names and its
        /// permissions, so the action is not offered there. Defaults to <c>false</c>: an action that changes files through the
        /// virtual file system works on a location too.
        /// </summary>
        bool RequiresLocalFolder => false;

        /// <summary>
        /// The suffix of a companion file (<see cref="FileCompanionKind"/>) that every selected file must have beside it for
        /// the action to be offered — an action about that companion, such as reverting a photo's edits. Null, the default,
        /// offers the action whatever companions the files have.
        /// </summary>
        string? RequiredCompanionSuffix => null;

        /// <summary>
        /// Runs the action on one file, answering whether it did something now — the strip flashes its success tick on
        /// <c>true</c>, and an action that asks first and acts later answers <c>false</c>. Awaitable because the file may
        /// be on a location, where a rename or a delete knows how it went only after a round trip; an action that only
        /// opens a tab answers at once.
        /// </summary>
        Task<bool> PerformActionAsync(string filePath, CancellationToken ct = default);

        /// <summary>As <see cref="PerformActionAsync(string, CancellationToken)"/>, on several files.</summary>
        Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default);

        /// <summary>
        /// Force-executes the action on a single path, skipping any confirmation prompts.
        /// Defaults to calling the normal overload.
        /// </summary>
        Task<bool> PerformActionAsync(string filePath, bool force, CancellationToken ct = default) => PerformActionAsync(filePath, ct);

        /// <summary>
        /// Force-executes the action on multiple paths, skipping any confirmation prompts.
        /// Defaults to calling the normal overload.
        /// </summary>
        Task<bool> PerformActionAsync(IEnumerable<string> filePaths, bool force, CancellationToken ct = default) => PerformActionAsync(filePaths, ct);

        /// <summary>
        /// Per-instance state that defines this action — for runtime-constructed types
        /// (e.g. one shell-verb action per registered verb) whose identity depends on
        /// constructor args. Returns null for singleton actions, where the type name
        /// alone is enough to look the instance up via <c>FeatureManager.FindFileAction</c>.
        ///
        /// The ribbon pinning system persists these params alongside the type name so
        /// the action can be rehydrated when its button is clicked. Action types that
        /// override this MUST also expose a
        /// <c>public static IFileAction Rehydrate(Dictionary&lt;string, string&gt; params, IVirtualFileSystem files)</c>
        /// static factory; the rehydration path uses reflection to locate it, and hands it the workspace's file system.
        /// </summary>
        Dictionary<string, string>? GetReinitParams() => null;
    }
}
