using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;

namespace Nexaflow.Features.Images.ClientTools;

/// <summary>
/// Saving the picture open in Artist for the assistant, as the person's Save and Save a copy do — where it is kept, or as a new file
/// beside it in the folder its breadcrumb shows — once the person allows it.
/// </summary>
internal sealed class ArtistSavingTools(ArtistViewModel artist, IShellServices? shell, ImageEditingServices editing)
{
    public IReadOnlyList<IClientTool> All() =>
    [
        new DelegateClientTool(
            "save_picture",
            "Save the picture with its edits: where it is kept, as Save does — or, given 'name', as a new file of that name beside it, in "
          + "the folder the user sees, in the format its extension names, the picture flattened as it shows and the original left as it "
          + "is, as Save a copy does. Asks the user first. Answers where it was written.",
            [
                new ClientToolParameter("name", "A file name for a new file beside the picture, its extension the format: "
                                              + string.Join(", ", ImageExporter.CopyFormats.Select(c => c.Extension())) + ". Saved where it is kept when not given.",
                                        Required: false),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) => await SaveAsync(ToolArgs.Str(args, "name")?.Trim()),
            parallelizable: false),
    ];

    private async Task<ToolResult> SaveAsync(string? name)
    {
        if (string.IsNullOrEmpty(name)) return await SaveInPlaceAsync();
        if (name.IndexOfAny(['/', '\\', ':']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim('.').Length == 0)
            return ToolResult.Error("no such name", "Give 'name' as a file name alone, such as beach_fixed.png: it is saved beside the picture.");
        var target = ImageContainers.FromExtension(name);
        if (!ImageExporter.CopyFormats.Contains(target) || !editing.Encoders.CanEncode(target))
            return ToolResult.Error("no such format", "End 'name' with one of " + string.Join(", ", ImageExporter.CopyFormats.Select(c => c.Extension())) + ".");

        var asked = await OnUiAsync(() => (Open: artist.IsEditing, Folder: artist.PictureFolder, Ready: artist.Editor.SaveCopyCommand.CanExecute(null)));
        if (!asked.Open) return ToolResult.Error("no picture", "No picture is open in this Artist tab.");
        if (asked.Folder is not { } folder) return ToolResult.Error("nowhere to save it", "The picture is kept in no folder yet: the user saves it where they choose.");
        if (!asked.Ready) return ToolResult.Error("not ready", "The picture tools are still working on it: try again once they are done.");
        var destination = Path.Combine(folder, name);
        if (Exists(destination)) return ToolResult.Error("already there", $"'{name}' is already in {Path.GetFileName(folder)}: give another name.");

        var writing = await OnUiAsync(() => artist.Editor.SaveCopyToAsync(destination));
        if (await writing is { } why) return ToolResult.Error("not saved", why);
        return ToolResult.Ok($"saved {name}", $"Saved '{name}' beside the picture, in {folder}.") with { Attachments = [destination] };
    }

    private async Task<ToolResult> SaveInPlaceAsync()
    {
        var asked = await OnUiAsync(() => (Open: artist.IsEditing, Draft: artist.CurrentDocument is { IsDraft: true },
                                           Ready: artist.Editor.SaveCommand.CanExecute(null), Name: artist.CurrentFileName));
        if (!asked.Open) return ToolResult.Error("no picture", "No picture is open in this Artist tab.");
        if (asked.Draft)
            return ToolResult.Error("kept nowhere yet", "The picture is a draft, kept nowhere yet — a photo given layers is one: give 'name' to save it as a new file beside the photo.");
        if (!asked.Ready) return ToolResult.Error("nothing to save", "There are no edits to save, or the picture tools are still working on them.");
        var writing = await OnUiAsync(() => artist.Editor.SaveInPlaceAsync());
        if (await writing is { } why) return ToolResult.Error("not saved", why);
        return ToolResult.Ok($"saved {asked.Name}", $"Saved '{asked.Name}' with its edits, where it is kept.");
    }

    [LocalDiskOnly("whether a file the picture is to be saved as is already beside it on this disk, which a save would write over")]
    private static bool Exists(string path) => File.Exists(path);

    private Task OnUi(Action action)
    {
        if (shell is not null) return shell.RunOnUiAsync(action);
        action();
        return Task.CompletedTask;
    }

    private async Task<T> OnUiAsync<T>(Func<T> read)
    {
        T value = default!;
        await OnUi(() => value = read());
        return value;
    }
}
