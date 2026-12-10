using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Localization;
using Nexaflow.Markdown.Mermaid;

namespace Nexaflow.Features.Conversion;

/// <summary>
/// Pictured pages converted to Markdown (<see cref="IContentConversion"/>): read by page reading, their figures cut and — where the
/// workspace's image model draws one again as a diagram that holds what the picture does — drawn as Mermaid, the whole opened as
/// a draft in the Markdown editor, to be saved where the reader picks. It runs on page reading, which the page offers to fetch.
/// </summary>
public sealed class PagesToMarkdown : IContentConversion
{
    private readonly IShellServices _shell;
    private readonly IAIService _ai;
    private readonly PageReadings _readings;
    private readonly IDiagramPictures? _diagrams;
    private readonly IPageReading? _reading;
    private readonly IPictureDecoder _pictures;

    /// <summary>Where drafts are made: the app's own drafts folder, unless told otherwise.</summary>
    private readonly string? _drafts;

    /// <param name="ai">The workspace's AI, whose image model draws the pages' figures again as diagrams.</param>
    /// <param name="diagrams">The platform's diagrams, which a drawing is checked against; none leaves every figure a picture.</param>
    /// <param name="pictures">What reads a page's picture, for the figures cut from it.</param>
    /// <param name="reading">Page reading, where the app has it.</param>
    public PagesToMarkdown(IShellServices shell, IAIService ai, PageReadings readings, IPictureDecoder pictures, IDiagramPictures? diagrams = null,
                           IPageReading? reading = null)
        : this(shell, ai, readings, pictures, diagrams, reading, drafts: null) { }

    /// <param name="drafts">Where drafts are made: the app's drafts folder, unless told otherwise.</param>
    internal PagesToMarkdown(IShellServices shell, IAIService ai, PageReadings readings, IPictureDecoder pictures, IDiagramPictures? diagrams,
                             IPageReading? reading, string? drafts)
    {
        _shell    = shell;
        _ai       = ai;
        _readings = readings;
        _pictures = pictures;
        _diagrams = diagrams;
        _reading  = reading;
        _drafts   = drafts;
    }

    public Type From => typeof(PagePictures);

    public string To => "markdown";

    public string Title => Str.Get("Conversion.Markdown.Title");

    public bool Available => _reading is { State: not ToolModelsState.Unavailable };

    public IReadOnlyList<IToolModels> Models => _reading is null ? [] : [_reading];

    public IWorkspaceJob Convert(ConvertibleContent content, Page? caller) => content switch
    {
        PagePictures pages => new PagesToMarkdownJob(pages, caller, PageTexts.Ready(_reading), _ai, _pictures, _diagrams, _readings, _shell, _drafts),
        _ => throw new ArgumentException($"Pages are converted to Markdown, not {content.GetType().Name}.", nameof(content)),
    };
}
