using Nexaflow.Features.Common;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// A batch Gen Image is drawing for a folder: its pictures drawn as drafts, to be chosen from on the page it opens, and kept in
/// <see cref="Folder"/> under <see cref="FileName"/> — numbered for Keep all.
/// </summary>
/// <param name="Asked">What was asked, so More draws another batch as it was.</param>
public sealed record PictureBatch(PictureJob Job, PictureAsked Asked, string Folder, string FileName);

/// <summary>
/// The batches Gen Image has handed to the pages it opened for them, by the id each page is opened with — a page's parameters are
/// words, and a batch is a drawing under way.
/// </summary>
[FeatureService]
public sealed class PictureBatches
{
    private readonly Dictionary<string, PictureBatch> _waiting = [];
    private readonly Lock _gate = new();

    /// <summary>Holds <paramref name="batch"/> for the page it is opened with; the id to open it by.</summary>
    public string Hand(PictureBatch batch)
    {
        var id = Guid.NewGuid().ToString("N");
        lock (_gate) _waiting[id] = batch;
        return id;
    }

    /// <summary>The batch handed with <paramref name="id"/>, once: the page that takes it follows it from then on.</summary>
    public PictureBatch? Take(string id)
    {
        lock (_gate) return _waiting.Remove(id, out var batch) ? batch : null;
    }
}
