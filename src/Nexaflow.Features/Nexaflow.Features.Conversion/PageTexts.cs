using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Conversion.Pages;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Localization;
using Nexaflow.Markdown.Mermaid;

namespace Nexaflow.Features.Conversion;

/// <summary>
/// The text of pictured pages for a page's assistant (<see cref="IPageTexts"/>): found among the readings kept, or read now and
/// kept — figures drawn again as a conversion draws them, so what the assistant reads and what a conversion opens are one reading.
/// </summary>
/// <param name="ai">The workspace's AI, whose image model draws the pages' figures again as diagrams.</param>
/// <param name="diagrams">The platform's diagrams, which a drawing is checked against; none leaves every figure a picture.</param>
/// <param name="reading">Page reading, where the app has it.</param>
public sealed class PageTexts(PageReadings readings, IAIService ai, IPictureDecoder pictures, IDiagramPictures? diagrams = null, IPageReading? reading = null) : IPageTexts
{
    public async Task<PagesRead> ReadAsync(PagePictures pages, CancellationToken ct)
    {
        var reader = Ready(reading);
        string folder = readings.FolderOf(pages.Key, reader.ModelsVersion);
        if (readings.Kept(folder) is { } kept) return kept;

        using var underWay = readings.Begin(folder);
        try
        {
            var (read, drawings) = await new PageReader(reader, pictures, ai, diagrams)
                .ReadAsync(pages, PageReadings.FiguresOf(folder), PageReadings.FiguresLink, written: null, run: null, ct);
            await readings.KeepAsync(folder, read, drawings, ct);
            return read;
        }
        catch
        {
            PageReadings.Discard(folder);
            throw;
        }
    }

    public IReadOnlyList<string>? Kept(PagePictures pages)
        => reading is { State: not ToolModelsState.Unavailable } reader ? readings.Kept(readings.FolderOf(pages.Key, reader.ModelsVersion))?.Pages : null;

    /// <summary><paramref name="reading"/>, where it is here to read with.</summary>
    /// <exception cref="InvalidOperationException">It is not: it cannot run on this machine, or is not downloaded yet.</exception>
    internal static IPageReading Ready(IPageReading? reading) => reading switch
    {
        null or { State: ToolModelsState.Unavailable } => throw new InvalidOperationException(Str.Get("Conversion.Unavailable")),
        { State: not ToolModelsState.Ready } => throw new InvalidOperationException(Str.Get("Conversion.NotReady")),
        _ => reading,
    };
}
