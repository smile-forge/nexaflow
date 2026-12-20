using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.VirtualDisk.ViewModels;

namespace Nexaflow.Features.VirtualDisk.ClientTools;

/// <summary>What the disk image page's buttons do, for the assistant: extract everything, and mount the image as a drive. Both go
/// through the page's view-model, so the page shows what happened as it does when the button is pressed.</summary>
internal static class DiskActionTools
{
    private const string NotLoaded = "No recognised disk image is loaded.";

    public static IReadOnlyList<IClientTool> For(VirtualDiskViewModel page) =>
    [
        new DelegateClientTool(
            "extract_disk_image",
            "Extract everything inside the disk image into a folder, keeping the folders as they are in the image. Files already there "
          + "with the same names are replaced.",
            [new ClientToolParameter("destination", "The folder to extract into, as a full path.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                var destination = ToolArgs.Str(args, "destination", "folder", "path");
                if (string.IsNullOrWhiteSpace(destination)) return ToolResult.Error("No 'destination' folder provided.");
                if (!Path.IsPathFullyQualified(destination)) return ToolResult.Error($"'{destination}' is not a full path.");
                return await page.ExtractToAsync(destination)
                    ? ToolResult.Ok("extracted", page.StatusText)
                    : ToolResult.Error(page.StatusText);
            }),

        new DelegateClientTool(
            "mount_disk_image",
            "Mount the disk image as a drive, so Windows shows its volumes in Explorer. A VHD or VHDX needs the person's elevation "
          + "approval; the drive letter it was given is answered.",
            [],
            ToolSafety.RequiresApproval,
            async (_, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                if (!page.CanMount) return ToolResult.Error("This kind of disk image cannot be mounted as a drive.");
                var outcome = await page.MountImageAsync();
                if (outcome.Mounted)
                    return ToolResult.Ok("mounted", outcome.Drive is null ? "Mounted." : $"Mounted as {outcome.Drive}.");
                return ToolResult.Error(outcome.Declined ? "The person declined the elevation prompt; nothing was mounted." : $"Could not mount: {outcome.Problem}");
            }),
    ];
}
