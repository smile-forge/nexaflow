using System.Collections.ObjectModel;

using Nexaflow.Features.Common.ThisPc;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The top-level places a picker lists: This PC's rows, from the same <see cref="ThisPcItemSet.Collect"/> the file browser uses, so
/// the two cannot drift apart on naming or iconography.
/// <para>
/// Everything is listed by its real path under a friendly label: a picker's answer goes to ordinary <see cref="System.IO"/> callers,
/// so it must be something they can open. Locations a provider serves itself have no such path and are left out, and a root its
/// provider finds is not there leaves the list.
/// </para>
/// </summary>
internal static class PickerRoots
{
    /// <summary>This PC's rows as <paramref name="workspace"/>'s providers list them — whoever opens a picker hands it the runtime it
    /// opens for (a window's shell, through <see cref="Nexaflow.Features.Common.IShellServices.PickFolderAsync"/>).</summary>
    public static IReadOnlyList<ThisPcRow> For(WorkspaceRuntime? workspace)
    {
        // No runtime — the setup wizard before any window, tests — is nothing to build providers from, so nothing to list: even the
        // volumes are a provider's rows.
        if (workspace is null) return [];

        try { return ThisPcItemSet.Collect(workspace.FeatureManager.GetThisPcItemProviders(workspace), allowVirtual: false); }
        catch { return []; }
    }

    /// <summary>Settles a root once its provider has described it: one that is not there — an empty optical bay, a share that is
    /// down — leaves the list, since a picker cannot open it; one that answered takes its fuller label.</summary>
    public static async Task SettleAsync<TNode>(ObservableCollection<TNode> roots, TNode root, ThisPcRow row)
        where TNode : PickerNode<TNode>
    {
        ThisPcItemDetail detail;
        try { detail = await row.DetailAsync(); }
        catch { detail = new ThisPcItemDetail { Available = false }; }

        if (!detail.Available) roots.Remove(root);
        else if (detail.Label is { Length: > 0 } label) root.DisplayName = label;
    }

    /// <summary>The picker's glyph for every kind of place, so a USB stick and a cloud location each read as what they are.</summary>
    public static string GlyphFor(ThisPcItemIcon icon) => icon switch
    {
        ThisPcItemIcon.Disk       => "🖴 ",
        ThisPcItemIcon.SolidState => "🖴 ",
        ThisPcItemIcon.Removable  => "🔌 ",
        ThisPcItemIcon.Optical    => "💿 ",
        ThisPcItemIcon.Network    => "🖧 ",
        ThisPcItemIcon.Cloud      => "☁ ",
        ThisPcItemIcon.Linux      => "🐧 ",
        _                         => "📁 ",
    };
}
