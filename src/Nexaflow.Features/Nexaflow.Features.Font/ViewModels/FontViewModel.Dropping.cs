using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.Font.ViewModels;

/// <summary>
/// Font files dropped anywhere on the page join the comparison, the first of them selected — the same as picking them through
/// "Load from file…", without the dialog. A font already on the list is selected rather than read again.
/// </summary>
public sealed partial class FontViewModel : IDropTarget
{
    private static readonly string[] FontKinds = [DragKinds.Files, DragKinds.FileContents];

    public IReadOnlyList<string> AcceptedKinds => FontKinds;

    public DropOffer? OfferDrop(DropRequest request) =>
        request.Payload.FileNames().Any(FontFileTypes.IsFont)
            ? new DropOffer(DropEffect.Copy, Str.Get("Font.Drop.AddToComparison"))
            : null;

    public Task AcceptDropAsync(DropRequest request) =>
        OpenFilesAsync(request.Payload.FilesOnDisk().Where(FontFileTypes.IsFont));
}
