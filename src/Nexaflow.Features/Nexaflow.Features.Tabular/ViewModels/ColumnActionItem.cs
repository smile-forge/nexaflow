using CommunityToolkit.Mvvm.Input;

namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// One entry of a column's header menu: its words, what choosing it does, whether it can be chosen now, a word on what it does, and the
/// entries beneath it for a submenu. <see cref="Separator"/> is the rule between groups.
/// </summary>
public sealed record ColumnActionItem(
    string Header,
    IRelayCommand? Command = null,
    bool IsEnabled = true,
    string? ToolTip = null,
    IReadOnlyList<ColumnActionItem>? Items = null)
{
    /// <summary>The rule between groups of entries — a menu draws an entry headed "-" as one.</summary>
    public static ColumnActionItem Separator { get; } = new("-", IsEnabled: false);
}
