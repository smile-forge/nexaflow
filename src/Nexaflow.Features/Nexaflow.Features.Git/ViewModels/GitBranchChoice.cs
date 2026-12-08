using CommunityToolkit.Mvvm.Input;

namespace Nexaflow.Features.Git.ViewModels;

/// <summary>One local branch the branch picker offers: its name, whether HEAD is on it — the picker's check — and the switch
/// to it, which refuses the branch already checked out and anything while the bar is busy.</summary>
public sealed record GitBranchChoice(string Name, bool IsCheckedOut, IAsyncRelayCommand<string?> Switch);
