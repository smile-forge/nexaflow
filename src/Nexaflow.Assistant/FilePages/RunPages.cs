using System.ComponentModel;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Localization;

namespace Nexaflow.Assistant.FilePages;

/// <summary>
/// The pages one run works on files through. A file in a folder open in a tab is worked on in its own page, the one a
/// double-click opens it in, so the assistant has the tools a tab of it would give: the page is made as a conversation's
/// context pages are, without a tab, and held while the run goes on. The run owns what it made: when it ends every such page
/// is closed, and edits one still holds unsaved are discarded and named to the user. A file already open in a tab is worked on
/// in that tab's page, never in a second copy of it, and that page stays the tab's.
/// </summary>
internal sealed class RunPages
{
    private readonly IFilePageSource _source;
    private readonly Func<PageOpening, Page?> _openIn;
    private readonly Func<PageOpening, Page?> _make;
    private readonly Action<Page> _adopt;
    private readonly Func<IPageViewModel, IReadOnlyList<IClientTool>> _toolsOf;
    private readonly Func<string, StringComparison> _names;
    private readonly List<FilePage> _held = [];
    private readonly Dictionary<string, FilePage> _asked = new(StringComparer.Ordinal);

    /// <param name="source">What answers which page shows a file, within what the user has open.</param>
    /// <param name="openIn">The tab already showing a page, or null.</param>
    /// <param name="make">A page made without a tab, or null where its kind cannot be made.</param>
    /// <param name="adopt">Hands a page made without a tab to the window as a tab of its own.</param>
    /// <param name="toolsOf">The tools a page offers the assistant, as it offers them in a tab.</param>
    /// <param name="names">How names compare where a path is: a WSL distro's by case, as Linux's do; this disk's not.</param>
    public RunPages(IFilePageSource source, Func<PageOpening, Page?> openIn, Func<PageOpening, Page?> make, Action<Page> adopt,
                    Func<IPageViewModel, IReadOnlyList<IClientTool>> toolsOf, Func<string, StringComparison> names)
    {
        _names   = names;
        _source  = source;
        _openIn  = openIn;
        _make    = make;
        _adopt   = adopt;
        _toolsOf = toolsOf;
    }

    /// <summary>One file and the page it is worked on in: <see cref="Made"/> when the run made it, and so closes it.</summary>
    public sealed record FilePage(string Path, string Name, Page Page, IPageViewModel ViewModel, bool Made)
    {
        /// <summary>True while the page holds changes not yet written to the file.</summary>
        public bool HoldsUnsavedEdits => ViewModel is IEditedPage { HoldsUnsavedEdits: true };
    }

    /// <summary>The run's tools that work on files through their pages.</summary>
    public IReadOnlyList<IClientTool> Tools => [new FileToolsTool(this), new UseFileToolTool(this), new SaveEditsTool(this), new ShowEditsTool(this)];

    /// <summary>The pages this run made whose edits are not saved: discarded when it ends.</summary>
    public IReadOnlyList<FilePage> Unsaved => [.. _held.Where(p => p.Made && p.HoldsUnsavedEdits)];

    /// <summary>Every page this run worked on that holds edits not saved, a tab's included.</summary>
    public IReadOnlyList<FilePage> Edited => [.. _held.Where(p => p.HoldsUnsavedEdits)];

    /// <summary>True once the model has been told, before it finished, of the edits it left unsaved: it is told once a run.</summary>
    public bool ToldOfUnsaved { get; set; }

    /// <summary>The page a file is already worked on in, by the name it was asked for by or by its full path; null before that.</summary>
    public FilePage? Held(string file)
        => _asked.TryGetValue(file, out var page) ? page
         : _held.FirstOrDefault(p => string.Equals(p.Path, file, _names(p.Path)));

    /// <summary>The tools of a file's page, as a tab of it would offer them — less those that mean what is on screen while nothing draws it.</summary>
    public IReadOnlyList<IClientTool> ToolsOf(FilePage page) => [.. _toolsOf(page.ViewModel).Where(tool => page.Page.IsDrawn || !tool.OnScreenOnly)];

