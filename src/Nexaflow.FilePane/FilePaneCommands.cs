using CommunityToolkit.Mvvm.Input;
using Nexaflow.Icons;

namespace Nexaflow.FilePane;

/// <summary>
/// What a pane's host does with the rows, which the pane cannot know: what a right-click offers, what a drag out carries, whether
/// a name is typed over and how it is given, and what opening a row means to it — a browser opens it, a picker chooses it. A
/// pane with none set offers no menu, no drag and no rename, and opens what is opened.
/// </summary>
public interface IFilePaneCommands
{
    /// <summary>The menu for <paramref name="items"/>, or for the place open when they are none.</summary>
    IReadOnlyList<FilePaneMenuEntry> MenuFor(IReadOnlyList<FilePaneItem> items);

    /// <summary>The menu for a folder of the tree.</summary>
    IReadOnlyList<FilePaneMenuEntry> MenuForFolder(FilePaneTreeNode node);

    /// <summary>The paths a drag of <paramref name="items"/> out of the pane carries — paths what receives it can open; none
    /// when they cannot be dragged.</summary>
    ValueTask<IReadOnlyList<string>> PathsToDragAsync(IReadOnlyList<FilePaneItem> items);

    /// <summary>Whether <paramref name="item"/>'s name can be typed over where the list shows it.</summary>
    bool CanRename(FilePaneItem item);

    /// <summary>Gives <paramref name="item"/> the name typed over it. False where it cannot take that name — said why — so the
    /// name stays open to be put right.</summary>
    bool Rename(FilePaneItem item, string name);

    /// <summary>Opens <paramref name="item"/> the host's way — true when it did; false leaves the pane to open it as its place
    /// opens such things.</summary>
    bool Open(FilePaneItem item);
}

/// <summary>
/// One line of a menu a pane opens — an action, a host's own entry, a drop's choice — or a rule between two groups of them: its
/// icon, its words, and what choosing it does.
/// </summary>
/// <param name="Icon">The glyph beside the words.</param>
/// <param name="IconResource">The program's own icon, shown in place of the glyph once it is read.</param>
/// <param name="Header">The words; "-" for a rule.</param>
/// <param name="Command">What choosing it does; null for a rule.</param>
/// <param name="CommandParameter">What the command is given.</param>
/// <param name="IsDestructive">True for what cannot be taken back, which the menu shows in the danger colour.</param>
public sealed record FilePaneMenuEntry(IconRef Icon, ShellIconRef? IconResource, string Header, IRelayCommand? Command,
                                       object? CommandParameter = null, bool IsDestructive = false, string? AutomationId = null)
{
    /// <summary>A rule between two groups.</summary>
    public static FilePaneMenuEntry Separator { get; } = new(default, null, "-", null);

    public bool IsSeparator => Command is null;
}
