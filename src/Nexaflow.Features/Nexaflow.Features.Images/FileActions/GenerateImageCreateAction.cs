using Nexaflow.Features.Common;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.Images.FileActions;

/// <summary>
/// "New → Gen Image": a picture the workspace's image model draws from what the user describes, set up in the picker
/// with what the model offers (<see cref="GenerateImageOptions"/>), drawn in the background into the folder and opened
/// once it is made. Offered while a model draws pictures, or one of Nexaflow's own waits on its download.
/// </summary>
/// <param name="config">Where Gen Image remembers what it was last set up with for each model.</param>
/// <param name="batches">Where a batch drawn for a folder is handed to the page it opens, to be chosen from.</param>
public sealed class GenerateImageCreateAction(IAIService ai, IShellServices? shell = null, ImagesConfig? config = null, PictureBatches? batches = null)
    : IFileCreateWithOptions, ICacheable
{
    public IconRef Icon         => IconRef.Emoji("🎨");
    public string DisplayName   => Str.Get("Images.Create.GenImage");
    public string FileExtension => ".png";

    public bool IsOffered => GenerateImageOptions.Offered(ai);

    public IFileCreateOptions OpenOptions(string folderPath) => new GenerateImageOptions(ai, folderPath, config, shell, batches);
}