    /// <summary>The tool of <paramref name="page"/> named <paramref name="name"/>, or null.</summary>
    public IClientTool? ToolOf(FilePage page, string name)
        => ToolsOf(page).FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The page <paramref name="file"/> is worked on in: the one already held for it, the tab already showing it, or one made
    /// for it without a tab, once it has gathered what it shows. Null, with why, where the file is not one the user has given
    /// the assistant or no page shows it.
    /// </summary>
    public async Task<(FilePage? Page, string? Refusal)> PageOfAsync(string file, CancellationToken ct)
    {
        if (Held(file) is { } known) return (known, null);

        var answer = await _source.PageForFileAsync(file, ct);
        if (answer is not { Path: { } path, Page: { } opening })
            return (null, answer.Refusal ?? $"'{file}' has no page that shows it.");
        if (Held(path) is { } held)
        {
            _asked[file] = held;
            return (held, null);
        }

        var open = _openIn(opening);
        var page = open ?? _make(opening);
        if (page is null) return (null, $"A '{opening.PageKind}' page cannot be made in this workspace.");
        if (page.GetOrCreateViewModel() is not { } viewModel)
        {
            if (open is null) page.RaiseClosed();
            return (null, $"'{System.IO.Path.GetFileName(path)}' could not be opened: {page.LoadException?.Message ?? "its page made nothing"}.");
        }

        var filePage = new FilePage(path, System.IO.Path.GetFileName(path), page, viewModel, Made: open is null);
        _held.Add(filePage);
        _asked[file] = filePage;
        if (viewModel is ILoadsWhenUsed used) await used.EnsureLoadedAsync().WaitAsync(ct);
        await ReadyAsync(viewModel, ct);
        return (filePage, null);
    }

    /// <summary>Writes the edits <paramref name="page"/> holds to its file: true when nothing is left unsaved.</summary>
    public Task<bool> SaveAsync(FilePage page, CancellationToken ct)
        => page.ViewModel is IEditedPage edited ? edited.SaveEditsAsync(ct) : Task.FromResult(true);

    /// <summary>Shows <paramref name="page"/>, which the run made, as a tab of its own, edits and all: the tab's from then on.</summary>
    public void Show(FilePage page)
    {
        if (!page.Made || !_held.Remove(page)) return;
        foreach (var asked in _asked.Where(a => a.Value == page).Select(a => a.Key).ToList()) _asked.Remove(asked);
        _adopt(page.Page);
    }

    /// <summary>
    /// Closes every page the run made, as a conversation closes its context pages, and lets go of the tabs' pages it worked
    /// in. Answers the names of the files whose edits were still unsaved, and so are discarded.
    /// </summary>
    public IReadOnlyList<string> Close()
    {
        var discarded = Unsaved.Select(p => p.Name).ToList();
        foreach (var page in _held.Where(p => p.Made)) page.Page.RaiseClosed();
        _held.Clear();
        _asked.Clear();
        return discarded;
    }

    /// <summary>What the model is told, before it finishes, of edits it left unsaved.</summary>
    public static string UnsavedNotice(IReadOnlyList<FilePage> unsaved)
        => "UNSAVED EDITS\nYou changed " + string.Join(", ", unsaved.Select(p => $"'{p.Name}'")) + " through the file's own page, " +
           "and those changes are not saved. Call save_edits to write them to the files, or show_edits to open them in tabs for " +
           "the user to look over and save. Edits still unsaved when you finish are discarded.";

    /// <summary>What the user is told of edits discarded.</summary>
    public static string DiscardedNote(IReadOnlyList<string> files)
        => Str.Format("Shell.FilePages.DiscardedFormat", string.Join(", ", files));

    /// <summary>Waits until a page has gathered what it shows (<see cref="IPageViewModel.IsContextReady"/>), as a tab's tools find it.</summary>
    private static async Task ReadyAsync(IPageViewModel viewModel, CancellationToken ct)
    {
        if (viewModel.IsContextReady || viewModel is not INotifyPropertyChanged changes) return;

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs e)
        {
            if (viewModel.IsContextReady) ready.TrySetResult();
        }

        changes.PropertyChanged += Changed;
        try
        {
            if (!viewModel.IsContextReady) await ready.Task.WaitAsync(ct);
        }
        finally { changes.PropertyChanged -= Changed; }
    }
}
