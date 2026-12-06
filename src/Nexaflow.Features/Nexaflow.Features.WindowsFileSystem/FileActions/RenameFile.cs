using Nexaflow.Features.Common;
using Nexaflow.Icons;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Features.WindowsFileSystem.FileActions
{
    public class RenameFile : IFileAction, IFolderAction, ICacheable
    {
        private readonly IShellServices _shell;
        private readonly IVirtualFileSystem _vfs;
        private readonly Services.EntryRenaming _renaming;

        public RenameFile(IShellServices shell, IVirtualFileSystem vfs, Services.FileCompanions companions)
        {
            _shell    = shell;
            _vfs      = vfs;
            _renaming = new Services.EntryRenaming(shell, vfs, companions);
        }

        // ── IFileAction ───────────────────────────────────────────────────────

        public bool   IsDestructive          => false;
        public bool   SupportsMultipleFiles  => false;   // rename only makes sense for one item
        public IconRef Icon                  => IconRef.Emoji("✏");
        public string DisplayName            => Str.Get("WindowsFileSystem.Actions.Rename");
        public static string? StaticExperienceId => "/";
        public string ExperienceId           => "/";
        public string ExperienceDescription  => Str.Get("WindowsFileSystem.Experiences.AllFiles");
        public bool   RequiresRefresh        => false;   // refresh is triggered by the confirm callback
        public bool   CanPerformAction       => true;

        // ── IFolderAction ─────────────────────────────────────────────────────

        bool   IFolderAction.IsDestructive        => false;
        bool   IFolderAction.SupportsMultipleFiles => false;
        IconRef IFolderAction.Icon                => IconRef.Emoji("✏");
        string IFolderAction.DisplayName          => Str.Get("WindowsFileSystem.Actions.Rename");
        bool   IFolderAction.RequiresRefresh       => false;
        bool   IFolderAction.CanPerformAction      => true;
        public bool   AppliesToRoot               => false;
        public bool   AppliesToDrives             => false;

        // ── Actions ───────────────────────────────────────────────────────────

        public async Task<bool> PerformActionAsync(string path, CancellationToken ct = default)
        {
            bool isDir   = await _vfs.IsDirectoryAsync(new Services.ShellPath(_vfs).RealForMutation(path), ct);
            string title = isDir ? Str.Get("WindowsFileSystem.Rename.FolderTitle") : Str.Get("WindowsFileSystem.Rename.FileTitle");

            _shell.ShowPrompt(
                title:        title,
                label:        Str.Get("WindowsFileSystem.Rename.Label"),
                initialValue: _renaming.NameOf(path),
                onConfirm: newName => _ = _renaming.RenameAsync(path, newName),
                onCancel: () => { });

            return false;   // the rename waits on the prompt — the refresh is the rename's own
        }

        public Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
        {
            // SupportsMultipleFiles = false so this overload is never called,
            // but implement it defensively by renaming the first item.
            foreach (var p in filePaths) return PerformActionAsync(p, ct);
            return Task.FromResult(false);
        }
    }
}
