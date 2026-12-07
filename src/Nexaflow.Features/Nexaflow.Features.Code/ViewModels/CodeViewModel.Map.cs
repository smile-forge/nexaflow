using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Code.Model;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.Code.ViewModels;

/// <summary>
/// The page's code map: the markdown the side panel shows, built from the file's structure (<see cref="CodeMap"/>) — dependency links and a
/// clickable class diagram whose members jump to their definition line — drawn again a pause after writing stops, so it tracks edits. Its
/// links lead here: a member of this file puts the caret on it, anything else opens that file As Code (<see cref="FollowMapLink"/>).
/// </summary>
public sealed partial class CodeViewModel
{
    /// <summary>How long writing has to pause before the map is drawn again.</summary>
    private static readonly TimeSpan MapPause = TimeSpan.FromMilliseconds(200);

    private readonly CodeMap _map = new();

    /// <summary>The pause after writing that draws the map again — started again by each change, so it ticks once writing stops.</summary>
    private readonly IUiTimer _mapping;

    /// <summary>A member to put the caret on once the map is first drawn — the one a cross-file member link named.</summary>
    private string? _pendingAst;

    /// <summary>The tree-sitter grammar id for this file, or null when the file has no code grammar (the panel
    /// then stays hidden).</summary>
    public string? GrammarId => _code.Grammar;

    [ObservableProperty] private string _intelligenceMarkdown = string.Empty;

    [NotifyPropertyChangedFor(nameof(PanelVisible), nameof(MapReopenVisible))]
    [ObservableProperty] private bool _isPanelOpen = true;

    [NotifyPropertyChangedFor(nameof(PanelVisible), nameof(MapReopenVisible))]
    [ObservableProperty] private bool _hasIntelligence;

    /// <summary>True when there is something to show AND the user hasn't collapsed the panel.</summary>
    public bool PanelVisible => HasIntelligence && IsPanelOpen;

    /// <summary>True when there is a map to show and the user collapsed it: the tab on the edge that brings it back is offered.</summary>
    public bool MapReopenVisible => HasIntelligence && !IsPanelOpen;

    [RelayCommand]
    private void TogglePanel() => IsPanelOpen = !IsPanelOpen;

    /// <summary>Re-extracts the structure from the current document and rebuilds the panel markdown. Cheap (one
    /// tree-sitter parse); called a pause after writing stops. Only reassigns the markdown when it actually changed, so a
    /// keystroke pause inside a method body doesn't relay the map. A file read over its blocks, never made
    /// one string, has no map.</summary>
    public void RegenerateIntelligence()
    {
        if (_disposed) return;
        if (GrammarId is not { } grammar || _code.WholeText() is not { } text)
        {
            HasIntelligence = false;
            return;
        }

        if (_map.Draw(grammar, text, FilePath) is not { } markdown)
        {
            HasIntelligence = false;
            IntelligenceMarkdown = string.Empty;
            return;
        }

        if (markdown != IntelligenceMarkdown) IntelligenceMarkdown = markdown;
        HasIntelligence = true;

        // First drawing after opening via a cross-file member link: jump to the seeded member.
        if (_pendingAst is { } ast)
        {
            _pendingAst = null;
            if (_map.LineOf(grammar, text, ast, FilePath) is { } line) _code.MoveCaretToLine(line);
        }
    }

    /// <summary>Resolves an AST path against the current document and puts the caret there (for same-file member links).</summary>
    public void NavigateToAst(string astPath)
    {
        if (GrammarId is not { } grammar || _code.WholeText() is not { } text) return;
        if (_map.LineOf(grammar, text, astPath, FilePath) is { } line) _code.MoveCaretToLine(line);
    }

    /// <summary>Opens another file As Code in a new tab (for dependency / cross-file links).</summary>
    public void OpenCode(string path, string? astPath)
    {
        var p = new Dictionary<string, string> { ["path"] = path };
        if (!string.IsNullOrEmpty(astPath)) p["ast"] = astPath;
        _shell.OpenTab("Code", p);
    }

    /// <summary>
    /// Follows a link the map was clicked on: a member of this file puts the caret on it; any other file, or a member of one, opens it As Code.
    /// False for a link that is not the map's (not a <c>file:</c> URL), which is left to whoever opens links.
    /// </summary>
    public bool FollowMapLink(string url)
    {
        if (CodeMapLink.Parse(url) is not { } link) return false;

        if (link.AstPath is { } ast && link.LeadsInto(FilePath)) NavigateToAst(ast);
        else OpenCode(link.FilePath, link.AstPath);
        return true;
    }

    /// <summary>Puts the caret at the start of <paramref name="line"/> (from one) and brings it onto the page.</summary>
    public void MoveCaretToLine(int line) => _code.MoveCaretToLine(line);
}
