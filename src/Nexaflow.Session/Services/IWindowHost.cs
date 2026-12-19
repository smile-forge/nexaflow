using Nexaflow.Features.Common;
using System.Collections.Generic;

namespace Nexaflow.Session.Services;

/// <summary>
/// Represents a single shell window from the perspective of <see cref="ShellServices"/>.
/// Implemented by <see cref="ViewModels.ShellViewModel"/>.
/// </summary>
public interface IWindowHost
{
    IReadOnlyList<Page> Tabs { get; }

    /// <summary>Snapshots the window's tabs grouped by pane (0 = primary/left, 1 = the right split) with
    /// each pane's active tab flagged — the shape restored by <see cref="ShellServices.RestoreTabLayout"/>
    /// (or saved as a workspace default). Skips tabs that can't be recreated (no PageKind).</summary>
    IReadOnlyList<DefaultTabDescriptor> CaptureTabLayout();

    bool IsFocused { get; set; }

    /// <summary>The window's title, as the person sees it.</summary>
    string Title { get; }

    /// <summary>Shows the window.</summary>
    void Show();

    /// <summary>Closes the window; its tabs leave the runtime as it goes.</summary>
    void Close();

    /// <summary>Brings the window to the front and gives it focus.</summary>
    void Activate();

    /// <summary>Puts the window back where it was when it is minimised.</summary>
    void Restore();

    /// <summary>Shows the window under the pointer, placed so its tab strip is where the pointer is — where a torn-off tab lands.</summary>
    void ShowAtPointer();

    /// <summary>Opens Options in this window on the section of the config named <paramref name="configName"/>.</summary>
    void OpenOptionsAt(string configName);

    /// <summary>Opens the Configure overlay in this window for <paramref name="workspace"/> on the section named
    /// <paramref name="configName"/>.</summary>
    void OpenConfigureAt(Workspace? workspace, string configName);

    /// <summary>Shows a feature's overlay over this window's pages.</summary>
    void ShowOverlay(object overlayViewModel);

    /// <summary>Closes the feature overlay this window shows.</summary>
    void CloseOverlay();

    /// <summary>Where the user means this window to be — not where Windows moved it while a monitor was asleep or
    /// missing. Null until the window has been shown or opened at a placement.</summary>
    WindowPlacement? IntendedPlacement { get; }

    /// <summary>Opens the window at <paramref name="placement"/>, fitted to the monitors attached, when it is first
    /// shown. Call before <c>Show</c>.</summary>
    void OpenAt(WindowPlacement placement);

    /// <summary>The window now shows <paramref name="to"/>'s workspace, having left <paramref name="from"/>, whose tabs it closed as
    /// it went (<see cref="WorkspaceWindows.Move"/>): it starts again as a new window does, and follows its new runtime.</summary>
    void Rejoin(WorkspaceRuntime from, WorkspaceRuntime to);

    /// <summary>Prepends the tab and makes it active.</summary>
    void AddTab(Page tab);

    /// <summary>Puts the tab just after the active one, which stays in front — where a link opened in the background goes.</summary>
    void AddTabInBackground(Page tab);

    /// <summary>
    /// Ensures the tab area is split and makes the second (right) pane the focused one, so the
    /// next <see cref="AddTab"/> lands there. Splits off a new empty right pane if currently unsplit.
    /// </summary>
    void FocusSecondPane();

    /// <summary>
    /// Removes the tab.  If it was active, activates the adjacent tab
    /// (or clears the page area if the window is now empty).
    /// </summary>
    void RemoveTab(Page tab);

    /// <summary>Moves the tab to position 0 in the strip without changing the active tab.</summary>
    void BringToFront(Page tab);

    /// <summary>Deactivates all tabs, marks this one active, and loads its page content.</summary>
    void SetActiveTab(Page tab);

    /// <summary>Shows a transient error toast in this window.</summary>
    void ShowError(string message);

    /// <summary>Adds a persistent notification in this window.</summary>
    void ShowNotification(string message);

    /// <summary>Shows the window-level confirmation overlay (independent of any page).
    /// <paramref name="confirmLabel"/>/<paramref name="cancelLabel"/> override the button captions
    /// (null/blank → "Confirm"/"Cancel").</summary>
    void ShowConfirmation(string title, string prompt, System.Action onConfirm, System.Action? onCancel = null,
                          string? confirmLabel = null, string? cancelLabel = null);

    /// <summary>Shows the window-level text-input prompt overlay (independent of any page).</summary>
    void ShowPrompt(string title, string label, string initialValue,
                    System.Action<string> onConfirm, System.Action? onCancel = null);

    /// <summary>Pins an item to the ribbon via the handler registered for the request's content kind.</summary>
    void AddRibbonPin(RibbonPinRequest request);

    /// <summary>Inserts text into this window's AI input bar at the caret (focusing it).</summary>
    void InsertChatInput(string text);

    /// <summary>This window's ribbon buttons as quick-open targets (label + an action that opens the item
    /// via the same executor-or-open-tab path as a click). The ribbon is per-window shell chrome, so only a
    /// window can supply it.</summary>
    IReadOnlyList<QuickOpenTarget> GetRibbonQuickOpenTargets();

    /// <summary>Submits a query through this window's AI pipeline (as if typed in the bar).</summary>
    void SubmitAiQuery(string query);

    /// <summary>The page the user is on in this window: its focused pane's active one.</summary>
    Page? ActiveTab { get; }

    /// <summary>
    /// Picks up work the assistant set going in the background that has ended, while the user is still on <paramref name="context"/>
    /// here: a turn of the assistant's own, answered where any turn about that page is.
    /// </summary>
    Task ContinueAfterBackgroundJobAsync(IPageViewModel context, string about, string outcome);
}
