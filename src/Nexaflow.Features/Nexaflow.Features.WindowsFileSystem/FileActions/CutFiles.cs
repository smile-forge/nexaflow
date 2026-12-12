using Nexaflow.Features.Common;
using Nexaflow.Icons;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;using Nexaflow.Localization;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Features.WindowsFileSystem.FileActions
{
    public class CutFiles : IFileAction, IFolderAction, ICacheable
    {
        private readonly IShellServices _shell;
        private readonly Services.ShellPath _paths;

        private readonly Services.FileCompanions _companions;

        public CutFiles(IShellServices shell, IVirtualFileSystem files, Services.FileCompanions companions)
        {
            _shell      = shell;
            _paths      = new Services.ShellPath(files);
            _companions = companions;
        }
        // ── IFileAction ───────────────────────────────────────────────────────

        public bool   IsDestructive          => false;
        public bool   SupportsMultipleFiles  => true;
        public IconRef Icon                  => IconRef.Emoji("✂️");
        public string DisplayName            => Str.Get("WindowsFileSystem.Actions.Cut");
        public static string? StaticExperienceId => "/";
        public string ExperienceId           => "/";
        public string ExperienceDescription  => Str.Get("WindowsFileSystem.Experiences.AllFiles");
        public bool   RequiresRefresh        => true;
        public bool   CanPerformAction       => true;

        // ── IFolderAction ─────────────────────────────────────────────────────

        bool   IFolderAction.IsDestructive        => false;
        bool   IFolderAction.SupportsMultipleFiles => true;
        IconRef IFolderAction.Icon                => IconRef.Emoji("✂️");
        string IFolderAction.DisplayName          => Str.Get("WindowsFileSystem.Actions.Cut");
        bool   IFolderAction.RequiresRefresh       => true;
        bool   IFolderAction.CanPerformAction      => true;
        public bool   AppliesToRoot               => false;
        public bool   AppliesToDrives             => false;

        // ── Actions ───────────────────────────────────────────────────────────

        public Task<bool> PerformActionAsync(string filePath, CancellationToken ct = default) => PerformActionAsync([filePath], ct);

        public Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
            // The write counts from the press, so a paste pressed while the files are still being made ready waits for them.
            => _shell.Clipboard.WriteAsync(async token =>
            {
                // See CopyFiles: an empty file-drop list replaces the user's clipboard, so an empty selection
                // must stop before the clipboard rather than clearing it and reporting success.
                var paths = await _paths.RealizeAsync(filePaths, token);
                if (paths.Length == 0) return null;

                // Companions ride along, so a paste anywhere — here or in Explorer — moves them too.
                return ComposedPayload.OfFiles(_companions.WithCompanions(paths), cut: true);
            }, ct);
    }
}
