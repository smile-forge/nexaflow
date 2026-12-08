using CommunityToolkit.Mvvm.Input;
using Nexaflow.FilePane;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// Explorer's right-drag question — copy here, move here, or neither — about one captured drop. A drop is one event, so it
/// is answered once and only once: whichever of its entries is chosen first, or the menu closing unanswered, spends it,
/// and anything that reaches a command later finds nothing left to do.
/// </summary>
public sealed class DropChoiceViewModel
{
    private readonly FileSystemDropTarget _target;
    private readonly DropPlan _plan;
    private bool _answered;

    public DropChoiceViewModel(FileSystemDropTarget target, DropPlan plan)
    {
        _target = target;
        _plan   = plan;

        Entries =
        [
            new(IconRef.Emoji("📋"), null, Str.Get("WindowsFileSystem.Drop.CopyHere"),
                new RelayCommand(() => Answer(DropChoice.Copy), () => !_answered && _target.CanExecute(_plan, DropChoice.Copy))),
            new(IconRef.Emoji("➡"), null, Str.Get("WindowsFileSystem.Drop.MoveHere"),
                new RelayCommand(() => Answer(DropChoice.Move), () => !_answered && _target.CanExecute(_plan, DropChoice.Move))),
            FilePaneMenuEntry.Separator,
            new(IconRef.Emoji("✕"), null, Str.Get("WindowsFileSystem.Common.Cancel"), new RelayCommand(Dismiss)),
        ];
    }

    /// <summary>The menu's lines. The destination is not among the words: the row washed under it says where "here" is.</summary>
    public IReadOnlyList<FilePaneMenuEntry> Entries { get; }

    /// <summary>Raised once, when the question has been answered or dismissed — the wash comes down then.</summary>
    public event Action? Answered;

    /// <summary>The question put away unanswered — Escape, a click elsewhere — which is a cancel.</summary>
    public void Dismiss() => Answer(null);

    private void Answer(DropChoice? choice)
    {
        if (_answered) return;
        _answered = true;
        if (choice is { } made) _target.Execute(_plan, made);
        Answered?.Invoke();
    }
}
