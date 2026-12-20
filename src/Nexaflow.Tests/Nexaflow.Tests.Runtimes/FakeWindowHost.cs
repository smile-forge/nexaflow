using System.Collections.Generic;

using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;

namespace Nexaflow.Tests.Runtimes;

/// <summary>
/// A window that draws nothing, for what is asked of the session's shell: the tabs it is handed, the questions it is asked.
/// Showing, closing and placing a window do nothing here.
/// </summary>
internal sealed class FakeWindowHost : IWindowHost
{
    private readonly List<Page> _tabs = [];

    public IReadOnlyList<Page> Tabs => _tabs;
    /// <summary>What this window reports as its open tabs — the tabset a capture records. Settable so a
    /// test can hand the shell a layout without the tab machinery behind it.</summary>
    public IReadOnlyList<Nexaflow.Session.Models.DefaultTabDescriptor> Layout { get; set; } = [];
    public IReadOnlyList<Nexaflow.Session.Models.DefaultTabDescriptor> CaptureTabLayout() => Layout;
    public bool IsFocused { get; set; }
    public string Title => "";
    public void Show() { }
    public void Close() { }
    public void Activate() { }
    public void Restore() { }
    public void ShowAtPointer() { }
    public void OpenOptionsAt(string configName) { }
    public void OpenConfigureAt(Workspace? workspace, string configName) { }
    public void ShowOverlay(object overlayViewModel) => Overlay = overlayViewModel;

        /// <summary>The feature overlay the window is showing, or null.</summary>
        public object? Overlay { get; private set; }
    public void CloseOverlay() => Overlay = null;

    public WindowPlacement? IntendedPlacement { get; set; }
    public void OpenAt(WindowPlacement placement) => IntendedPlacement = placement;

    /// <summary>The runtimes this window has moved to, in order.</summary>
    public List<WorkspaceRuntime> Rejoined { get; } = [];
    public void Rejoin(WorkspaceRuntime from, WorkspaceRuntime to) => Rejoined.Add(to);

    public void AddTab(Page tab) => _tabs.Insert(0, tab);

    /// <summary>The tabs added in the background, the tab in front left in front.</summary>
    public List<Page> AddedInBackground { get; } = [];

    public void AddTabInBackground(Page tab)
    {
        _tabs.Add(tab);
        AddedInBackground.Add(tab);
    }
    public void FocusSecondPane() { }   // no pane model in the stub; AddTab still records the tab
    public void RemoveTab(Page tab) => _tabs.Remove(tab);
    public void BringToFront(Page tab) { }
    public void SetActiveTab(Page tab) { }
    public void ShowError(string message) => Errors.Add(message);

        /// <summary>What the window has been told went wrong, in order.</summary>
        public List<string> Errors { get; } = [];
    public void ShowNotification(string message) { }
    /// <summary>The titles of the questions the person was asked, in order.</summary>
    public List<string> Questions { get; } = [];

    /// <summary>What the person answers a question with; null leaves it unanswered.</summary>
    public bool? Answers { get; set; }

    public void ShowConfirmation(string title, string prompt, Action onConfirm, Action? onCancel = null,
                                 string? confirmLabel = null, string? cancelLabel = null)
    {
        Questions.Add(title);
        if (Answers is { } answer) (answer ? onConfirm : onCancel)?.Invoke();
    }
    public void ShowPrompt(string title, string label, string initialValue, Action<string> onConfirm, Action? onCancel = null) { }
    /// <summary>What was pinned to the ribbon, in order.</summary>
    public List<RibbonPinRequest> Pins { get; } = [];
    public void AddRibbonPin(RibbonPinRequest request) => Pins.Add(request);
    public void InsertChatInput(string text) { }
    public IReadOnlyList<QuickOpenTarget> GetRibbonQuickOpenTargets() => [];
    public void SubmitAiQuery(string query) { }

    public Page? ActiveTab { get; set; }

    /// <summary>The ended background work this window was asked to pick up, in order.</summary>
    public List<(IPageViewModel Context, string About, string Outcome)> PickedUp { get; } = [];

    public Task ContinueAfterBackgroundJobAsync(IPageViewModel context, string about, string outcome)
    {
        PickedUp.Add((context, about, outcome));
        return Task.CompletedTask;
    }
}
