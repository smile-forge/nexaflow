using CommunityToolkit.Mvvm.Input;
using Nexaflow.Icons;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// One line of a right-click menu the browser opens — a file action, a pane action, a drop's choice — or a rule between
/// two groups of them: its icon, its words, and what choosing it does.
/// </summary>
/// <param name="Icon">The glyph beside the words.</param>
/// <param name="IconResource">The program's own icon, shown in place of the glyph once it is read.</param>
/// <param name="Header">The words; "-" for a rule.</param>
/// <param name="Command">What choosing it does; null for a rule.</param>
/// <param name="CommandParameter">What the command is given.</param>
/// <param name="IsDestructive">True for what cannot be taken back, which the menu shows in the danger colour.</param>
public sealed record MenuEntry(IconRef Icon, ShellIconRef? IconResource, string Header, IRelayCommand? Command,
                               object? CommandParameter = null, bool IsDestructive = false)
{
    /// <summary>A rule between two groups.</summary>
    public static MenuEntry Separator { get; } = new(default, null, "-", null);

    public bool IsSeparator => Command is null;

    /// <summary>The entry choosing <paramref name="action"/>, as the strip's button would.</summary>
    public static MenuEntry For(FileActionViewModel action)
        => new(action.Icon, action.IconResource, action.DisplayName, action.ExecuteCommand, IsDestructive: action.IsDestructive);
}
